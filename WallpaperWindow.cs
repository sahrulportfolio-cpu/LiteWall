using System;
using System.Drawing;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using Microsoft.Win32;
using WinForms = System.Windows.Forms;
using WpfBrushes = System.Windows.Media.Brushes;

namespace LiteWall
{
    public class WallpaperWindow : Window, IWallpaperHost
    {
        private readonly MediaElement _media;
        private readonly Grid _rootGrid;
        private IntPtr _hwnd = IntPtr.Zero;
        private IntPtr _workerW = IntPtr.Zero;
        private Rectangle _targetBounds;
        private MonitorOrientation _orientation = MonitorOrientation.Auto;
        private DesktopRenderMode _renderMode = DesktopRenderMode.Auto;
        private bool _usingOverlayFallback = false;
        private bool _usingSoftwareRender = false;
        private string _lastAttachLog = null;
        private bool _allowAudio = true;
        private bool _isPlaying = false;
        private bool _hasMedia = false;
        private bool _isVramUnloaded = false;
        private bool _allowClose = false;
        private bool _isClosed = false;
        private string _currentVideoPath = "";
        private TimeSpan _savedPosition = TimeSpan.Zero;

        public event Action<string> MediaError;
        public event Action HostLost;

        public bool HasMedia { get { return _hasMedia; } }
        public bool IsPlaying { get { return _isPlaying; } }
        public bool IsVramUnloaded { get { return _isVramUnloaded; } }
        public bool IsClosed { get { return _isClosed; } }
        public TimeSpan SavedPosition { get { return _savedPosition; } }
        public Rectangle TargetBounds { get { return _targetBounds; } }
        public MonitorOrientation Orientation { get { return _orientation; } }
        public UIElement VideoVisualRoot { get { return _rootGrid; } }

        public string GetHostDiagnosticSummary()
        {
            string renderPath = _usingOverlayFallback ? "Overlay" : (_usingSoftwareRender ? "SoftwareOnly" : "Hardware");
            IntPtr parent = _hwnd != IntPtr.Zero ? Win32Interop.GetWindowParent(_hwnd) : IntPtr.Zero;
            return string.Format("{0}[Vis={1}, Alive={2}, Playing={3}, VramUnloaded={4}, Path={5}, Parent=0x{6:X}]",
                Title, IsVisible, IsHostAlive, _isPlaying, _isVramUnloaded, renderPath, parent.ToInt64());
        }
        public bool IsHostAlive
        {
            get
            {
                if (_isClosed) return false;
                if (_hwnd != IntPtr.Zero && !Win32Interop.IsValidWindow(_hwnd))
                    return false;
                return true;
            }
        }

        public WallpaperWindow()
            : this(WinForms.Screen.PrimaryScreen.Bounds, MonitorOrientation.Auto, DesktopRenderMode.Auto, true, 0)
        {
        }

        public WallpaperWindow(Rectangle targetBounds, MonitorOrientation orientation, DesktopRenderMode renderMode, bool allowAudio, int slotIndex)
        {
            _targetBounds = targetBounds;
            _orientation = orientation;
            _renderMode = renderMode;
            _allowAudio = allowAudio;

            Title = slotIndex == 0 ? "LiteWall_DesktopHost" : ("LiteWall_DesktopHost_" + (slotIndex + 1));
            WindowStyle = WindowStyle.None;
            ResizeMode = ResizeMode.NoResize;
            ShowInTaskbar = false;
            ShowActivated = false;
            AllowsTransparency = false; // Keep hardware-accelerated Direct3D rendering
            Background = WpfBrushes.Black;
            Left = 0;
            Top = 0;
            Width = SystemParameters.PrimaryScreenWidth;
            Height = SystemParameters.PrimaryScreenHeight;

            _media = new MediaElement
            {
                LoadedBehavior = MediaState.Manual,
                UnloadedBehavior = MediaState.Manual,
                Stretch = Stretch.UniformToFill,
                IsMuted = true,
                Volume = 0.0,
                ScrubbingEnabled = false
            };

            _media.MediaEnded += OnMediaEnded;
            _media.MediaFailed += OnMediaFailed;

            _rootGrid = new Grid
            {
                Background = WpfBrushes.Black,
                ClipToBounds = true
            };
            _rootGrid.Children.Add(_media);
            ApplyOrientationTransform();

            Content = _rootGrid;
            SourceInitialized += OnSourceInitialized;
        }

