using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using AuraWall.Shared;

namespace AuraWall.Engine
{
    internal sealed class D3D11WallpaperRenderer : IDisposable
    {
        // Exact 16-byte aligned layout matching HLSL cbuffer RenderParams
        [StructLayout(LayoutKind.Sequential)]
        private struct RenderParamsCB
        {
            public float OutputW, OutputH, SourceW, SourceH;
            public float Time, SharpenStrength, BicubicEnabled, ClarityBoost;
            public float Brightness, Contrast, Saturation, HueRadians;
            public float BlurAmount, VignetteAmount, FadeAlpha, FillMode;
            public float MouseX, MouseY, ParallaxStrength, BreathingEnabled;
            public float ParticleType, ParticleIntensity, AudioVizMode, AudioEnergy;
            public float SplitCompare, SplitPos, ShaderPresetId, Padding0;
            [MarshalAs(UnmanagedType.ByValArray, SizeConst = 32)]
            public float[] AudioBands;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct UpscaleParamsCB
        {
            public float OutputW, OutputH, SourceW, SourceH;
            public float SharpenStrength, ClarityBoost, Pad0, Pad1;
        }

        private sealed class GifFrame
        {
            public byte[] Bgra;
            public int DelayMs;
        }

        private IntPtr _hwnd;
        private int _width;
        private int _height;

        private IntPtr _device;
        private IntPtr _context;
        private IntPtr _swapChain;
        private IntPtr _rtv;
        private IntPtr _vs;
        private IntPtr _mediaPs;
        private IntPtr _procPs;
        private IntPtr _sampler;
        private IntPtr _cbuffer;

        // Static / GIF media resources
        private IntPtr _imageTex;
        private IntPtr _imageSrv;
        private List<GifFrame> _gifFrames;
        private int _gifIndex;
        private double _gifAccumMs;

        // Video player (Media Foundation DXGI zero-copy)
        private VideoPlayerMF _video;

        private WallpaperItem _currentItem;
        private float _mouseSmoothX, _mouseSmoothY;
        private float _fadeAlpha = 1.0f;
        private readonly float[] _audioBands = new float[32];

        public bool IsGpuInitialized => _device != IntPtr.Zero && _swapChain != IntPtr.Zero;
        public int NativeWidth { get; private set; }
        public int NativeHeight { get; private set; }
        public int OutputWidth => _width;
        public int OutputHeight => _height;
        public bool IsBelow2K { get; private set; }
        public bool AutoSharpenActive { get; private set; }
        public float EffectiveSharpenStrength { get; private set; }
        public double VideoPositionSec => _video != null ? _video.GetCurrentPosition() : _savedVideoPos;
        public double VideoDurationSec => _video != null ? _video.DurationSec : 0;
        public string LastError { get; private set; } = "";

        private double _savedVideoPos;

        public void InitializeGpu(IntPtr hwnd, int width, int height)
        {
            ReleaseGpu();
            _hwnd = hwnd;
            _width = Math.Max(64, width);
            _height = Math.Max(64, height);
            LastError = "";

            var scDesc = new NativeD3D11.DXGI_SWAP_CHAIN_DESC
            {
                BufferDesc = new NativeD3D11.DXGI_MODE_DESC
                {
                    Width = (uint)_width,
                    Height = (uint)_height,
                    RefreshRate = new NativeD3D11.DXGI_RATIONAL { Numerator = 0, Denominator = 1 },
                    Format = NativeD3D11.DXGI_FORMAT_B8G8R8A8_UNORM
                },
                SampleDesc = new NativeD3D11.DXGI_SAMPLE_DESC { Count = 1, Quality = 0 },
                BufferUsage = NativeD3D11.DXGI_USAGE_RENDER_TARGET_OUTPUT,
                BufferCount = 1,
                OutputWindow = hwnd,
                Windowed = 1,
                SwapEffect = NativeD3D11.DXGI_SWAP_EFFECT_DISCARD,
                Flags = 0
            };

            uint[] levels = { 0xb000 /* 11.0 */, 0xa100 /* 10.1 */, 0xa000 /* 10.0 */ };
            uint chosenLevel;
            int hr = NativeD3D11.D3D11CreateDeviceAndSwapChain(
                IntPtr.Zero, NativeD3D11.D3D_DRIVER_TYPE_HARDWARE, IntPtr.Zero,
                NativeD3D11.D3D11_CREATE_DEVICE_BGRA_SUPPORT | NativeD3D11.D3D11_CREATE_DEVICE_VIDEO_SUPPORT,
                levels, (uint)levels.Length, NativeD3D11.D3D11_SDK_VERSION,
                ref scDesc, out _swapChain, out _device, out chosenLevel, out _context);

            if (hr < 0)
            {
                hr = NativeD3D11.D3D11CreateDeviceAndSwapChain(
                    IntPtr.Zero, NativeD3D11.D3D_DRIVER_TYPE_HARDWARE, IntPtr.Zero,
                    NativeD3D11.D3D11_CREATE_DEVICE_BGRA_SUPPORT,
                    levels, (uint)levels.Length, NativeD3D11.D3D11_SDK_VERSION,
                    ref scDesc, out _swapChain, out _device, out chosenLevel, out _context);
            }

            if (hr < 0)
            {
                // Fallback to WARP software rasterizer if headless/VM
                hr = NativeD3D11.D3D11CreateDeviceAndSwapChain(
                    IntPtr.Zero, NativeD3D11.D3D_DRIVER_TYPE_WARP, IntPtr.Zero,
                    NativeD3D11.D3D11_CREATE_DEVICE_BGRA_SUPPORT,
                    levels, (uint)levels.Length, NativeD3D11.D3D11_SDK_VERSION,
                    ref scDesc, out _swapChain, out _device, out chosenLevel, out _context);
            }
            if (hr < 0) throw new Exception("D3D11CreateDeviceAndSwapChain failed: 0x" + hr.ToString("X8"));

            NativeD3D11.EnableMultithreadProtection(_device);
            CreateBackBufferRTV();
            CompilePipelineShaders();
        }

