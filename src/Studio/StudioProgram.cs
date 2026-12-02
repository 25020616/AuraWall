using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.IO.Pipes;
using System.Net;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;
using AuraWall.Shared;

namespace AuraWall.Studio
{
    // Local 127.0.0.1 HTTP Range streaming server exclusively for hover-to-play video/GIF previews inside AuraWall Studio.
    // Only serves file paths explicitly registered in AuraWall's config.json library by ID (prevents arbitrary file access).
    // Automatically stops when Studio closes (0 MB RAM in background).
    internal sealed class LocalMediaPreviewServer : IDisposable
    {
        private HttpListener _listener;
        private Thread _thread;
        private volatile bool _running;
        private readonly object _mapLock = new object();
        private readonly Dictionary<string, string> _idToPath = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        public int Port { get; private set; }
        public string BaseUrl => Port > 0 ? $"http://127.0.0.1:{Port}" : "";

        public void Start()
        {
            if (_running) return;
            var rng = new Random();
            for (int attempt = 0; attempt < 25; attempt++)
            {
                int candidate = rng.Next(49200, 64000);
                var listener = new HttpListener();
                listener.Prefixes.Add($"http://127.0.0.1:{candidate}/");
                try
                {
                    listener.Start();
                    _listener = listener;
                    Port = candidate;
                    _running = true;
                    _thread = new Thread(ServeLoop) { IsBackground = true, Name = "AuraWall-MediaPreviewHTTP" };
                    _thread.Start();
                    RefreshLibraryMapFromDisk();
                    return;
                }
                catch
                {
                    try { listener.Close(); } catch { }
                }
            }
        }

        public void RefreshLibraryMapFromDisk()
        {
            try
            {
                if (!File.Exists(AppPaths.ConfigFile)) return;
                var cfg = JsonUtil.Deserialize<AppConfig>(File.ReadAllText(AppPaths.ConfigFile));
                if (cfg?.Library == null) return;
                lock (_mapLock)
                {
                    _idToPath.Clear();
                    foreach (var it in cfg.Library)
                    {
                        if (!string.IsNullOrEmpty(it.Id) && !string.IsNullOrEmpty(it.FilePath))
                            _idToPath[it.Id] = it.FilePath;
                    }
                }
            }
            catch { }
        }

        public void UpdateLibraryMapFromJson(string jsonPayload)
        {
            if (string.IsNullOrWhiteSpace(jsonPayload)) { RefreshLibraryMapFromDisk(); return; }
            try
            {
                var obj = JsonUtil.Deserialize<Dictionary<string, object>>(jsonPayload);
                if (obj.ContainsKey("config")) RefreshLibraryMapFromDisk();
                else if (obj.ContainsKey("library")) RefreshLibraryMapFromDisk();
            }
            catch { RefreshLibraryMapFromDisk(); }
        }

        private void ServeLoop()
        {
            while (_running && _listener != null && _listener.IsListening)
            {
                try
                {
                    var ctx = _listener.GetContext();
                    ThreadPool.QueueUserWorkItem(_ => HandleRequest(ctx));
                }
                catch
                {
                    if (!_running) break;
                }
            }
        }