        private void OnSourceInitialized(object sender, EventArgs e)
        {
            _hwnd = new WindowInteropHelper(this).Handle;
            bool raisedDesktop = Win32Interop.IsRaisedDesktopActive();
            bool autoNeedsOverlay = (_renderMode == DesktopRenderMode.Auto) && raisedDesktop && !Win32Interop.IsDesktopIconsVisible();
            _usingOverlayFallback = (_renderMode == DesktopRenderMode.UniversalOverlay) || autoNeedsOverlay;

            var hwndSource = HwndSource.FromHwnd(_hwnd);
            if (hwndSource != null)
            {
                // On Win11 24H2/25H2/26H2+ Raised Desktop, automatically use SoftwareOnly layered rendering
                // so WPF blits reliably onto the WS_EX_LAYERED Progman child window without D3D9 conflicts.
                if (!_usingOverlayFallback &&
                    (_renderMode == DesktopRenderMode.SafeLayered || (_renderMode == DesktopRenderMode.Auto && raisedDesktop)) &&
                    hwndSource.CompositionTarget != null)
                {
                    hwndSource.CompositionTarget.RenderMode = RenderMode.SoftwareOnly;
                    _usingSoftwareRender = true;
                }
                if (_usingOverlayFallback)
                {
                    hwndSource.AddHook(OverlayWndProc);
                }
            }

            ApplyDesktopAttachment();
            // Re-apply once Show() finishes so WPF never overwrites WS_CHILD / Z-order on Win11 24H2-26H2
            Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Loaded, new Action(ApplyDesktopAttachment));
        }

        private IntPtr OverlayWndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (!_usingOverlayFallback) return IntPtr.Zero;

