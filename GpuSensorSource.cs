using System.Globalization;
using System.Runtime.InteropServices;

namespace TokuControl;

// Read the same installed display stack as Windows. Do not open device files,
// start monitoring services, change power/fan controls or load SDK binaries
// from the working directory. WDDM's Power is a percentage, never watts.
internal static class GpuSensorSource
{
    internal readonly record struct Pci(int Bus, int Device, int Function);
    internal readonly record struct Sample(uint DeciCelsius, uint Rpm, uint MaxRpm);
    internal readonly record struct Extra(int? Edge, int? Hotspot, int? Rpm, int? BoardWatts, int? ChipWatts);
    readonly record struct Card(Pci Address, uint Vendor, Sample Windows);

    internal static IReadOnlyList<SensorReading> Read()
    {
        var result = new List<SensorReading>();
        List<Card> cards;
        try { cards = Enumerate(); }
        catch (Exception e) when (Unsupported(e)) { return result; }

        Dictionary<Pci, Extra> amd = [];
        if (cards.Any(c => c.Vendor == 0x1002))
        {
            try { amd = Radeon.Read(cards); }
            catch (Exception e) when (Unsupported(e)) { } // Basic WDDM data still works.
        }
        for (int i = 0; i < cards.Count; i++)
        {
            var card = cards[i];
            string gpu = card.Vendor switch { 0x1002 => "AMD", 0x10de => "NVIDIA", 0x8086 => "Intel", _ => "GPU" };
            if (cards.Count > 1) gpu += $" #{i + 1}";
            result.AddRange(Format(gpu, card.Windows, amd.GetValueOrDefault(card.Address)));
        }
        return result;
    }

    static bool Unsupported(Exception e) => e is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException;

    internal static List<SensorReading> Format(string gpu, Sample windows, Extra extra)
    {
        var values = new List<SensorReading>();
        string name = gpu == "GPU" ? gpu : "GPU " + gpu;
        double? temp = (double?)extra.Edge ?? (windows.DeciCelsius is > 0 and <= 1500 ? windows.DeciCelsius / 10d : null);
        if (temp.HasValue)
            values.Add(new(name + UiLang.T(" / 温度", " / Temp"), temp.Value.ToString("0.#", CultureInfo.InvariantCulture) + " °C", "TEMP"));
        if (extra.Hotspot is int hot)
            values.Add(new(name + " / Hotspot", $"{hot} °C", "TEMP"));
        // Zero is valid for a fan at rest only if support was established.
        int? rpm = extra.Rpm ?? (windows.Rpm < 50000 && (windows.Rpm > 0 || windows.MaxRpm is > 0 and < 50000) ? (int)windows.Rpm : null);
        if (rpm.HasValue) values.Add(new(name + UiLang.T(" / ファン", " / Fan"), $"{rpm} RPM", "FAN"));
        if (extra.BoardWatts is int board)
            values.Add(new(name + UiLang.T(" / ボード全体", " / Board"), $"{board} W", "POWER"));
        else if (extra.ChipWatts is int chip)
            values.Add(new(name + " / ASIC", $"{chip} W", "POWER"));
        return values;
    }

    // d3dkmthk.h, win-x64. Ignore virtual aliases of the same physical GPU.
    [StructLayout(LayoutKind.Sequential)]
    struct Adapter { public uint Handle, LuidLow, LuidHigh, Sources, Preferred; }
    [StructLayout(LayoutKind.Sequential)]
    struct AdapterList { public uint Count; public nint Items; }
    [StructLayout(LayoutKind.Sequential)]
    struct Query { public uint Handle, Type; public nint Data; public uint Size; }
    [StructLayout(LayoutKind.Sequential)]
    struct Address { public uint Bus, Device, Function; }
    [StructLayout(LayoutKind.Sequential)]
    struct DeviceIds { public uint Index, Vendor, Device, SubVendor, SubSystem, Revision, BusType; }
    [StructLayout(LayoutKind.Explicit, Size = 64)]
    struct Perf { [FieldOffset(48)] public uint Rpm; [FieldOffset(56)] public uint DeciCelsius; }
    [StructLayout(LayoutKind.Explicit, Size = 40)]
    struct Caps { [FieldOffset(24)] public uint MaxRpm; }

    static T? Info<T>(uint adapter, uint type) where T : unmanaged
    {
        var data = new T[1];
        var pin = GCHandle.Alloc(data, GCHandleType.Pinned);
        try
        {
            Query q = new() { Handle = adapter, Type = type, Data = pin.AddrOfPinnedObject(), Size = (uint)Marshal.SizeOf<T>() };
            return D3DKMTQueryAdapterInfo(ref q) == 0 ? data[0] : default;
        }
        finally { pin.Free(); }
    }

