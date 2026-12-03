using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Threading;
using System.Windows.Forms;
using AuraWall.Shared;

namespace AuraWall.Engine
{
    internal sealed class MonitorSurface : IDisposable
    {
        public string DeviceName;
        public string FriendlyName;
        public int X, Y, Width, Height;
        public bool IsPrimary;
        public DesktopHostWindow Host;
        public D3D11WallpaperRenderer Renderer;
        public string CurrentWallpaperId;
        public double SavedVideoPosition;
        public string FreezeFramePath;

        public void Dispose()
        {
            Renderer?.Dispose();
            Host?.Dispose();
        }
    }

    internal static class EngineProgram
    {
        private static readonly object s_stateLock = new object();
        private static AppConfig s_config;
        private static readonly List<MonitorSurface> s_surfaces = new List<MonitorSurface>();
        private static readonly GameDetector s_detector = new GameDetector();
        private static readonly AudioCapture s_audio = new AudioCapture();
        private static IpcServer s_ipc;
        private static NotifyIcon s_tray;
        private static ContextMenuStrip s_trayMenu;
        private static ToolStripMenuItem s_miStatus, s_miOpen, s_miPause, s_miFreeze, s_miNext, s_miSharpen, s_miGameMode, s_miReattach, s_miExit;

        private static volatile bool s_running = true;
        private static volatile bool s_manualPause;
        private static volatile bool s_manualFreeze;
        private static volatile bool s_previewMode;
        private static volatile bool s_pendingReloadWallpapers;
        private static volatile bool s_pendingReattach;
        private static volatile bool s_pendingLayoutRebuild;
        private static volatile bool s_isZeroVramFrozen;

        private static string s_engineState = "Live";
        private static string s_activeReason = "";
        private static string s_activeGameProc = "";
        private static bool s_onBattery;
        private static int s_batteryPct = 100;
        private static double s_currentFps;
        private static DateTime s_lastPlaylistSwitch = DateTime.UtcNow;
        private static DateTime s_lastMemoryTrim = DateTime.UtcNow;
        private static readonly Random s_rng = new Random();
        private static Form s_hiddenForm;

        [STAThread]
        public static int Main(string[] args)
        {
            try { NativeWin32.SetProcessDpiAwarenessContext(NativeWin32.DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2); } catch { }

            for (int i = 0; i < args.Length; i++)
            {
                if (string.Equals(args[i], "--selftest", StringComparison.OrdinalIgnoreCase))
                {
                    string vid = (i + 1 < args.Length && !args[i + 1].StartsWith("--")) ? args[i + 1] : null;
                    return SelfTest.Run(vid);
                }
                if (string.Equals(args[i], "--preview", StringComparison.OrdinalIgnoreCase))
                    s_previewMode = true;
            }

            bool createdNew;
            using (var mutex = new Mutex(true, AppPaths.EngineMutexName, out createdNew))
            {
                if (!createdNew)
                {
                    // Already running — launch Studio UI if user double-clicked Engine directly
                    LaunchStudioProcess();
                    return 0;
                }

                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);

                s_config = LibraryManager.LoadConfig();
                ThreadPool.QueueUserWorkItem(_ => LibraryManager.EnsureBuiltinThumbnails(s_config));

                s_ipc = new IpcServer(HandleIpcRequest);
                s_ipc.Start();

                s_hiddenForm = new HiddenMessageForm();
                InitSystemTray();
                RebuildMonitorSurfaces();
                ApplyAudioCaptureNeed();

                var renderThread = new Thread(RenderAndMonitorLoop)
                {
                    IsBackground = true,
                    Name = "AuraWall-RenderLoop"
                };
                renderThread.SetApartmentState(ApartmentState.MTA);
                renderThread.Start();

                Application.Run();

                s_running = false;
                try { renderThread.Join(1200); } catch { }
                s_ipc?.Dispose();
                s_audio?.Dispose();
                DisposeSurfaces();
                if (s_tray != null) { s_tray.Visible = false; s_tray.Dispose(); }
                return 0;
            }
        }

        private sealed class HiddenMessageForm : Form
        {
            private readonly uint _taskbarCreatedMsg;
            public HiddenMessageForm()
            {
                ShowInTaskbar = false;
                FormBorderStyle = FormBorderStyle.None;
                WindowState = FormWindowState.Minimized;
                Opacity = 0;
                _taskbarCreatedMsg = NativeWin32.RegisterWindowMessageW("TaskbarCreated");
                var _ = Handle; // Force HWND creation
            }
            protected override void WndProc(ref Message m)
            {
                if ((uint)m.Msg == _taskbarCreatedMsg || (uint)m.Msg == NativeWin32.WM_DISPLAYCHANGE)
                {
                    s_pendingLayoutRebuild = true;
                }
                base.WndProc(ref m);
            }
        }