        private void HandleRequest(HttpListenerContext ctx)
        {
            try
            {
                var req = ctx.Request;
                var resp = ctx.Response;
                resp.Headers["Access-Control-Allow-Origin"] = "*";
                resp.Headers["Accept-Ranges"] = "bytes";

                if (req.HttpMethod == "OPTIONS")
                {
                    resp.StatusCode = 204;
                    resp.Close();
                    return;
                }

                string id = req.QueryString["id"] ?? "";
                string filePath = null;
                lock (_mapLock) _idToPath.TryGetValue(id, out filePath);
                if (string.IsNullOrEmpty(filePath))
                {
                    RefreshLibraryMapFromDisk();
                    lock (_mapLock) _idToPath.TryGetValue(id, out filePath);
                }

                if (string.IsNullOrEmpty(filePath) || !File.Exists(filePath))
                {
                    resp.StatusCode = 404;
                    resp.Close();
                    return;
                }

                resp.ContentType = GetMimeType(Path.GetExtension(filePath));
                var fi = new FileInfo(filePath);
                long totalLen = fi.Length;
                long start = 0;
                long end = totalLen - 1;
                bool isRange = false;

                string rangeHdr = req.Headers["Range"];
                if (!string.IsNullOrEmpty(rangeHdr) && rangeHdr.StartsWith("bytes=", StringComparison.OrdinalIgnoreCase))
                {
                    string[] parts = rangeHdr.Substring(6).Split('-');
                    if (parts.Length >= 1 && long.TryParse(parts[0], out long s)) start = Math.Max(0, s);
                    if (parts.Length >= 2 && long.TryParse(parts[1], out long e) && e < totalLen) end = e;
                    if (start > end || start >= totalLen)
                    {
                        resp.StatusCode = 416;
                        resp.Headers["Content-Range"] = $"bytes */{totalLen}";
                        resp.Close();
                        return;
                    }
                    // Cap single chunk to 2 MB so hover previews start instantaneously with minimal RAM
                    if (end - start + 1 > 2 * 1024 * 1024)
                        end = Math.Min(totalLen - 1, start + 2 * 1024 * 1024 - 1);
                    isRange = true;
                }

                long toSend = end - start + 1;
                resp.StatusCode = isRange ? 206 : 200;
                if (isRange) resp.Headers["Content-Range"] = $"bytes {start}-{end}/{totalLen}";
                resp.ContentLength64 = toSend;

                using (var fs = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                {
                    fs.Seek(start, SeekOrigin.Begin);
                    byte[] buf = new byte[65536];
                    long remaining = toSend;
                    while (remaining > 0 && _running)
                    {
                        int read = fs.Read(buf, 0, (int)Math.Min(buf.Length, remaining));
                        if (read <= 0) break;
                        resp.OutputStream.Write(buf, 0, read);
                        remaining -= read;
                    }
                }
                resp.OutputStream.Close();
            }
            catch
            {
                try { ctx.Response.Abort(); } catch { }
            }
        }

        private static string GetMimeType(string ext)
        {
            switch ((ext ?? "").ToLowerInvariant())
            {
                case ".mp4": case ".m4v": return "video/mp4";
                case ".webm": return "video/webm";
                case ".mkv": return "video/x-matroska";
                case ".mov": return "video/quicktime";
                case ".wmv": return "video/x-ms-wmv";
                case ".avi": return "video/x-msvideo";
                case ".gif": return "image/gif";
                case ".webp": return "image/webp";
                case ".png": return "image/png";
                case ".jpg": case ".jpeg": return "image/jpeg";
                default: return "application/octet-stream";
            }
        }

        public void Dispose()
        {
            _running = false;
            try { _listener?.Stop(); _listener?.Close(); } catch { }
            _listener = null;
        }
    }

    internal static class StudioProgram
    {
        [DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

        [DllImport("user32.dll")]
        private static extern bool SetProcessDpiAwarenessContext(IntPtr value);

        [STAThread]
        public static void Main(string[] args)
        {
            try { SetProcessDpiAwarenessContext(new IntPtr(-4)); } catch { }

            bool createdNew;
            using (var mutex = new Mutex(true, AppPaths.StudioMutexName, out createdNew))
            {
                if (!createdNew) return;

                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);

                EnsureEngineRunning();
                using (var mediaServer = new LocalMediaPreviewServer())
                {
                    mediaServer.Start();
                    Application.Run(new StudioForm(mediaServer));
                }
            }
        }

        private static void EnsureEngineRunning()
        {
            if (SendIpc("ping", "", 350).Ok) return;

            try
            {
                string dir = Path.GetDirectoryName(Application.ExecutablePath);
                string engineExe = Path.Combine(dir, "AuraWallEngine.exe");
                if (File.Exists(engineExe))
                {
                    Process.Start(new ProcessStartInfo(engineExe) { UseShellExecute = false });
                    for (int i = 0; i < 20; i++)
                    {
                        Thread.Sleep(150);
                        if (SendIpc("ping", "", 300).Ok) break;
                    }
                }
            }
            catch { }
        }

        public static IpcResponse SendIpc(string command, string payload = "", int timeoutMs = 4000)
        {
            try
            {
                using (var client = new NamedPipeClientStream(".", AppPaths.PipeName, PipeDirection.InOut))
                {
                    client.Connect(timeoutMs);
                    using (var sw = new StreamWriter(client, new UTF8Encoding(false), 8192, true))
                    using (var sr = new StreamReader(client, Encoding.UTF8, false, 8192, true))
                    {
                        sw.WriteLine(JsonUtil.Serialize(new IpcRequest { Command = command, Payload = payload ?? "" }));
                        sw.Flush();
                        string line = sr.ReadLine();
                        if (string.IsNullOrWhiteSpace(line))
                            return new IpcResponse { Ok = false, Error = "Empty IPC reply" };
                        return JsonUtil.Deserialize<IpcResponse>(line);
                    }
                }
            }
            catch (Exception ex)
            {
                return new IpcResponse { Ok = false, Error = ex.Message };
            }
        }

        private sealed class StudioForm : Form
        {
            private readonly WebView2 _webView;
            private readonly string _uiDir;
            private readonly LocalMediaPreviewServer _mediaServer;