    static List<Card> Enumerate()
    {
        var cards = new List<Card>();
        var items = new Adapter[64];
        var pin = GCHandle.Alloc(items, GCHandleType.Pinned);
        AdapterList list = new() { Count = (uint)items.Length, Items = pin.AddrOfPinnedObject() };
        int status;
        try { status = D3DKMTEnumAdapters2(ref list); }
        finally { pin.Free(); }
        if (status != 0) return cards;
        try
        {
            for (int i = 0; i < Math.Min(list.Count, items.Length); i++)
            {
                var handle = items[i].Handle;
                if (handle == 0) continue;
                const uint render = 1, software = 4, indirect = 64;
                if ((Info<uint>(handle, 15) & (render | software | indirect)) != render) continue;
                if (Info<DeviceIds>(handle, 31) is not { } id || Info<Address>(handle, 6) is not { } address) continue;
                if (id.Vendor == 0 || address.Bus > 255 || address.Device > 31 || address.Function > 7) continue;
                Pci key = new((int)address.Bus, (int)address.Device, (int)address.Function);
                if (cards.Any(c => c.Address == key)) continue;
                var perf = Info<Perf>(handle, 62);
                var caps = Info<Caps>(handle, 63);
                cards.Add(new(key, id.Vendor, perf is { } p ? new(p.DeciCelsius, p.Rpm, caps?.MaxRpm ?? 0) : default));
            }
        }
        finally
        {
            foreach (var item in items)
                if (item.Handle != 0) { uint handle = item.Handle; D3DKMTCloseAdapter(ref handle); }
        }
        return cards;
    }

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("gdi32.dll")] static extern int D3DKMTEnumAdapters2(ref AdapterList list);
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("gdi32.dll")] static extern int D3DKMTQueryAdapterInfo(ref Query query);
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("gdi32.dll")] static extern int D3DKMTCloseAdapter(ref uint adapter);

    // AMD ADL SDK adl_structures.h / adl_defines.h. Snapshot only, no PMLog
    // streaming or persistent driver mappings. Each context is short-lived.
    internal static Extra Decode(int[] data)
    {
        if (data.Length != 513 || data[0] != 513 * sizeof(int)) return default;
        int? Get(int sensor, int min, int max)
        {
            int n = data[sensor * 2 + 2];
            return data[sensor * 2 + 1] == 1 && n >= min && n <= max ? n : null;
        }
        return new(Get(8, 1, 150), Get(27, 1, 150), Get(14, 0, 49999), Get(73, 1, 2000), Get(23, 1, 2000));
    }

    static class Radeon
    {
        [StructLayout(LayoutKind.Explicit, Size = 1572)]
        struct AdapterInfo
        {
            [FieldOffset(0)] public int Size;
            [FieldOffset(4)] public int Index;
            [FieldOffset(264)] public int Bus;
            [FieldOffset(268)] public int Device;
            [FieldOffset(272)] public int Function;
            [FieldOffset(792)] public int Present;
        }
        delegate nint Alloc(int size);
        static readonly Alloc allocator = Marshal.AllocHGlobal;

        internal static Dictionary<Pci, Extra> Read(List<Card> cards)
        {
            Dictionary<Pci, Extra> result = [];
            if (ADL2_Main_Control_Create(allocator, 1, out var context) != 0 || context == 0) return result;
            try
            {
                if (ADL2_Adapter_NumberOfAdapters_Get(context, out int count) != 0 || count is <= 0 or > 128) return result;
                var adapters = new AdapterInfo[count];
                int size = Marshal.SizeOf<AdapterInfo>();
                for (int i = 0; i < count; i++) adapters[i].Size = size;
                if (ADL2_Adapter_AdapterInfo_Get(context, adapters, size * count) != 0) return result;
                foreach (var a in adapters)
                {
                    Pci key = new(a.Bus, a.Device, a.Function);
                    if (a.Present != 1 || a.Index < 0 || result.ContainsKey(key)
                        || !cards.Any(c => c.Vendor == 0x1002 && c.Address == key)) continue;
                    var data = new int[1 + 2 * 256];
                    data[0] = data.Length * sizeof(int);
                    if (ADL2_New_QueryPMLogData_Get(context, a.Index, data) != 0) continue;
                    var extra = Decode(data);
                    if (extra != default) result[key] = extra;
                }
                return result;
            }
            finally { ADL2_Main_Control_Destroy(context); }
        }

        const string Dll = "atiadlxx.dll";
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [DllImport(Dll)] static extern int ADL2_Main_Control_Create(Alloc alloc, int present, out nint context);
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [DllImport(Dll)] static extern int ADL2_Main_Control_Destroy(nint context);
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [DllImport(Dll)] static extern int ADL2_Adapter_NumberOfAdapters_Get(nint context, out int count);
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [DllImport(Dll)] static extern int ADL2_Adapter_AdapterInfo_Get(nint context, [In, Out] AdapterInfo[] adapters, int bytes);
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [DllImport(Dll)] static extern int ADL2_New_QueryPMLogData_Get(nint context, int index, [In, Out] int[] data);
    }
}
