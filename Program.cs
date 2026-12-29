using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Windows;
using System.Windows.Threading;
using Microsoft.Win32;
using WinForms = System.Windows.Forms;

namespace LiteWall
{
    public class LiteWallApp : Application
    {
        private struct HostSlot
        {
            public Rectangle Bounds;
            public MonitorOrientation Orientation;
            public bool AllowAudio;
        }

        private AppConfig _config;
        private List<LibraryItem> _library = new List<LibraryItem>();
        private readonly List<IWallpaperHost> _wallpapers = new List<IWallpaperHost>();
        private MonitorSlotInfo[] _monitors = new MonitorSlotInfo[0];
        private MultiMonitorMode _activeMonitorMode = MultiMonitorMode.PrimaryOnly;
        private DesktopRenderMode _activeRenderMode = DesktopRenderMode.Auto;
        private bool _nativeFailed;
        private VideoEngineMode _activeVideoEngine = VideoEngineMode.Default;
        private ControlPanelWindow _controlPanel; // Lazy-loaded & destroyed on close to save RAM
        private OptimizeProgressDialog _optimizeDialog;
        private WinForms.NotifyIcon _trayIcon;
        private WinForms.ToolStripMenuItem _trayStatusItem;
        private WinForms.ToolStripMenuItem _trayPauseItem;
        private DispatcherTimer _fallbackTimer;
        private DispatcherTimer _recoveryTimer;
        private int _recoveryAttempts = 0;
        private TimeSpan _recoveryPosition = TimeSpan.Zero;
        private bool _hasActiveVideo = false;
        private bool _wmpAvailable = true;

        // Event-driven Win32 hooks (zero polling overhead)
        private Win32Interop.WinEventDelegate _winEventDelegate;
        private IntPtr _hookForeground = IntPtr.Zero;
        private IntPtr _hookMoveSize = IntPtr.Zero;
        private IntPtr _hookMinimize = IntPtr.Zero;

        private bool _manualPaused = false;
        private bool _sessionLocked = false;
        private bool _autoPaused = false;
        private string _autoPauseReason = "";
        private DateTime _autoPauseSince = DateTime.MinValue;
        private bool _isOptimizing = false;
        private bool _isShuttingDown = false;
        private readonly bool _startMinimized;
        private EventWaitHandle _showUiEvent;
        private Thread _showUiListenerThread;

        private const string ShowUiEventName = @"Local\LiteWall_ShowUI_Event";
        private const string SingleInstanceMutexName = @"Local\LiteWall_SingleInstance_Mutex";
        private const string GitHubNewIssueUrl = "https://github.com/sahrulportfolio-cpu/LiteWall/issues/new";

        private string _lastStatusLabel = "Ready";
        private bool _lastIsPlaying = false;

        private static LiteWallApp _instance;
        private static readonly object _eventLogLock = new object();
        private static readonly Queue<string> _sessionEvents = new Queue<string>();
        private const int MaxSessionEvents = 45;

        public static void LogEvent(string category, string message)
        {
            if (string.IsNullOrEmpty(message)) return;
            string line = string.Format("[{0:HH:mm:ss}] [{1}] {2}", DateTime.Now, category ?? "App", message);
            lock (_eventLogLock)
            {
                _sessionEvents.Enqueue(line);
                while (_sessionEvents.Count > MaxSessionEvents)
                    _sessionEvents.Dequeue();
            }
        }

        public LiteWallApp(bool startMinimized)
        {
            _instance = this;
            _startMinimized = startMinimized;
            ShutdownMode = ShutdownMode.OnExplicitShutdown;
            DispatcherUnhandledException += OnDispatcherUnhandledException;
        }

        protected override void OnStartup(StartupEventArgs e)
        {
            base.OnStartup(e);

            _config = ConfigManager.Load();
            _library = LibraryManager.Load(_config.VideoPath);
            _wmpAvailable = Win32Interop.IsWindowsMediaPlayerAvailable();
            LogEvent("Startup", string.Format("v{0} | {1} | GPU={2} | WMP={3} | Glass={4} | WinTransparency={5}",
                System.Reflection.Assembly.GetExecutingAssembly().GetName().Version,
                GetWindowsFriendlyVersion(),
                GetGpuDisplayNames(),
                _wmpAvailable,
                _config.EnableGlassmorphism,
                Win32Interop.IsWindowsTransparencyEnabled()));

            // Create wallpaper window(s) (kept hidden until a video is loaded so original wallpaper stays visible)
            RebuildWallpaperHosts(reloadVideo: false);

            SetupTrayIcon();
            StartShowUiListener();

            if (!PlaybackEngineAvailable)
            {
                NotifyMissingMediaPlayer();
            }

            // Load last video if available
            if (PlaybackEngineAvailable && !string.IsNullOrEmpty(_config.VideoPath) && File.Exists(_config.VideoPath))
            {
                _hasActiveVideo = true;
                LoadVideoOnAllHosts(_config.VideoPath, startImmediately: true, initialPosition: null);
            }

            // Only create & show Control Panel if NOT --minimized or no video configured
            if (!_startMinimized || string.IsNullOrEmpty(_config.VideoPath) || !File.Exists(_config.VideoPath))
            {
                ShowControlPanel();
            }

            // Listen for Windows Lock / Unlock & Monitor changes (plug/unplug, Portrait/Landscape rotation)
            SystemEvents.SessionSwitch += OnSessionSwitch;
            SystemEvents.DisplaySettingsChanged += OnDisplaySettingsChanged;

            // Event-driven foreground / window resize / minimize hooks
            _winEventDelegate = OnWinEvent;
            _hookForeground = Win32Interop.HookWinEvent(
                Win32Interop.EVENT_SYSTEM_FOREGROUND, Win32Interop.EVENT_SYSTEM_FOREGROUND, _winEventDelegate);
            _hookMoveSize = Win32Interop.HookWinEvent(
                Win32Interop.EVENT_SYSTEM_MOVESIZEEND, Win32Interop.EVENT_SYSTEM_MOVESIZEEND, _winEventDelegate);
            _hookMinimize = Win32Interop.HookWinEvent(
                Win32Interop.EVENT_SYSTEM_MINIMIZESTART, Win32Interop.EVENT_SYSTEM_MINIMIZEEND, _winEventDelegate);

            // Low-frequency fallback timer (2s) for Direct3D exclusive fullscreen & delayed VRAM unload
            _fallbackTimer = new DispatcherTimer(DispatcherPriority.Background)
            {
                Interval = TimeSpan.FromMilliseconds(2000)
            };
            _fallbackTimer.Tick += (s, args) => CheckAutoPauseState();
            _fallbackTimer.Start();

            CheckAutoPauseState();

            if (_startMinimized)
            {
                // Trim initial startup working set once settled
                var trimTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
                trimTimer.Tick += (s, args) =>
                {
                    trimTimer.Stop();
                    Win32Interop.TrimMemory();
                };
                trimTimer.Start();
            }
        }

        private void OnWinEvent(
            IntPtr hWinEventHook, uint eventType, IntPtr hwnd,
            int idObject, int idChild, uint dwEventThread, uint dwmsEventTime)
        {
            if (_isShuttingDown) return;
            Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(CheckAutoPauseState));
        }

