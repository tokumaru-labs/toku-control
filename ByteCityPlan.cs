using System.IO;
using System.IO.Compression;
using System.Text.Json;

namespace TokuControl;

internal sealed record CityLot(DiskItem Item, int Block, int Slot, int Variant, int Band)
{
    internal string Kind => Item.Building.Code;
    internal int Annex { get; set; } = -1;
    internal string Venue => Item.Building.VenueAt(Annex);
    internal string Description => Item.Building.DescriptionAt(Annex);
    internal int Rank { get; set; }
    internal int District => Block%6;
    internal int[] Location => ByteCityPlan.Atlas.positions[District][Slot];
    internal int Number => Location[2];
    internal int[] Center => ByteCityPlan.Atlas.centers[District];
    internal int X => Center[0]+Location[0];
    internal int Y => Center[1]+Location[1];
    internal double PlateX => Center[0]+(Number-8.5)*18;
    internal double PlateY => Center[1]+80-Math.Abs(Number-8.5)*9;
    internal string Address => ByteCityPlan.Letter(Block)+"-"+Number.ToString("00");
}

// The map and the index reference the scan's own DiskItems. Full paths are
// never persisted. Rescanning the same root reserves surviving addresses first.
internal sealed class ByteCityPlan
{
    // Drawing a city needs a bounded address book, not an arbitrary prefix of
    // the scan. All entries remain in their original COMMANDER folders.
    internal const int LotLimit = 8192;
    internal sealed record SampleFile(string group,string relative,long bytes,string kind,int slot,int variant);
    internal sealed record Layout(long[] steps,int[][] centers,int[][][] positions,SampleFile[] sample,
        Dictionary<string,string> extensions);
    internal static Stream OpenArt() => typeof(ByteCityPlan).Assembly.GetManifestResourceStream("TokuControl.Assets.ByteCity.zip")!;
    static Layout ReadLayout()
    {
        using var archive=new ZipArchive(OpenArt(),ZipArchiveMode.Read);
        using var stream=archive.GetEntry("atlas.json")!.Open();
        return JsonSerializer.Deserialize<Layout>(stream)!;
    }
    internal static readonly Layout Atlas=ReadLayout();
    internal static string Letter(int n) => (n<26?"":Letter(n/26-1))+(char)('A'+n%26);

    internal sealed class Block(int id,DiskItem group)
    {
        internal readonly int Id=id;
        internal readonly DiskItem Group=group;
        internal readonly List<CityLot> Lots=[];
        internal string Label => Letter(Id)+"  "+Group.Name;
        internal int Index;
        internal int Used;
    }

    internal readonly Dictionary<DiskItem,CityLot> Files=[];
    internal readonly Dictionary<DiskItem,CityLot> First=[];
    internal readonly Dictionary<int,Block> Blocks=[];
    internal readonly CityLot[] Ranking;
    internal readonly Block[] Districts;
    internal readonly DiskSnapshot Source;
    readonly Dictionary<string,CityLot> retained=new(StringComparer.Ordinal);

