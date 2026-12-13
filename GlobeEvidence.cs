using System.Diagnostics.Eventing.Reader;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Net.Http;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Xml;
using System.Xml.Linq;
using MaxMind.Db;

namespace TokuControl;

internal record GlobeEvent(long RecordId, DateTimeOffset Time, string Address, string Reason, string Detail);
internal record GlobeRead(IReadOnlyList<GlobeEvent> Events, string Status, bool Available, bool Partial = false);
internal record GlobeLocation(double Latitude, double Longitude, string Country, string City);
internal record GlobePeer(string Address, int Count, DateTimeOffset LastSeen, string Reasons, GlobeLocation? Location, IReadOnlyList<GlobeEvent> Events);

// Observe only existing Windows audit records. No audit policy changes,
// connection attempts, traffic capture, firewall rules, or privilege elevation.
internal static class GlobeEvidence
{
    internal const int Limit = 1000;
    public static GlobeRead Read(CancellationToken cancellation)
    {
        var events = new List<GlobeEvent>(); bool partial = false;
        try
        {
            const string query = "*[System[Provider[@Name='Microsoft-Windows-Security-Auditing'] and (EventID=4625 or EventID=5157) and TimeCreated[timediff(@SystemTime) <= 86400000]]]";
            using var reader = new EventLogReader(new EventLogQuery("Security", PathType.LogName, query) { ReverseDirection = true });
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellation); timeout.CancelAfter(TimeSpan.FromSeconds(12));
            using var registration = timeout.Token.Register(() => { try { reader.CancelReading(); } catch (EventLogException) { } });
            var local = NetworkInterface.GetAllNetworkInterfaces().SelectMany(a => a.GetIPProperties().UnicastAddresses).Select(a => a.Address.ToString()).ToHashSet();
            int seen = 0;
            while (true)
            {
                timeout.Token.ThrowIfCancellationRequested();
                using var record = reader.ReadEvent(TimeSpan.FromSeconds(2));
                if (record == null) break;
                if (++seen > Limit) { partial = true; break; }
                try
                {
                    var item = Parse(record.ToXml(), local);
                    if (item != null && !local.Contains(item.Address)) events.Add(item);
                }
                catch (Exception ex) when (ex is XmlException or FormatException or InvalidDataException) { partial = true; }
            }
            return new(events, partial ? UiLang.T("直近24時間 / 上限・読取不能部分あり", "Last 24h / limits reached or unreadable entries") : UiLang.T("直近24時間 / 取得時点の記録", "Last 24h / snapshot"), true, partial);
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { throw; }
        catch (OperationCanceledException) { return new(events, UiLang.T("取得時間の上限 / 一部のみ", "Time limit / partial results"), true, true); }
        catch (UnauthorizedAccessException) { return new([], UiLang.T("Securityログの読取権限がありません。管理者として起動すると取得できる場合があります。", "No permission to read the Security log. Running as administrator may allow access."), false); }
        catch (Exception ex) when (ex is EventLogException or NetworkInformationException)
        { return new(events, UiLang.T("ログを取得できません / ", "Could not read the log / ") + ex.GetType().Name, events.Count > 0, true); }
    }
    internal static GlobeEvent? Parse(string xml, IReadOnlySet<string>? localAddresses = null)
    {
        if (xml.Length > 131072) throw new InvalidDataException("Event too large");
        using var input = XmlReader.Create(new StringReader(xml), new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = 131072 });
        var doc = XDocument.Load(input); XNamespace ns = "http://schemas.microsoft.com/win/2004/08/events/event";
        var system = doc.Root?.Element(ns + "System");
        if ((string?)system?.Element(ns + "Provider")?.Attribute("Name") != "Microsoft-Windows-Security-Auditing") return null;
        if (!int.TryParse((string?)system?.Element(ns + "EventID"), out int id)) return null;
        var fields = doc.Root?.Element(ns + "EventData")?.Elements(ns + "Data")
            .GroupBy(e => (string?)e.Attribute("Name") ?? "").ToDictionary(g => g.Key, g => g.First().Value) ?? new();
        string Get(string name) => fields.GetValueOrDefault(name, "");
        string address, reason, detail;
        if (id == 4625 && Get("LogonType") is "3" or "8" or "10")
        {
            address = Get("IpAddress"); reason = UiLang.T("ログオン失敗 (4625)", "Failed logon (4625)");
            detail = "Logon type " + Get("LogonType") + " / Status " + Get("Status") + " / Substatus " + Get("SubStatus");
        }
        else if (id == 5157 && Get("Direction") == "%%14592")
        {
            address = Get("SourceAddress"); reason = UiLang.T("受信接続を遮断 (5157)", "Inbound connection blocked (5157)");
            string remotePort = Get("SourcePort"), localPort = Get("DestPort");
            if (localAddresses != null)
            {
                string Canonical(string text) => IPAddress.TryParse(text, out var value) ? (value.IsIPv4MappedToIPv6 ? value.MapToIPv4() : value).ToString() : "";
                bool sourceLocal = localAddresses.Contains(Canonical(address)), destinationLocal = localAddresses.Contains(Canonical(Get("DestAddress")));
                // Establish the peer from the endpoint actually assigned to this
                // PC. Do not guess or plot our own address as an attacker.
                if (sourceLocal == destinationLocal) return null;
                if (sourceLocal) { address = Get("DestAddress"); remotePort = Get("DestPort"); localPort = Get("SourcePort"); }
            }
            detail = "Remote port " + remotePort + " → Local port " + localPort + " / Protocol " + Get("Protocol");
        }
        else return null;
        if (!IPAddress.TryParse(address, out var ip)) return null;
        if (ip.IsIPv4MappedToIPv6) ip = ip.MapToIPv4();
        if (IPAddress.IsLoopback(ip) || ip.Equals(IPAddress.Any) || ip.Equals(IPAddress.IPv6Any)) return null;
        if (!DateTimeOffset.TryParse((string?)system?.Element(ns + "TimeCreated")?.Attribute("SystemTime"), CultureInfo.InvariantCulture, DateTimeStyles.None, out var time)) return null;
        if (!long.TryParse((string?)system?.Element(ns + "EventRecordID"), out long record)) return null;
        return new(record, time, ip.ToString(), reason, detail);
    }
    internal static bool PublicAddress(string address)
    {
        if (!IPAddress.TryParse(address, out var ip)) return false;
        if (ip.IsIPv4MappedToIPv6) ip = ip.MapToIPv4();
        var b = ip.GetAddressBytes();
        if (ip.AddressFamily == AddressFamily.InterNetwork)
            return b[0] is not (0 or 10 or 127) && b[0] < 224
                && !(b[0] == 100 && b[1] is >= 64 and <= 127) && !(b[0] == 169 && b[1] == 254)
                && !(b[0] == 172 && b[1] is >= 16 and <= 31) && !(b[0] == 192 && (b[1] == 168 || b[1] == 0))
                && !(b[0] == 198 && (b[1] is 18 or 19 || b[1] == 51 && b[2] == 100))
                && !(b[0] == 203 && b[1] == 0 && b[2] == 113);
        return (b[0] & 0xe0) == 0x20 && !(b[0] == 0x20 && b[1] == 0x01 && b[2] == 0x0d && b[3] == 0xb8);
    }
    internal static IReadOnlyList<GlobePeer> Group(IEnumerable<GlobeEvent> events, Func<string, GlobeLocation?> locate) => events
        .DistinctBy(e => e.RecordId).GroupBy(e => e.Address).Select(g => new GlobePeer(g.Key, g.Count(), g.Max(e => e.Time),
            string.Join(" / ", g.Select(e => e.Reason).Distinct()), PublicAddress(g.Key) ? locate(g.Key) : null,
            g.OrderByDescending(e => e.Time).ToArray())).OrderByDescending(p => p.Count).ThenByDescending(p => p.LastSeen).ToArray();
}

