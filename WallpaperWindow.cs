using System;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using Microsoft.Win32;

namespace LiteWall
{
    public class WallpaperWindow : Window
    {
        private readonly MediaElement _media;
        private IntPtr _hwnd = IntPtr.Zero;
        private IntPtr _workerW = IntPtr.Zero;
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
        {
            Title = "LiteWall_DesktopHost";
            WindowStyle = WindowStyle.None;
            ResizeMode = ResizeMode.NoResize;
            ShowInTaskbar = false;
            ShowActivated = false;
            AllowsTransparency = false; // Keep hardware-accelerated Direct3D rendering
            Background = Brushes.Black;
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

            Content = _media;
            SourceInitialized += OnSourceInitialized;
            SystemEvents.DisplaySettingsChanged += OnDisplaySettingsChanged;
        }

        private void OnSourceInitialized(object sender, EventArgs e)
        {
            _hwnd = new WindowInteropHelper(this).Handle;
            _workerW = Win32Interop.EnsureWindowEmbedded(_hwnd);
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
            SystemEvents.DisplaySettingsChanged -= OnDisplaySettingsChanged;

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

        private void OnDisplaySettingsChanged(object sender, EventArgs e)
        {
            Dispatcher.BeginInvoke(new Action(() =>
            {
                if (_isClosed) return;
                if (_hwnd != IntPtr.Zero && Win32Interop.IsValidWindow(_hwnd))
                {
                    _workerW = Win32Interop.EnsureWindowEmbedded(_hwnd);
                }
            }));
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
            string msg = e.ErrorException != null ? e.ErrorException.Message : "Format video tidak didukung Windows Media Foundation.";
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

                if (!IsVisible)
                {
                    Show();
                }

                if (_hwnd != IntPtr.Zero)
                {
                    _workerW = Win32Interop.EnsureWindowEmbedded(_hwnd);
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

            _media.IsMuted = cfg.IsMuted;
            _media.Volume = cfg.IsMuted ? 0.0 : cfg.Volume;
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
                        _workerW = Win32Interop.EnsureWindowEmbedded(_hwnd);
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

            if (_hwnd != IntPtr.Zero &&
                (!Win32Interop.IsValidWindow(_workerW) || Win32Interop.GetWindowParent(_hwnd) != _workerW))
            {
                _workerW = Win32Interop.EnsureWindowEmbedded(_hwnd);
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
            SystemEvents.DisplaySettingsChanged -= OnDisplaySettingsChanged;
            StopAndClear();
            if (!_isClosed)
            {
                try { Hide(); } catch { }
                try { Close(); } catch { }
            }
        }
    }
}
