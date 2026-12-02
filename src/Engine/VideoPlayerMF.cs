using System;
using System.Runtime.InteropServices;

namespace AuraWall.Engine
{
    // Hardware-accelerated zero-copy video decoder using Windows Media Foundation IMFMediaEngine + IMFDXGIDeviceManager.
    // Thread-safety rule (critical!): IMFMediaEngineNotify::EventNotify runs on MF's internal callback thread while MF
    // holds internal locks — therefore EventNotify NEVER acquires any lock and NEVER calls back into IMFMediaEngine.
    // It only flips volatile flags that the render thread consumes safely!
    internal sealed class VideoPlayerMF : IDisposable
    {
        private const uint MF_VERSION = 0x00020070;
        private const uint MFSTARTUP_FULL = 0;
        private const uint CLSCTX_INPROC_SERVER = 1;

        private static readonly Guid CLSID_MFMediaEngineClassFactory = new Guid("b44392da-499b-446b-a4cb-005fead0e6d5");
        private static readonly Guid IID_IMFMediaEngineClassFactory = new Guid("4D645ACE-26AA-4688-9BE1-DF3516990B93");

        private static readonly Guid MF_MEDIA_ENGINE_CALLBACK = new Guid("C60381B8-83A4-41F8-A3D0-DE05076849A9");
        private static readonly Guid MF_MEDIA_ENGINE_DXGI_MANAGER = new Guid("065702DA-1094-486D-8617-EE7CC4EE4648");
        private static readonly Guid MF_MEDIA_ENGINE_VIDEO_OUTPUT_FORMAT = new Guid("5066893C-8CF9-42BC-8B8A-472212E52726");
        private static readonly Guid MF_LOW_LATENCY = new Guid("9C27891A-ED7A-40E1-88E8-B22727A024EE");

        private const uint MF_MEDIA_ENGINE_EVENT_ERROR = 5;
        private const uint MF_MEDIA_ENGINE_EVENT_LOADEDMETADATA = 11;
        private const uint MF_MEDIA_ENGINE_EVENT_LOADEDDATA = 12;
        private const uint MF_MEDIA_ENGINE_EVENT_CANPLAY = 17;
        private const uint MF_MEDIA_ENGINE_EVENT_CANPLAYTHROUGH = 18;

        private static bool s_mfStarted;
        private static readonly object s_mfLock = new object();

        [DllImport("mfplat.dll")]
        private static extern int MFStartup(uint version, uint dwFlags);

        [DllImport("mfplat.dll")]
        private static extern int MFCreateAttributes(out IntPtr ppMFAttributes, uint cInitialSize);

        [DllImport("mfplat.dll")]
        private static extern int MFCreateDXGIDeviceManager(out uint resetToken, out IntPtr ppDeviceManager);

        [DllImport("ole32.dll")]
        private static extern int CoCreateInstance(
            ref Guid rclsid, IntPtr pUnkOuter, uint dwClsContext, ref Guid riid, out IntPtr ppv);

        [StructLayout(LayoutKind.Sequential)]
        private struct MFVideoNormalizedRect { public float left, top, right, bottom; }

        [StructLayout(LayoutKind.Sequential)]
        private struct MFARGB { public byte rgbBlue, rgbGreen, rgbRed, rgbAlpha; }

