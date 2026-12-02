using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Text.RegularExpressions;
using Microsoft.Win32;
using AuraWall.Shared;

namespace AuraWall.Engine
{
    internal static class LibraryManager
    {
        private static readonly HashSet<string> VideoExts = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            { ".mp4", ".mkv", ".webm", ".mov", ".wmv", ".avi", ".m4v" };
        private static readonly HashSet<string> ImageExts = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            { ".jpg", ".jpeg", ".png", ".bmp", ".webp" };

        public static AppConfig LoadConfig()
        {
            try
            {
                if (File.Exists(AppPaths.ConfigFile))
                {
                    string json = File.ReadAllText(AppPaths.ConfigFile);
                    var cfg = JsonUtil.Deserialize<AppConfig>(json);
                    cfg.EnsureDefaults();
                    return cfg;
                }
            }
            catch { }
            var def = AppConfig.CreateDefault();
            SaveConfig(def);
            return def;
        }

        public static void SaveConfig(AppConfig cfg)
        {
            try
            {
                string tmp = AppPaths.ConfigFile + ".tmp";
                File.WriteAllText(tmp, JsonUtil.Serialize(cfg));
                if (File.Exists(AppPaths.ConfigFile)) File.Delete(AppPaths.ConfigFile);
                File.Move(tmp, AppPaths.ConfigFile);
            }
            catch { }
        }

        public static void ApplyStartupRegistry(bool enabled, string engineExePath)
        {
            try
            {
                using (var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run", true))
                {
                    if (key == null) return;
                    if (enabled && File.Exists(engineExePath))
                        key.SetValue("AuraWall", "\"" + engineExePath + "\"");
                    else
                        key.DeleteValue("AuraWall", false);
                }
            }
            catch { }
        }

        public static void EnsureBuiltinThumbnails(AppConfig cfg)
        {
            foreach (var item in cfg.Library)
            {
                if (string.Equals(item.Type, "Shader", StringComparison.OrdinalIgnoreCase))
                {
                    string thumb = Path.Combine(AppPaths.ThumbnailsDir, item.Id + ".jpg");
                    if (!File.Exists(thumb))
                    {
                        D3D11WallpaperRenderer.RenderShaderThumbnail(item.ShaderPreset, thumb, 480, 270);
                    }
                    if (File.Exists(thumb)) item.ThumbnailPath = thumb;
                }
            }
        }

        public static WallpaperItem ImportFile(AppConfig cfg, string filePath, string customTitle = null, string source = "Local", string existingThumb = null, string tags = "")
        {
            if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath)) return null;
            string fullPath = Path.GetFullPath(filePath);
            string ext = Path.GetExtension(fullPath);

            string type;
            if (VideoExts.Contains(ext)) type = "Video";
            else if (string.Equals(ext, ".gif", StringComparison.OrdinalIgnoreCase)) type = "Gif";
            else if (ImageExts.Contains(ext)) type = "Image";
            else return null;

            // Avoid duplicates
            for (int i = 0; i < cfg.Library.Count; i++)
            {
                if (string.Equals(cfg.Library[i].FilePath, fullPath, StringComparison.OrdinalIgnoreCase))
                    return cfg.Library[i];
            }

            string id = "wp-" + Guid.NewGuid().ToString("N").Substring(0, 10);
            var fi = new FileInfo(fullPath);
            var item = new WallpaperItem
            {
                Id = id,
                Title = string.IsNullOrWhiteSpace(customTitle) ? Path.GetFileNameWithoutExtension(fullPath) : customTitle.Trim(),
                Type = type,
                FilePath = fullPath,
                FileSizeBytes = fi.Length,
                Source = source,
                Tags = string.IsNullOrWhiteSpace(tags) ? type : tags,
                DateAdded = DateTime.Now.ToString("yyyy-MM-dd")
            };

            string thumbOut = Path.Combine(AppPaths.ThumbnailsDir, id + ".jpg");
            if (!string.IsNullOrEmpty(existingThumb) && File.Exists(existingThumb))
            {
                try
                {
                    CreateJpegThumbnail(existingThumb, thumbOut, 480, 270);
                    item.ThumbnailPath = thumbOut;
                }
                catch { }
            }

            if (type == "Image" || type == "Gif")
            {
                try
                {
                    using (var img = Image.FromFile(fullPath))
                    {
                        item.NativeWidth = img.Width;
                        item.NativeHeight = img.Height;
                        if (string.IsNullOrEmpty(item.ThumbnailPath))
                        {
                            SaveScaledThumb(img, thumbOut, 480, 270);
                            item.ThumbnailPath = thumbOut;
                        }
                    }
                }
                catch { }
            }
            else if (type == "Video")
            {
                // Extract video metadata & first thumbnail frame via Windows Shell / Media Foundation fallback
                TryProbeVideoThumbnail(fullPath, thumbOut, item);
            }

