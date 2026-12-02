using System;
using System.Drawing;
using System.Runtime.InteropServices;

namespace AuraWall.Engine
{
    // Native Win32 desktop host window supporting:
    //  1) Windows 11 24H2 / 25H2 (Build 26100+ / 26300) Raised Desktop (Progman + WS_EX_LAYERED below SHELLDLL_DefView)
    //  2) Legacy Windows 10 / Windows 11 <24H2 top-level sibling WorkerW
    //  3) Zero-VRAM Static Freeze Frame rendering (pure GDI BitBlt when D3D11 is unloaded during Game Mode!)
    internal sealed class DesktopHostWindow : IDisposable
    {
        private const string WindowClassName = "AuraWall_DesktopHost_Class_v1";
        private static bool s_classRegistered;
        private static NativeWin32.WndProcDelegate s_staticWndProc;
        private static readonly System.Collections.Generic.Dictionary<IntPtr, DesktopHostWindow> s_instances =
            new System.Collections.Generic.Dictionary<IntPtr, DesktopHostWindow>();

        private IntPtr _hwnd;
        private IntPtr _freezeHBitmap;
        private int _freezeBmpW;
        private int _freezeBmpH;
        private readonly object _paintLock = new object();

        public IntPtr Handle => _hwnd;
        public int Width { get; private set; }
        public int Height { get; private set; }
        public int ScreenX { get; private set; }
        public int ScreenY { get; private set; }
        public string DeviceName { get; private set; } = "";
        public string AttachMode { get; private set; } = "Detached";
        public bool IsFrozenStatic { get; private set; }
        public bool ShowClockOnFreeze { get; set; }
        public bool Clock24Hour { get; set; } = true;

        public DesktopHostWindow(string deviceName, int x, int y, int width, int height, bool previewWindow = false)
        {
            DeviceName = deviceName ?? "DISPLAY1";
            ScreenX = x;
            ScreenY = y;
            Width = Math.Max(64, width);
            Height = Math.Max(64, height);

            EnsureClassRegistered();

            IntPtr hInstance = NativeWin32.GetModuleHandleW(null);
            uint exStyle = previewWindow
                ? 0u
                : (NativeWin32.WS_EX_TOOLWINDOW | NativeWin32.WS_EX_NOACTIVATE | NativeWin32.WS_EX_LAYERED | NativeWin32.WS_EX_TRANSPARENT);
            uint style = previewWindow
                ? (NativeWin32.WS_VISIBLE | NativeWin32.WS_CAPTION | NativeWin32.WS_THICKFRAME | 0x00080000 /* WS_SYSMENU */)
                : (NativeWin32.WS_POPUP | NativeWin32.WS_VISIBLE | NativeWin32.WS_CLIPSIBLINGS);

            _hwnd = NativeWin32.CreateWindowExW(
                exStyle, WindowClassName, "AuraWall Host - " + DeviceName, style,
                previewWindow ? 80 : x, previewWindow ? 60 : y, Width, Height,
                IntPtr.Zero, IntPtr.Zero, hInstance, IntPtr.Zero);

            if (_hwnd == IntPtr.Zero)
                throw new Exception("CreateWindowExW failed: " + Marshal.GetLastWin32Error());

            s_instances[_hwnd] = this;

            if (previewWindow)
            {
                AttachMode = "PreviewWindow";
                NativeWin32.ShowWindow(_hwnd, 5);
            }
            else
            {
                NativeWin32.SetLayeredWindowAttributes(_hwnd, 0, 255, NativeWin32.LWA_ALPHA);
                AttachToDesktop();
            }
        }

        private static void EnsureClassRegistered()
        {
            if (s_classRegistered) return;
            s_staticWndProc = StaticWndProc;
            var wc = new NativeWin32.WNDCLASSEX
            {
                cbSize = (uint)Marshal.SizeOf(typeof(NativeWin32.WNDCLASSEX)),
                style = 0x0003, // CS_HREDRAW | CS_VREDRAW
                lpfnWndProc = Marshal.GetFunctionPointerForDelegate(s_staticWndProc),
                hInstance = NativeWin32.GetModuleHandleW(null),
                lpszClassName = WindowClassName
            };
            NativeWin32.RegisterClassExW(ref wc);
            s_classRegistered = true;
        }

