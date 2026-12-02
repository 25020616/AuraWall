using System;
using System.Runtime.InteropServices;
using System.Text;

namespace AuraWall.Engine
{
    internal static class NativeD3D11
    {
        public const uint D3D_DRIVER_TYPE_HARDWARE = 1;
        public const uint D3D_DRIVER_TYPE_WARP = 5;

        public const uint D3D11_CREATE_DEVICE_BGRA_SUPPORT = 0x20;
        public const uint D3D11_CREATE_DEVICE_VIDEO_SUPPORT = 0x800;
        public const uint D3D11_SDK_VERSION = 7;

        public const uint DXGI_FORMAT_R8G8B8A8_UNORM = 28;
        public const uint DXGI_FORMAT_B8G8R8A8_UNORM = 87;

        public const uint DXGI_USAGE_RENDER_TARGET_OUTPUT = 0x20;
        public const uint DXGI_SWAP_EFFECT_DISCARD = 0;

        public const uint D3D11_USAGE_DEFAULT = 0;
        public const uint D3D11_USAGE_IMMUTABLE = 1;
        public const uint D3D11_USAGE_DYNAMIC = 2;
        public const uint D3D11_USAGE_STAGING = 3;

        public const uint D3D11_BIND_CONSTANT_BUFFER = 0x4;
        public const uint D3D11_BIND_SHADER_RESOURCE = 0x8;
        public const uint D3D11_BIND_RENDER_TARGET = 0x20;

        public const uint D3D11_CPU_ACCESS_WRITE = 0x10000;
        public const uint D3D11_CPU_ACCESS_READ = 0x20000;

        public const uint D3D11_MAP_READ = 1;
        public const uint D3D11_MAP_WRITE_DISCARD = 4;

        public const uint D3D11_PRIMITIVE_TOPOLOGY_TRIANGLELIST = 4;

        public const uint D3D11_FILTER_MIN_MAG_MIP_LINEAR = 0x15;
        public const uint D3D11_TEXTURE_ADDRESS_CLAMP = 3;
        public const uint D3D11_COMPARISON_NEVER = 1;

        public static readonly Guid IID_ID3D11Texture2D = new Guid("6f15aaf2-d208-4e89-9ab4-489535d34f9c");
        public static readonly Guid IID_ID3D10Multithread = new Guid("9B7E4E00-342C-4106-A19F-4F2704F689F0");

        [StructLayout(LayoutKind.Sequential)]
        public struct DXGI_RATIONAL { public uint Numerator, Denominator; }

        [StructLayout(LayoutKind.Sequential)]
        public struct DXGI_MODE_DESC
        {
            public uint Width, Height;
            public DXGI_RATIONAL RefreshRate;
            public uint Format;
            public uint ScanlineOrdering;
            public uint Scaling;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct DXGI_SAMPLE_DESC { public uint Count, Quality; }

