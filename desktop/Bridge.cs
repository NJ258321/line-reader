using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Pipes;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Threading;

namespace LineReader
{
    public static class LocalIdentity
    {
        public static string Suffix { get { return WindowsIdentity.GetCurrent().User.Value.Replace('-', '_'); } }
        public static string PipeName { get { return "LineReader_" + Suffix; } }
        public static string MutexName { get { return "Local\\LineReader_" + Suffix; } }
    }

    public sealed class PipePeer : IDisposable
    {
        readonly Stream stream;
        readonly object writeLock = new object();
        public PipePeer(Stream value) { stream = value; }
        public bool Send(object value)
        {
            try { lock (writeLock) FrameIO.Write(stream, Json.Serialize(value)); return true; }
            catch (IOException) { return false; }
            catch (ObjectDisposedException) { return false; }
        }
        public void Dispose() { stream.Dispose(); }
    }

    public sealed class PipeServer : IDisposable
    {
        public Action<PipePeer, Dictionary<string, object>> Message;
        public Action<PipePeer> Disconnected;
        readonly List<PipePeer> peers = new List<PipePeer>();
        volatile bool running = true;
        NamedPipeServerStream listener;

        public void Start()
        {
            var thread = new Thread(Accept) { IsBackground = true, Name = "LineReader pipe listener" };
            thread.Start();
        }
        void Accept()
        {
            var user = WindowsIdentity.GetCurrent().User;
            var security = new PipeSecurity();
            security.SetAccessRuleProtection(true, false);
            security.AddAccessRule(new PipeAccessRule(user, PipeAccessRights.FullControl, AccessControlType.Allow));
            while (running) {
                try {
                    var pipe = new NamedPipeServerStream(LocalIdentity.PipeName, PipeDirection.InOut, 5, PipeTransmissionMode.Byte, PipeOptions.Asynchronous, 4096, 4096, security);
                    listener = pipe;
                    pipe.WaitForConnection();
                    if (!running) { pipe.Dispose(); break; }
                    var peer = new PipePeer(pipe);
                    lock (peers) peers.Add(peer);
                    ThreadPool.QueueUserWorkItem(delegate { ReadPeer(peer, pipe); });
                } catch (IOException) { if (running) Thread.Sleep(400); }
                catch (ObjectDisposedException) { break; }
            }
        }
        void ReadPeer(PipePeer peer, Stream stream)
        {
            try {
                string frame;
                while (running && (frame = FrameIO.Read(stream)) != null) {
                    Dictionary<string, object> message = null;
                    try { message = Json.Parse(frame); if (message == null) throw new InvalidDataException("消息为空。"); if (Message != null) Message(peer, message); }
                    catch (Exception ex) { peer.Send(new { type = "ack", ok = false, requestId = message == null ? "" : Json.String(message, "requestId"), message = ex.Message }); }
                }
            } catch (IOException) { }
            catch (InvalidDataException) { }
            catch (ObjectDisposedException) { }
            catch (System.Text.DecoderFallbackException) { }
            finally {
                lock (peers) peers.Remove(peer);
                peer.Dispose();
                if (running && Disconnected != null) Disconnected(peer);
            }
        }
        public void Dispose()
        {
            running = false;
            if (listener != null) listener.Dispose();
            lock (peers) foreach (var peer in peers) peer.Dispose();
        }
    }
}
