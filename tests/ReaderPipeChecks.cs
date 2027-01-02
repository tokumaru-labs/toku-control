using System;
using System.IO;
using System.IO.Pipes;
using System.Security.Principal;
using System.Threading;

namespace TokuControl;

// Real net48 pipes with a private test name. Neither a Windows service nor the
// hardware/event providers are started.
internal static class ReaderPipeChecks
{
    internal static void Run(PipeSecurity acl)
    {
        var name = "GCM90.Idle.Test." + Guid.NewGuid().ToString("N");
        NamedPipeServerStream Server() => new(name, PipeDirection.Out, 1,
            PipeTransmissionMode.Byte, PipeOptions.Asynchronous, 0, 256, acl);
        NamedPipeClientStream Client() => new(".", name, PipeDirection.In,
            PipeOptions.Asynchronous, TokenImpersonationLevel.Anonymous);

        // OnStop cancels the lifetime token after Serve has closed its pipe.
        // The legacy timeout left a pending CancelIoEx on that closed handle.
        for (int pass = 0; pass < 2; pass++)
        {
            using var stop = new CancellationTokenSource();
            using (var server = Server())
            {
                using (var client = Client())
                {
                    client.Connect(2000);
                    if (!ReaderPipe.Accept(server, 2000, stop.Token) ||
                        !ReaderPipe.Send(server, new byte[] { 42 }, 2000, stop.Token) ||
                        client.ReadByte() != 42) throw new IOException("Transfer after restart");
                    server.Disconnect();
                }
                if (ReaderPipe.Accept(server, 100, stop.Token)) throw new IOException("Idle client");
            }
            stop.Cancel();
        }

        using (var stop = new CancellationTokenSource())
        using (var server = Server())
        {
            stop.CancelAfter(100);
            if (ReaderPipe.Accept(server, 6000, stop.Token) || !stop.IsCancellationRequested)
                throw new IOException("External stop during accept");
        }
        using (var stop = new CancellationTokenSource())
        {
            using (var server = Server())
            using (var client = Client())
            {
                client.Connect(2000);
                if (!ReaderPipe.Accept(server, 2000, stop.Token) ||
                    ReaderPipe.Send(server, new byte[1024 * 1024], 150, stop.Token))
                    throw new IOException("Stalled client write");
            }
            stop.Cancel();
        }
    }
}
