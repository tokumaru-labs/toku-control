using Microsoft.Win32;
using System;
using System.IO;
using System.IO.Pipes;
using System.Security.AccessControl;
using System.Security.Principal;
using System.ServiceProcess;
using System.Threading;
using System.Threading.Tasks;

namespace TokuControl.GlobeReader;

// Demand start only. There is no persistent telemetry, client request body,
// impersonation, network listener, command or caller-selected log/query.
internal sealed class ReaderService : ServiceBase
{
    readonly CancellationTokenSource shutdown = new();
    ReaderService() { AutoLog = false; ServiceName = GlobeAudit.Service; }

    static int Main(string[] args)
    {
        if (args.Length != 0) return ReaderSetup.Run(args);
        if (Environment.UserInteractive) return 2;
        Run(new ReaderService());
        return 0;
    }

    protected override void OnStart(string[] args)
    {
        using var key = Registry.LocalMachine.OpenSubKey(GlobeAudit.ClientKey);
        var sid = new SecurityIdentifier((string)key.GetValue("ClientSid"));
        Task.Run(() =>
        {
            try { Serve(sid, shutdown.Token); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or OperationCanceledException or AggregateException)
            { ExitCode = 1; }
            finally { if (!shutdown.IsCancellationRequested) Stop(); }
        });
    }

    protected override void OnStop() => shutdown.Cancel();

    internal static PipeSecurity CreateAcl(SecurityIdentifier client)
    {
        var acl = new PipeSecurity();
        acl.SetAccessRuleProtection(true, false);
        acl.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.NetworkSid, null),
            PipeAccessRights.FullControl, AccessControlType.Deny));
        acl.AddAccessRule(new PipeAccessRule(client, PipeAccessRights.Read | PipeAccessRights.Synchronize, AccessControlType.Allow));
        return acl;
    }

    static void Serve(SecurityIdentifier client, CancellationToken token)
    {
        // Reuse the endpoint briefly for repeated clicks, then leave no process running.
        var acl = CreateAcl(client);
        using var pipe = new NamedPipeServerStream(GlobeAudit.Pipe, PipeDirection.Out, 1, PipeTransmissionMode.Byte,
            PipeOptions.Asynchronous, 0, 65536, acl);
        while (!token.IsCancellationRequested)
        {
            if (!ReaderPipe.Accept(pipe, 8000, token)) return;
            var payload = GlobeAudit.Pack(GlobeAudit.Read(token));
            var frame = new byte[payload.Length + sizeof(int)];
            Buffer.BlockCopy(BitConverter.GetBytes(payload.Length), 0, frame, 0, sizeof(int));
            Buffer.BlockCopy(payload, 0, frame, sizeof(int), payload.Length);
            if (!ReaderPipe.Send(pipe, frame, 4000, token)) return;
            // Closing a pipe before the client drains it may lose buffered bytes.
            // Keep all operations bounded even if an authorized client stalls.
            if (!Task.Run(() => pipe.WaitForPipeDrain()).Wait(4000, token)) return;
            pipe.Disconnect();
        }
    }
}
