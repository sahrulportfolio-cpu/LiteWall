using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;

namespace LiteWall
{
    public class MonitorSlotInfo
    {
        public int Index { get; set; }
        public string DeviceName { get; set; }
        public bool IsPrimary { get; set; }
        public Rectangle Bounds { get; set; }
        public bool IsPortrait { get { return Bounds.Height > Bounds.Width; } }

        public string DisplaySummary
        {
            get
            {
                string orient = IsPortrait ? "Portrait" : "Landscape";
                string prim = IsPrimary ? " • Primary" : "";
                return string.Format("Monitor {0} ({1}×{2} • {3}{4})",
                    Index + 1, Bounds.Width, Bounds.Height, orient, prim);
            }
        }
    }

    public static class Win32Interop
    {
        private delegate bool EnumWindowsProc(IntPtr hwnd, IntPtr lParam);
        public delegate void WinEventDelegate(
            IntPtr hWinEventHook, uint eventType, IntPtr hwnd,
            int idObject, int idChild, uint dwEventThread, uint dwmsEventTime);

        public const uint EVENT_SYSTEM_FOREGROUND = 0x0003;
        public const uint EVENT_SYSTEM_MINIMIZESTART = 0x0016;
        public const uint EVENT_SYSTEM_MINIMIZEEND = 0x0017;
        public const uint EVENT_SYSTEM_MOVESIZEEND = 0x000B;
        private const uint WINEVENT_OUTOFCONTEXT = 0x0000;
        private const uint WINEVENT_SKIPOWNPROCESS = 0x0002;

        [StructLayout(LayoutKind.Sequential)]
        public struct RECT
        {
            public int Left;
            public int Top;
            public int Right;
            public int Bottom;
            public int Width { get { return Right - Left; } }
            public int Height { get { return Bottom - Top; } }
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
        private struct MONITORINFO
        {
            public int cbSize;
            public RECT rcMonitor;
            public RECT rcWork;
            public uint dwFlags;
        }

        private enum QUERY_USER_NOTIFICATION_STATE
        {
            QUNS_NOT_PRESENT = 1,
            QUNS_BUSY = 2,
            QUNS_RUNNING_D3D_FULL_SCREEN = 3,
            QUNS_PRESENTATION_MODE = 4,
            QUNS_ACCEPTS_NOTIFICATIONS = 5,
            QUNS_QUIET_TIME = 6,
            QUNS_APP = 7
        }

        private const int GWL_STYLE = -16;
        private const int GWL_EXSTYLE = -20;
        private const int WS_CHILD = 0x40000000;
        private const int WS_POPUP = unchecked((int)0x80000000);
        private const int WS_EX_TRANSPARENT = 0x00000020;
        private const int WS_EX_TOOLWINDOW = 0x00000080;
        private const int WS_EX_APPWINDOW = 0x00040000;
        private const int WS_EX_LAYERED = 0x00080000;
        private const int WS_EX_NOACTIVATE = 0x08000000;
        private const uint LWA_ALPHA = 0x00000002;
        public const int WM_WINDOWPOSCHANGING = 0x0046;
        public const int WM_NCHITTEST = 0x0084;
        public const int WM_MOUSEACTIVATE = 0x0021;
        public const int HTTRANSPARENT = -1;
        public const int MA_NOACTIVATE = 3;
        private const uint GW_HWNDPREV = 3;
        private const uint GA_PARENT = 1;
        private const uint SMTO_NORMAL = 0x0000;
        private const uint MONITOR_DEFAULTTONEAREST = 2;
        private const uint SPI_GETDESKWALLPAPER = 0x0073;
        private const uint SPI_SETDESKWALLPAPER = 0x0014;
        private const uint SPIF_SENDCHANGE = 0x0002;
        private const uint SWP_NOSIZE = 0x0001;
        private const uint SWP_NOMOVE = 0x0002;
        private const uint SWP_NOZORDER = 0x0004;
        private const uint SWP_NOACTIVATE = 0x0010;
        private const uint SWP_FRAMECHANGED = 0x0020;
        private const uint SWP_SHOWWINDOW = 0x0040;
        private static readonly IntPtr HWND_BOTTOM = new IntPtr(1);

        [StructLayout(LayoutKind.Sequential)]
        private struct WINDOWPOS
        {
            public IntPtr hwnd;
            public IntPtr hwndInsertAfter;
            public int x;
            public int y;
            public int cx;
            public int cy;
            public uint flags;
        }
        private static readonly IntPtr DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2 = new IntPtr(-4);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern IntPtr FindWindow(string lpClassName, string lpWindowName);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern IntPtr FindWindowEx(IntPtr hwndParent, IntPtr hwndChildAfter, string lpszClass, string lpszWindow);

        [DllImport("user32.dll", SetLastError = true, CharSet = CharSet.Auto)]
        private static extern IntPtr SendMessageTimeout(
            IntPtr hWnd, uint Msg, UIntPtr wParam, IntPtr lParam,
            uint fuFlags, uint uTimeout, out UIntPtr lpdwResult);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool EnumWindows(EnumWindowsProc lpEnumFunc, IntPtr lParam);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern IntPtr SetParent(IntPtr hWndChild, IntPtr hWndNewParent);

        [DllImport("user32.dll")]
        private static extern IntPtr GetAncestor(IntPtr hWnd, uint gaFlags);

