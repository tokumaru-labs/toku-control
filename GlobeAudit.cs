// Also compiled into the optional reader. Keep the privileged interface
// one-way and fixed. Never forward XML, account names or application paths.
using System;
using System.Collections.Generic;
using System.Diagnostics.Eventing.Reader;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Text;
using System.Threading;
using System.Xml;
using System.Xml.Linq;

namespace TokuControl;

internal static class GlobeAudit
{
    internal const int Limit = 1000, MaxPayload = 256 * 1024;
    internal const string Service = "GCM90GlobeReader", Pipe = Service + ".v1";
    internal const string ClientKey = @"SYSTEM\CurrentControlSet\Services\" + Service + @"\Parameters";
    const int Protocol = 0x314d4347;
    const string Query = "*[System[Provider[@Name='Microsoft-Windows-Security-Auditing'] and (EventID=4625 or EventID=5157) and TimeCreated[timediff(@SystemTime) <= 86400000]]]";
    internal enum State : byte { Complete, Partial, TimedOut, Denied, Failed }
    internal sealed class Row(long id, DateTimeOffset time, string address, int kind, string detail)
    {
        public readonly long Id = id;
        public readonly DateTimeOffset Time = time;
        public readonly string Address = address, Detail = detail;
        public readonly int Kind = kind;
    }
    internal sealed class Result(State state, List<Row> rows)
    {
        public readonly State Status = state;
        public readonly List<Row> Rows = rows;
    }

    internal static Result Read(CancellationToken cancellation)
    {
        var rows = new List<Row>();
        bool partial = false;
        try
        {
            cancellation.ThrowIfCancellationRequested();
            using var reader = new EventLogReader(new EventLogQuery("Security", PathType.LogName, Query) { ReverseDirection = true });
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
            timeout.CancelAfter(TimeSpan.FromSeconds(12));
            using var registration = timeout.Token.Register(() => { try { reader.CancelReading(); } catch (EventLogException) { } });
            var local = new HashSet<string>(NetworkInterface.GetAllNetworkInterfaces().SelectMany(a => a.GetIPProperties().UnicastAddresses).Select(a => Canonical(a.Address)));
            for (int seen = 0; ; seen++)
            {
                timeout.Token.ThrowIfCancellationRequested();
                using var record = reader.ReadEvent(TimeSpan.FromSeconds(2));
                timeout.Token.ThrowIfCancellationRequested();
                if (record == null) break;
                if (seen >= Limit) { partial = true; break; }
                try
                {
                    var item = Parse(record.ToXml(), local);
                    if (item != null && !local.Contains(item.Address)) rows.Add(item);
                }
                catch (Exception ex) when (ex is XmlException or FormatException or InvalidDataException) { partial = true; }
            }
            return new Result(partial ? State.Partial : State.Complete, rows);
        }
        catch (OperationCanceledException) when (!cancellation.IsCancellationRequested) { return new Result(State.TimedOut, rows); }
        catch (UnauthorizedAccessException) { return new Result(State.Denied, new List<Row>()); }
        catch (Exception ex) when (ex is EventLogException or NetworkInformationException or System.Security.SecurityException)
        { return new Result(rows.Count == 0 ? State.Failed : State.Partial, rows); }
    }

