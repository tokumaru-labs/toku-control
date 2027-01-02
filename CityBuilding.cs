using System.IO;
using static TokuControl.UiLang;

namespace TokuControl;

// Slots follow the artwork's 2 x 2 sheets. Only snapshot metadata is used.
// Localized names are evaluated at display time, not on the scanner thread.
internal sealed record CityBuilding(int Slot, string Code, string Ja, string En, string VenueJa, string VenueEn)
{
    internal static readonly CityBuilding[] All =
    [
        new(0, "game",     "ゲーム", "Games",      "遊園地",       "Amusement park"),
        new(1, "video",    "動画",   "Video",      "映画館",       "Cinema"),
        new(2, "audio",    "音楽",   "Audio",      "音楽ホール",   "Concert hall"),
        new(3, "image",    "画像",   "Images",     "美術館",       "Art museum"),
        new(4, "document", "文書",   "Documents",  "図書館",       "Library"),
        new(5, "code",     "コード", "Code",       "研究所",       "Research lab"),
        new(6, "archive",  "圧縮",   "Archives",   "倉庫",         "Warehouse"),
        new(7, "app",      "アプリ", "Apps",       "工場",         "Factory"),
        new(8, "data",     "データ", "Data",       "データセンター", "Data center"),
        new(9, "cache",    "一時ファイル", "Cache", "発電所",       "Power plant"),
        new(10,"file",     "その他", "Other",      "住宅",         "House"),
        new(11,"mixed",    "同率",   "Tie",        "複合ビル",     "Mixed-use block")
    ];

    internal static CityBuilding Other => All[10];
    internal static CityBuilding Mixed => All[11];
    internal string Venue => T(VenueJa, VenueEn);
    internal string Description => T(Ja, En) + "  /  " + Venue;
    internal static CityBuilding FromCode(string code) => All.First(b => b.Code == code);

    // Keep the name and the art cell together, including the small address plates.
    internal sealed record Shop(string Sheet, int Tile, string Ja, string En);
    static readonly Dictionary<string,Shop[]> Shops = new()
    {
        ["game"] = [new("Festival",2,"カート場","Kart track"), new("Festival",0,"ゲームセンター","Arcade"),
            new("Festival",1,"サーカス","Circus")],
        ["video"] = [new("Festival",3,"撮影所","Studio"), new("Festival",4,"チケット売場","Box office"),
            new("Festival",5,"ポップコーン店","Popcorn stall")],
        ["document"] = [new("Festival",6,"本屋","Bookshop"), new("Festival",7,"学習館","Study hall"),
            new("Festival",8,"文具店","Stationery")],
        ["audio"] = [new("Town",0,"レコード店","Record shop")],
        ["image"] = [new("Town",1,"写真館","Photo studio")],
        ["code"] = [new("Town",2,"パソコン店","PC shop")],
        ["archive"] = [new("Town",3,"荷物倉庫","Depot")],
        ["app"] = [new("Town",4,"町工場","Workshop")],
        ["data"] = [new("Town",5,"サーバー室","Server room")],
        ["cache"] = [new("Town",6,"変電所","Substation"), new("Town",7,"給水塔","Water tower")],
        ["file"] = [new("Town",8,"民家","Cottage")]
    };
    internal Shop? ShopAt(int index) =>
        index>=0 && Shops.TryGetValue(Code,out var shops) ? shops[index%shops.Length] : null;
    internal string VenueAt(int index) => ShopAt(index) is { } shop ? T(shop.Ja,shop.En) : Venue;
    internal string DescriptionAt(int index) => T(Ja,En) + "  /  " + VenueAt(index);

    static readonly Dictionary<string,CityBuilding> Types = BuildTypes();
    static Dictionary<string,CityBuilding> BuildTypes()
    {
        var types = new Dictionary<string,CityBuilding>(StringComparer.OrdinalIgnoreCase);
        void Include(string code, string extensions)
        {
            var building = FromCode(code);
            foreach (var ext in extensions.Split(' ',StringSplitOptions.RemoveEmptyEntries))
                types["." + ext] = building;
        }
        foreach (var (kind,extensions) in ByteCityPlan.Atlas.extensions) Include(kind,extensions);
        Include("game","gcm wbfs rvz xci nsp gci srm vpk uasset umap ucas utoc unity3d resS rpgsave rmmzsave rxdata mcworld mcpack mcaddon litematic osu osz");
        Include("video","m2v m2t hevc asf av1 divx mk3d rmvb");
        Include("audio","aifc oga dsd dsf ape ac3 mpga mka amr wv");
        Include("image","arw orf rw2 psb clip xcf jxl apng tga exr hdr");
        Include("document","docm xlsm pptm xps mobi azw azw3 cbz cbr one onetoc2");
        Include("code","csproj sln fs vb ipynb ts bat cmd scss sass dart gd cshtml razor");
        Include("archive","tbz txz zipx jar war arj bzip2 br");
        Include("app","msixbundle appxbundle msp dll so dylib");
        Include("cache","temp part crdownload partial download");
        Include("data","db3 dbf sqlite2 sqlitedb mdb accdb arrow feather hdf5 npz gguf onnx safetensors");
        return types;
    }

    static readonly HashSet<string> GameFolders = new(StringComparer.OrdinalIgnoreCase)
    {
        "Games","SteamApps","SteamLibrary","Epic Games","XboxGames","GOG Games","ゲーム","ゲームデータ","sqpack"
    };
    static readonly HashSet<string> GamePackages = new(StringComparer.OrdinalIgnoreCase)
    {
        ".pak",".bin",".dat",".bundle",".pck",".assets",".index",".index2",".arc",".bsa",".ba2",".rpf"
    };
    internal static bool GameArea(string name, DiskItem? parent)
    {
        if (parent != null) return parent.InGameArea || GameFolders.Contains(name);
        return name.Split([Path.DirectorySeparatorChar,Path.AltDirectorySeparatorChar],StringSplitOptions.RemoveEmptyEntries).Any(GameFolders.Contains);
    }

    internal static CityBuilding ForFile(string name, bool inGameArea)
    {
        string ext = Path.GetExtension(name);
        // Ambiguous packages need folder context. Videos, music and documents
        // inside a game library still get their own buildings.
        if (inGameArea && (GamePackages.Contains(ext) ||
            ext.Length==5 && ext.StartsWith(".dat",StringComparison.OrdinalIgnoreCase) && char.IsAsciiDigit(ext[4])))
            return All[0];
        return Types.GetValueOrDefault(ext, Other);
    }
}