        private static void RebuildMonitorSurfaces()
        {
            lock (s_stateLock)
            {
                DisposeSurfaces();
                var monitors = NativeWin32.GetAllMonitors();
                if (monitors.Count == 0)
                {
                    monitors.Add(new NativeWin32.MONITORINFOEX
                    {
                        szDevice = @"\\.\DISPLAY1",
                        dwFlags = 1,
                        rcMonitor = new NativeWin32.RECT { Left = 0, Top = 0, Right = 1920, Bottom = 1080 }
                    });
                }

                if (s_previewMode)
                {
                    var surf = CreateSurface("PREVIEW", "Preview Window", 80, 60, 1280, 720, true, preview: true);
                    s_surfaces.Add(surf);
                }
                else if (string.Equals(s_config.MonitorLayout, "Span", StringComparison.OrdinalIgnoreCase) && monitors.Count > 1)
                {
                    int minX = int.MaxValue, minY = int.MaxValue, maxX = int.MinValue, maxY = int.MinValue;
                    foreach (var m in monitors)
                    {
                        if (m.rcMonitor.Left < minX) minX = m.rcMonitor.Left;
                        if (m.rcMonitor.Top < minY) minY = m.rcMonitor.Top;
                        if (m.rcMonitor.Right > maxX) maxX = m.rcMonitor.Right;
                        if (m.rcMonitor.Bottom > maxY) maxY = m.rcMonitor.Bottom;
                    }
                    s_surfaces.Add(CreateSurface("SPAN", "All Monitors (Span)", minX, minY, maxX - minX, maxY - minY, true, preview: false));
                }
                else
                {
                    for (int i = 0; i < monitors.Count; i++)
                    {
                        var m = monitors[i];
                        bool primary = (m.dwFlags & 1) != 0;
                        string friendly = "Display " + (i + 1) + (primary ? " (Primary)" : "");
                        s_surfaces.Add(CreateSurface(m.szDevice, friendly, m.rcMonitor.Left, m.rcMonitor.Top,
                            m.rcMonitor.Width, m.rcMonitor.Height, primary, preview: false));
                    }
                }

                LoadAllSurfaceWallpapers(resumePositions: false, fadeIn: false);
            }
        }

        private static MonitorSurface CreateSurface(string dev, string friendly, int x, int y, int w, int h, bool primary, bool preview)
        {
            var host = new DesktopHostWindow(dev, x, y, w, h, preview);
            host.ShowClockOnFreeze = s_config.Visual.ShowClockOverlay;
            host.Clock24Hour = s_config.Visual.Clock24Hour;
            var renderer = new D3D11WallpaperRenderer();
            renderer.InitializeGpu(host.Handle, w, h);
            return new MonitorSurface
            {
                DeviceName = dev,
                FriendlyName = friendly,
                X = x, Y = y, Width = w, Height = h,
                IsPrimary = primary,
                Host = host,
                Renderer = renderer
            };
        }

        private static WallpaperItem ResolveWallpaperForSurface(MonitorSurface surf)
        {
            string wpId = s_config.ActiveWallpaperId;
            if (string.Equals(s_config.MonitorLayout, "PerMonitor", StringComparison.OrdinalIgnoreCase) &&
                s_config.MonitorAssignments != null &&
                s_config.MonitorAssignments.ContainsKey(surf.DeviceName) &&
                !string.IsNullOrEmpty(s_config.MonitorAssignments[surf.DeviceName]))
            {
                wpId = s_config.MonitorAssignments[surf.DeviceName];
            }
            for (int i = 0; i < s_config.Library.Count; i++)
            {
                if (s_config.Library[i].Id == wpId) return s_config.Library[i];
            }
            return s_config.Library.Count > 0 ? s_config.Library[0] : null;
        }

        private static void LoadAllSurfaceWallpapers(bool resumePositions, bool fadeIn)
        {
            foreach (var surf in s_surfaces)
            {
                var item = ResolveWallpaperForSurface(surf);
                if (item == null) continue;
                double pos = resumePositions && surf.CurrentWallpaperId == item.Id ? surf.SavedVideoPosition : 0.0;
                surf.CurrentWallpaperId = item.Id;
                surf.Host.ShowClockOnFreeze = s_config.Visual.ShowClockOverlay;
                surf.Host.Clock24Hour = s_config.Visual.Clock24Hour;
                if (surf.Renderer.IsGpuInitialized)
                {
                    surf.Renderer.LoadWallpaper(item, s_config, pos, fadeIn);
                }
            }
        }

