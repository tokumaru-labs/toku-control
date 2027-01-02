using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net.Http;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.Text.Json;

namespace TokuControl;

public sealed class MonitorOptions
{
    public bool Enabled { get; set; } = true;
    public bool Network { get; set; } = true;
    public bool Processes { get; set; } = true;
    public bool Gpu { get; set; } = true;
    public bool Sensors { get; set; }
    public bool Terminal { get; set; }
    public bool Globe { get; set; }
    public bool GlobeConnections { get; set; }
    public bool Pipes { get; set; }
    public bool SortByMemory { get; set; }
}

internal readonly record struct MonitorRequest(bool Network, bool Processes, bool Gpu, bool Sensors);
internal record NetworkCount(string Id, long Received, long Sent);
internal record NetworkRate(double Received, double Sent, int Interfaces, bool Ready);
internal record ProcessCount(int Id, long Started, string Name, double CpuSeconds, long Bytes);
internal record ProcessUsage(int Id, string Name, double? Cpu, long Bytes);
internal record GpuReading(double? Busy, double? DedicatedBytes, double? SharedBytes, string Status);
internal record SensorReading(string Name, string Value, string Kind, bool CpuTemperature = false);
internal record SensorResult(IReadOnlyList<SensorReading> Values, string Status, string? CpuNote = null);
internal record DeckSnapshot(NetworkRate? Network, IReadOnlyList<ProcessUsage> Processes,
    GpuReading? Gpu, SensorResult? Sensors, string? NetworkError = null, string? ProcessError = null);

// Counter deltas use monotonic time and an identity per device/process. A newly
// connected interface or recycled PID starts a baseline instead of a spike.
internal sealed class NetworkRates
{
    Dictionary<string, NetworkCount> previous = new();
    double? time;
    public void Reset() { previous.Clear(); time = null; }
    public NetworkRate Update(IEnumerable<NetworkCount> counts, double now)
    {
        var current = counts.ToDictionary(x => x.Id);
        double rx = 0, tx = 0, elapsed = now - (time ?? now);
        bool ready = time.HasValue && elapsed > 0;
        if (ready)
            foreach (var item in current.Values)
                if (previous.TryGetValue(item.Id, out var old))
                {
                    if (item.Received >= old.Received) rx += (item.Received - old.Received) / elapsed;
                    if (item.Sent >= old.Sent) tx += (item.Sent - old.Sent) / elapsed;
                }
        previous = current; time = now;
        return new(rx, tx, current.Count, ready);
    }
}

internal sealed class ProcessRates
{
    Dictionary<int, ProcessCount> previous = new();
    double? time;
    public void Reset() { previous.Clear(); time = null; }
    public IReadOnlyList<ProcessUsage> Update(IEnumerable<ProcessCount> counts, double now, int processors)
    {
        var current = counts.ToDictionary(x => x.Id);
        double elapsed = now - (time ?? now);
        var result = new List<ProcessUsage>();
        foreach (var p in current.Values)
        {
            double? cpu = null;
            if (time.HasValue && elapsed > 0 && previous.TryGetValue(p.Id, out var old)
                && old.Started == p.Started && p.CpuSeconds >= old.CpuSeconds)
                cpu = Math.Clamp((p.CpuSeconds - old.CpuSeconds) / elapsed / Math.Max(1, processors) * 100, 0, 100);
            result.Add(new(p.Id, p.Name, cpu, p.Bytes));
        }
        previous = current; time = now;
        return result;
    }
}