            if (msg == Win32Interop.WM_WINDOWPOSCHANGING)
            {
                Win32Interop.EnforceBottomZOrder(hwnd, lParam);
            }
            else if (msg == Win32Interop.WM_NCHITTEST)
            {
                handled = true;
                return new IntPtr(Win32Interop.HTTRANSPARENT);
            }
            else if (msg == Win32Interop.WM_MOUSEACTIVATE)
            {
                handled = true;
                return new IntPtr(Win32Interop.MA_NOACTIVATE);
            }
            return IntPtr.Zero;
        }

        private void ApplyDesktopAttachment()
        {
            if (_isClosed || _hwnd == IntPtr.Zero || !Win32Interop.IsValidWindow(_hwnd)) return;

            if (_usingOverlayFallback || _renderMode == DesktopRenderMode.UniversalOverlay)
            {
                _workerW = IntPtr.Zero;
                Win32Interop.ConfigureUniversalOverlay(_hwnd, _targetBounds);
                LogAttachOnce(string.Format("{0} attached Mode={1} Path=UniversalOverlay Bounds={2}x{3}@{4},{5}",
                    Title, _renderMode, _targetBounds.Width, _targetBounds.Height, _targetBounds.Left, _targetBounds.Top));
            }
            else
            {
                _workerW = Win32Interop.EnsureWindowEmbedded(_hwnd, _targetBounds);
                // If desktop shell embedding fails completely (e.g. future Windows shell change),
                // automatically fall back to Universal Overlay so the wallpaper still displays.
                if (_workerW == IntPtr.Zero && _renderMode == DesktopRenderMode.Auto)
                {
                    _usingOverlayFallback = true;
                    var src = HwndSource.FromHwnd(_hwnd);
                    if (src != null) src.AddHook(OverlayWndProc);
                    Win32Interop.ConfigureUniversalOverlay(_hwnd, _targetBounds);
                    LogAttachOnce(Title + " WorkerW failed -> auto-fallback to UniversalOverlay");
                }
                else
                {
                    LogAttachOnce(string.Format("{0} attached Mode={1} Software={2} WorkerW=0x{3:X} Bounds={4}x{5}@{6},{7}",
                        Title, _renderMode, _usingSoftwareRender, _workerW.ToInt64(),
                        _targetBounds.Width, _targetBounds.Height, _targetBounds.Left, _targetBounds.Top));
                }
            }
        }

        private void LogAttachOnce(string message)
        {
            if (string.Equals(_lastAttachLog, message, StringComparison.Ordinal)) return;
            _lastAttachLog = message;
            LiteWallApp.LogEvent("Attach", message);
        }

        private void ApplyOrientationTransform()
        {
            switch (_orientation)
            {
                case MonitorOrientation.Portrait:
                    _media.LayoutTransform = new RotateTransform(90);
                    break;
                case MonitorOrientation.PortraitFlipped:
                    _media.LayoutTransform = new RotateTransform(270);
                    break;
                default:
                    _media.LayoutTransform = Transform.Identity;
                    break;
            }
        }

        public void UpdateTarget(Rectangle targetBounds, MonitorOrientation orientation, bool allowAudio, AppConfig cfg)
        {
            _targetBounds = targetBounds;
            _orientation = orientation;
            _allowAudio = allowAudio;
            ApplyOrientationTransform();
            if (cfg != null)
            {
                ApplySettings(cfg);
            }
            if (!_isClosed && _hwnd != IntPtr.Zero && Win32Interop.IsValidWindow(_hwnd))
            {
                ApplyDesktopAttachment();
            }
        }

        protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
        {
            if (!_allowClose)
            {
                e.Cancel = true;
                return;
            }
            base.OnClosing(e);
        }

        protected override void OnClosed(EventArgs e)
        {
            _isClosed = true;
            _isPlaying = false;
            _hwnd = IntPtr.Zero;
            _workerW = IntPtr.Zero;

            try
            {
                if (_hasMedia && !_isVramUnloaded)
                    _savedPosition = _media.Position;
                _media.Stop();
                _media.Close();
                _media.Source = null;
            }
            catch { }

            base.OnClosed(e);

            if (!_allowClose)
            {
                var handler = HostLost;
                if (handler != null)
                {
                    Dispatcher.BeginInvoke(new Action(handler));
                }
            }
        }

        private void OnMediaEnded(object sender, RoutedEventArgs e)
        {
            if (!_hasMedia || _isClosed) return;
            _media.Position = TimeSpan.Zero;
            if (_isPlaying)
            {
                _media.Play();
            }
        }

        private void OnMediaFailed(object sender, ExceptionRoutedEventArgs e)
        {
            _hasMedia = false;
            _isPlaying = false;
            if (!_isClosed && IsVisible)
            {
                Hide();
                Win32Interop.RefreshDesktopWallpaper();
            }
            string msg = e.ErrorException != null ? e.ErrorException.Message : "Video format is not supported by Windows Media Foundation.";
            LiteWallApp.LogEvent("MediaFailed", Title + ": " + msg);
            var handler = MediaError;
            if (handler != null) handler(msg);
        }

        public void PrepareUnloadedVideo(string filePath, TimeSpan savedPosition)
        {
            if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
            {
                StopAndClear();
                return;
            }
            _currentVideoPath = Path.GetFullPath(filePath);
            _savedPosition = savedPosition > TimeSpan.Zero ? savedPosition : TimeSpan.Zero;
            _hasMedia = true;
            _isPlaying = false;
            _isVramUnloaded = true;
        }

        public void LoadVideo(string filePath, AppConfig cfg, bool startImmediately, TimeSpan? initialPosition = null)
        {
            if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
            {
                StopAndClear();
                return;
            }

            try
            {
                _media.Stop();
                _media.Close();
                _currentVideoPath = Path.GetFullPath(filePath);
                _savedPosition = (initialPosition.HasValue && initialPosition.Value > TimeSpan.Zero)
                    ? initialPosition.Value
                    : TimeSpan.Zero;
                _isVramUnloaded = false;
                ApplySettings(cfg);
                _media.Source = new Uri(_currentVideoPath, UriKind.Absolute);
                _hasMedia = true;
                LiteWallApp.LogEvent("LoadVideo", Title + " <- " + Path.GetFileName(_currentVideoPath) + " (start=" + startImmediately + ")");

                if (!IsVisible)
                {
                    Show();
                }

                if (_hwnd != IntPtr.Zero)
                {
                    ApplyDesktopAttachment();
                }

                if (startImmediately)
                {
                    _media.Play();
                    if (_savedPosition > TimeSpan.Zero)
                    {
                        try { _media.Position = _savedPosition; } catch { }
                    }
                    _isPlaying = true;
                }
                else
                {
                    _media.Play();
                    if (_savedPosition > TimeSpan.Zero)
                    {
                        try { _media.Position = _savedPosition; } catch { }
                    }
                    _media.Pause();
                    _isPlaying = false;
                }
            }
            catch (Exception ex)
            {
                _hasMedia = false;
                _isPlaying = false;
                var handler = MediaError;
                if (handler != null) handler(ex.Message);
            }
        }

        public void ApplySettings(AppConfig cfg)
        {
            switch (cfg.Stretch)
            {
                case VideoStretchMode.Uniform:
                    _media.Stretch = Stretch.Uniform;
                    break;
                case VideoStretchMode.Fill:
                    _media.Stretch = Stretch.Fill;
                    break;
                default:
                    _media.Stretch = Stretch.UniformToFill;
                    break;
            }

            bool effectiveMute = cfg.IsMuted || !_allowAudio;
            _media.IsMuted = effectiveMute;
            _media.Volume = effectiveMute ? 0.0 : cfg.Volume;
            ApplyOrientationTransform();
        }

        public void PauseVideo()
        {
            if (!_hasMedia || !_isPlaying) return;
            try
            {
                _media.Pause();
                _isPlaying = false;
            }
            catch { }
        }

        public void UnloadForVram()
        {
            if (_isClosed || !_hasMedia || _isVramUnloaded) return;
            try
            {
                _savedPosition = _media.Position;
                _media.Stop();
                _media.Close();
                _media.Source = null;
                _isPlaying = false;
                _isVramUnloaded = true;
                if (!_isClosed && IsVisible) Hide();
                Win32Interop.TrimMemory();
            }
            catch { }
        }

        public bool ResumeVideo(AppConfig cfg)
        {
            if (!_hasMedia) return true;
            if (!IsHostAlive) return false;

            if (_isVramUnloaded)
            {
                if (string.IsNullOrEmpty(_currentVideoPath) || !File.Exists(_currentVideoPath))
                    return true;

                try
                {
                    ApplySettings(cfg);
                    _media.Source = new Uri(_currentVideoPath, UriKind.Absolute);
                    if (!IsVisible)
                    {
                        Show();
                    }
                    if (_hwnd != IntPtr.Zero)
                    {
                        ApplyDesktopAttachment();
                    }
                    _media.Play();
                    if (_savedPosition > TimeSpan.Zero)
                    {
                        try { _media.Position = _savedPosition; } catch { }
                    }
                    _isVramUnloaded = false;
                    _isPlaying = true;
                    return true;
                }
                catch
                {
                    return false;
                }
            }

            if (_hwnd != IntPtr.Zero)
            {
                if (_usingOverlayFallback || _renderMode == DesktopRenderMode.UniversalOverlay)
                {
                    ApplyDesktopAttachment();
                }
                else if (!Win32Interop.IsValidWindow(_workerW) || Win32Interop.GetWindowParent(_hwnd) != _workerW)
                {
                    ApplyDesktopAttachment();
                }
            }

            if (_isPlaying) return true;
            try
            {
                _media.Play();
                _isPlaying = true;
                return true;
            }
            catch
            {
                return false;
            }
        }

        public void StopAndClear()
        {
            try
            {
                _media.Stop();
                _media.Close();
                _media.Source = null;
            }
            catch { }
            _hasMedia = false;
            _isPlaying = false;
            _isVramUnloaded = false;
            _currentVideoPath = "";
            _savedPosition = TimeSpan.Zero;
            if (!_isClosed && IsVisible)
            {
                Hide();
                Win32Interop.RefreshDesktopWallpaper();
            }
        }

        public void CleanShutdown()
        {
            _allowClose = true;
            StopAndClear();
            if (!_isClosed)
            {
                try { Hide(); } catch { }
                try { Close(); } catch { }
            }
        }
    }
}