        private static void EnterZeroVramFreeze(string stateName, string reason)
        {
            lock (s_stateLock)
            {
                if (s_isZeroVramFrozen) return;
                s_isZeroVramFrozen = true;
                s_engineState = stateName;
                s_activeReason = reason;

                foreach (var surf in s_surfaces)
                {
                    if (surf.Renderer.IsGpuInitialized)
                    {
                        // Render one crisp frame and snapshot it (already CAS-sharpened!)
                        surf.Renderer.RenderFrame(s_config, 0.0, 0.016, null, present: false);
                        using (var bmp = surf.Renderer.CaptureCurrentBackBuffer())
                        {
                            if (bmp != null)
                            {
                                surf.Host.ShowClockOnFreeze = s_config.Visual.ShowClockOverlay;
                                surf.Host.Clock24Hour = s_config.Visual.Clock24Hour;
                                surf.Host.SetFreezeBitmap(bmp);
                                try
                                {
                                    string fpath = Path.Combine(AppPaths.FreezeDir, "freeze_" + SanitizeFileName(surf.DeviceName) + ".jpg");
                                    LibraryManager.SaveScaledThumb(bmp, fpath, 960, 540);
                                    surf.FreezeFramePath = fpath;
                                }
                                catch { }
                            }
                        }

                        if (s_config.GameMode.ZeroVramFreeze)
                        {
                            // Unload video decoder + release D3D11 device completely -> 0% GPU, 0 MB VRAM!
                            surf.SavedVideoPosition = surf.Renderer.CaptureVideoPositionAndReleaseGpu();
                        }
                        else
                        {
                            surf.Renderer.SetVideoPaused(true);
                        }
                    }
                }

                s_audio.Stop();
                NativeWin32.TrimMemory();
                s_currentFps = 0;
            }
        }

        private static void ExitZeroVramFreeze()
        {
            lock (s_stateLock)
            {
                if (!s_isZeroVramFrozen) return;
                s_isZeroVramFrozen = false;
                s_engineState = "Live";
                s_activeReason = "";
                s_activeGameProc = "";

                foreach (var surf in s_surfaces)
                {
                    if (!surf.Renderer.IsGpuInitialized)
                    {
                        surf.Renderer.InitializeGpu(surf.Host.Handle, surf.Width, surf.Height);
                        var item = ResolveWallpaperForSurface(surf);
                        if (item != null)
                        {
                            surf.Renderer.LoadWallpaper(item, s_config, surf.SavedVideoPosition, fadeIn: true);
                        }
                    }
                    else
                    {
                        surf.Renderer.SetVideoPaused(false);
                    }
                    surf.Host.ClearFreezeBitmap();
                }

                ApplyAudioCaptureNeed();
            }
        }

        private static void ApplyAudioCaptureNeed()
        {
            bool needAudio = !s_isZeroVramFrozen &&
                             (!string.Equals(s_config.Visual.AudioVisualizer, "None", StringComparison.OrdinalIgnoreCase) ||
                              (!s_config.Visual.Muted && s_config.GameMode.MuteWhenOtherAudio));
            if (needAudio) s_audio.Start();
            else s_audio.Stop();
        }

