using System;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using WinForms = System.Windows.Forms;

namespace LiteWall
{
    public interface IWallpaperHost
    {
        event Action<string> MediaError;
        event Action HostLost;

        bool HasMedia { get; }
        bool IsPlaying { get; }
        bool IsVramUnloaded { get; }
        bool IsClosed { get; }
        bool IsVisible { get; }
        bool IsHostAlive { get; }
        TimeSpan SavedPosition { get; }
        Rectangle TargetBounds { get; }
        MonitorOrientation Orientation { get; }

        string GetHostDiagnosticSummary();
        void PrepareUnloadedVideo(string filePath, TimeSpan savedPosition);
        void LoadVideo(string filePath, AppConfig cfg, bool startImmediately, TimeSpan? initialPosition = null);
        void ApplySettings(AppConfig cfg);
        void PauseVideo();
        void UnloadForVram();
        bool ResumeVideo(AppConfig cfg);
        void StopAndClear();
        void CleanShutdown();
        void UpdateTarget(Rectangle targetBounds, MonitorOrientation orientation, bool allowAudio, AppConfig cfg);
    }

    /// <summary>
    /// Native Win32 + libmpv-2.dll wallpaper host.
    /// Renders directly to a Win32 child HWND inside Progman/WorkerW with D3D11VA hardware decoding —
    /// zero WPF MediaElement, zero SoftwareOnly layered blit, zero flicker on Win11 24H2-26H2+.
    /// </summary>
    public class MpvWallpaperWindow : IWallpaperHost
    {
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr LoadLibrary(string lpFileName);

        [DllImport("libmpv-2.dll", CallingConvention = CallingConvention.Cdecl)]
        private static extern IntPtr mpv_create();

        [DllImport("libmpv-2.dll", CallingConvention = CallingConvention.Cdecl)]
        private static extern int mpv_initialize(IntPtr ctx);

        [DllImport("libmpv-2.dll", CallingConvention = CallingConvention.Cdecl)]
        private static extern void mpv_terminate_destroy(IntPtr ctx);

        [DllImport("libmpv-2.dll", CallingConvention = CallingConvention.Cdecl)]
        private static extern int mpv_set_option_string(IntPtr ctx, byte[] name, byte[] data);

        [DllImport("libmpv-2.dll", CallingConvention = CallingConvention.Cdecl)]
        private static extern int mpv_set_property_string(IntPtr ctx, byte[] name, byte[] data);

        [DllImport("libmpv-2.dll", CallingConvention = CallingConvention.Cdecl)]
        private static extern IntPtr mpv_get_property_string(IntPtr ctx, byte[] name);

        [DllImport("libmpv-2.dll", CallingConvention = CallingConvention.Cdecl)]
        private static extern void mpv_free(IntPtr data);

        [DllImport("libmpv-2.dll", CallingConvention = CallingConvention.Cdecl)]
        private static extern int mpv_command(IntPtr ctx, IntPtr[] args);

        [DllImport("libmpv-2.dll", CallingConvention = CallingConvention.Cdecl)]
        private static extern IntPtr mpv_error_string(int error);

        private static bool _libraryLoaded = false;
        private static readonly object _loadLock = new object();

        private class NativeHostForm : WinForms.Form
        {
            private const int WS_EX_TOOLWINDOW = 0x00000080;
            private const int WS_EX_NOACTIVATE = 0x08000000;
            private const int WM_DESTROY = 0x0002;
            private const int WM_NCHITTEST = 0x0084;
            private const int HTTRANSPARENT = -1;

            public event Action NativeDestroyed;

            public NativeHostForm()
            {
                FormBorderStyle = WinForms.FormBorderStyle.None;
                ShowInTaskbar = false;
                StartPosition = WinForms.FormStartPosition.Manual;
                BackColor = Color.Black;
                DoubleBuffered = false;
            }

            protected override bool ShowWithoutActivation { get { return true; } }

            protected override WinForms.CreateParams CreateParams
            {
                get
                {
                    var cp = base.CreateParams;
                    cp.ExStyle |= WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE;
                    return cp;
                }
            }

