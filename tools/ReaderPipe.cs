using System;
using System.IO.Pipes;
using System.Threading;
using System.Threading.Tasks;

namespace TokuControl;

internal static class ReaderPipe
{
    internal static bool Accept(NamedPipeServerStream pipe, int milliseconds, CancellationToken stop) =>
        Run(pipe.WaitForConnectionAsync, milliseconds, stop);

    internal static bool Send(NamedPipeServerStream pipe, byte[] frame, int milliseconds, CancellationToken stop) =>
        Run(token => pipe.WriteAsync(frame, 0, frame.Length, token), milliseconds, stop);

    // On .NET Framework a timed-out Task.Wait leaves the overlapped I/O pending.
    // Never register it on the service lifetime token: OnStop can run *after*
    // the server handle is disposed. Cancel and drain while the pipe is open.
    static bool Run(Func<CancellationToken, Task> start, int milliseconds, CancellationToken stop)
    {
        if (stop.IsCancellationRequested) return false;
        using var io = new CancellationTokenSource();
        var task = start(io.Token);
        try
        {
            if (task.Wait(milliseconds, stop)) return true;
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested) { }
        io.Cancel();
        try { task.Wait(500); }
        catch (AggregateException) { /* Closing the pipe on timeout or shutdown. */ }
        return false;
    }
}