        private static void RenderAndMonitorLoop()
        {
            var clock = Stopwatch.StartNew();
            double lastFrameSec = 0;
            double lastDetectSec = -10;
            double lastPlaylistCheckSec = 0;
            double lastClockRepaintSec = 0;
            bool didInitialTrim = false;
            bool highResTimerOn = false;
            int fpsFrames = 0;
            double fpsAccum = 0;

            try {
            while (s_running)
            {
                double now = clock.Elapsed.TotalSeconds;
                double dt = Math.Max(0.001, Math.Min(0.1, now - lastFrameSec));
                lastFrameSec = now;

                // Handle deferred structural actions on render thread
                if (s_pendingLayoutRebuild)
                {
                    s_pendingLayoutRebuild = false;
                    s_isZeroVramFrozen = false;
                    RebuildMonitorSurfaces();
                }
                if (s_pendingReattach)
                {
                    s_pendingReattach = false;
                    lock (s_stateLock)
                    {
                        foreach (var s in s_surfaces) s.Host.AttachToDesktop();
                    }
                }
                if (s_pendingReloadWallpapers)
                {
                    s_pendingReloadWallpapers = false;
                    lock (s_stateLock)
                    {
                        if (s_isZeroVramFrozen)
                        {
                            // Refresh freeze frame with new wallpaper cleanly
                            ExitZeroVramFreeze();
                        }
                        LoadAllSurfaceWallpapers(resumePositions: false, fadeIn: true);
                        ApplyAudioCaptureNeed();
                    }
                }

                // Poll Game Mode / Fullscreen / Battery every 750ms
                if (now - lastDetectSec >= 0.75)
                {
                    lastDetectSec = now;
                    var det = s_detector.Evaluate(s_config.GameMode, s_manualFreeze, s_manualPause);
                    s_onBattery = det.OnBattery;
                    s_batteryPct = det.BatteryPercent;
                    s_activeGameProc = det.ProcessName;

                    if (det.Outcome == DetectionOutcome.FreezeGameMode ||
                        det.Outcome == DetectionOutcome.FreezeBattery ||
                        det.Outcome == DetectionOutcome.FreezeOccluded)
                    {
                        string st = s_manualFreeze ? "FrozenManual"
                            : (det.Outcome == DetectionOutcome.FreezeBattery ? "FrozenBattery"
                            : (det.Outcome == DetectionOutcome.FreezeOccluded ? "FrozenOccluded" : "FrozenGameMode"));
                        if (!s_isZeroVramFrozen) EnterZeroVramFreeze(st, det.Reason);
                        else { s_engineState = st; s_activeReason = det.Reason; }
                    }
                    else
                    {
                        if (s_isZeroVramFrozen) ExitZeroVramFreeze();

                        bool paused = det.Outcome == DetectionOutcome.PauseKeepFrame;
                        bool forceMute = (det.Outcome == DetectionOutcome.MuteOnly) ||
                                         (s_config.GameMode.MuteWhenOtherAudio && s_audio.HasExternalAudio);

                        s_engineState = paused ? "Paused" : "Live";
                        s_activeReason = det.Reason;

                        lock (s_stateLock)
                        {
                            foreach (var surf in s_surfaces)
                            {
                                surf.Renderer.SetVideoPaused(paused);
                                surf.Renderer.UpdateVideoAudioSettings(s_config.Visual, forceMute);
                            }
                        }
                    }

                    UpdateTrayStatusUi();
                }

                // Playlist / Time-of-Day Scheduler check every 5s
                if (now - lastPlaylistCheckSec >= 5.0)
                {
                    lastPlaylistCheckSec = now;
                    CheckPlaylistAndSchedule();
                }

                // One-time startup working-set trim once shaders & initial thumbnails settle, then gentle trim every 120s
                if (!didInitialTrim && now >= 2.5)
                {
                    didInitialTrim = true;
                    NativeWin32.TrimMemory();
                }
                else if ((DateTime.UtcNow - s_lastMemoryTrim).TotalSeconds > 120)
                {
                    s_lastMemoryTrim = DateTime.UtcNow;
                    NativeWin32.TrimMemory();
                }

                // When Zero-VRAM Frozen or Paused: release 1ms timer and sleep peacefully (0.0% GPU, ~0.0% CPU!)
                if (s_isZeroVramFrozen || s_engineState == "Paused")
                {
                    if (highResTimerOn) { NativeWin32.timeEndPeriod(1); highResTimerOn = false; }
                    if (s_isZeroVramFrozen && s_config.Visual.ShowClockOverlay && now - lastClockRepaintSec >= 10.0)
                    {
                        lastClockRepaintSec = now;
                        lock (s_stateLock)
                        {
                            foreach (var surf in s_surfaces) surf.Host.RequestRepaint();
                        }
                    }
                    s_currentFps = 0;
                    Thread.Sleep(220);
                    continue;
                }

                if (!highResTimerOn) { NativeWin32.timeBeginPeriod(1); highResTimerOn = true; }

                // Render active surfaces at TargetFps (respecting battery FPS cap!)
                int targetFps = Math.Max(10, Math.Min(144, s_config.TargetFps));
                if (s_onBattery && s_config.GameMode.BatteryFpsCap > 0)
                    targetFps = Math.Min(targetFps, s_config.GameMode.BatteryFpsCap);

                var frameSw = Stopwatch.StartNew();
                lock (s_stateLock)
                {
                    foreach (var surf in s_surfaces)
                    {
                        if (surf.Renderer.IsGpuInitialized)
                        {
                            surf.Renderer.RenderFrame(s_config, now, dt, s_audio, present: true);
                        }
                    }
                }

                fpsFrames++;
                fpsAccum += dt;
                if (fpsAccum >= 0.8)
                {
                    s_currentFps = fpsFrames / fpsAccum;
                    fpsFrames = 0;
                    fpsAccum = 0;
                }

                double targetMs = 1000.0 / targetFps;
                int sleepMs = (int)(targetMs - frameSw.Elapsed.TotalMilliseconds);
                if (sleepMs > 1) Thread.Sleep(sleepMs);
            }
            } finally { if (highResTimerOn) NativeWin32.timeEndPeriod(1); }
        }

