using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32.SafeHandles;

namespace TokuControl.GlobeReader;

// Neither the helper entry point nor the event log collector runs in this test.
internal static class ReaderChecks
{
    static readonly List<string> passed = new();

    static void Check(bool ok, string name)
    {
        if (!ok) throw new InvalidOperationException(name);
        Console.WriteLine("PASS  " + name);
        passed.Add(name);
    }

    static int Main()
    {
        bool success = false;
        try
        {
            using var user = WindowsIdentity.GetCurrent();
            Check(Environment.Is64BitProcess && !new WindowsPrincipal(user).IsInRole(WindowsBuiltInRole.Administrator),
                "Non-elevated x64 process");
            typeof(ReaderSetup).GetMethod("CheckProgramFiles", BindingFlags.Static | BindingFlags.NonPublic).Invoke(null, null);
            Check(true, "Read-only Program Files path validation");
            Grants();
            var idle = Task.Run(() => ReaderPipeChecks.Run(ReaderService.CreateAcl(user.User)));
            Check(idle.Wait(5000), "Globe idle, restart, cancellation and stalled client");
            var transfer = Transfer(user.User);
            if (!transfer.Wait(10000)) throw new TimeoutException("Pipe test");
            success = true;
            return 0;
        }
        catch (Exception e)
        {
            Console.Error.WriteLine("FAIL  " + e.GetBaseException());
            return 1;
        }
        finally
        {
            File.WriteAllText(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "reader-checks.json"),
                "{\n  \"passed\": " + (success ? "true" : "false") + ",\n  \"checks\": [\n    \"" +
                string.Join("\",\n    \"", passed) + "\"\n  ]\n}\n");
        }
    }

    static void Grants()
    {
        var service = new SecurityIdentifier("S-1-5-80-333-444-555-666-777");
        const string original = "O:BAG:SYD:PAI(D;;0x2;;;BU)(A;;0x7;;;BA)(A;ID;0x3;;;SY)";
        string Canonical(string s) => new RawSecurityDescriptor(s).GetSddlForm(AccessControlSections.All);
        string Edit(string s, bool add) => ReaderSetup.EditGrant(s, service, add);
        bool Reject(string s, bool add)
        {
            try { Edit(s, add); return false; }
            catch (Exception e) when (e.GetType().Name == "Conflict") { return true; }
        }
        string added = Edit(original, true);
        var acl = new RawSecurityDescriptor(added).DiscretionaryAcl;
        Check(acl.Count == 4 && acl[2] is CommonAce ace && ace.SecurityIdentifier == service &&
            ace.AceQualifier == AceQualifier.AccessAllowed && ace.AceFlags == AceFlags.None && ace.AccessMask == 1,
            "Synthetic grant is read-only and precedes inherited ACEs");
        Check(Canonical(original) == Canonical(Edit(added, false)), "Channel ACL roundtrip preserves unrelated entries");
        Check(Edit(original, false) == null, "Absent grant is a no-op");
        Check(Reject(added, true) && Reject("O:BAG:SY", true), "Existing grant and missing DACL rejected");
        Check(Reject("D:(A;;0x3;;;" + service.Value + ")", false) &&
            Reject("D:(D;;0x1;;;" + service.Value + ")", false), "Foreign and deny ACEs preserved");
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    static extern bool GetNamedPipeServerProcessId(SafePipeHandle pipe, out uint pid);

    static async Task Transfer(SecurityIdentifier user)
    {
        string name = "GCM90.Test." + Guid.NewGuid().ToString("N");
        using var timeout = new CancellationTokenSource(7000);
        var token = timeout.Token;
        using var server = new NamedPipeServerStream(name, PipeDirection.Out, 1, PipeTransmissionMode.Byte,
            PipeOptions.Asynchronous, 0, 65536, ReaderService.CreateAcl(user));
        using var client = new NamedPipeClientStream(".", name, PipeDirection.In, PipeOptions.Asynchronous,
            TokenImpersonationLevel.Anonymous);
        await Task.WhenAll(server.WaitForConnectionAsync(token), client.ConnectAsync(4000, token));
        Check(client.IsConnected && client.CanRead && !client.CanWrite && server.CanWrite && !server.CanRead,
            "Anonymous-level client connected in read-only mode");
        Check(GetNamedPipeServerProcessId(client.SafePipeHandle, out uint pid) && pid == Process.GetCurrentProcess().Id,
            "Pipe server PID identifies the test process");
        var security = client.GetAccessControl();
        var acl = new RawSecurityDescriptor(security.GetSecurityDescriptorBinaryForm(), 0).DiscretionaryAcl;
        Check(acl.Count == 2 && acl[0] is CommonAce deny && deny.AceQualifier == AceQualifier.AccessDenied &&
            deny.SecurityIdentifier.IsWellKnown(WellKnownSidType.NetworkSid) &&
            deny.AccessMask == (int)PipeAccessRights.FullControl, "Kernel pipe DACL denies network clients first");
        Check(acl[1] is CommonAce allow && allow.AceQualifier == AceQualifier.AccessAllowed &&
            allow.SecurityIdentifier == user && allow.AccessMask == (int)(PipeAccessRights.Read | PipeAccessRights.Synchronize),
            "Only the local test user has read and synchronize access");

        var time = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
        var fixture = new GlobeAudit.Row(7, time, "192.0.2.1", 4625, "Logon type 3");
        foreach (var rows in new[] { new List<GlobeAudit.Row>(), new List<GlobeAudit.Row> { fixture } })
        {
            var payload = GlobeAudit.Pack(new GlobeAudit.Result(GlobeAudit.State.Complete, rows));
            if (rows.Count == 0) Check(payload.SequenceEqual(new byte[] { 0x47, 0x43, 0x4d, 0x31, 0, 0, 0, 0, 0 }),
                "Fixed minimum payload contains exactly nine bytes");
            var frame = BitConverter.GetBytes(payload.Length).Concat(payload).ToArray();
            await server.WriteAsync(frame, 0, frame.Length, token);
            var received = new byte[frame.Length];
            for (int offset = 0; offset < received.Length;)
            {
                int n = await client.ReadAsync(received, offset, received.Length - offset, token);
                if (n == 0) throw new EndOfStreamException();
                offset += n;
            }
            await Task.Run(() => server.WaitForPipeDrain(), token);
            int length = BitConverter.ToInt32(received, 0);
            Check(length == payload.Length && received.SequenceEqual(frame),
                rows.Count == 0 ? "Minimum frame transmitted intact" : "Synthetic event transmitted intact");
            var unpacked = GlobeAudit.Unpack(received.Skip(4).ToArray());
            if (rows.Count == 0)
                Check(unpacked.Status == GlobeAudit.State.Complete && unpacked.Rows.Count == 0, "Empty snapshot decoded");
            else
            {
                var item = unpacked.Rows.Single();
                Check(unpacked.Status == GlobeAudit.State.Complete && item.Id == fixture.Id && item.Kind == fixture.Kind &&
                    item.Address == fixture.Address && item.Time == time && item.Detail == fixture.Detail, "Synthetic event decoded");
            }
        }
    }
}