        private void CreateBackBufferRTV()
        {
            NativeD3D11.SafeRelease(ref _rtv);
            IntPtr backBuf;
            int hr = NativeD3D11.SwapChain_GetBackBuffer(_swapChain, out backBuf);
            if (hr < 0) throw new Exception("SwapChain.GetBuffer failed: 0x" + hr.ToString("X8"));
            try
            {
                hr = NativeD3D11.Device_CreateRTV(_device, backBuf, out _rtv);
                if (hr < 0) throw new Exception("CreateRenderTargetView failed: 0x" + hr.ToString("X8"));
            }
            finally { NativeD3D11.SafeRelease(ref backBuf); }
        }

        private static byte[] s_vsBin;
        private static byte[] s_mediaPsBin;
        private static byte[] s_procPsBin;
        private static byte[] s_upscalePsBin;

        private void CompilePipelineShaders()
        {
            if (s_vsBin == null) s_vsBin = NativeD3D11.CompileHlsl(Shaders.FullscreenVS, "VSMain", "vs_4_0");
            if (s_mediaPsBin == null) s_mediaPsBin = NativeD3D11.CompileHlsl(Shaders.MediaEnhancerPS, "PSMain", "ps_4_0");
            if (s_procPsBin == null) s_procPsBin = NativeD3D11.CompileHlsl(Shaders.ProceduralPS, "PSMain", "ps_4_0");

            if (NativeD3D11.Device_CreateVertexShader(_device, s_vsBin, out _vs) < 0)
                throw new Exception("CreateVertexShader failed");
            if (NativeD3D11.Device_CreatePixelShader(_device, s_mediaPsBin, out _mediaPs) < 0)
                throw new Exception("CreatePixelShader(Media) failed");
            if (NativeD3D11.Device_CreatePixelShader(_device, s_procPsBin, out _procPs) < 0)
                throw new Exception("CreatePixelShader(Procedural) failed");

            var sampDesc = new NativeD3D11.D3D11_SAMPLER_DESC
            {
                Filter = NativeD3D11.D3D11_FILTER_MIN_MAG_MIP_LINEAR,
                AddressU = NativeD3D11.D3D11_TEXTURE_ADDRESS_CLAMP,
                AddressV = NativeD3D11.D3D11_TEXTURE_ADDRESS_CLAMP,
                AddressW = NativeD3D11.D3D11_TEXTURE_ADDRESS_CLAMP,
                MaxAnisotropy = 1,
                ComparisonFunc = NativeD3D11.D3D11_COMPARISON_NEVER,
                MinLOD = 0,
                MaxLOD = float.MaxValue
            };
            if (NativeD3D11.Device_CreateSamplerState(_device, ref sampDesc, out _sampler) < 0)
                throw new Exception("CreateSamplerState failed");

            var cbDesc = new NativeD3D11.D3D11_BUFFER_DESC
            {
                ByteWidth = (uint)Marshal.SizeOf(typeof(RenderParamsCB)),
                Usage = NativeD3D11.D3D11_USAGE_DYNAMIC,
                BindFlags = NativeD3D11.D3D11_BIND_CONSTANT_BUFFER,
                CPUAccessFlags = NativeD3D11.D3D11_CPU_ACCESS_WRITE
            };
            if (NativeD3D11.Device_CreateBuffer(_device, ref cbDesc, out _cbuffer) < 0)
                throw new Exception("CreateBuffer(CB) failed");
        }

        public void Resize(int newWidth, int newHeight)
        {
            if (!IsGpuInitialized || newWidth < 32 || newHeight < 32) return;
            if (newWidth == _width && newHeight == _height) return;
            _width = newWidth;
            _height = newHeight;
            NativeD3D11.Ctx_OMSetRenderTarget(_context, IntPtr.Zero);
            NativeD3D11.SafeRelease(ref _rtv);
            NativeD3D11.SwapChain_ResizeBuffers(_swapChain, (uint)_width, (uint)_height);
            CreateBackBufferRTV();
        }

        public void LoadWallpaper(WallpaperItem item, AppConfig cfg, double resumeVideoPosition = 0.0, bool fadeIn = false)
        {
            _currentItem = item;
            _savedVideoPos = resumeVideoPosition;
            _fadeAlpha = fadeIn ? 0.05f : 1.0f;
            LastError = "";

            ReleaseMedia();
            if (!IsGpuInitialized || item == null) return;

            if (string.Equals(item.Type, "Shader", StringComparison.OrdinalIgnoreCase))
            {
                NativeWidth = _width;
                NativeHeight = _height;
                IsBelow2K = false;
                AutoSharpenActive = false;
                return;
            }

            string path = item.FilePath;
            if (!string.IsNullOrEmpty(item.Upscaled2KPath) && File.Exists(item.Upscaled2KPath) &&
                string.Equals(item.Type, "Image", StringComparison.OrdinalIgnoreCase))
            {
                path = item.Upscaled2KPath;
            }

            if (string.IsNullOrEmpty(path) || !File.Exists(path))
            {
                LastError = "File not found: " + path;
                return;
            }

            try
            {
                if (string.Equals(item.Type, "Video", StringComparison.OrdinalIgnoreCase))
                {
                    _video = new VideoPlayerMF(_device);
                    _video.LoadAndPlay(path, resumeVideoPosition, cfg.Visual.PlaybackSpeed, cfg.Visual.Volume, cfg.Visual.Muted);
                    if (item.NativeWidth > 0 && item.NativeHeight > 0)
                    {
                        NativeWidth = item.NativeWidth;
                        NativeHeight = item.NativeHeight;
                    }
                }
                else if (string.Equals(item.Type, "Gif", StringComparison.OrdinalIgnoreCase))
                {
                    LoadGifFrames(path);
                }
                else
                {
                    LoadStaticImageTexture(path);
                }
            }
            catch (Exception ex)
            {
                LastError = "LoadWallpaper failed: " + ex.Message;
            }
        }

        public void UpdateVideoAudioSettings(VisualConfig visual, bool forceMute)
        {
            if (_video != null)
            {
                _video.ApplyPlaybackSettings(visual.PlaybackSpeed, visual.Volume, visual.Muted || forceMute);
            }
        }

        public void SetVideoPaused(bool paused)
        {
            _video?.SetPaused(paused);
        }