        private static void CheckPlaylistAndSchedule()
        {
            if (s_config.Playlist == null || !s_config.Playlist.Enabled) return;
            if (string.Equals(s_config.Playlist.Mode, "TimeOfDay", StringComparison.OrdinalIgnoreCase))
            {
                int h = DateTime.Now.Hour;
                string wanted = (h >= 6 && h < 12) ? s_config.Playlist.MorningId
                    : (h >= 12 && h < 18) ? s_config.Playlist.AfternoonId
                    : (h >= 18 && h < 22) ? s_config.Playlist.EveningId
                    : s_config.Playlist.NightId;
                if (!string.IsNullOrEmpty(wanted) && wanted != s_config.ActiveWallpaperId)
                {
                    s_config.ActiveWallpaperId = wanted;
                    s_pendingReloadWallpapers = true;
                }
            }
            else
            {
                int mins = Math.Max(1, s_config.Playlist.IntervalMinutes);
                if ((DateTime.UtcNow - s_lastPlaylistSwitch).TotalMinutes >= mins)
                {
                    s_lastPlaylistSwitch = DateTime.UtcNow;
                    SwitchNextWallpaper();
                }
            }
        }

        private static void SwitchNextWallpaper()
        {
            lock (s_stateLock)
            {
                var pool = (s_config.Playlist.ItemIds != null && s_config.Playlist.ItemIds.Count > 1)
                    ? s_config.Playlist.ItemIds
                    : s_config.Library.ConvertAll(x => x.Id);
                if (pool.Count < 2) return;

                int idx = pool.IndexOf(s_config.ActiveWallpaperId);
                int nextIdx = s_config.Playlist.Shuffle
                    ? s_rng.Next(pool.Count)
                    : ((idx + 1) % pool.Count);
                if (nextIdx == idx) nextIdx = (idx + 1) % pool.Count;
                s_config.ActiveWallpaperId = pool[nextIdx];
                LibraryManager.SaveConfig(s_config);
                s_pendingReloadWallpapers = true;
            }
        }

        private static EngineTelemetry BuildTelemetry()
        {
            var proc = Process.GetCurrentProcess();
            proc.Refresh();
            var t = new EngineTelemetry
            {
                EngineState = s_engineState,
                ActiveReason = s_activeReason,
                ActiveGameProcess = s_activeGameProc,
                WorkingSetMb = Math.Round(proc.WorkingSet64 / (1024.0 * 1024.0), 1),
                PrivateRamMb = Math.Round(proc.PrivateMemorySize64 / (1024.0 * 1024.0), 1),
                CurrentFps = Math.Round(s_currentFps, 1),
                TargetFps = s_config.TargetFps,
                ZeroVramActive = s_isZeroVramFrozen && s_config.GameMode.ZeroVramFreeze,
                AudioLevel = Math.Round(s_audio.Energy, 2),
                OnBattery = s_onBattery,
                BatteryPercent = s_batteryPct
            };

            lock (s_stateLock)
            {
                if (s_surfaces.Count > 0)
                {
                    var p = s_surfaces[0];
                    var item = ResolveWallpaperForSurface(p);
                    t.ActiveWallpaperId = item?.Id ?? "";
                    t.ActiveWallpaperTitle = item?.Title ?? "";
                    t.ActiveType = item?.Type ?? "";
                    t.NativeWidth = p.Renderer.NativeWidth > 0 ? p.Renderer.NativeWidth : (item?.NativeWidth ?? 0);
                    t.NativeHeight = p.Renderer.NativeHeight > 0 ? p.Renderer.NativeHeight : (item?.NativeHeight ?? 0);
                    t.OutputWidth = p.Width;
                    t.OutputHeight = p.Height;
                    t.IsBelow2K = p.Renderer.IsBelow2K;
                    t.AutoSharpenActive = p.Renderer.AutoSharpenActive;
                    t.EffectiveSharpenStrength = Math.Round(p.Renderer.EffectiveSharpenStrength, 2);
                    t.VideoPositionSec = Math.Round(p.Renderer.VideoPositionSec, 1);
                    t.VideoDurationSec = Math.Round(p.Renderer.VideoDurationSec, 1);
                    t.DesktopAttachMode = p.Host.AttachMode;
                    t.FreezeFramePath = p.FreezeFramePath ?? "";
                    t.LastError = p.Renderer.LastError ?? "";
                }

                foreach (var s in s_surfaces)
                {
                    string assigned = s_config.ActiveWallpaperId;
                    if (s_config.MonitorAssignments != null && s_config.MonitorAssignments.ContainsKey(s.DeviceName))
                        assigned = s_config.MonitorAssignments[s.DeviceName];
                    t.Monitors.Add(new MonitorSnapshot
                    {
                        DeviceName = s.DeviceName,
                        FriendlyName = s.FriendlyName,
                        X = s.X, Y = s.Y, Width = s.Width, Height = s.Height,
                        IsPrimary = s.IsPrimary,
                        AssignedWallpaperId = assigned
                    });
                }
            }
            return t;
        }