    static string Canonical(IPAddress ip) => (ip.IsIPv4MappedToIPv6 ? ip.MapToIPv4() : ip).ToString();
    internal static Row? Parse(string xml, ISet<string>? local = null)
    {
        if (xml.Length > 131072) throw new InvalidDataException("Event too large");
        using var input = XmlReader.Create(new StringReader(xml), new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = 131072 });
        var doc = XDocument.Load(input); XNamespace ns = "http://schemas.microsoft.com/win/2004/08/events/event";
        var system = doc.Root?.Element(ns + "System");
        if ((string?)system?.Element(ns + "Provider")?.Attribute("Name") != "Microsoft-Windows-Security-Auditing") return null;
        if (!int.TryParse((string?)system?.Element(ns + "EventID"), out int id)) return null;
        var fields = doc.Root?.Element(ns + "EventData")?.Elements(ns + "Data")
            .GroupBy(e => (string?)e.Attribute("Name") ?? "").ToDictionary(g => g.Key, g => g.First().Value);
        string Get(string name) => fields != null && fields.TryGetValue(name, out var value) ? value : "";
        string Number(string name) => ushort.TryParse(Get(name), NumberStyles.None, CultureInfo.InvariantCulture, out ushort n) ? n.ToString(CultureInfo.InvariantCulture) : "?";
        string Code(string name)
        {
            string value = Get(name);
            return value.StartsWith("0x", StringComparison.OrdinalIgnoreCase) && uint.TryParse(value.Substring(2), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out uint result)
                ? "0x" + result.ToString("X", CultureInfo.InvariantCulture) : "?";
        }
        string address, detail;
        if (id == 4625 && Get("LogonType") is "3" or "8" or "10")
        {
            address = Get("IpAddress");
            detail = "Logon type " + Get("LogonType") + " / Status " + Code("Status") + " / Substatus " + Code("SubStatus");
        }
        else if (id == 5157 && Get("Direction") == "%%14592")
        {
            address = Get("SourceAddress");
            string remotePort = Number("SourcePort"), localPort = Number("DestPort");
            if (local != null)
            {
                bool Here(string text) => IPAddress.TryParse(text, out var value) && local.Contains(Canonical(value));
                bool sourceLocal = Here(address), destinationLocal = Here(Get("DestAddress"));
                if (sourceLocal == destinationLocal) return null;
                if (sourceLocal) { address = Get("DestAddress"); remotePort = Number("DestPort"); localPort = Number("SourcePort"); }
            }
            detail = "Remote port " + remotePort + " → Local port " + localPort + " / Protocol " + Number("Protocol");
        }
        else return null;
        if (!IPAddress.TryParse(address, out var ip)) return null;
        if (ip.IsIPv4MappedToIPv6) ip = ip.MapToIPv4();
        if (IPAddress.IsLoopback(ip) || ip.Equals(IPAddress.Any) || ip.Equals(IPAddress.IPv6Any)) return null;
        if (!DateTimeOffset.TryParse((string?)system?.Element(ns + "TimeCreated")?.Attribute("SystemTime"), CultureInfo.InvariantCulture, DateTimeStyles.None, out var time)) return null;
        if (!long.TryParse((string?)system?.Element(ns + "EventRecordID"), out long record) || record <= 0) return null;
        return new Row(record, time, ip.ToString(), id, detail);
    }

    // Bounded, versioned value types only. No polymorphic deserialization.
    internal static byte[] Pack(Result result)
    {
        using var data = new MemoryStream();
        using var writer = new BinaryWriter(data, Encoding.UTF8, true);
        writer.Write(Protocol); writer.Write((byte)result.Status); writer.Write(result.Rows.Count);
        foreach (var row in result.Rows)
        {
            writer.Write(row.Id); writer.Write(row.Time.UtcDateTime.Ticks); writer.Write(row.Kind);
            writer.Write(row.Address); writer.Write(row.Detail);
        }
        writer.Flush();
        if (data.Length > MaxPayload || result.Rows.Count > Limit) throw new InvalidDataException();
        return data.ToArray();
    }

    internal static Result Unpack(byte[] frame)
    {
        if (frame.Length > MaxPayload) throw new InvalidDataException();
        using var data = new MemoryStream(frame, false);
        using var reader = new BinaryReader(data, Encoding.UTF8);
        if (reader.ReadInt32() != Protocol) throw new InvalidDataException();
        var state = (State)reader.ReadByte(); int count = reader.ReadInt32();
        if (state > State.Failed || count < 0 || count > Limit || (state is State.Denied or State.Failed && count != 0)) throw new InvalidDataException();
        var rows = new List<Row>(count);
        for (int i = 0; i < count; i++)
        {
            long id = reader.ReadInt64(), ticks = reader.ReadInt64(); int kind = reader.ReadInt32();
            string address = reader.ReadString(), detail = reader.ReadString();
            if (id <= 0 || ticks < 0 || ticks > DateTime.MaxValue.Ticks || kind is not (4625 or 5157) ||
                address.Length > 64 || !IPAddress.TryParse(address,out var ip) || detail.Length > 120 || detail.Any(char.IsControl))
                throw new InvalidDataException();
            rows.Add(new Row(id, new DateTimeOffset(ticks, TimeSpan.Zero), Canonical(ip), kind, detail));
        }
        if (data.Position != data.Length) throw new InvalidDataException();
        return new Result(state, rows);
    }
}
