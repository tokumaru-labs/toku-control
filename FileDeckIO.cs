using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;

namespace TokuControl;

internal sealed record DeckItem(string Path, string Name, bool Folder, long Size, DateTime Modified)
{
    public string Kind => Folder ? "DIR" : System.IO.Path.GetExtension(Name).TrimStart('.').ToUpperInvariant();
    public string Date => Modified.ToString("yy/MM/dd HH:mm");
    public string Bytes => Folder ? "" : Size < 1024 ? $"{Size} B" : Size < 1048576 ? $"{Size / 1024d:N0} KB"
        : Size < 1073741824 ? $"{Size / 1048576d:N1} MB" : $"{Size / 1073741824d:N1} GB";
}

internal static class FileDeckIO
{
    public static readonly StringComparer Paths = StringComparer.OrdinalIgnoreCase;
    public static string FolderPath(string path)
    {
        if (!Path.IsPathFullyQualified(path) || path.StartsWith(@"\\?\") || path.StartsWith(@"\\.\"))
            throw new IOException("ドライブ名を含むフォルダーのフルパスを指定してください。");
        return Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
    }

    public static List<DeckItem> Read(string folder, CancellationToken token)
    {
        var result = new List<DeckItem>();
        foreach (var info in new DirectoryInfo(folder).EnumerateFileSystemInfos())
        {
            token.ThrowIfCancellationRequested();
            try
            {
                if ((info.Attributes & (FileAttributes.Hidden | FileAttributes.System)) != 0) continue;
                result.Add(new(info.FullName, info.Name, info is DirectoryInfo, info is FileInfo f ? f.Length : 0, info.LastWriteTime));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { /* vanished during enumeration */ }
        }
        return result.OrderByDescending(x => x.Folder).ThenBy(x => x.Name, Paths).ToList();
    }

    public static string Child(string folder, string name)
    {
        if (string.IsNullOrWhiteSpace(name) || name.Length > 255 || name.EndsWith('.') || name.EndsWith(' ') ||
            name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 ||
            Regex.IsMatch(name, @"^(CON|PRN|AUX|NUL|CONIN\$|CONOUT\$|COM[0-9¹²³]|LPT[0-9¹²³]) *(\.|$)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant))
            throw new IOException("有効な名前を入力してください。パス・予約名・末尾のピリオドや空白は使えません。");
        return Path.Combine(FolderPath(folder), name);
    }

    static void EnsureFree(string path)
    {
        if (File.Exists(path) || Directory.Exists(path))
            throw new IOException("同名の項目があります。上書きせず中止しました。\n" + path);
    }

    // Unlike Directory.CreateDirectory, fail if someone has created the target meanwhile.
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern bool CreateDirectoryW(string path, nint attributes);
    public static void NewFolder(string parent, string name)
    {
        string path = Child(parent, name);
        EnsureFree(path);
        if (!CreateDirectoryW(path, 0)) throw new Win32Exception();
    }

    static void Verify(DeckItem source)
    {
        var attr = File.GetAttributes(source.Path);
        if (attr.HasFlag(FileAttributes.Directory) != source.Folder ||
            (attr & (FileAttributes.Hidden | FileAttributes.System)) != 0)
            throw new IOException("内容が変わりました。更新して選び直してください。");
        if (attr.HasFlag(FileAttributes.ReparsePoint) && new FileInfo(source.Path).LinkTarget != null)
            throw new IOException("リンクの操作にはエクスプローラーを使用してください。\n" + source.Path);
    }

    static void Move(DeckItem item, string to)
    {
        Verify(item);
        if (item.Folder) Directory.Move(item.Path, to);
        else File.Move(item.Path, to, overwrite: false);
    }

    public static void Rename(DeckItem item, string name)
    {
        string target = Child(Path.GetDirectoryName(item.Path)!, name);
        EnsureFree(target);
        Move(item, target);
    }

    static void CheckTarget(DeckItem source, string target)
    {
        if (!source.Folder) return;
        for (var dir = new DirectoryInfo(target); dir != null; dir = dir.Parent)
        {
            if (Paths.Equals(dir.FullName, source.Path) || dir.LinkTarget != null)
                throw new IOException("自分自身・配下のフォルダー・リンク先は転送先にできません。");
        }
    }

    static void CopyFolder(string from, string to)
    {
        // Snapshot before writing so even a short-name alias cannot recurse into a new copy.
        var pending = new Stack<string>();
        var entries = new List<(string Relative, bool Folder)>();
        pending.Push(from);
        while (pending.TryPop(out var folder))
        {
            foreach (var entry in new DirectoryInfo(folder).EnumerateFileSystemInfos())
            {
                if (entry.Attributes.HasFlag(FileAttributes.ReparsePoint))
                    throw new IOException("リンクやクラウドの特殊項目を含むフォルダーはエクスプローラーでコピーしてください。");
                entries.Add((Path.GetRelativePath(from, entry.FullName), entry is DirectoryInfo));
                if (entry is DirectoryInfo) pending.Push(entry.FullName);
            }
        }
        NewFolder(Path.GetDirectoryName(to)!, Path.GetFileName(to));
        foreach (var (relative, folder) in entries)
        {
            string target = Path.Combine(to, relative);
            if (folder) NewFolder(Path.GetDirectoryName(target)!, Path.GetFileName(target));
            else File.Copy(Path.Combine(from, relative), target, overwrite: false);
        }
    }

    public static void Transfer(DeckItem[] items, string destination, bool move)
    {
        string folder = FolderPath(destination);
        if (!Directory.Exists(folder)) throw new DirectoryNotFoundException(folder);
        var names = new HashSet<string>(Paths);
        foreach (var item in items)
        {
            Verify(item);
            if (!names.Add(item.Name)) throw new IOException("同名の項目が選択されています。");
            CheckTarget(item, folder);
            EnsureFree(Child(folder, item.Name));
            if (move && !Paths.Equals(Path.GetPathRoot(folder), Path.GetPathRoot(item.Path)))
                throw new IOException("ドライブをまたぐ移動はエクスプローラーを使用してください。");
        }
        int done = 0;
        try
        {
            foreach (var item in items)
            {
                string to = Child(folder, item.Name);
                Verify(item);
                if (move) Move(item, to);
                else if (item.Folder) CopyFolder(item.Path, to);
                else File.Copy(item.Path, to, overwrite: false);
                done++;
            }
        }
        catch (Exception e)
        {
            throw new IOException($"{done}/{items.Length} 件完了。途中まで処理された項目も確認してください。\n{e.Message}", e);
        }
    }

    // Base the decision on the actual final extension, never on the displayed TYPE column.
    // Let Windows use the default viewer. Do not suppress its own prompts.
    static bool OpensInViewer(string path) => Path.GetExtension(path).ToUpperInvariant() is
        ".JPG" or ".JPEG" or ".JFIF" or ".PNG" or ".WEBP" or ".GIF" or ".BMP" or ".TIF" or ".TIFF" or ".HEIC" or ".HEIF" or ".AVIF" or
        ".PDF" or ".TXT" or ".MD" or ".LOG" or
        ".MP3" or ".WAV" or ".FLAC" or ".M4A" or ".AAC" or ".OGG" or
        ".MP4" or ".M4V" or ".MOV" or ".MKV" or ".WEBM" or ".AVI";

    public static void OpenAssociated(string path, Func<string, bool> confirm, Action<ProcessStartInfo> launch)
    {
        var file = new FileInfo(path);
        if (!file.Exists) throw new IOException("ファイルが見つかりません。Ctrl+R で更新してください。");
        bool viewer = OpensInViewer(file.FullName);
        if (viewer && file.Attributes.HasFlag(FileAttributes.ReparsePoint))
        {
            try { viewer = file.LinkTarget == null; }
            catch (IOException) { viewer = false; }
        }
        if (!viewer && !confirm("関連付けられたアプリで開きますか？\n実行可能なファイルの場合はプログラムが起動します。\n\n" + file.FullName)) return;
        launch(new ProcessStartInfo(file.FullName) { UseShellExecute = true });
    }

    public static ProcessStartInfo Explorer(string directory)
    {
        string path = FolderPath(directory);
        if (!Directory.Exists(path)) throw new DirectoryNotFoundException("フォルダーが見つかりません。更新してください。");
        // Never shell-execute the browsed path. Give Explorer an explicitly directory-only argument.
        return new ProcessStartInfo(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe"))
        {
            UseShellExecute = false,
            ArgumentList = { Path.EndsInDirectorySeparator(path) ? path : path + Path.DirectorySeparatorChar }
        };
    }

    public static ProcessStartInfo Shell(string directory) => new()
    {
        FileName = Path.Combine(Environment.SystemDirectory, "WindowsPowerShell", "v1.0", "powershell.exe"),
        Arguments = "-NoLogo -NoProfile", WorkingDirectory = FolderPath(directory), UseShellExecute = true
    };

    public static void Recycle(DeckItem[] items, nint owner)
    {
        foreach (var item in items)
        {
            Verify(item);
            if (new DriveInfo(Path.GetPathRoot(item.Path)!).DriveType != DriveType.Fixed)
                throw new IOException("ごみ箱への移動はローカル固定ドライブだけに対応しています。");
        }
        RecycleOperation.Run(items, owner);
    }
}

// Windows owns the recycle UI, including its warning if recycling is unavailable.
// Run on the WPF STA. Never fall back to a managed permanent delete.
internal static class RecycleOperation
{
    [ComImport, Guid("947AAB5F-0A5C-4C13-B4D6-4BF7836FC9F8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IFileOperation
    {
        void Advise(nint sink, out uint cookie);
        void Unadvise(uint cookie);
        void SetOperationFlags(uint flags);
        void SetProgressMessage(nint message);
        void SetProgressDialog(nint dialog);
        void SetProperties(nint properties);
        void SetOwnerWindow(nint owner);
        void ApplyPropertiesToItem(nint item);
        void ApplyPropertiesToItems(nint items);
        void RenameItem(nint item, nint name, nint sink);
        void RenameItems(nint items, nint name);
        void MoveItem(nint item, nint folder, nint name, nint sink);
        void MoveItems(nint items, nint folder);
        void CopyItem(nint item, nint folder, nint name, nint sink);
        void CopyItems(nint items, nint folder);
        void DeleteItem(nint item, nint sink);
        void DeleteItems(nint items);
        void NewItem(nint folder, uint attributes, nint name, nint template, nint sink);
        void PerformOperations();
        void GetAnyOperationsAborted([MarshalAs(UnmanagedType.Bool)] out bool aborted);
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, PreserveSig = false)]
    static extern void SHCreateItemFromParsingName(string path, nint context, in Guid iid, out nint item);

    public static void Run(DeckItem[] items, nint owner)
    {
        var type = Type.GetTypeFromCLSID(new Guid("3AD05575-8857-4850-9277-11B85BDB8E09"), true)!;
        var operation = (IFileOperation)Activator.CreateInstance(type)!;
        try
        {
            operation.SetOwnerWindow(owner);
            const uint recycleOnDelete = 0x80000, wantNukeWarning = 0x4000, addUndoRecord = 0x20000000;
            operation.SetOperationFlags(recycleOnDelete | wantNukeWarning | addUndoRecord);
            var iid = new Guid("43826D1E-E718-42EE-BC55-A1E261C37BFE");
            foreach (var item in items)
            {
                SHCreateItemFromParsingName(item.Path, 0, in iid, out var shellItem);
                try { operation.DeleteItem(shellItem, 0); }
                finally { Marshal.Release(shellItem); }
            }
            operation.PerformOperations();
            operation.GetAnyOperationsAborted(out var aborted);
            if (aborted) throw new IOException("一部または全部の処理がキャンセルされました。内容を確認してください。");
        }
        finally { Marshal.FinalReleaseComObject(operation); }
    }
}
