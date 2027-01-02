using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;
using System;
using System.ComponentModel;
using System.Collections.Generic;
using System.Linq;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;

[assembly: DefaultDllImportSearchPaths(DllImportSearchPath.System32)]

namespace TokuControl.CpuSetup
{
    // Invoked by an explicit install/update/remove action, never by automatic refresh.
    internal static class CpuSetup
    {
        const string Name = CpuTemperatureProtocol.Service, Title = "GCM-90 CPU Reader";
        const string Key = @"SYSTEM\CurrentControlSet\Services\" + Name;
        const string Account = "LocalSystem";
        const string TrustedInstaller = "S-1-5-80-956008885-3418522649-1831038044-1853292631-2271478464";
        static readonly string ProgramFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        static readonly string Folder = Path.Combine(ProgramFiles, Title);
        static readonly string Image = Path.Combine(Folder, Name + ".exe");
        static readonly string Command = "\"" + Image + "\"";

        static string T(string ja, string en) { return CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "ja" ? ja : en; }
        sealed class Conflict : Exception
        {
            public Conflict() : base(T("既存の設定、権限、または保存先が一致しません。", "Conflicting installation, permissions or destination.")) { }
        }

        // 0 complete, 1 OS error, 2 invalid caller, 3 not elevated, 4 conflict, 5 declined.
        internal static int Main(string[] args)
        {
            if (!Environment.Is64BitProcess || !Environment.UserInteractive || args.Length != 2 ||
                (args[0] != "--install" && args[0] != "--remove" && args[0] != "--update")) return 2;
            bool install = args[0] == "--install";
            bool update = args[0] == "--update";
            try
            {
                using (var identity = WindowsIdentity.GetCurrent())
                {
                    if (!new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator)) return 3;
                    // With alternate UAC credentials the requesting user is the signed-in desktop
                    // account. Never accept a group or an arbitrary SID from the command line.
                    var target = identity.User;
                    if (target.Value != args[1])
                    {
                        var session = new NTAccount(SessionField(7), SessionField(5)); // domain, user
                        target = (SecurityIdentifier)session.Translate(typeof(SecurityIdentifier));
                        if (target.Value != args[1]) return 2;
                    }
                    string user = target.Translate(typeof(NTAccount)).Value;
                    string question = update
                        ? T("CPU温度の読み取り機能を更新しますか？\n\n計測を休んだ後に温度が表示されなくなる問題を修正します。読み取りサービスを停止し、本体のみを置き換えます。利用者、権限、ドライバーは変わりません。",
                            "Update the CPU temperature reader?\n\nFix missing readings after an idle interval. This stops the reader and replaces its executable. The account, permissions and driver stay unchanged.")
                        : install
                        ? T("CPU温度を有効にしますか？\n\n専用の読み取りサービスをこのPCに登録します。温度の取得時にLocalSystemで起動し、同梱の署名済みHAWKドライバーを読み込みます。下のユーザーのアプリに返すのはCPU温度だけです。機種やWindowsの設定により取得できない場合があります。",
                            "Enable CPU temperature?\n\nRegister the on-demand LocalSystem service on this PC. It loads the bundled signed HAWK driver during measurements and reports only CPU temperature to applications of the user below. Some hardware or Windows policies may prevent readings.")
                        : T("CPU温度の専用サービスと設置したファイルを削除しますか？\nほかの計測機能と地球儀はそのまま使えます。",
                            "Remove the CPU temperature service and its installed files?\nOther monitors and Globe are unaffected.");
                    if (MessageBoxW(IntPtr.Zero, question + "\n\n" + user + "\n" + target.Value + "\n" + Image,
                        Title, 0x00010134 /* foreground, Yes/No, question, default No */) != 6) return 5;

                    CheckProgramFiles();
                    using (var scm = OpenSCManagerW(null, null, install ? 3 : 1))
                    {
                        Check(!scm.IsInvalid);
                        if (install) Install(scm, target);
                        else Maintain(scm, target, update);
                    }
                    return 0;
                }
            }
            catch (Exception ex)
            {
                MessageBoxW(IntPtr.Zero, T("操作を完了できませんでした。", "The operation could not be completed.") +
                    "\n\n" + ex.Message, Title, 0x00010010);
                return ex is Conflict ? 4 : 1;
            }
        }

        static string SessionField(int field)
        {
            IntPtr data; int length;
            Check(WTSQuerySessionInformationW(IntPtr.Zero, -1, field, out data, out length));
            try { return Marshal.PtrToStringUni(data); }
            finally { WTSFreeMemory(data); }
        }

