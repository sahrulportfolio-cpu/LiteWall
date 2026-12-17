using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Threading;
using Microsoft.Win32;
using WinForms = System.Windows.Forms;

namespace LiteWall
{
    public class LiteWallApp : Application
    {
        private AppConfig _config;
        private WallpaperWindow _wallpaper;
        private ControlPanelWindow _controlPanel; // Lazy-loaded & destroyed on close to save RAM
        private WinForms.NotifyIcon _trayIcon;
        private WinForms.ToolStripMenuItem _trayStatusItem;
        private WinForms.ToolStripMenuItem _trayPauseItem;
        private DispatcherTimer _fallbackTimer;
        private DispatcherTimer _recoveryTimer;
        private int _recoveryAttempts = 0;
        private TimeSpan _recoveryPosition = TimeSpan.Zero;
        private bool _hasActiveVideo = false;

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

        private string _lastStatusLabel = "Siap";
        private bool _lastIsPlaying = false;

        public LiteWallApp(bool startMinimized)
        {
            _startMinimized = startMinimized;
            ShutdownMode = ShutdownMode.OnExplicitShutdown;
        }

        protected override void OnStartup(StartupEventArgs e)
        {
            base.OnStartup(e);

            _config = ConfigManager.Load();

            // Create wallpaper window (kept hidden until a video is loaded so original wallpaper stays visible)
            CreateWallpaperWindow();

            SetupTrayIcon();
            StartShowUiListener();

            // Load last video if available
            if (!string.IsNullOrEmpty(_config.VideoPath) && File.Exists(_config.VideoPath))
            {
                _hasActiveVideo = true;
                _wallpaper.LoadVideo(_config.VideoPath, _config, startImmediately: true);
            }

            // Only create & show Control Panel if NOT --minimized or no video configured
            if (!_startMinimized || string.IsNullOrEmpty(_config.VideoPath) || !File.Exists(_config.VideoPath))
            {
                ShowControlPanel();
            }

            // Listen for Windows Lock / Unlock
            SystemEvents.SessionSwitch += OnSessionSwitch;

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
            _trayStatusItem = new WinForms.ToolStripMenuItem("Status: Siap") { Enabled = false };
            _trayPauseItem = new WinForms.ToolStripMenuItem("Pause", null, (s, e) => ToggleManualPause());

            var menu = new WinForms.ContextMenuStrip();
            menu.Items.Add(_trayStatusItem);
            menu.Items.Add(new WinForms.ToolStripSeparator());
            menu.Items.Add("Buka Pengaturan...", null, (s, e) => ShowControlPanel());
            menu.Items.Add("Pilih Video...", null, (s, e) => PickVideoFromTray());
            menu.Items.Add(_trayPauseItem);
            menu.Items.Add(new WinForms.ToolStripSeparator());
            menu.Items.Add("Uninstall LiteWall...", null, (s, e) => RequestUninstall());
            menu.Items.Add("Keluar", null, (s, e) => RequestExit());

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

        private void CreateWallpaperWindow()
        {
            if (_wallpaper != null)
            {
                _wallpaper.MediaError -= OnMediaError;
                _wallpaper.HostLost -= OnWallpaperHostLost;
                if (!_wallpaper.IsClosed)
                {
                    _wallpaper.CleanShutdown();
                }
            }

            _wallpaper = new WallpaperWindow();
            _wallpaper.MediaError += OnMediaError;
            _wallpaper.HostLost += OnWallpaperHostLost;
        }

        private bool EnsureWallpaperWindow()
        {
            if (_wallpaper == null || !_wallpaper.IsHostAlive)
            {
                if (_wallpaper != null && _wallpaper.SavedPosition > TimeSpan.Zero)
                    _recoveryPosition = _wallpaper.SavedPosition;
                CreateWallpaperWindow();
                return true;
            }
            return false;
        }

        private void OnWallpaperHostLost()
        {
            if (_isShuttingDown) return;
            if (_wallpaper != null && _wallpaper.IsHostAlive) return;
            if (_wallpaper != null && _wallpaper.SavedPosition > TimeSpan.Zero)
                _recoveryPosition = _wallpaper.SavedPosition;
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

            if (_wallpaper != null && _wallpaper.IsHostAlive && (!_hasActiveVideo || _wallpaper.HasMedia))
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
            RecoverWallpaperHost();
            CheckAutoPauseState();
        }

        private void RecoverWallpaperHost()
        {
            CreateWallpaperWindow();
            if (!_hasActiveVideo || string.IsNullOrEmpty(_config.VideoPath) || !File.Exists(_config.VideoPath))
                return;

            bool shouldStayUnloaded = _autoPaused && _config.FreeVramOnPause;
            if (shouldStayUnloaded)
            {
                _wallpaper.PrepareUnloadedVideo(_config.VideoPath, _recoveryPosition);
            }
            else
            {
                _wallpaper.LoadVideo(_config.VideoPath, _config, startImmediately: !_manualPaused && !_autoPaused, initialPosition: _recoveryPosition);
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
                reason = "Layar Terkunci";
            }
            else if (!_hasActiveVideo && (_wallpaper == null || !_wallpaper.HasMedia))
            {
                shouldPause = false;
            }
            else
            {
                shouldPause = Win32Interop.ShouldAutoPause(_config.AutoPause, _config.PauseOnBattery, out reason);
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

            if (_wallpaper == null || !_wallpaper.IsHostAlive)
            {
                if (_hasActiveVideo && !string.IsNullOrEmpty(_config.VideoPath) && File.Exists(_config.VideoPath))
                {
                    if (Win32Interop.GetDesktopWorkerW() != IntPtr.Zero)
                    {
                        RecoverWallpaperHost();
                    }
                    else
                    {
                        ScheduleHostRecovery();
                        UpdateStatusUi("Menunggu Desktop...", false);
                        return;
                    }
                }
                else
                {
                    EnsureWallpaperWindow();
                }
            }

            string statusLabel;
            bool playing = false;

            if (!_wallpaper.HasMedia)
            {
                statusLabel = "Belum ada video";
                _wallpaper.PauseVideo();
            }
            else if (_manualPaused)
            {
                statusLabel = "Paused (Manual)";
                _wallpaper.PauseVideo();
            }
            else if (_autoPaused)
            {
                bool pastDebounce = _autoPauseSince != DateTime.MinValue &&
                                    (DateTime.UtcNow - _autoPauseSince).TotalSeconds >= 1.5;

                if (_config.FreeVramOnPause && pastDebounce)
                {
                    statusLabel = "VRAM Freed (" + _autoPauseReason + ")";
                    _wallpaper.UnloadForVram();
                }
                else
                {
                    statusLabel = "Auto-Paused (" + _autoPauseReason + ")";
                    _wallpaper.PauseVideo();
                }
            }
            else
            {
                statusLabel = "Aktif";
                if (!_wallpaper.ResumeVideo(_config))
                {
                    if (_hasActiveVideo && Win32Interop.GetDesktopWorkerW() != IntPtr.Zero)
                    {
                        RecoverWallpaperHost();
                        playing = _wallpaper.IsPlaying;
                    }
                    else
                    {
                        ScheduleHostRecovery();
                        statusLabel = "Menunggu Desktop...";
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
            _lastStatusLabel = statusLabel;
            _lastIsPlaying = playing;

            if (_controlPanel != null)
            {
                _controlPanel.UpdateStatus(statusLabel, playing, _autoPaused && !_manualPaused, _manualPaused);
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
            _config.VideoPath = path;
            ConfigManager.Save(_config);
            _manualPaused = false;
            _recoveryPosition = TimeSpan.Zero;
            _hasActiveVideo = !string.IsNullOrEmpty(path) && File.Exists(path);
            EnsureWallpaperWindow();
            _wallpaper.LoadVideo(path, _config, startImmediately: !_autoPaused);
            EvaluatePlaybackState();
        }

        private void OnSettingsChanged()
        {
            ConfigManager.Save(_config);
            if (_wallpaper != null && _wallpaper.IsHostAlive)
            {
                _wallpaper.ApplySettings(_config);
            }
            CheckAutoPauseState();
        }

        private void ToggleManualPause()
        {
            if (!_hasActiveVideo && (_wallpaper == null || !_wallpaper.HasMedia)) return;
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

        private void OptimizeCurrentVideo()
        {
            if (_isOptimizing) return;
            if (string.IsNullOrEmpty(_config.VideoPath) || !File.Exists(_config.VideoPath))
            {
                MessageBox.Show("Pilih video terlebih dahulu sebelum mengoptimalkan.", "LiteWall",
                    MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            string ffmpegPath = FindFfmpegPath();
            if (string.IsNullOrEmpty(ffmpegPath))
            {
                MessageBox.Show(
                    "Fitur optimasi otomatis membutuhkan FFmpeg (opsional).\n\n" +
                    "LiteWall tetap bisa memutar video kamu secara normal tanpa FFmpeg.\n" +
                    "Jika ingin memakai tombol Optimalkan, pasang FFmpeg lewat Command Prompt/PowerShell:\n\n" +
                    "winget install Gyan.FFmpeg\n\n" +
                    "Atau letakkan file ffmpeg.exe di folder yang sama dengan LiteWall.exe.",
                    "LiteWall — FFmpeg Tidak Ditemukan",
                    MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            _isOptimizing = true;
            if (_controlPanel != null) _controlPanel.SetOptimizeBusy(true, "Mengoptimalkan...");

            string srcPath = _config.VideoPath;
            bool stripAudio = _config.IsMuted;
            var screen = WinForms.Screen.PrimaryScreen.Bounds;
            int targetW = screen.Width;
            int targetH = screen.Height;

            ThreadPool.QueueUserWorkItem(_ =>
            {
                try
                {
                    string outDir = Path.Combine(
                        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                        "LiteWall", "optimized");
                    Directory.CreateDirectory(outDir);

                    string baseName = Path.GetFileNameWithoutExtension(srcPath);
                    string outPath = Path.Combine(outDir, baseName + "_" + targetW + "x" + targetH + "_30fps.mp4");

                    string audioArgs = stripAudio ? "-an" : "-c:a aac -b:a 128k";
                    string vf = string.Format("scale={0}:{1}:force_original_aspect_ratio=increase,crop={0}:{1},fps=30,format=yuv420p", targetW, targetH);
                    string args = string.Format("-y -i \"{0}\" -vf \"{1}\" -c:v libx264 -preset veryfast -crf 21 -movflags +faststart {2} \"{3}\"",
                        srcPath, vf, audioArgs, outPath);

                    var psi = new ProcessStartInfo
                    {
                        FileName = ffmpegPath,
                        Arguments = args,
                        UseShellExecute = false,
                        CreateNoWindow = true,
                        RedirectStandardError = true,
                        RedirectStandardOutput = true
                    };

                    using (var proc = Process.Start(psi))
                    {
                        proc.StandardError.ReadToEnd();
                        proc.WaitForExit();
                        if (proc.ExitCode != 0 || !File.Exists(outPath))
                            throw new Exception("ffmpeg gagal mengonversi video (exit code " + proc.ExitCode + ").");
                    }

                    Dispatcher.BeginInvoke(new Action(() =>
                    {
                        _isOptimizing = false;
                        OnVideoSelected(outPath);
                        if (_controlPanel != null)
                        {
                            _controlPanel.SyncFromConfig();
                            _controlPanel.SetOptimizeBusy(false);
                        }
                        if (_trayIcon != null)
                        {
                            _trayIcon.ShowBalloonTip(3000, "LiteWall — Video Dioptimalkan",
                                "Berhasil dibuat versi " + targetW + "x" + targetH + " 30fps (lebih hemat GPU & VRAM).",
                                WinForms.ToolTipIcon.Info);
                        }
                    }));
                }
                catch (Exception ex)
                {
                    Dispatcher.BeginInvoke(new Action(() =>
                    {
                        _isOptimizing = false;
                        if (_controlPanel != null) _controlPanel.SetOptimizeBusy(false);
                        MessageBox.Show(
                            "Gagal mengoptimalkan video. Pastikan ffmpeg terpasang di PATH.\n\nDetail: " + ex.Message,
                            "LiteWall", MessageBoxButton.OK, MessageBoxImage.Warning);
                    }));
                }
            });
        }

        private void PickVideoFromTray()
        {
            var dlg = new OpenFileDialog
            {
                Title = "Pilih Video untuk Live Wallpaper",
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
                    OnVideoSelected,
                    OnSettingsChanged,
                    ToggleManualPause,
                    OptimizeCurrentVideo,
                    RequestUninstall,
                    RequestExit);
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
                if (_isOptimizing) _controlPanel.SetOptimizeBusy(true, "Mengoptimalkan...");
                _controlPanel.Show();
                _controlPanel.Activate();
                _controlPanel.Topmost = true;
                _controlPanel.Topmost = false;
                _controlPanel.Focus();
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
                _trayIcon.ShowBalloonTip(3500, "LiteWall — Gagal Memutar Video", message, WinForms.ToolTipIcon.Warning);
            }
            EvaluatePlaybackState();
        }

        private void RequestUninstall()
        {
            var confirm = MessageBox.Show(
                "Yakin ingin meng-uninstall LiteWall?\n\n" +
                "Tindakan ini akan membersihkan:\n" +
                "• Autorun dari Windows Startup\n" +
                "• Pengaturan & cache video (%AppData%\\LiteWall)\n" +
                "• Shortcut LiteWall di Desktop (jika ada)\n" +
                "• File LiteWall.exe ini sendiri\n\n" +
                "Video asli milikmu di Downloads/folder lain TIDAK akan dihapus.",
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
                if (_wallpaper != null)
                {
                    _wallpaper.CleanShutdown();
                }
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
                "LiteWall berhasil di-uninstall dengan bersih.\nWallpaper desktop statis kamu sudah dikembalikan.",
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

            if (_wallpaper != null)
            {
                _wallpaper.CleanShutdown();
            }

            // Restore static desktop wallpaper cleanly
            Win32Interop.RefreshDesktopWallpaper();

            Shutdown();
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
                            "LiteWall sudah berjalan di System Tray (cek ikon panah ^ di pojok kanan bawah taskbar).",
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
    }
}
