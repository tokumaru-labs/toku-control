using System.IO;
using System.Net;
using System.Net.NetworkInformation;
using System.Security.Principal;
using System.Text.Json;
using System.Xml;
using System.Xml.Linq;
using MaxMind.Db;

namespace TokuControl;

internal static class GlobeChecks
{
    static string Event(int id, string address, string direction = "%%14592", string type = "3", long record = 10)
    {
        XNamespace ns = "http://schemas.microsoft.com/win/2004/08/events/event";
        var fields = new Dictionary<string, string> { ["SourceAddress"] = address, ["DestAddress"] = "192.168.1.10", ["IpAddress"] = address, ["Direction"] = direction, ["LogonType"] = type, ["SourcePort"] = "51000", ["DestPort"] = "3389", ["Status"] = "0xc000006d", ["Protocol"] = "6" };
        return new XElement(ns + "Event", new XElement(ns + "System", new XElement(ns + "Provider", new XAttribute("Name", "Microsoft-Windows-Security-Auditing")),
            new XElement(ns + "EventID", id), new XElement(ns + "EventRecordID", record), new XElement(ns + "TimeCreated", new XAttribute("SystemTime", "2026-12-03T00:00:00Z"))),
            new XElement(ns + "EventData", fields.Select(p => new XElement(ns + "Data", new XAttribute("Name", p.Key), p.Value)))).ToString();
    }
    static void CheckConnections(Dictionary<string, object> checks)
    {
        static GlobeConnections.SocketRow Row(string address, int port = 443, TcpState state = TcpState.Established)
            => new(state, new IPEndPoint(IPAddress.Parse(address), port));
        var local = new HashSet<IPAddress> { IPAddress.Parse("192.168.1.10"), IPAddress.Parse("2001:db8::10") };
        var when = DateTimeOffset.UnixEpoch;
        GlobeRead Capture(IEnumerable<GlobeConnections.SocketRow> rows, CancellationToken token = default)
            => GlobeConnections.Snapshot(rows, local, when, token);

        var excluded = Capture([
            Row("127.0.0.1"), Row("::1"), Row("::ffff:127.0.0.1"), Row("0.0.0.0"), Row("::"),
            Row("192.168.1.10"), Row("::ffff:192.168.1.10"), Row("2001:db8::10"), Row("8.8.8.8", 0),
            Row("8.8.8.8", 443, TcpState.Listen), Row("8.8.8.8", 80, TcpState.SynSent), Row("8.8.8.8", 80, TcpState.TimeWait)
        ]);
        checks["TCP ignores self, unspecified, loopback and non-established rows"] =
            excluded is { Available: true, NeedsAccess: false, Partial: false, Events.Count: 0 };
        var snapshot = Capture([
            Row("8.8.8.8", 80), Row("::ffff:8.8.8.8"), Row("8.8.8.8"),
            Row("192.168.1.2"), Row("2001:4860:4860::8888")
        ]);
        int lookups = 0;
        var peers = GlobeEvidence.Group(snapshot.Events, _ => { lookups++; return new(1, 2, "Test", "Fixture"); });
        checks["TCP rows have no log record IDs and use the snapshot time"] = snapshot.Events.Count == 5 &&
            snapshot.Events.All(e => e.RecordId == null && e.Time == when && e.TcpPort > 0);
        checks["TCP canonical peers retain repeated sockets on one port"] = peers.Count == 3 &&
            peers[0] is { Address: "8.8.8.8", Count: 3, IsConnection: true } &&
            GlobeConnections.Ports(peers[0]) == "443 ×2, 80" && peers.Sum(p => p.Count) == 5;
        checks["TCP private peer listed without database lookup"] = lookups == 2 &&
            peers.Any(p => p.Address == "192.168.1.2" && p.Location == null) &&
            peers.Any(p => p.Address == "2001:4860:4860::8888" && p.Location != null);
        var limit = GlobeConnections.Limit;
        var rows = Enumerable.Repeat(Row("8.8.8.8"), limit);
        var exact = Capture(rows.Append(Row("::1")));
        var overflow = Capture(rows.Append(Row("8.8.8.8", 80)));
        checks["TCP cap marks only omitted eligible connections"] = !exact.Partial && exact.Events.Count == limit &&
            overflow.Partial && overflow.Events.Count == limit;
        try { Capture(rows, new CancellationToken(true)); checks["TCP cancellation"] = false; }
        catch (OperationCanceledException) { checks["TCP cancellation"] = true; }
    }

