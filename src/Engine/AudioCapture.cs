using System;
using System.Runtime.InteropServices;
using System.Threading;

namespace AuraWall.Engine
{
    // Real-time WASAPI Desktop Audio Loopback capture with 256-pt Radix-2 FFT -> 32 logarithmic bands
    // Zero external libraries. Only runs when audio visualizer or other-app audio detection is enabled.
    internal sealed class AudioCapture : IDisposable
    {
        private static readonly Guid CLSID_MMDeviceEnumerator = new Guid("BCDE0395-E52F-467C-8E3D-C4579291692E");
        private static readonly Guid IID_IMMDeviceEnumerator = new Guid("A95664D2-9614-4F35-A746-DE8DB63617E6");
        private static readonly Guid IID_IAudioClient = new Guid("1CB9AD4C-DBFA-4c32-B178-C2F568A703B2");
        private static readonly Guid IID_IAudioCaptureClient = new Guid("C8ADBD64-E71E-48a0-A4DE-185C395CD317");

        private const uint CLSCTX_ALL = 23;
        private const uint AUDCLNT_SHAREMODE_SHARED = 0;
        private const uint AUDCLNT_STREAMFLAGS_LOOPBACK = 0x00020000;

        [DllImport("ole32.dll")]
        private static extern int CoCreateInstance(ref Guid rclsid, IntPtr pUnkOuter, uint dwClsContext, ref Guid riid, out IntPtr ppv);

        [DllImport("ole32.dll")]
        private static extern void CoTaskMemFree(IntPtr pv);

        [DllImport("ole32.dll")]
        private static extern int CoInitializeEx(IntPtr pvReserved, uint dwCoInit);

        [DllImport("ole32.dll")]
        private static extern void CoUninitialize();

        [StructLayout(LayoutKind.Sequential)]
        private struct WAVEFORMATEX
        {
            public ushort wFormatTag;
            public ushort nChannels;
            public uint nSamplesPerSec;
            public uint nAvgBytesPerSec;
            public ushort nBlockAlign;
            public ushort wBitsPerSample;
            public ushort cbSize;
        }

        // IMMDeviceEnumerator::GetDefaultAudioEndpoint (slot 4)
        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate int GetDefaultAudioEndpointFn(IntPtr self, int dataFlow, int role, out IntPtr ppEndpoint);
        // IMMDevice::Activate (slot 3)
        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate int DeviceActivateFn(IntPtr self, ref Guid iid, uint clsCtx, IntPtr activationParams, out IntPtr ppInterface);
        // IAudioClient
        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate int AudioClientInitFn(IntPtr self, uint shareMode, uint streamFlags, long hnsBufferDuration, long hnsPeriodicity, IntPtr pFormat, IntPtr audioSessionGuid);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate int AudioClientGetMixFormatFn(IntPtr self, out IntPtr ppFormat);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate int AudioClientNoArgFn(IntPtr self);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate int AudioClientGetServiceFn(IntPtr self, ref Guid riid, out IntPtr ppv);
        // IAudioCaptureClient
        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate int CaptureGetBufferFn(IntPtr self, out IntPtr ppData, out uint pNumFrames, out uint pdwFlags, out ulong devicePos, out ulong qpcPos);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate int CaptureReleaseBufferFn(IntPtr self, uint numFrames);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate int CaptureGetNextPacketSizeFn(IntPtr self, out uint pFrames);

        private Thread _thread;
        private volatile bool _running;
        private readonly float[] _bands = new float[32];
        private readonly object _lock = new object();
        private float _energy;
        private bool _hasExternalAudio;

        public float Energy { get { lock (_lock) return _energy; } }
        public bool HasExternalAudio { get { lock (_lock) return _hasExternalAudio; } }
        public bool IsRunning => _running;

        public void CopyBands(float[] dst32, float sensitivity)
        {
            lock (_lock)
            {
                for (int i = 0; i < 32; i++)
                {
                    float v = _bands[i] * sensitivity;
                    dst32[i] = v > 1.0f ? 1.0f : (v < 0.0f ? 0.0f : v);
                }
            }
        }

        public void Start()
        {
            if (_running) return;
            _running = true;
            _thread = new Thread(CaptureLoop) { IsBackground = true, Name = "AuraWall-AudioLoopback" };
            _thread.Start();
        }

        public void Stop()
        {
            _running = false;
            try { _thread?.Join(400); } catch { }
            _thread = null;
            lock (_lock)
            {
                Array.Clear(_bands, 0, _bands.Length);
                _energy = 0f;
                _hasExternalAudio = false;
            }
        }