            cfg.Library.Insert(0, item);
            return item;
        }

        // Scan Steam Wallpaper Engine Workshop folder (431960) across all Steam Library drives!
        public static List<WallpaperItem> ScanSteamWorkshop(AppConfig cfg)
        {
            var imported = new List<WallpaperItem>();
            var workshopDirs = FindSteamWorkshopDirs();

            foreach (var dir in workshopDirs)
            {
                if (!Directory.Exists(dir)) continue;
                string[] folders;
                try { folders = Directory.GetDirectories(dir); } catch { continue; }

                foreach (var folder in folders)
                {
                    string projJson = Path.Combine(folder, "project.json");
                    if (!File.Exists(projJson)) continue;
                    try
                    {
                        string raw = File.ReadAllText(projJson);
                        var map = JsonUtil.Deserialize<Dictionary<string, object>>(raw);
                        string type = map.ContainsKey("type") ? Convert.ToString(map["type"]) : "";
                        string fileRel = map.ContainsKey("file") ? Convert.ToString(map["file"]) : "";
                        string title = map.ContainsKey("title") ? Convert.ToString(map["title"]) : Path.GetFileName(folder);
                        string previewRel = map.ContainsKey("preview") ? Convert.ToString(map["preview"]) : "";

                        if (string.IsNullOrWhiteSpace(fileRel)) continue;
                        string mediaPath = Path.Combine(folder, fileRel.Replace('/', Path.DirectorySeparatorChar));
                        if (!File.Exists(mediaPath)) continue;

                        string ext = Path.GetExtension(mediaPath);
                        if (!VideoExts.Contains(ext) && !ImageExts.Contains(ext) && !string.Equals(ext, ".gif", StringComparison.OrdinalIgnoreCase))
                            continue;

                        string previewPath = string.IsNullOrWhiteSpace(previewRel)
                            ? ""
                            : Path.Combine(folder, previewRel.Replace('/', Path.DirectorySeparatorChar));

                        int beforeCount = cfg.Library.Count;
                        var item = ImportFile(cfg, mediaPath, title, "Workshop", previewPath, "Workshop, " + type);
                        if (item != null && cfg.Library.Count > beforeCount)
                        {
                            imported.Add(item);
                        }
                    }
                    catch { }
                }
            }
            return imported;
        }

        private static List<string> FindSteamWorkshopDirs()
        {
            var roots = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            try
            {
                using (var key = Registry.CurrentUser.OpenSubKey(@"Software\Valve\Steam"))
                {
                    string sp = key?.GetValue("SteamPath") as string;
                    if (!string.IsNullOrEmpty(sp)) roots.Add(sp.Replace('/', Path.DirectorySeparatorChar));
                }
            }
            catch { }

            roots.Add(@"C:\Program Files (x86)\Steam");
            roots.Add(@"D:\SteamLibrary");
            roots.Add(@"E:\SteamLibrary");

            var expanded = new HashSet<string>(roots, StringComparer.OrdinalIgnoreCase);
            foreach (var r in roots)
            {
                string vdf = Path.Combine(r, "steamapps", "libraryfolders.vdf");
                if (File.Exists(vdf))
                {
                    try
                    {
                        string text = File.ReadAllText(vdf);
                        foreach (Match m in Regex.Matches(text, "\"path\"\\s+\"([^\"]+)\""))
                        {
                            string libPath = m.Groups[1].Value.Replace("\\\\", "\\");
                            if (Directory.Exists(libPath)) expanded.Add(libPath);
                        }
                    }
                    catch { }
                }
            }

            var results = new List<string>();
            foreach (var r in expanded)
            {
                string ws = Path.Combine(r, "steamapps", "workshop", "content", "431960");
                if (Directory.Exists(ws)) results.Add(ws);
            }
            return results;
        }

        private static void CreateJpegThumbnail(string srcPath, string outPath, int maxW, int maxH)
        {
            using (var img = Image.FromFile(srcPath))
                SaveScaledThumb(img, outPath, maxW, maxH);
        }