        // Never reuse a pre-existing directory, follow a junction or write beneath an
        // untrusted owner. A drive root may allow users to create other directories.
        static void CheckProgramFiles()
        {
            if (!Path.IsPathRooted(ProgramFiles) || new DriveInfo(Path.GetPathRoot(ProgramFiles)).DriveType != DriveType.Fixed)
                throw new Conflict();
            for (var dir = new DirectoryInfo(ProgramFiles); dir != null; dir = dir.Parent)
                CheckProtected(dir, dir.Parent == null);
        }

        static bool Trusted(SecurityIdentifier sid)
        {
            return sid.IsWellKnown(WellKnownSidType.LocalSystemSid) ||
                   sid.IsWellKnown(WellKnownSidType.BuiltinAdministratorsSid) || sid.Value == TrustedInstaller;
        }

        static void CheckProtected(FileSystemInfo entry, bool root)
        {
            if (!entry.Exists || (entry.Attributes & FileAttributes.ReparsePoint) != 0) throw new Conflict();
            var dir = entry as DirectoryInfo;
            FileSystemSecurity acl = dir != null ? (FileSystemSecurity)dir.GetAccessControl() :
                ((FileInfo)entry).GetAccessControl();
            if (!Trusted((SecurityIdentifier)acl.GetOwner(typeof(SecurityIdentifier)))) throw new Conflict();
            var descriptor = new RawSecurityDescriptor(acl.GetSecurityDescriptorBinaryForm(), 0);
            if (descriptor.DiscretionaryAcl == null) throw new Conflict();
            const FileSystemRights forbidden = FileSystemRights.DeleteSubdirectoriesAndFiles |
                FileSystemRights.Delete | FileSystemRights.ChangePermissions | FileSystemRights.TakeOwnership;
            var mask = forbidden | (root ? 0 : FileSystemRights.Write);
            foreach (GenericAce entryAce in descriptor.DiscretionaryAcl)
            {
                if ((entryAce.AceFlags & AceFlags.InheritOnly) != 0) continue;
                var ace = entryAce as QualifiedAce;
                if (ace == null || (ace.AceQualifier == AceQualifier.AccessAllowed && !Trusted(ace.SecurityIdentifier)
                    && (ace.AccessMask & ((int)mask | 0x50000000 /* generic write/all */)) != 0)) throw new Conflict();
            }
        }

        // Only our own embedded release payload is copied. There are no
        // package paths, URLs or service parameters supplied by the client.
        const string Prefix = "payload.";
        internal static string[] Payload()
        {
            var names = Assembly.GetExecutingAssembly().GetManifestResourceNames()
                .Where(s => s.StartsWith(Prefix, StringComparison.Ordinal))
                .Select(s => s.Substring(Prefix.Length)).OrderBy(s => s, StringComparer.Ordinal).ToArray();
            if (!names.Contains(Name + ".exe") || !names.Contains("BlackSharp.Driver.dll") ||
                !names.Contains("BlackSharp.Hardware.CPU.dll") ||
                names.Distinct(StringComparer.OrdinalIgnoreCase).Count() != names.Length ||
                names.Any(n => n.Length > 100 || n.Length == 0 || n[0] == '.' ||
                    n.Any(c => !char.IsLetterOrDigit(c) && c != '.') ||
                    !(n == Name + ".exe" || n == Name + ".exe.config" || n.EndsWith(".dll", StringComparison.Ordinal))))
                throw new Conflict();
            return names;
        }

        static string[] Fingerprints(bool exact = true)
        {
            string[] names = Payload();
            if (exact && Directory.GetFileSystemEntries(Folder).Length != names.Length) throw new Conflict();
            var result = new List<string>();
            using (var hash = SHA256.Create())
            {
                foreach (string name in names)
                {
                    string path = Path.Combine(Folder, name);
                    CheckProtected(new FileInfo(path), false);
                    using (var file = File.OpenRead(path))
                        result.Add(name + "=" + Convert.ToBase64String(hash.ComputeHash(file)));
                }
            }
            return result.ToArray();
        }

        static FileStream NewProtectedFile(string path)
        {
            var fileAcl = new FileSecurity();
            fileAcl.SetSecurityDescriptorSddlForm("O:BAD:P(A;;FA;;;SY)(A;;FA;;;BA)",
                AccessControlSections.Owner | AccessControlSections.Access);
            return new FileStream(path, FileMode.CreateNew, FileSystemRights.Write, FileShare.None,
                4096, FileOptions.None, fileAcl);
        }

