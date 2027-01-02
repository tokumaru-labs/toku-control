using System;
using System.IO;
using System.IO.Compression;
using System.IO.Pipes;
using System.Linq;
using System.Reflection;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
using BlackSharp.Driver.Configuration;

namespace TokuControl.CpuReader;

internal static class CpuChecks
{
    static int count;
    static void Check(bool value, string msg)
    {
        if (!value) throw new InvalidDataException(msg);
        count++;
    }

    // No device creation, installation, elevation or machine changes.
    public static int Main(string[] args)
    {
        try
        {
            int Value(string t, double? value, string unit = "°C", string id = "CPU/0") =>
                CpuProbe.SampleMilliCelsius("CPU/0", id + "/Temperature/" + t, unit, value);
            Check(Value("TctlTdie", 42.125) == 42125, "AMD");
            Check(Value("Package", 75) == 75000, "Intel");
            Check(Value("Package", 52, "°F") == 0 && Value("Package", 52, "°C", "CPU/1") == 0, "units or foreign CPU");
            Check(Value("DistanceToTjMax", 33) == 0 && Value("CCD1", 51) == 0, "wrong sensor");
            foreach (var value in new double?[] { null, 0, -1, 140, double.NaN, double.PositiveInfinity })
                Check(Value("Package", value) == 0, "missing or bad number");
            var sid = WindowsIdentity.GetCurrent().User;
            var acl = CpuService.CreateAcl(sid);
            var idle = System.Threading.Tasks.Task.Run(() => ReaderPipeChecks.Run(acl));
            Check(idle.Wait(5000), "CPU idle, restart, cancellation and stalled client");
            var rules = acl.GetAccessRules(true, true, typeof(SecurityIdentifier)).Cast<PipeAccessRule>().ToArray();
            Check(acl.AreAccessRulesProtected && rules.Length == 2 && rules.Any(r => r.AccessControlType == AccessControlType.Deny
                && ((SecurityIdentifier)r.IdentityReference).IsWellKnown(WellKnownSidType.NetworkSid)), "local only");
            Check(rules.Single(r => r.AccessControlType == AccessControlType.Allow).IdentityReference.Equals(sid)
                && rules.All(r => r.AccessControlType == AccessControlType.Deny ||
                    (r.PipeAccessRights & (PipeAccessRights.WriteData | PipeAccessRights.CreateNewInstance | PipeAccessRights.ChangePermissions)) == 0), "read-only ACL");
            string pipeName = "GCM90.Temp.Test." + Guid.NewGuid().ToString("N");
            using (var server = new NamedPipeServerStream(pipeName, PipeDirection.Out, 1,
                PipeTransmissionMode.Byte, PipeOptions.Asynchronous, 0, 256, acl))
            using (var client = new NamedPipeClientStream(".", pipeName, PipeDirection.In,
                PipeOptions.Asynchronous, TokenImpersonationLevel.Anonymous))
            {
                var listening = server.WaitForConnectionAsync();
                client.Connect(2500);
                Check(listening.Wait(2500), "client handshake");
                byte[] sent = CpuTemperatureProtocol.Pack(Value("TctlTdie", 52.625));
                Check(server.WriteAsync(sent, 0, sent.Length).Wait(2500), "read-only pipe writes");
                var bytes = new byte[CpuTemperatureProtocol.Bytes];
                var transfer = client.ReadAsync(bytes, 0, bytes.Length);
                Check(transfer.Wait(2500) && transfer.Result == bytes.Length && !client.CanWrite &&
                    CpuTemperatureProtocol.Unpack(bytes) == 52625, "temperature-only IPC");
            }
            const BindingFlags hidden = BindingFlags.NonPublic | BindingFlags.Static;
            var setup = Assembly.Load(File.ReadAllBytes(args[0]));
            var type = setup.GetType("TokuControl.CpuSetup.CpuSetup", true);
            var names = (string[])type.GetMethod("Payload", hidden).Invoke(null, null);
            Check(names.Length == 12 && !setup.GetReferencedAssemblies().Any(a => a.Name.StartsWith("BlackSharp")), "isolated installer");
            var current = new string[names.Length];
            foreach (string name in names)
            {
                using var input = setup.GetManifestResourceStream("payload." + name);
                using var disk = File.OpenRead(Path.Combine(args[1], name));
                using var sha = SHA256.Create();
                var hash = sha.ComputeHash(input);
                Check(hash.SequenceEqual(sha.ComputeHash(disk)), "reader payload " + name);
                current[Array.IndexOf(names, name)] = name + "=" + Convert.ToBase64String(hash);
            }
            var update = type.GetMethod("UpdatedManifest", hidden);
            string[] Upgrade(string[] files) => (string[])update.Invoke(null, new object[] { files });
            bool Rejected(string[] files)
            {
                try { Upgrade(files); return false; }
                catch (TargetInvocationException e) when (e.InnerException?.GetType().Name == "Conflict") { return true; }
            }
            var legacy = (string[])current.Clone();
            legacy[Array.IndexOf(names, "GCM90CpuReader.exe")] =
                "GCM90CpuReader.exe=pXARFlDIAL4rwAWhzUfzdyjK9O6Aj5pzFJ2syLQpekM=";
            Check(Upgrade(legacy).SequenceEqual(current), "update only the original preview reader");
            Check(Rejected(current) && Rejected(null) && Rejected(legacy.Skip(1).ToArray()), "skip current or incomplete installation");
            foreach (int i in Enumerable.Range(0, names.Length))
            {
                var other = (string[])legacy.Clone();
                other[i] += "x";
                Check(Rejected(other), "do not replace modified " + names[i]);
            }
            var isBackup = type.GetMethod("IsPreviewBackup", hidden);
            bool IsBackup(string item) => (bool)isBackup.Invoke(null, new object[] { item });
            string copy = "GCM90CpuReader.exe." + Guid.NewGuid().ToString("N") + ".new.old";
            Check(IsBackup(copy) && !IsBackup(copy + ".bak") && !IsBackup(@"..\" + copy) &&
                !IsBackup("GCM90CpuReader.exe.unknown.new.old") && !IsBackup("GCM90CpuReader.exe"),
                "recognize only the staged preview backup");
            string temporary = Path.Combine(Path.GetTempPath(), copy);
            using (var held = new FileStream(temporary, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.Read))
            {
                var delete = type.GetMethod("DeleteBackup", hidden);
                var retry = System.Threading.Tasks.Task.Run(() => (bool)delete.Invoke(null, new object[] { temporary }));
                Check(!retry.Wait(300) && File.Exists(temporary), "locked previous image is retried");
                held.Dispose();
                Check(retry.Wait(3500) && retry.Result && !File.Exists(temporary), "cleanup after the image unlocks");
            }
            using var packed = typeof(DriverOptions).Assembly.GetManifestResourceStream("HAWK.sys.gz");
            using var image = new GZipStream(packed, CompressionMode.Decompress);
            using var hasher = SHA256.Create();
            Check(BitConverter.ToString(hasher.ComputeHash(image)).Replace("-", "") ==
                "52BBB0DA719CA46D84D51B0C387B5FE71F3547F1C2482C408BD8F083142A77D0", "signed driver pin");
            Check(new DriverOptions().ExpectedDriverHash?.Length == 128, "vendor SHA3 pin");
            type.GetMethod("CheckProgramFiles", hidden).Invoke(null, null);
            Console.WriteLine("CPU offline: " + count + " passed. Protected installation parent verified.");
            bool absent = (bool)typeof(CpuProbe).GetMethod("DriverServiceAbsent", hidden).Invoke(null, null);
            Console.WriteLine("No conflicting driver registered: " + absent);
            return 0;
        }
        catch (Exception ex) { Console.Error.WriteLine(ex.GetBaseException().ToString()); return 1; }
    }
}
