using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;
using System;
using System.ComponentModel;
using System.Diagnostics.Eventing.Reader;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;

[assembly: DefaultDllImportSearchPaths(DllImportSearchPath.System32)]

namespace TokuControl.GlobeReader
{
    // Invoked only by explicit setup/removal, never by the service or an automatic refresh.
    internal static class ReaderSetup
    {
        const string Name = "GCM90GlobeReader", Title = "GCM-90 Globe Reader";
        const string Key = @"SYSTEM\CurrentControlSet\Services\" + Name;
        const string Account = @"NT AUTHORITY\LocalService";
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
        internal static int Run(string[] args)
        {
            if (!Environment.Is64BitProcess || !Environment.UserInteractive || args.Length != 2 ||
                (args[0] != "--install" && args[0] != "--remove")) return 2;
            bool install = args[0] == "--install";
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
                    string question = install
                        ? T("専用の読み取りサービスをセットアップしますか？\n\n必要なときだけ LocalService で起動します。専用サービスの SID に Windows の Security ログの読み取りを許可します。下のユーザーのアプリは直近24時間の受信遮断・ログオン失敗（5157・4625）の要約だけを取得できます。ユーザーの権限や監査設定は変えません。",
                            "Set up the on-demand LocalService reader?\n\nOnly the service SID receives read access to the Security log. Apps running as the user below can request summaries of inbound blocks and failed logons (5157 and 4625) from the last 24 hours. User permissions and auditing stay unchanged.")
                        : T("専用サービスとその読み取り許可、設置した実行ファイルを削除しますか？\nWindows の記録と地理データは残ります。",
                            "Remove this service, its read permission and the installed executable?\nWindows events and the geolocation database will be kept.");
                    if (MessageBoxW(IntPtr.Zero, question + "\n\n" + user + "\n" + target.Value + "\n" + Image,
                        Title, 0x00010134 /* foreground, Yes/No, question, default No */) != 6) return 5;

                    CheckProgramFiles();
                    using (var scm = OpenSCManagerW(null, null, install ? 3 : 1))
                    {
                        Check(!scm.IsInvalid);
                        if (install) Install(scm, target);
                        else Remove(scm, target);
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

        static string Fingerprint()
        {
            using (var hash = SHA256.Create())
            using (var file = File.OpenRead(Image))
                return Convert.ToBase64String(hash.ComputeHash(file));
        }

        static void Install(Handle scm, SecurityIdentifier client)
        {
            // Atomic creation fails if the name is already in use. Nothing outside this
            // new directory is copied or loaded as part of the service installation.
            var acl = new RawSecurityDescriptor("O:BAD:P(A;OICI;FA;;;SY)(A;OICI;FA;;;BA)(A;OICI;FRFX;;;LS)");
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
            bool fileCreated = false, grantAttempted = false;
            Handle service = null;
            SecurityIdentifier reader = null;
            try
            {
                CheckProtected(new DirectoryInfo(Folder), false);
                var fileAcl = new FileSecurity();
                fileAcl.SetSecurityDescriptorSddlForm("O:BAD:P(A;;FA;;;SY)(A;;FA;;;BA)(A;;FRFX;;;LS)",
                    AccessControlSections.Owner | AccessControlSections.Access);
                using (var source = File.OpenRead(Assembly.GetExecutingAssembly().Location))
                using (var output = new FileStream(Image, FileMode.CreateNew, FileSystemRights.Write, FileShare.None,
                    4096, FileOptions.None, fileAcl))
                {
                    fileCreated = true;
                    source.CopyTo(output);
                }
                CheckProtected(new FileInfo(Image), false);

                const int delete = 0x10000, writeDacl = 0x40000, changeConfig = 2;
                service = CreateServiceW(scm, Name, Title, delete | writeDacl | changeConfig,
                    0x10 /* own process */, 3 /* demand */, 1, Command, null, IntPtr.Zero, null, Account, null);
                if (service.IsInvalid)
                {
                    int error = Marshal.GetLastWin32Error();
                    if (error == 1073 || error == 1078) throw new Conflict();
                    throw new Win32Exception(error);
                }
                int mode = 1; // SERVICE_SID_TYPE_UNRESTRICTED adds the service SID to the token.
                Check(ChangeServiceConfig2W(service, 5, ref mode));
                IntPtr privileges = Marshal.StringToHGlobalUni("SeChangeNotifyPrivilege\0");
                try { Check(ChangeServiceConfig2W(service, 6, ref privileges)); }
                finally { Marshal.FreeHGlobal(privileges); }
                reader = ReaderSid();
                using (var parameters = Registry.LocalMachine.CreateSubKey(Key + @"\Parameters"))
                {
                    parameters.SetValue("ReaderImageSha256", Fingerprint());
                    parameters.SetValue("ClientSid", client.Value);
                }
                // Do this before granting start access. Failure retains no user ACE on Security.
                UpdateChannel(reader, true, ref grantAttempted);
                var access = new RawSecurityDescriptor("D:(D;;0x14;;;NU)(A;;0xf01ff;;;SY)(A;;0xf01ff;;;BA)(A;;0x14;;;" + client.Value + ")");
                var bytes = new byte[access.BinaryLength];
                access.GetBinaryForm(bytes, 0);
                Check(SetServiceObjectSecurity(service, 4 /* DACL */, bytes));
            }
            catch
            {
                // A failed rollback leaves the protected service registration intact for
                // a retry if its SID may still be in the channel descriptor.
                if (grantAttempted) UpdateChannel(reader, false, ref grantAttempted);
                if (service != null && !service.IsInvalid) Check(DeleteService(service));
                if (fileCreated) File.Delete(Image);
                Directory.Delete(Folder, false);
                throw;
            }
            finally { if (service != null) service.Dispose(); }
        }

        static SecurityIdentifier ReaderSid()
        {
            var sid = (SecurityIdentifier)new NTAccount("NT SERVICE", Name).Translate(typeof(SecurityIdentifier));
            if (!sid.Value.StartsWith("S-1-5-80-", StringComparison.Ordinal)) throw new Conflict();
            return sid;
        }

        // Change only our exact read-only ACE. Preserve other principals, deny rules,
        // owner, group and any policy changes made since this reader was installed.
        internal static string EditGrant(string sddl, SecurityIdentifier sid, bool add)
        {
            if (String.IsNullOrWhiteSpace(sddl)) throw new Conflict();
            var descriptor = new RawSecurityDescriptor(sddl);
            var dacl = descriptor.DiscretionaryAcl;
            if (dacl == null) throw new Conflict();
            int found = -1, insert = dacl.Count;
            for (int i = 0; i < dacl.Count; i++)
            {
                if (dacl[i].IsInherited) insert = Math.Min(i, insert);
                var entry = dacl[i] as KnownAce;
                if (entry == null || entry.SecurityIdentifier != sid) continue;
                var existing = entry as CommonAce;
                if (add || found != -1 || existing == null || existing.AceFlags != AceFlags.None ||
                    existing.AceQualifier != AceQualifier.AccessAllowed || existing.IsCallback || existing.AccessMask != 1)
                    throw new Conflict();
                found = i;
            }
            if (add) dacl.InsertAce(insert, new CommonAce(AceFlags.None, AceQualifier.AccessAllowed, 1, sid, false, null));
            else if (found >= 0) dacl.RemoveAce(found);
            else return null;
            return descriptor.GetSddlForm(AccessControlSections.All);
        }

        static void UpdateChannel(SecurityIdentifier reader, bool add, ref bool attempted)
        {
            using (var channel = new EventLogConfiguration("Security"))
            {
                string updated = EditGrant(channel.SecurityDescriptor, reader, add);
                if (updated == null) return;
                attempted = true;
                channel.SecurityDescriptor = updated;
                channel.SaveChanges();
            }
            using (var verify = new EventLogConfiguration("Security"))
            {
                bool present = EditGrant(verify.SecurityDescriptor, reader, false) != null;
                if (present != add) throw new Conflict();
            }
        }

        static void Remove(Handle scm, SecurityIdentifier client)
        {
            const int delete = 0x10000, queryStatus = 4, changeConfig = 2;
            using (var service = OpenServiceW(scm, Name, delete | queryStatus | changeConfig))
            {
                if (service.IsInvalid) throw new Conflict();
                CheckProtected(new DirectoryInfo(Folder), false);
                CheckProtected(new FileInfo(Image), false);
                using (var key = Registry.LocalMachine.OpenSubKey(Key))
                using (var parameters = key == null ? null : key.OpenSubKey("Parameters"))
                {
                    if (parameters == null || !client.Value.Equals(parameters.GetValue("ClientSid")) ||
                        !Command.Equals(key.GetValue("ImagePath")) || !Account.Equals(key.GetValue("ObjectName")) ||
                        !Title.Equals(key.GetValue("DisplayName")) || !Fingerprint().Equals(parameters.GetValue("ReaderImageSha256")) ||
                        Directory.GetFileSystemEntries(Folder).Length != 1) throw new Conflict();
                }
                // Block new reads during removal. Never kill a process or act on
                // an unrelated path. Restore demand start on a busy/failed removal.
                SecurityIdentifier reader = ReaderSid();
                SetStart(service, 4 /* disabled */);
                bool deleted = false;
                try
                {
                    // The service exits after eight idle seconds. Give the last read
                    // time to finish even if removal follows it immediately.
                    for (int n = 0; ; n++)
                    {
                        Status status;
                        Check(QueryServiceStatus(service, out status));
                        if (status.State == 1 /* stopped */) break;
                        if (n == 60)
                            throw new InvalidOperationException(T("ログ取得の終了後にもう一度お試しください。",
                                "A read is still in progress. Try again when it finishes."));
                        System.Threading.Thread.Sleep(200);
                    }
                    bool attempted = false;
                    UpdateChannel(reader, false, ref attempted);
                    Check(DeleteService(service));
                    deleted = true;
                }
                finally { if (!deleted) SetStart(service, 3); }
            }
            File.Delete(Image);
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
        [DllImport("advapi32.dll", SetLastError = true, ExactSpelling = true)]
        static extern bool ChangeServiceConfig2W(Handle service, int level, ref int value);
        [DllImport("advapi32.dll", SetLastError = true, ExactSpelling = true)]
        static extern bool ChangeServiceConfig2W(Handle service, int level, ref IntPtr value);
        [DllImport("advapi32.dll", SetLastError = true)]
        static extern bool SetServiceObjectSecurity(Handle service, int information, byte[] descriptor);
        [DllImport("advapi32.dll", SetLastError = true)]
        static extern bool QueryServiceStatus(Handle service, out Status status);
        [DllImport("advapi32.dll", SetLastError = true)]
        static extern bool DeleteService(Handle service);
        [DllImport("advapi32.dll", SetLastError = true)]
        static extern bool CloseServiceHandle(IntPtr handle);
    }
}
