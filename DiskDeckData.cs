using System.IO;

namespace TokuControl;

// An in-memory snapshot. A map segment and its commander's row share the same
// object, even when multiple directories have the same leaf name.
internal sealed class DiskItem(string name, DiskItem? parent, bool folder)
{
    public string Name { get; } = name;
    public DiskItem? Parent { get; } = parent;
    public bool Folder { get; } = folder;
    public string FullPath => Parent == null ? Name : Path.Combine(Parent.FullPath, Name);
    public long Bytes { get; private set; }
    public DateTime CreatedUtc { get; init; }
    public DateTime WrittenUtc { get; init; }
    public int Files { get; private set; }
    public int Rank { get; private set; }
    public List<DiskItem> Children { get; } = [];
    public DiskItem[] Directories { get; private set; } = [];

    public string Size => FormatBytes(Bytes);

    public static string FormatBytes(long bytes)
    {
        // Logical bytes, decimal units. Never infer occupied space from file length.
        string[] units = ["B", "KB", "MB", "GB", "TB", "PB", "EB"];
        int i = 0; double n = bytes;
        while (n >= 1000 && i + 1 < units.Length) { n /= 1000; i++; }
        return $"{n:0.##} {units[i]}";
    }

    public DiskItem AddFolder(string label, DateTime createdUtc = default, DateTime writtenUtc = default)
    {
        var item = new DiskItem(label, this, true) { CreatedUtc = createdUtc, WrittenUtc = writtenUtc };
        Children.Add(item); return item;
    }
    public void AddFile(string label, long bytes, DateTime createdUtc = default, DateTime writtenUtc = default) =>
        Children.Add(new DiskItem(label, this, false) { Bytes = bytes, Files = 1, CreatedUtc = createdUtc, WrittenUtc = writtenUtc });

    public void Finish()
    {
        Children.Sort((a, b) =>
        {
            int order = b.Bytes.CompareTo(a.Bytes);
            return order != 0 ? order : StringComparer.OrdinalIgnoreCase.Compare(a.Name, b.Name);
        });
        Directories = Children.Where(child => child.Folder).ToArray();
        for (int i = 0; i < Directories.Length; i++) Directories[i].Rank = i + 1;
        Bytes = Children.Sum(child => child.Bytes);
        Files = Children.Sum(child => child.Files);
    }
}

internal sealed record DiskSnapshot(DiskItem Root, int Skipped, bool Limited, bool Demo = false)
{
    internal string? ScanVolumeId { get; init; }

    public static DiskSnapshot Sample()
    {
        var root = new DiskItem(@"D:\", null, true);
        void Add(string area, params (string Name, int GB)[] parts)
        {
            var dir = root.AddFolder(area);
            foreach (var (name, gb) in parts)
            {
                var child = dir.AddFolder(name);
                child.AddFile(name + ".bin", gb * 1_000_000_000L);
                child.Finish();
            }
            dir.Finish();
        }
        Add("Games", ("RPG", 82), ("Racing", 42), ("Arcade", 20));
        Add("Videos", ("Capture", 53), ("Clips", 24), ("Exports", 11));
        Add("Projects", ("Source", 29), ("Build", 19), ("Assets", 12));
        Add("Documents", ("PDF", 26), ("Notes", 12), ("Office", 6));
        Add("Downloads", ("Archives", 19), ("Media", 10), ("Setup", 7));
        Add("Cache", ("VideoEdit", 18), ("Browser", 7), ("Other", 3));
        root.Finish(); return new(root, 0, false, true);
    }

    static DirectoryInfo LocalFolder(string path)
    {
        string full = FileDeckIO.FolderPath(path);
        if (full.StartsWith(@"\\") || new DriveInfo(full[..1]).DriveType is not (DriveType.Fixed or DriveType.Removable))
            throw new IOException(UiLang.T("ローカルのフォルダーを選んでください。", "Choose a local folder."));
        const FileAttributes skip = FileAttributes.ReparsePoint | FileAttributes.Offline;
        var start = new DirectoryInfo(full);
        var chain = new Stack<DirectoryInfo>();
        for (DirectoryInfo? d = start; d != null; d = d.Parent) chain.Push(d);
        foreach (var dir in chain)
            if ((File.GetAttributes(dir.FullName) & skip) != 0)
                throw new IOException(UiLang.T("リンク・オフラインのフォルダーは対象外です。", "Linked or offline folders are not scanned."));
        if (!start.Exists) throw new DirectoryNotFoundException(full);
        return start;
    }

    public static bool CanOpen(string path)
    {
        try { return LocalFolder(path).Exists; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException) { return false; }
    }

    public static DiskSnapshot Read(string path, CancellationToken token, int limit = 150_000)
    {
        token.ThrowIfCancellationRequested();
        var start = LocalFolder(path);
        const FileAttributes skip = FileAttributes.ReparsePoint | FileAttributes.Offline;
        var root = new DiskItem(start.FullName, null, true)
            { CreatedUtc=start.CreationTimeUtc, WrittenUtc=start.LastWriteTimeUtc };
        int skipped = 0, seen = 0;
        bool limited = false;
        void Walk(DiskItem item, DirectoryInfo folder, int depth)
        {
            token.ThrowIfCancellationRequested();
            if (depth >= 48) { skipped++; limited = true; return; }
            try
            {
                // Re-read attributes just before enumerating. No file streams,
                // shell extensions, NTFS journal or elevated access required.
                if ((File.GetAttributes(folder.FullName) & skip) != 0) { skipped++; return; }
                foreach (var entry in folder.EnumerateFileSystemInfos())
                {
                    token.ThrowIfCancellationRequested();
                    if (++seen > limit) { limited = true; break; }
                    try
                    {
                        if ((entry.Attributes & skip) != 0) { skipped++; continue; }
                        if (entry is DirectoryInfo sub) Walk(item.AddFolder(sub.Name, sub.CreationTimeUtc, sub.LastWriteTimeUtc), sub, depth + 1);
                        else if (entry is FileInfo file) item.AddFile(file.Name, file.Length, file.CreationTimeUtc, file.LastWriteTimeUtc);
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { skipped++; }
                    if (seen > limit) break;
                }
            }
            catch (Exception ex) when (depth != 0 && ex is (IOException or UnauthorizedAccessException)) { skipped++; }
            item.Finish();
        }
        Walk(root, start, 0);
        token.ThrowIfCancellationRequested();
        return new(root, skipped, limited);
    }
}