            protected override void WndProc(ref WinForms.Message m)
            {
                if (m.Msg == WM_NCHITTEST)
                {
                    m.Result = new IntPtr(HTTRANSPARENT);
                    return;
                }
                if (m.Msg == WM_DESTROY)
                {
                    var h = NativeDestroyed;
                    if (h != null) h();
                }
                base.WndProc(ref m);
            }
        }

        private readonly string _title;
        private readonly NativeHostForm _form;
        private IntPtr _hwnd = IntPtr.Zero;
        private IntPtr _workerW = IntPtr.Zero;
        private IntPtr _mpv = IntPtr.Zero;
        private Rectangle _targetBounds;
        private MonitorOrientation _orientation;
        private bool _allowAudio;
        private bool _usingOverlayFallback = false;
        private bool _isPlaying = false;
        private bool _hasMedia = false;
        private bool _isVramUnloaded = false;
        private bool _isClosed = false;
        private string _currentVideoPath = "";
        private TimeSpan _savedPosition = TimeSpan.Zero;
        private string _lastAttachLog = null;

        public event Action<string> MediaError;
        public event Action HostLost;

        public bool HasMedia { get { return _hasMedia; } }
        public bool IsPlaying { get { return _isPlaying; } }
        public bool IsVramUnloaded { get { return _isVramUnloaded; } }
        public bool IsClosed { get { return _isClosed; } }
        public bool IsVisible { get { return !_isClosed && _form != null && _form.Visible; } }
        public TimeSpan SavedPosition { get { return _savedPosition; } }
        public Rectangle TargetBounds { get { return _targetBounds; } }
        public MonitorOrientation Orientation { get { return _orientation; } }

        public bool IsHostAlive
        {
            get
            {
                if (_isClosed || _form == null || _form.IsDisposed) return false;
                if (_hwnd != IntPtr.Zero && !Win32Interop.IsValidWindow(_hwnd))
                    return false;
                return true;
            }
        }

        public MpvWallpaperWindow(Rectangle targetBounds, MonitorOrientation orientation, bool allowAudio, int slotIndex)
        {
            _targetBounds = targetBounds;
            _orientation = orientation;
            _allowAudio = allowAudio;
            _title = slotIndex == 0 ? "LiteWall_MpvHost" : ("LiteWall_MpvHost_" + (slotIndex + 1));

            _form = new NativeHostForm
            {
                Text = _title,
                Bounds = targetBounds
            };
            _form.NativeDestroyed += () =>
            {
                if (!_isClosed)
                {
                    var h = HostLost;
                    if (h != null) h();
                }
            };
            // Force handle creation immediately (keeps form hidden until a video loads)
            _hwnd = _form.Handle;
        }

        private static bool EnsureLibraryLoaded(out string error)
        {
            error = null;
            lock (_loadLock)
            {
                if (_libraryLoaded) return true;
                string dllPath = MpvEngineManager.DllPath;
                if (!File.Exists(dllPath))
                {
                    error = "libmpv-2.dll not found at " + dllPath;
                    return false;
                }
                IntPtr h = LoadLibrary(dllPath);
                if (h == IntPtr.Zero)
                {
                    int winErr = Marshal.GetLastWin32Error();
                    error = "Failed to load libmpv-2.dll (Win32 error " + winErr + ")";
                    return false;
                }
                _libraryLoaded = true;
                return true;
            }
        }