        [ComImport]
        [Guid("fee7c112-e776-42b5-9bbf-0048524e2bd5")]
        [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IMFMediaEngineNotify
        {
            [PreserveSig]
            int EventNotify(uint evt, UIntPtr param1, uint param2);
        }

        [ClassInterface(ClassInterfaceType.None)]
        private sealed class MediaEngineCallback : IMFMediaEngineNotify
        {
            private readonly VideoPlayerMF _owner;
            public MediaEngineCallback(VideoPlayerMF owner) { _owner = owner; }
            public int EventNotify(uint evt, UIntPtr param1, uint param2)
            {
                _owner.OnMediaEventLockFree(evt, param1, param2);
                return 0;
            }
        }

        // VTable delegates for IMFAttributes
        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate int AttrSetUINT32Fn(IntPtr self, ref Guid key, uint value);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate int AttrSetUnknownFn(IntPtr self, ref Guid key, IntPtr punk);

        // VTable delegate for IMFDXGIDeviceManager
        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate int DxgiMgrResetDeviceFn(IntPtr self, IntPtr pUnkDevice, uint resetToken);

        // VTable delegate for IMFMediaEngineClassFactory
        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate int FactoryCreateInstanceFn(IntPtr self, uint dwFlags, IntPtr pAttr, out IntPtr ppPlayer);

        // VTable delegates for IMFMediaEngine
        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate int MeSetSourceFn(IntPtr self, IntPtr bstrUrl);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate double MeGetDoubleFn(IntPtr self);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate int MeSetDoubleFn(IntPtr self, double val);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate int MeSetBoolFn(IntPtr self, int val);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate int MeNoArgFn(IntPtr self);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate int MeGetNativeVideoSizeFn(IntPtr self, out uint cx, out uint cy);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate int MeTransferVideoFrameFn(IntPtr self, IntPtr pDstSurf, ref MFVideoNormalizedRect pSrc, ref NativeWin32.RECT pDst, ref MFARGB pBorderClr);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate int MeOnVideoStreamTickFn(IntPtr self, out long pPts);

        private IntPtr _d3dDevice;
        private IntPtr _dxgiMgr;
        private IntPtr _mediaEngine;
        private IntPtr _videoTex;
        private IntPtr _videoSrv;
        private int _texW, _texH;
        private MediaEngineCallback _callback;

        // Lock-free volatile event flags updated by MF callback thread, consumed by render thread
        private volatile bool _evtMetaOrCanPlay;
        private volatile bool _evtError;
        private volatile uint _evtErrorHr;
        private volatile bool _isReady;
        private volatile bool _hasFrame;
        private volatile bool _disposed;

        private bool _needsSeekOnReady;
        private double _pendingSeekSec;
        private bool _paused;

        public int VideoWidth { get; private set; }
        public int VideoHeight { get; private set; }
        public double DurationSec { get; private set; }
        public double LastPositionSec { get; private set; }
        public string LastError { get; private set; } = "";
        public int LastTransferHr { get; private set; }
        public bool HasFrame => _hasFrame && _videoSrv != IntPtr.Zero;
        public bool IsReady => _isReady;
        public IntPtr VideoSRV => _hasFrame ? _videoSrv : IntPtr.Zero;
        public IntPtr VideoTexture => _videoTex;

        public static void EnsureMFStarted()
        {
            lock (s_mfLock)
            {
                if (!s_mfStarted)
                {
                    int hr = MFStartup(MF_VERSION, MFSTARTUP_FULL);
                    if (hr < 0) throw new Exception("MFStartup failed: 0x" + hr.ToString("X8"));
                    s_mfStarted = true;
                }
            }
        }

        public VideoPlayerMF(IntPtr d3dDevice)
        {
            EnsureMFStarted();
            _d3dDevice = d3dDevice;
            NativeD3D11.EnableMultithreadProtection(_d3dDevice);

            uint resetToken;
            int hr = MFCreateDXGIDeviceManager(out resetToken, out _dxgiMgr);
            if (hr < 0) throw new Exception("MFCreateDXGIDeviceManager failed: 0x" + hr.ToString("X8"));

            hr = NativeD3D11.GetVTableDelegate<DxgiMgrResetDeviceFn>(_dxgiMgr, 7)(_dxgiMgr, _d3dDevice, resetToken);
            if (hr < 0) throw new Exception("IMFDXGIDeviceManager.ResetDevice failed: 0x" + hr.ToString("X8"));

            IntPtr attrs = IntPtr.Zero;
            IntPtr factory = IntPtr.Zero;
            IntPtr cbUnk = IntPtr.Zero;
            try
            {
                hr = MFCreateAttributes(out attrs, 4);
                if (hr < 0) throw new Exception("MFCreateAttributes failed: 0x" + hr.ToString("X8"));

                _callback = new MediaEngineCallback(this);
                cbUnk = Marshal.GetIUnknownForObject(_callback);

                var setUnk = NativeD3D11.GetVTableDelegate<AttrSetUnknownFn>(attrs, 27);
                var setU32 = NativeD3D11.GetVTableDelegate<AttrSetUINT32Fn>(attrs, 21);

                Guid kCb = MF_MEDIA_ENGINE_CALLBACK;
                Guid kMgr = MF_MEDIA_ENGINE_DXGI_MANAGER;
                Guid kFmt = MF_MEDIA_ENGINE_VIDEO_OUTPUT_FORMAT;
                Guid kLowLat = MF_LOW_LATENCY;

                hr = setUnk(attrs, ref kCb, cbUnk);
                if (hr < 0) throw new Exception("SetUnknown(CALLBACK) failed: 0x" + hr.ToString("X8"));

                hr = setUnk(attrs, ref kMgr, _dxgiMgr);
                if (hr < 0) throw new Exception("SetUnknown(DXGI_MANAGER) failed: 0x" + hr.ToString("X8"));

                hr = setU32(attrs, ref kFmt, NativeD3D11.DXGI_FORMAT_B8G8R8A8_UNORM);
                if (hr < 0) throw new Exception("SetUINT32(VIDEO_OUTPUT_FORMAT) failed: 0x" + hr.ToString("X8"));

                // Reduce internal decoder buffering to save live RAM
                setU32(attrs, ref kLowLat, 1);

                Guid clsid = CLSID_MFMediaEngineClassFactory;
                Guid iid = IID_IMFMediaEngineClassFactory;
                hr = CoCreateInstance(ref clsid, IntPtr.Zero, CLSCTX_INPROC_SERVER, ref iid, out factory);
                if (hr < 0) throw new Exception("CoCreateInstance(MFMediaEngineClassFactory) failed: 0x" + hr.ToString("X8"));

                hr = NativeD3D11.GetVTableDelegate<FactoryCreateInstanceFn>(factory, 3)(factory, 0, attrs, out _mediaEngine);
                if (hr < 0 || _mediaEngine == IntPtr.Zero)
                    throw new Exception("IMFMediaEngineClassFactory.CreateInstance failed: 0x" + hr.ToString("X8"));
            }
            finally
            {
                NativeD3D11.SafeRelease(ref cbUnk);
                NativeD3D11.SafeRelease(ref factory);
                NativeD3D11.SafeRelease(ref attrs);
            }
        }

        private void OnMediaEventLockFree(uint evt, UIntPtr p1, uint p2)
        {
            if (_disposed) return;
            if (evt == MF_MEDIA_ENGINE_EVENT_LOADEDMETADATA ||
                evt == MF_MEDIA_ENGINE_EVENT_LOADEDDATA ||
                evt == MF_MEDIA_ENGINE_EVENT_CANPLAY ||
                evt == MF_MEDIA_ENGINE_EVENT_CANPLAYTHROUGH)
            {
                _evtMetaOrCanPlay = true;
            }
            else if (evt == MF_MEDIA_ENGINE_EVENT_ERROR)
            {
                _evtErrorHr = p2;
                _evtError = true;
            }
        }

        public void LoadAndPlay(string filePath, double startPositionSec, double playbackRate, double volume, bool muted)
        {
            if (_mediaEngine == IntPtr.Zero || _disposed) return;
            _evtMetaOrCanPlay = false;
            _evtError = false;
            _isReady = false;
            _hasFrame = false;
            _paused = false;
            LastError = "";
            _pendingSeekSec = startPositionSec;
            _needsSeekOnReady = startPositionSec > 0.05;

            NativeD3D11.GetVTableDelegate<MeSetBoolFn>(_mediaEngine, 31)(_mediaEngine, 1); // SetLoop(true)
            NativeD3D11.GetVTableDelegate<MeSetBoolFn>(_mediaEngine, 29)(_mediaEngine, 1); // SetAutoPlay(true)
            NativeD3D11.GetVTableDelegate<MeSetBoolFn>(_mediaEngine, 35)(_mediaEngine, muted ? 1 : 0); // SetMuted
            NativeD3D11.GetVTableDelegate<MeSetDoubleFn>(_mediaEngine, 37)(_mediaEngine, Clamp(volume, 0.0, 1.0)); // SetVolume
            NativeD3D11.GetVTableDelegate<MeSetDoubleFn>(_mediaEngine, 22)(_mediaEngine, Clamp(playbackRate, 0.25, 2.0)); // SetDefaultPlaybackRate
            NativeD3D11.GetVTableDelegate<MeSetDoubleFn>(_mediaEngine, 24)(_mediaEngine, Clamp(playbackRate, 0.25, 2.0)); // SetPlaybackRate

            IntPtr bstr = Marshal.StringToBSTR(filePath);
            try
            {
                int hr = NativeD3D11.GetVTableDelegate<MeSetSourceFn>(_mediaEngine, 6)(_mediaEngine, bstr);
                if (hr < 0) LastError = "SetSource failed: 0x" + hr.ToString("X8");
            }
            finally { Marshal.FreeBSTR(bstr); }
        }

        public void ApplyPlaybackSettings(double playbackRate, double volume, bool muted)
        {
            if (_mediaEngine == IntPtr.Zero || _disposed) return;
            try
            {
                NativeD3D11.GetVTableDelegate<MeSetBoolFn>(_mediaEngine, 35)(_mediaEngine, muted ? 1 : 0);
                NativeD3D11.GetVTableDelegate<MeSetDoubleFn>(_mediaEngine, 37)(_mediaEngine, Clamp(volume, 0.0, 1.0));
                NativeD3D11.GetVTableDelegate<MeSetDoubleFn>(_mediaEngine, 24)(_mediaEngine, Clamp(playbackRate, 0.25, 2.0));
            }
            catch { }
        }

        public void SetPaused(bool pause)
        {
            if (_mediaEngine == IntPtr.Zero || _disposed) return;
            _paused = pause;
            try
            {
                if (pause) NativeD3D11.GetVTableDelegate<MeNoArgFn>(_mediaEngine, 33)(_mediaEngine);
                else NativeD3D11.GetVTableDelegate<MeNoArgFn>(_mediaEngine, 32)(_mediaEngine);
            }
            catch { }
        }

        public double GetCurrentPosition()
        {
            if (_mediaEngine == IntPtr.Zero || _disposed) return LastPositionSec;
            try
            {
                double pos = NativeD3D11.GetVTableDelegate<MeGetDoubleFn>(_mediaEngine, 16)(_mediaEngine);
                if (!double.IsNaN(pos) && !double.IsInfinity(pos) && pos >= 0)
                    LastPositionSec = pos;
            }
            catch { }
            return LastPositionSec;
        }

        private void ProcessPendingEventsOnRenderThread()
        {
            if (_evtError)
            {
                LastError = "MediaFoundation error HR=0x" + _evtErrorHr.ToString("X8");
                return;
            }

            if (_evtMetaOrCanPlay)
            {
                _evtMetaOrCanPlay = false;
                uint cx, cy;
                if (NativeD3D11.GetVTableDelegate<MeGetNativeVideoSizeFn>(_mediaEngine, 40)(_mediaEngine, out cx, out cy) == 0 && cx > 0 && cy > 0)
                {
                    VideoWidth = (int)cx;
                    VideoHeight = (int)cy;
                }
                double dur = NativeD3D11.GetVTableDelegate<MeGetDoubleFn>(_mediaEngine, 19)(_mediaEngine);
                if (!double.IsNaN(dur) && !double.IsInfinity(dur) && dur > 0)
                    DurationSec = dur;

                _isReady = true;

                if (_needsSeekOnReady && _pendingSeekSec > 0.05)
                {
                    _needsSeekOnReady = false;
                    double target = (DurationSec > 0.5) ? (_pendingSeekSec % DurationSec) : _pendingSeekSec;
                    NativeD3D11.GetVTableDelegate<MeSetDoubleFn>(_mediaEngine, 17)(_mediaEngine, target);
                }
                if (!_paused)
                {
                    NativeD3D11.GetVTableDelegate<MeNoArgFn>(_mediaEngine, 32)(_mediaEngine); // Play
                }
            }
        }

        public bool UpdateVideoFrame()
        {
            if (_mediaEngine == IntPtr.Zero || _disposed) return false;

            ProcessPendingEventsOnRenderThread();
            if (_evtError) return false;

            long pts;
            int hrTick = NativeD3D11.GetVTableDelegate<MeOnVideoStreamTickFn>(_mediaEngine, 44)(_mediaEngine, out pts);
            if (hrTick != 0) return false; // S_FALSE (1) means no new frame ready yet

            if (VideoWidth <= 0 || VideoHeight <= 0)
            {
                uint cx, cy;
                if (NativeD3D11.GetVTableDelegate<MeGetNativeVideoSizeFn>(_mediaEngine, 40)(_mediaEngine, out cx, out cy) == 0 && cx > 0 && cy > 0)
                {
                    VideoWidth = (int)cx;
                    VideoHeight = (int)cy;
                }
                else return false;
            }

            EnsureVideoTexture(VideoWidth, VideoHeight);
            if (_videoTex == IntPtr.Zero) return false;

            var srcNorm = new MFVideoNormalizedRect { left = 0f, top = 0f, right = 1f, bottom = 1f };
            var dstRect = new NativeWin32.RECT { Left = 0, Top = 0, Right = VideoWidth, Bottom = VideoHeight };
            var border = new MFARGB { rgbBlue = 0, rgbGreen = 0, rgbRed = 0, rgbAlpha = 255 };
            int hr = NativeD3D11.GetVTableDelegate<MeTransferVideoFrameFn>(_mediaEngine, 43)(
                _mediaEngine, _videoTex, ref srcNorm, ref dstRect, ref border);
            LastTransferHr = hr;
            if (hr == 0)
            {
                _hasFrame = true;
                double pos = NativeD3D11.GetVTableDelegate<MeGetDoubleFn>(_mediaEngine, 16)(_mediaEngine);
                if (!double.IsNaN(pos) && !double.IsInfinity(pos) && pos >= 0) LastPositionSec = pos;
                return true;
            }
            else
            {
                LastError = "TransferVideoFrame HR=0x" + hr.ToString("X8");
            }
            return false;
        }

        private void EnsureVideoTexture(int w, int h)
        {
            if (_videoTex != IntPtr.Zero && _videoSrv != IntPtr.Zero && _texW == w && _texH == h) return;

            NativeD3D11.SafeRelease(ref _videoSrv);
            NativeD3D11.SafeRelease(ref _videoTex);

            var desc = new NativeD3D11.D3D11_TEXTURE2D_DESC
            {
                Width = (uint)w,
                Height = (uint)h,
                MipLevels = 1,
                ArraySize = 1,
                Format = NativeD3D11.DXGI_FORMAT_B8G8R8A8_UNORM,
                SampleDesc = new NativeD3D11.DXGI_SAMPLE_DESC { Count = 1, Quality = 0 },
                Usage = NativeD3D11.D3D11_USAGE_DEFAULT,
                BindFlags = NativeD3D11.D3D11_BIND_RENDER_TARGET | NativeD3D11.D3D11_BIND_SHADER_RESOURCE,
                CPUAccessFlags = 0,
                MiscFlags = 0
            };

            if (NativeD3D11.Device_CreateTexture2D(_d3dDevice, ref desc, IntPtr.Zero, out _videoTex) == 0 && _videoTex != IntPtr.Zero)
            {
                NativeD3D11.Device_CreateSRV(_d3dDevice, _videoTex, out _videoSrv);
                _texW = w;
                _texH = h;
            }
        }

        private static double Clamp(double v, double lo, double hi) => v < lo ? lo : (v > hi ? hi : v);

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            if (_mediaEngine != IntPtr.Zero)
            {
                try
                {
                    double pos = NativeD3D11.GetVTableDelegate<MeGetDoubleFn>(_mediaEngine, 16)(_mediaEngine);
                    if (!double.IsNaN(pos) && !double.IsInfinity(pos) && pos >= 0) LastPositionSec = pos;
                    NativeD3D11.GetVTableDelegate<MeNoArgFn>(_mediaEngine, 33)(_mediaEngine); // Pause
                    NativeD3D11.GetVTableDelegate<MeNoArgFn>(_mediaEngine, 42)(_mediaEngine); // Shutdown (no lock held!)
                }
                catch { }
            }
            NativeD3D11.SafeRelease(ref _mediaEngine);
            NativeD3D11.SafeRelease(ref _videoSrv);
            NativeD3D11.SafeRelease(ref _videoTex);
            NativeD3D11.SafeRelease(ref _dxgiMgr);
            _callback = null;
            _hasFrame = false;
            _isReady = false;
        }
    }
}