        private void LoadStaticImageTexture(string path)
        {
            using (var src = new Bitmap(path))
            {
                NativeWidth = src.Width;
                NativeHeight = src.Height;
                byte[] bgra = BitmapToBgraBytes(src);
                UploadBgraTexture(bgra, src.Width, src.Height, dynamicTex: false);
            }
        }

        private void LoadGifFrames(string path)
        {
            _gifFrames = new List<GifFrame>();
            _gifIndex = 0;
            _gifAccumMs = 0;

            using (var img = Image.FromFile(path))
            {
                NativeWidth = img.Width;
                NativeHeight = img.Height;
                var dim = new FrameDimension(img.FrameDimensionsList[0]);
                int count = Math.Min(img.GetFrameCount(dim), 240); // Guard RAM on huge GIFs

                byte[] delayProp = null;
                try { delayProp = img.GetPropertyItem(0x5100).Value; } catch { }

                for (int i = 0; i < count; i++)
                {
                    img.SelectActiveFrame(dim, i);
                    int delayMs = 66;
                    if (delayProp != null && i * 4 + 3 < delayProp.Length)
                    {
                        int cs = BitConverter.ToInt32(delayProp, i * 4);
                        delayMs = Math.Max(20, cs * 10);
                    }
                    using (var bmp = new Bitmap(img.Width, img.Height, PixelFormat.Format32bppArgb))
                    {
                        using (var g = Graphics.FromImage(bmp)) g.DrawImage(img, 0, 0, img.Width, img.Height);
                        _gifFrames.Add(new GifFrame { Bgra = BitmapToBgraBytes(bmp), DelayMs = delayMs });
                    }
                }
            }

            if (_gifFrames.Count > 0)
            {
                UploadBgraTexture(_gifFrames[0].Bgra, NativeWidth, NativeHeight, dynamicTex: true);
            }
        }