        private bool EnsureMpvInitialized(AppConfig cfg)
        {
            if (_mpv != IntPtr.Zero) return true;

            string loadErr;
            if (!EnsureLibraryLoaded(out loadErr))
            {
                LiteWallApp.LogEvent("MPV", loadErr);
                var h = MediaError;
                if (h != null) h(loadErr);
                return false;
            }

            try
            {
                IntPtr ctx = mpv_create();
                if (ctx == IntPtr.Zero)
                {
                    LiteWallApp.LogEvent("MPV", "mpv_create() returned null");
                    return false;
                }

                SetOption(ctx, "wid", _hwnd.ToInt64().ToString(CultureInfo.InvariantCulture));
                SetOption(ctx, "vo", "gpu");
                SetOption(ctx, "gpu-api", "d3d11");
                SetOption(ctx, "hwdec", "auto-safe");
                SetOption(ctx, "loop-file", "inf");
                SetOption(ctx, "keep-open", "yes");
                SetOption(ctx, "idle", "yes");
                SetOption(ctx, "osd-level", "0");
                SetOption(ctx, "input-default-bindings", "no");
                SetOption(ctx, "input-vo-keyboard", "no");
                SetOption(ctx, "cursor-autohide", "no");
                SetOption(ctx, "force-window", "no");
                SetOption(ctx, "terminal", "no");
                SetOption(ctx, "msg-level", "all=error");

                if (!_allowAudio)
                {
                    SetOption(ctx, "audio", "no");
                }

                int rc = mpv_initialize(ctx);
                if (rc < 0)
                {
                    string msg = GetErrorString(rc);
                    LiteWallApp.LogEvent("MPV", "mpv_initialize failed: " + msg);
                    mpv_terminate_destroy(ctx);
                    var h = MediaError;
                    if (h != null) h("mpv init failed: " + msg);
                    return false;
                }

                _mpv = ctx;
                ApplySettings(cfg);
                LiteWallApp.LogEvent("MPV", _title + " initialized (vo=gpu, d3d11, hwdec=auto-safe)");
                return true;
            }
            catch (Exception ex)
            {
                LiteWallApp.LogEvent("MPV", "Exception initializing mpv: " + ex.Message);
                var h = MediaError;
                if (h != null) h(ex.Message);
                return false;
            }
        }

        private void ApplyDesktopAttachment()
        {
            if (_isClosed || _hwnd == IntPtr.Zero || !Win32Interop.IsValidWindow(_hwnd)) return;

            bool raisedDesktop = Win32Interop.IsRaisedDesktopActive();
            bool iconsHidden = !Win32Interop.IsDesktopIconsVisible();

            if (raisedDesktop && iconsHidden)
            {
                _workerW = IntPtr.Zero;
                _usingOverlayFallback = true;
                Win32Interop.ConfigureUniversalOverlay(_hwnd, _targetBounds);
                LogAttachOnce(string.Format("{0} (mpv) attached Path=UniversalOverlay Bounds={1}x{2}@{3},{4}",
                    _title, _targetBounds.Width, _targetBounds.Height, _targetBounds.Left, _targetBounds.Top));
                return;
            }

            _usingOverlayFallback = false;
            _workerW = Win32Interop.EnsureWindowEmbedded(_hwnd, _targetBounds);
            if (_workerW == IntPtr.Zero)
            {
                _usingOverlayFallback = true;
                Win32Interop.ConfigureUniversalOverlay(_hwnd, _targetBounds);
                LogAttachOnce(_title + " (mpv) WorkerW failed -> UniversalOverlay");
            }
            else
            {
                LogAttachOnce(string.Format("{0} (mpv) attached WorkerW=0x{1:X} Bounds={2}x{3}@{4},{5}",
                    _title, _workerW.ToInt64(), _targetBounds.Width, _targetBounds.Height, _targetBounds.Left, _targetBounds.Top));
            }
        }

        private void LogAttachOnce(string msg)
        {
            if (string.Equals(_lastAttachLog, msg, StringComparison.Ordinal)) return;
            _lastAttachLog = msg;
            LiteWallApp.LogEvent("Attach", msg);
        }