    static void CheckLiveConnections(Dictionary<string, object> checks, GlobeGeoStore geo)
    {
        // Opt-in only. Never serialize the table, peers, exception messages or addresses.
        using var identity = WindowsIdentity.GetCurrent();
        if (new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator))
        {
            checks["TCP ordinary-user check"] = false;
            return;
        }
        var snapshot = GlobeConnections.Read(CancellationToken.None);
        var result = geo.Locate(snapshot.Events);
        checks["TCP connection count"] = snapshot.Events.Count;
        checks["TCP peer count"] = result.Peers.Count;
        checks["TCP located count"] = result.Peers.Count(p => p.Location != null);
        checks["TCP ordinary-user check"] = snapshot.Available && !snapshot.NeedsAccess &&
            snapshot.Events.Count <= GlobeConnections.Limit && result.Status == GeoStatus.Ready &&
            result.Peers.Sum(p => p.Count) == snapshot.Events.Count &&
            result.Peers.All(p => p.IsConnection && (p.Location == null || GlobeEvidence.PublicAddress(p.Address)));
    }

    public static int Run(string[] args)
    {
        int at = Array.IndexOf(args, "--result");
        bool connections = args.Contains("--globe-connections-check");
        if (at < 0 || at + 1 == args.Length || (connections && args.Contains("--globe-download-check"))) return 2;
        var checks = new Dictionary<string, object>();
        try
        {
            var inbound = GlobeEvidence.Parse(Event(5157, "8.8.8.8"));
            checks["inbound blocked event retains source and evidence"] = inbound is { Address: "8.8.8.8", RecordId: 10 } && inbound.Reason.Contains("5157") && inbound.Detail.Contains("3389");
            checks["peer is opposite the verified local endpoint"] = GlobeEvidence.Parse(Event(5157, "8.8.8.8"), new HashSet<string> { "192.168.1.10" })?.Address == "8.8.8.8"
                && GlobeEvidence.Parse(Event(5157, "8.8.8.8"), new HashSet<string> { "8.8.8.8" })?.Address == "192.168.1.10";
            checks["ambiguous or wholly local endpoints are not plotted"] = GlobeEvidence.Parse(Event(5157, "8.8.8.8"), new HashSet<string> { "10.0.0.1" }) == null
                && GlobeEvidence.Parse(Event(5157, "8.8.8.8"), new HashSet<string> { "8.8.8.8", "192.168.1.10" }) == null;
            checks["outbound blocks never become inbound attacks"] = GlobeEvidence.Parse(Event(5157, "8.8.8.8", "%%14593")) == null;
            checks["normal connections and successful logons excluded"] = GlobeEvidence.Parse(Event(5156, "8.8.8.8")) == null && GlobeEvidence.Parse(Event(4624, "8.8.8.8")) == null;
            checks["remote failed logon included"] = GlobeEvidence.Parse(Event(4625, "2001:4860:4860::8888", type: "10"))?.Reason.Contains("4625") == true;
            checks["interactive logon, missing and loopback IP excluded"] = GlobeEvidence.Parse(Event(4625, "8.8.8.8", type: "2")) == null && GlobeEvidence.Parse(Event(4625, "-")) == null && GlobeEvidence.Parse(Event(4625, "::1")) == null;
            checks["mapped IPv6 normalized"] = GlobeEvidence.Parse(Event(4625, "::ffff:8.8.8.8"))?.Address == "8.8.8.8";
            checks["private and reserved addresses never geolocated"] = new[] { "10.1.2.3", "172.16.0.1", "192.168.1.1", "127.0.0.1", "169.254.1.1", "100.64.0.1", "192.0.2.10", "198.51.100.20", "203.0.113.1", "224.0.0.1", "::1", "fe80::1", "fc00::1", "2001:db8::1" }.All(ip => !GlobeEvidence.PublicAddress(ip));
            checks["global IPv4 and IPv6 eligible for offline lookup"] = GlobeEvidence.PublicAddress("8.8.8.8") && GlobeEvidence.PublicAddress("2001:4860:4860::8888");
            var privateEvent = GlobeEvidence.Parse(Event(5157, "192.168.1.2", record: 11))!;
            int lookups = 0;
            var grouped = GlobeEvidence.Group([inbound!, inbound!, privateEvent], _ => { lookups++; return new(1, 2, "Test", "Fixture"); });
            checks["dedupe counts and private IP retained without coordinates"] = grouped.Count == 2 && grouped.Sum(p => p.Count) == 2 && lookups == 1 && grouped.Single(p => p.Address.StartsWith("192.")).Location == null;
            checks["missing database leaves real records unplotted"] = GlobeEvidence.Group([inbound!], _ => null) is [{ Location: null, Count: 1 }];
            bool denied = false;
            try { GlobeEvidence.Parse("<!DOCTYPE Event [<!ENTITY x SYSTEM 'file:///invalid'>]><Event>&x;</Event>"); } catch (XmlException) { denied = true; }
            checks["external XML entities rejected"] = denied;
            var blocked = GlobeAudit.Parse(Event(5157, "8.8.8.8").Replace("51000", "DO_NOT_FORWARD"));
            var failed = GlobeAudit.Parse(Event(4625, "2001:4860:4860::8888", type: "10", record: 11));
            var frame = GlobeAudit.Pack(new(GlobeAudit.State.Complete, [blocked!, failed!]));
            var wire = new MemoryStream();
            wire.Write(BitConverter.GetBytes(frame.Length)); wire.Write(frame); wire.Position = 0;
            var message = GlobeReaderClient.ReadFrameAsync(wire, default).GetAwaiter().GetResult();
            var viaReader = GlobeEvidence.Describe(message, true);
            checks["same filter and bounded snapshot for local reader"] = viaReader.Available && !viaReader.Partial &&
                viaReader.Events.Count == 2 && viaReader.Events[0].Reason.Contains("5157") && viaReader.Events[1].Reason.Contains("4625") &&
                !viaReader.Events[0].Detail.Contains("DO_NOT_FORWARD") && viaReader.Events[1].RecordId == 11;
            checks["access, no matches and partial results differ"] =
                GlobeEvidence.Describe(new(GlobeAudit.State.Denied, []), false) is { Available:false, NeedsAccess:true } &&
                GlobeEvidence.Describe(new(GlobeAudit.State.Denied, []), true) is { Available:false, NeedsAccess:false } &&
                GlobeEvidence.Describe(new(GlobeAudit.State.Complete, []), true) is { Available:true, Partial:false } &&
                GlobeEvidence.Describe(new(GlobeAudit.State.Partial, []), true) is { Available:true, Partial:true };
            static bool Refused(byte[] message)
            {
                try { GlobeReaderClient.ReadFrameAsync(new MemoryStream(message), default).GetAwaiter().GetResult(); return false; }
                catch (Exception ex) when (ex is InvalidDataException or IOException) { return true; }
            }
            var wrongProtocol = wire.ToArray(); wrongProtocol[4] ^= 1;
            checks["reader rejects oversized, truncated or foreign frames"] = Refused(BitConverter.GetBytes(GlobeAudit.MaxPayload + 1)) &&
                Refused(wire.ToArray()[..^1]) && Refused(wrongProtocol);
            var tooMany = wire.ToArray(); BitConverter.GetBytes(GlobeAudit.Limit+1).CopyTo(tooMany, 9);
            checks["reader enforces record limit"] = Refused(tooMany);
            using (var helper = File.OpenRead(Path.Combine(AppContext.BaseDirectory, "GCM90GlobeReader.exe")))
                checks["paired setup binary verified"] = GlobeReaderClient.MatchesBuild(helper) &&
                    !GlobeReaderClient.MatchesBuild(new MemoryStream([1,2,3]));
            var fixture = new GlobeGeoStore(Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N")));
            checks["missing geo independent of audit"] = fixture.Locate(viaReader.Events) is { Status: GeoStatus.Missing, Peers.Count: 2 };
            CheckConnections(checks);
            if (!connections)
            {
                var native = GlobeEvidence.Read(CancellationToken.None);
                checks["native read stays bounded and reports coverage"] = native.Events.Count <= GlobeEvidence.Limit && native.Status.Length > 0;
                checks["native status"] = native.Status;
                checks["native readable"] = native.Available.ToString();
            }
            if (connections || args.Contains("--globe-download-check") || args.Contains("--globe-local-check"))
            {
                int folderAt = Array.IndexOf(args, "--data-dir");
                if (folderAt < 0 || folderAt + 1 == args.Length) throw new ArgumentException("Explicit data directory required");
                var geo = new GlobeGeoStore(args[folderAt + 1]);
                if (connections) CheckLiveConnections(checks, geo);
                if (args.Contains("--globe-download-check")) geo.DownloadAsync(null, CancellationToken.None).GetAwaiter().GetResult();
                var results = geo.Locate([inbound!,privateEvent!]);
                checks["local database and event location"] = results.Status == GeoStatus.Ready && results.Peers.Count == 2 &&
                    results.Peers.Single(p => p.Address == "8.8.8.8").Location != null &&
                    results.Peers.Single(p => p.Address == "192.168.1.2").Location == null;
                using var reader = new Reader(geo.FilePath);
                var location = GlobeGeoStore.Lookup(reader, "1.1.1.1");
                checks["official database decodes offline"] = location is { Latitude: >= -90 and <= 90, Longitude: >= -180 and <= 180 };
                checks["database type"] = reader.Metadata.DatabaseType;
                checks["database build date"] = reader.Metadata.BuildDate.ToString("O");
                checks["private lookup remains unavailable"] = GlobeGeoStore.Lookup(reader, "192.168.1.1") == null;
            }
        }
        catch (Exception ex) { checks["exception"] = connections ? ex.GetType().Name : ex.ToString(); checks["completed"] = false; }
        bool passed = checks.Values.OfType<bool>().All(value => value); checks["passed"] = passed;
        string result = Path.GetFullPath(args[at + 1]); Directory.CreateDirectory(Path.GetDirectoryName(result)!);
        File.WriteAllText(result, JsonSerializer.Serialize(checks, new JsonSerializerOptions { WriteIndented = true }));
        return passed ? 0 : 1;
    }
}
