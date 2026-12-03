using System;
using System.Collections.Generic;
using System.IO;
using System.Web.Script.Serialization;

namespace AuraWall.Shared
{
    public static class AppPaths
    {
        public static string DataDir
        {
            get
            {
                string dir = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "AuraWall");
                Directory.CreateDirectory(dir);
                return dir;
            }
        }

        public static string ConfigFile => Path.Combine(DataDir, "config.json");
        public static string ThumbnailsDir => EnsureDir(Path.Combine(DataDir, "cache", "thumbnails"));
        public static string UpscaledDir => EnsureDir(Path.Combine(DataDir, "cache", "upscaled"));
        public static string FreezeDir => EnsureDir(Path.Combine(DataDir, "cache", "freeze"));
        public static string LogsDir => EnsureDir(Path.Combine(DataDir, "logs"));
        public static string EngineLogFile => Path.Combine(LogsDir, "engine.log");
        public static string PipeName => "AuraWall_IPC_v1";
        public static string EngineMutexName => "Local\\AuraWall_Engine_SingleInstance_v1";
        public static string StudioMutexName => "Local\\AuraWall_Studio_SingleInstance_v1";

        private static string EnsureDir(string path)
        {
            Directory.CreateDirectory(path);
            return path;
        }
    }

    public static class JsonUtil
    {
        private static JavaScriptSerializer CreateSerializer()
        {
            return new JavaScriptSerializer { MaxJsonLength = 64 * 1024 * 1024 };
        }

        public static string Serialize(object obj)
        {
            return CreateSerializer().Serialize(obj);
        }

        public static T Deserialize<T>(string json) where T : new()
        {
            if (string.IsNullOrWhiteSpace(json)) return new T();
            var result = CreateSerializer().Deserialize<T>(json);
            return result != null ? result : new T();
        }
    }

    public class AppConfig
    {
        public string Language { get; set; } = "en";
        public bool StartWithWindows { get; set; } = false;
        public int TargetFps { get; set; } = 30;
        public string MonitorLayout { get; set; } = "PerMonitor"; // PerMonitor | Clone | Span
        public string ActiveWallpaperId { get; set; } = "shader-aurora";
        public Dictionary<string, string> MonitorAssignments { get; set; } = new Dictionary<string, string>();
        public GameModeConfig GameMode { get; set; } = new GameModeConfig();
        public SharpenConfig Sharpen { get; set; } = new SharpenConfig();
        public VisualConfig Visual { get; set; } = new VisualConfig();
        public PlaylistConfig Playlist { get; set; } = new PlaylistConfig();
        public List<WallpaperItem> Library { get; set; } = new List<WallpaperItem>();

        public static AppConfig CreateDefault()
        {
            var cfg = new AppConfig();
            cfg.Library = BuiltinWallpapers();
            cfg.GameMode.CustomRules = new List<AppRule>
            {
                new AppRule { ProcessName = "VALORANT-Win64-Shipping", Action = "FreezeToImage", Note = "Valorant" },
                new AppRule { ProcessName = "League of Legends", Action = "FreezeToImage", Note = "League of Legends" },
                new AppRule { ProcessName = "cs2", Action = "FreezeToImage", Note = "Counter-Strike 2" },
                new AppRule { ProcessName = "GenshinImpact", Action = "FreezeToImage", Note = "Genshin Impact" },
                new AppRule { ProcessName = "Client-Win64-Shipping", Action = "FreezeToImage", Note = "Wuthering Waves / UE" },
                new AppRule { ProcessName = "Cyberpunk2077", Action = "FreezeToImage", Note = "Cyberpunk 2077" },
                new AppRule { ProcessName = "eldenring", Action = "FreezeToImage", Note = "Elden Ring" },
                new AppRule { ProcessName = "dota2", Action = "FreezeToImage", Note = "Dota 2" },
                new AppRule { ProcessName = "r5apex", Action = "FreezeToImage", Note = "Apex Legends" },
                new AppRule { ProcessName = "GTA5", Action = "FreezeToImage", Note = "GTA V" }
            };
            return cfg;
        }

        public static List<WallpaperItem> BuiltinWallpapers()
        {
            return new List<WallpaperItem>
            {
                new WallpaperItem
                {
                    Id = "shader-aurora",
                    Title = "Aurora Borealis",
                    Type = "Shader",
                    ShaderPreset = "aurora",
                    NativeWidth = 3840,
                    NativeHeight = 2160,
                    Source = "Builtin",
                    Tags = "4K, Shader, Nature, Calm",
                    Favorite = true,
                    DateAdded = "2026-12-01"
                },
                new WallpaperItem
                {
                    Id = "shader-cyberpunk",
                    Title = "Cyberpunk Horizon",
                    Type = "Shader",
                    ShaderPreset = "cyberpunk",
                    NativeWidth = 3840,
                    NativeHeight = 2160,
                    Source = "Builtin",
                    Tags = "4K, Shader, Neon, Audio Reactive",
                    Favorite = true,
                    DateAdded = "2026-12-01"
                },
                new WallpaperItem
                {
                    Id = "shader-nebula",
                    Title = "Cosmic Nebula",
                    Type = "Shader",
                    ShaderPreset = "nebula",
                    NativeWidth = 3840,
                    NativeHeight = 2160,
                    Source = "Builtin",
                    Tags = "4K, Shader, Space, Parallax",
                    Favorite = false,
                    DateAdded = "2026-12-01"
                },
                new WallpaperItem
                {
                    Id = "shader-silk",
                    Title = "Liquid Silk",
                    Type = "Shader",
                    ShaderPreset = "silk",
                    NativeWidth = 3840,
                    NativeHeight = 2160,
                    Source = "Builtin",
                    Tags = "4K, Shader, Minimal, Focus",
                    Favorite = true,
                    DateAdded = "2026-12-01"
                },
                new WallpaperItem
                {
                    Id = "shader-rainy",
                    Title = "Midnight Rain Bokeh",
                    Type = "Shader",
                    ShaderPreset = "rainy",
                    NativeWidth = 3840,
                    NativeHeight = 2160,
                    Source = "Builtin",
                    Tags = "4K, Shader, Rain, Cozy",
                    Favorite = false,
                    DateAdded = "2026-12-01"
                },
                new WallpaperItem
                {
                    Id = "shader-starfield",
                    Title = "Zen Bokeh Drift",
                    Type = "Shader",
                    ShaderPreset = "starfield",
                    NativeWidth = 3840,
                    NativeHeight = 2160,
                    Source = "Builtin",
                    Tags = "4K, Shader, Bokeh, Relax",
                    Favorite = false,
                    DateAdded = "2026-12-01"
                }
            };
        }

        public void EnsureDefaults()
        {
            if (string.IsNullOrWhiteSpace(Language)) Language = "en";
            if (GameMode == null) GameMode = new GameModeConfig();
            if (GameMode.CustomRules == null) GameMode.CustomRules = new List<AppRule>();
            if (Sharpen == null) Sharpen = new SharpenConfig();
            if (Visual == null) Visual = new VisualConfig();
            if (Playlist == null) Playlist = new PlaylistConfig();
            if (Playlist.ItemIds == null) Playlist.ItemIds = new List<string>();
            if (MonitorAssignments == null) MonitorAssignments = new Dictionary<string, string>();
            if (Library == null) Library = new List<WallpaperItem>();

            // Guarantee all built-in shader wallpapers exist in library
            var builtins = BuiltinWallpapers();
            foreach (var b in builtins)
            {
                bool exists = false;
                for (int i = 0; i < Library.Count; i++)
                {
                    if (Library[i].Id == b.Id) { exists = true; break; }
                }
                if (!exists) Library.Insert(0, b);
            }
            if (string.IsNullOrEmpty(ActiveWallpaperId)) ActiveWallpaperId = "shader-aurora";
            if (TargetFps < 10) TargetFps = 30;
            if (TargetFps > 144) TargetFps = 144;
        }
    }

    public class GameModeConfig
    {
        public bool Enabled { get; set; } = true;
        public bool ZeroVramFreeze { get; set; } = true;      // Unload video decoder + D3D11, show static frame (~6MB RAM, 0% GPU)
        public bool DetectFullscreen { get; set; } = true;    // Exclusive D3D & borderless fullscreen games
        public bool DetectMaximized { get; set; } = false;    // Optional: also freeze when any maximized window covers desktop
        public bool FreezeOnBattery { get; set; } = true;     // Laptop battery saver: freeze video when unplugged
        public int LowBatteryPercent { get; set; } = 25;
        public int BatteryFpsCap { get; set; } = 24;
        public int ResumeDelayMs { get; set; } = 1500;        // Grace delay before resuming live video after leaving game
        public bool MuteOnGame { get; set; } = true;
        public bool MuteWhenOtherAudio { get; set; } = true;
        public List<AppRule> CustomRules { get; set; } = new List<AppRule>();
    }

    public class AppRule
    {
        public string ProcessName { get; set; } = "";
        public string Action { get; set; } = "FreezeToImage"; // FreezeToImage | Pause | Mute | Ignore
        public string Note { get; set; } = "";
    }

    public class SharpenConfig
    {
        public string Mode { get; set; } = "AutoBelow2K";     // AutoBelow2K | AlwaysOn | Off
        public int ThresholdWidth { get; set; } = 2560;       // 2K QHD = 2560x1440
        public int ThresholdHeight { get; set; } = 1440;
        public double Strength { get; set; } = 0.72;          // 0.0 .. 1.0 AMD FidelityFX CAS strength
        public bool BicubicUpscale { get; set; } = true;      // Catmull-Rom Bicubic 5-tap upscaling
        public double ClarityBoost { get; set; } = 0.16;      // Subtle local micro-detail clarity
        public bool SplitCompareDesktop { get; set; } = false;// Live Before/After split bar right on desktop
        public double SplitPosition { get; set; } = 0.5;
        public bool AutoOfflineUpscaleImages { get; set; } = false;
    }

    public class VisualConfig
    {
        public string FillMode { get; set; } = "Cover";       // Cover | Contain | Stretch | Center
        public double Brightness { get; set; } = 1.0;         // 0.3 .. 1.8
        public double Contrast { get; set; } = 1.0;           // 0.5 .. 1.8
        public double Saturation { get; set; } = 1.0;         // 0.0 .. 2.0
        public double HueShift { get; set; } = 0.0;           // -180 .. 180 deg
        public double Blur { get; set; } = 0.0;               // 0.0 .. 1.0
        public double Vignette { get; set; } = 0.08;          // 0.0 .. 1.0
        public double PlaybackSpeed { get; set; } = 1.0;      // 0.25 .. 2.0
        public double Volume { get; set; } = 0.0;             // 0.0 .. 1.0
        public bool Muted { get; set; } = true;
        public double MouseParallax { get; set; } = 0.30;     // 0.0 .. 1.0
        public bool BreathingMotion { get; set; } = false;
        public string ParticleType { get; set; } = "None";    // None | Rain | Snow | Embers | Fireflies | Sakura
        public double ParticleIntensity { get; set; } = 0.55; // 0.0 .. 1.0
        public string AudioVisualizer { get; set; } = "None"; // None | Bars | Pulse | Wave
        public double AudioSensitivity { get; set; } = 1.1;   // 0.2 .. 3.0
        public bool ShowClockOverlay { get; set; } = false;
        public bool Clock24Hour { get; set; } = true;
    }

    public class PlaylistConfig
    {
        public bool Enabled { get; set; } = false;
        public string Mode { get; set; } = "Interval";        // Interval | TimeOfDay
        public int IntervalMinutes { get; set; } = 15;
        public bool Shuffle { get; set; } = false;
        public List<string> ItemIds { get; set; } = new List<string>();
        public string MorningId { get; set; } = "shader-silk";
        public string AfternoonId { get; set; } = "shader-aurora";
        public string EveningId { get; set; } = "shader-cyberpunk";
        public string NightId { get; set; } = "shader-rainy";
    }

    public class WallpaperItem
    {
        public string Id { get; set; } = "";
        public string Title { get; set; } = "";
        public string Type { get; set; } = "Image";           // Shader | Video | Image | Gif
        public string FilePath { get; set; } = "";
        public string ShaderPreset { get; set; } = "";
        public string ThumbnailPath { get; set; } = "";
        public string Upscaled2KPath { get; set; } = "";
        public int NativeWidth { get; set; } = 0;
        public int NativeHeight { get; set; } = 0;
        public double DurationSec { get; set; } = 0;
        public long FileSizeBytes { get; set; } = 0;
        public string Tags { get; set; } = "";
        public bool Favorite { get; set; } = false;
        public string Source { get; set; } = "Local";         // Builtin | Local | Workshop
        public string DateAdded { get; set; } = "";
    }

    public class MonitorSnapshot
    {
        public string DeviceName { get; set; } = "";
        public string FriendlyName { get; set; } = "";
        public int X { get; set; }
        public int Y { get; set; }
        public int Width { get; set; }
        public int Height { get; set; }
        public bool IsPrimary { get; set; }
        public string AssignedWallpaperId { get; set; } = "";
    }

    public class EngineTelemetry
    {
        public string EngineState { get; set; } = "Live";     // Live | FrozenGameMode | FrozenBattery | FrozenOccluded | FrozenManual | Paused
        public string ActiveReason { get; set; } = "";
        public string ActiveGameProcess { get; set; } = "";
        public double WorkingSetMb { get; set; }
        public double PrivateRamMb { get; set; }
        public double CurrentFps { get; set; }
        public int TargetFps { get; set; }
        public bool ZeroVramActive { get; set; }
        public string ActiveWallpaperId { get; set; } = "";
        public string ActiveWallpaperTitle { get; set; } = "";
        public string ActiveType { get; set; } = "";
        public int NativeWidth { get; set; }
        public int NativeHeight { get; set; }
        public int OutputWidth { get; set; }
        public int OutputHeight { get; set; }
        public bool IsBelow2K { get; set; }
        public bool AutoSharpenActive { get; set; }
        public double EffectiveSharpenStrength { get; set; }
        public double VideoPositionSec { get; set; }
        public double VideoDurationSec { get; set; }
        public double AudioLevel { get; set; }
        public bool OnBattery { get; set; }
        public int BatteryPercent { get; set; }
        public string DesktopAttachMode { get; set; } = "";
        public string FreezeFramePath { get; set; } = "";
        public string LastError { get; set; } = "";
        public List<MonitorSnapshot> Monitors { get; set; } = new List<MonitorSnapshot>();
    }

    public class IpcRequest
    {
        public string Command { get; set; } = "";
        public string Payload { get; set; } = "";
    }

    public class IpcResponse
    {
        public bool Ok { get; set; } = true;
        public string Error { get; set; } = "";
        public string Data { get; set; } = "";
    }
}