        public string GetHostDiagnosticSummary()
        {
            string renderPath = _usingOverlayFallback ? "mpv-Overlay" : "mpv-D3D11";
            IntPtr parent = _hwnd != IntPtr.Zero ? Win32Interop.GetWindowParent(_hwnd) : IntPtr.Zero;
            return string.Format("{0}[Vis={1}, Alive={2}, Playing={3}, VramUnloaded={4}, Path={5}, Parent=0x{6:X}]",
                _title, IsVisible, IsHostAlive, _isPlaying, _isVramUnloaded, renderPath, parent.ToInt64());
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
                _currentVideoPath = Path.GetFullPath(filePath);
                _savedPosition = (initialPosition.HasValue && initialPosition.Value > TimeSpan.Zero)
                    ? initialPosition.Value
                    : TimeSpan.Zero;
                _isVramUnloaded = false;

                if (!_form.Visible) _form.Show();
                ApplyDesktopAttachment();

                if (!EnsureMpvInitialized(cfg))
                {
                    _hasMedia = false;
                    _isPlaying = false;
                    return;
                }

                ApplySettings(cfg);
                SetProperty(_mpv, "pause", startImmediately ? "no" : "yes");
                SendCommand(_mpv, "loadfile", _currentVideoPath, "replace");

                if (_savedPosition > TimeSpan.Zero)
                {
                    SetProperty(_mpv, "start", _savedPosition.TotalSeconds.ToString("0.###", CultureInfo.InvariantCulture));
                }

                _hasMedia = true;
                _isPlaying = startImmediately;
                LiteWallApp.LogEvent("LoadVideo", _title + " (mpv) <- " + Path.GetFileName(_currentVideoPath) + " (start=" + startImmediately + ")");
            }
            catch (Exception ex)
            {
                _hasMedia = false;
                _isPlaying = false;
                LiteWallApp.LogEvent("MPV", "LoadVideo error: " + ex.Message);
                var h = MediaError;
                if (h != null) h(ex.Message);
            }
        }

        public void ApplySettings(AppConfig cfg)
        {
            if (_mpv == IntPtr.Zero) return;
            try
            {
                switch (cfg.Stretch)
                {
                    case VideoStretchMode.Uniform:
                        SetProperty(_mpv, "keepaspect", "yes");
                        SetProperty(_mpv, "panscan", "0.0");
                        break;
                    case VideoStretchMode.Fill:
                        SetProperty(_mpv, "keepaspect", "no");
                        SetProperty(_mpv, "panscan", "0.0");
                        break;
                    default: // UniformToFill
                        SetProperty(_mpv, "keepaspect", "yes");
                        SetProperty(_mpv, "panscan", "1.0");
                        break;
                }

                bool effectiveMute = cfg.IsMuted || !_allowAudio;
                SetProperty(_mpv, "mute", effectiveMute ? "yes" : "no");
                int vol = (int)Math.Round((effectiveMute ? 0.0 : cfg.Volume) * 100.0);
                SetProperty(_mpv, "volume", Math.Max(0, Math.Min(100, vol)).ToString(CultureInfo.InvariantCulture));

                string rot = "0";
                if (_orientation == MonitorOrientation.Portrait) rot = "90";
                else if (_orientation == MonitorOrientation.PortraitFlipped) rot = "270";
                SetProperty(_mpv, "video-rotate", rot);
            }
            catch { }
        }

        public void PauseVideo()
        {
            if (!_hasMedia || !_isPlaying || _mpv == IntPtr.Zero) return;
            try
            {
                SetProperty(_mpv, "pause", "yes");
                _isPlaying = false;
            }
            catch { }
        }

