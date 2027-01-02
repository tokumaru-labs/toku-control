using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Security.Principal;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;

namespace TokuControl;

// No automatic elevation. Only the explicit setup/removal button can request UAC.
// A service may supply just a fixed, local snapshot. It accepts no client data.
internal static class LocalReaderTransport
{
    internal enum Endpoint { Globe, Cpu }
    internal enum Installation { Missing, Ready, OtherUser, Unknown }
    static string Sid
    {
        get { using var identity = WindowsIdentity.GetCurrent(); return identity.User!.Value; }
    }
    internal static Installation Inspect(Endpoint endpoint)
    {
        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(endpoint == Endpoint.Cpu ? CpuTemperatureProtocol.ClientKey : GlobeAudit.ClientKey);
            return key?.GetValue("ClientSid") is string sid
                ? sid == Sid ? Installation.Ready : Installation.OtherUser
                : Installation.Missing;
        }
        catch (Exception e) when (e is System.Security.SecurityException or UnauthorizedAccessException or IOException)
        { return Installation.Unknown; }
    }

    internal static bool MatchesBuild(Endpoint endpoint, Stream binary)
    {
        using var stream = typeof(LocalReaderTransport).Assembly.GetManifestResourceStream(endpoint == Endpoint.Cpu ? "GCM90CpuSetup.sha256" : "GCM90GlobeReader.sha256");
        if (stream == null) return false;
        using var source = new StreamReader(stream);
        return Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(binary)) == source.ReadToEnd().Trim();
    }

    internal static async Task<int> SetupAsync(Endpoint endpoint, bool remove, bool updateCpu = false)
    {
        if (updateCpu && (remove || endpoint != Endpoint.Cpu)) return 2;
        string path = Path.Combine(AppContext.BaseDirectory, endpoint == Endpoint.Cpu ? "GCM90CpuSetup.exe" : "GCM90GlobeReader.exe");
        try
        {
            // Each setup program references only the Windows framework.
            using var guard = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            if (!MatchesBuild(endpoint, guard) || File.Exists(path + ".config") || (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0) return 6;
            var start = new ProcessStartInfo(path)
            {
                UseShellExecute = true, Verb = "runas", WorkingDirectory = Environment.SystemDirectory
            };
            start.ArgumentList.Add(updateCpu ? "--update" : remove ? "--remove" : "--install");
            start.ArgumentList.Add(Sid);
            using var helper = Process.Start(start);
            if (helper == null) return 1;
            await helper.WaitForExitAsync();
            return helper.ExitCode;
        }
        catch (Win32Exception e) when (e.NativeErrorCode == 1223) { return 5; }
        catch (Exception e) when (e is Win32Exception or IOException or UnauthorizedAccessException or InvalidOperationException or System.Security.SecurityException)
        { return 6; }
    }

    internal static async Task<T> ReadAsync<T>(Endpoint endpoint, Func<Stream, CancellationToken, Task<T>> receive, CancellationToken cancellation)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        timeout.CancelAfter(TimeSpan.FromSeconds(endpoint == Endpoint.Cpu ? 7 : 22));
        var token = timeout.Token;
        using var manager = OpenSCManager(null, null, 1); // SC_MANAGER_CONNECT
        if (manager.IsInvalid) throw new Win32Exception();
        using var service = OpenService(manager, endpoint == Endpoint.Cpu ? CpuTemperatureProtocol.Service : GlobeAudit.Service, 0x14); // QUERY_STATUS | START
        if (service.IsInvalid) throw new Win32Exception();

        bool started = false;
        while (true)
        {
            token.ThrowIfCancellationRequested();
            var status = Query(service);
            if (status.State == 4) break; // SERVICE_RUNNING
            if (status.State == 1)
            {
                if (started) throw new IOException("Reader stopped during startup");
                if (!StartService(service, 0, IntPtr.Zero) && Marshal.GetLastWin32Error() != 1056) throw new Win32Exception();
                started = true;
            }
            await Task.Delay(120, token);
        }

        using var pipe = new NamedPipeClientStream(".", endpoint == Endpoint.Cpu ? CpuTemperatureProtocol.Pipe : GlobeAudit.Pipe, PipeDirection.In, PipeOptions.Asynchronous,
            TokenImpersonationLevel.Anonymous);
        await pipe.ConnectAsync(4500, token);
        if (!GetNamedPipeServerProcessId(pipe.SafePipeHandle, out uint pid) || pid == 0 || Query(service).ProcessId != pid)
            throw new IOException("Unexpected reader process");
        return await receive(pipe, token);
    }

    [StructLayout(LayoutKind.Sequential)]
    struct ServiceStatus
    {
        public uint Type, State, Controls, Error, SpecificError, Checkpoint, WaitHint, ProcessId, Flags;
    }
    static ServiceStatus Query(ServiceHandle service)
    {
        if (!QueryServiceStatusEx(service, 0, out var status, Marshal.SizeOf<ServiceStatus>(), out _))
            throw new Win32Exception();
        return status;
    }
    sealed class ServiceHandle : SafeHandleZeroOrMinusOneIsInvalid
    {
        public ServiceHandle() : base(true) { }
        protected override bool ReleaseHandle() => CloseServiceHandle(handle);
    }
    [DllImport("advapi32.dll", CharSet=CharSet.Unicode, SetLastError=true)]
    static extern ServiceHandle OpenSCManager(string? machine, string? database, uint access);
    [DllImport("advapi32.dll", CharSet=CharSet.Unicode, SetLastError=true)]
    static extern ServiceHandle OpenService(ServiceHandle manager, string name, uint access);
    [DllImport("advapi32.dll", CharSet=CharSet.Unicode, SetLastError=true)]
    static extern bool StartService(ServiceHandle service, int count, IntPtr args);
    [DllImport("advapi32.dll", SetLastError=true)]
    static extern bool QueryServiceStatusEx(ServiceHandle service, int level, out ServiceStatus status, int size, out int needed);
    [DllImport("advapi32.dll")]
    static extern bool CloseServiceHandle(IntPtr service);
    [DllImport("kernel32.dll", SetLastError=true)]
    static extern bool GetNamedPipeServerProcessId(SafePipeHandle pipe, out uint pid);
}