internal sealed class MonitorSampler : IDisposable
{
    readonly NetworkRates networks = new();
    readonly ProcessRates processes = new();
    readonly SensorClient sensors = new();
    GpuCounters? gpu;
    SensorResult? lastSensors;
    double nextSensors;
    public long Reads { get; private set; }
    internal void ResetSensors() { lastSensors = null; nextSensors = 0; sensors.Reset(); }
    public async Task<DeckSnapshot> ReadAsync(MonitorRequest request, CancellationToken cancellation)
    {
        double now = (double)Stopwatch.GetTimestamp() / Stopwatch.Frequency;
        NetworkRate? network = null;
        IReadOnlyList<ProcessUsage> process = [];
        GpuReading? graphics = null;
        string? networkError = null, processError = null;
        if (request.Network)
        {
            try
            {
                var counts = new List<NetworkCount>();
                foreach (var adapter in NetworkInterface.GetAllNetworkInterfaces())
                {
                    if (adapter.OperationalStatus != OperationalStatus.Up || adapter.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
                    try
                    {
                        var stats = adapter.GetIPStatistics();
                        counts.Add(new(adapter.Id, stats.BytesReceived, stats.BytesSent));
                    }
                    catch (NetworkInformationException) { }
                }
                network = networks.Update(counts, now);
            }
            catch (Exception ex) when (ex is NetworkInformationException or InvalidOperationException)
            { networks.Reset(); networkError = UiLang.T("通信カウンターを取得できません", "Network counters unavailable"); }
        }
        else networks.Reset();
        if (request.Processes)
        {
            try
            {
                var counts = new List<ProcessCount>();
                foreach (var p in Process.GetProcesses())
                {
                    using (p)
                    {
                        try { counts.Add(new(p.Id, p.StartTime.ToUniversalTime().Ticks, p.ProcessName, p.TotalProcessorTime.TotalSeconds, p.WorkingSet64)); }
                        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException or NotSupportedException) { }
                    }
                }
                process = processes.Update(counts, now, Environment.ProcessorCount);
            }
            catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
            { processes.Reset(); processError = UiLang.T("プロセス一覧を取得できません", "Process list unavailable"); }
        }
        else processes.Reset();
        if (request.Gpu) graphics = (gpu ??= new()).Read();
        else { gpu?.Dispose(); gpu = null; }
        if (request.Sensors)
        {
            if (lastSensors == null || now >= nextSensors)
            {
                lastSensors = await sensors.ReadAsync(cancellation);
                nextSensors = now + 6;
            }
        }
        else ResetSensors();
        if (request != default) Reads++;
        return new(network, process, graphics, request.Sensors ? lastSensors : null, networkError, processError);
    }
    public void Dispose() { gpu?.Dispose(); gpu = null; sensors.Dispose(); }
}

// Windows' English PDH API avoids dependence on the display language. Sum
// processes sharing one engine, then report the busiest engine (not their sum).
internal sealed class GpuCounters : IDisposable
{
    nint query, engine, dedicated, shared;
    bool collected;
    public GpuCounters()
    {
        if (PdhOpenQuery(null, 0, out query) != 0) { query = 0; return; }
        Add(@"\GPU Engine(*)\Utilization Percentage", out engine);
        Add(@"\GPU Adapter Memory(*)\Dedicated Usage", out dedicated);
        Add(@"\GPU Adapter Memory(*)\Shared Usage", out shared);
    }
    void Add(string path, out nint counter)
    { if (PdhAddEnglishCounter(query, path, 0, out counter) != 0) counter = 0; }
    public GpuReading Read()
    {
        if (query == 0 || PdhCollectQueryData(query) != 0)
            return new(null, null, null, UiLang.T("GPUカウンター非対応 / DRIVER", "GPU counters unavailable / DRIVER"));
        bool ready = collected; collected = true;
        var engines = ready ? Values(engine) : [];
        var video = Values(dedicated); var system = Values(shared);
        double? busy = Busiest(engines);
        return new(busy, video.Count > 0 ? video.Sum(x => x.Value) : null,
            system.Count > 0 ? system.Sum(x => x.Value) : null,
            !ready ? UiLang.T("SAMPLING / 初回計測中", "SAMPLING / First reading") : busy.HasValue ? "BUSIEST ENGINE / ALL GPUs" : UiLang.T("GPU使用率を取得できません", "GPU usage unavailable"));
    }
    internal static double? Busiest(IEnumerable<(string Name, double Value)> values)
    {
        var groups = values.Where(v => v.Name.Contains("_luid_", StringComparison.Ordinal) && double.IsFinite(v.Value))
            .GroupBy(v => v.Name[(v.Name.IndexOf("_luid_", StringComparison.Ordinal) + 1)..])
            .Select(g => Math.Clamp(g.Sum(x => Math.Max(0, x.Value)), 0, 100)).ToArray();
        return groups.Length == 0 ? null : groups.Max();
    }
    internal static List<(string Name, double Value)> Values(nint counter)
    {
        var result = new List<(string, double)>();
        if (counter == 0) return result;
        uint size = 0, count = 0;
        const uint moreData = 0x800007D2;
        if (PdhGetFormattedCounterArray(counter, 0x200, ref size, ref count, 0) != moreData) return result;
        for (int retry = 0; retry < 3 && size > 0 && size <= 8 * 1024 * 1024; retry++)
        {
            uint capacity = size;
            nint buffer = Marshal.AllocHGlobal((int)capacity);
            try
            {
                uint status = PdhGetFormattedCounterArray(counter, 0x200, ref size, ref count, buffer);
                if (status == moreData) continue;
                if (status != 0 || count > capacity / Marshal.SizeOf<CounterItem>()) break;
                for (int i = 0; i < count; i++)
                {
                    var item = Marshal.PtrToStructure<CounterItem>(buffer + i * Marshal.SizeOf<CounterItem>());
                    if (item.Data.Status <= 1 && double.IsFinite(item.Data.Value))
                        result.Add((Marshal.PtrToStringUni(item.Name) ?? "", Math.Max(0, item.Data.Value)));
                }
                break;
            }
            finally { Marshal.FreeHGlobal(buffer); }
        }
        return result;
    }
    public void Dispose() { if (query != 0) { PdhCloseQuery(query); query = 0; } }
    [StructLayout(LayoutKind.Sequential)] struct CounterValue { public uint Status; public double Value; }
    [StructLayout(LayoutKind.Sequential)] struct CounterItem { public nint Name; public CounterValue Data; }
    [DllImport("pdh.dll", EntryPoint = "PdhOpenQueryW", CharSet = CharSet.Unicode)] static extern uint PdhOpenQuery(string? source, nuint user, out nint query);
    [DllImport("pdh.dll", EntryPoint = "PdhAddEnglishCounterW", CharSet = CharSet.Unicode)] static extern uint PdhAddEnglishCounter(nint query, string path, nuint user, out nint counter);
    [DllImport("pdh.dll")] static extern uint PdhCollectQueryData(nint query);
    [DllImport("pdh.dll", EntryPoint = "PdhGetFormattedCounterArrayW")] static extern uint PdhGetFormattedCounterArray(nint counter, uint format, ref uint size, ref uint count, nint items);
    [DllImport("pdh.dll")] static extern uint PdhCloseQuery(nint query);
}