        [DllImport("user32.dll")]
        private static extern bool IsWindow(IntPtr hWnd);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool MoveWindow(IntPtr hWnd, int X, int Y, int nWidth, int nHeight, bool bRepaint);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int X, int Y, int cx, int cy, uint uFlags);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool SetLayeredWindowAttributes(IntPtr hwnd, uint crKey, byte bAlpha, uint dwFlags);

        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Auto)]
        private static extern IntPtr LoadLibrary(string lpFileName);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool FreeLibrary(IntPtr hModule);

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
        private struct MEMORYSTATUSEX
        {
            public uint dwLength;
            public uint dwMemoryLoad;
            public ulong ullTotalPhys;
            public ulong ullAvailPhys;
            public ulong ullTotalPageFile;
            public ulong ullAvailPageFile;
            public ulong ullTotalVirtual;
            public ulong ullAvailVirtual;
            public ulong ullAvailExtendedVirtual;
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Auto, SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX lpBuffer);

        public static double GetTotalPhysicalMemoryMb()
        {
            try
            {
                var mem = new MEMORYSTATUSEX { dwLength = (uint)Marshal.SizeOf(typeof(MEMORYSTATUSEX)) };
                if (GlobalMemoryStatusEx(ref mem) && mem.ullTotalPhys > 0)
                {
                    return mem.ullTotalPhys / (1024.0 * 1024.0);
                }
            }
            catch { }
            return 0.0;
        }

        [DllImport("gdi32.dll")]
        private static extern bool DeleteObject(IntPtr hObject);

        [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = true)]
        private static extern int SHCreateItemFromParsingName(
            [MarshalAs(UnmanagedType.LPWStr)] string pszPath,
            IntPtr pbc,
            ref Guid riid,
            [MarshalAs(UnmanagedType.Interface)] out IShellItemImageFactory ppv);

        [StructLayout(LayoutKind.Sequential)]
        private struct SIZE
        {
            public int cx;
            public int cy;
        }

        [ComImport]
        [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        [Guid("bcc18b79-ba16-442f-80c4-8a59c30c463b")]
        private interface IShellItemImageFactory
        {
            [PreserveSig]
            int GetImage(SIZE size, int flags, out IntPtr phbm);
        }

        private const int SIIGBF_RESIZETOFIT = 0x00;
        private const int SIIGBF_BIGGERSIZEOK = 0x01;
        private const int SIIGBF_THUMBNAILONLY = 0x08;

        /// <summary>
        /// Extracts a native Windows Shell thumbnail (HBITMAP) for a video file.
        /// Caller must call DeleteThumbnailHandle(hBitmap) after creating a BitmapSource.
        /// </summary>
        public static IntPtr ExtractVideoThumbnailHBitmap(string filePath, int width, int height)
        {
            if (string.IsNullOrWhiteSpace(filePath) || !System.IO.File.Exists(filePath))
                return IntPtr.Zero;

            IShellItemImageFactory factory = null;
            try
            {
                Guid iid = new Guid("bcc18b79-ba16-442f-80c4-8a59c30c463b");
                int hr = SHCreateItemFromParsingName(filePath, IntPtr.Zero, ref iid, out factory);
                if (hr != 0 || factory == null)
                    return IntPtr.Zero;

                IntPtr hBitmap;
                var size = new SIZE { cx = width, cy = height };
                // STRICTLY request SIIGBF_THUMBNAILONLY — NEVER fall back to SIIGBF_RESIZETOFIT without it,
                // otherwise Windows Shell returns the file-association icon (e.g. MPC-HC / K-Lite "321" .mp4 icon)
                // instead of an actual video frame.
                hr = factory.GetImage(size, SIIGBF_BIGGERSIZEOK | SIIGBF_THUMBNAILONLY, out hBitmap);
                return (hr == 0 && hBitmap != IntPtr.Zero) ? hBitmap : IntPtr.Zero;
            }
            catch
            {
                return IntPtr.Zero;
            }
            finally
            {
                if (factory != null)
                {
                    try { Marshal.ReleaseComObject(factory); } catch { }
                }
            }
        }

        public static void DeleteThumbnailHandle(IntPtr hBitmap)
        {
            if (hBitmap != IntPtr.Zero)
            {
                try { DeleteObject(hBitmap); } catch { }
            }
        }

        private static readonly object _thumbCacheLock = new object();

        public static string GetThumbnailCachePath(string filePath)
        {
            try
            {
                var fi = new System.IO.FileInfo(filePath);
                if (!fi.Exists) return null;
                string key = string.Format("{0}|{1}|{2}", filePath.ToLowerInvariant(), fi.Length, fi.LastWriteTimeUtc.Ticks);
                using (var sha = System.Security.Cryptography.SHA1.Create())
                {
                    byte[] hash = sha.ComputeHash(Encoding.UTF8.GetBytes(key));
                    var sb = new StringBuilder(hash.Length * 2);
                    foreach (byte b in hash) sb.Append(b.ToString("x2"));
                    string dir = System.IO.Path.Combine(
                        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                        "LiteWall", "thumbs");
                    System.IO.Directory.CreateDirectory(dir);
                    return System.IO.Path.Combine(dir, sb.ToString() + ".jpg");
                }
            }
            catch
            {
                return null;
            }
        }

        public static bool TryExtractThumbnailWithFfmpeg(string filePath, string cachePath, int width)
        {
            if (string.IsNullOrWhiteSpace(filePath) || string.IsNullOrWhiteSpace(cachePath))
                return false;
            try
            {
                string ffmpeg = null;
                string exeDir = System.IO.Path.GetDirectoryName(System.Reflection.Assembly.GetExecutingAssembly().Location);
                string local = System.IO.Path.Combine(exeDir, "ffmpeg.exe");
                if (System.IO.File.Exists(local))
                {
                    ffmpeg = local;
                }
                else
                {
                    string pathEnv = Environment.GetEnvironmentVariable("PATH") ?? "";
                    foreach (var dir in pathEnv.Split(';'))
                    {
                        string d = dir.Trim();
                        if (string.IsNullOrEmpty(d)) continue;
                        string candidate = System.IO.Path.Combine(d, "ffmpeg.exe");
                        if (System.IO.File.Exists(candidate)) { ffmpeg = candidate; break; }
                    }
                }
                if (string.IsNullOrEmpty(ffmpeg)) return false;

                string[] seekTimes = { "1.0", "0.0" };
                foreach (string ss in seekTimes)
                {
                    var psi = new ProcessStartInfo
                    {
                        FileName = ffmpeg,
                        Arguments = string.Format("-y -v error -ss {0} -i \"{1}\" -frames:v 1 -vf \"scale={2}:-2\" -q:v 4 \"{3}\"",
                            ss, filePath, width, cachePath),
                        UseShellExecute = false,
                        CreateNoWindow = true,
                        RedirectStandardError = true,
                        RedirectStandardOutput = true
                    };
                    using (var proc = Process.Start(psi))
                    {
                        if (proc == null) return false;
                        if (!proc.WaitForExit(5000))
                        {
                            try { proc.Kill(); } catch { }
                            return false;
                        }
                    }
                    if (System.IO.File.Exists(cachePath) && new System.IO.FileInfo(cachePath).Length > 512)
                        return true;
                }
            }
            catch { }
            return false;
        }

        public static bool TryExtractThumbnailWithMediaPlayer(string filePath, string cachePath, int targetWidth)
        {
            if (string.IsNullOrWhiteSpace(filePath) || string.IsNullOrWhiteSpace(cachePath))
                return false;

            bool success = false;
            lock (_thumbCacheLock)
            {
                if (System.IO.File.Exists(cachePath) && new System.IO.FileInfo(cachePath).Length > 512)
                    return true;

                var done = new System.Threading.ManualResetEvent(false);
                var sta = new System.Threading.Thread(() =>
                {
                    System.Windows.Media.MediaPlayer player = null;
                    try
                    {
                        var frame = new System.Windows.Threading.DispatcherFrame();
                        bool opened = false;
                        bool failed = false;

                        player = new System.Windows.Media.MediaPlayer
                        {
                            ScrubbingEnabled = true,
                            IsMuted = true,
                            Volume = 0.0
                        };
                        player.MediaOpened += (s, e) => { opened = true; frame.Continue = false; };
                        player.MediaFailed += (s, e) => { failed = true; frame.Continue = false; };

                        var timeout = new System.Windows.Threading.DispatcherTimer
                        {
                            Interval = TimeSpan.FromMilliseconds(4000)
                        };
                        timeout.Tick += (s, e) => { timeout.Stop(); frame.Continue = false; };
                        timeout.Start();

                        player.Open(new Uri(filePath, UriKind.Absolute));
                        System.Windows.Threading.Dispatcher.PushFrame(frame);
                        timeout.Stop();

                        if (!opened || failed)
                            return;

                        int vw = player.NaturalVideoWidth;
                        int vh = player.NaturalVideoHeight;
                        if (vw <= 0 || vh <= 0)
                            return;

                        double durSec = player.NaturalDuration.HasTimeSpan
                            ? player.NaturalDuration.TimeSpan.TotalSeconds
                            : 0.0;
                        double[] offsets = durSec > 2.0
                            ? new[] { Math.Min(1.0, durSec * 0.1), durSec * 0.3 }
                            : new[] { 0.0 };

                        int outW = Math.Min(targetWidth, vw);
                        int outH = Math.Max(1, (int)Math.Round(outW * ((double)vh / vw)));

                        foreach (double sec in offsets)
                        {
                            try { player.Position = TimeSpan.FromSeconds(sec); } catch { }
                            player.Play();

                            // Brief pause on STA dispatcher so Media Foundation decodes & presents a frame
                            var waitFrame = new System.Windows.Threading.DispatcherFrame();
                            var waitTimer = new System.Windows.Threading.DispatcherTimer
                            {
                                Interval = TimeSpan.FromMilliseconds(350)
                            };
                            waitTimer.Tick += (s, e) => { waitTimer.Stop(); waitFrame.Continue = false; };
                            waitTimer.Start();
                            System.Windows.Threading.Dispatcher.PushFrame(waitFrame);
                            player.Pause();

                            var dv = new System.Windows.Media.DrawingVisual();
                            using (var dc = dv.RenderOpen())
                            {
                                dc.DrawVideo(player, new System.Windows.Rect(0, 0, outW, outH));
                            }

                            var rtb = new System.Windows.Media.Imaging.RenderTargetBitmap(
                                outW, outH, 96, 96, System.Windows.Media.PixelFormats.Pbgra32);
                            rtb.Render(dv);

                            if (!IsMostlyBlackBitmap(rtb) || sec == offsets[offsets.Length - 1])
                            {
                                var encoder = new System.Windows.Media.Imaging.JpegBitmapEncoder { QualityLevel = 85 };
                                encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(rtb));
                                using (var fs = System.IO.File.Create(cachePath))
                                {
                                    encoder.Save(fs);
                                }
                                success = System.IO.File.Exists(cachePath) && new System.IO.FileInfo(cachePath).Length > 512;
                                if (success && !IsMostlyBlackBitmap(rtb))
                                    break;
                            }
                        }
                    }
                    catch
                    {
                        success = false;
                    }
                    finally
                    {
                        if (player != null)
                        {
                            try { player.Close(); } catch { }
                        }
                        done.Set();
                    }
                });
                sta.SetApartmentState(System.Threading.ApartmentState.STA);
                sta.IsBackground = true;
                sta.Start();
                done.WaitOne(7000);
            }
            return success;
        }

        private static bool IsMostlyBlackBitmap(System.Windows.Media.Imaging.BitmapSource bmp)
        {
            try
            {
                int w = bmp.PixelWidth;
                int h = bmp.PixelHeight;
                if (w <= 0 || h <= 0) return true;
                int stride = w * 4;
                byte[] pixels = new byte[stride * h];
                bmp.CopyPixels(pixels, stride, 0);

                int samples = 0;
                int nonBlack = 0;
                int stepY = Math.Max(1, h / 12);
                int stepX = Math.Max(1, w / 12);
                for (int y = stepY / 2; y < h; y += stepY)
                {
                    for (int x = stepX / 2; x < w; x += stepX)
                    {
                        int idx = y * stride + x * 4;
                        int sum = pixels[idx] + pixels[idx + 1] + pixels[idx + 2];
                        samples++;
                        if (sum > 24) nonBlack++;
                    }
                }
                return samples == 0 || (nonBlack * 10 < samples);
            }
            catch
            {
                return false;
            }
        }

        [StructLayout(LayoutKind.Sequential, Pack = 4)]
        private struct PROPERTYKEY
        {
            public Guid fmtid;
            public uint pid;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct PROPVARIANT
        {
            public ushort vt;
            public ushort wReserved1;
            public ushort wReserved2;
            public ushort wReserved3;
            public uint uintVal;
            public uint pad1;
            public IntPtr pad2;
        }

        [ComImport]
        [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        [Guid("886d8eeb-8cf2-4446-8d02-cdba1dbdcf99")]
        private interface IPropertyStore
        {
            [PreserveSig]
            int GetCount(out uint cProps);
            [PreserveSig]
            int GetAt(uint iProp, out PROPERTYKEY pkey);
            [PreserveSig]
            int GetValue(ref PROPERTYKEY key, out PROPVARIANT pv);
        }

        [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = true)]
        private static extern int SHGetPropertyStoreFromParsingName(
            [MarshalAs(UnmanagedType.LPWStr)] string pszPath,
            IntPtr pbc,
            int flags,
            ref Guid riid,
            [MarshalAs(UnmanagedType.Interface)] out IPropertyStore ppv);

        [DllImport("ole32.dll")]
        private static extern int PropVariantClear(ref PROPVARIANT pvar);

        private static readonly Guid FMTID_Video = new Guid("64440491-4C8B-11D1-8B70-080036B11A03");
        private static readonly System.Text.RegularExpressions.Regex OptimizedDimRegex =
            new System.Text.RegularExpressions.Regex(@"_(\d{3,5})x(\d{3,5})_\d+fps", System.Text.RegularExpressions.RegexOptions.IgnoreCase);

        /// <summary>
        /// Reads native video frame width &amp; height via Windows Shell Property Store (no FFmpeg needed).
        /// </summary>
        public static bool TryGetVideoResolution(string filePath, out int width, out int height)
        {
            width = 0;
            height = 0;
            if (string.IsNullOrWhiteSpace(filePath) || !System.IO.File.Exists(filePath))
                return false;

            IPropertyStore store = null;
            try
            {
                Guid iid = new Guid("886d8eeb-8cf2-4446-8d02-cdba1dbdcf99");
                int hr = SHGetPropertyStoreFromParsingName(filePath, IntPtr.Zero, 0, ref iid, out store);
                if (hr == 0 && store != null)
                {
                    var keyW = new PROPERTYKEY { fmtid = FMTID_Video, pid = 3 }; // System.Video.FrameWidth
                    var keyH = new PROPERTYKEY { fmtid = FMTID_Video, pid = 4 }; // System.Video.FrameHeight

                    PROPVARIANT pvW;
                    if (store.GetValue(ref keyW, out pvW) == 0)
                    {
                        try
                        {
                            if (pvW.vt == 19 || pvW.vt == 3) width = (int)pvW.uintVal;
                        }
                        finally { PropVariantClear(ref pvW); }
                    }

                    PROPVARIANT pvH;
                    if (store.GetValue(ref keyH, out pvH) == 0)
                    {
                        try
                        {
                            if (pvH.vt == 19 || pvH.vt == 3) height = (int)pvH.uintVal;
                        }
                        finally { PropVariantClear(ref pvH); }
                    }
                }
            }
            catch { }
            finally
            {
                if (store != null)
                {
                    try { Marshal.ReleaseComObject(store); } catch { }
                }
            }

            if (width > 0 && height > 0)
                return true;

            // Fallback: check _WxH_30fps naming convention from LiteWall optimizer
            try
            {
                string name = System.IO.Path.GetFileNameWithoutExtension(filePath) ?? "";
                var m = OptimizedDimRegex.Match(name);
                if (m.Success &&
                    int.TryParse(m.Groups[1].Value, out width) &&
                    int.TryParse(m.Groups[2].Value, out height) &&
                    width > 0 && height > 0)
                {
                    return true;
                }
            }
            catch { }

            return false;
        }

        [DllImport("user32.dll")]
        private static extern IntPtr GetForegroundWindow();

        [DllImport("user32.dll")]
        private static extern bool IsWindowVisible(IntPtr hWnd);

        [DllImport("user32.dll")]
        private static extern bool IsZoomed(IntPtr hWnd);

        [DllImport("user32.dll")]
        private static extern bool IsIconic(IntPtr hWnd);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);

        [DllImport("user32.dll", SetLastError = true, CharSet = CharSet.Auto)]
        private static extern int GetClassName(IntPtr hWnd, StringBuilder lpClassName, int nMaxCount);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

        [DllImport("user32.dll")]
        private static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint dwFlags);

        [DllImport("user32.dll", CharSet = CharSet.Auto)]
        private static extern bool GetMonitorInfo(IntPtr hMonitor, ref MONITORINFO lpmi);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern int GetWindowLong(IntPtr hWnd, int nIndex);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern int SetWindowLong(IntPtr hWnd, int nIndex, int dwNewLong);

        [DllImport("shell32.dll")]
        private static extern int SHQueryUserNotificationState(out QUERY_USER_NOTIFICATION_STATE pquns);

        [DllImport("user32.dll", CharSet = CharSet.Auto)]
        private static extern bool SystemParametersInfo(uint uiAction, uint uiParam, StringBuilder pvParam, uint fWinIni);

        [DllImport("user32.dll", CharSet = CharSet.Auto)]
        private static extern bool SystemParametersInfo(uint uiAction, uint uiParam, string pvParam, uint fWinIni);

        [DllImport("user32.dll")]
        private static extern bool SetProcessDpiAwarenessContext(IntPtr dpiFlag);

        [DllImport("user32.dll")]
        private static extern bool SetProcessDPIAware();

        [DllImport("user32.dll")]
        private static extern IntPtr SetWinEventHook(
            uint eventMin, uint eventMax, IntPtr hmodWinEventProc,
            WinEventDelegate lpfnWinEventProc, uint idProcess, uint idThread, uint dwFlags);

        [DllImport("user32.dll")]
        private static extern bool UnhookWinEvent(IntPtr hWinEventHook);

        [DllImport("psapi.dll")]
        private static extern bool EmptyWorkingSet(IntPtr hProcess);

        public static IntPtr HookWinEvent(uint eventMin, uint eventMax, WinEventDelegate callback)
        {
            try
            {
                return SetWinEventHook(eventMin, eventMax, IntPtr.Zero, callback, 0, 0,
                    WINEVENT_OUTOFCONTEXT | WINEVENT_SKIPOWNPROCESS);
            }
            catch
            {
                return IntPtr.Zero;
            }
        }

        public static void UnhookEvent(IntPtr hook)
        {
            if (hook != IntPtr.Zero)
            {
                try { UnhookWinEvent(hook); } catch { }
            }
        }

        public static void TrimMemory()
        {
            try
            {
                GC.Collect(GC.MaxGeneration, GCCollectionMode.Optimized, false);
                using (var proc = Process.GetCurrentProcess())
                {
                    EmptyWorkingSet(proc.Handle);
                }
            }
            catch { }
        }

        public static void EnableDpiAwareness()
        {
            try
            {
                if (!SetProcessDpiAwarenessContext(DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2))
                {
                    SetProcessDPIAware();
                }
            }
            catch
            {
                try { SetProcessDPIAware(); } catch { }
            }
        }

        public static bool IsValidWindow(IntPtr hwnd)
        {
            return hwnd != IntPtr.Zero && IsWindow(hwnd);
        }

        public static IntPtr GetWindowParent(IntPtr hwnd)
        {
            return hwnd != IntPtr.Zero ? GetAncestor(hwnd, GA_PARENT) : IntPtr.Zero;
        }

        private static IntPtr FindDesktopWorkerW(IntPtr progman, out bool isRaisedDesktop24H2)
        {
            isRaisedDesktop24H2 = false;
            IntPtr workerw = IntPtr.Zero;

            // Classic Windows 10 & Windows 11 22H2/23H2:
            // After 0x052C, Windows moves SHELLDLL_DefView OUT of Progman into a top-level WorkerW,
            // and spawns a second top-level WorkerW immediately after it for the wallpaper.
            // IMPORTANT: NEVER look for a top-level sibling WorkerW when topHandle == progman!
            // On Windows 11 24H2+ (or when animations are off), SHELLDLL_DefView stays inside Progman,
            // and FindWindowEx(0, progman, "WorkerW", 0) returns an unrelated hidden system WorkerW!
            EnumWindows((topHandle, topParamHandle) =>
            {
                IntPtr shellDefView = FindWindowEx(topHandle, IntPtr.Zero, "SHELLDLL_DefView", null);
                if (shellDefView != IntPtr.Zero)
                {
                    if (topHandle != progman)
                    {
                        IntPtr candidate = FindWindowEx(IntPtr.Zero, topHandle, "WorkerW", null);
                        if (candidate != IntPtr.Zero && IsWindowVisible(candidate))
                        {
                            workerw = candidate;
                        }
                    }
                    return false;
                }
                return true;
            }, IntPtr.Zero);

            if (workerw != IntPtr.Zero)
                return workerw;

            // Windows 11 24H2/25H2+ ("Raised Desktop"):
            // Both SHELLDLL_DefView and WorkerW are direct children of Progman.
            // Parenting directly to child WorkerW hides the video behind the static wallpaper;
            // we must parent to Progman with WS_EX_LAYERED and insert directly behind SHELLDLL_DefView.
            IntPtr progmanDefView = FindWindowEx(progman, IntPtr.Zero, "SHELLDLL_DefView", null);
            IntPtr childWorkerW = FindWindowEx(progman, IntPtr.Zero, "WorkerW", null);
            if (progmanDefView != IntPtr.Zero && childWorkerW != IntPtr.Zero)
            {
                isRaisedDesktop24H2 = true;
                return progman;
            }

            return IntPtr.Zero;
        }

        /// <summary>
        /// Finds or spawns the desktop WorkerW/Progman host behind desktop icons (SHELLDLL_DefView).
        /// Supports Windows 10, Windows 11 22H2/23H2, and Windows 11 24H2/25H2+ Raised Desktop.
        /// </summary>
        public static IntPtr GetDesktopWorkerW()
        {
            bool isRaised;
            return GetDesktopHost(out isRaised);
        }

        public static bool IsRaisedDesktopActive()
        {
            try
            {
                IntPtr progman = FindWindow("Progman", null);
                if (progman == IntPtr.Zero) return false;
                bool isRaised;
                IntPtr host = GetDesktopHost(out isRaised);
                return isRaised || host == progman;
            }
            catch
            {
                return false;
            }
        }

        public static bool IsDesktopIconsVisible()
        {
            try
            {
                IntPtr progman = FindWindow("Progman", null);
                if (progman == IntPtr.Zero) return false;
                IntPtr defView = FindWindowEx(progman, IntPtr.Zero, "SHELLDLL_DefView", null);
                if (defView == IntPtr.Zero)
                {
                    EnumWindows((top, l) =>
                    {
                        IntPtr d = FindWindowEx(top, IntPtr.Zero, "SHELLDLL_DefView", null);
                        if (d != IntPtr.Zero) { defView = d; return false; }
                        return true;
                    }, IntPtr.Zero);
                }
                return defView != IntPtr.Zero && IsWindowVisible(defView);
            }
            catch
            {
                return true;
            }
        }

        public static string GetDesktopHostDiagnostics()
        {
            try
            {
                IntPtr progman = FindWindow("Progman", null);
                if (progman == IntPtr.Zero) return "Progman=0 (Desktop shell not found)";

                IntPtr progDef = FindWindowEx(progman, IntPtr.Zero, "SHELLDLL_DefView", null);
                IntPtr progChildW = FindWindowEx(progman, IntPtr.Zero, "WorkerW", null);
                bool isRaised;
                IntPtr host = GetDesktopHost(out isRaised);
                RECT hr;
                string hostRect = GetWindowRect(host, out hr)
                    ? string.Format("{0}x{1}@{2},{3}", hr.Width, hr.Height, hr.Left, hr.Top)
                    : "?";

                string mode = isRaised
                    ? "Win11 24H2+ Raised Desktop (Progman + WS_EX_LAYERED)"
                    : (host == progman ? "Progman Fallback (Animations off / no WorkerW)" : "Classic Top-Level WorkerW");
                return string.Format("{0} [Progman=0x{1:X}, Host=0x{2:X}, Vis={3}, Rect={4}, ProgDef=0x{5:X}, ProgChildW=0x{6:X}]",
                    mode, progman.ToInt64(), host.ToInt64(), IsWindowVisible(host), hostRect, progDef.ToInt64(), progChildW.ToInt64());
            }
            catch (Exception ex)
            {
                return "Error: " + ex.Message;
            }
        }

        private static IntPtr GetDesktopHost(out bool isRaisedDesktop24H2)
        {
            isRaisedDesktop24H2 = false;
            IntPtr progman = FindWindow("Progman", null);
            if (progman == IntPtr.Zero) return IntPtr.Zero;

            // Reuse existing desktop host without repeatedly sending 0x052C to Progman
            IntPtr existing = FindDesktopWorkerW(progman, out isRaisedDesktop24H2);
            if (existing != IntPtr.Zero && IsWindow(existing))
                return existing;

            UIntPtr result;
            // Magic undocumented message that spawns WorkerW behind desktop icons
            SendMessageTimeout(progman, 0x052C, new UIntPtr(0xD), new IntPtr(0x1), SMTO_NORMAL, 1000, out result);
            existing = FindDesktopWorkerW(progman, out isRaisedDesktop24H2);
            if (existing != IntPtr.Zero && IsWindow(existing)) return existing;
            SendMessageTimeout(progman, 0x052C, UIntPtr.Zero, IntPtr.Zero, SMTO_NORMAL, 1000, out result);

            IntPtr host = FindDesktopWorkerW(progman, out isRaisedDesktop24H2);
            return host != IntPtr.Zero ? host : progman;
        }

        public static bool IsWindowsMediaPlayerAvailable()
        {
            try
            {
                IntPtr hMod = LoadLibrary("wmp.dll");
                if (hMod != IntPtr.Zero)
                {
                    FreeLibrary(hMod);
                    return true;
                }
            }
            catch { }
            return false;
        }

        public static MonitorSlotInfo[] GetActiveMonitors(int maxCount = AppConfig.MaxMonitors, IList<string> preferredOrder = null)
        {
            var screens = Screen.AllScreens;
            if (screens == null || screens.Length == 0)
            {
                return new[]
                {
                    new MonitorSlotInfo
                    {
                        Index = 0,
                        DeviceName = "DISPLAY1",
                        IsPrimary = true,
                        Bounds = new Rectangle(0, 0, 1920, 1080)
                    }
                };
            }

            // Sort left-to-right, then top-to-bottom so Monitor 1..4 matches physical desk layout by default
            var ordered = screens
                .OrderBy(s => s.Bounds.Left)
                .ThenBy(s => s.Bounds.Top)
                .ToList();

            // If user has > maxCount monitors, guarantee Primary is kept + closest others
            if (ordered.Count > maxCount)
            {
                var primary = ordered.FirstOrDefault(s => s.Primary);
                var selected = ordered.Take(maxCount).ToList();
                if (primary != null && !selected.Contains(primary))
                {
                    selected[selected.Count - 1] = primary;
                    selected = selected.OrderBy(s => s.Bounds.Left).ThenBy(s => s.Bounds.Top).ToList();
                }
                ordered = selected;
            }

            // Apply custom user drag-and-drop display order if configured
            if (preferredOrder != null && preferredOrder.Count > 0)
            {
                var custom = new List<Screen>();
                for (int p = 0; p < preferredOrder.Count; p++)
                {
                    string dev = preferredOrder[p];
                    var match = ordered.FirstOrDefault(s =>
                        string.Equals(s.DeviceName, dev, StringComparison.OrdinalIgnoreCase));
                    if (match != null && !custom.Contains(match))
                    {
                        custom.Add(match);
                    }
                }
                foreach (var s in ordered)
                {
                    if (!custom.Contains(s))
                        custom.Add(s);
                }
                ordered = custom;
            }

            var result = new MonitorSlotInfo[ordered.Count];
            for (int i = 0; i < ordered.Count; i++)
            {
                result[i] = new MonitorSlotInfo
                {
                    Index = i,
                    DeviceName = ordered[i].DeviceName,
                    IsPrimary = ordered[i].Primary,
                    Bounds = ordered[i].Bounds
                };
            }
            return result;
        }

        public static void PositionTopmostOverlay(IntPtr hwnd, int x, int y, int width, int height)
        {
            if (!IsValidWindow(hwnd)) return;
            int exStyle = GetWindowLong(hwnd, GWL_EXSTYLE);
            exStyle |= WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE | WS_EX_TRANSPARENT;
            exStyle &= ~WS_EX_APPWINDOW;
            SetWindowLong(hwnd, GWL_EXSTYLE, exStyle);
            SetWindowPos(hwnd, new IntPtr(-1), x, y, width, height,
                SWP_NOACTIVATE | SWP_SHOWWINDOW);
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct AccentPolicy
        {
            public int AccentState;
            public int AccentFlags;
            public uint GradientColor;
            public int AnimationId;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct WindowCompositionAttributeData
        {
            public int Attribute;
            public IntPtr Data;
            public int SizeOfData;
        }

        [DllImport("user32.dll")]
        private static extern int SetWindowCompositionAttribute(IntPtr hwnd, ref WindowCompositionAttributeData data);

        [StructLayout(LayoutKind.Sequential)]
        private struct MARGINS
        {
            public int Left;
            public int Right;
            public int Top;
            public int Bottom;
        }

        [DllImport("dwmapi.dll")]
        private static extern int DwmExtendFrameIntoClientArea(IntPtr hwnd, ref MARGINS pMarInset);

        [DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int dwAttribute, ref int pvAttribute, int cbAttribute);

        private const int DWMWA_USE_IMMERSIVE_DARK_MODE = 20;
        private const int DWMWA_WINDOW_CORNER_PREFERENCE = 33;
        private const int DWMWA_SYSTEMBACKDROP_TYPE = 38;
        private const int WCA_ACCENT_POLICY = 19;

        /// <summary>
        /// Checks whether Windows "Transparency effects" is enabled on this machine.
        /// Calling SetWindowCompositionAttribute(ACCENT_ENABLE_ACRYLICBLURBEHIND) while Windows
        /// Transparency Effects is OFF (0) causes DWM to paint an opaque solid fallback wall behind
        /// layered WPF windows, destroying per-pixel alpha transparency.
        /// </summary>
        public static bool IsWindowsTransparencyEnabled()
        {
            try
            {
                if (System.Windows.SystemParameters.HighContrast)
                    return false;

                using (var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(
                    @"SOFTWARE\Microsoft\Windows\CurrentVersion\Themes\Personalize"))
                {
                    if (key != null)
                    {
                        object val = key.GetValue("EnableTransparency");
                        if (val != null)
                            return Convert.ToInt32(val) != 0;
                    }
                }
            }
            catch { }
            return true;
        }

        [DllImport("gdi32.dll")]
        private static extern IntPtr CreateRoundRectRgn(int nLeftRect, int nTopRect, int nRightRect, int nBottomRect, int nWidthEllipse, int nHeightEllipse);

        [DllImport("user32.dll")]
        private static extern int SetWindowRgn(IntPtr hWnd, IntPtr hRgn, bool bRedraw);

        /// <summary>
        /// Applies optional DWM frosted blur-behind ONLY when Windows Transparency Effects are enabled.
        /// - Win11 + Transparency ON: ACCENT_ENABLE_ACRYLICBLURBEHIND (4) + rounded region clip (zero corner bleed)
        /// - Win10 + Transparency ON: ACCENT_ENABLE_BLURBEHIND (3) + rounded region clip (zero drag lag, zero corner bleed)
        /// - Any PC with Transparency OFF (or Solid mode): ACCENT_DISABLED (0) so WPF AllowsTransparency=true
        ///   per-pixel 60-70% frosted glass ALWAYS renders cleanly and never falls back to opaque black.
        /// </summary>
        public static void ApplyGlassmorphism(IntPtr hwnd, bool enable, int pixelWidth = 0, int pixelHeight = 0, int cornerRadiusPx = 0)
        {
            if (!IsValidWindow(hwnd)) return;

            bool useDwmBlur = enable && IsWindowsTransparencyEnabled();

            try
            {
                if (useDwmBlur && pixelWidth > 0 && pixelHeight > 0 && cornerRadiusPx > 0)
                {
                    IntPtr rgn = CreateRoundRectRgn(0, 0, pixelWidth + 1, pixelHeight + 1, cornerRadiusPx * 2, cornerRadiusPx * 2);
                    if (rgn != IntPtr.Zero)
                    {
                        if (SetWindowRgn(hwnd, rgn, true) == 0)
                            DeleteObject(rgn);
                    }
                }
                else
                {
                    SetWindowRgn(hwnd, IntPtr.Zero, true);
                }
            }
            catch { }

            try
            {
                bool isWin11 = GetWindowsBuildNumber() >= 22000;
                var accent = new AccentPolicy
                {
                    // Win11 uses smooth Acrylic (4); Win10 uses BlurBehind (3) to avoid the Win10 Acrylic drag-lag bug
                    AccentState = useDwmBlur ? (isWin11 ? 4 : 3) : 0,
                    AccentFlags = useDwmBlur ? 2 : 0,
                    GradientColor = (useDwmBlur && isWin11) ? 0x01100D0Du : 0u,
                    AnimationId = 0
                };
                int size = Marshal.SizeOf(accent);
                IntPtr ptr = Marshal.AllocHGlobal(size);
                try
                {
                    Marshal.StructureToPtr(accent, ptr, false);
                    var data = new WindowCompositionAttributeData
                    {
                        Attribute = WCA_ACCENT_POLICY,
                        SizeOfData = size,
                        Data = ptr
                    };
                    SetWindowCompositionAttribute(hwnd, ref data);
                }
                finally
                {
                    Marshal.FreeHGlobal(ptr);
                }
            }
            catch { }
        }

        private static int GetWindowsBuildNumber()
        {
            try
            {
                using (var key = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion"))
                {
                    if (key != null)
                    {
                        string b = key.GetValue("CurrentBuildNumber") as string;
                        int num;
                        if (int.TryParse(b, out num)) return num;
                    }
                }
            }
            catch { }
            return Environment.OSVersion.Version.Build;
        }

        public static Rectangle GetCombinedBounds(MonitorSlotInfo[] monitors)
        {
            if (monitors == null || monitors.Length == 0)
                return Screen.PrimaryScreen.Bounds;

            int minLeft = monitors.Min(m => m.Bounds.Left);
            int minTop = monitors.Min(m => m.Bounds.Top);
            int maxRight = monitors.Max(m => m.Bounds.Right);
            int maxBottom = monitors.Max(m => m.Bounds.Bottom);
            return Rectangle.FromLTRB(minLeft, minTop, maxRight, maxBottom);
        }

        public static IntPtr EnsureWindowEmbedded(IntPtr hwnd)
        {
            return EnsureWindowEmbedded(hwnd, Screen.PrimaryScreen.Bounds);
        }

        // Explorer can replace or reorder the static background without destroying Progman.
        public static bool NeedsDesktopRepair(IntPtr hwnd, IntPtr host)
        {
            if (!IsValidWindow(host) || GetWindowParent(hwnd) != host) return true;
            if (host != FindWindow("Progman", null)) return !IsWindowVisible(host);
            IntPtr icons = FindWindowEx(host, IntPtr.Zero, "SHELLDLL_DefView", null);
            IntPtr background = FindWindowEx(host, IntPtr.Zero, "WorkerW", null);
            return IsWallpaperOutOfOrder(hwnd, icons, background);
        }

        internal static bool IsWallpaperOutOfOrder(IntPtr hwnd, IntPtr icons, IntPtr background)
        {
            if (icons == IntPtr.Zero || background == IntPtr.Zero) return false;
            // Allow other monitors' wallpaper windows between these siblings.
            const uint GW_HWNDFIRST = 0;
            IntPtr sibling = GetWindow(icons, GW_HWNDFIRST);
            bool foundIcons = false;
            for (int i = 0; i < 64 && sibling != IntPtr.Zero; i++)
            {
                if (sibling == icons) foundIcons = true;
                if (sibling == hwnd) return !foundIcons;
                if (sibling == background) return true;
                sibling = GetWindow(sibling, GW_HWNDNEXT);
            }
            return true;
        }

        private static IntPtr AttachmentFailed(string operation)
        {
            LiteWallApp.LogEvent("Attach", operation + " failed, Win32=" + Marshal.GetLastWin32Error());
            return IntPtr.Zero;
        }

        /// <summary>
        /// Ensures the wallpaper window is attached to the current WorkerW/Progman and sized to targetBounds.
        /// Handles Windows 10, Windows 11 22H2/23H2, Windows 11 24H2/25H2+ Raised Desktop, and disabled animations.
        /// </summary>
        public static IntPtr EnsureWindowEmbedded(IntPtr hwnd, Rectangle targetBounds)
        {
            if (!IsValidWindow(hwnd)) return IntPtr.Zero;

            IntPtr progman = FindWindow("Progman", null);
            bool isRaisedDesktop24H2;
            IntPtr host = GetDesktopHost(out isRaisedDesktop24H2);
            if (host == IntPtr.Zero) return IntPtr.Zero;

            bool parentIsProgman = (host == progman);

            // On Windows 11 24H2/25H2/26H2+ Raised Desktop (parent = Progman with WS_EX_NOREDIRECTIONBITMAP),
            // the embedded window MUST be a WS_CHILD + WS_EX_LAYERED child window (with WS_POPUP cleared)
            // so DWM composites it visibly between SHELLDLL_DefView (icons) and child WorkerW (static wallpaper).
            if (isRaisedDesktop24H2 || parentIsProgman)
            {
                int style = GetWindowLong(hwnd, GWL_STYLE);
                int desiredWinStyle = (style & ~WS_POPUP) | WS_CHILD;
                if (style != desiredWinStyle)
                {
                    SetWindowLong(hwnd, GWL_STYLE, desiredWinStyle);
                }
            }

            // Hide from Alt+Tab and prevent focus stealing
            int exStyle = GetWindowLong(hwnd, GWL_EXSTYLE);
            int desiredStyle = exStyle | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE;
            if (isRaisedDesktop24H2 || parentIsProgman)
            {
                desiredStyle |= WS_EX_LAYERED;
            }
            if (exStyle != desiredStyle)
            {
                SetWindowLong(hwnd, GWL_EXSTYLE, desiredStyle);
            }
            if (isRaisedDesktop24H2 || parentIsProgman)
            {
                SetLayeredWindowAttributes(hwnd, 0, 255, LWA_ALPHA);
            }

            if (GetAncestor(hwnd, GA_PARENT) != host)
            {
                SetParent(hwnd, host);
                if (GetAncestor(hwnd, GA_PARENT) != host)
                    return AttachmentFailed("SetParent");
            }

            if (!PositionToBounds(hwnd, host, targetBounds)) return AttachmentFailed("MoveWindow");

            // Place strictly behind SHELLDLL_DefView (desktop icons) AND in front of child WorkerW
            if (parentIsProgman)
            {
                IntPtr shellDefView = FindWindowEx(progman, IntPtr.Zero, "SHELLDLL_DefView", null);
                IntPtr childWorkerW = FindWindowEx(progman, IntPtr.Zero, "WorkerW", null);
                IntPtr insertAfter = shellDefView != IntPtr.Zero ? shellDefView : HWND_BOTTOM;
                if (!SetWindowPos(hwnd, insertAfter, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE | SWP_FRAMECHANGED | SWP_SHOWWINDOW))
                    return AttachmentFailed("SetWindowPos");

                if (IsWallpaperOutOfOrder(hwnd, shellDefView, childWorkerW))
                {
                    if (!SetWindowPos(childWorkerW, hwnd, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE))
                        return AttachmentFailed("Reorder background");
                }
            }

            return host;
        }

        /// <summary>
        /// Configures a truly click-through, top-level wallpaper overlay placed directly above Progman/WorkerW
        /// (below all normal app windows) so it never flashes behind the static desktop wallpaper.
        /// Uses WS_EX_LAYERED | WS_EX_TRANSPARENT (required by Win32 for cross-process click-through to desktop).
        /// </summary>
        public static void ConfigureUniversalOverlay(IntPtr hwnd, Rectangle targetBounds)
        {
            if (!IsValidWindow(hwnd)) return;

            bool styleChanged = false;

            int style = GetWindowLong(hwnd, GWL_STYLE);
            int desiredWinStyle = (style & ~WS_CHILD) | WS_POPUP;
            if (style != desiredWinStyle)
            {
                SetWindowLong(hwnd, GWL_STYLE, desiredWinStyle);
                styleChanged = true;
            }

            // WS_EX_TRANSPARENT ONLY passes clicks through to another process (Explorer desktop)
            // when combined with WS_EX_LAYERED (LWA_ALPHA = 255).
            int exStyle = GetWindowLong(hwnd, GWL_EXSTYLE);
            int desiredEx = exStyle | WS_EX_LAYERED | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE | WS_EX_TRANSPARENT;
            if (exStyle != desiredEx)
            {
                SetWindowLong(hwnd, GWL_EXSTYLE, desiredEx);
                SetLayeredWindowAttributes(hwnd, 0, 255, LWA_ALPHA);
                styleChanged = true;
            }

            if ((style & WS_CHILD) != 0)
            {
                SetParent(hwnd, IntPtr.Zero);
                styleChanged = true;
            }

            RECT curRect;
            bool boundsChanged = !GetWindowRect(hwnd, out curRect) ||
                                 curRect.Left != targetBounds.Left ||
                                 curRect.Top != targetBounds.Top ||
                                 curRect.Width != targetBounds.Width ||
                                 curRect.Height != targetBounds.Height;

            IntPtr insertAfter = GetDesktopOverlayInsertAfter(hwnd);
            bool needsZOrder = !IsDirectlyAboveDesktop(hwnd);

            if (!styleChanged && !boundsChanged && !needsZOrder)
                return;

            uint flags = SWP_NOACTIVATE;
            if (!needsZOrder) flags |= SWP_NOZORDER;
            if (!boundsChanged) flags |= (SWP_NOMOVE | SWP_NOSIZE);
            if (styleChanged) flags |= SWP_FRAMECHANGED;
            if (!IsWindowVisible(hwnd)) flags |= SWP_SHOWWINDOW;

            SetWindowPos(
                hwnd, insertAfter,
                targetBounds.Left, targetBounds.Top,
                targetBounds.Width, targetBounds.Height,
                flags);
        }

        private static bool IsDirectlyAboveDesktop(IntPtr hwnd)
        {
            if (hwnd == IntPtr.Zero) return false;
            IntPtr progman = FindWindow("Progman", null);
            if (progman == IntPtr.Zero) return false;

            IntPtr next = GetWindow(hwnd, GW_HWNDNEXT);
            if (next == progman) return true;

            // Classic Windows 10/11 22H2/23H2 may have a top-level WorkerW directly above Progman
            var sb = new StringBuilder(64);
            while (next != IntPtr.Zero)
            {
                if (next == progman) return true;
                sb.Length = 0;
                GetClassName(next, sb, sb.Capacity);
                string cls = sb.ToString();
                if (cls == "WorkerW" || cls == "LiteWall_DesktopHost")
                {
                    next = GetWindow(next, GW_HWNDNEXT);
                    continue;
                }
                return false;
            }
            return false;
        }

        private static IntPtr GetDesktopOverlayInsertAfter(IntPtr hwnd)
        {
            IntPtr progman = FindWindow("Progman", null);
            if (progman != IntPtr.Zero)
            {
                // Insert directly above Progman (which is directly below the window above Progman)
                IntPtr aboveProgman = GetWindow(progman, GW_HWNDPREV);
                if (aboveProgman != IntPtr.Zero && aboveProgman != hwnd)
                {
                    // Skip past other LiteWall overlay hosts so multi-monitor overlays stay grouped cleanly
                    return aboveProgman;
                }
            }
            return HWND_BOTTOM;
        }

        public static void EnforceBottomZOrder(IntPtr hwnd, IntPtr lParam)
        {
            if (lParam == IntPtr.Zero) return;
            try
            {
                var wp = (WINDOWPOS)Marshal.PtrToStructure(lParam, typeof(WINDOWPOS));

                // Never force a Z-order change when Windows didn't request one (prevents 1-frame flicker).
                if ((wp.flags & SWP_NOZORDER) != 0)
                    return;

                // If we are already seated directly above Progman/WorkerW, suppress any reorder
                // that would momentarily push us behind the static desktop wallpaper.
                if (hwnd != IntPtr.Zero && IsDirectlyAboveDesktop(hwnd))
                {
                    wp.flags |= SWP_NOZORDER;
                    Marshal.StructureToPtr(wp, lParam, true);
                    return;
                }

                wp.hwndInsertAfter = GetDesktopOverlayInsertAfter(hwnd);
                Marshal.StructureToPtr(wp, lParam, true);
            }
            catch { }
        }

        /// <summary>
        /// Attaches the wallpaper window to WorkerW and sizes it to cover the primary monitor.
        /// </summary>
        public static bool EmbedWindowToDesktop(IntPtr hwnd)
        {
            return EnsureWindowEmbedded(hwnd, Screen.PrimaryScreen.Bounds) != IntPtr.Zero;
        }

        public static void PositionToPrimaryMonitor(IntPtr hwnd, IntPtr workerw)
        {
            PositionToBounds(hwnd, workerw, Screen.PrimaryScreen.Bounds);
        }

        public static bool PositionToBounds(IntPtr hwnd, IntPtr workerw, Rectangle targetBounds)
        {
            RECT workerRect;
            int offsetX = targetBounds.Left;
            int offsetY = targetBounds.Top;

            if (workerw != IntPtr.Zero && GetWindowRect(workerw, out workerRect))
            {
                offsetX = targetBounds.Left - workerRect.Left;
                offsetY = targetBounds.Top - workerRect.Top;
            }
            else
            {
                var virt = SystemInformation.VirtualScreen;
                offsetX = targetBounds.Left - virt.Left;
                offsetY = targetBounds.Top - virt.Top;
            }

            return MoveWindow(hwnd, offsetX, offsetY, targetBounds.Width, targetBounds.Height, true);
        }

        [DllImport("user32.dll")]
        private static extern IntPtr GetWindow(IntPtr hWnd, uint uCmd);

        private const uint GW_HWNDNEXT = 2;
        private const int DWMWA_CLOAKED = 14;

        /// <summary>
        /// Returns true if another visible, non-desktop application window overlaps behind selfHwnd.
        /// Used when Windows Transparency Effects are OFF so LiteWall adapts to whatever app/tab is
        /// actually underneath instead of showing the desktop wallpaper over another app.
        /// </summary>
        public static bool IsAppWindowBehind(IntPtr selfHwnd)
        {
            if (!IsValidWindow(selfHwnd)) return false;

            RECT selfRect;
            if (!GetWindowRect(selfHwnd, out selfRect)) return false;
            int selfW = selfRect.Right - selfRect.Left;
            int selfH = selfRect.Bottom - selfRect.Top;
            if (selfW <= 0 || selfH <= 0) return false;
            long selfArea = (long)selfW * selfH;

            uint myPid = (uint)System.Diagnostics.Process.GetCurrentProcess().Id;
            IntPtr cur = GetWindow(selfHwnd, GW_HWNDNEXT);
            int guard = 0;

            while (cur != IntPtr.Zero && guard++ < 120)
            {
                if (IsWindowVisible(cur) && !IsIconic(cur))
                {
                    uint pid;
                    GetWindowThreadProcessId(cur, out pid);
                    if (pid != myPid)
                    {
                        int cloaked = 0;
                        try { DwmGetWindowAttribute(cur, DWMWA_CLOAKED, out cloaked, sizeof(int)); } catch { }
                        if (cloaked == 0)
                        {
                            var cls = new StringBuilder(64);
                            GetClassName(cur, cls, cls.Capacity);
                            string clsName = cls.ToString();
                            if (clsName != "Progman" &&
                                clsName != "WorkerW" &&
                                clsName != "Shell_TrayWnd" &&
                                clsName != "Shell_SecondaryTrayWnd" &&
                                clsName != "Windows.UI.Core.CoreWindow")
                            {
                                RECT r;
                                if (GetWindowRect(cur, out r))
                                {
                                    int ix1 = Math.Max(selfRect.Left, r.Left);
                                    int iy1 = Math.Max(selfRect.Top, r.Top);
                                    int ix2 = Math.Min(selfRect.Right, r.Right);
                                    int iy2 = Math.Min(selfRect.Bottom, r.Bottom);
                                    if (ix2 > ix1 && iy2 > iy1)
                                    {
                                        long interArea = (long)(ix2 - ix1) * (iy2 - iy1);
                                        if (interArea * 100 >= selfArea * 12) // overlaps >= 12%
                                        {
                                            int ex = GetWindowLong(cur, GWL_EXSTYLE);
                                            if ((ex & WS_EX_TOOLWINDOW) == 0)
                                                return true;
                                        }
                                    }
                                }
                            }
                        }
                    }
                }
                cur = GetWindow(cur, GW_HWNDNEXT);
            }

            return false;
        }

        [DllImport("dwmapi.dll")]
        private static extern int DwmGetWindowAttribute(IntPtr hwnd, int dwAttribute, out int pvAttribute, int cbAttribute);

        public static string GetStaticDesktopWallpaperPath()
        {
            try
            {
                var sb = new StringBuilder(512);
                if (SystemParametersInfo(SPI_GETDESKWALLPAPER, (uint)sb.Capacity, sb, 0))
                {
                    string wallPath = sb.ToString();
                    if (!string.IsNullOrEmpty(wallPath) && System.IO.File.Exists(wallPath))
                        return wallPath;
                }
            }
            catch { }
            return null;
        }

        /// <summary>
        /// Forces Windows desktop to repaint the static wallpaper cleanly after exit.
        /// </summary>
        public static void RefreshDesktopWallpaper()
        {
            try
            {
                var sb = new StringBuilder(512);
                if (SystemParametersInfo(SPI_GETDESKWALLPAPER, (uint)sb.Capacity, sb, 0))
                {
                    string wallPath = sb.ToString();
                    if (!string.IsNullOrEmpty(wallPath))
                    {
                        SystemParametersInfo(SPI_SETDESKWALLPAPER, 0, wallPath, SPIF_SENDCHANGE);
                    }
                }
            }
            catch
            {
                // Ignore
            }
        }

        /// <summary>
        /// Lightweight check whether wallpaper playback should be auto-paused right now.
        /// </summary>
        public static bool ShouldAutoPause(AutoPauseMode mode, bool pauseOnBattery, out string reason)
        {
            return ShouldAutoPause(mode, pauseOnBattery, false, out reason);
        }

        public static bool ShouldAutoPause(AutoPauseMode mode, bool pauseOnBattery, bool checkAllMonitors, out string reason)
        {
            reason = "";

            if (pauseOnBattery && SystemInformation.PowerStatus.PowerLineStatus == PowerLineStatus.Offline)
            {
                reason = "Battery Power";
                return true;
            }

            if (mode == AutoPauseMode.Off)
                return false;

            // 1. Check Windows Shell Notification State (very fast, catches DirectX/Vulkan fullscreen games & lock screen)
            QUERY_USER_NOTIFICATION_STATE state;
            if (SHQueryUserNotificationState(out state) == 0)
            {
                switch (state)
                {
                    case QUERY_USER_NOTIFICATION_STATE.QUNS_RUNNING_D3D_FULL_SCREEN:
                        reason = "Fullscreen Game";
                        return true;
                    case QUERY_USER_NOTIFICATION_STATE.QUNS_BUSY:
                        reason = "Fullscreen App";
                        return true;
                    case QUERY_USER_NOTIFICATION_STATE.QUNS_PRESENTATION_MODE:
                        reason = "Presentation Mode";
                        return true;
                    case QUERY_USER_NOTIFICATION_STATE.QUNS_NOT_PRESENT:
                        reason = "Screen Locked";
                        return true;
                }
            }

            // 2. Check Foreground Window bounds (catches Borderless Fullscreen games, YouTube/VLC fullscreen, & Maximized windows)
            IntPtr fg = GetForegroundWindow();
            if (fg == IntPtr.Zero || !IsWindowVisible(fg) || IsIconic(fg))
                return false;

            // Ignore our own process
            uint fgPid;
            GetWindowThreadProcessId(fg, out fgPid);
            if (fgPid == (uint)Process.GetCurrentProcess().Id)
                return false;

            // Ignore Desktop & Shell system windows
            var classSb = new StringBuilder(128);
            GetClassName(fg, classSb, classSb.Capacity);
            string cls = classSb.ToString();
            if (cls == "Progman" || cls == "WorkerW" || cls == "Shell_TrayWnd" ||
                cls == "Shell_SecondaryTrayWnd" || cls == "NotifyIconOverflowWindow" ||
                cls == "DV2ControlHost" || cls == "Windows.UI.Core.CoreWindow")
            {
                return false;
            }

            RECT winRect;
            if (!GetWindowRect(fg, out winRect))
                return false;

            // Check monitor where the foreground window lives
            IntPtr hMon = MonitorFromWindow(fg, MONITOR_DEFAULTTONEAREST);
            var mi = new MONITORINFO { cbSize = Marshal.SizeOf(typeof(MONITORINFO)) };
            if (!GetMonitorInfo(hMon, ref mi))
                return false;

            if (!checkAllMonitors)
            {
                var primary = Screen.PrimaryScreen.Bounds;
                bool onPrimary = Math.Abs(mi.rcMonitor.Left - primary.Left) <= 2 &&
                                 Math.Abs(mi.rcMonitor.Top - primary.Top) <= 2;
                if (!onPrimary)
                    return false;
            }

            const int tolerance = 4;
            bool isFullscreen =
                winRect.Left <= mi.rcMonitor.Left + tolerance &&
                winRect.Top <= mi.rcMonitor.Top + tolerance &&
                winRect.Right >= mi.rcMonitor.Right - tolerance &&
                winRect.Bottom >= mi.rcMonitor.Bottom - tolerance;

            if (isFullscreen)
            {
                reason = "Fullscreen: " + GetSafeProcessName(fgPid);
                return true;
            }

            if (mode == AutoPauseMode.FullscreenOrMaximized)
            {
                bool coversWorkArea =
                    IsZoomed(fg) ||
                    (winRect.Left <= mi.rcWork.Left + tolerance &&
                     winRect.Top <= mi.rcWork.Top + tolerance &&
                     winRect.Right >= mi.rcWork.Right - tolerance &&
                     winRect.Bottom >= mi.rcWork.Bottom - tolerance);

                if (coversWorkArea)
                {
                    reason = "Maximized: " + GetSafeProcessName(fgPid);
                    return true;
                }
            }

            return false;
        }

        private static string GetSafeProcessName(uint pid)
        {
            try
            {
                using (var proc = Process.GetProcessById((int)pid))
                {
                    return proc.ProcessName;
                }
            }
            catch
            {
                return "App";
            }
        }
    }
}
