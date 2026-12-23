using System.IO;
using static TokuControl.UiLang;

namespace TokuControl;

// Snapshot item identity, rather than a row index or name, links all four views.
internal sealed class DiskSelection
{
    readonly HashSet<DiskItem> items=[];
    internal IReadOnlySet<DiskItem> Items => items;
    internal int Count => items.Count;
    internal long Bytes { get; private set; }
    internal DiskItem? Lead { get; private set; }
    internal DiskItem? Anchor { get; private set; }
    internal int Revision { get; private set; }
    internal bool Contains(DiskItem item) => items.Contains(item);
    internal void Clear()
    {
        items.Clear(); Anchor=Lead=null; Bytes=0; Revision++;
    }

    internal void Replace(IEnumerable<DiskItem> members,DiskItem? lead,DiskItem? anchor)
    {
        Clear();
        foreach(var f in members) Add(f);
        if(lead!=null && Contains(lead)) Lead=lead;
        Anchor=anchor??Lead;
    }

    void Add(DiskItem item)
    {
        if(items.Add(item)) Bytes+=item.Bytes;
        Lead=item;
    }

    // Shift always grows or shrinks from the original anchor. Ctrl+Shift is additive.
    internal void Click(DiskItem item,IEnumerable<DiskItem> order,bool ctrl,bool shift)
    {
        if(shift && Anchor is { } origin && origin!=item)
        {
            var entries=order.ToArray();
            int a=Array.IndexOf(entries,origin),b=Array.IndexOf(entries,item);
            if(a>=0 && b>=0)
            {
                if(!ctrl) Clear();
                for(int i=Math.Min(a,b);i<=Math.Max(a,b);i++) Add(entries[i]);
                Lead=item; Anchor=origin; Revision++;
                return;
            }
        }
        if(!ctrl) Clear();
        if(ctrl && !shift && items.Remove(item))
        {
            Bytes-=item.Bytes;
            if(Lead==item) Lead=items.LastOrDefault();
        }
        else Add(item);
        Anchor=item; Revision++;
    }

    internal DiskItem[] Targets(DiskItem context) =>
        Contains(context)?items.ToArray():[context];

    // Do not pass a root, a parent plus its descendant, or a stale snapshot
    // to the Shell. Gather the entire set before issuing any file operation.
    internal static DeckItem[] Validate(DiskSnapshot shot,DiskItem[] targets,Func<DiskItem,DeckItem> read)
    {
        if(shot.Demo || targets.Length==0) throw DiskTarget.Changed();
        var unique=targets.ToHashSet();
        if(unique.Count!=targets.Length) throw DiskTarget.Changed();
        foreach(var item in targets)
        {
            if(item.Parent==null || DiskTarget.RootOf(item)!=shot.Root) throw DiskTarget.Changed();
            for(var p=item.Parent;p!=null;p=p.Parent)
                if(unique.Contains(p)) throw new IOException(T("フォルダーとその中の項目を同時に操作できません。",
                    "Select the folder or its contents separately."));
        }
        var result=new DeckItem[targets.Length];
        for(int i=0;i<targets.Length;i++)
        {
            var f=read(targets[i]);
            if(f.Path!=targets[i].FullPath || f.Folder!=targets[i].Folder) throw DiskTarget.Changed();
            result[i]=f;
        }
        return result;
    }
}
