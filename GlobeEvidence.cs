using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using MaxMind.Db;

namespace TokuControl;

internal record GlobeEvent(long? RecordId, DateTimeOffset Time, string Address, string Reason, string Detail, int? TcpPort = null);
internal record GlobeRead(IReadOnlyList<GlobeEvent> Events, string Status, bool Available, bool Partial = false, bool NeedsAccess = false);
internal record GlobeLocation(double Latitude, double Longitude, string Country, string City);
internal record GlobePeer(string Address, int Count, DateTimeOffset LastSeen, string Reasons, GlobeLocation? Location, IReadOnlyList<GlobeEvent> Events)
{
    internal bool IsConnection => Events.Count > 0 && Events[0].TcpPort.HasValue;
}

// Observe only existing Windows audit records. No audit policy changes,
// connection attempts, traffic capture, firewall rules, or privilege elevation.
internal static class GlobeEvidence
{
    internal const int Limit = GlobeAudit.Limit;
    public static GlobeRead Read(CancellationToken token) => ReadAsync(token).GetAwaiter().GetResult();

    internal static async Task<GlobeRead> ReadAsync(CancellationToken token)
    {
        var result = await Task.Run(() => GlobeAudit.Read(token), token).ConfigureAwait(false);
        token.ThrowIfCancellationRequested();
        bool helper = result.Status == GlobeAudit.State.Denied && GlobeReaderClient.Inspect() == LocalReaderTransport.Installation.Ready;
        if (helper)
        {
            try { result = await GlobeReaderClient.ReadAsync(token).ConfigureAwait(false); }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or OperationCanceledException or
                TimeoutException or Win32Exception or FormatException or InvalidDataException or System.Security.SecurityException)
            {
                return new([], UiLang.T("専用リーダーに接続できません。もう一度「記録を読む」を押してください。",
                    "Could not reach the reader. Select Read log to retry."), false);
            }
        }
        return Describe(result, helper);
    }

    internal static GlobeRead Describe(GlobeAudit.Result result, bool helper)
    {
        string source = helper ? UiLang.T("専用リーダー", "Reader") : "Windows";
        return result.Status switch
        {
            GlobeAudit.State.Denied => new([], helper
                ? UiLang.T("専用リーダーにアクセス権がありません。Windowsのログポリシーを確認してください。",
                    "Reader access denied. Check Windows log policy.")
                : UiLang.T("読取権限がありません。「初回設定」で専用リーダーを有効にできます。",
                    "Access denied. Use Set up reader to enable access."), false, NeedsAccess: !helper),
            GlobeAudit.State.Failed => new([], UiLang.T("Securityログを読み取れません。", "Security log unavailable."), false),
            _ => new(result.Rows.Select(ConvertRow).ToArray(), source + "  /  " + (result.Status switch
            {
                GlobeAudit.State.Complete => UiLang.T("直近24時間", "Last 24 hours"),
                GlobeAudit.State.TimedOut => UiLang.T("時間切れ・一部のみ", "Time limit · partial"),
                _ => UiLang.T("件数上限・読取不能部分あり", "Limit reached or some records unreadable")
            }), true, result.Status != GlobeAudit.State.Complete)
        };
    }

    static GlobeEvent ConvertRow(GlobeAudit.Row row) => new(row.Id, row.Time, row.Address, row.Kind == 4625
        ? UiLang.T("ログオン失敗 (4625)", "Failed logon (4625)")
        : UiLang.T("受信接続を遮断 (5157)", "Inbound connection blocked (5157)"), row.Detail);

    internal static GlobeEvent? Parse(string xml, ISet<string>? localAddresses = null) =>
        GlobeAudit.Parse(xml, localAddresses) is { } row ? ConvertRow(row) : null;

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
    internal static IReadOnlyList<GlobePeer> Group(IEnumerable<GlobeEvent> events, Func<string, GlobeLocation?> locate)
    {
        var seen = new HashSet<long>();
        return events.Where(e => e.RecordId is not long id || seen.Add(id)).GroupBy(e => e.Address).Select(g => new GlobePeer(g.Key, g.Count(), g.Max(e => e.Time),
            string.Join(" / ", g.Select(e => e.Reason).Distinct()), PublicAddress(g.Key) ? locate(g.Key) : null,
            g.OrderByDescending(e => e.Time).ToArray())).OrderByDescending(p => p.Count).ThenByDescending(p => p.LastSeen).ThenBy(p => p.Address, StringComparer.Ordinal).ToArray();
    }
}

// The only online operation downloads a public database. Observed addresses
// are looked up locally and never placed into a URL or request body.
internal enum GeoStatus { Unchecked, Missing, Ready, Invalid }
internal sealed record GlobeLocations(IReadOnlyList<GlobePeer> Peers, GeoStatus Status, DateTime? Build = null);
internal sealed class GlobeGeoStore(string directory)
{
    public string FilePath => Path.Combine(directory, "geo", "dbip-city-lite.mmdb");
    public bool Exists => File.Exists(FilePath);
    public GlobeLocations Locate(IReadOnlyList<GlobeEvent> events)
    {
        try
        {
            using var reader = new Reader(FilePath);
            Validate(reader);
            return new(GlobeEvidence.Group(events, address => Lookup(reader, address)), GeoStatus.Ready, reader.Metadata.BuildDate);
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        { return new(GlobeEvidence.Group(events, _ => null), GeoStatus.Missing); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or
            InvalidDataException or MaxMind.Db.InvalidDatabaseException or FormatException or OverflowException or
            InvalidCastException or ArgumentException or IndexOutOfRangeException)
        { return new(GlobeEvidence.Group(events, _ => null), GeoStatus.Invalid); }
    }

    static void Validate(Reader reader)
    {
        if (!reader.Metadata.DatabaseType.StartsWith("DBIP-City-Lite", StringComparison.OrdinalIgnoreCase) ||
            Lookup(reader, "1.1.1.1") == null) throw new InvalidDataException("Unexpected database or missing coordinates");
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
            using (var check = new Reader(fresh)) Validate(check);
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