// System and driver sensors work on their own. Preserve the optional local
// source for installations that already have a loopback listener.
internal sealed class SensorClient : IDisposable
{
    const int Limit = 1024 * 1024;
    readonly HttpClient client = new(new HttpClientHandler { AllowAutoRedirect = false, UseProxy = false }) { Timeout = TimeSpan.FromSeconds(2) };
    CpuPackagePower? cpu;
    public void Reset() { cpu?.Dispose(); cpu = null; }

    public async Task<SensorResult> ReadAsync(CancellationToken cancellation)
    {
        cancellation.ThrowIfCancellationRequested();
        var cpuPower = (cpu ??= new()).Read();
        var gpu = GpuSensorSource.Read();
        cancellation.ThrowIfCancellationRequested();
        SensorResult? external = LocalSourceReady() ? await ReadLocalAsync(cancellation) : null;
        return await CpuTemperatureClient.AddAsync(Combine(gpu, cpuPower, external), cancellation);
    }

    internal static SensorResult Combine(IReadOnlyList<SensorReading> gpu, IReadOnlyList<SensorReading> cpu, SensorResult? external)
    {
        var values = new List<SensorReading>(gpu);
        values.AddRange(cpu);
        bool native = values.Count != 0;
        bool lhm = external is { Values.Count: > 0 };
        if (lhm)
            values.AddRange(external!.Values.Select(v => v with { Name = "LHM / " + v.Name }));
        return new(values, native ? (lhm ? "PC + LHM" : UiLang.T("PCから取得", "LOCAL PC")) :
            lhm ? "LHM" : UiLang.T("対応データなし", "No readings"));
    }

    static bool LocalSourceReady()
    {
        try
        {
            return IPGlobalProperties.GetIPGlobalProperties().GetActiveTcpListeners()
                // HTTP.sys may register a wildcard socket for a loopback URL.
                // The actual request below always targets the IPv4 loopback address.
                .Any(a => a.Port == 8085 && (a.Address.Equals(System.Net.IPAddress.Loopback)
                    || a.Address.Equals(System.Net.IPAddress.Any)));
        }
        catch (Exception e) when (e is NetworkInformationException or NotSupportedException or System.Net.Sockets.SocketException)
        { return false; }
    }