            public StudioForm(LocalMediaPreviewServer mediaServer)
            {
                _mediaServer = mediaServer;
                Text = "AuraWall Studio — Next-Gen Live Wallpaper Engine";
                Width = 1280;
                Height = 820;
                MinimumSize = new Size(980, 660);
                StartPosition = FormStartPosition.CenterScreen;
                BackColor = Color.FromArgb(10, 14, 24);
                AllowDrop = true;
                Icon = CreateStudioIcon();

                string exeDir = Path.GetDirectoryName(Application.ExecutablePath);
                _uiDir = Path.Combine(exeDir, "ui");
                if (!Directory.Exists(_uiDir))
                    _uiDir = Path.GetFullPath(Path.Combine(exeDir, "..", "ui"));

                _webView = new WebView2
                {
                    Dock = DockStyle.Fill,
                    DefaultBackgroundColor = Color.FromArgb(10, 14, 24)
                };
                Controls.Add(_webView);

                Load += OnFormLoad;
                DragEnter += OnDragEnter;
                DragDrop += OnDragDrop;
            }

            protected override void OnHandleCreated(EventArgs e)
            {
                base.OnHandleCreated(e);
                ApplyWindowTheme(true);
            }

            private void ApplyWindowTheme(bool isDark)
            {
                try
                {
                    int dark = isDark ? 1 : 0;
                    DwmSetWindowAttribute(Handle, 20 /* DWMWA_USE_IMMERSIVE_DARK_MODE */, ref dark, sizeof(int));
                    int bgColor = isDark ? 0x00180E0A : 0x00FBF5F2;
                    DwmSetWindowAttribute(Handle, 35 /* DWMWA_CAPTION_COLOR */, ref bgColor, sizeof(int));
                    BackColor = isDark ? Color.FromArgb(10, 14, 24) : Color.FromArgb(242, 245, 251);
                }
                catch { }
            }

            private async void OnFormLoad(object sender, EventArgs e)
            {
                try
                {
                    string userData = Path.Combine(AppPaths.DataDir, "StudioWebView2");
                    var env = await CoreWebView2Environment.CreateAsync(null, userData);
                    await _webView.EnsureCoreWebView2Async(env);

                    var core = _webView.CoreWebView2;
                    core.Settings.AreDefaultContextMenusEnabled = false;
                    core.Settings.IsStatusBarEnabled = false;
                    core.Settings.AreDevToolsEnabled = true;

                    core.SetVirtualHostNameToFolderMapping("app.aurawall.local", _uiDir, CoreWebView2HostResourceAccessKind.Allow);
                    core.SetVirtualHostNameToFolderMapping("cache.aurawall.local", Path.Combine(AppPaths.DataDir, "cache"), CoreWebView2HostResourceAccessKind.Allow);

                    core.WebMessageReceived += OnWebMessageReceived;
                    string mediaQuery = string.IsNullOrEmpty(_mediaServer?.BaseUrl) ? "" : ("?mediaBase=" + Uri.EscapeDataString(_mediaServer.BaseUrl));
                    core.Navigate("https://app.aurawall.local/index.html" + mediaQuery);
                }
                catch (Exception ex)
                {
                    MessageBox.Show("Failed to initialize AuraWall Studio UI:\n" + ex.Message, "AuraWall Studio", MessageBoxButtons.OK, MessageBoxIcon.Error);
                }
            }

            private async void OnWebMessageReceived(object sender, CoreWebView2WebMessageReceivedEventArgs e)
            {
                string raw = e.WebMessageAsJson;
                try
                {
                    var msg = JsonUtil.Deserialize<Dictionary<string, object>>(raw);
                    string reqId = msg.ContainsKey("reqId") ? Convert.ToString(msg["reqId"]) : "";
                    string action = msg.ContainsKey("action") ? Convert.ToString(msg["action"]) : "";
                    string payload = msg.ContainsKey("payload") ? Convert.ToString(msg["payload"]) : "";

                    if (action == "pick_files")
                    {
                        var picked = PickWallpaperFiles();
                        if (picked.Count > 0)
                        {
                            var ipcResp = await Task.Run(() => SendIpc("import_files", JsonUtil.Serialize(picked), 15000));
                            _mediaServer?.RefreshLibraryMapFromDisk();
                            ReplyToWeb(reqId, ipcResp);
                        }
                        else
                        {
                            ReplyToWeb(reqId, new IpcResponse { Ok = true, Data = "{\"cancelled\":true}" });
                        }
                        return;
                    }

                    if (action == "set_window_theme")
                    {
                        bool isDark = !string.Equals(payload, "light", StringComparison.OrdinalIgnoreCase);
                        BeginInvoke(new Action(() => ApplyWindowTheme(isDark)));
                        ReplyToWeb(reqId, new IpcResponse { Ok = true });
                        return;
                    }

                    if (action == "open_cache_folder")
                    {
                        Process.Start(new ProcessStartInfo(AppPaths.DataDir) { UseShellExecute = true });
                        ReplyToWeb(reqId, new IpcResponse { Ok = true });
                        return;
                    }

                    if (action == "quit_all")
                    {
                        await Task.Run(() => SendIpc("shutdown", "", 1500));
                        Close();
                        return;
                    }

                    int timeout = (action == "upscale_image" || action == "scan_workshop" || action == "import_files") ? 30000 : 4000;
                    var resp = await Task.Run(() =>
                    {
                        var r = SendIpc(action, payload, timeout);
                        if (!r.Ok && action == "get_state")
                        {
                            EnsureEngineRunning();
                            r = SendIpc(action, payload, timeout);
                        }
                        return r;
                    });
                    if (resp.Ok && (action == "get_state" || action == "scan_workshop" || action == "import_files"))
                        _mediaServer?.UpdateLibraryMapFromJson(resp.Data);
                    ReplyToWeb(reqId, resp);
                }
                catch (Exception ex)
                {
                    ReplyToWeb("", new IpcResponse { Ok = false, Error = ex.Message });
                }
            }