        public void UnloadForVram()
        {
            if (_isClosed || !_hasMedia || _isVramUnloaded) return;
            try
            {
                if (_mpv != IntPtr.Zero)
                {
                    _savedPosition = GetCurrentPosition();
                    SendCommand(_mpv, "stop");
                }
                _isPlaying = false;
                _isVramUnloaded = true;
                if (!_isClosed && _form.Visible) _form.Hide();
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
                    if (!_form.Visible) _form.Show();
                    ApplyDesktopAttachment();
                    if (!EnsureMpvInitialized(cfg)) return false;

                    ApplySettings(cfg);
                    SetProperty(_mpv, "pause", "no");
                    SendCommand(_mpv, "loadfile", _currentVideoPath, "replace");
                    if (_savedPosition > TimeSpan.Zero)
                    {
                        SetProperty(_mpv, "time-pos", _savedPosition.TotalSeconds.ToString("0.###", CultureInfo.InvariantCulture));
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
                if (_usingOverlayFallback)
                    ApplyDesktopAttachment();
                else if (!Win32Interop.IsValidWindow(_workerW) || Win32Interop.GetWindowParent(_hwnd) != _workerW)
                    ApplyDesktopAttachment();
            }

            if (_isPlaying) return true;
            try
            {
                if (_mpv != IntPtr.Zero)
                {
                    SetProperty(_mpv, "pause", "no");
                    _isPlaying = true;
                }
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
                if (_mpv != IntPtr.Zero)
                    SendCommand(_mpv, "stop");
            }
            catch { }
            _hasMedia = false;
            _isPlaying = false;
            _isVramUnloaded = false;
            _currentVideoPath = "";
            _savedPosition = TimeSpan.Zero;
            if (!_isClosed && _form != null && _form.Visible)
            {
                _form.Hide();
                Win32Interop.RefreshDesktopWallpaper();
            }
        }

        public void UpdateTarget(Rectangle targetBounds, MonitorOrientation orientation, bool allowAudio, AppConfig cfg)
        {
            _targetBounds = targetBounds;
            _orientation = orientation;
            _allowAudio = allowAudio;
            ApplyDesktopAttachment();
            ApplySettings(cfg);
        }

        public void CleanShutdown()
        {
            if (_isClosed) return;
            _isClosed = true;
            try
            {
                if (_mpv != IntPtr.Zero)
                {
                    mpv_terminate_destroy(_mpv);
                    _mpv = IntPtr.Zero;
                }
            }
            catch { }
            try
            {
                if (_form != null && !_form.IsDisposed)
                {
                    _form.Hide();
                    _form.Close();
                    _form.Dispose();
                }
            }
            catch { }
        }

        private TimeSpan GetCurrentPosition()
        {
            if (_mpv == IntPtr.Zero) return _savedPosition;
            IntPtr ptr = IntPtr.Zero;
            try
            {
                ptr = mpv_get_property_string(_mpv, ToUtf8("time-pos"));
                if (ptr == IntPtr.Zero) return _savedPosition;
                string val = PtrToUtf8(ptr);
                double sec;
                if (double.TryParse(val, NumberStyles.Float, CultureInfo.InvariantCulture, out sec) && sec >= 0)
                    return TimeSpan.FromSeconds(sec);
            }
            catch { }
            finally
            {
                if (ptr != IntPtr.Zero) { try { mpv_free(ptr); } catch { } }
            }
            return _savedPosition;
        }

        private static byte[] ToUtf8(string s)
        {
            int len = Encoding.UTF8.GetByteCount(s ?? "");
            byte[] buf = new byte[len + 1];
            if (len > 0) Encoding.UTF8.GetBytes(s, 0, s.Length, buf, 0);
            buf[len] = 0;
            return buf;
        }

        private static string PtrToUtf8(IntPtr ptr)
        {
            if (ptr == IntPtr.Zero) return "";
            int len = 0;
            while (Marshal.ReadByte(ptr, len) != 0) len++;
            if (len == 0) return "";
            byte[] buf = new byte[len];
            Marshal.Copy(ptr, buf, 0, len);
            return Encoding.UTF8.GetString(buf);
        }

        private static string GetErrorString(int rc)
        {
            try { return PtrToUtf8(mpv_error_string(rc)); }
            catch { return "error " + rc; }
        }

        private static void SetOption(IntPtr ctx, string name, string val)
        {
            mpv_set_option_string(ctx, ToUtf8(name), ToUtf8(val));
        }

        private static void SetProperty(IntPtr ctx, string name, string val)
        {
            mpv_set_property_string(ctx, ToUtf8(name), ToUtf8(val));
        }

        private static void SendCommand(IntPtr ctx, params string[] command)
        {
            var ptrs = new IntPtr[command.Length + 1];
            try
            {
                for (int i = 0; i < command.Length; i++)
                {
                    byte[] utf8 = ToUtf8(command[i]);
                    IntPtr p = Marshal.AllocHGlobal(utf8.Length);
                    Marshal.Copy(utf8, 0, p, utf8.Length);
                    ptrs[i] = p;
                }
                ptrs[command.Length] = IntPtr.Zero;
                mpv_command(ctx, ptrs);
            }
            finally
            {
                for (int i = 0; i < command.Length; i++)
                {
                    if (ptrs[i] != IntPtr.Zero) Marshal.FreeHGlobal(ptrs[i]);
                }
            }
        }
    }
}