        public bool AttachToDesktop()
        {
            if (_hwnd == IntPtr.Zero) return false;

            IntPtr progman = NativeWin32.FindWindowW("Progman", null);
            if (progman == IntPtr.Zero)
            {
                AttachMode = "DesktopNotFound";
                return false;
            }

            // Wake up desktop wallpaper worker layer (both modern 0x0D/0x01 and classic 0/0)
            UIntPtr result;
            NativeWin32.SendMessageTimeoutW(progman, 0x052C, new UIntPtr(0x0D), new IntPtr(0x01),
                NativeWin32.SMTO_NORMAL | NativeWin32.SMTO_ABORTIFHUNG, 1500, out result);
            NativeWin32.SendMessageTimeoutW(progman, 0x052C, UIntPtr.Zero, IntPtr.Zero,
                NativeWin32.SMTO_NORMAL | NativeWin32.SMTO_ABORTIFHUNG, 1500, out result);

            // Check Windows 11 24H2+ (Build 26100/26300) "Raised Desktop" structure:
            // Progman has WS_EX_NOREDIRECTIONBITMAP and direct children SHELLDLL_DefView + WorkerW
            IntPtr shellView = NativeWin32.FindWindowExW(progman, IntPtr.Zero, "SHELLDLL_DefView", null);
            IntPtr childWorkerW = NativeWin32.FindWindowExW(progman, IntPtr.Zero, "WorkerW", null);
            long progEx = NativeWin32.GetWindowLongPtr(progman, NativeWin32.GWL_EXSTYLE).ToInt64();
            bool isWin11RaisedDesktop = (shellView != IntPtr.Zero && childWorkerW != IntPtr.Zero) ||
                                        ((progEx & NativeWin32.WS_EX_NOREDIRECTIONBITMAP) != 0 && shellView != IntPtr.Zero);

            if (isWin11RaisedDesktop)
            {
                // Apply child + layered style so D3D11 & GDI blend cleanly behind SHELLDLL_DefView on Win11 24H2/25H2
                long style = NativeWin32.GetWindowLongPtr(_hwnd, NativeWin32.GWL_STYLE).ToInt64();
                style = (style & ~(long)NativeWin32.WS_POPUP) | NativeWin32.WS_CHILD | NativeWin32.WS_VISIBLE | NativeWin32.WS_CLIPSIBLINGS;
                NativeWin32.SetWindowLongPtr(_hwnd, NativeWin32.GWL_STYLE, new IntPtr(style));

                long exStyle = NativeWin32.GetWindowLongPtr(_hwnd, NativeWin32.GWL_EXSTYLE).ToInt64();
                exStyle |= NativeWin32.WS_EX_LAYERED | NativeWin32.WS_EX_NOACTIVATE | NativeWin32.WS_EX_TOOLWINDOW | NativeWin32.WS_EX_TRANSPARENT;
                NativeWin32.SetWindowLongPtr(_hwnd, NativeWin32.GWL_EXSTYLE, new IntPtr(exStyle));
                NativeWin32.SetLayeredWindowAttributes(_hwnd, 0, 255, NativeWin32.LWA_ALPHA);

                NativeWin32.SetParent(_hwnd, progman);

                var pt = new NativeWin32.POINT { X = ScreenX, Y = ScreenY };
                NativeWin32.ScreenToClient(progman, ref pt);

                // Z-Order Sandwich: directly beneath SHELLDLL_DefView (icons) and above internal WorkerW
                NativeWin32.SetWindowPos(_hwnd, shellView, pt.X, pt.Y, Width, Height,
                    NativeWin32.SWP_NOACTIVATE | NativeWin32.SWP_SHOWWINDOW | NativeWin32.SWP_FRAMECHANGED);

                AttachMode = "Win11_24H2_RaisedDesktop";
                return true;
            }

            // Legacy Windows 10 / Windows 11 < 24H2 path: locate sibling top-level WorkerW behind SHELLDLL_DefView
            IntPtr legacyWorkerW = IntPtr.Zero;
            NativeWin32.EnumWindows((h, lp) =>
            {
                IntPtr sdv = NativeWin32.FindWindowExW(h, IntPtr.Zero, "SHELLDLL_DefView", null);
                if (sdv != IntPtr.Zero)
                {
                    legacyWorkerW = NativeWin32.FindWindowExW(IntPtr.Zero, h, "WorkerW", null);
                    return false;
                }
                return true;
            }, IntPtr.Zero);

            IntPtr targetParent = legacyWorkerW != IntPtr.Zero ? legacyWorkerW : progman;
            long lStyle = NativeWin32.GetWindowLongPtr(_hwnd, NativeWin32.GWL_STYLE).ToInt64();
            lStyle = (lStyle & ~(long)NativeWin32.WS_POPUP) | NativeWin32.WS_CHILD | NativeWin32.WS_VISIBLE;
            NativeWin32.SetWindowLongPtr(_hwnd, NativeWin32.GWL_STYLE, new IntPtr(lStyle));

            NativeWin32.SetParent(_hwnd, targetParent);
            var lpt = new NativeWin32.POINT { X = ScreenX, Y = ScreenY };
            NativeWin32.ScreenToClient(targetParent, ref lpt);
            NativeWin32.SetWindowPos(_hwnd, IntPtr.Zero, lpt.X, lpt.Y, Width, Height,
                NativeWin32.SWP_NOZORDER | NativeWin32.SWP_NOACTIVATE | NativeWin32.SWP_SHOWWINDOW | NativeWin32.SWP_FRAMECHANGED);

            AttachMode = legacyWorkerW != IntPtr.Zero ? "Legacy_WorkerW" : "Progman_Fallback";
            return true;
        }