            private void ReplyToWeb(string reqId, IpcResponse resp)
            {
                if (IsDisposed || _webView?.CoreWebView2 == null) return;
                string json = JsonUtil.Serialize(new Dictionary<string, object>
                {
                    { "reqId", reqId },
                    { "ok", resp.Ok },
                    { "error", resp.Error ?? "" },
                    { "data", resp.Data ?? "" }
                });
                BeginInvoke(new Action(() =>
                {
                    try { _webView.CoreWebView2.PostWebMessageAsJson(json); } catch { }
                }));
            }

            private List<string> PickWallpaperFiles()
            {
                var list = new List<string>();
                using (var dlg = new OpenFileDialog())
                {
                    dlg.Title = "Chọn Video, Ảnh hoặc GIF cho AuraWall";
                    dlg.Multiselect = true;
                    dlg.Filter = "Tất cả hình nền (*.mp4;*.mkv;*.webm;*.mov;*.wmv;*.avi;*.gif;*.jpg;*.jpeg;*.png;*.bmp;*.webp)|*.mp4;*.mkv;*.webm;*.mov;*.wmv;*.avi;*.gif;*.jpg;*.jpeg;*.png;*.bmp;*.webp|Video (*.mp4;*.mkv;*.webm;*.mov;*.wmv;*.avi)|*.mp4;*.mkv;*.webm;*.mov;*.wmv;*.avi|Ảnh & GIF (*.jpg;*.jpeg;*.png;*.bmp;*.webp;*.gif)|*.jpg;*.jpeg;*.png;*.bmp;*.webp;*.gif";
                    if (dlg.ShowDialog(this) == DialogResult.OK)
                    {
                        list.AddRange(dlg.FileNames);
                    }
                }
                return list;
            }

            private void OnDragEnter(object sender, DragEventArgs e)
            {
                if (e.Data.GetDataPresent(DataFormats.FileDrop)) e.Effect = DragDropEffects.Copy;
            }

            private async void OnDragDrop(object sender, DragEventArgs e)
            {
                if (!e.Data.GetDataPresent(DataFormats.FileDrop)) return;
                string[] files = e.Data.GetData(DataFormats.FileDrop) as string[];
                if (files == null || files.Length == 0) return;

                var list = new List<string>(files);
                var resp = await Task.Run(() => SendIpc("import_files", JsonUtil.Serialize(list), 20000));
                if (resp.Ok)
                {
                    _mediaServer?.RefreshLibraryMapFromDisk();
                    ReplyToWeb("__push_library_refresh", resp);
                }
            }

            private static Icon CreateStudioIcon()
            {
                using (var bmp = new Bitmap(64, 64, PixelFormat.Format32bppArgb))
                using (var g = Graphics.FromImage(bmp))
                {
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    using (var bg = new LinearGradientBrush(new Rectangle(0, 0, 64, 64), Color.FromArgb(14, 24, 48), Color.FromArgb(38, 16, 68), 45f))
                        g.FillRectangle(bg, 4, 4, 56, 56);
                    using (var pen = new Pen(Color.FromArgb(65, 220, 255), 5.5f) { StartCap = LineCap.Round, EndCap = LineCap.Round })
                    {
                        g.DrawLines(pen, new[] { new PointF(16, 46), new PointF(32, 16), new PointF(48, 46) });
                        g.DrawLine(pen, new PointF(23, 36), new PointF(41, 36));
                    }
                    return Icon.FromHandle(bmp.GetHicon());
                }
            }
        }
    }
}