        private void SetupTrayIcon()
        {
            _trayStatusItem = new WinForms.ToolStripMenuItem("Status: Ready") { Enabled = false };
            _trayPauseItem = new WinForms.ToolStripMenuItem("Pause", null, (s, e) => ToggleManualPause());

            var menu = new WinForms.ContextMenuStrip();
            menu.Items.Add(_trayStatusItem);
            menu.Items.Add(new WinForms.ToolStripSeparator());
            menu.Items.Add("Open LiteWall...", null, (s, e) => ShowControlPanel());
            menu.Items.Add("Choose Video...", null, (s, e) => PickVideoFromTray());
            menu.Items.Add(_trayPauseItem);
            menu.Items.Add(new WinForms.ToolStripSeparator());
            menu.Items.Add("Uninstall LiteWall...", null, (s, e) => RequestUninstall());
            menu.Items.Add("Quit", null, (s, e) => RequestExit());

            _trayIcon = new WinForms.NotifyIcon
            {
                Icon = LoadTrayIcon(),
                Text = "LiteWall — Live Wallpaper",
                ContextMenuStrip = menu,
                Visible = true
            };
            _trayIcon.MouseClick += (s, e) =>
            {
                if (e.Button == WinForms.MouseButtons.Left)
                    ShowControlPanel();
            };
            _trayIcon.DoubleClick += (s, e) => ShowControlPanel();
        }

        private void StartShowUiListener()
        {
            try
            {
                _showUiEvent = new EventWaitHandle(false, EventResetMode.AutoReset, ShowUiEventName);
                _showUiListenerThread = new Thread(() =>
                {
                    while (!_isShuttingDown)
                    {
                        try
                        {
                            if (_showUiEvent.WaitOne())
                            {
                                if (_isShuttingDown) break;
                                Dispatcher.BeginInvoke(new Action(() =>
                                {
                                    if (_trayIcon != null) _trayIcon.Visible = true;
                                    ShowControlPanel();
                                }));
                            }
                        }
                        catch
                        {
                            break;
                        }
                    }
                })
                {
                    IsBackground = true,
                    Name = "LiteWall_ShowUI_Listener"
                };
                _showUiListenerThread.Start();
            }
            catch { }
        }

        private static Icon LoadTrayIcon()
        {
            try
            {
                string exePath = System.Reflection.Assembly.GetExecutingAssembly().Location;
                var ico = Icon.ExtractAssociatedIcon(exePath);
                if (ico != null) return ico;
            }
            catch { }
            return CreateAppIcon();
        }

        internal static string PlaybackEngineLabel
        {
            get
            {
                if (_instance == null) return "Auto";
                if (_instance._activeVideoEngine == VideoEngineMode.Mpv) return "mpv";
                if (_instance._activeVideoEngine == VideoEngineMode.Wpf)
                    return _instance._nativeFailed ? "WPF (fallback)" : "WPF";
                return "MF / D3D11";
            }
        }

        private bool PlaybackEngineAvailable
        {
            get { return _wmpAvailable || _activeVideoEngine != VideoEngineMode.Wpf; }
        }