    internal static DiskSnapshot Demo()
    {
        var root=new DiskItem(@"D:\",null,true);
        foreach (var group in Atlas.sample.GroupBy(s=>s.group))
        {
            var district=root.AddFolder(group.Key);
            foreach (var file in group)
            {
                string[] parts=file.relative.Split('/');
                var folder=district;
                foreach (var part in parts.SkipLast(1))
                    folder=folder.Children.FirstOrDefault(d=>d.Folder && d.Name==part)??folder.AddFolder(part);
                folder.AddFile(parts[^1],file.bytes,sampleType:CityBuilding.FromCode(file.kind));
            }
        }
        static void Finish(DiskItem folder)
        {
            foreach (var child in folder.Children.Where(i=>i.Folder)) Finish(child);
            folder.Finish();
        }
        Finish(root);
        return new(root,0,true);
    }

    static IEnumerable<(DiskItem File,DiskItem District)> LargestFiles(DiskItem root,CancellationToken token)
    {
        var best = new PriorityQueue<(DiskItem,DiskItem),(long Bytes,long Tie)>();
        var pending = new Stack<(DiskItem Folder,DiskItem District)>();
        pending.Push((root, root));
        long tie = 0;
        while (pending.TryPop(out var next))
        {
            token.ThrowIfCancellationRequested();
            foreach (var child in next.Folder.Children)
            {
                token.ThrowIfCancellationRequested();
                // Children are sorted by size. No file below a smaller folder
                // can exceed the folder total. Keep the first equal-size file.
                if (best.Count == LotLimit && best.TryPeek(out _,out var smallest) && child.Bytes <= smallest.Bytes) break;
                if (child.Folder)
                {
                    pending.Push((child, next.Folder == root ? child : next.District));
                    continue;
                }
                if (best.Count == LotLimit) best.Dequeue();
                best.Enqueue((child, next.District), (child.Bytes, --tie));
            }
        }
        return best.UnorderedItems.Select(pair => pair.Element);
    }

    internal ByteCityPlan(DiskSnapshot source,ByteCityPlan? previous=null,CancellationToken token=default,
        DiskDelta? delta=null)
    {
        Source=source;
        var root=source.Root;
        var prior=previous?.Source.Root.Name==root.Name && !source.Demo && !previous.Source.Demo ? previous.retained : null;
        var queue=new List<(DiskItem item,DiskItem group,string path)>();
        var groups=new Dictionary<DiskItem,List<Block>>();
        void Add(DiskItem file, DiskItem district, string path, int id, int slot, int variant)
        {
            if (!Blocks.TryGetValue(id,out var block))
            {
                Blocks[id]=block=new(id,district);
                if (!groups.TryGetValue(district,out var group)) groups[district]=group=[];
                group.Add(block);
            }
            var lot=new CityLot(file,id,slot,variant,Array.FindLastIndex(Atlas.steps,n=>n<=file.Bytes));
            block.Used|=1<<slot; block.Lots.Add(lot);
            Files.Add(file,lot); retained.Add(path,lot);
        }
        var demo=source.Demo?Atlas.sample.ToDictionary(s=>s.group+"/"+s.relative):null;
        foreach (var (child,district) in LargestFiles(root,token))
        {
            token.ThrowIfCancellationRequested();
            string key=child.FullPath[root.Name.Length..].TrimStart('\\').Replace('\\','/');
            if (demo!=null && demo.TryGetValue(key,out var sample))
                Add(child,district,key,Array.FindIndex(Atlas.sample,s=>s.group==sample.group)/16,
                    sample.slot,sample.variant);
            else if (prior!=null && prior.TryGetValue(key,out var existing))
                Add(child,district,key,existing.Block,existing.Slot,existing.Variant);
            else queue.Add((child,district,key));
        }
        int cursor=0;
        var free=groups.ToDictionary(x=>x.Key,x=>new Queue<Block>(x.Value.Where(b=>b.Lots.Count<16).OrderBy(b=>b.Id)));
        foreach (var (item,district,key) in queue.OrderBy(q=>q.group.Name,StringComparer.Ordinal).ThenBy(q=>q.path,StringComparer.Ordinal))
        {
            token.ThrowIfCancellationRequested();
            if (!free.TryGetValue(district,out var available)) free[district]=available=new();
            if (!available.TryPeek(out var block))
            {
                while (Blocks.ContainsKey(cursor)) cursor++;
                Add(item,district,key,cursor,0,cursor%4);
                available.Enqueue(Blocks[cursor++]);
                continue;
            }
            int j=0;
            while ((block.Used & (1<<j))!=0) j++;
            Add(item,district,key,block.Id,j,(j+block.Id)%4);
            if (block.Lots.Count==16) available.Dequeue();
        }
        Districts=Blocks.Values.OrderBy(b=>b.Id).ToArray();
        for (int i=0;i<Districts.Length;i++) Districts[i].Index=i;
        Ranking=Files.Values.OrderByDescending(f=>f.Item.Bytes).ThenBy(f=>f.Block).ThenBy(f=>f.Number).ToArray();
        for (int i=0;i<Ranking.Length;i++)
        {
            var lot=Ranking[i]; lot.Rank=i+1;
            // Shared branches still point at the visible tree until commit.
            for (var p=lot.Item.Parent;p!=null;p=p.Parent)
            {
                if (delta!=null) p=delta.ParentInNewTree(p);
                if (!First.TryAdd(p,lot)) break;
            }
        }
        // Every family gets a recognizable landmark, even on a block of small files.
        foreach (var block in Districts)
            foreach (var family in block.Lots.GroupBy(l => l.Kind))
            {
                int index = 0;
                foreach (var lot in family.OrderBy(l => l.Rank).Skip(1))
                    lot.Annex = index++ % 3;
            }
    }
}