        static void Install(Handle scm, SecurityIdentifier client)
        {
            // Atomic creation fails if the name is already in use. Nothing outside this
            // new directory is copied or loaded as part of the service installation.
            var acl = new RawSecurityDescriptor("O:BAD:P(A;OICI;FA;;;SY)(A;OICI;FA;;;BA)");
            var attributes = new SecurityAttributes
            {
                Size = Marshal.SizeOf(typeof(SecurityAttributes)),
                Descriptor = Marshal.AllocHGlobal(acl.BinaryLength)
            };
            try
            {
                var bytes = new byte[acl.BinaryLength];
                acl.GetBinaryForm(bytes, 0);
                Marshal.Copy(bytes, 0, attributes.Descriptor, bytes.Length);
                if (!CreateDirectoryW(Folder, ref attributes))
                {
                    int error = Marshal.GetLastWin32Error();
                    if (error == 183 || error == 80) throw new Conflict();
                    throw new Win32Exception(error);
                }
            }
            finally { Marshal.FreeHGlobal(attributes.Descriptor); }
            var written = new List<string>();
            Handle service = null;
            try
            {
                CheckProtected(new DirectoryInfo(Folder), false);
                foreach (string name in Payload())
                {
                    string path = Path.Combine(Folder, name);
                    using (var source = Assembly.GetExecutingAssembly().GetManifestResourceStream(Prefix + name))
                    using (var output = NewProtectedFile(path))
                    {
                        written.Add(path);
                        source.CopyTo(output);
                    }
                }
                var fingerprints = Fingerprints();
                const int delete = 0x10000, writeDacl = 0x40000, changeConfig = 2;
                service = CreateServiceW(scm, Name, Title, delete | writeDacl | changeConfig,
                    0x10 /* own process */, 3 /* demand */, 1, Command, null, IntPtr.Zero, null, Account, null);
                if (service.IsInvalid)
                {
                    int error = Marshal.GetLastWin32Error();
                    if (error == 1073 || error == 1078) throw new Conflict();
                    throw new Win32Exception(error);
                }
                // The helper needs SCM access for the signed driver. Never
                // grant a standard account raw access to the driver or SCM.
                using (var parameters = Registry.LocalMachine.CreateSubKey(Key + @"\Parameters"))
                {
                    parameters.SetValue("InstalledFiles", fingerprints, RegistryValueKind.MultiString);
                    parameters.SetValue("ClientSid", client.Value);
                }
                var access = new RawSecurityDescriptor("D:(D;;0x14;;;NU)(A;;0xf01ff;;;SY)(A;;0xf01ff;;;BA)(A;;0x14;;;" + client.Value + ")");
                var bytes = new byte[access.BinaryLength];
                access.GetBinaryForm(bytes, 0);
                Check(SetServiceObjectSecurity(service, 4 /* DACL */, bytes));
            }
            catch
            {
                if (service != null && !service.IsInvalid) Check(DeleteService(service));
                foreach (var path in written) File.Delete(path);
                Directory.Delete(Folder, false);
                throw;
            }
            finally { if (service != null) service.Dispose(); }
        }

        // The only in-place update supported here is the idle bug fix. Validate
        // all dependencies against our own payload, not just the registry.
        static string[] UpdatedManifest(string[] installed)
        {
            string[] names = Payload();
            if (installed == null || installed.Length != names.Length) throw new Conflict();
            var updated = new string[names.Length];
            using (var hash = SHA256.Create())
            for (int i = 0; i < names.Length; i++)
            {
                using (var input = Assembly.GetExecutingAssembly().GetManifestResourceStream(Prefix + names[i]))
                    updated[i] = names[i] + "=" + Convert.ToBase64String(hash.ComputeHash(input));
                string expected = names[i] == Name + ".exe" ? CpuTemperatureProtocol.IdleBugImage : updated[i];
                if (installed[i] != expected) throw new Conflict();
            }
            return updated;
        }

        static bool IsPreviewBackup(string name)
        {
            const string prefix = Name + ".exe.", suffix = ".new.old";
            Guid id;
            return name != null && name.Length == prefix.Length + 32 + suffix.Length &&
                name.StartsWith(prefix, StringComparison.Ordinal) && name.EndsWith(suffix, StringComparison.Ordinal) &&
                Guid.TryParseExact(name.Substring(prefix.Length, 32), "N", out id);
        }