        private static IpcResponse HandleIpcRequest(IpcRequest req)
        {
            string cmd = (req.Command ?? "").ToLowerInvariant();
            switch (cmd)
            {
                case "ping":
                    return new IpcResponse { Ok = true, Data = "pong" };

                case "get_state":
                    return new IpcResponse
                    {
                        Ok = true,
                        Data = JsonUtil.Serialize(new Dictionary<string, object>
                        {
                            { "config", s_config },
                            { "telemetry", BuildTelemetry() }
                        })
                    };

                case "get_telemetry":
                    return new IpcResponse { Ok = true, Data = JsonUtil.Serialize(BuildTelemetry()) };

                case "apply_config":
                    {
                        var nextCfg = JsonUtil.Deserialize<AppConfig>(req.Payload);
                        nextCfg.EnsureDefaults();
                        bool layoutChanged;
                        bool wallpaperChanged;
                        lock (s_stateLock)
                        {
                            layoutChanged = !string.Equals(s_config.MonitorLayout, nextCfg.MonitorLayout, StringComparison.OrdinalIgnoreCase);
                            wallpaperChanged = s_config.ActiveWallpaperId != nextCfg.ActiveWallpaperId;
                            // Preserve existing library if UI didn't send full library
                            if (nextCfg.Library.Count == 0 && s_config.Library.Count > 0)
                                nextCfg.Library = s_config.Library;

                            s_config = nextCfg;
                            LibraryManager.SaveConfig(s_config);
                            LibraryManager.ApplyStartupRegistry(s_config.StartWithWindows, Application.ExecutablePath);
                            ApplyAudioCaptureNeed();
                        }
                        if (layoutChanged) s_pendingLayoutRebuild = true;
                        else if (wallpaperChanged) s_pendingReloadWallpapers = true;
                        try { if (s_hiddenForm != null && s_hiddenForm.IsHandleCreated) s_hiddenForm.BeginInvoke(new Action(ApplyTrayLanguage)); } catch { }
                        return new IpcResponse { Ok = true, Data = JsonUtil.Serialize(BuildTelemetry()) };
                    }

                case "select_wallpaper":
                    {
                        var args = JsonUtil.Deserialize<Dictionary<string, string>>(req.Payload);
                        string id = args.ContainsKey("id") ? args["id"] : "";
                        string mon = args.ContainsKey("monitor") ? args["monitor"] : "";
                        lock (s_stateLock)
                        {
                            if (!string.IsNullOrEmpty(mon) && string.Equals(s_config.MonitorLayout, "PerMonitor", StringComparison.OrdinalIgnoreCase))
                                s_config.MonitorAssignments[mon] = id;
                            else
                                s_config.ActiveWallpaperId = id;
                            LibraryManager.SaveConfig(s_config);
                        }
                        s_pendingReloadWallpapers = true;
                        return new IpcResponse { Ok = true, Data = JsonUtil.Serialize(BuildTelemetry()) };
                    }

                case "import_files":
                    {
                        var files = JsonUtil.Deserialize<List<string>>(req.Payload);
                        var added = new List<WallpaperItem>();
                        lock (s_stateLock)
                        {
                            foreach (var f in files)
                            {
                                var item = LibraryManager.ImportFile(s_config, f);
                                if (item != null) added.Add(item);
                            }
                            if (added.Count > 0)
                            {
                                s_config.ActiveWallpaperId = added[0].Id;
                                LibraryManager.SaveConfig(s_config);
                                s_pendingReloadWallpapers = true;
                            }
                        }
                        return new IpcResponse { Ok = true, Data = JsonUtil.Serialize(new Dictionary<string, object> { { "added", added }, { "library", s_config.Library } }) };
                    }

                case "delete_wallpaper":
                    {
                        var args = JsonUtil.Deserialize<Dictionary<string, string>>(req.Payload);
                        string id = args.ContainsKey("id") ? args["id"] : "";
                        lock (s_stateLock)
                        {
                            s_config.Library.RemoveAll(x => x.Id == id && x.Source != "Builtin");
                            if (s_config.ActiveWallpaperId == id && s_config.Library.Count > 0)
                            {
                                s_config.ActiveWallpaperId = s_config.Library[0].Id;
                                s_pendingReloadWallpapers = true;
                            }
                            LibraryManager.SaveConfig(s_config);
                        }
                        return new IpcResponse { Ok = true, Data = JsonUtil.Serialize(s_config.Library) };
                    }

                case "toggle_favorite":
                    {
                        var args = JsonUtil.Deserialize<Dictionary<string, string>>(req.Payload);
                        string id = args.ContainsKey("id") ? args["id"] : "";
                        lock (s_stateLock)
                        {
                            var it = s_config.Library.Find(x => x.Id == id);
                            if (it != null) { it.Favorite = !it.Favorite; LibraryManager.SaveConfig(s_config); }
                        }
                        return new IpcResponse { Ok = true, Data = JsonUtil.Serialize(s_config.Library) };
                    }

                case "scan_workshop":
                    {
                        List<WallpaperItem> found;
                        lock (s_stateLock)
                        {
                            found = LibraryManager.ScanSteamWorkshop(s_config);
                            LibraryManager.SaveConfig(s_config);
                        }
                        return new IpcResponse { Ok = true, Data = JsonUtil.Serialize(new Dictionary<string, object> { { "importedCount", found.Count }, { "library", s_config.Library } }) };
                    }

                case "upscale_image":
                    {
                        var args = JsonUtil.Deserialize<Dictionary<string, string>>(req.Payload);
                        string id = args.ContainsKey("id") ? args["id"] : "";
                        string tier = args.ContainsKey("tier") ? args["tier"] : "2k";
                        int tw = tier == "4k" ? 3840 : 2560;
                        int th = tier == "4k" ? 2160 : 1440;
                        WallpaperItem it;
                        lock (s_stateLock) it = s_config.Library.Find(x => x.Id == id);
                        if (it == null || !File.Exists(it.FilePath))
                            return new IpcResponse { Ok = false, Error = "Image item not found." };

                        string outPath = Path.Combine(AppPaths.UpscaledDir, it.Id + "_" + tier + ".png");
                        D3D11WallpaperRenderer.UpscaleImageToTarget(it.FilePath, outPath, tw, th, (float)s_config.Sharpen.Strength, (float)s_config.Sharpen.ClarityBoost);
                        lock (s_stateLock)
                        {
                            it.Upscaled2KPath = outPath;
                            LibraryManager.SaveConfig(s_config);
                        }
                        if (s_config.ActiveWallpaperId == it.Id) s_pendingReloadWallpapers = true;
                        return new IpcResponse { Ok = true, Data = JsonUtil.Serialize(new Dictionary<string, object> { { "upscaledPath", outPath }, { "library", s_config.Library } }) };
                    }

                case "toggle_pause":
                    s_manualPause = !s_manualPause;
                    return new IpcResponse { Ok = true, Data = JsonUtil.Serialize(BuildTelemetry()) };

                case "toggle_manual_freeze":
                    s_manualFreeze = !s_manualFreeze;
                    return new IpcResponse { Ok = true, Data = JsonUtil.Serialize(BuildTelemetry()) };

                case "next_wallpaper":
                    SwitchNextWallpaper();
                    return new IpcResponse { Ok = true, Data = JsonUtil.Serialize(BuildTelemetry()) };

                case "reattach_desktop":
                    s_pendingReattach = true;
                    return new IpcResponse { Ok = true, Data = "reattached" };

                case "trim_memory":
                    NativeWin32.TrimMemory();
                    return new IpcResponse { Ok = true, Data = JsonUtil.Serialize(BuildTelemetry()) };

                case "shutdown":
                    s_running = false;
                    s_hiddenForm?.BeginInvoke(new Action(Application.Exit));
                    return new IpcResponse { Ok = true, Data = "bye" };

                default:
                    return new IpcResponse { Ok = false, Error = "Unknown command: " + cmd };
            }
        }