        public static void SaveScaledThumb(Image src, string outPath, int maxW, int maxH)
        {
            double ratio = Math.Min((double)maxW / Math.Max(1, src.Width), (double)maxH / Math.Max(1, src.Height));
            int tw = Math.Max(16, (int)Math.Round(src.Width * ratio));
            int th = Math.Max(16, (int)Math.Round(src.Height * ratio));
            using (var bmp = new Bitmap(tw, th, PixelFormat.Format24bppRgb))
            {
                using (var g = Graphics.FromImage(bmp))
                {
                    g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                    g.DrawImage(src, 0, 0, tw, th);
                }
                bmp.Save(outPath, ImageFormat.Jpeg);
            }
        }

        private static void TryProbeVideoThumbnail(string videoPath, string outThumbPath, WallpaperItem item)
        {
            // Lightweight Media Foundation offscreen 1-frame probe so imported videos immediately get resolution & thumbnail!
            IntPtr dev = IntPtr.Zero, ctx = IntPtr.Zero;
            try
            {
                uint[] levels = { 0xb000, 0xa100, 0xa000 };
                uint fl;
                int hr = NativeD3D11.D3D11CreateDevice(IntPtr.Zero, NativeD3D11.D3D_DRIVER_TYPE_HARDWARE, IntPtr.Zero,
                    NativeD3D11.D3D11_CREATE_DEVICE_BGRA_SUPPORT | NativeD3D11.D3D11_CREATE_DEVICE_VIDEO_SUPPORT,
                    levels, (uint)levels.Length, NativeD3D11.D3D11_SDK_VERSION,
                    out dev, out fl, out ctx);
                if (hr < 0 || dev == IntPtr.Zero) return;

                using (var player = new VideoPlayerMF(dev))
                {
                    player.LoadAndPlay(videoPath, 0.25, 1.0, 0.0, true);
                    var sw = System.Diagnostics.Stopwatch.StartNew();
                    while (sw.ElapsedMilliseconds < 2500)
                    {
                        if (player.UpdateVideoFrame() && player.HasFrame && player.VideoWidth > 0)
                        {
                            item.NativeWidth = player.VideoWidth;
                            item.NativeHeight = player.VideoHeight;
                            item.DurationSec = player.DurationSec;

                            // Readback video texture for crisp thumbnail
                            IntPtr staging = IntPtr.Zero;
                            try
                            {
                                var desc = new NativeD3D11.D3D11_TEXTURE2D_DESC
                                {
                                    Width = (uint)player.VideoWidth,
                                    Height = (uint)player.VideoHeight,
                                    MipLevels = 1, ArraySize = 1,
                                    Format = NativeD3D11.DXGI_FORMAT_B8G8R8A8_UNORM,
                                    SampleDesc = new NativeD3D11.DXGI_SAMPLE_DESC { Count = 1 },
                                    Usage = NativeD3D11.D3D11_USAGE_STAGING,
                                    CPUAccessFlags = NativeD3D11.D3D11_CPU_ACCESS_READ
                                };
                                if (NativeD3D11.Device_CreateTexture2D(dev, ref desc, IntPtr.Zero, out staging) == 0)
                                {
                                    NativeD3D11.Ctx_CopyResource(ctx, staging, player.VideoTexture);
                                    NativeD3D11.D3D11_MAPPED_SUBRESOURCE mapped;
                                    if (NativeD3D11.Ctx_Map(ctx, staging, NativeD3D11.D3D11_MAP_READ, out mapped) == 0)
                                    {
                                        try
                                        {
                                            using (var bmp = new Bitmap(player.VideoWidth, player.VideoHeight, PixelFormat.Format32bppArgb))
                                            {
                                                var bd = bmp.LockBits(new Rectangle(0, 0, bmp.Width, bmp.Height), ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
                                                int rb = bmp.Width * 4;
                                                byte[] line = new byte[rb];
                                                for (int y = 0; y < bmp.Height; y++)
                                                {
                                                    System.Runtime.InteropServices.Marshal.Copy(IntPtr.Add(mapped.pData, y * (int)mapped.RowPitch), line, 0, rb);
                                                    System.Runtime.InteropServices.Marshal.Copy(line, 0, IntPtr.Add(bd.Scan0, y * bd.Stride), rb);
                                                }
                                                bmp.UnlockBits(bd);
                                                SaveScaledThumb(bmp, outThumbPath, 480, 270);
                                                item.ThumbnailPath = outThumbPath;
                                            }
                                        }
                                        finally { NativeD3D11.Ctx_Unmap(ctx, staging); }
                                    }
                                }
                            }
                            finally { NativeD3D11.SafeRelease(ref staging); }
                            break;
                        }
                        System.Threading.Thread.Sleep(25);
                    }
                }
            }
            catch { }
            finally
            {
                NativeD3D11.SafeRelease(ref ctx);
                NativeD3D11.SafeRelease(ref dev);
            }
        }
    }
}
