using System;
using System.Collections.Generic;
using System.Diagnostics;
using AuraWall.Shared;

namespace AuraWall.Engine
{
    internal enum DetectionOutcome
    {
        Live,
        FreezeGameMode,
        FreezeBattery,
        FreezeOccluded,
        PauseKeepFrame,
        MuteOnly
    }

    internal sealed class DetectionResult
    {
        public DetectionOutcome Outcome { get; set; } = DetectionOutcome.Live;
        public string Reason { get; set; } = "";
        public string ProcessName { get; set; } = "";
        public bool OnBattery { get; set; }
        public int BatteryPercent { get; set; } = 100;
        public bool BatterySaver { get; set; }
    }

    // Smart multi-signal Game Mode, Fullscreen, Occlusion & Laptop Battery Detector with anti-thrash hysteresis
    internal sealed class GameDetector
    {
        private static readonly HashSet<string> ShellClasses = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "Progman", "WorkerW", "Shell_TrayWnd", "Shell_SecondaryTrayWnd",
            "NotifyIconOverflowWindow", "TopLevelWindowForOverflowXamlIsland",
            "Windows.UI.Core.CoreWindow", "XamlExplorerHostIslandWindow",
            "AuraWall_DesktopHost_Class_v1"
        };

        private static readonly HashSet<string> ShellProcesses = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "explorer", "SearchHost", "StartMenuExperienceHost", "ShellExperienceHost",
            "AuraWallEngine", "AuraWallStudio", "LockApp", "TextInputHost"
        };

        private static readonly HashSet<string> BuiltinKnownGames = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "VALORANT-Win64-Shipping", "League of Legends", "cs2", "csgo", "dota2",
            "GenshinImpact", "StarRail", "ZenlessZoneZero", "Client-Win64-Shipping",
            "Cyberpunk2077", "eldenring", "r5apex", "GTA5", "RDR2", "TslGame",
            "FortniteClient-Win64-Shipping", "Overwatch", "RobloxPlayerBeta",
            "MonsterHunterWorld", "MonsterHunterRise", "MonsterHunterWilds",
            "bg3", "bg3_dx11", "helldivers2", "b1-Win64-Shipping", "Palworld-Win64-Shipping",
            "NarakaBladepoint", "Warframe.x64", "Destiny2", "EscapeFromTarkov",
            "RainbowSix", "RainbowSix_Vulkan", "RocketLeague", "ForzaHorizon5",
            "FC24", "FC25", "FIFA23", "Hades", "Hades2", "Hollow Knight", "Stardew Valley",
            "Terraria", "osu!", "Minecraft.Windows"
        };

        private readonly Dictionary<uint, string> _pidCache = new Dictionary<uint, string>();
        private DateTime _lastCacheClear = DateTime.UtcNow;

        private DetectionOutcome _latchedOutcome = DetectionOutcome.Live;
        private string _latchedReason = "";
        private string _latchedProcess = "";
        private DateTime _clearSinceUtc = DateTime.MinValue;

        public DetectionResult Evaluate(GameModeConfig cfg, bool manualFreeze, bool manualPause)
        {
            var res = new DetectionResult();

            // Read laptop power / battery state
            NativeWin32.SYSTEM_POWER_STATUS pwr;
            if (NativeWin32.GetSystemPowerStatus(out pwr))
            {
                res.OnBattery = (pwr.ACLineStatus == 0);
                res.BatteryPercent = pwr.BatteryLifePercent <= 100 ? pwr.BatteryLifePercent : 100;
                res.BatterySaver = (pwr.SystemStatusFlag == 1);
            }

            if (manualFreeze)
            {
                res.Outcome = DetectionOutcome.FreezeGameMode;
                res.Reason = "Manual Freeze-to-Image";
                return res;
            }
            if (manualPause)
            {
                res.Outcome = DetectionOutcome.PauseKeepFrame;
                res.Reason = "Paused by user";
                return res;
            }
            if (cfg == null || !cfg.Enabled)
            {
                _latchedOutcome = DetectionOutcome.Live;
                res.Outcome = DetectionOutcome.Live;
                return res;
            }

            // Evaluate raw live conditions right now
            DetectionOutcome rawOutcome = DetectionOutcome.Live;
            string rawReason = "";
            string rawProc = "";

            // 1. Check foreground window & custom rules first
            IntPtr fg = NativeWin32.GetForegroundWindow();
            if (fg != IntPtr.Zero && NativeWin32.IsWindowVisible(fg) && !NativeWin32.IsIconic(fg) && !NativeWin32.IsWindowCloaked(fg))
            {
                string cls = NativeWin32.GetWindowClassName(fg);
                uint pid;
                NativeWin32.GetWindowThreadProcessId(fg, out pid);
                string procName = ResolveProcessName(pid);

                if (!ShellClasses.Contains(cls) && !ShellProcesses.Contains(procName))
                {
                    // Check user custom rules first (so Ignore whitelist always wins!)
                    AppRule matchedRule = FindMatchingRule(cfg.CustomRules, procName);
                    if (matchedRule != null)
                    {
                        if (string.Equals(matchedRule.Action, "Ignore", StringComparison.OrdinalIgnoreCase))
                        {
                            // Whitelisted app: skip fullscreen/game triggers for this window
                            rawOutcome = DetectionOutcome.Live;
                        }
                        else if (string.Equals(matchedRule.Action, "FreezeToImage", StringComparison.OrdinalIgnoreCase))
                        {
                            rawOutcome = DetectionOutcome.FreezeGameMode;
                            rawReason = "Game Rule: " + procName;
                            rawProc = procName;
                        }
                        else if (string.Equals(matchedRule.Action, "Pause", StringComparison.OrdinalIgnoreCase))
                        {
                            rawOutcome = DetectionOutcome.PauseKeepFrame;
                            rawReason = "Rule Pause: " + procName;
                            rawProc = procName;
                        }
                        else if (string.Equals(matchedRule.Action, "Mute", StringComparison.OrdinalIgnoreCase))
                        {
                            rawOutcome = DetectionOutcome.MuteOnly;
                            rawReason = "Rule Mute: " + procName;
                            rawProc = procName;
                        }
                    }
                    else
                    {
                        // Built-in game heuristic (exact match or Unreal Engine *-Win64-Shipping)
                        bool isKnownGame = BuiltinKnownGames.Contains(procName) ||
                                           procName.EndsWith("-Win64-Shipping", StringComparison.OrdinalIgnoreCase) ||
                                           procName.EndsWith("-WinGDK-Shipping", StringComparison.OrdinalIgnoreCase);

                        if (isKnownGame)
                        {
                            rawOutcome = DetectionOutcome.FreezeGameMode;
                            rawReason = "Game Detected: " + procName;
                            rawProc = procName;
                        }
                        else if (cfg.DetectFullscreen && IsWindowCoveringMonitor(fg))
                        {
                            rawOutcome = DetectionOutcome.FreezeGameMode;
                            rawReason = "Fullscreen App: " + procName;
                            rawProc = procName;
                        }
                        else if (cfg.DetectMaximized && NativeWin32.IsZoomed(fg))
                        {
                            rawOutcome = DetectionOutcome.FreezeOccluded;
                            rawReason = "Maximized Window: " + procName;
                            rawProc = procName;
                        }
                    }
                }
            }

            // 2. Exclusive Direct3D Fullscreen signal from Windows Shell (catches games even with obfuscated windows)
            if (rawOutcome == DetectionOutcome.Live && cfg.DetectFullscreen)
            {
                NativeWin32.QUERY_USER_NOTIFICATION_STATE quns;
                if (NativeWin32.SHQueryUserNotificationState(out quns) == 0)
                {
                    if (quns == NativeWin32.QUERY_USER_NOTIFICATION_STATE.QUNS_RUNNING_D3D_FULL_SCREEN)
                    {
                        rawOutcome = DetectionOutcome.FreezeGameMode;
                        rawReason = "DirectX Exclusive Fullscreen";
                        rawProc = string.IsNullOrEmpty(rawProc) ? "Fullscreen D3D Game" : rawProc;
                    }
                }
            }

            // 3. Laptop Battery / Power Saver auto-freeze
            if (rawOutcome == DetectionOutcome.Live && res.OnBattery)
            {
                if (cfg.FreezeOnBattery || res.BatterySaver || res.BatteryPercent <= cfg.LowBatteryPercent)
                {
                    rawOutcome = DetectionOutcome.FreezeBattery;
                    rawReason = res.BatterySaver
                        ? "Windows Battery Saver"
                        : (res.BatteryPercent <= cfg.LowBatteryPercent
                            ? ("Low Battery (" + res.BatteryPercent + "%)")
                            : ("On Battery (" + res.BatteryPercent + "%)"));
                }
            }

            // 4. Hysteresis / Grace period on exiting Game Mode so brief Alt+Tab doesn't thrash video decoder
            bool isFreezingNow = (rawOutcome == DetectionOutcome.FreezeGameMode ||
                                  rawOutcome == DetectionOutcome.FreezeBattery ||
                                  rawOutcome == DetectionOutcome.FreezeOccluded);
            bool wasFrozen = (_latchedOutcome == DetectionOutcome.FreezeGameMode ||
                              _latchedOutcome == DetectionOutcome.FreezeBattery ||
                              _latchedOutcome == DetectionOutcome.FreezeOccluded);

            if (isFreezingNow)
            {
                // Enter freeze IMMEDIATELY!
                _latchedOutcome = rawOutcome;
                _latchedReason = rawReason;
                _latchedProcess = rawProc;
                _clearSinceUtc = DateTime.MinValue;
            }
            else if (wasFrozen && cfg.ResumeDelayMs > 0)
            {
                if (_clearSinceUtc == DateTime.MinValue)
                {
                    _clearSinceUtc = DateTime.UtcNow;
                }
                if ((DateTime.UtcNow - _clearSinceUtc).TotalMilliseconds < cfg.ResumeDelayMs)
                {
                    // Stay frozen until grace period passes
                    res.Outcome = _latchedOutcome;
                    res.Reason = _latchedReason + " (Resuming...)";
                    res.ProcessName = _latchedProcess;
                    return res;
                }
                _latchedOutcome = rawOutcome;
                _latchedReason = rawReason;
                _latchedProcess = rawProc;
                _clearSinceUtc = DateTime.MinValue;
            }
            else
            {
                _latchedOutcome = rawOutcome;
                _latchedReason = rawReason;
                _latchedProcess = rawProc;
                _clearSinceUtc = DateTime.MinValue;
            }

            res.Outcome = _latchedOutcome;
            res.Reason = _latchedReason;
            res.ProcessName = _latchedProcess;
            return res;
        }

        private static bool IsWindowCoveringMonitor(IntPtr hwnd)
        {
            NativeWin32.RECT wRect;
            if (!NativeWin32.GetWindowRect(hwnd, out wRect)) return false;
            if (wRect.Width < 400 || wRect.Height < 300) return false;

            IntPtr hMon = NativeWin32.MonitorFromWindow(hwnd, 2 /* MONITOR_DEFAULTTONEAREST */);
            if (hMon == IntPtr.Zero) return false;

            var mi = new NativeWin32.MONITORINFOEX { cbSize = System.Runtime.InteropServices.Marshal.SizeOf(typeof(NativeWin32.MONITORINFOEX)) };
            if (!NativeWin32.GetMonitorInfoW(hMon, ref mi)) return false;

            var m = mi.rcMonitor;
            bool coversWidth = wRect.Left <= m.Left + 4 && wRect.Right >= m.Right - 4;
            bool coversHeight = wRect.Top <= m.Top + 4 && wRect.Bottom >= m.Bottom - 4;
            return coversWidth && coversHeight;
        }

        private static AppRule FindMatchingRule(List<AppRule> rules, string procName)
        {
            if (rules == null || string.IsNullOrEmpty(procName)) return null;
            string clean = procName.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)
                ? procName.Substring(0, procName.Length - 4)
                : procName;
            for (int i = 0; i < rules.Count; i++)
            {
                string r = (rules[i].ProcessName ?? "").Trim();
                if (r.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) r = r.Substring(0, r.Length - 4);
                if (string.Equals(r, clean, StringComparison.OrdinalIgnoreCase)) return rules[i];
            }
            return null;
        }

        private string ResolveProcessName(uint pid)
        {
            if (pid == 0) return "";
            if ((DateTime.UtcNow - _lastCacheClear).TotalSeconds > 20)
            {
                _pidCache.Clear();
                _lastCacheClear = DateTime.UtcNow;
            }
            string cached;
            if (_pidCache.TryGetValue(pid, out cached)) return cached;
            try
            {
                using (var p = Process.GetProcessById((int)pid))
                {
                    string name = p.ProcessName ?? "";
                    _pidCache[pid] = name;
                    return name;
                }
            }
            catch
            {
                _pidCache[pid] = "";
                return "";
            }
        }
    }
}