        [StructLayout(LayoutKind.Sequential)]
        public struct DXGI_SWAP_CHAIN_DESC
        {
            public DXGI_MODE_DESC BufferDesc;
            public DXGI_SAMPLE_DESC SampleDesc;
            public uint BufferUsage;
            public uint BufferCount;
            public IntPtr OutputWindow;
            public int Windowed;
            public uint SwapEffect;
            public uint Flags;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct D3D11_TEXTURE2D_DESC
        {
            public uint Width;
            public uint Height;
            public uint MipLevels;
            public uint ArraySize;
            public uint Format;
            public DXGI_SAMPLE_DESC SampleDesc;
            public uint Usage;
            public uint BindFlags;
            public uint CPUAccessFlags;
            public uint MiscFlags;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct D3D11_BUFFER_DESC
        {
            public uint ByteWidth;
            public uint Usage;
            public uint BindFlags;
            public uint CPUAccessFlags;
            public uint MiscFlags;
            public uint StructureByteStride;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct D3D11_SUBRESOURCE_DATA
        {
            public IntPtr pSysMem;
            public uint SysMemPitch;
            public uint SysMemSlicePitch;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct D3D11_MAPPED_SUBRESOURCE
        {
            public IntPtr pData;
            public uint RowPitch;
            public uint DepthPitch;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct D3D11_VIEWPORT
        {
            public float TopLeftX, TopLeftY, Width, Height, MinDepth, MaxDepth;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct D3D11_SAMPLER_DESC
        {
            public uint Filter;
            public uint AddressU, AddressV, AddressW;
            public float MipLODBias;
            public uint MaxAnisotropy;
            public uint ComparisonFunc;
            public float BorderR, BorderG, BorderB, BorderA;
            public float MinLOD, MaxLOD;
        }

        [DllImport("d3d11.dll")]
        public static extern int D3D11CreateDeviceAndSwapChain(
            IntPtr pAdapter, uint DriverType, IntPtr Software, uint Flags,
            [In] uint[] pFeatureLevels, uint FeatureLevels, uint SDKVersion,
            ref DXGI_SWAP_CHAIN_DESC pSwapChainDesc,
            out IntPtr ppSwapChain, out IntPtr ppDevice, out uint pFeatureLevel, out IntPtr ppImmediateContext);

        [DllImport("d3d11.dll")]
        public static extern int D3D11CreateDevice(
            IntPtr pAdapter, uint DriverType, IntPtr Software, uint Flags,
            [In] uint[] pFeatureLevels, uint FeatureLevels, uint SDKVersion,
            out IntPtr ppDevice, out uint pFeatureLevel, out IntPtr ppImmediateContext);

        [DllImport("d3dcompiler_47.dll")]
        public static extern int D3DCompile(
            [MarshalAs(UnmanagedType.LPStr)] string pSrcData,
            IntPtr SrcDataSize,
            [MarshalAs(UnmanagedType.LPStr)] string pSourceName,
            IntPtr pDefines,
            IntPtr pInclude,
            [MarshalAs(UnmanagedType.LPStr)] string pEntrypoint,
            [MarshalAs(UnmanagedType.LPStr)] string pTarget,
            uint Flags1,
            uint Flags2,
            out IntPtr ppCode,
            out IntPtr ppErrorMsgs);

        // --- Generic COM VTable helpers ---
        public static T GetVTableDelegate<T>(IntPtr comPtr, int slot) where T : class
        {
            IntPtr vtable = Marshal.ReadIntPtr(comPtr);
            IntPtr fnPtr = Marshal.ReadIntPtr(vtable, slot * IntPtr.Size);
            return Marshal.GetDelegateForFunctionPointer(fnPtr, typeof(T)) as T;
        }

        public static void SafeRelease(ref IntPtr ptr)
        {
            if (ptr != IntPtr.Zero)
            {
                try { Marshal.Release(ptr); } catch { }
                ptr = IntPtr.Zero;
            }
        }

        // --- IUnknown / ID3D10Multithread ---
        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate int QueryInterfaceFn(IntPtr self, ref Guid riid, out IntPtr ppv);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate int SetMultithreadProtectedFn(IntPtr self, int bProtect);

        public static void EnableMultithreadProtection(IntPtr d3dDevice)
        {
            if (d3dDevice == IntPtr.Zero) return;
            var qi = GetVTableDelegate<QueryInterfaceFn>(d3dDevice, 0);
            Guid iid = IID_ID3D10Multithread;
            IntPtr mtPtr;
            if (qi(d3dDevice, ref iid, out mtPtr) == 0 && mtPtr != IntPtr.Zero)
            {
                try
                {
                    var setMt = GetVTableDelegate<SetMultithreadProtectedFn>(mtPtr, 5);
                    setMt(mtPtr, 1);
                }
                finally { SafeRelease(ref mtPtr); }
            }
        }

        // --- ID3DBlob ---
        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate IntPtr BlobGetBufferPointerFn(IntPtr self);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate UIntPtr BlobGetBufferSizeFn(IntPtr self);

        public static byte[] ReadBlob(IntPtr blob)
        {
            if (blob == IntPtr.Zero) return null;
            IntPtr ptr = GetVTableDelegate<BlobGetBufferPointerFn>(blob, 3)(blob);
            int size = (int)GetVTableDelegate<BlobGetBufferSizeFn>(blob, 4)(blob).ToUInt64();
            byte[] data = new byte[size];
            if (size > 0) Marshal.Copy(ptr, data, 0, size);
            return data;
        }

        public static string ReadBlobString(IntPtr blob)
        {
            byte[] b = ReadBlob(blob);
            return b == null ? "" : Encoding.ASCII.GetString(b).TrimEnd('\0');
        }

        public static byte[] CompileHlsl(string source, string entryPoint, string profile)
        {
            IntPtr codeBlob = IntPtr.Zero;
            IntPtr errBlob = IntPtr.Zero;
            try
            {
                int hr = D3DCompile(source, new IntPtr(Encoding.UTF8.GetByteCount(source)),
                    entryPoint + ".hlsl", IntPtr.Zero, IntPtr.Zero, entryPoint, profile,
                    (1 << 15) /* D3DCOMPILE_OPTIMIZATION_LEVEL3 */, 0, out codeBlob, out errBlob);
                if (hr < 0)
                {
                    string err = ReadBlobString(errBlob);
                    throw new Exception("HLSL compile error (" + entryPoint + "): " + err + " [HR=0x" + hr.ToString("X8") + "]");
                }
                return ReadBlob(codeBlob);
            }
            finally
            {
                SafeRelease(ref codeBlob);
                SafeRelease(ref errBlob);
            }
        }

        // --- ID3D11Device (slots 3..23) ---
        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate int CreateBufferFn(IntPtr self, ref D3D11_BUFFER_DESC desc, IntPtr initData, out IntPtr ppBuffer);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate int CreateTexture2DFn(IntPtr self, ref D3D11_TEXTURE2D_DESC desc, IntPtr initData, out IntPtr ppTex);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate int CreateShaderResourceViewFn(IntPtr self, IntPtr resource, IntPtr desc, out IntPtr ppSrv);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate int CreateRenderTargetViewFn(IntPtr self, IntPtr resource, IntPtr desc, out IntPtr ppRtv);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate int CreateVertexShaderFn(IntPtr self, IntPtr bytecode, UIntPtr len, IntPtr linkage, out IntPtr ppVs);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate int CreatePixelShaderFn(IntPtr self, IntPtr bytecode, UIntPtr len, IntPtr linkage, out IntPtr ppPs);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate int CreateSamplerStateFn(IntPtr self, ref D3D11_SAMPLER_DESC desc, out IntPtr ppSampler);

        public static int Device_CreateBuffer(IntPtr dev, ref D3D11_BUFFER_DESC desc, out IntPtr buf)
            => GetVTableDelegate<CreateBufferFn>(dev, 3)(dev, ref desc, IntPtr.Zero, out buf);

        public static int Device_CreateTexture2D(IntPtr dev, ref D3D11_TEXTURE2D_DESC desc, IntPtr initData, out IntPtr tex)
            => GetVTableDelegate<CreateTexture2DFn>(dev, 5)(dev, ref desc, initData, out tex);

        public static int Device_CreateSRV(IntPtr dev, IntPtr res, out IntPtr srv)
            => GetVTableDelegate<CreateShaderResourceViewFn>(dev, 7)(dev, res, IntPtr.Zero, out srv);

        public static int Device_CreateRTV(IntPtr dev, IntPtr res, out IntPtr rtv)
            => GetVTableDelegate<CreateRenderTargetViewFn>(dev, 9)(dev, res, IntPtr.Zero, out rtv);

        public static int Device_CreateVertexShader(IntPtr dev, byte[] bytecode, out IntPtr vs)
        {
            GCHandle h = GCHandle.Alloc(bytecode, GCHandleType.Pinned);
            try { return GetVTableDelegate<CreateVertexShaderFn>(dev, 12)(dev, h.AddrOfPinnedObject(), (UIntPtr)bytecode.Length, IntPtr.Zero, out vs); }
            finally { h.Free(); }
        }

        public static int Device_CreatePixelShader(IntPtr dev, byte[] bytecode, out IntPtr ps)
        {
            GCHandle h = GCHandle.Alloc(bytecode, GCHandleType.Pinned);
            try { return GetVTableDelegate<CreatePixelShaderFn>(dev, 15)(dev, h.AddrOfPinnedObject(), (UIntPtr)bytecode.Length, IntPtr.Zero, out ps); }
            finally { h.Free(); }
        }

        public static int Device_CreateSamplerState(IntPtr dev, ref D3D11_SAMPLER_DESC desc, out IntPtr sampler)
            => GetVTableDelegate<CreateSamplerStateFn>(dev, 23)(dev, ref desc, out sampler);

        // --- ID3D11DeviceContext ---
        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate void SetShaderResourcesFn(IntPtr self, uint startSlot, uint numViews, [In] IntPtr[] views);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate void SetPixelShaderFn(IntPtr self, IntPtr ps, IntPtr classInst, uint numClassInst);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate void SetSamplersFn(IntPtr self, uint startSlot, uint numSamplers, [In] IntPtr[] samplers);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate void SetVertexShaderFn(IntPtr self, IntPtr vs, IntPtr classInst, uint numClassInst);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate void DrawFn(IntPtr self, uint vertexCount, uint startVertexLocation);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate int MapFn(IntPtr self, IntPtr resource, uint subresource, uint mapType, uint mapFlags, out D3D11_MAPPED_SUBRESOURCE mapped);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate void UnmapFn(IntPtr self, IntPtr resource, uint subresource);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate void SetConstantBuffersFn(IntPtr self, uint startSlot, uint numBuffers, [In] IntPtr[] buffers);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate void IASetPrimitiveTopologyFn(IntPtr self, uint topology);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate void OMSetRenderTargetsFn(IntPtr self, uint numViews, [In] IntPtr[] rtvs, IntPtr dsv);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate void RSSetViewportsFn(IntPtr self, uint numViewports, ref D3D11_VIEWPORT viewport);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate void CopyResourceFn(IntPtr self, IntPtr dst, IntPtr src);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate void ClearRenderTargetViewFn(IntPtr self, IntPtr rtv, [In] float[] rgba);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate void ClearStateFn(IntPtr self);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate void FlushFn(IntPtr self);

        public static void Ctx_PSSetSRV(IntPtr ctx, uint slot, IntPtr srv)
            => GetVTableDelegate<SetShaderResourcesFn>(ctx, 8)(ctx, slot, 1, new[] { srv });

        public static void Ctx_PSSetShader(IntPtr ctx, IntPtr ps)
            => GetVTableDelegate<SetPixelShaderFn>(ctx, 9)(ctx, ps, IntPtr.Zero, 0);

        public static void Ctx_PSSetSampler(IntPtr ctx, uint slot, IntPtr sampler)
            => GetVTableDelegate<SetSamplersFn>(ctx, 10)(ctx, slot, 1, new[] { sampler });

        public static void Ctx_VSSetShader(IntPtr ctx, IntPtr vs)
            => GetVTableDelegate<SetVertexShaderFn>(ctx, 11)(ctx, vs, IntPtr.Zero, 0);

        public static void Ctx_Draw(IntPtr ctx, uint vertexCount, uint startVertex)
            => GetVTableDelegate<DrawFn>(ctx, 13)(ctx, vertexCount, startVertex);

        public static int Ctx_Map(IntPtr ctx, IntPtr resource, uint mapType, out D3D11_MAPPED_SUBRESOURCE mapped)
            => GetVTableDelegate<MapFn>(ctx, 14)(ctx, resource, 0, mapType, 0, out mapped);

        public static void Ctx_Unmap(IntPtr ctx, IntPtr resource)
            => GetVTableDelegate<UnmapFn>(ctx, 15)(ctx, resource, 0);

        public static void Ctx_PSSetConstantBuffer(IntPtr ctx, uint slot, IntPtr cb)
            => GetVTableDelegate<SetConstantBuffersFn>(ctx, 16)(ctx, slot, 1, new[] { cb });

        public static void Ctx_IASetPrimitiveTopology(IntPtr ctx, uint topology)
            => GetVTableDelegate<IASetPrimitiveTopologyFn>(ctx, 24)(ctx, topology);

        public static void Ctx_OMSetRenderTarget(IntPtr ctx, IntPtr rtv)
            => GetVTableDelegate<OMSetRenderTargetsFn>(ctx, 33)(ctx, rtv == IntPtr.Zero ? 0u : 1u, new[] { rtv }, IntPtr.Zero);

        public static void Ctx_RSSetViewport(IntPtr ctx, float width, float height)
        {
            var vp = new D3D11_VIEWPORT { TopLeftX = 0, TopLeftY = 0, Width = width, Height = height, MinDepth = 0, MaxDepth = 1 };
            GetVTableDelegate<RSSetViewportsFn>(ctx, 44)(ctx, 1, ref vp);
        }

        public static void Ctx_CopyResource(IntPtr ctx, IntPtr dst, IntPtr src)
            => GetVTableDelegate<CopyResourceFn>(ctx, 47)(ctx, dst, src);

        public static void Ctx_ClearRTV(IntPtr ctx, IntPtr rtv, float r, float g, float b, float a)
            => GetVTableDelegate<ClearRenderTargetViewFn>(ctx, 50)(ctx, rtv, new[] { r, g, b, a });

        public static void Ctx_ClearState(IntPtr ctx)
            => GetVTableDelegate<ClearStateFn>(ctx, 110)(ctx);

        public static void Ctx_Flush(IntPtr ctx)
            => GetVTableDelegate<FlushFn>(ctx, 111)(ctx);

        // --- IDXGISwapChain ---
        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate int PresentFn(IntPtr self, uint syncInterval, uint flags);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate int GetBufferFn(IntPtr self, uint buffer, ref Guid riid, out IntPtr ppSurface);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate int ResizeBuffersFn(IntPtr self, uint bufferCount, uint width, uint height, uint newFormat, uint flags);

        public static int SwapChain_Present(IntPtr sc, uint syncInterval, uint flags)
            => GetVTableDelegate<PresentFn>(sc, 8)(sc, syncInterval, flags);

        public static int SwapChain_GetBackBuffer(IntPtr sc, out IntPtr tex)
        {
            Guid iid = IID_ID3D11Texture2D;
            return GetVTableDelegate<GetBufferFn>(sc, 9)(sc, 0, ref iid, out tex);
        }

        public static int SwapChain_ResizeBuffers(IntPtr sc, uint width, uint height)
            => GetVTableDelegate<ResizeBuffersFn>(sc, 13)(sc, 0, width, height, DXGI_FORMAT_B8G8R8A8_UNORM, 0);
    }
}
