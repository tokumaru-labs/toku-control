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

internal sealed record TransferConflict(DeckItem Item, string Suggestion, int Number, int Count, string? Problem);
// A null decision cancels the batch. A null name skips just the conflicting item.
internal sealed record ConflictDecision(string? SaveAs, bool ApplyToAll = false);
internal sealed record TransferResult(int Completed, int Skipped, int Renamed);

internal static class FileDeckIO
{
    public static readonly StringComparer Paths = StringComparer.OrdinalIgnoreCase;
    public static string FolderPath(string path)
    {
        if (!Path.IsPathFullyQualified(path) || path.StartsWith(@"\\?\") || path.StartsWith(@"\\.\"))
            throw new IOException(UiLang.T("ドライブ名を含むフォルダーのフルパスを指定してください。", "Enter a full folder path including the drive letter."));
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
            throw new IOException(UiLang.T("有効な名前を入力してください。パス・予約名・末尾のピリオドや空白は使えません。", "Enter a valid name. Avoid paths, reserved names, trailing periods or spaces."));
        return Path.Combine(FolderPath(folder), name);
    }

    static bool Taken(string path) => File.Exists(path) || Directory.Exists(path);

    static void EnsureFree(string path)
    {
        if (Taken(path))
            throw new IOException(UiLang.T("同名の項目があります。上書きせず中止しました。\n", "An item with that name already exists. Stopped without overwriting.\n") + path);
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
            throw new IOException(UiLang.T("内容が変わりました。更新して選び直してください。", "Contents changed. Refresh and select again."));
        if (attr.HasFlag(FileAttributes.ReparsePoint) && new FileInfo(source.Path).LinkTarget != null)
            throw new IOException(UiLang.T("リンクの操作にはエクスプローラーを使用してください。\n", "Use File Explorer to work with links.\n") + source.Path);
    }

    internal static string[] ClipboardPaths(DeckItem[] items)
    {
        foreach(var item in items) Verify(item);
        return items.Select(x=>x.Path).ToArray();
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
                throw new IOException(UiLang.T("自分自身・配下のフォルダー・リンク先は転送先にできません。", "The destination cannot be the source, one of its subfolders or a link target."));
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
                    throw new IOException(UiLang.T("リンクやクラウドの特殊項目を含むフォルダーはエクスプローラーでコピーしてください。", "Use File Explorer to copy folders containing links or special cloud items."));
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

    static string SuggestName(DeckItem item, string folder, HashSet<string> reserved)
    {
        string ext = item.Folder ? "" : Path.GetExtension(item.Name);
        if (ext.Length == item.Name.Length) ext = ""; // .gitignore
        string stem = item.Name[..(item.Name.Length - ext.Length)];
        for (int n = 2; ; n++)
        {
            string suffix = $" ({n})" + ext;
            int length = Math.Min(stem.Length, 255 - suffix.Length);
            if (length > 0 && char.IsHighSurrogate(stem[length - 1])) length--;
            if (length <= 0) return ""; // Let the user supply a shorter name or skip.
            string name = stem[..length] + suffix;
            if (!reserved.Contains(name) && !Taken(Child(folder, name))) return name;
        }
    }

    public static TransferResult? Transfer(DeckItem[] items, string destination, bool move,
        Func<TransferConflict, ConflictDecision?>? resolve = null)
    {
        string folder = FolderPath(destination);
        if (!Directory.Exists(folder)) throw new DirectoryNotFoundException(folder);
        var names = new HashSet<string>(Paths);
        var conflicts = new HashSet<string>(Paths);
        foreach (var item in items)
        {
            Verify(item);
            if (!names.Add(item.Name)) throw new IOException(UiLang.T("同名の項目が選択されています。", "Multiple selected items have the same name."));
            CheckTarget(item, folder);
            string target = Child(folder, item.Name);
            if (resolve == null) EnsureFree(target);
            else if (Taken(target)) conflicts.Add(item.Name);
            if (move && !Paths.Equals(Path.GetPathRoot(folder), Path.GetPathRoot(item.Path)))
                throw new IOException(UiLang.T("ドライブをまたぐ移動はエクスプローラーを使用してください。", "Use File Explorer to move items between drives."));
        }

        // Reserve even later items' original names. Finish all prompts before the first write.
        var plan = new List<(DeckItem Item, string Target)>();
        int number = 0, renamed = 0;
        bool skipRest = false, renameRest = false;
        foreach (var item in items)
        {
            if (!conflicts.Contains(item.Name))
            {
                plan.Add((item, Child(folder, item.Name)));
                continue;
            }
            if (skipRest) continue;
            number++;
            string? problem = null;
            while (true)
            {
                string suggestion = SuggestName(item, folder, names);
                var decision = renameRest && suggestion.Length > 0 ? new ConflictDecision(suggestion, true)
                    : resolve!(new(item, suggestion, number, conflicts.Count, problem));
                if (decision == null) return null;
                if (decision.SaveAs is not string name)
                {
                    skipRest = decision.ApplyToAll;
                    break;
                }
                try
                {
                    string target = Child(folder, name);
                    if (names.Contains(name) || Taken(target))
                        throw new IOException(UiLang.T("その名前は使用済みです。別の名前を入力してください。", "That name is in use. Choose another name."));
                    names.Add(name);
                    plan.Add((item, target));
                    renamed++;
                    renameRest = decision.ApplyToAll;
                    break;
                }
                catch (IOException e) { problem = e.Message; renameRest = false; }
            }
        }

        // A destination or source may have changed while a dialog was open.
        foreach (var (item, to) in plan)
        {
            Verify(item);
            CheckTarget(item, folder);
            EnsureFree(to);
        }
        int done = 0;
        try
        {
            foreach (var (item, to) in plan)
            {
                Verify(item);
                if (move) Move(item, to);
                else if (item.Folder) CopyFolder(item.Path, to);
                else File.Copy(item.Path, to, overwrite: false);
                done++;
            }
            return new(done, items.Length - done, renamed);
        }
        catch (Exception e)
        {
            throw new IOException((UiLang.En ? $"{done}/{plan.Count} completed. Check for partially processed items too.\n{e.Message}" : $"{done}/{plan.Count} 件完了。途中まで処理された項目も確認してください。\n{e.Message}"), e);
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
        if (!file.Exists) throw new IOException(UiLang.T("ファイルが見つかりません。Ctrl+R で更新してください。", "File not found. Press Ctrl+R to refresh."));
        bool viewer = OpensInViewer(file.FullName);
        if (viewer && file.Attributes.HasFlag(FileAttributes.ReparsePoint))
        {
            try { viewer = file.LinkTarget == null; }
            catch (IOException) { viewer = false; }
        }
        if (!viewer && !confirm(UiLang.T("関連付けられたアプリで開きますか？\n実行可能なファイルの場合はプログラムが起動します。\n\n", "Open in the associated app?\nIf this file is executable, a program will run.\n\n") + file.FullName)) return;
        launch(new ProcessStartInfo(file.FullName) { UseShellExecute = true });
    }

    public static ProcessStartInfo Explorer(string directory)
    {
        string path = FolderPath(directory);
        if (!Directory.Exists(path)) throw new DirectoryNotFoundException(UiLang.T("フォルダーが見つかりません。更新してください。", "Folder not found. Refresh the view."));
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
                throw new IOException(UiLang.T("ごみ箱への移動はローカル固定ドライブだけに対応しています。", "Only local fixed drives support moving items to the Recycle Bin."));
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
            if (aborted) throw new IOException(UiLang.T("一部または全部の処理がキャンセルされました。内容を確認してください。", "Some or all operations were cancelled. Check the results."));
        }
        finally { Marshal.FinalReleaseComObject(operation); }
    }
}