        private static void InitSystemTray()
        {
            s_trayMenu = new ContextMenuStrip();
            s_miStatus = new ToolStripMenuItem("AuraWall • Live") { Enabled = false };
            s_miOpen = new ToolStripMenuItem("Open AuraWall Studio", null, (s, e) => LaunchStudioProcess()) { Font = new Font("Segoe UI", 9f, FontStyle.Bold) };
            s_miFreeze = new ToolStripMenuItem("Freeze to Static Image (0% GPU)", null, (s, e) => s_manualFreeze = !s_manualFreeze);
            s_miPause = new ToolStripMenuItem("Pause", null, (s, e) => s_manualPause = !s_manualPause);
            s_miNext = new ToolStripMenuItem("Next Wallpaper", null, (s, e) => SwitchNextWallpaper());
            s_miSharpen = new ToolStripMenuItem("Auto-Sharpen (<2K CAS)", null, (s, e) =>
            {
                s_config.Sharpen.Mode = s_config.Sharpen.Mode == "Off" ? "AutoBelow2K" : "Off";
                LibraryManager.SaveConfig(s_config);
            });
            s_miGameMode = new ToolStripMenuItem("Auto Game Mode", null, (s, e) =>
            {
                s_config.GameMode.Enabled = !s_config.GameMode.Enabled;
                LibraryManager.SaveConfig(s_config);
            });
            s_miReattach = new ToolStripMenuItem("Re-attach Desktop Layer", null, (s, e) => s_pendingReattach = true);
            s_miExit = new ToolStripMenuItem("Exit AuraWall", null, (s, e) => { s_running = false; Application.Exit(); });

            s_trayMenu.Items.AddRange(new ToolStripItem[]
            {
                s_miStatus, new ToolStripSeparator(),
                s_miOpen, new ToolStripSeparator(),
                s_miFreeze, s_miPause, s_miNext, new ToolStripSeparator(),
                s_miSharpen, s_miGameMode, s_miReattach, new ToolStripSeparator(),
                s_miExit
            });

            ApplyTrayLanguage();

            s_tray = new NotifyIcon
            {
                Icon = CreateAppIcon(),
                Text = "AuraWall Engine",
                ContextMenuStrip = s_trayMenu,
                Visible = true
            };
            s_tray.DoubleClick += (s, e) => LaunchStudioProcess();
        }

