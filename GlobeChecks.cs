using System.IO;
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
    public static int Run(string[] args)
    {
        int at = Array.IndexOf(args, "--result");
        if (at < 0 || at + 1 == args.Length) return 2;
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
            var native = GlobeEvidence.Read(CancellationToken.None);
            checks["native read stays bounded and reports coverage"] = native.Events.Count <= GlobeEvidence.Limit && native.Status.Length > 0;
            checks["native status"] = native.Status;
            checks["native readable"] = native.Available.ToString();
            if (args.Contains("--globe-download-check"))
            {
                int folderAt = Array.IndexOf(args, "--data-dir");
                if (folderAt < 0 || folderAt + 1 == args.Length) throw new ArgumentException("Explicit data directory required");
                var geo = new GlobeGeoStore(args[folderAt + 1]);
                geo.DownloadAsync(null, CancellationToken.None).GetAwaiter().GetResult();
                using var reader = new Reader(geo.FilePath);
                var location = GlobeGeoStore.Lookup(reader, "1.1.1.1");
                checks["official database downloads and decodes offline"] = location is { Latitude: >= -90 and <= 90, Longitude: >= -180 and <= 180 };
                checks["database type"] = reader.Metadata.DatabaseType;
                checks["database build date"] = reader.Metadata.BuildDate.ToString("O");
                checks["private lookup remains unavailable"] = GlobeGeoStore.Lookup(reader, "192.168.1.1") == null;
            }
        }
        catch (Exception ex) { checks["exception"] = ex.ToString(); checks["completed"] = false; }
        bool passed = checks.Values.OfType<bool>().All(value => value); checks["passed"] = passed;
        string result = Path.GetFullPath(args[at + 1]); Directory.CreateDirectory(Path.GetDirectoryName(result)!);
        File.WriteAllText(result, JsonSerializer.Serialize(checks, new JsonSerializerOptions { WriteIndented = true }));
        return passed ? 0 : 1;
    }
}
