using System;
using System.Drawing;
using System.IO;
using System.Windows.Threading;

namespace LiteWall
{
    internal sealed class NativeWallpaperWindow : IWallpaperHost
    {
        readonly NativeHostForm form;
        readonly IntPtr hwnd;
        readonly DispatcherTimer startup = new DispatcherTimer { Interval = TimeSpan.FromSeconds(12) };
        IntPtr host;
        NativePlayer player;
        AppConfig config;
        bool audio, overlay, ready, failed, firstFrame;
        string path;
        TimeSpan saved;

        public event Action<string> MediaError;
        public event Action HostLost;
        internal bool Failed { get { return failed; } }
        public bool HasMedia { get; private set; }
        public bool IsPlaying { get; private set; }
        public bool IsVramUnloaded { get; private set; }
        public bool IsClosed { get; private set; }
        public bool IsVisible { get { return !IsClosed && form.Visible; } }
        public bool IsHostAlive { get { return !IsClosed && !form.IsDisposed && Win32Interop.IsValidWindow(hwnd); } }
        public Rectangle TargetBounds { get; private set; }
        public MonitorOrientation Orientation { get; private set; }
        public TimeSpan SavedPosition
        {
            get
            {
                if (player != null && ready)
                {
                    try
                    {
                        double seconds = player.Position;
                        if (seconds >= 0 && seconds < TimeSpan.MaxValue.TotalSeconds)
                            return TimeSpan.FromSeconds(seconds);
                    }
                    catch { }
                }
                return saved;
            }
        }

        public NativeWallpaperWindow(Rectangle bounds, MonitorOrientation orientation, bool allowAudio, int index)
        {
            TargetBounds = bounds;
            Orientation = orientation;
            audio = allowAudio;
            form = new NativeHostForm { Text = "LiteWall_MF_" + index, Bounds = bounds };
            hwnd = form.Handle;
            form.NativeDestroyed += () => {
                if (!IsClosed && HostLost != null)
                    Dispatcher.CurrentDispatcher.BeginInvoke(new Action(() => {
                        if (!IsClosed && HostLost != null) HostLost();
                    }));
            };
            startup.Tick += (s,e) => Fail("No video frame within 12 seconds");
        }

        public string GetHostDiagnosticSummary()
        {
            return string.Format("{0}[MF/D3D11, Visible={1}, Playing={2}, FirstFrame={3}, Unloaded={4}, Overlay={5}, Parent=0x{6:X}]",
                form.Text, IsVisible, IsPlaying, firstFrame, IsVramUnloaded, overlay, Win32Interop.GetWindowParent(hwnd).ToInt64());
        }

        void Attach()
        {
            overlay = Win32Interop.IsRaisedDesktopActive() && !Win32Interop.IsDesktopIconsVisible();
            if (overlay) Win32Interop.ConfigureUniversalOverlay(hwnd, TargetBounds);
            else
            {
                host = Win32Interop.EnsureWindowEmbedded(hwnd, TargetBounds);
                if (host == IntPtr.Zero) throw new InvalidOperationException("Desktop attachment failed");
            }
        }

        void Fail(string message)
        {
            if (failed || IsClosed) return;
            failed = true;
            startup.Stop();
            IsPlaying = false;
            LiteWallApp.LogEvent("MF", message);
            if (MediaError != null) MediaError(message);
        }

        void Release()
        {
            startup.Stop();
            if (player != null) player.Dispose();
            player = null;
            ready = firstFrame = IsPlaying = false;
        }

        public void PrepareUnloadedVideo(string filePath, TimeSpan position)
        {
            Release();
            path = filePath;
            saved = position;
            HasMedia = IsVramUnloaded = true;
            failed = false;
        }

        public void LoadVideo(string filePath, AppConfig cfg, bool startImmediately, TimeSpan? initialPosition = null)
        {
            if (!File.Exists(filePath)) { StopAndClear(); return; }
            PrepareUnloadedVideo(Path.GetFullPath(filePath), initialPosition ?? TimeSpan.Zero);
            config = cfg;
            try
            {
                if (!form.Visible) form.Show();
                Attach();
                player = new NativePlayer(hwnd);
                player.Changed += OnEvent;
                player.Audio(!audio || cfg.IsMuted, cfg.Volume);
                player.Open(path);
                IsVramUnloaded = false;
                if (startImmediately) Start();
                LiteWallApp.LogEvent("MF", "Opened " + Path.GetFileName(path) + " via D3D11");
            }
            catch (Exception ex) { Fail(ex.Message); }
        }

        void OnEvent(uint code, uint detail)
        {
            if (failed || player == null) return;
            try
            {
                if (code == 5) { Fail("Media Engine error 0x" + detail.ToString("X8")); return; }
                if (code == 10 && !ready)
                {
                    ready = true;
                    if (saved > TimeSpan.Zero) player.Seek(saved.TotalSeconds);
                }
                if (code == 1009)
                {
                    firstFrame = true;
                    startup.Stop();
                    LiteWallApp.LogEvent("MF", "First frame ready");
                }
                if (ready && (code == 10 || code == 1000 || code == 1009)) Resize();
            }
            catch (Exception ex) { Fail(ex.Message); }
        }

        void Resize() { player.Resize(TargetBounds.Width, TargetBounds.Height, config.Stretch); }

        public void ApplySettings(AppConfig cfg)
        {
            config = cfg;
            if (player == null || failed) return;
            try
            {
                player.Audio(!audio || cfg.IsMuted, cfg.Volume);
                if (ready) Resize();
            }
            catch (Exception ex) { Fail(ex.Message); }
        }

        void Start()
        {
            player.Play();
            IsPlaying = true;
            if (!firstFrame) startup.Start();
        }

        public void PauseVideo()
        {
            if (!IsPlaying) return;
            try { startup.Stop(); player.Pause(); IsPlaying = false; }
            catch (Exception ex) { Fail(ex.Message); }
        }

        public void UnloadForVram()
        {
            if (!HasMedia || IsVramUnloaded || failed) return;
            saved = SavedPosition;
            Release();
            IsVramUnloaded = true;
            if (form.Visible) form.Hide();
        }

        public bool ResumeVideo(AppConfig cfg)
        {
            if (!HasMedia || failed) return true;
            if (!IsHostAlive) return false;
            try
            {
                if (IsVramUnloaded)
                {
                    if (!File.Exists(path)) { Fail("Video file missing"); return true; }
                    LoadVideo(path, cfg, true, saved);
                }
                else
                {
                    if (overlay || Win32Interop.NeedsDesktopRepair(hwnd, host)) Attach();
                    if (!IsPlaying) Start();
                }
            }
            catch (Exception ex) { Fail(ex.Message); }
            return true;
        }

        public void UpdateTarget(Rectangle bounds, MonitorOrientation orientation, bool allowAudio, AppConfig cfg)
        {
            TargetBounds = bounds;
            Orientation = orientation;
            audio = allowAudio;
            try { if (IsVisible) Attach(); ApplySettings(cfg); }
            catch (Exception ex) { Fail(ex.Message); }
        }

        public void StopAndClear()
        {
            Release();
            failed = HasMedia = IsVramUnloaded = false;
            path = null;
            saved = TimeSpan.Zero;
            if (IsVisible) form.Hide();
        }

        public void CleanShutdown()
        {
            if (IsClosed) return;
            IsClosed = true;
            Release();
            form.Dispose();
        }
    }
}