        private void NotifyMissingMediaPlayer()
        {
            const string msg =
                "Windows Media Player (wmp.dll) was not found on this PC.\n\n" +
                "This usually happens on Windows N/KN, LTSC, or debloated Windows editions.\n" +
                "How to fix:\n" +
                "1. Open Settings -> System -> Optional features (Windows 11) or Apps -> Optional features (Windows 10).\n" +
                "2. Click 'Add an optional feature' and install 'Windows Media Player Legacy' (or 'Media Feature Pack' on Windows N).\n" +
                "3. Restart your PC and launch LiteWall again.";

            if (!_startMinimized)
            {
                MessageBox.Show(msg, "LiteWall — Windows Media Component Missing",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
            }
            else if (_trayIcon != null)
            {
                _trayIcon.ShowBalloonTip(5000, "LiteWall — Windows Media Player Missing",
                    "Install Windows Media Player Legacy / Media Feature Pack in Windows Optional Features.",
                    WinForms.ToolTipIcon.Warning);
            }
        }

        private HostSlot[] BuildTargetSlots()
        {
            _monitors = Win32Interop.GetActiveMonitors(AppConfig.MaxMonitors, _config.MonitorOrder);
            if (_monitors.Length == 0)
            {
                return new[]
                {
                    new HostSlot
                    {
                        Bounds = WinForms.Screen.PrimaryScreen.Bounds,
                        Orientation = _config.GetOrientation(0),
                        AllowAudio = true
                    }
                };
            }

            if (_config.MonitorMode == MultiMonitorMode.PrimaryOnly || _monitors.Length == 1)
            {
                var primary = _monitors.FirstOrDefault(m => m.IsPrimary) ?? _monitors[0];
                return new[]
                {
                    new HostSlot
                    {
                        Bounds = primary.Bounds,
                        Orientation = _config.GetOrientation(primary.Index),
                        AllowAudio = true
                    }
                };
            }

            if (_config.MonitorMode == MultiMonitorMode.Span)
            {
                return new[]
                {
                    new HostSlot
                    {
                        Bounds = Win32Interop.GetCombinedBounds(_monitors),
                        Orientation = _config.GetOrientation(0),
                        AllowAudio = true
                    }
                };
            }

            // Duplicate mode: up to 4 independent hosts, audio only on primary monitor
            int audioIdx = Array.FindIndex(_monitors, m => m.IsPrimary);
            if (audioIdx < 0) audioIdx = 0;

            var slots = new HostSlot[_monitors.Length];
            for (int i = 0; i < _monitors.Length; i++)
            {
                slots[i] = new HostSlot
                {
                    Bounds = _monitors[i].Bounds,
                    Orientation = _config.GetOrientation(_monitors[i].Index),
                    AllowAudio = (i == audioIdx)
                };
            }
            return slots;
        }

        private bool AreAllHostsAlive()
        {
            if (_wallpapers.Count == 0) return false;
            for (int i = 0; i < _wallpapers.Count; i++)
            {
                if (_wallpapers[i] == null || !_wallpapers[i].IsHostAlive)
                    return false;
            }
            return true;
        }

        private bool AnyHostHasMedia()
        {
            for (int i = 0; i < _wallpapers.Count; i++)
            {
                if (_wallpapers[i] != null && _wallpapers[i].HasMedia)
                    return true;
            }
            return false;
        }

        private bool AnyHostIsPlaying()
        {
            for (int i = 0; i < _wallpapers.Count; i++)
            {
                if (_wallpapers[i] != null && _wallpapers[i].IsPlaying)
                    return true;
            }
            return false;
        }

        private TimeSpan GetBestSavedPosition()
        {
            for (int i = 0; i < _wallpapers.Count; i++)
            {
                if (_wallpapers[i] != null && _wallpapers[i].SavedPosition > TimeSpan.Zero)
                    return _wallpapers[i].SavedPosition;
            }
            return _recoveryPosition;
        }

        private void CloseAllWallpaperHosts()
        {
            for (int i = 0; i < _wallpapers.Count; i++)
            {
                var w = _wallpapers[i];
                if (w == null) continue;
                w.MediaError -= OnMediaError;
                w.HostLost -= OnWallpaperHostLost;
                if (!w.IsClosed)
                {
                    w.CleanShutdown();
                }
            }
            _wallpapers.Clear();
        }

        private VideoEngineMode ResolveEngine(HostSlot[] slots)
        {
            if (_config.VideoEngine == VideoEngineMode.Mpv && MpvEngineManager.IsInstalled)
                return VideoEngineMode.Mpv;
            if (_config.VideoEngine == VideoEngineMode.Wpf || _nativeFailed ||
                _config.RenderMode != DesktopRenderMode.Auto ||
                slots.Any(slot => slot.Orientation == MonitorOrientation.Portrait ||
                                  slot.Orientation == MonitorOrientation.PortraitFlipped))
                return VideoEngineMode.Wpf;
            return VideoEngineMode.Default;
        }

        private void RebuildWallpaperHosts(bool reloadVideo, TimeSpan? resumePosition = null)
        {
            TimeSpan pos = resumePosition ?? GetBestSavedPosition();
            CloseAllWallpaperHosts();

            var slots = BuildTargetSlots();
            _activeMonitorMode = _config.MonitorMode;
            _activeRenderMode = _config.RenderMode;
            _activeVideoEngine = ResolveEngine(slots);
            for (int i = 0; i < slots.Length; i++)
            {
                var slot = slots[i];
                IWallpaperHost w;
                if (_activeVideoEngine == VideoEngineMode.Mpv)
                    w = new MpvWallpaperWindow(slot.Bounds, slot.Orientation, slot.AllowAudio, i);
                else if (_activeVideoEngine == VideoEngineMode.Wpf)
                    w = new WallpaperWindow(slot.Bounds, slot.Orientation, _config.RenderMode, slot.AllowAudio, i);
                else
                    w = new NativeWallpaperWindow(slot.Bounds, slot.Orientation, slot.AllowAudio, i);

                if (w is NativeWallpaperWindow)
                {
                    // Rebuild outside the current playback loop. Ignore callbacks from retired hosts.
                    w.MediaError += message => Dispatcher.BeginInvoke(new Action(() =>
                    {
                        if (_isShuttingDown || !_wallpapers.Contains(w) || !((NativeWallpaperWindow)w).Failed) return;
                        if (!_wmpAvailable) { w.StopAndClear(); OnMediaError(message); return; }
                        LogEvent("MF", "Switching to WPF for this video: " + message);
                        _nativeFailed = true;
                        RebuildWallpaperHosts(true, GetBestSavedPosition());
                        CheckAutoPauseState();
                    }));
                }
                else w.MediaError += OnMediaError;
                w.HostLost += OnWallpaperHostLost;
                _wallpapers.Add(w);
            }

            if (reloadVideo && _hasActiveVideo && !string.IsNullOrEmpty(_config.VideoPath) && File.Exists(_config.VideoPath))
            {
                bool shouldStayUnloaded = _autoPaused && _config.FreeVramOnPause;
                if (shouldStayUnloaded)
                {
                    for (int i = 0; i < _wallpapers.Count; i++)
                        _wallpapers[i].PrepareUnloadedVideo(_config.VideoPath, pos);
                }
                else
                {
                    LoadVideoOnAllHosts(_config.VideoPath, startImmediately: !_manualPaused && !_autoPaused, initialPosition: pos);
                }
            }
        }

        private void LoadVideoOnAllHosts(string path, bool startImmediately, TimeSpan? initialPosition)
        {
            for (int i = 0; i < _wallpapers.Count; i++)
            {
                _wallpapers[i].LoadVideo(path, _config, startImmediately: startImmediately, initialPosition: initialPosition);
            }
        }

        private bool EnsureWallpaperWindows()
        {
            if (!AreAllHostsAlive())
            {
                _recoveryPosition = GetBestSavedPosition();
                RebuildWallpaperHosts(reloadVideo: false);
                return true;
            }
            return false;
        }

        private void OnWallpaperHostLost()
        {
            if (_isShuttingDown) return;
            if (AreAllHostsAlive()) return;
            LogEvent("HostLost", "Wallpaper host window lost — scheduling recovery");
            _recoveryPosition = GetBestSavedPosition();
            ScheduleHostRecovery();
        }

        private void ScheduleHostRecovery()
        {
            if (_isShuttingDown) return;
            if (_recoveryTimer != null && _recoveryTimer.IsEnabled) return;

            _recoveryAttempts = 0;
            if (_recoveryTimer == null)
            {
                _recoveryTimer = new DispatcherTimer(DispatcherPriority.Background)
                {
                    Interval = TimeSpan.FromMilliseconds(1500)
                };
                _recoveryTimer.Tick += OnRecoveryTick;
            }
            _recoveryTimer.Start();
        }

        private void StopHostRecovery()
        {
            if (_recoveryTimer != null)
            {
                _recoveryTimer.Stop();
            }
            _recoveryAttempts = 0;
        }

        private void OnRecoveryTick(object sender, EventArgs e)
        {
            if (_isShuttingDown)
            {
                StopHostRecovery();
                return;
            }

            if (AreAllHostsAlive() && (!_hasActiveVideo || AnyHostHasMedia()))
            {
                StopHostRecovery();
                return;
            }

            _recoveryAttempts++;
            if (Win32Interop.GetDesktopWorkerW() == IntPtr.Zero)
            {
                if (_recoveryAttempts >= 20)
                    StopHostRecovery();
                return;
            }

            StopHostRecovery();
            RecoverWallpaperHosts();
            CheckAutoPauseState();
        }

        private void RecoverWallpaperHosts()
        {
            LogEvent("Recovery", "Rebuilding wallpaper host(s) after host loss");
            RebuildWallpaperHosts(reloadVideo: true, resumePosition: _recoveryPosition);
        }

        private void OnDisplaySettingsChanged(object sender, EventArgs e)
        {
            if (_isShuttingDown) return;
            Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() =>
            {
                if (_isShuttingDown) return;
                ApplyMonitorLayoutChanges();
                if (_controlPanel != null)
                {
                    _controlPanel.RefreshMonitors();
                }
            }));
        }

        private void ApplyMonitorLayoutChanges()
        {
            var slots = BuildTargetSlots();
            if (!AreAllHostsAlive() || slots.Length != _wallpapers.Count ||
                _activeMonitorMode != _config.MonitorMode || _activeRenderMode != _config.RenderMode ||
                _activeVideoEngine != ResolveEngine(slots))
            {
                RebuildWallpaperHosts(reloadVideo: _hasActiveVideo, resumePosition: GetBestSavedPosition());
                Win32Interop.RefreshDesktopWallpaper();
                EvaluatePlaybackState();
                return;
            }

            for (int i = 0; i < _wallpapers.Count; i++)
            {
                _wallpapers[i].UpdateTarget(slots[i].Bounds, slots[i].Orientation, slots[i].AllowAudio, _config);
            }
        }

        private void CheckAutoPauseState()
        {
            if (_isShuttingDown) return;

            bool shouldPause;
            string reason = "";

            if (_sessionLocked)
            {
                shouldPause = true;
                reason = "Screen Locked";
            }
            else if (!_hasActiveVideo && !AnyHostHasMedia())
            {
                shouldPause = false;
            }
            else
            {
                bool checkAllMonitors = _config.MonitorMode != MultiMonitorMode.PrimaryOnly;
                shouldPause = Win32Interop.ShouldAutoPause(_config.AutoPause, _config.PauseOnBattery, checkAllMonitors, out reason);
            }

            if (shouldPause)
            {
                if (!_autoPaused)
                    _autoPauseSince = DateTime.UtcNow;
                _autoPaused = true;
                _autoPauseReason = reason;
            }
            else
            {
                _autoPaused = false;
                _autoPauseReason = "";
                _autoPauseSince = DateTime.MinValue;
            }

            EvaluatePlaybackState();
        }

        private void EvaluatePlaybackState()
        {
            if (_isShuttingDown) return;

            if (!AreAllHostsAlive())
            {
                if (_hasActiveVideo && !string.IsNullOrEmpty(_config.VideoPath) && File.Exists(_config.VideoPath))
                {
                    if (Win32Interop.GetDesktopWorkerW() != IntPtr.Zero)
                    {
                        RecoverWallpaperHosts();
                    }
                    else
                    {
                        ScheduleHostRecovery();
                        UpdateStatusUi("Waiting for Desktop...", false);
                        return;
                    }
                }
                else
                {
                    EnsureWallpaperWindows();
                }
            }

            string statusLabel;
            bool playing = false;

            if (!AnyHostHasMedia())
            {
                statusLabel = PlaybackEngineAvailable ? "No Video Selected" : "WMP Missing";
                for (int i = 0; i < _wallpapers.Count; i++) _wallpapers[i].PauseVideo();
            }
            else if (_manualPaused)
            {
                statusLabel = "Paused";
                for (int i = 0; i < _wallpapers.Count; i++) _wallpapers[i].PauseVideo();
            }
            else if (_autoPaused)
            {
                bool pastDebounce = _autoPauseSince != DateTime.MinValue &&
                                    (DateTime.UtcNow - _autoPauseSince).TotalSeconds >= 1.5;

                if (_config.FreeVramOnPause && pastDebounce)
                {
                    statusLabel = "VRAM Freed (" + _autoPauseReason + ")";
                    for (int i = 0; i < _wallpapers.Count; i++) _wallpapers[i].UnloadForVram();
                }
                else
                {
                    statusLabel = "Auto-Paused (" + _autoPauseReason + ")";
                    for (int i = 0; i < _wallpapers.Count; i++) _wallpapers[i].PauseVideo();
                }
            }
            else
            {
                statusLabel = "Active";
                bool allOk = true;
                for (int i = 0; i < _wallpapers.Count; i++)
                {
                    if (!_wallpapers[i].ResumeVideo(_config))
                        allOk = false;
                }

                if (!allOk)
                {
                    if (_hasActiveVideo && Win32Interop.GetDesktopWorkerW() != IntPtr.Zero)
                    {
                        RecoverWallpaperHosts();
                        playing = AnyHostIsPlaying();
                    }
                    else
                    {
                        ScheduleHostRecovery();
                        statusLabel = "Waiting for Desktop...";
                    }
                }
                else
                {
                    playing = true;
                }
            }

            UpdateStatusUi(statusLabel, playing);
        }

        private void UpdateStatusUi(string statusLabel, bool playing)
        {
            if (!string.Equals(_lastStatusLabel, statusLabel, StringComparison.Ordinal))
            {
                LogEvent("State", statusLabel + " (playing=" + playing + ")");
            }
            _lastStatusLabel = statusLabel;
            _lastIsPlaying = playing;

            if (_controlPanel != null)
            {
                _controlPanel.UpdateStatus(statusLabel, playing, _autoPaused && !_manualPaused, _manualPaused);
                _controlPanel.RefreshGlassBackdrop();
            }

            if (_trayStatusItem != null)
                _trayStatusItem.Text = "Status: " + statusLabel;
            if (_trayPauseItem != null)
                _trayPauseItem.Text = _manualPaused ? "Resume" : "Pause";
            if (_trayIcon != null)
            {
                string tip = "LiteWall: " + statusLabel;
                _trayIcon.Text = tip.Length > 63 ? tip.Substring(0, 60) + "..." : tip;
            }
        }

        private void OnVideoSelected(string path)
        {
            StopHostRecovery();
            bool retryNative = _nativeFailed;
            _nativeFailed = false;
            _config.VideoPath = path;
            ConfigManager.Save(_config);
            if (!string.IsNullOrEmpty(path) && File.Exists(path))
            {
                LibraryManager.AddOrGet(_library, path);
            }
            _manualPaused = false;
            _recoveryPosition = TimeSpan.Zero;
            _hasActiveVideo = !string.IsNullOrEmpty(path) && File.Exists(path);
            if (retryNative) RebuildWallpaperHosts(false);
            else EnsureWallpaperWindows();
            LoadVideoOnAllHosts(path, startImmediately: !_autoPaused, initialPosition: null);
            EvaluatePlaybackState();
        }

        private void OnSettingsChanged()
        {
            if (_config.VideoEngine != VideoEngineMode.Default) _nativeFailed = false;
            ConfigManager.Save(_config);
            ApplyMonitorLayoutChanges();
            CheckAutoPauseState();
        }

        private void ToggleManualPause()
        {
            if (!_hasActiveVideo && !AnyHostHasMedia()) return;
            _manualPaused = !_manualPaused;
            EvaluatePlaybackState();
        }

        private static string FindFfmpegPath()
        {
            try
            {
                string exeDir = Path.GetDirectoryName(System.Reflection.Assembly.GetExecutingAssembly().Location);
                string localFfmpeg = Path.Combine(exeDir, "ffmpeg.exe");
                if (File.Exists(localFfmpeg)) return localFfmpeg;

                string pathEnv = Environment.GetEnvironmentVariable("PATH") ?? "";
                foreach (var dir in pathEnv.Split(';'))
                {
                    string d = dir.Trim();
                    if (string.IsNullOrEmpty(d)) continue;
                    string candidate = Path.Combine(d, "ffmpeg.exe");
                    if (File.Exists(candidate)) return candidate;
                }
            }
            catch { }
            return null;
        }

        private void OptimizeCurrentVideo(string requestedPath)
        {
            if (_isOptimizing) return;
            string srcPath = !string.IsNullOrEmpty(requestedPath) ? requestedPath : _config.VideoPath;
            if (string.IsNullOrEmpty(srcPath) || !File.Exists(srcPath))
            {
                MessageBox.Show("Please select a video before optimizing.", "LiteWall",
                    MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            string ffmpegPath = FindFfmpegPath();
            if (string.IsNullOrEmpty(ffmpegPath))
            {
                MessageBox.Show(
                    "Video optimization requires FFmpeg (optional).\n\n" +
                    "LiteWall plays videos normally without FFmpeg.\n" +
                    "To enable 1-click optimization, install FFmpeg via PowerShell:\n\n" +
                    "winget install Gyan.FFmpeg\n\n" +
                    "Or place ffmpeg.exe in the same folder as LiteWall.exe.",
                    "LiteWall — FFmpeg Not Found",
                    MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            bool stripAudio = _config.IsMuted;
            Rectangle targetBounds = (_config.MonitorMode == MultiMonitorMode.Span && _monitors.Length > 1)
                ? Win32Interop.GetCombinedBounds(_monitors)
                : WinForms.Screen.PrimaryScreen.Bounds;
            int targetW = targetBounds.Width;
            int targetH = targetBounds.Height;
            string targetHeightLabel = targetH + "p";

            int srcW, srcH;
            if (Win32Interop.TryGetVideoResolution(srcPath, out srcW, out srcH) &&
                srcW > 0 && srcH > 0 && srcW <= targetW && srcH <= targetH)
            {
                MessageBox.Show(
                    "This video is already " + srcW + "×" + srcH + " (matches or is below your " + targetHeightLabel + " monitor).\nNo optimization needed.",
                    "LiteWall — Already Optimized",
                    MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            _isOptimizing = true;
            if (_controlPanel != null) _controlPanel.SetOptimizeBusy(true, "Optimizing...");

            // Show live progress popup
            if (_optimizeDialog != null)
            {
                _optimizeDialog.ForceClose();
                _optimizeDialog = null;
            }
            var dlg = new OptimizeProgressDialog(_controlPanel, Path.GetFileName(srcPath), targetHeightLabel);
            dlg.Closed += (s, e) => { if (_optimizeDialog == dlg) _optimizeDialog = null; };
            _optimizeDialog = dlg;
            dlg.Show();

            ThreadPool.QueueUserWorkItem(_ =>
            {
                try
                {
                    string outDir = Path.Combine(
                        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                        "LiteWall", "optimized");
                    Directory.CreateDirectory(outDir);

                    string baseName = Path.GetFileNameWithoutExtension(srcPath);
                    baseName = System.Text.RegularExpressions.Regex.Replace(
                        baseName, @"_\d{3,5}x\d{3,5}_\d+fps$", "", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
                    string outPath = Path.Combine(outDir, baseName + "_" + targetW + "x" + targetH + "_30fps.mp4");
                    bool sameTargetFile = string.Equals(Path.GetFullPath(srcPath), Path.GetFullPath(outPath), StringComparison.OrdinalIgnoreCase);
                    string workPath = sameTargetFile ? (outPath + ".tmp.mp4") : outPath;

                    string audioArgs = stripAudio ? "-an" : "-c:a aac -b:a 128k";
                    string vf = string.Format("scale={0}:{1}:force_original_aspect_ratio=increase,crop={0}:{1},fps=30,format=yuv420p", targetW, targetH);
                    string args = string.Format("-y -i \"{0}\" -vf \"{1}\" -c:v libx264 -preset veryfast -crf 21 -movflags +faststart {2} -progress pipe:1 -nostats \"{3}\"",
                        srcPath, vf, audioArgs, workPath);

                    var psi = new ProcessStartInfo
                    {
                        FileName = ffmpegPath,
                        Arguments = args,
                        UseShellExecute = false,
                        CreateNoWindow = true,
                        RedirectStandardError = true,
                        RedirectStandardOutput = true
                    };

                    double totalDurationSec = 0.0;
                    var durRegex = new System.Text.RegularExpressions.Regex(@"Duration:\s*(\d+):(\d+):(\d+(?:\.\d+)?)");
                    var lastErrLines = new Queue<string>();
                    object errLock = new object();

                    using (var proc = Process.Start(psi))
                    {
                        proc.ErrorDataReceived += (s, ev) =>
                        {
                            if (string.IsNullOrEmpty(ev.Data)) return;
                            if (totalDurationSec <= 0.0)
                            {
                                var m = durRegex.Match(ev.Data);
                                if (m.Success)
                                {
                                    int h, min;
                                    double sec;
                                    if (int.TryParse(m.Groups[1].Value, out h) &&
                                        int.TryParse(m.Groups[2].Value, out min) &&
                                        double.TryParse(m.Groups[3].Value, System.Globalization.NumberStyles.Float,
                                            System.Globalization.CultureInfo.InvariantCulture, out sec))
                                    {
                                        totalDurationSec = h * 3600.0 + min * 60.0 + sec;
                                    }
                                }
                            }
                            lock (errLock)
                            {
                                lastErrLines.Enqueue(ev.Data);
                                if (lastErrLines.Count > 8) lastErrLines.Dequeue();
                            }
                        };
                        proc.BeginErrorReadLine();

                        DateTime lastUiPush = DateTime.MinValue;
                        double lastPct = -1.0;
                        double fallbackPct = 2.0;
                        string line;
                        while ((line = proc.StandardOutput.ReadLine()) != null)
                        {
                            double curSec = -1.0;
                            if (line.StartsWith("out_time_us=", StringComparison.OrdinalIgnoreCase))
                            {
                                long us;
                                if (long.TryParse(line.Substring(12).Trim(), out us) && us >= 0)
                                    curSec = us / 1000000.0;
                            }
                            else if (line.StartsWith("out_time=", StringComparison.OrdinalIgnoreCase))
                            {
                                TimeSpan ts;
                                if (TimeSpan.TryParse(line.Substring(9).Trim(), out ts) && ts.TotalSeconds >= 0)
                                    curSec = ts.TotalSeconds;
                            }

                            if (curSec >= 0.0)
                            {
                                double pct;
                                string statusMsg;
                                if (totalDurationSec > 0.0)
                                {
                                    pct = Math.Max(0.0, Math.Min(99.0, (curSec / totalDurationSec) * 100.0));
                                    var curTs = TimeSpan.FromSeconds(curSec);
                                    var totTs = TimeSpan.FromSeconds(totalDurationSec);
                                    statusMsg = string.Format("Encoding {0}×{1} 30fps • {2:mm\\:ss} / {3:mm\\:ss}",
                                        targetW, targetH, curTs, totTs);
                                }
                                else
                                {
                                    fallbackPct = Math.Min(95.0, fallbackPct + 1.5);
                                    pct = fallbackPct;
                                    statusMsg = string.Format("Encoding {0}×{1} 30fps...", targetW, targetH);
                                }

                                DateTime now = DateTime.UtcNow;
                                if ((now - lastUiPush).TotalMilliseconds >= 80.0 || Math.Abs(pct - lastPct) >= 1.0)
                                {
                                    lastUiPush = now;
                                    lastPct = pct;
                                    double pCopy = pct;
                                    string sCopy = statusMsg;
                                    Dispatcher.BeginInvoke(new Action(() =>
                                    {
                                        if (_optimizeDialog != null)
                                            _optimizeDialog.UpdateProgress(pCopy, sCopy);
                                    }));
                                }
                            }
                        }

                        proc.WaitForExit();
                        if (proc.ExitCode != 0 || !File.Exists(workPath))
                        {
                            string tail = "";
                            lock (errLock) { tail = string.Join(" | ", lastErrLines.ToArray()); }
                            throw new Exception("FFmpeg failed to convert video (exit code " + proc.ExitCode + "). " + tail);
                        }
                    }

                    if (sameTargetFile)
                    {
                        try
                        {
                            if (File.Exists(outPath)) File.Delete(outPath);
                            File.Move(workPath, outPath);
                        }
                        catch
                        {
                            outPath = workPath;
                        }
                    }

                    Dispatcher.BeginInvoke(new Action(() =>
                    {
                        _isOptimizing = false;
                        // Replace original library entry in-place so the optimized video stays a single item (no duplicates)
                        LibraryManager.ReplacePath(_library, srcPath, outPath);
                        OnVideoSelected(outPath);

                        // Clean up old redundant optimized file if srcPath was already inside LiteWall\optimized
                        try
                        {
                            if (!sameTargetFile &&
                                srcPath.StartsWith(outDir, StringComparison.OrdinalIgnoreCase) &&
                                File.Exists(srcPath))
                            {
                                File.Delete(srcPath);
                            }
                        }
                        catch { }

                        if (_controlPanel != null)
                        {
                            _controlPanel.SelectVideoInInspector(outPath);
                            _controlPanel.SyncFromConfig();
                            _controlPanel.SetOptimizeBusy(false);
                        }
                        if (_optimizeDialog != null)
                        {
                            _optimizeDialog.CompleteAndAutoClose(
                                "Done! " + targetW + "×" + targetH + " 30fps wallpaper applied.", 650);
                        }
                        if (_trayIcon != null)
                        {
                            _trayIcon.ShowBalloonTip(3000, "LiteWall — Video Optimized",
                                "Created " + targetW + "x" + targetH + " 30fps copy for lower GPU & VRAM usage.",
                                WinForms.ToolTipIcon.Info);
                        }
                    }));
                }
                catch (Exception ex)
                {
                    LogEvent("Optimize", "FFmpeg failed: " + ex.Message);
                    Dispatcher.BeginInvoke(new Action(() =>
                    {
                        _isOptimizing = false;
                        if (_optimizeDialog != null)
                        {
                            _optimizeDialog.ForceClose();
                            _optimizeDialog = null;
                        }
                        if (_controlPanel != null) _controlPanel.SetOptimizeBusy(false);
                        MessageBox.Show(
                            "Failed to optimize video. Make sure ffmpeg is installed in PATH.\n\nDetails: " + ex.Message,
                            "LiteWall", MessageBoxButton.OK, MessageBoxImage.Warning);
                    }));
                }
            });
        }

        private void PickVideoFromTray()
        {
            var dlg = new OpenFileDialog
            {
                Title = "Select Video for Live Wallpaper",
                Filter = "Video Files (*.mp4;*.wmv;*.mov;*.avi;*.mkv;*.m4v)|*.mp4;*.wmv;*.mov;*.avi;*.mkv;*.m4v|All Files (*.*)|*.*"
            };
            if (dlg.ShowDialog() == true)
            {
                OnVideoSelected(dlg.FileName);
                if (_controlPanel != null) _controlPanel.SyncFromConfig();
            }
        }

        private void ShowControlPanel()
        {
            if (_controlPanel == null)
            {
                _controlPanel = new ControlPanelWindow(
                    _config,
                    _library,
                    OnVideoSelected,
                    OnSettingsChanged,
                    ToggleManualPause,
                    OptimizeCurrentVideo,
                    RequestUninstall,
                    RequestExit,
                    GetPrimaryWallpaperHost);
                _controlPanel.Closed += (s, e) =>
                {
                    _controlPanel = null;
                    if (!_isShuttingDown)
                    {
                        // Destroyed UI -> immediately reclaim RAM
                        Win32Interop.TrimMemory();
                    }
                };
                _controlPanel.UpdateStatus(_lastStatusLabel, _lastIsPlaying, _autoPaused && !_manualPaused, _manualPaused);
                if (_isOptimizing) _controlPanel.SetOptimizeBusy(true, "Optimizing...");
                _controlPanel.Show();
                _controlPanel.Activate();
                _controlPanel.Topmost = true;
                _controlPanel.Topmost = false;
                _controlPanel.Focus();

                if (!PlaybackEngineAvailable) MaybePromptMpvEngine(_controlPanel);
            }
            else
            {
                if (_controlPanel.WindowState == WindowState.Minimized)
                    _controlPanel.WindowState = WindowState.Normal;
                _controlPanel.Activate();
                _controlPanel.Topmost = true;
                _controlPanel.Topmost = false;
                _controlPanel.Focus();
            }
        }

        private void MaybePromptMpvEngine(Window owner)
        {
            if (_config.PromptedMpvEngine || _config.VideoEngine == VideoEngineMode.Mpv || MpvEngineManager.IsInstalled)
                return;
            if (!MpvEngineManager.ShouldRecommendMpvEngine())
                return;

            _config.PromptedMpvEngine = true;
            ConfigManager.Save(_config);

            var prompt = new MpvRecommendDialog(owner, GetWindowsFriendlyVersion());
            if (prompt.ShowDialog() == true && prompt.AcceptedDownload)
            {
                var dlg = new MpvDownloadProgressDialog(owner);
                dlg.Show();
                dlg.StartDownload(
                    () =>
                    {
                        _config.VideoEngine = VideoEngineMode.Mpv;
                        ConfigManager.Save(_config);
                        ApplyMonitorLayoutChanges();
                        if (_controlPanel != null) _controlPanel.SyncFromConfig();
                        MessageBox.Show(owner,
                            "mpv Engine berhasil diunduh dan diaktifkan secara default!",
                            "LiteWall — mpv Engine Ready",
                            MessageBoxButton.OK, MessageBoxImage.Information);
                    },
                    err =>
                    {
                        MessageBox.Show(owner,
                            "Gagal mengunduh mpv Engine:\n" + err + "\n\nKamu bisa mencoba lagi lewat menu Settings.",
                            "LiteWall — Download Failed",
                            MessageBoxButton.OK, MessageBoxImage.Warning);
                    });
            }
        }

        private WallpaperWindow GetPrimaryWallpaperHost()
        {
            for (int i = 0; i < _wallpapers.Count; i++)
            {
                var w = _wallpapers[i] as WallpaperWindow;
                if (w != null && !w.IsClosed && w.HasMedia && !w.IsVramUnloaded && w.IsVisible)
                    return w;
            }
            return null;
        }

        private void OnSessionSwitch(object sender, SessionSwitchEventArgs e)
        {
            if (e.Reason == SessionSwitchReason.SessionLock)
                _sessionLocked = true;
            else if (e.Reason == SessionSwitchReason.SessionUnlock)
                _sessionLocked = false;

            Dispatcher.BeginInvoke(new Action(CheckAutoPauseState));
        }

        private void OnMediaError(string message)
        {
            _hasActiveVideo = false;
            if (_trayIcon != null)
            {
                _trayIcon.ShowBalloonTip(3500, "LiteWall — Playback Error", message, WinForms.ToolTipIcon.Warning);
            }
            EvaluatePlaybackState();
        }

        private void RequestUninstall()
        {
            var confirm = MessageBox.Show(
                "Are you sure you want to uninstall LiteWall?\n\n" +
                "This will cleanly remove:\n" +
                "• Windows Startup autorun entry\n" +
                "• Settings & cache (%AppData%\\LiteWall)\n" +
                "• Desktop shortcut (if present)\n" +
                "• LiteWall.exe itself\n\n" +
                "Your original video files will NOT be deleted.",
                "Uninstall LiteWall",
                MessageBoxButton.YesNo,
                MessageBoxImage.Warning,
                MessageBoxResult.No);

            if (confirm != MessageBoxResult.Yes)
                return;

            // 1. Remove Windows Startup registry entry
            ConfigManager.SetStartup(false);

            // 2. Remove Desktop shortcut if present
            try
            {
                string desktopLnk = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
                    "LiteWall.lnk");
                if (File.Exists(desktopLnk))
                    File.Delete(desktopLnk);
            }
            catch { }

            // 3. Stop media & clean shutdown UI/tray first so files in %AppData%\LiteWall are unlocked
            if (!_isShuttingDown)
            {
                _isShuttingDown = true;
                try { if (_fallbackTimer != null) _fallbackTimer.Stop(); } catch { }
                try { StopHostRecovery(); } catch { }
                try { SystemEvents.SessionSwitch -= OnSessionSwitch; } catch { }
                try { SystemEvents.DisplaySettingsChanged -= OnDisplaySettingsChanged; } catch { }
                try { if (_showUiEvent != null) { _showUiEvent.Set(); _showUiEvent.Dispose(); _showUiEvent = null; } } catch { }
                Win32Interop.UnhookEvent(_hookForeground);
                Win32Interop.UnhookEvent(_hookMoveSize);
                Win32Interop.UnhookEvent(_hookMinimize);

                if (_trayIcon != null)
                {
                    _trayIcon.Visible = false;
                    _trayIcon.Dispose();
                    _trayIcon = null;
                }
                if (_optimizeDialog != null)
                {
                    _optimizeDialog.ForceClose();
                    _optimizeDialog = null;
                }
                if (_controlPanel != null)
                {
                    try { _controlPanel.Close(); } catch { }
                    _controlPanel = null;
                }
                CloseAllWallpaperHosts();
                Win32Interop.RefreshDesktopWallpaper();
            }

            // 4. Delete %AppData%\LiteWall config & optimized cache
            string appDataDir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "LiteWall");
            try
            {
                if (Directory.Exists(appDataDir))
                    Directory.Delete(appDataDir, true);
            }
            catch { }

            MessageBox.Show(
                "LiteWall has been cleanly uninstalled.\nYour static desktop wallpaper has been restored.",
                "LiteWall Uninstalled",
                MessageBoxButton.OK,
                MessageBoxImage.Information);

            // 5. Schedule self-delete of LiteWall.exe (and any leftover %AppData%\LiteWall) right after Shutdown()
            try
            {
                string exePath = System.Reflection.Assembly.GetExecutingAssembly().Location;
                string cmdArgs = string.Format(
                    "/c ping 127.0.0.1 -n 3 > nul & rd /s /q \"{0}\" 2>nul & del /f /q \"{1}\" 2>nul",
                    appDataDir, exePath);

                Process.Start(new ProcessStartInfo
                {
                    FileName = "cmd.exe",
                    Arguments = cmdArgs,
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    WindowStyle = ProcessWindowStyle.Hidden
                });
            }
            catch { }

            Shutdown();
        }

        private void RequestExit()
        {
            if (_isShuttingDown) return;
            _isShuttingDown = true;

            try { if (_fallbackTimer != null) _fallbackTimer.Stop(); } catch { }
            try { StopHostRecovery(); } catch { }
            try { SystemEvents.SessionSwitch -= OnSessionSwitch; } catch { }
            try { SystemEvents.DisplaySettingsChanged -= OnDisplaySettingsChanged; } catch { }
            try { if (_showUiEvent != null) { _showUiEvent.Set(); _showUiEvent.Dispose(); _showUiEvent = null; } } catch { }

            Win32Interop.UnhookEvent(_hookForeground);
            Win32Interop.UnhookEvent(_hookMoveSize);
            Win32Interop.UnhookEvent(_hookMinimize);

            if (_trayIcon != null)
            {
                _trayIcon.Visible = false;
                _trayIcon.Dispose();
                _trayIcon = null;
            }

            if (_controlPanel != null)
            {
                try { _controlPanel.Close(); } catch { }
                _controlPanel = null;
            }

            CloseAllWallpaperHosts();

            // Restore static desktop wallpaper cleanly
            Win32Interop.RefreshDesktopWallpaper();

            Shutdown();
        }

        private void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
        {
            LogCrash("DispatcherUnhandledException", e.Exception, showDialog: true);
            e.Handled = true;
        }

        private static string GetWindowsFriendlyVersion()
        {
            try
            {
                using (var key = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion"))
                {
                    if (key != null)
                    {
                        string product = (key.GetValue("ProductName") as string) ?? "Windows";
                        string displayVer = (key.GetValue("DisplayVersion") as string) ?? (key.GetValue("ReleaseId") as string) ?? "";
                        string build = (key.GetValue("CurrentBuildNumber") as string) ?? "";
                        int buildNum;
                        if (int.TryParse(build, out buildNum) && buildNum >= 22000 && product.Contains("Windows 10"))
                        {
                            product = product.Replace("Windows 10", "Windows 11");
                        }
                        return string.Format("{0} {1} (Build {2})", product, displayVer, build).Trim();
                    }
                }
            }
            catch { }
            return Environment.OSVersion.ToString();
        }

        private static string GetGpuDisplayNames()
        {
            var names = new List<string>();
            try
            {
                using (var baseKey = Registry.LocalMachine.OpenSubKey(
                    @"SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}"))
                {
                    if (baseKey != null)
                    {
                        foreach (var sub in baseKey.GetSubKeyNames())
                        {
                            if (sub.Length != 4) continue;
                            try
                            {
                                using (var sk = baseKey.OpenSubKey(sub))
                                {
                                    if (sk == null) continue;
                                    string desc = sk.GetValue("DriverDesc") as string;
                                    if (!string.IsNullOrWhiteSpace(desc) && !names.Contains(desc))
                                        names.Add(desc.Trim());
                                }
                            }
                            catch { }
                        }
                    }
                }
            }
            catch { }
            return names.Count > 0 ? string.Join(" | ", names.ToArray()) : "(unknown)";
        }

        public static string BuildDiagnosticReport(string source, Exception ex)
        {
            var sb = new StringBuilder();
            sb.AppendLine("### LiteWall Diagnostic Report");
            sb.AppendLine("```text");
            sb.AppendLine("Timestamp    : " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
            sb.AppendLine("Source       : " + (source ?? "UserReport"));
            sb.AppendLine("Version      : " + System.Reflection.Assembly.GetExecutingAssembly().GetName().Version);
            sb.AppendLine("OS           : " + GetWindowsFriendlyVersion());
            sb.AppendLine("GPU          : " + GetGpuDisplayNames());
            sb.AppendLine("Architecture : 64-bit OS=" + Environment.Is64BitOperatingSystem + ", 64-bit Process=" + Environment.Is64BitProcess);
            sb.AppendLine(".NET CLR     : " + Environment.Version);
            sb.AppendLine("WMP Ready    : " + Win32Interop.IsWindowsMediaPlayerAvailable());
            sb.AppendLine("Desktop Host : " + Win32Interop.GetDesktopHostDiagnostics());
            try
            {
                var cfg = ConfigManager.Load();
                sb.AppendLine("Monitor Mode : " + cfg.MonitorMode + " (Engine=" + cfg.VideoEngine + ", MpvInstalled=" + MpvEngineManager.IsInstalled + ", FreeVRAM=" + cfg.FreeVramOnPause + ", AutoPause=" + cfg.AutoPause + ", Glass=" + cfg.EnableGlassmorphism + ", WinTransparency=" + Win32Interop.IsWindowsTransparencyEnabled() + ")");
                if (!string.IsNullOrEmpty(cfg.VideoPath))
                {
                    bool exists = File.Exists(cfg.VideoPath);
                    string vidMeta = Path.GetFileName(cfg.VideoPath) + " (exists=" + exists;
                    if (exists)
                    {
                        try
                        {
                            var fi = new FileInfo(cfg.VideoPath);
                            vidMeta += ", " + (fi.Length / (1024.0 * 1024.0)).ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) + " MB";
                            int vw, vh;
                            if (Win32Interop.TryGetVideoResolution(cfg.VideoPath, out vw, out vh))
                                vidMeta += ", " + vw + "x" + vh;
                        }
                        catch { }
                    }
                    vidMeta += ")";
                    sb.AppendLine("Active Video : " + vidMeta);
                }
                else
                {
                    sb.AppendLine("Active Video : (none)");
                }
            }
            catch { }
            try
            {
                var mons = Win32Interop.GetActiveMonitors(AppConfig.MaxMonitors);
                sb.AppendLine("Monitors     : " + string.Join(" | ", mons.Select(m => m.DisplaySummary)));
            }
            catch { }
            try
            {
                var inst = _instance;
                if (inst != null)
                {
                    sb.AppendLine("Playback     : " + inst._lastStatusLabel + " (isPlaying=" + inst._lastIsPlaying + ", manualPause=" + inst._manualPaused + ", autoPause=" + inst._autoPaused + ")");
                    if (inst._wallpapers.Count > 0)
                    {
                        sb.AppendLine("Host Windows : " + string.Join(" | ", inst._wallpapers.Where(w => w != null).Select(w => w.GetHostDiagnosticSummary())));
                    }
                }
            }
            catch { }

            if (ex != null)
            {
                sb.AppendLine("Exception    : " + ex.ToString());
            }
            else
            {
                try
                {
                    string logPath = Path.Combine(
                        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                        "LiteWall", "crash.log");
                    if (File.Exists(logPath))
                    {
                        string content = File.ReadAllText(logPath, Encoding.UTF8);
                        if (content.Length > 2000)
                            content = "...(truncated)...\n" + content.Substring(content.Length - 2000);
                        sb.AppendLine("--- Recent crash.log ---");
                        sb.AppendLine(content.Trim());
                    }
                    else
                    {
                        sb.AppendLine("Crash Log    : (none)");
                    }
                }
                catch { }
            }

            try
            {
                string[] eventsCopy;
                lock (_eventLogLock) { eventsCopy = _sessionEvents.ToArray(); }
                if (eventsCopy.Length > 0)
                {
                    sb.AppendLine("--- Recent Session Events (" + eventsCopy.Length + ") ---");
                    foreach (var ev in eventsCopy)
                        sb.AppendLine(ev);
                }
            }
            catch { }

            sb.AppendLine("```");
            return sb.ToString();
        }

        public static string SaveDiagnosticReportToFile(string filePath, string source)
        {
            string report = BuildDiagnosticReport(source, null);
            File.WriteAllText(filePath, report, Encoding.UTF8);
            return filePath;
        }

        public static void CopyDiagnosticsAndOpenIssue(string titleHint, string source, Exception ex)
        {
            string report = BuildDiagnosticReport(source, ex);
            try { Clipboard.SetText(report); } catch { }

            string issueTitle = string.IsNullOrWhiteSpace(titleHint)
                ? "[Bug] LiteWall issue"
                : titleHint;
            string prefillBody =
                "**Describe what happened:**\n" +
                "(e.g. wallpaper not showing, audio only, crash on startup, etc.)\n\n" +
                "**Diagnostics (already copied to your clipboard — press Ctrl+V below if truncated):**\n\n" +
                (report.Length <= 1400 ? report : "(Press Ctrl+V here to paste full diagnostics)");

            string url = GitHubNewIssueUrl
                + "?title=" + Uri.EscapeDataString(issueTitle)
                + "&body=" + Uri.EscapeDataString(prefillBody);

            try
            {
                Process.Start(new ProcessStartInfo { FileName = url, UseShellExecute = true });
            }
            catch { }
        }

        public static string WriteCrashLog(string source, Exception ex)
        {
            string logPath = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                "LiteWall", "crash.log");
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(logPath));
                var sb = new StringBuilder();
                sb.AppendLine("============================================================");
                sb.AppendLine(BuildDiagnosticReport(source, ex));
                File.AppendAllText(logPath, sb.ToString(), Encoding.UTF8);
            }
            catch { }
            return logPath;
        }

        private static void LogCrash(string source, Exception ex, bool showDialog)
        {
            string logPath = WriteCrashLog(source, ex);
            if (!showDialog) return;

            try
            {
                string detail = ex != null ? ex.Message : "Unknown error";
                var res = MessageBox.Show(
                    "LiteWall encountered an unexpected error:\n\n" + detail + "\n\n" +
                    "Diagnostics saved to:\n" + logPath + "\n\n" +
                    "Click YES to copy the crash log and open a GitHub Bug Report.",
                    "LiteWall — Error",
                    MessageBoxButton.YesNo,
                    MessageBoxImage.Error,
                    MessageBoxResult.Yes);

                if (res == MessageBoxResult.Yes)
                {
                    CopyDiagnosticsAndOpenIssue("[Crash] " + detail, source, ex);
                }
            }
            catch { }
        }

        private static Icon CreateAppIcon()
        {
            using (var bmp = new Bitmap(32, 32))
            using (var g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                using (var bgBrush = new LinearGradientBrush(
                    new Rectangle(0, 0, 32, 32),
                    Color.FromArgb(37, 99, 235),
                    Color.FromArgb(16, 185, 129),
                    45f))
                {
                    g.FillEllipse(bgBrush, 1, 1, 30, 30);
                }

                var tri = new[]
                {
                    new System.Drawing.Point(12, 9),
                    new System.Drawing.Point(12, 23),
                    new System.Drawing.Point(24, 16)
                };
                g.FillPolygon(Brushes.White, tri);

                return Icon.FromHandle(bmp.GetHicon());
            }
        }

        [STAThread]
        public static void Main(string[] args)
        {
            AppDomain.CurrentDomain.UnhandledException += (s, ev) =>
            {
                LogCrash("AppDomain.UnhandledException", ev.ExceptionObject as Exception, showDialog: true);
            };
            System.Threading.Tasks.TaskScheduler.UnobservedTaskException += (s, ev) =>
            {
                LogCrash("TaskScheduler.UnobservedTaskException", ev.Exception, showDialog: false);
                ev.SetObserved();
            };

            try
            {
                Win32Interop.EnableDpiAwareness();

                bool createdNew;
                using (var mutex = new Mutex(true, SingleInstanceMutexName, out createdNew))
                {
                    if (!createdNew)
                    {
                        // Signal the already-running instance to immediately open its Control Panel
                        try
                        {
                            using (var showEvt = EventWaitHandle.OpenExisting(ShowUiEventName))
                            {
                                showEvt.Set();
                                return;
                            }
                        }
                        catch
                        {
                            MessageBox.Show(
                                "LiteWall is already running in the System Tray (check the ^ icon on the bottom-right taskbar).",
                                "LiteWall",
                                MessageBoxButton.OK,
                                MessageBoxImage.Information);
                            return;
                        }
                    }

                    bool startMinimized = args != null && args.Any(a => a.Equals("--minimized", StringComparison.OrdinalIgnoreCase));
                    var app = new LiteWallApp(startMinimized);
                    app.Run();
                }
            }
            catch (Exception ex)
            {
                LogCrash("Main", ex, showDialog: true);
            }
        }
    }
}
