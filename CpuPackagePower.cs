using System.Globalization;
using System.Runtime.InteropServices;

namespace TokuControl;

// Windows Energy Meter reports interval-average milliwatts. Only use RAPL
// package counters: per-core values overlap the package, and _Total can be zero.
internal sealed class CpuPackagePower : IDisposable
{
    nint query, power;
    bool collected;

    public CpuPackagePower()
    {
        if (PdhOpenQuery(null, 0, out query) != 0) { query = 0; return; }
        if (PdhAddEnglishCounter(query, @"\Energy Meter(*)\Power", 0, out power) != 0) Dispose();
    }

    public IReadOnlyList<SensorReading> Read()
    {
        if (query == 0 || PdhCollectQueryData(query) != 0) { collected = false; return []; }
        if (!collected) { collected = true; return []; }
        return Packages(GpuCounters.Values(power));
    }

    internal static IReadOnlyList<SensorReading> Packages(IEnumerable<(string Name, double Value)> meters)
    {
        const string prefix = "RAPL_Package", suffix = "_PKG";
        var results = new List<SensorReading>();
        foreach (var (name, mw) in meters)
        {
            if (!double.IsFinite(mw) || mw <= 0 || name.Length <= prefix.Length + suffix.Length
                || !name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
                || !name.EndsWith(suffix, StringComparison.OrdinalIgnoreCase)
                || !int.TryParse(name.AsSpan(prefix.Length..^suffix.Length), NumberStyles.None,
                    CultureInfo.InvariantCulture, out var package) || package > 4095) continue;
            string label = UiLang.T($"CPU #{package + 1} / 平均電力", $"CPU #{package + 1} / Package avg");
            results.Add(new(label, (mw / 1000).ToString("0.0", CultureInfo.InvariantCulture) + " W", "POWER"));
        }
        return results;
    }

    public void Dispose()
    {
        if (query != 0) { PdhCloseQuery(query); query = 0; }
    }

    [DllImport("pdh.dll", EntryPoint = "PdhOpenQueryW", CharSet = CharSet.Unicode)] static extern uint PdhOpenQuery(string? source, nuint user, out nint query);
    [DllImport("pdh.dll", EntryPoint = "PdhAddEnglishCounterW", CharSet = CharSet.Unicode)] static extern uint PdhAddEnglishCounter(nint query, string path, nuint user, out nint counter);
    [DllImport("pdh.dll")] static extern uint PdhCollectQueryData(nint query);
    [DllImport("pdh.dll")] static extern uint PdhCloseQuery(nint query);
}