        private static byte[] BitmapToBgraBytes(Bitmap src)
        {
            Bitmap bmp = src.PixelFormat == PixelFormat.Format32bppArgb
                ? src
                : src.Clone(new Rectangle(0, 0, src.Width, src.Height), PixelFormat.Format32bppArgb);
            try
            {
                var rect = new Rectangle(0, 0, bmp.Width, bmp.Height);
                var data = bmp.LockBits(rect, ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
                try
                {
                    int rowBytes = bmp.Width * 4;
                    byte[] bytes = new byte[rowBytes * bmp.Height];
                    for (int y = 0; y < bmp.Height; y++)
                    {
                        Marshal.Copy(IntPtr.Add(data.Scan0, y * data.Stride), bytes, y * rowBytes, rowBytes);
                    }
                    return bytes;
                }
                finally { bmp.UnlockBits(data); }
            }
            finally
            {
                if (!ReferenceEquals(bmp, src)) bmp.Dispose();
            }
        }

        private void UploadBgraTexture(byte[] bgra, int w, int h, bool dynamicTex)
        {
            NativeD3D11.SafeRelease(ref _imageSrv);
            NativeD3D11.SafeRelease(ref _imageTex);

            var desc = new NativeD3D11.D3D11_TEXTURE2D_DESC
            {
                Width = (uint)w,
                Height = (uint)h,
                MipLevels = 1,
                ArraySize = 1,
                Format = NativeD3D11.DXGI_FORMAT_B8G8R8A8_UNORM,
                SampleDesc = new NativeD3D11.DXGI_SAMPLE_DESC { Count = 1, Quality = 0 },
                Usage = dynamicTex ? NativeD3D11.D3D11_USAGE_DYNAMIC : NativeD3D11.D3D11_USAGE_IMMUTABLE,
                BindFlags = NativeD3D11.D3D11_BIND_SHADER_RESOURCE,
                CPUAccessFlags = dynamicTex ? NativeD3D11.D3D11_CPU_ACCESS_WRITE : 0u
            };

            GCHandle pin = GCHandle.Alloc(bgra, GCHandleType.Pinned);
            try
            {
                var init = new NativeD3D11.D3D11_SUBRESOURCE_DATA
                {
                    pSysMem = pin.AddrOfPinnedObject(),
                    SysMemPitch = (uint)(w * 4)
                };
                IntPtr initPtr = Marshal.AllocHGlobal(Marshal.SizeOf(typeof(NativeD3D11.D3D11_SUBRESOURCE_DATA)));
                try
                {
                    Marshal.StructureToPtr(init, initPtr, false);
                    int hr = NativeD3D11.Device_CreateTexture2D(_device, ref desc, initPtr, out _imageTex);
                    if (hr < 0) throw new Exception("CreateTexture2D(Image) failed: 0x" + hr.ToString("X8"));
                    NativeD3D11.Device_CreateSRV(_device, _imageTex, out _imageSrv);
                }
                finally { Marshal.FreeHGlobal(initPtr); }
            }
            finally { pin.Free(); }
        }

        private void UpdateDynamicTexture(byte[] bgra, int w, int h)
        {
            if (_imageTex == IntPtr.Zero) return;
            NativeD3D11.D3D11_MAPPED_SUBRESOURCE mapped;
            if (NativeD3D11.Ctx_Map(_context, _imageTex, NativeD3D11.D3D11_MAP_WRITE_DISCARD, out mapped) == 0)
            {
                try
                {
                    int rowBytes = w * 4;
                    for (int y = 0; y < h; y++)
                    {
                        Marshal.Copy(bgra, y * rowBytes, IntPtr.Add(mapped.pData, y * (int)mapped.RowPitch), rowBytes);
                    }
                }
                finally { NativeD3D11.Ctx_Unmap(_context, _imageTex); }
            }
        }

        public bool RenderFrame(AppConfig cfg, double elapsedSec, double dtSec, AudioCapture audio, bool present = true)
        {
            if (!IsGpuInitialized || _currentItem == null) return false;

            // Smooth resume fade-in
            if (_fadeAlpha < 1.0f)
            {
                _fadeAlpha = Math.Min(1.0f, _fadeAlpha + (float)(dtSec * 3.0));
            }

            // Smooth spring mouse parallax
            NativeWin32.POINT pt;
            if (NativeWin32.GetCursorPos(out pt))
            {
                float targetX = Math.Max(-1f, Math.Min(1f, (pt.X / (float)Math.Max(1, _width)) * 2f - 1f));
                float targetY = Math.Max(-1f, Math.Min(1f, (pt.Y / (float)Math.Max(1, _height)) * 2f - 1f));
                float smooth = Math.Min(1f, (float)(dtSec * 6.5));
                _mouseSmoothX += (targetX - _mouseSmoothX) * smooth;
                _mouseSmoothY += (targetY - _mouseSmoothY) * smooth;
            }

            bool isShader = string.Equals(_currentItem.Type, "Shader", StringComparison.OrdinalIgnoreCase);
            IntPtr activeSrv = IntPtr.Zero;

            if (!isShader)
            {
                if (_video != null)
                {
                    _video.UpdateVideoFrame();
                    if (_video.VideoWidth > 0 && _video.VideoHeight > 0)
                    {
                        NativeWidth = _video.VideoWidth;
                        NativeHeight = _video.VideoHeight;
                        if (_currentItem.NativeWidth <= 0)
                        {
                            _currentItem.NativeWidth = NativeWidth;
                            _currentItem.NativeHeight = NativeHeight;
                            _currentItem.DurationSec = _video.DurationSec;
                        }
                    }
                    if (!string.IsNullOrEmpty(_video.LastError)) LastError = _video.LastError;
                    activeSrv = _video.VideoSRV;
                }
                else
                {
                    if (_gifFrames != null && _gifFrames.Count > 1)
                    {
                        _gifAccumMs += dtSec * 1000.0 * Math.Max(0.25, cfg.Visual.PlaybackSpeed);
                        int curDelay = _gifFrames[_gifIndex].DelayMs;
                        if (_gifAccumMs >= curDelay)
                        {
                            _gifAccumMs -= curDelay;
                            _gifIndex = (_gifIndex + 1) % _gifFrames.Count;
                            UpdateDynamicTexture(_gifFrames[_gifIndex].Bgra, NativeWidth, NativeHeight);
                        }
                    }
                    activeSrv = _imageSrv;
                }
            }

            // Evaluate Auto-Sharpen (< 2K: 2560x1440 = 3,686,400 pixels)
            long thresholdPx = (long)Math.Max(640, cfg.Sharpen.ThresholdWidth) * Math.Max(480, cfg.Sharpen.ThresholdHeight);
            long srcPx = (long)NativeWidth * NativeHeight;
            IsBelow2K = !isShader && NativeWidth > 0 && NativeHeight > 0 && srcPx < thresholdPx;

            float effSharpen = 0f;
            float effClarity = 0f;
            float effBicubic = 0f;
            if (!isShader)
            {
                bool shouldSharpen =
                    string.Equals(cfg.Sharpen.Mode, "AlwaysOn", StringComparison.OrdinalIgnoreCase) ||
                    (string.Equals(cfg.Sharpen.Mode, "AutoBelow2K", StringComparison.OrdinalIgnoreCase) && IsBelow2K);

                AutoSharpenActive = shouldSharpen;
                if (shouldSharpen)
                {
                    float baseStr = (float)Math.Max(0.0, Math.Min(1.0, cfg.Sharpen.Strength));
                    // Adaptive boost for <= 720p media
                    if (IsBelow2K && NativeHeight <= 720) baseStr = Math.Min(1.0f, baseStr * 1.15f);
                    effSharpen = baseStr;
                    effClarity = (float)Math.Max(0.0, Math.Min(0.4, cfg.Sharpen.ClarityBoost));
                    effBicubic = cfg.Sharpen.BicubicUpscale ? 1.0f : 0.0f;
                }
            }
            else
            {
                AutoSharpenActive = false;
            }
            EffectiveSharpenStrength = effSharpen;

            // Update audio bands
            float audioEnergy = 0f;
            if (audio != null && audio.IsRunning && !string.Equals(cfg.Visual.AudioVisualizer, "None", StringComparison.OrdinalIgnoreCase))
            {
                float sens = (float)Math.Max(0.2, Math.Min(3.0, cfg.Visual.AudioSensitivity));
                audio.CopyBands(_audioBands, sens);
                audioEnergy = Math.Min(2.0f, audio.Energy * sens);
            }
            else
            {
                Array.Clear(_audioBands, 0, 32);
            }

            // Upload Constant Buffer
            var cb = new RenderParamsCB
            {
                OutputW = _width,
                OutputH = _height,
                SourceW = Math.Max(1, NativeWidth),
                SourceH = Math.Max(1, NativeHeight),
                Time = (float)(elapsedSec * Math.Max(0.25, cfg.Visual.PlaybackSpeed)),
                SharpenStrength = effSharpen,
                BicubicEnabled = effBicubic,
                ClarityBoost = effClarity,
                Brightness = (float)cfg.Visual.Brightness,
                Contrast = (float)cfg.Visual.Contrast,
                Saturation = (float)cfg.Visual.Saturation,
                HueRadians = (float)(cfg.Visual.HueShift * Math.PI / 180.0),
                BlurAmount = (float)cfg.Visual.Blur,
                VignetteAmount = (float)cfg.Visual.Vignette,
                FadeAlpha = _fadeAlpha,
                FillMode = MapFillMode(cfg.Visual.FillMode),
                MouseX = _mouseSmoothX,
                MouseY = _mouseSmoothY,
                ParallaxStrength = (float)cfg.Visual.MouseParallax,
                BreathingEnabled = cfg.Visual.BreathingMotion ? 1f : 0f,
                ParticleType = MapParticleType(cfg.Visual.ParticleType),
                ParticleIntensity = (float)cfg.Visual.ParticleIntensity,
                AudioVizMode = MapAudioViz(cfg.Visual.AudioVisualizer),
                AudioEnergy = audioEnergy,
                SplitCompare = cfg.Sharpen.SplitCompareDesktop ? 1f : 0f,
                SplitPos = (float)Math.Max(0.05, Math.Min(0.95, cfg.Sharpen.SplitPosition)),
                ShaderPresetId = MapShaderPreset(_currentItem.ShaderPreset),
                AudioBands = _audioBands
            };

            NativeD3D11.D3D11_MAPPED_SUBRESOURCE mapped;
            if (NativeD3D11.Ctx_Map(_context, _cbuffer, NativeD3D11.D3D11_MAP_WRITE_DISCARD, out mapped) == 0)
            {
                try { Marshal.StructureToPtr(cb, mapped.pData, false); }
                finally { NativeD3D11.Ctx_Unmap(_context, _cbuffer); }
            }

            NativeD3D11.Ctx_OMSetRenderTarget(_context, _rtv);
            NativeD3D11.Ctx_RSSetViewport(_context, _width, _height);
            NativeD3D11.Ctx_IASetPrimitiveTopology(_context, NativeD3D11.D3D11_PRIMITIVE_TOPOLOGY_TRIANGLELIST);
            NativeD3D11.Ctx_VSSetShader(_context, _vs);
            NativeD3D11.Ctx_PSSetConstantBuffer(_context, 0, _cbuffer);

            if (isShader)
            {
                NativeD3D11.Ctx_PSSetShader(_context, _procPs);
                NativeD3D11.Ctx_Draw(_context, 3, 0);
            }
            else if (activeSrv != IntPtr.Zero)
            {
                NativeD3D11.Ctx_PSSetSRV(_context, 0, activeSrv);
                NativeD3D11.Ctx_PSSetSampler(_context, 0, _sampler);
                NativeD3D11.Ctx_PSSetShader(_context, _mediaPs);
                NativeD3D11.Ctx_Draw(_context, 3, 0);
            }
            else
            {
                // Waiting for first video frame — keep crisp dark slate
                NativeD3D11.Ctx_ClearRTV(_context, _rtv, 0.04f, 0.05f, 0.08f, 1.0f);
            }

            if (present)
            {
                NativeD3D11.SwapChain_Present(_swapChain, 0, 0);
            }
            return isShader || activeSrv != IntPtr.Zero;
        }

        // Captures the exact current rendered (already CAS-sharpened!) backbuffer into a BGRA byte array + Bitmap
        public Bitmap CaptureCurrentBackBuffer()
        {
            if (!IsGpuInitialized) return null;
            IntPtr backBuf = IntPtr.Zero;
            IntPtr staging = IntPtr.Zero;
            try
            {
                if (NativeD3D11.SwapChain_GetBackBuffer(_swapChain, out backBuf) < 0) return null;

                var desc = new NativeD3D11.D3D11_TEXTURE2D_DESC
                {
                    Width = (uint)_width,
                    Height = (uint)_height,
                    MipLevels = 1,
                    ArraySize = 1,
                    Format = NativeD3D11.DXGI_FORMAT_B8G8R8A8_UNORM,
                    SampleDesc = new NativeD3D11.DXGI_SAMPLE_DESC { Count = 1, Quality = 0 },
                    Usage = NativeD3D11.D3D11_USAGE_STAGING,
                    BindFlags = 0,
                    CPUAccessFlags = NativeD3D11.D3D11_CPU_ACCESS_READ
                };

                if (NativeD3D11.Device_CreateTexture2D(_device, ref desc, IntPtr.Zero, out staging) < 0) return null;
                NativeD3D11.Ctx_CopyResource(_context, staging, backBuf);

                NativeD3D11.D3D11_MAPPED_SUBRESOURCE mapped;
                if (NativeD3D11.Ctx_Map(_context, staging, NativeD3D11.D3D11_MAP_READ, out mapped) < 0) return null;
                try
                {
                    var bmp = new Bitmap(_width, _height, PixelFormat.Format32bppArgb);
                    var bData = bmp.LockBits(new Rectangle(0, 0, _width, _height), ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
                    try
                    {
                        int rowBytes = _width * 4;
                        byte[] line = new byte[rowBytes];
                        for (int y = 0; y < _height; y++)
                        {
                            Marshal.Copy(IntPtr.Add(mapped.pData, y * (int)mapped.RowPitch), line, 0, rowBytes);
                            Marshal.Copy(line, 0, IntPtr.Add(bData.Scan0, y * bData.Stride), rowBytes);
                        }
                    }
                    finally { bmp.UnlockBits(bData); }
                    return bmp;
                }
                finally { NativeD3D11.Ctx_Unmap(_context, staging); }
            }
            catch { return null; }
            finally
            {
                NativeD3D11.SafeRelease(ref staging);
                NativeD3D11.SafeRelease(ref backBuf);
            }
        }

        // Offline GPU 2K / 4K Super-Resolution Image Upscaler (16-tap Catmull-Rom + Edge-Directed CAS)
        public static string UpscaleImageToTarget(string inputPath, string outputPath, int targetMinWidth, int targetMinHeight, float sharpenStrength = 0.78f, float clarityBoost = 0.22f)
        {
            if (string.IsNullOrEmpty(inputPath) || !File.Exists(inputPath))
                throw new FileNotFoundException("Source image not found", inputPath);

            int srcW, srcH;
            byte[] srcBgra;
            using (var srcBmp = new Bitmap(inputPath))
            {
                srcW = srcBmp.Width;
                srcH = srcBmp.Height;
                srcBgra = BitmapToBgraBytes(srcBmp);
            }

            double scaleW = (double)targetMinWidth / srcW;
            double scaleH = (double)targetMinHeight / srcH;
            double scale = Math.Max(1.0, Math.Max(scaleW, scaleH));
            int outW = Math.Min(3840, (int)Math.Round(srcW * scale));
            int outH = Math.Min(2160, (int)Math.Round(srcH * scale));
            if (outW < srcW) outW = srcW;
            if (outH < srcH) outH = srcH;

            IntPtr dev = IntPtr.Zero, ctx = IntPtr.Zero;
            IntPtr vs = IntPtr.Zero, ps = IntPtr.Zero, samp = IntPtr.Zero, cb = IntPtr.Zero;
            IntPtr srcTex = IntPtr.Zero, srcSrv = IntPtr.Zero;
            IntPtr dstTex = IntPtr.Zero, dstRtv = IntPtr.Zero, staging = IntPtr.Zero;

            try
            {
                uint[] levels = { 0xb000, 0xa100, 0xa000 };
                uint fl;
                int hr = NativeD3D11.D3D11CreateDevice(IntPtr.Zero, NativeD3D11.D3D_DRIVER_TYPE_HARDWARE, IntPtr.Zero,
                    NativeD3D11.D3D11_CREATE_DEVICE_BGRA_SUPPORT, levels, (uint)levels.Length, NativeD3D11.D3D11_SDK_VERSION,
                    out dev, out fl, out ctx);
                if (hr < 0)
                {
                    hr = NativeD3D11.D3D11CreateDevice(IntPtr.Zero, NativeD3D11.D3D_DRIVER_TYPE_WARP, IntPtr.Zero,
                        NativeD3D11.D3D11_CREATE_DEVICE_BGRA_SUPPORT, levels, (uint)levels.Length, NativeD3D11.D3D11_SDK_VERSION,
                        out dev, out fl, out ctx);
                }
                if (hr < 0) throw new Exception("Offline upscale D3D11CreateDevice failed");

                if (s_vsBin == null) s_vsBin = NativeD3D11.CompileHlsl(Shaders.FullscreenVS, "VSMain", "vs_4_0");
                if (s_upscalePsBin == null) s_upscalePsBin = NativeD3D11.CompileHlsl(Shaders.OfflineUpscalePS, "PSMain", "ps_4_0");
                NativeD3D11.Device_CreateVertexShader(dev, s_vsBin, out vs);
                NativeD3D11.Device_CreatePixelShader(dev, s_upscalePsBin, out ps);

                var sampDesc = new NativeD3D11.D3D11_SAMPLER_DESC
                {
                    Filter = NativeD3D11.D3D11_FILTER_MIN_MAG_MIP_LINEAR,
                    AddressU = NativeD3D11.D3D11_TEXTURE_ADDRESS_CLAMP,
                    AddressV = NativeD3D11.D3D11_TEXTURE_ADDRESS_CLAMP,
                    AddressW = NativeD3D11.D3D11_TEXTURE_ADDRESS_CLAMP,
                    MaxAnisotropy = 1,
                    ComparisonFunc = NativeD3D11.D3D11_COMPARISON_NEVER,
                    MaxLOD = float.MaxValue
                };
                NativeD3D11.Device_CreateSamplerState(dev, ref sampDesc, out samp);

                var cbDesc = new NativeD3D11.D3D11_BUFFER_DESC
                {
                    ByteWidth = (uint)Marshal.SizeOf(typeof(UpscaleParamsCB)),
                    Usage = NativeD3D11.D3D11_USAGE_DYNAMIC,
                    BindFlags = NativeD3D11.D3D11_BIND_CONSTANT_BUFFER,
                    CPUAccessFlags = NativeD3D11.D3D11_CPU_ACCESS_WRITE
                };
                NativeD3D11.Device_CreateBuffer(dev, ref cbDesc, out cb);

                // Upload source
                var sDesc = new NativeD3D11.D3D11_TEXTURE2D_DESC
                {
                    Width = (uint)srcW, Height = (uint)srcH, MipLevels = 1, ArraySize = 1,
                    Format = NativeD3D11.DXGI_FORMAT_B8G8R8A8_UNORM,
                    SampleDesc = new NativeD3D11.DXGI_SAMPLE_DESC { Count = 1 },
                    Usage = NativeD3D11.D3D11_USAGE_IMMUTABLE,
                    BindFlags = NativeD3D11.D3D11_BIND_SHADER_RESOURCE
                };
                GCHandle pin = GCHandle.Alloc(srcBgra, GCHandleType.Pinned);
                IntPtr initPtr = Marshal.AllocHGlobal(Marshal.SizeOf(typeof(NativeD3D11.D3D11_SUBRESOURCE_DATA)));
                try
                {
                    Marshal.StructureToPtr(new NativeD3D11.D3D11_SUBRESOURCE_DATA
                    {
                        pSysMem = pin.AddrOfPinnedObject(), SysMemPitch = (uint)(srcW * 4)
                    }, initPtr, false);
                    NativeD3D11.Device_CreateTexture2D(dev, ref sDesc, initPtr, out srcTex);
                    NativeD3D11.Device_CreateSRV(dev, srcTex, out srcSrv);
                }
                finally { Marshal.FreeHGlobal(initPtr); pin.Free(); }

                // Output RT + Staging
                var dDesc = new NativeD3D11.D3D11_TEXTURE2D_DESC
                {
                    Width = (uint)outW, Height = (uint)outH, MipLevels = 1, ArraySize = 1,
                    Format = NativeD3D11.DXGI_FORMAT_B8G8R8A8_UNORM,
                    SampleDesc = new NativeD3D11.DXGI_SAMPLE_DESC { Count = 1 },
                    Usage = NativeD3D11.D3D11_USAGE_DEFAULT,
                    BindFlags = NativeD3D11.D3D11_BIND_RENDER_TARGET
                };
                NativeD3D11.Device_CreateTexture2D(dev, ref dDesc, IntPtr.Zero, out dstTex);
                NativeD3D11.Device_CreateRTV(dev, dstTex, out dstRtv);

                var stDesc = dDesc;
                stDesc.Usage = NativeD3D11.D3D11_USAGE_STAGING;
                stDesc.BindFlags = 0;
                stDesc.CPUAccessFlags = NativeD3D11.D3D11_CPU_ACCESS_READ;
                NativeD3D11.Device_CreateTexture2D(dev, ref stDesc, IntPtr.Zero, out staging);

                var ucb = new UpscaleParamsCB
                {
                    OutputW = outW, OutputH = outH, SourceW = srcW, SourceH = srcH,
                    SharpenStrength = sharpenStrength, ClarityBoost = clarityBoost
                };
                NativeD3D11.D3D11_MAPPED_SUBRESOURCE mapped;
                if (NativeD3D11.Ctx_Map(ctx, cb, NativeD3D11.D3D11_MAP_WRITE_DISCARD, out mapped) == 0)
                {
                    Marshal.StructureToPtr(ucb, mapped.pData, false);
                    NativeD3D11.Ctx_Unmap(ctx, cb);
                }

                NativeD3D11.Ctx_OMSetRenderTarget(ctx, dstRtv);
                NativeD3D11.Ctx_RSSetViewport(ctx, outW, outH);
                NativeD3D11.Ctx_IASetPrimitiveTopology(ctx, NativeD3D11.D3D11_PRIMITIVE_TOPOLOGY_TRIANGLELIST);
                NativeD3D11.Ctx_VSSetShader(ctx, vs);
                NativeD3D11.Ctx_PSSetShader(ctx, ps);
                NativeD3D11.Ctx_PSSetConstantBuffer(ctx, 0, cb);
                NativeD3D11.Ctx_PSSetSRV(ctx, 0, srcSrv);
                NativeD3D11.Ctx_PSSetSampler(ctx, 0, samp);
                NativeD3D11.Ctx_Draw(ctx, 3, 0);
                NativeD3D11.Ctx_CopyResource(ctx, staging, dstTex);

                if (NativeD3D11.Ctx_Map(ctx, staging, NativeD3D11.D3D11_MAP_READ, out mapped) < 0)
                    throw new Exception("Failed to read back upscaled GPU texture");

                try
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(outputPath));
                    using (var outBmp = new Bitmap(outW, outH, PixelFormat.Format32bppArgb))
                    {
                        var bd = outBmp.LockBits(new Rectangle(0, 0, outW, outH), ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
                        try
                        {
                            int rowBytes = outW * 4;
                            byte[] line = new byte[rowBytes];
                            for (int y = 0; y < outH; y++)
                            {
                                Marshal.Copy(IntPtr.Add(mapped.pData, y * (int)mapped.RowPitch), line, 0, rowBytes);
                                Marshal.Copy(line, 0, IntPtr.Add(bd.Scan0, y * bd.Stride), rowBytes);
                            }
                        }
                        finally { outBmp.UnlockBits(bd); }
                        outBmp.Save(outputPath, ImageFormat.Png);
                    }
                }
                finally { NativeD3D11.Ctx_Unmap(ctx, staging); }

                return outputPath;
            }
            finally
            {
                NativeD3D11.SafeRelease(ref staging);
                NativeD3D11.SafeRelease(ref dstRtv);
                NativeD3D11.SafeRelease(ref dstTex);
                NativeD3D11.SafeRelease(ref srcSrv);
                NativeD3D11.SafeRelease(ref srcTex);
                NativeD3D11.SafeRelease(ref cb);
                NativeD3D11.SafeRelease(ref samp);
                NativeD3D11.SafeRelease(ref ps);
                NativeD3D11.SafeRelease(ref vs);
                NativeD3D11.SafeRelease(ref ctx);
                NativeD3D11.SafeRelease(ref dev);
            }
        }

        // Render a crisp thumbnail for a built-in shader preset (offscreen GPU)
        public static void RenderShaderThumbnail(string preset, string outPath, int w = 480, int h = 270)
        {
            IntPtr dev = IntPtr.Zero, ctx = IntPtr.Zero;
            IntPtr vs = IntPtr.Zero, ps = IntPtr.Zero, cb = IntPtr.Zero;
            IntPtr dstTex = IntPtr.Zero, dstRtv = IntPtr.Zero, staging = IntPtr.Zero;
            try
            {
                uint[] levels = { 0xb000, 0xa100, 0xa000 };
                uint fl;
                int hr = NativeD3D11.D3D11CreateDevice(IntPtr.Zero, NativeD3D11.D3D_DRIVER_TYPE_HARDWARE, IntPtr.Zero,
                    NativeD3D11.D3D11_CREATE_DEVICE_BGRA_SUPPORT, levels, (uint)levels.Length, NativeD3D11.D3D11_SDK_VERSION,
                    out dev, out fl, out ctx);
                if (hr < 0)
                    NativeD3D11.D3D11CreateDevice(IntPtr.Zero, NativeD3D11.D3D_DRIVER_TYPE_WARP, IntPtr.Zero,
                        NativeD3D11.D3D11_CREATE_DEVICE_BGRA_SUPPORT, levels, (uint)levels.Length, NativeD3D11.D3D11_SDK_VERSION,
                        out dev, out fl, out ctx);
                if (dev == IntPtr.Zero) return;

                NativeD3D11.Device_CreateVertexShader(dev, NativeD3D11.CompileHlsl(Shaders.FullscreenVS, "VSMain", "vs_4_0"), out vs);
                NativeD3D11.Device_CreatePixelShader(dev, NativeD3D11.CompileHlsl(Shaders.ProceduralPS, "PSMain", "ps_4_0"), out ps);

                var cbDesc = new NativeD3D11.D3D11_BUFFER_DESC
                {
                    ByteWidth = (uint)Marshal.SizeOf(typeof(RenderParamsCB)),
                    Usage = NativeD3D11.D3D11_USAGE_DYNAMIC,
                    BindFlags = NativeD3D11.D3D11_BIND_CONSTANT_BUFFER,
                    CPUAccessFlags = NativeD3D11.D3D11_CPU_ACCESS_WRITE
                };
                NativeD3D11.Device_CreateBuffer(dev, ref cbDesc, out cb);

                var dDesc = new NativeD3D11.D3D11_TEXTURE2D_DESC
                {
                    Width = (uint)w, Height = (uint)h, MipLevels = 1, ArraySize = 1,
                    Format = NativeD3D11.DXGI_FORMAT_B8G8R8A8_UNORM,
                    SampleDesc = new NativeD3D11.DXGI_SAMPLE_DESC { Count = 1 },
                    Usage = NativeD3D11.D3D11_USAGE_DEFAULT,
                    BindFlags = NativeD3D11.D3D11_BIND_RENDER_TARGET
                };
                NativeD3D11.Device_CreateTexture2D(dev, ref dDesc, IntPtr.Zero, out dstTex);
                NativeD3D11.Device_CreateRTV(dev, dstTex, out dstRtv);

                var stDesc = dDesc;
                stDesc.Usage = NativeD3D11.D3D11_USAGE_STAGING;
                stDesc.BindFlags = 0;
                stDesc.CPUAccessFlags = NativeD3D11.D3D11_CPU_ACCESS_READ;
                NativeD3D11.Device_CreateTexture2D(dev, ref stDesc, IntPtr.Zero, out staging);

                var rcb = new RenderParamsCB
                {
                    OutputW = w, OutputH = h, SourceW = w, SourceH = h,
                    Time = 4.2f, Brightness = 1f, Contrast = 1f, Saturation = 1.08f,
                    VignetteAmount = 0.08f, FadeAlpha = 1f, ShaderPresetId = MapShaderPreset(preset),
                    AudioBands = new float[32]
                };
                NativeD3D11.D3D11_MAPPED_SUBRESOURCE mapped;
                if (NativeD3D11.Ctx_Map(ctx, cb, NativeD3D11.D3D11_MAP_WRITE_DISCARD, out mapped) == 0)
                {
                    Marshal.StructureToPtr(rcb, mapped.pData, false);
                    NativeD3D11.Ctx_Unmap(ctx, cb);
                }

                NativeD3D11.Ctx_OMSetRenderTarget(ctx, dstRtv);
                NativeD3D11.Ctx_RSSetViewport(ctx, w, h);
                NativeD3D11.Ctx_IASetPrimitiveTopology(ctx, NativeD3D11.D3D11_PRIMITIVE_TOPOLOGY_TRIANGLELIST);
                NativeD3D11.Ctx_VSSetShader(ctx, vs);
                NativeD3D11.Ctx_PSSetShader(ctx, ps);
                NativeD3D11.Ctx_PSSetConstantBuffer(ctx, 0, cb);
                NativeD3D11.Ctx_Draw(ctx, 3, 0);
                NativeD3D11.Ctx_CopyResource(ctx, staging, dstTex);

                if (NativeD3D11.Ctx_Map(ctx, staging, NativeD3D11.D3D11_MAP_READ, out mapped) == 0)
                {
                    try
                    {
                        Directory.CreateDirectory(Path.GetDirectoryName(outPath));
                        using (var bmp = new Bitmap(w, h, PixelFormat.Format32bppArgb))
                        {
                            var bd = bmp.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
                            int rowBytes = w * 4;
                            byte[] line = new byte[rowBytes];
                            for (int y = 0; y < h; y++)
                            {
                                Marshal.Copy(IntPtr.Add(mapped.pData, y * (int)mapped.RowPitch), line, 0, rowBytes);
                                Marshal.Copy(line, 0, IntPtr.Add(bd.Scan0, y * bd.Stride), rowBytes);
                            }
                            bmp.UnlockBits(bd);
                            bmp.Save(outPath, ImageFormat.Jpeg);
                        }
                    }
                    finally { NativeD3D11.Ctx_Unmap(ctx, staging); }
                }
            }
            catch { }
            finally
            {
                NativeD3D11.SafeRelease(ref staging);
                NativeD3D11.SafeRelease(ref dstRtv);
                NativeD3D11.SafeRelease(ref dstTex);
                NativeD3D11.SafeRelease(ref cb);
                NativeD3D11.SafeRelease(ref ps);
                NativeD3D11.SafeRelease(ref vs);
                NativeD3D11.SafeRelease(ref ctx);
                NativeD3D11.SafeRelease(ref dev);
            }
        }

        public double CaptureVideoPositionAndReleaseGpu()
        {
            if (_video != null) _savedVideoPos = _video.GetCurrentPosition();
            ReleaseGpu();
            return _savedVideoPos;
        }

        public void ReleaseMedia()
        {
            if (_video != null)
            {
                _savedVideoPos = _video.GetCurrentPosition();
                _video.Dispose();
                _video = null;
            }
            NativeD3D11.SafeRelease(ref _imageSrv);
            NativeD3D11.SafeRelease(ref _imageTex);
            _gifFrames = null;
        }

        public void ReleaseGpu()
        {
            ReleaseMedia();
            if (_context != IntPtr.Zero)
            {
                try { NativeD3D11.Ctx_ClearState(_context); NativeD3D11.Ctx_Flush(_context); } catch { }
            }
            NativeD3D11.SafeRelease(ref _cbuffer);
            NativeD3D11.SafeRelease(ref _sampler);
            NativeD3D11.SafeRelease(ref _procPs);
            NativeD3D11.SafeRelease(ref _mediaPs);
            NativeD3D11.SafeRelease(ref _vs);
            NativeD3D11.SafeRelease(ref _rtv);
            NativeD3D11.SafeRelease(ref _swapChain);
            NativeD3D11.SafeRelease(ref _context);
            NativeD3D11.SafeRelease(ref _device);
        }

        private static float MapFillMode(string m)
        {
            if (string.Equals(m, "Contain", StringComparison.OrdinalIgnoreCase)) return 1f;
            if (string.Equals(m, "Stretch", StringComparison.OrdinalIgnoreCase)) return 2f;
            if (string.Equals(m, "Center", StringComparison.OrdinalIgnoreCase)) return 3f;
            return 0f; // Cover
        }

        private static float MapParticleType(string p)
        {
            if (string.Equals(p, "Rain", StringComparison.OrdinalIgnoreCase)) return 1f;
            if (string.Equals(p, "Snow", StringComparison.OrdinalIgnoreCase)) return 2f;
            if (string.Equals(p, "Embers", StringComparison.OrdinalIgnoreCase)) return 3f;
            if (string.Equals(p, "Fireflies", StringComparison.OrdinalIgnoreCase)) return 4f;
            if (string.Equals(p, "Sakura", StringComparison.OrdinalIgnoreCase)) return 5f;
            return 0f;
        }

        private static float MapAudioViz(string v)
        {
            if (string.Equals(v, "Bars", StringComparison.OrdinalIgnoreCase)) return 1f;
            if (string.Equals(v, "Pulse", StringComparison.OrdinalIgnoreCase)) return 2f;
            if (string.Equals(v, "Wave", StringComparison.OrdinalIgnoreCase)) return 3f;
            return 0f;
        }

        private static float MapShaderPreset(string preset)
        {
            switch ((preset ?? "").ToLowerInvariant())
            {
                case "cyberpunk": return 1f;
                case "nebula": return 2f;
                case "silk": return 3f;
                case "rainy": return 4f;
                case "starfield": return 5f;
                default: return 0f; // aurora
            }
        }

        public void Dispose() => ReleaseGpu();
    }
}