    async Task<SensorResult> ReadLocalAsync(CancellationToken cancellation)
    {
        try
        {
            using var response = await client.GetAsync("http://127.0.0.1:8085/data.json", HttpCompletionOption.ResponseHeadersRead, cancellation);
            response.EnsureSuccessStatusCode();
            if (response.Content.Headers.ContentLength > Limit) throw new InvalidDataException();
            using var input = await response.Content.ReadAsStreamAsync(cancellation);
            using var output = new MemoryStream();
            byte[] buffer = new byte[8192];
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
            timeout.CancelAfter(TimeSpan.FromSeconds(2));
            int read;
            while ((read = await input.ReadAsync(buffer, timeout.Token)) != 0)
            {
                if (output.Length + read > Limit) throw new InvalidDataException();
                output.Write(buffer, 0, read);
            }
            return Parse(output.ToArray());
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { throw; }
        catch (Exception ex) when (ex is HttpRequestException or IOException or InvalidDataException or JsonException or OperationCanceledException)
        { return new([], UiLang.T("LibreHardwareMonitorに未接続", "LibreHardwareMonitor offline")); }
    }
    internal static SensorResult Parse(byte[] json)
    {
        using var document = JsonDocument.Parse(json, new JsonDocumentOptions { MaxDepth = 24 });
        var values = new List<SensorReading>();
        void Visit(JsonElement node, string hardware, string category)
        {
            if (node.ValueKind != JsonValueKind.Object || values.Count >= 96) return;
            string Get(string key) => node.TryGetProperty(key, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() ?? "" : "";
            string name = Get("Text"), id = Get("SensorId");
            if (id.Length == 0) id = Get("sensorId");
            string image = Get("ImageURL");
            string kind = id.Contains("/temperature/", StringComparison.OrdinalIgnoreCase) ? "TEMP"
                : id.Contains("/fan/", StringComparison.OrdinalIgnoreCase) ? "FAN"
                : id.Contains("/power/", StringComparison.OrdinalIgnoreCase) ? "POWER" : "";
            // The server also supports category nodes without sensor identifiers.
            if (name is "Temperatures" or "Temperature") category = "TEMP";
            else if (name is "Fans" or "Fan") category = "FAN";
            else if (name is "Powers" or "Power") category = "POWER";
            else if (Get("Value").Length == 0 && !image.Contains("transparent", StringComparison.OrdinalIgnoreCase) && category.Length == 0 && name.Length > 0) hardware = name;
            string valueText = Get("Value");
            if ((kind.Length > 0 || category.Length > 0) && valueText.Length > 0 && valueText != "-")
            {
                bool cpu = kind == "TEMP" && (id.StartsWith("/amdcpu/", StringComparison.OrdinalIgnoreCase)
                    || id.StartsWith("/intelcpu/", StringComparison.OrdinalIgnoreCase))
                    && (name.Contains("Tctl/Tdie", StringComparison.OrdinalIgnoreCase)
                        || name.Equals("CPU Package", StringComparison.OrdinalIgnoreCase)
                        || name.Equals("Core (Tdie)", StringComparison.OrdinalIgnoreCase));
                if (cpu)
                {
                    string number = valueText.Trim().Replace(',', '.');
                    if (number.EndsWith("°C", StringComparison.Ordinal) && double.TryParse(number[..^2].Trim(),
                        NumberStyles.Float, CultureInfo.InvariantCulture, out double c) && c is >= 1 and <= 130)
                        values.Add(new(Short(hardware + " / " + name), Short(valueText), "TEMP", true));
                }
                else values.Add(new(Short(hardware + " / " + name), Short(valueText), kind.Length > 0 ? kind : category));
            }
            if (node.TryGetProperty("Children", out var children) && children.ValueKind == JsonValueKind.Array)
                foreach (var child in children.EnumerateArray()) Visit(child, hardware, category);
        }
        Visit(document.RootElement, "", "");
        return new(values, values.Count > 0 ? "LOCAL SENSORS / READ ONLY" : UiLang.T("対応する温度・ファン・電力データなし", "No supported sensor data"));
    }
    static string Short(string text) => new(text.Where(c => !char.IsControl(c)).Take(120).ToArray());
    public void Dispose() { Reset(); client.Dispose(); }
}