        // A service can report STOPPED while Windows still has the old image
        // mapped. Retry briefly, keeping the verified backup if it is locked.
        static bool DeleteBackup(string path)
        {
            for (int n = 0; n < 25; n++)
            {
                try { File.Delete(path); return true; }
                catch (UnauthorizedAccessException) { }
                catch (IOException) { }
                System.Threading.Thread.Sleep(200);
            }
            return false;
        }

        static void ClearPreviewBackup()
        {
            string[] extras = Directory.GetFileSystemEntries(Folder)
                .Except(Payload().Select(p => Path.Combine(Folder, p)), StringComparer.Ordinal).ToArray();
            if (extras.Length == 0) return;
            if (extras.Length != 1 || !IsPreviewBackup(Path.GetFileName(extras[0]))) throw new Conflict();
            string backup = extras[0];
            CheckProtected(new FileInfo(backup), false);
            using (var hash = SHA256.Create())
            using (var input = File.OpenRead(backup))
                if (Name + ".exe=" + Convert.ToBase64String(hash.ComputeHash(input)) != CpuTemperatureProtocol.IdleBugImage)
                    throw new Conflict();
            if (!DeleteBackup(backup)) throw new IOException(T("旧版が使用中です。", "The previous reader is in use."));
        }

        static void UpdateImage(string[] manifest)
        {
            // Use only private, same-directory files. Keep the previous binary
            // until both the executable and its uninstall manifest are in place.
            string staged = Image + "." + Guid.NewGuid().ToString("N") + ".new";
            string backup = staged + ".old";
            using (var parameters = Registry.LocalMachine.OpenSubKey(Key + @"\Parameters", true))
            using (var source = Assembly.GetExecutingAssembly().GetManifestResourceStream(Prefix + Name + ".exe"))
            {
                if (parameters == null) throw new Conflict();
                bool created = false;
                try
                {
                    using (var output = NewProtectedFile(staged))
                    {
                        created = true;
                        source.CopyTo(output);
                        output.Flush(true);
                    }
                    CheckProtected(new FileInfo(staged), false);
                    using (var hash = SHA256.Create())
                    using (var file = File.OpenRead(staged))
                        if (!manifest.Contains(Name + ".exe=" + Convert.ToBase64String(hash.ComputeHash(file))))
                            throw new Conflict();
                    File.Replace(staged, Image, backup);
                    try
                    {
                        CheckProtected(new FileInfo(Image), false);
                        parameters.SetValue("InstalledFiles", manifest, RegistryValueKind.MultiString);
                    }
                    catch
                    {
                        File.Replace(backup, Image, null);
                        throw;
                    }
                    // A cleanup delay must not report a committed update as a
                    // failed install. An explicit removal also handles this file.
                    if (!DeleteBackup(backup))
                        MessageBoxW(IntPtr.Zero, T("更新しました。旧版の一時ファイルは解除時に整理します。",
                            "Updated. The previous reader will be cleaned up on removal."), Title, 0x00010040);
                }
                finally { if (created && File.Exists(staged)) File.Delete(staged); }
            }
        }

