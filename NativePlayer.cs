using System;
using System.Runtime.InteropServices;
using System.Windows.Threading;

namespace LiteWall
{
    // COM methods follow the Windows SDK vtable order. Unused slots are never called.
    [ComImport, Guid("2cd2d921-c447-44a7-a13c-4adabfc247e3"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMfAttributes
    {
        void GetItem(); void GetItemType(); void CompareItem(); void Compare();
        void GetUINT32(); void GetUINT64(); void GetDouble(); void GetGUID();
        void GetStringLength(); void GetString(); void GetAllocatedString();
        void GetBlobSize(); void GetBlob(); void GetAllocatedBlob(); void GetUnknown();
        void SetItem(); void DeleteItem(); void DeleteAllItems(); void SetUINT32();
        void SetUINT64(ref Guid key, long value);
        void SetDouble(); void SetGUID(); void SetString(); void SetBlob();
        void SetUnknown(ref Guid key, [MarshalAs(UnmanagedType.IUnknown)] object value);
    }

    [ComImport, Guid("eb533d5d-2db6-40f8-97a9-494692014f07"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IDxgiManager
    {
        void CloseDeviceHandle(); void GetVideoService(); void LockDevice(); void OpenDeviceHandle();
        void ResetDevice([MarshalAs(UnmanagedType.IUnknown)] object device, uint token);
    }

    [ComImport, Guid("9B7E4E00-342C-4106-A19F-4F2704F689F0"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMultithread
    {
        void Enter(); void Leave();
        [PreserveSig] int SetMultithreadProtected(int enable);
    }

    [ComImport, Guid("4D645ACE-26AA-4688-9BE1-DF3516990B93"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IEngineFactory
    {
        void CreateInstance(uint flags, IMfAttributes attributes, [MarshalAs(UnmanagedType.IUnknown)] out object engine);
    }

    [ComVisible(true), Guid("fee7c112-e776-42b5-9bbf-0048524e2bd5"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    public interface IEngineNotify
    {
        [PreserveSig] int EventNotify(uint code, IntPtr param, uint detail);
    }

    [ComVisible(true), ClassInterface(ClassInterfaceType.None)]
    public sealed class EngineNotify : IEngineNotify
    {
        internal Action<uint,uint> Notify;
        public int EventNotify(uint code, IntPtr param, uint detail)
        {
            try
            {
                var handler = Notify;
                if (handler != null && (code == 5 || code == 10 || code == 13 || code == 1000 || code == 1009))
                    handler(code, detail);
            }
            catch { } // Never propagate managed exceptions onto an MF worker thread.
            return 0;
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    struct Crop { public float Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)]
    struct Destination { public int Left, Top, Right, Bottom; }

    [ComImport, Guid("83015ead-b1e6-40d0-a98a-37145ffe1ad1"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IEngineEx
    {
        void GetError(); void SetErrorCode(); void SetSourceElements();
        void SetSource([MarshalAs(UnmanagedType.BStr)] string url);
        void GetCurrentSource(); void GetNetworkState(); void GetPreload(); void SetPreload();
        void GetBuffered(); void Load(); void CanPlayType(); void GetReadyState(); void IsSeeking();
        [PreserveSig] double GetCurrentTime();
        void SetCurrentTime(double seconds);
        void GetStartTime(); void GetDuration(); void IsPaused(); void GetDefaultPlaybackRate();
        void SetDefaultPlaybackRate(); void GetPlaybackRate(); void SetPlaybackRate(); void GetPlayed();
        void GetSeekable(); void IsEnded(); void GetAutoPlay(); void SetAutoPlay(); void GetLoop();
        void SetLoop(int value); void Play(); void Pause(); void GetMuted();
        void SetMuted(int value); void GetVolume(); void SetVolume(double value);
        void HasVideo(); void HasAudio(); void GetNativeVideoSize(out uint width, out uint height);
        void GetVideoAspectRatio(out uint x, out uint y);
        void Shutdown(); void TransferVideoFrame(); void OnVideoStreamTick();
        void SetSourceFromByteStream(); void GetStatistics();
        void UpdateVideoStream(ref Crop source, ref Destination destination, IntPtr border);
    }

    internal sealed class NativePlayer : IDisposable
    {
        [DllImport("mfplat.dll", PreserveSig=false)] static extern void MFStartup(int version, int flags);
        [DllImport("mfplat.dll")] static extern int MFShutdown();
        [DllImport("mfplat.dll", PreserveSig=false)] static extern void MFCreateAttributes(out IMfAttributes attributes, int count);
        [DllImport("mfplat.dll", PreserveSig=false)] static extern void MFCreateDXGIDeviceManager(out uint token, out IDxgiManager manager);
        [DllImport("d3d11.dll", PreserveSig=false)]
        static extern void D3D11CreateDevice(IntPtr adapter, int driver, IntPtr software, uint flags,
            IntPtr levels, uint count, uint sdk, [MarshalAs(UnmanagedType.IUnknown)] out object device,
            IntPtr level, IntPtr context);

        readonly EngineNotify notify = new EngineNotify();
        readonly Dispatcher ui = Dispatcher.CurrentDispatcher;
        IEngineEx engine;
        object device;
        IDxgiManager manager;
        bool started;
        public event Action<uint,uint> Changed;

        public NativePlayer(IntPtr hwnd)
        {
            IMfAttributes attrs = null;
            object factory = null;
            try
            {
                MFStartup(0x20070, 0);
                started = true;
                // Hardware device with BGRA and video support. MF may still choose a software decoder.
                D3D11CreateDevice(IntPtr.Zero, 1, IntPtr.Zero, 0x820, IntPtr.Zero, 0, 7,
                    out device, IntPtr.Zero, IntPtr.Zero);
                ((IMultithread)device).SetMultithreadProtected(1);
                uint token;
                MFCreateDXGIDeviceManager(out token, out manager);
                manager.ResetDevice(device, token);
                MFCreateAttributes(out attrs, 3);
                Guid callbackKey = new Guid("c60381b8-83a4-41f8-a3d0-de05076849a9");
                Guid managerKey = new Guid("065702da-1094-486d-8617-ee7cc4ee4648");
                Guid windowKey = new Guid("d988879b-67c9-4d92-baa7-6eadd446039d");
                notify.Notify = (code, detail) => ui.BeginInvoke(new Action(() =>
                {
                    if (engine != null && Changed != null) Changed(code, detail);
                }));
                attrs.SetUnknown(ref callbackKey, notify);
                attrs.SetUnknown(ref managerKey, manager);
                attrs.SetUINT64(ref windowKey, hwnd.ToInt64());
                factory = Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid("b44392da-499b-446b-a4cb-005fead0e6d5")));
                object instance;
                ((IEngineFactory)factory).CreateInstance(0, attrs, out instance);
                engine = (IEngineEx)instance;
                engine.SetLoop(1);
            }
            catch { Dispose(); throw; }
            finally { Release(factory); Release(attrs); }
        }

        public void Open(string path) { engine.SetSource(new Uri(path, UriKind.Absolute).AbsoluteUri); engine.Load(); }
        public void Play() { engine.Play(); }
        public void Pause() { engine.Pause(); }
        public void Seek(double seconds) { engine.SetCurrentTime(seconds); }
        public double Position { get { return engine.GetCurrentTime(); } }
        public void Audio(bool muted, double volume)
        {
            engine.SetMuted(muted ? 1 : 0);
            engine.SetVolume(Math.Max(0, Math.Min(1, volume)));
        }

        public void Resize(int width, int height, VideoStretchMode stretch)
        {
            uint x, y;
            engine.GetVideoAspectRatio(out x, out y);
            if (x == 0 || y == 0) engine.GetNativeVideoSize(out x, out y);
            if (x == 0 || y == 0 || width <= 0 || height <= 0) return;
            double ratio = (double)x * height / ((double)y * width);
            var src = new Crop { Right = 1, Bottom = 1 };
            var dst = new Destination { Right = width, Bottom = height };
            if (stretch == VideoStretchMode.UniformToFill)
            {
                src.Left = (float)(0.5 * (1 - Math.Min(1, 1 / ratio)));
                src.Top = (float)(0.5 * (1 - Math.Min(1, ratio)));
                src.Right -= src.Left;
                src.Bottom -= src.Top;
            }
            else if (stretch == VideoStretchMode.Uniform)
            {
                dst.Left = (int)(width * 0.5 * (1 - Math.Min(1, ratio)));
                dst.Top = (int)(height * 0.5 * (1 - Math.Min(1, 1 / ratio)));
                dst.Right -= dst.Left;
                dst.Bottom -= dst.Top;
            }
            engine.UpdateVideoStream(ref src, ref dst, IntPtr.Zero);
        }

        static void Release(object value) { if (value != null) Marshal.ReleaseComObject(value); }
        public void Dispose()
        {
            notify.Notify = null;
            Changed = null;
            if (engine != null)
            {
                try { engine.Shutdown(); } catch (COMException) { }
                Release(engine);
                engine = null;
            }
            Release(manager); manager = null;
            Release(device); device = null;
            if (started) { MFShutdown(); started = false; }
        }
    }
}
