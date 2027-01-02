using System.IO;
using System.IO.Enumeration;

namespace TokuControl;

// An in-memory snapshot. A map segment and its commander's row share the same
// object, even when multiple directories have the same leaf name.
internal sealed class DiskItem(string name, DiskItem? parent, bool folder)
{
    public string Name { get; } = name;
    public DiskItem? Parent { get; private set; } = parent;
    // Only directories need a list. Keep one name per entry and derive paths
    // on demand, including for very deep folders.
    sealed class Contents : List<DiskItem>
    {
        internal long Skipped, Unreadable;
    }
    readonly Contents? children = folder ? new() : null;
    internal long Skipped => children?.Skipped ?? 0;
    internal long Unreadable => children?.Unreadable ?? 0;
    internal void Skip(bool unreadable=false)
    {
        children!.Skipped++;
        if (unreadable) children.Unreadable++;
    }
    internal void IncludeExclusions(DiskItem dir)
    {
        children!.Skipped+=dir.Skipped;
        children.Unreadable+=dir.Unreadable;
    }
    public bool Folder => children != null;
    public string FullPath
    {
        get
        {
            if (Parent == null) return Name;
            var parts = new Stack<string>();
            for (DiskItem? item=this; item != null; item=item.Parent) parts.Push(item.Name);
            return Path.Join(parts.ToArray());
        }
    }
    public long Bytes { get; private set; }
    public DateTime CreatedUtc { get; init; }
    public DateTime WrittenUtc { get; internal set; }
    public long Files { get; private set; }
    public int Rank { get; private set; }
    internal bool InGameArea { get; } = folder && CityBuilding.GameArea(name,parent);
    internal CityBuilding Building { get; private set; } = CityBuilding.Other;
    // Keep the complete mix for heterogeneous folders. Propagating only
    // each child's winning type can give the wrong winner at the next level.
    long[]? mix;
    internal long LeadingBytes => mix?.Max() ?? Bytes;
    // The two smaller storefronts share their folder's target. Read just the
    // bounded histogram from the completed scan, never walk its files on hover.
    internal CityBuilding[] CompanionTypes() => mix == null ? [] : CityBuilding.All
        .Where(kind=>kind!=Building && mix[kind.Slot]>0)
        .OrderByDescending(kind=>mix[kind.Slot]).Take(2).ToArray();
    public List<DiskItem> Children => children ?? throw new InvalidOperationException("Expected a folder");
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
    public void AddFile(string label, long bytes, DateTime createdUtc = default, DateTime writtenUtc = default,
        CityBuilding? sampleType = null) =>
        Children.Add(new DiskItem(label, this, false) { Bytes = bytes, Files = 1, CreatedUtc = createdUtc,
            WrittenUtc = writtenUtc, Building = sampleType ?? CityBuilding.ForFile(label,InGameArea) });

    // A live scan can reference whole unmodified subtrees. Do not change
    // their parent/rank until the UI accepts the new snapshot.
    internal void BindDirectories()
    {
        for (int i=0;i<Directories.Length;i++)
        {
            Directories[i].Parent=this;
            Directories[i].Rank=i+1;
        }
    }

    public void Finish(bool deferBinding=false)
    {
        Children.Sort(static (a, b) =>
        {
            int order = b.Bytes.CompareTo(a.Bytes);
            if (order != 0) return order;
            order = StringComparer.OrdinalIgnoreCase.Compare(a.Name, b.Name);
            return order != 0 ? order : StringComparer.Ordinal.Compare(a.Name, b.Name);
        });
        Directories = Children.Where(child => child.Folder).ToArray();
        if (!deferBinding) BindDirectories();
        Span<long> sizes = stackalloc long[CityBuilding.All.Length];
        sizes.Clear();
        Bytes = Files = 0;
        foreach (var child in Children)
        {
            Bytes = checked(Bytes + child.Bytes);
            Files = checked(Files + child.Files);
            if (child.mix == null) sizes[child.Building.Slot] += child.Bytes;
            else for (int i=0;i<sizes.Length;i++) sizes[i] += child.mix[i];
        }
        Building = CityBuilding.Other;
        long largest = 0;
        for (int i=0;i<sizes.Length;i++)
        {
            if (sizes[i] > largest) { largest = sizes[i]; Building = CityBuilding.All[i]; }
            else if (sizes[i] == largest && largest > 0) Building = CityBuilding.Mixed;
        }
        mix = largest < Bytes ? sizes.ToArray() : null;
    }
}

internal sealed record DriveUsage(string Drive, long Total, long Free)
{
    internal long Used => Total - Free;
    internal double Percent => 100d * Used / Total;