        private void CaptureLoop()
        {
            CoInitializeEx(IntPtr.Zero, 0 /* COINIT_MULTITHREADED */);
            IntPtr enumerator = IntPtr.Zero;
            IntPtr device = IntPtr.Zero;
            IntPtr audioClient = IntPtr.Zero;
            IntPtr captureClient = IntPtr.Zero;
            IntPtr mixFormatPtr = IntPtr.Zero;

            try
            {
                Guid clsid = CLSID_MMDeviceEnumerator;
                Guid iidEnum = IID_IMMDeviceEnumerator;
                if (CoCreateInstance(ref clsid, IntPtr.Zero, CLSCTX_ALL, ref iidEnum, out enumerator) < 0) return;

                if (NativeD3D11.GetVTableDelegate<GetDefaultAudioEndpointFn>(enumerator, 4)(enumerator, 0, 0, out device) < 0) return;

                Guid iidClient = IID_IAudioClient;
                if (NativeD3D11.GetVTableDelegate<DeviceActivateFn>(device, 3)(device, ref iidClient, CLSCTX_ALL, IntPtr.Zero, out audioClient) < 0) return;

                if (NativeD3D11.GetVTableDelegate<AudioClientGetMixFormatFn>(audioClient, 8)(audioClient, out mixFormatPtr) < 0) return;

                var fmt = Marshal.PtrToStructure<WAVEFORMATEX>(mixFormatPtr);
                int channels = Math.Max(1, (int)fmt.nChannels);
                int bits = fmt.wBitsPerSample;
                bool isFloat = (fmt.wFormatTag == 3) || (fmt.wFormatTag == 0xFFFE && bits == 32);

                // Buffer duration: 50ms in 100-ns units
                if (NativeD3D11.GetVTableDelegate<AudioClientInitFn>(audioClient, 3)(
                    audioClient, AUDCLNT_SHAREMODE_SHARED, AUDCLNT_STREAMFLAGS_LOOPBACK, 500000, 0, mixFormatPtr, IntPtr.Zero) < 0) return;

                Guid iidCap = IID_IAudioCaptureClient;
                if (NativeD3D11.GetVTableDelegate<AudioClientGetServiceFn>(audioClient, 14)(audioClient, ref iidCap, out captureClient) < 0) return;

                if (NativeD3D11.GetVTableDelegate<AudioClientNoArgFn>(audioClient, 10)(audioClient) < 0) return; // Start

                const int FFT_N = 256;
                float[] ring = new float[FFT_N];
                int ringPos = 0;
                double[] real = new double[FFT_N];
                double[] imag = new double[FFT_N];
                float[] smoothBands = new float[32];
                float[] rawSampleBuf = new float[8192];

                var getNext = NativeD3D11.GetVTableDelegate<CaptureGetNextPacketSizeFn>(captureClient, 5);
                var getBuf = NativeD3D11.GetVTableDelegate<CaptureGetBufferFn>(captureClient, 3);
                var relBuf = NativeD3D11.GetVTableDelegate<CaptureReleaseBufferFn>(captureClient, 4);

                while (_running)
                {
                    Thread.Sleep(16);
                    uint packetFrames;
                    bool gotAudio = false;
                    float peak = 0f;

                    while (_running && getNext(captureClient, out packetFrames) == 0 && packetFrames > 0)
                    {
                        IntPtr dataPtr;
                        uint framesAvailable, flags;
                        ulong devPos, qpcPos;
                        if (getBuf(captureClient, out dataPtr, out framesAvailable, out flags, out devPos, out qpcPos) != 0)
                            break;

                        try
                        {
                            bool silent = (flags & 2) != 0; // AUDCLNT_BUFFERFLAGS_SILENT
                            if (!silent && dataPtr != IntPtr.Zero && framesAvailable > 0)
                            {
                                int count = (int)framesAvailable;
                                if (isFloat)
                                {
                                    int floatsToRead = Math.Min(count * channels, rawSampleBuf.Length);
                                    Marshal.Copy(dataPtr, rawSampleBuf, 0, floatsToRead);
                                    int stepFrames = floatsToRead / channels;
                                    for (int i = 0; i < stepFrames; i++)
                                    {
                                        float mono = 0f;
                                        for (int c = 0; c < channels; c++) mono += rawSampleBuf[i * channels + c];
                                        mono /= channels;
                                        float a = Math.Abs(mono);
                                        if (a > peak) peak = a;
                                        ring[ringPos] = mono;
                                        ringPos = (ringPos + 1) & (FFT_N - 1);
                                    }
                                }
                                else if (bits == 16)
                                {
                                    int bytes = count * channels * 2;
                                    byte[] tmp = new byte[Math.Min(bytes, 16384)];
                                    Marshal.Copy(dataPtr, tmp, 0, tmp.Length);
                                    int stepFrames = tmp.Length / (channels * 2);
                                    for (int i = 0; i < stepFrames; i++)
                                    {
                                        short s = BitConverter.ToInt16(tmp, i * channels * 2);
                                        float mono = s / 32768f;
                                        float a = Math.Abs(mono);
                                        if (a > peak) peak = a;
                                        ring[ringPos] = mono;
                                        ringPos = (ringPos + 1) & (FFT_N - 1);
                                    }
                                }
                                gotAudio = true;
                            }
                        }
                        finally
                        {
                            relBuf(captureClient, framesAvailable);
                        }
                    }

                    if (gotAudio)
                    {
                        // Hann window + Radix-2 FFT
                        for (int i = 0; i < FFT_N; i++)
                        {
                            int idx = (ringPos + i) & (FFT_N - 1);
                            double w = 0.5 * (1.0 - Math.Cos(2.0 * Math.PI * i / (FFT_N - 1)));
                            real[i] = ring[idx] * w;
                            imag[i] = 0.0;
                        }
                        ComputeFFT(real, imag, FFT_N);

                        float energySum = 0f;
                        for (int b = 0; b < 32; b++)
                        {
                            // Logarithmic bin mapping across 1..127
                            int b0 = Math.Max(1, (int)Math.Pow(127.0, b / 32.0));
                            int b1 = Math.Max(b0 + 1, (int)Math.Pow(127.0, (b + 1) / 32.0));
                            if (b1 > 127) b1 = 127;

                            double mag = 0;
                            for (int k = b0; k <= b1; k++)
                            {
                                double m = Math.Sqrt(real[k] * real[k] + imag[k] * imag[k]) / (FFT_N * 0.25);
                                if (m > mag) mag = m;
                            }
                            float val = (float)Math.Min(1.0, Math.Pow(mag * 3.2, 0.72));
                            smoothBands[b] = val > smoothBands[b]
                                ? smoothBands[b] * 0.35f + val * 0.65f
                                : smoothBands[b] * 0.80f + val * 0.20f;
                            if (b < 8) energySum += smoothBands[b];
                        }

                        lock (_lock)
                        {
                            Array.Copy(smoothBands, _bands, 32);
                            _energy = energySum / 8.0f;
                            _hasExternalAudio = peak > 0.008f;
                        }
                    }
                    else
                    {
                        // Decay smoothly when silent
                        lock (_lock)
                        {
                            for (int b = 0; b < 32; b++)
                            {
                                smoothBands[b] *= 0.82f;
                                _bands[b] = smoothBands[b];
                            }
                            _energy *= 0.82f;
                            _hasExternalAudio = false;
                        }
                    }
                }

                try { NativeD3D11.GetVTableDelegate<AudioClientNoArgFn>(audioClient, 11)(audioClient); } catch { } // Stop
            }
            catch { }
            finally
            {
                if (mixFormatPtr != IntPtr.Zero) CoTaskMemFree(mixFormatPtr);
                NativeD3D11.SafeRelease(ref captureClient);
                NativeD3D11.SafeRelease(ref audioClient);
                NativeD3D11.SafeRelease(ref device);
                NativeD3D11.SafeRelease(ref enumerator);
                CoUninitialize();
            }
        }

