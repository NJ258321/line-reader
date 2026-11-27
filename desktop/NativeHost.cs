using System;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Threading.Tasks;
using LineReader;

static class NativeHost
{
    static int Main(string[] args)
    {
        if (args.Length == 0 || args[0] != "chrome-extension://" + ExtensionIdentity.Id + "/") return 2;
        try {
            using (var pipe = ConnectDesktop()) {
                var input = Console.OpenStandardInput();
                var output = Console.OpenStandardOutput();
                Task incoming = Task.Factory.StartNew(delegate {
                    string message;
                    while ((message = FrameIO.Read(input)) != null) FrameIO.Write(pipe, message);
                }, TaskCreationOptions.LongRunning);
                Task outgoing = Task.Factory.StartNew(delegate {
                    string message;
                    while ((message = FrameIO.Read(pipe)) != null) FrameIO.Write(output, message);
                }, TaskCreationOptions.LongRunning);
                Task.WaitAny(incoming, outgoing);
                if (incoming.IsFaulted || outgoing.IsFaulted) return 1;
            }
            return 0;
        } catch (Exception ex) {
            try { FrameIO.Write(Console.OpenStandardOutput(), Json.Serialize(new { type = "error", ok = false, message = "本机连接失败：" + ex.Message })); } catch { }
            return 1;
        }
    }
    static NamedPipeClientStream ConnectDesktop()
    {
        var pipe = new NamedPipeClientStream(".", LocalIdentity.PipeName, PipeDirection.InOut, PipeOptions.Asynchronous);
        try { pipe.Connect(700); return pipe; }
        catch (TimeoutException) { pipe.Dispose(); }
        string path = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "LineReader.exe");
        Process.Start(new ProcessStartInfo(path, "--background") { UseShellExecute = false, CreateNoWindow = true, WindowStyle = ProcessWindowStyle.Hidden, WorkingDirectory = AppDomain.CurrentDomain.BaseDirectory });
        pipe = new NamedPipeClientStream(".", LocalIdentity.PipeName, PipeDirection.InOut, PipeOptions.Asynchronous);
        try { pipe.Connect(8000); return pipe; }
        catch { pipe.Dispose(); throw; }
    }
}
