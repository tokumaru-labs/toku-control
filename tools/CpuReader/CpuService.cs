using Microsoft.Win32;
using System;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Security.AccessControl;
using System.Security.Principal;
using System.ServiceProcess;
using System.Threading;
using System.Threading.Tasks;

namespace TokuControl.CpuReader;

// Demand-start service. The high-level CPU provider is used only in a
// protected service directory and only after an authorized reader connects.
internal sealed class CpuService : ServiceBase
{
    readonly CancellationTokenSource shutdown = new();
    Task worker;
    CpuService() { AutoLog = false; ServiceName = CpuTemperatureProtocol.Service; CanShutdown = true; }

    static int Main(string[] args)
    {
        if (Environment.UserInteractive || args.Length != 0 || !Environment.Is64BitProcess) return 2;
        using var identity = WindowsIdentity.GetCurrent();
        if (!identity.IsSystem) return 3;
        using var service = new CpuService();
        Run(service);
        return 0;
    }

    protected override void OnStart(string[] args)
    {
        using var key = Registry.LocalMachine.OpenSubKey(CpuTemperatureProtocol.ClientKey);
        var sid = new SecurityIdentifier((string)key.GetValue("ClientSid"));
        worker = Task.Run(() => Serve(sid, shutdown.Token));
        worker.ContinueWith(t =>
        {
            if (t.IsFaulted) { _ = t.Exception; ExitCode = 1; }
            if (!shutdown.IsCancellationRequested) Stop();
        }, TaskScheduler.Default);
    }

    protected override void OnStop()
    {
        shutdown.Cancel();
        try { worker?.Wait(5000); }
        catch (AggregateException) { }
    }
    protected override void OnShutdown() => OnStop();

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
        using var pipe = new NamedPipeServerStream(CpuTemperatureProtocol.Pipe, PipeDirection.Out, 1, PipeTransmissionMode.Byte,
            PipeOptions.Asynchronous, 0, 256, CreateAcl(client));
        CpuProbe probe = null;
        byte[] frame = null;
        var timer = new Stopwatch();
        try
        {
            while (!token.IsCancellationRequested)
            {
                if (!ReaderPipe.Accept(pipe, CpuTemperatureProtocol.IdleMilliseconds, token)) return;
                try
                {
                    if (frame == null || timer.ElapsedMilliseconds >= 2000)
                    {
                        int reading;
                        try { probe ??= new CpuProbe(); reading = probe.ReadMilliCelsius(); }
                        catch (Exception) { reading = 0; }
                        frame = CpuTemperatureProtocol.Pack(reading);
                        timer.Restart();
                    }
                    if (!ReaderPipe.Send(pipe, frame, 2000, token)) return;
                    if (!Task.Run(() => pipe.WaitForPipeDrain()).Wait(2000, token)) return;
                }
                catch (IOException) { return; }
                catch (AggregateException) { return; }
                finally { if (pipe.IsConnected) pipe.Disconnect(); }
            }
        }
        finally { probe?.Dispose(); }
    }
}
