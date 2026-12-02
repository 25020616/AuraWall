using System;
using System.IO;
using System.IO.Pipes;
using System.Text;
using System.Threading;
using AuraWall.Shared;

namespace AuraWall.Engine
{
    internal sealed class IpcServer : IDisposable
    {
        private readonly Func<IpcRequest, IpcResponse> _handler;
        private Thread _thread;
        private volatile bool _running;

        public IpcServer(Func<IpcRequest, IpcResponse> handler)
        {
            _handler = handler;
        }

        public void Start()
        {
            if (_running) return;
            _running = true;
            _thread = new Thread(ListenLoop) { IsBackground = true, Name = "AuraWall-IPC" };
            _thread.Start();
        }

        private void ListenLoop()
        {
            while (_running)
            {
                try
                {
                    using (var server = new NamedPipeServerStream(
                        AppPaths.PipeName, PipeDirection.InOut, 4,
                        PipeTransmissionMode.Byte, PipeOptions.Asynchronous))
                    {
                        var ar = server.BeginWaitForConnection(null, null);
                        while (_running && !ar.IsCompleted)
                        {
                            ar.AsyncWaitHandle.WaitOne(150);
                        }
                        if (!_running) break;
                        server.EndWaitForConnection(ar);

                        using (var reader = new StreamReader(server, Encoding.UTF8, false, 8192, true))
                        using (var writer = new StreamWriter(server, new UTF8Encoding(false), 8192, true))
                        {
                            string line = reader.ReadLine();
                            if (!string.IsNullOrWhiteSpace(line))
                            {
                                IpcResponse resp;
                                try
                                {
                                    var req = JsonUtil.Deserialize<IpcRequest>(line);
                                    resp = _handler(req);
                                }
                                catch (Exception ex)
                                {
                                    resp = new IpcResponse { Ok = false, Error = ex.Message };
                                }
                                writer.WriteLine(JsonUtil.Serialize(resp));
                                writer.Flush();
                            }
                        }
                    }
                }
                catch
                {
                    Thread.Sleep(100);
                }
            }
        }

        public void Stop()
        {
            _running = false;
            try { _thread?.Join(400); } catch { }
        }

        public void Dispose() => Stop();
    }
}