    internal static DriveUsage? Read(string folder)
    {
        try
        {
            var drive = new DriveInfo(Path.GetPathRoot(folder)!);
            long total = drive.TotalSize, free = drive.TotalFreeSpace;
            return total > 0 && free >= 0 && free <= total ? new(drive.Name[..2],total,free) : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }
    }
}

internal sealed record DiskSnapshot(DiskItem Root, long Skipped, bool Demo = false)
{
    internal string? ScanVolumeId { get; init; }
    internal DriveUsage? Volume { get; init; }
    internal long Unreadable { get; init; }

    public static DiskSnapshot Sample()
    {
        var root = new DiskItem(@"D:\", null, true);
        void Add(string area, params (string Name, int GB)[] parts)
        {
            var dir = root.AddFolder(area);
            foreach (var (name, gb) in parts)
            {
                var child = dir.AddFolder(name);
                string kind = area switch
                {
                    "Games" => "game", "Videos" => "video", "Documents" => "document", "Cache" => "cache",
                    "Projects" => name == "Build" ? "app" : name == "Assets" ? "image" : "code",
                    _ => name == "Setup" ? "app" : name == "Media" ? "video" : "archive"
                };
                child.AddFile(name + ".bin", gb * 1_000_000_000L, sampleType: CityBuilding.FromCode(kind));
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
        root.Finish(); return new(root, 0, true);
    }

    internal static DirectoryInfo LocalFolder(string path)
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

    public static DiskSnapshot Read(string path, CancellationToken token) => Scan(path, token, null);

    // Avoid allocating a FileInfo and a full path per file on large volumes.
    internal readonly record struct Entry(string Name, FileAttributes Attributes, long Bytes = 0,
        DateTime CreatedUtc = default, DateTime WrittenUtc = default);

    static IEnumerable<Entry> Entries(string path) => new FileSystemEnumerable<Entry>(path,
        static (ref FileSystemEntry e) => new Entry(e.FileName.ToString(), e.Attributes, e.Length,
            e.CreationTimeUtc.UtcDateTime, e.LastWriteTimeUtc.UtcDateTime),
        new EnumerationOptions { AttributesToSkip = 0, IgnoreInaccessible = false });

    internal static DiskSnapshot Scan(string path, CancellationToken token, IProgress<long>? progress,
        Func<string, IEnumerable<Entry>>? enumerate = null, DiskDelta? delta = null)
    {
        token.ThrowIfCancellationRequested();
        enumerate ??= Entries;
        var start = LocalFolder(path);
        const FileAttributes skip = FileAttributes.ReparsePoint | FileAttributes.Offline;
        var root = new DiskItem(start.FullName, null, true)
            { CreatedUtc=start.CreationTimeUtc, WrittenUtc=start.LastWriteTimeUtc };
        long seen = 0;
        var reuse=delta?.Start(root);
        // Finish each directory after its children. No call-stack depth limit
        // and only one open directory enumerator, even for a whole drive.
        var pending = new Stack<(DiskItem Item, bool Finish, DiskDelta.Branch? Reuse)>();
        pending.Push((root, false, reuse));
        while (pending.TryPop(out var step))
        {
            token.ThrowIfCancellationRequested();
            var item = step.Item;
            if (step.Finish)
            {
                item.Finish(step.Reuse!=null);
                foreach (var dir in item.Directories)
                    item.IncludeExclusions(dir);
                step.Reuse?.Complete(item,token);
                continue;
            }
            pending.Push((item, true, step.Reuse));
            try
            {
                // Re-read attributes just before enumerating. No file streams,
                // shell extensions, NTFS journal or elevated access required.
                var folder = item.FullPath;
                if ((File.GetAttributes(folder) & skip) != 0)
                {
                    if (item == root) throw DiskTarget.Changed();
                    item.Skip(); continue;
                }
                foreach (var entry in enumerate(folder))
                {
                    token.ThrowIfCancellationRequested();
                    if (++seen % 4096 == 0) progress?.Report(seen);
                    if ((entry.Attributes & skip) != 0) { item.Skip(); continue; }
                    if ((entry.Attributes & FileAttributes.Directory) != 0)
                    {
                        if (step.Reuse?.Keep(item,entry)==true) continue;
                        var child=item.AddFolder(entry.Name, entry.CreatedUtc, entry.WrittenUtc);
                        pending.Push((child,false,step.Reuse?.Descend(child)));
                    }
                    else item.AddFile(entry.Name, entry.Bytes, entry.CreatedUtc, entry.WrittenUtc);
                }
            }
            catch (Exception ex) when (item != root && ex is (IOException or UnauthorizedAccessException)) { item.Skip(true); }
        }
        token.ThrowIfCancellationRequested();
        return new(root, root.Skipped) { Unreadable = root.Unreadable, Volume = DriveUsage.Read(root.Name) };
    }
}