        private static void ApplyTrayLanguage()
        {
            if (s_miOpen == null) return;
            bool vi = string.Equals(s_config?.Language, "vi", StringComparison.OrdinalIgnoreCase);
            s_miOpen.Text = vi ? "Mở AuraWall Studio" : "Open AuraWall Studio";
            s_miFreeze.Text = vi ? "Đóng băng thành ảnh (0% GPU)" : "Freeze to Static Image (0% GPU)";
            s_miPause.Text = vi ? "Tạm dừng" : "Pause";
            s_miNext.Text = vi ? "Hình nền tiếp theo" : "Next Wallpaper";
            s_miSharpen.Text = vi ? "Tự động làm nét (<2K CAS)" : "Auto-Sharpen (<2K CAS)";
            s_miGameMode.Text = vi ? "Chế độ Game Mode tự động" : "Auto Game Mode";
            s_miReattach.Text = vi ? "Gắn lại lớp Desktop" : "Re-attach Desktop Layer";
            s_miExit.Text = vi ? "Thoát AuraWall" : "Exit AuraWall";
        }

        private static void UpdateTrayStatusUi()
        {
            if (s_hiddenForm == null || !s_hiddenForm.IsHandleCreated) return;
            try
            {
                var proc = Process.GetCurrentProcess();
                double ramMb = Math.Round(proc.WorkingSet64 / (1024.0 * 1024.0), 1);
                string statusText = $"AuraWall • {s_engineState} • {ramMb} MB RAM";
                if (statusText.Length > 62) statusText = statusText.Substring(0, 62);

                s_hiddenForm.BeginInvoke(new Action(() =>
                {
                    if (s_tray == null) return;
                    s_tray.Text = statusText;
                    s_miStatus.Text = $"{s_engineState} | {ramMb} MB RAM | {(s_isZeroVramFrozen ? "0% GPU" : (Math.Round(s_currentFps) + " FPS"))}";
                    s_miFreeze.Checked = s_manualFreeze;
                    s_miPause.Checked = s_manualPause;
                    s_miSharpen.Checked = s_config.Sharpen.Mode != "Off";
                    s_miGameMode.Checked = s_config.GameMode.Enabled;
                }));
            }
            catch { }
        }

        private static void LaunchStudioProcess()
        {
            try
            {
                string dir = Path.GetDirectoryName(Application.ExecutablePath);
                string studioExe = Path.Combine(dir, "AuraWallStudio.exe");
                if (File.Exists(studioExe))
                {
                    Process.Start(new ProcessStartInfo(studioExe) { UseShellExecute = true });
                }
            }
            catch { }
        }

        private static void DisposeSurfaces()
        {
            foreach (var s in s_surfaces) s.Dispose();
            s_surfaces.Clear();
        }

        private static string SanitizeFileName(string s)
        {
            foreach (char c in Path.GetInvalidFileNameChars()) s = s.Replace(c, '_');
            return s.Replace('.', '_').Trim('_');
        }

        private static Icon CreateAppIcon()
        {
            using (var bmp = new Bitmap(64, 64, PixelFormat.Format32bppArgb))
            using (var g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                using (var bg = new LinearGradientBrush(new Rectangle(0, 0, 64, 64), Color.FromArgb(14, 24, 48), Color.FromArgb(38, 16, 68), 45f))
                using (var path = RoundedRect(new Rectangle(4, 4, 56, 56), 14))
                    g.FillPath(bg, path);

                using (var pen = new Pen(Color.FromArgb(65, 220, 255), 5.5f) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
                {
                    g.DrawLines(pen, new[] { new PointF(16, 46), new PointF(32, 16), new PointF(48, 46) });
                    g.DrawLine(pen, new PointF(23, 36), new PointF(41, 36));
                }
                return Icon.FromHandle(bmp.GetHicon());
            }
        }

        private static GraphicsPath RoundedRect(Rectangle bounds, int r)
        {
            var p = new GraphicsPath();
            int d = r * 2;
            p.AddArc(bounds.X, bounds.Y, d, d, 180, 90);
            p.AddArc(bounds.Right - d, bounds.Y, d, d, 270, 90);
            p.AddArc(bounds.Right - d, bounds.Bottom - d, d, d, 0, 90);
            p.AddArc(bounds.X, bounds.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }
    }
}
