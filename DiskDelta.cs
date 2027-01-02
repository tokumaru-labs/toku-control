using System.IO;

namespace TokuControl;

// A bounded batch of hints, never paths to open. The scanner always descends
// through names and attributes it actually enumerated under the approved root.
internal sealed class DiskChanges
{
    internal readonly Dictionary<string,bool> Names=new(StringComparer.OrdinalIgnoreCase);
    internal bool Full { get; private set; }
    int characters;

    internal void All() { Full=true; Names.Clear(); }
    internal void Add(string? name,bool replacement)
    {
        if (Full) return;
        if (string.IsNullOrEmpty(name) || Path.IsPathRooted(name)) { All(); return; }
        if (Names.TryAdd(name,replacement)) characters+=name.Length;
        else if (replacement) Names[name]=true;
        if (Names.Count>4096 || characters>512*1024) All();
    }
}

// Re-enumerate the affected directories and their ancestors. Share untouched
// directories, including their histograms and skip counts, across the update.
// A cancelled/newer scan can abandon this entire object without any rollback.
internal sealed class DiskDelta(DiskItem prior,DiskChanges changes)
{
    readonly Dictionary<DiskItem,DiskItem> parents=[];
    readonly List<(DiskItem Folder,DateTime Written)> timestamps=[];
    internal bool Continuous { get; private set; }
    internal bool Unchanged { get; private set; }
    internal DiskItem ParentInNewTree(DiskItem old) => parents.GetValueOrDefault(old,old);
    internal bool Replaced(DiskItem item) => !changes.Full &&
        changes.Names.GetValueOrDefault(item.FullPath[prior.Name.Length..].TrimStart('\\'));
    internal void Commit()
    {
        foreach (var parent in parents.Values) parent.BindDirectories();
        foreach (var (folder,written) in timestamps) folder.WrittenUtc=written;
    }

    internal Branch? Start(DiskItem root)
    {
        if (changes.Full || prior.Name!=root.Name || prior.CreatedUtc!=root.CreatedUtc) return null;
        var entry=new Branch(this);
        foreach (var (relative,changedName) in changes.Names)
        {
            var branch=entry;
            foreach (var part in relative.Split('\\'))
            {
                if (part is "" or "." or "..") return null;
                branch=branch.Mark(part);
            }
            branch.Replace|=changedName;
        }
        Continuous=true;
        return entry.Begin(prior,root);
    }

    internal sealed class Branch(DiskDelta delta)
    {
        readonly Dictionary<string,Branch> dirty=new(StringComparer.OrdinalIgnoreCase);
        Dictionary<string,DiskItem> previous=null!;
        DiskItem original=null!;
        int slot;
        internal bool Replace;
        internal Branch Mark(string part)
        {
            if (!dirty.TryGetValue(part,out var branch)) dirty[part]=branch=new(delta);
            return branch;
        }
        internal Branch Begin(DiskItem old,DiskItem next)
        {
            original=old;
            slot=(next.Parent?.Children.Count??0)-1;
            delta.parents[old]=next;
            previous=old.Directories.ToDictionary(d=>d.Name,StringComparer.Ordinal);
            return this;
        }
        internal bool Keep(DiskItem parent,DiskSnapshot.Entry entry)
        {
            // A directory-only attribute notification is already covered by
            // the parent's fresh entry (including the offline/link checks).
            if (!previous.TryGetValue(entry.Name,out var old) ||
                (dirty.TryGetValue(entry.Name,out var hint) && (hint.Replace || hint.dirty.Count!=0 || old.Unreadable!=0)) ||
                entry.CreatedUtc!=old.CreatedUtc || entry.WrittenUtc!=old.WrittenUtc) return false;
            parent.Children.Add(old);
            return true;
        }
        internal Branch? Descend(DiskItem child)
        {
            if (!previous.TryGetValue(child.Name,out var old) || child.CreatedUtc!=old.CreatedUtc ||
                dirty.GetValueOrDefault(child.Name)?.Replace==true) return null;
            return Mark(child.Name).Begin(old,child);
        }

        // Windows can report delayed directory notifications after a copy,
        // including siblings. Fold identical branches back from the leaves
        // up so a duplicate notification cannot restart a build or clear +N.
        internal void Complete(DiskItem item,CancellationToken token)
        {
            if (original.Children.Count!=item.Children.Count ||
                original.Skipped!=item.Skipped || original.Unreadable!=item.Unreadable) return;
            for (int i=0;i<item.Children.Count;i++)
            {
                token.ThrowIfCancellationRequested();
                var old=original.Children[i];
                var child=item.Children[i];
                if (old==child) continue;
                if (old.Folder || child.Folder || old.Name!=child.Name || old.Bytes!=child.Bytes ||
                    old.CreatedUtc!=child.CreatedUtc || old.WrittenUtc!=child.WrittenUtc ||
                    dirty.GetValueOrDefault(child.Name)?.Replace==true) return;
            }
            // NTFS may publish a directory's final timestamp after its files.
            // Refresh this guard for Shell actions, without replacing the UI.
            if (original.WrittenUtc!=item.WrittenUtc) delta.timestamps.Add((original,item.WrittenUtc));
            delta.parents.Remove(original);
            if (item.Parent==null) delta.Unchanged=true;
            else item.Parent.Children[slot]=original;
        }
    }
}