        public void UpdateBounds(int x, int y, int width, int height)
        {
            ScreenX = x;
            ScreenY = y;
            Width = Math.Max(64, width);
            Height = Math.Max(64, height);
            if (_hwnd == IntPtr.Zero) return;

            IntPtr parent = NativeWin32.GetParent(_hwnd);
            if (parent != IntPtr.Zero && AttachMode != "PreviewWindow")
            {
                var pt = new NativeWin32.POINT { X = ScreenX, Y = ScreenY };
                NativeWin32.ScreenToClient(parent, ref pt);
                NativeWin32.SetWindowPos(_hwnd, IntPtr.Zero, pt.X, pt.Y, Width, Height,
                    NativeWin32.SWP_NOZORDER | NativeWin32.SWP_NOACTIVATE);
            }
        }

        // Switch window into Zero-VRAM Static Image mode (paints captured sharpened video frame via GDI, 0% GPU!)
        public void SetFreezeBitmap(Bitmap bmp)
        {
            lock (_paintLock)
            {
                if (_freezeHBitmap != IntPtr.Zero)
                {
                    NativeWin32.DeleteObject(_freezeHBitmap);
                    _freezeHBitmap = IntPtr.Zero;
                }
                if (bmp != null)
                {
                    _freezeHBitmap = bmp.GetHbitmap();
                    _freezeBmpW = bmp.Width;
                    _freezeBmpH = bmp.Height;
                    IsFrozenStatic = true;
                }
            }
            if (_hwnd != IntPtr.Zero)
            {
                NativeWin32.InvalidateRect(_hwnd, IntPtr.Zero, false);
                NativeWin32.UpdateWindow(_hwnd);
            }
        }

        public void ClearFreezeBitmap()
        {
            lock (_paintLock)
            {
                IsFrozenStatic = false;
                if (_freezeHBitmap != IntPtr.Zero)
                {
                    NativeWin32.DeleteObject(_freezeHBitmap);
                    _freezeHBitmap = IntPtr.Zero;
                }
            }
        }

        public void RequestRepaint()
        {
            if (_hwnd != IntPtr.Zero && IsFrozenStatic)
            {
                NativeWin32.InvalidateRect(_hwnd, IntPtr.Zero, false);
            }
        }

        private static IntPtr StaticWndProc(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam)
        {
            DesktopHostWindow inst;
            if (s_instances.TryGetValue(hWnd, out inst))
            {
                return inst.WndProc(hWnd, msg, wParam, lParam);
            }
            return NativeWin32.DefWindowProcW(hWnd, msg, wParam, lParam);
        }