        private static void ComputeFFT(double[] re, double[] im, int n)
        {
            int j = 0;
            for (int i = 1; i < n; i++)
            {
                int bit = n >> 1;
                for (; (j & bit) != 0; bit >>= 1) j ^= bit;
                j ^= bit;
                if (i < j)
                {
                    double tr = re[i]; re[i] = re[j]; re[j] = tr;
                    double ti = im[i]; im[i] = im[j]; im[j] = ti;
                }
            }
            for (int len = 2; len <= n; len <<= 1)
            {
                double ang = -2.0 * Math.PI / len;
                double wlenR = Math.Cos(ang);
                double wlenI = Math.Sin(ang);
                for (int i = 0; i < n; i += len)
                {
                    double wR = 1.0, wI = 0.0;
                    int half = len >> 1;
                    for (int k = 0; k < half; k++)
                    {
                        double uR = re[i + k], uI = im[i + k];
                        double vR = re[i + k + half] * wR - im[i + k + half] * wI;
                        double vI = re[i + k + half] * wI + im[i + k + half] * wR;
                        re[i + k] = uR + vR; im[i + k] = uI + vI;
                        re[i + k + half] = uR - vR; im[i + k + half] = uI - vI;
                        double nxtR = wR * wlenR - wI * wlenI;
                        wI = wR * wlenI + wI * wlenR;
                        wR = nxtR;
                    }
                }
            }
        }

        public void Dispose() => Stop();
    }
}