        static void Maintain(Handle scm, SecurityIdentifier client, bool update)
        {
            const int delete = 0x10000, queryStatus = 4, changeConfig = 2, stop = 0x20;
            using (var service = OpenServiceW(scm, Name, (update ? stop : delete) | queryStatus | changeConfig))
            {
                if (service.IsInvalid) throw new Conflict();
                CheckProtected(new DirectoryInfo(Folder), false);
                CheckProtected(new FileInfo(Image), false);
                string[] fingerprints;
                using (var key = Registry.LocalMachine.OpenSubKey(Key))
                using (var parameters = key == null ? null : key.OpenSubKey("Parameters"))
                {
                    fingerprints = parameters?.GetValue("InstalledFiles") as string[];
                    if (fingerprints == null || !client.Value.Equals(parameters.GetValue("ClientSid")) ||
                        !Command.Equals(key.GetValue("ImagePath")) || !Account.Equals(key.GetValue("ObjectName")) ||
                        !Title.Equals(key.GetValue("DisplayName")) || !object.Equals(0x10, key.GetValue("Type")) ||
                        !object.Equals(3, key.GetValue("Start"))) throw new Conflict();
                }
                var updated = update ? UpdatedManifest(fingerprints) : null;
                // The live driver temporarily places HAWK.sys beside the payload.
                // Check every installed file now, then require an exact directory
                // inventory below, once the service has released the driver.
                if (update && !fingerprints.SequenceEqual(Fingerprints(false), StringComparer.Ordinal)) throw new Conflict();
                // Refuse all new measurements and let the last client drain.
                SetStart(service, 4 /* disabled */);
                bool deleted = false;
                try
                {
                    bool stopSent = false;
                    for (int n = 0; ; n++)
                    {
                        Status status;
                        Check(QueryServiceStatus(service, out status));
                        if (status.State == 1 /* stopped */) break;
                        if (update && !stopSent && status.State == 4 /* running */)
                        {
                            // The preview may have already closed the pipe but
                            // failed to finish its own stop. Never kill a PID.
                            if (!ControlService(service, 1, out status))
                            {
                                int error = Marshal.GetLastWin32Error();
                                if (error != 1062 && error != 1061) throw new Win32Exception(error);
                            }
                            else stopSent = true;
                        }
                        if (n == 120)
                            throw new InvalidOperationException(T("CPU温度の計測終了後にもう一度お試しください。",
                                "A read is still in progress. Try again when it finishes."));
                        System.Threading.Thread.Sleep(200);
                    }
                    if (!update && fingerprints.SequenceEqual(Fingerprints(false), StringComparer.Ordinal))
                        ClearPreviewBackup();
                    if (!fingerprints.SequenceEqual(Fingerprints(), StringComparer.Ordinal)) throw new Conflict();
                    if (update) { UpdateImage(updated); return; }
                    Check(DeleteService(service));
                    deleted = true;
                }
                finally { if (!deleted) SetStart(service, 3); }
            }
            foreach (var file in Payload()) File.Delete(Path.Combine(Folder, file));
            Directory.Delete(Folder, false);
        }

        static void SetStart(Handle service, int start)
        {
            Check(ChangeServiceConfigW(service, -1, start, -1, null, null, IntPtr.Zero, null, null, null, null));
        }

        static void Check(bool ok)
        {
            if (!ok) throw new Win32Exception(Marshal.GetLastWin32Error());
        }

        sealed class Handle : SafeHandleZeroOrMinusOneIsInvalid
        {
            private Handle() : base(true) { }
            protected override bool ReleaseHandle() { return CloseServiceHandle(handle); }
        }

        [StructLayout(LayoutKind.Sequential)]
        struct Status { public int Type, State, Controls, Error, ServiceError, CheckPoint, WaitHint; }
        [StructLayout(LayoutKind.Sequential)]
        struct SecurityAttributes { public int Size; public IntPtr Descriptor; public int Inherit; }

        [DllImport("user32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
        static extern int MessageBoxW(IntPtr owner, string text, string title, int flags);
        [DllImport("wtsapi32.dll", SetLastError = true, ExactSpelling = true)]
        static extern bool WTSQuerySessionInformationW(IntPtr server, int session, int field, out IntPtr buffer, out int bytes);
        [DllImport("wtsapi32.dll")]
        static extern void WTSFreeMemory(IntPtr data);
        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode, ExactSpelling = true)]
        static extern bool CreateDirectoryW(string folder, ref SecurityAttributes security);
        [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode, ExactSpelling = true)]
        static extern Handle OpenSCManagerW(string machine, string database, int access);
        [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode, ExactSpelling = true)]
        static extern Handle OpenServiceW(Handle manager, string name, int access);
        [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode, ExactSpelling = true)]
        static extern Handle CreateServiceW(Handle manager, string name, string title, int access, int type, int start,
            int error, string image, string group, IntPtr tag, string dependencies, string account, string password);
        [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode, ExactSpelling = true)]
        static extern bool ChangeServiceConfigW(Handle service, int type, int start, int error, string image,
            string group, IntPtr tag, string dependencies, string account, string password, string title);
        [DllImport("advapi32.dll", SetLastError = true)]
        static extern bool SetServiceObjectSecurity(Handle service, int information, byte[] descriptor);
        [DllImport("advapi32.dll", SetLastError = true)]
        static extern bool QueryServiceStatus(Handle service, out Status status);
        [DllImport("advapi32.dll", SetLastError = true)]
        static extern bool ControlService(Handle service, int control, out Status status);
        [DllImport("advapi32.dll", SetLastError = true)]
        static extern bool DeleteService(Handle service);
        [DllImport("advapi32.dll", SetLastError = true)]
        static extern bool CloseServiceHandle(IntPtr handle);
    }
}