        private IntPtr WndProc(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam)
        {
            if (msg == NativeWin32.WM_ERASEBKGND)
            {
                return new IntPtr(1); // Prevent flicker
            }
            if (msg == NativeWin32.WM_PAINT)
            {
                NativeWin32.PAINTSTRUCT ps;
                IntPtr hdc = NativeWin32.BeginPaint(hWnd, out ps);
                try
                {
                    lock (_paintLock)
                    {
                        if (IsFrozenStatic && _freezeHBitmap != IntPtr.Zero)
                        {
                            IntPtr memDc = NativeWin32.CreateCompatibleDC(hdc);
                            IntPtr oldObj = NativeWin32.SelectObject(memDc, _freezeHBitmap);
                            try
                            {
                                NativeWin32.RECT rc;
                                NativeWin32.GetClientRect(hWnd, out rc);
                                if (_freezeBmpW == rc.Width && _freezeBmpH == rc.Height)
                                {
                                    NativeWin32.BitBlt(hdc, 0, 0, rc.Width, rc.Height, memDc, 0, 0, NativeWin32.SRCCOPY);
                                }
                                else
                                {
                                    NativeWin32.SetStretchBltMode(hdc, NativeWin32.HALFTONE);
                                    NativeWin32.StretchBlt(hdc, 0, 0, rc.Width, rc.Height, memDc, 0, 0, _freezeBmpW, _freezeBmpH, NativeWin32.SRCCOPY);
                                }

                                if (ShowClockOnFreeze)
                                {
                                    DrawStaticClockOverlay(hdc, rc.Width, rc.Height);
                                }
                            }
                            finally
                            {
                                NativeWin32.SelectObject(memDc, oldObj);
                                NativeWin32.DeleteDC(memDc);
                            }
                        }
                    }
                }
                finally
                {
                    NativeWin32.EndPaint(hWnd, ref ps);
                }
                return IntPtr.Zero;
            }
            return NativeWin32.DefWindowProcW(hWnd, msg, wParam, lParam);
        }

        private void DrawStaticClockOverlay(IntPtr hdc, int w, int h)
        {
            try
            {
                using (var g = Graphics.FromHdc(hdc))
                {
                    g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
                    string timeStr = DateTime.Now.ToString(Clock24Hour ? "HH:mm" : "hh:mm tt");
                    string dateStr = DateTime.Now.ToString("dddd, dd MMM");
                    using (var fTime = new Font("Segoe UI Light", Math.Max(32f, h * 0.068f), FontStyle.Regular))
                    using (var fDate = new Font("Segoe UI", Math.Max(12f, h * 0.017f), FontStyle.Regular))
                    using (var shadow = new SolidBrush(Color.FromArgb(145, 0, 0, 0)))
                    using (var white = new SolidBrush(Color.FromArgb(235, 255, 255, 255)))
                    using (var sub = new SolidBrush(Color.FromArgb(195, 226, 238, 255)))
                    {
                        var szT = g.MeasureString(timeStr, fTime);
                        var szD = g.MeasureString(dateStr, fDate);
                        float xT = (w - szT.Width) * 0.5f;
                        float yT = h * 0.09f;
                        g.DrawString(timeStr, fTime, shadow, xT + 2, yT + 3);
                        g.DrawString(timeStr, fTime, white, xT, yT);
                        float xD = (w - szD.Width) * 0.5f;
                        float yD = yT + szT.Height - 6;
                        g.DrawString(dateStr, fDate, shadow, xD + 1, yD + 2);
                        g.DrawString(dateStr, fDate, sub, xD, yD);
                    }
                }
            }
            catch { }
        }

        public void Dispose()
        {
            ClearFreezeBitmap();
            if (_hwnd != IntPtr.Zero)
            {
                s_instances.Remove(_hwnd);
                try
                {
                    IntPtr parent = NativeWin32.GetParent(_hwnd);
                    NativeWin32.ShowWindow(_hwnd, 0); // SW_HIDE
                    NativeWin32.SetParent(_hwnd, IntPtr.Zero);
                    NativeWin32.DestroyWindow(_hwnd);
                    if (parent != IntPtr.Zero)
                    {
                        NativeWin32.InvalidateRect(parent, IntPtr.Zero, true);
                    }
                }
                catch { }
                _hwnd = IntPtr.Zero;
            }
        }
    }
}