// The only online operation downloads a public database. Observed addresses
// are looked up locally and never placed into a URL or request body.
internal sealed class GlobeGeoStore(string directory)
{
    public string FilePath => Path.Combine(directory, "geo", "dbip-city-lite.mmdb");
    public bool Exists => File.Exists(FilePath);
    public IReadOnlyList<GlobePeer> Locate(IEnumerable<GlobeEvent> events)
    {
        using var reader = Exists ? new Reader(FilePath) : null;
        return GlobeEvidence.Group(events, ip => reader == null ? null : Lookup(reader, ip));
    }
    internal static GlobeLocation? Lookup(Reader reader, string address)
    {
        if (!GlobeEvidence.PublicAddress(address)) return null;
        var data = reader.Find<Dictionary<string, object>>(IPAddress.Parse(address));
        if (data == null || !data.TryGetValue("location", out var loc) || loc is not IDictionary<string, object> location) return null;
        if (!location.TryGetValue("latitude", out var lat) || !location.TryGetValue("longitude", out var lon)) return null;
        double latitude = Convert.ToDouble(lat, CultureInfo.InvariantCulture), longitude = Convert.ToDouble(lon, CultureInfo.InvariantCulture);
        if (!double.IsFinite(latitude) || !double.IsFinite(longitude) || Math.Abs(latitude) > 90 || Math.Abs(longitude) > 180) return null;
        string Name(string key)
        {
            if (data.TryGetValue(key, out var record) && record is IDictionary<string, object> map && map.TryGetValue("names", out var names) && names is IDictionary<string, object> translated)
                return (translated.TryGetValue("ja", out var ja) ? ja : translated.TryGetValue("en", out var en) ? en : null)?.ToString() ?? "";
            return "";
        }
        return new(latitude, longitude, Name("country"), Name("city"));
    }
    public async Task DownloadAsync(IProgress<int>? progress, CancellationToken cancellation)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
        string compressed = FilePath + ".gz-" + Guid.NewGuid().ToString("N"), fresh = FilePath + ".new-" + Guid.NewGuid().ToString("N");
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellation); timeout.CancelAfter(TimeSpan.FromMinutes(3));
        using var http = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false }) { Timeout = TimeSpan.FromSeconds(30) };
        try
        {
            HttpResponseMessage? response = null;
            for (int previous = 0; previous < 2; previous++)
            {
                string month = DateTime.UtcNow.AddMonths(-previous).ToString("yyyy-MM", CultureInfo.InvariantCulture);
                response = await http.GetAsync("https://download.db-ip.com/free/dbip-city-lite-" + month + ".mmdb.gz", HttpCompletionOption.ResponseHeadersRead, timeout.Token);
                if (response.StatusCode != HttpStatusCode.NotFound || previous == 1) break;
                response.Dispose(); response = null;
            }
            using (response)
            {
                response!.EnsureSuccessStatusCode();
                long length = response.Content.Headers.ContentLength ?? 0;
                if (length > 100 * 1024 * 1024) throw new InvalidDataException("Download size limit");
                using var input = await response.Content.ReadAsStreamAsync(timeout.Token);
                using var output = new FileStream(compressed, FileMode.CreateNew, FileAccess.Write, FileShare.None, 65536, true);
                await CopyBounded(input, output, 100 * 1024 * 1024, length, progress, timeout.Token);
            }
            using (var input = new GZipStream(File.OpenRead(compressed), CompressionMode.Decompress))
            using (var output = new FileStream(fresh, FileMode.CreateNew, FileAccess.Write, FileShare.None, 65536, true))
                await CopyBounded(input, output, 200 * 1024 * 1024, 0, null, timeout.Token);
            using (var check = new Reader(fresh))
            {
                if (!check.Metadata.DatabaseType.StartsWith("DBIP-City-Lite", StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("Unexpected database");
                _ = Lookup(check, "1.1.1.1");
            }
            timeout.Token.ThrowIfCancellationRequested();
            File.Move(fresh, FilePath, true); progress?.Report(100);
        }
        finally { if (File.Exists(compressed)) File.Delete(compressed); if (File.Exists(fresh)) File.Delete(fresh); }
    }
    static async Task CopyBounded(Stream input, Stream output, long maximum, long length, IProgress<int>? progress, CancellationToken cancellation)
    {
        byte[] buffer = new byte[65536]; long copied = 0; int read, percent = -1;
        while ((read = await input.ReadAsync(buffer, cancellation)) != 0)
        {
            copied += read; if (copied > maximum) throw new InvalidDataException("Size limit");
            await output.WriteAsync(buffer.AsMemory(0, read), cancellation);
            int next = length > 0 ? (int)Math.Min(99, copied * 100 / length) : 0;
            if (next != percent) { percent = next; progress?.Report(next); }
        }
    }
}
