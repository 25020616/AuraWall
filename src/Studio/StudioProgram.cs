using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.IO.Pipes;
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
    // Fixed-length window over a FileStream for zero-copy HTTPS 206 Partial Content Range streaming inside WebView2.
    internal sealed class RangeFileStream : Stream
    {
        private readonly FileStream _inner;
        private readonly long _start;
        private readonly long _length;
        private long _pos;

        public RangeFileStream(string path, long start, long length)
        {
            _inner = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 65536);
            _start = start;
            _length = length;
            _inner.Seek(start, SeekOrigin.Begin);
        }

        public override bool CanRead => true;
        public override bool CanSeek => true;
        public override bool CanWrite => false;
        public override long Length => _length;
        public override long Position
        {
            get => _pos;
            set => Seek(value, SeekOrigin.Begin);
        }

        public override int Read(byte[] buffer, int offset, int count)
        {
            long rem = _length - _pos;
            if (rem <= 0) return 0;
            int toRead = (int)Math.Min(count, rem);
            int read = _inner.Read(buffer, offset, toRead);
            _pos += read;
            return read;
        }

        public override long Seek(long offset, SeekOrigin origin)
        {
            long next = origin == SeekOrigin.Begin ? offset
                : origin == SeekOrigin.Current ? _pos + offset
                : _length + offset;
            if (next < 0) next = 0;
            if (next > _length) next = _length;
            _pos = next;
            _inner.Seek(_start + _pos, SeekOrigin.Begin);
            return _pos;
        }

        public override void Flush() { }
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        protected override void Dispose(bool disposing)
        {
            if (disposing) _inner.Dispose();
            base.Dispose(disposing);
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
                Application.Run(new StudioForm());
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
            private readonly object _mediaLock = new object();
            private readonly Dictionary<string, string> _mediaById = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

            public StudioForm()
            {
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

                RefreshMediaMapFromDisk();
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
                    DwmSetWindowAttribute(Handle, 20, ref dark, sizeof(int));
                    int bgColor = isDark ? 0x00180E0A : 0x00FBF5F2;
                    DwmSetWindowAttribute(Handle, 35, ref bgColor, sizeof(int));
                    BackColor = isDark ? Color.FromArgb(10, 14, 24) : Color.FromArgb(242, 245, 251);
                }
                catch { }
            }

            private void RefreshMediaMapFromDisk()
            {
                try
                {
                    if (!File.Exists(AppPaths.ConfigFile)) return;
                    var cfg = JsonUtil.Deserialize<AppConfig>(File.ReadAllText(AppPaths.ConfigFile));
                    if (cfg?.Library == null) return;
                    lock (_mediaLock)
                    {
                        _mediaById.Clear();
                        foreach (var it in cfg.Library)
                        {
                            if (!string.IsNullOrEmpty(it.Id) && !string.IsNullOrEmpty(it.FilePath))
                                _mediaById[it.Id] = it.FilePath;
                        }
                    }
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

                    // Native HTTPS virtual media handler (zero Mixed Content, zero open TCP ports, full 206 byte-Range video streaming!)
                    core.AddWebResourceRequestedFilter("https://media.aurawall.local/*", CoreWebView2WebResourceContext.All);
                    core.WebResourceRequested += OnMediaResourceRequested;

                    core.WebMessageReceived += OnWebMessageReceived;
                    core.Navigate("https://app.aurawall.local/index.html");
                }
                catch (Exception ex)
                {
                    MessageBox.Show("Failed to initialize AuraWall Studio UI:\n" + ex.Message, "AuraWall Studio", MessageBoxButtons.OK, MessageBoxIcon.Error);
                }
            }

            private void OnMediaResourceRequested(object sender, CoreWebView2WebResourceRequestedEventArgs e)
            {
                try
                {
                    var uri = new Uri(e.Request.Uri);
                    string id = ParseQueryParam(uri.Query, "id");
                    string filePath = null;
                    lock (_mediaLock) _mediaById.TryGetValue(id, out filePath);
                    if (string.IsNullOrEmpty(filePath))
                    {
                        RefreshMediaMapFromDisk();
                        lock (_mediaLock) _mediaById.TryGetValue(id, out filePath);
                    }

                    if (string.IsNullOrEmpty(filePath) || !File.Exists(filePath))
                    {
                        e.Response = _webView.CoreWebView2.Environment.CreateWebResourceResponse(null, 404, "Not Found", "Access-Control-Allow-Origin: *");
                        return;
                    }

                    var fi = new FileInfo(filePath);
                    long totalLen = fi.Length;
                    long start = 0;
                    long end = totalLen - 1;
                    bool isRange = false;

                    string rangeHdr = null;
                    try
                    {
                        if (e.Request.Headers.Contains("Range"))
                            rangeHdr = e.Request.Headers.GetHeader("Range");
                    }
                    catch { }

                    if (!string.IsNullOrEmpty(rangeHdr) && rangeHdr.StartsWith("bytes=", StringComparison.OrdinalIgnoreCase))
                    {
                        string[] parts = rangeHdr.Substring(6).Split('-');
                        if (parts.Length >= 1 && long.TryParse(parts[0], out long s)) start = Math.Max(0, s);
                        if (parts.Length >= 2 && long.TryParse(parts[1], out long en) && en < totalLen) end = en;
                        if (start >= totalLen) start = 0;
                        if (end < start) end = totalLen - 1;
                        // Cap per-request slice to 4 MB so hover preview starts instantaneously with low memory
                        if (end - start + 1 > 4 * 1024 * 1024)
                            end = Math.Min(totalLen - 1, start + 4 * 1024 * 1024 - 1);
                        isRange = true;
                    }

                    long sliceLen = end - start + 1;
                    string mime = GetMimeType(Path.GetExtension(filePath));
                    var headers = new StringBuilder();
                    headers.AppendLine("Content-Type: " + mime);
                    headers.AppendLine("Accept-Ranges: bytes");
                    headers.AppendLine("Access-Control-Allow-Origin: *");
                    headers.AppendLine("Content-Length: " + sliceLen);
                    if (isRange)
                        headers.AppendLine($"Content-Range: bytes {start}-{end}/{totalLen}");

                    var stream = new RangeFileStream(filePath, start, sliceLen);
                    e.Response = _webView.CoreWebView2.Environment.CreateWebResourceResponse(
                        stream, isRange ? 206 : 200, isRange ? "Partial Content" : "OK", headers.ToString());
                }
                catch
                {
                    try { e.Response = _webView.CoreWebView2.Environment.CreateWebResourceResponse(null, 500, "Error", ""); } catch { }
                }
            }

            private static string ParseQueryParam(string query, string name)
            {
                if (string.IsNullOrEmpty(query)) return "";
                string q = query.TrimStart('?');
                foreach (var pair in q.Split('&'))
                {
                    int eq = pair.IndexOf('=');
                    if (eq > 0 && string.Equals(pair.Substring(0, eq), name, StringComparison.OrdinalIgnoreCase))
                        return Uri.UnescapeDataString(pair.Substring(eq + 1));
                }
                return "";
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
                        var picked = PickWallpaperFiles(payload);
                        if (picked.Count > 0)
                        {
                            var ipcResp = await Task.Run(() => SendIpc("import_files", JsonUtil.Serialize(picked), 15000));
                            RefreshMediaMapFromDisk();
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
                        RefreshMediaMapFromDisk();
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

            private List<string> PickWallpaperFiles(string lang)
            {
                bool vi = string.Equals((lang ?? "").Trim(), "vi", StringComparison.OrdinalIgnoreCase);
                var list = new List<string>();
                using (var dlg = new OpenFileDialog())
                {
                    dlg.Title = vi ? "Chọn Video, Ảnh hoặc GIF cho AuraWall" : "Select Video, Image, or GIF for AuraWall";
                    dlg.Multiselect = true;
                    dlg.Filter = vi
                        ? "Tất cả hình nền (*.mp4;*.mkv;*.webm;*.mov;*.wmv;*.avi;*.gif;*.jpg;*.jpeg;*.png;*.bmp;*.webp)|*.mp4;*.mkv;*.webm;*.mov;*.wmv;*.avi;*.gif;*.jpg;*.jpeg;*.png;*.bmp;*.webp|Video (*.mp4;*.mkv;*.webm;*.mov;*.wmv;*.avi)|*.mp4;*.mkv;*.webm;*.mov;*.wmv;*.avi|Ảnh & GIF (*.jpg;*.jpeg;*.png;*.bmp;*.webp;*.gif)|*.jpg;*.jpeg;*.png;*.bmp;*.webp;*.gif"
                        : "All Wallpapers (*.mp4;*.mkv;*.webm;*.mov;*.wmv;*.avi;*.gif;*.jpg;*.jpeg;*.png;*.bmp;*.webp)|*.mp4;*.mkv;*.webm;*.mov;*.wmv;*.avi;*.gif;*.jpg;*.jpeg;*.png;*.bmp;*.webp|Videos (*.mp4;*.mkv;*.webm;*.mov;*.wmv;*.avi)|*.mp4;*.mkv;*.webm;*.mov;*.wmv;*.avi|Images & GIFs (*.jpg;*.jpeg;*.png;*.bmp;*.webp;*.gif)|*.jpg;*.jpeg;*.png;*.bmp;*.webp;*.gif";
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
                    RefreshMediaMapFromDisk();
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
