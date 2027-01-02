using System.Net;
using System.Net.NetworkInformation;

namespace TokuControl;

// Read a point-in-time table supplied by Windows. No packets, DNS requests,
// socket probes, listener creation, access to the Security log or persistence.
internal static class GlobeConnections
{
    internal readonly record struct SocketRow(TcpState State, IPEndPoint Remote);
    internal const int Limit = 1000;

    internal static GlobeRead Read(CancellationToken token)
    {
        try
        {
            token.ThrowIfCancellationRequested();
            var local = NetworkInterface.GetAllNetworkInterfaces()
                .SelectMany(adapter => adapter.GetIPProperties().UnicastAddresses)
                .Select(address => Canonical(address.Address)).ToHashSet();
            var table = IPGlobalProperties.GetIPGlobalProperties().GetActiveTcpConnections();
            return Snapshot(table.Select(c => new SocketRow(c.State, c.RemoteEndPoint)), local,
                DateTimeOffset.Now, token);
        }
        catch (Exception ex) when (ex is NetworkInformationException or UnauthorizedAccessException or
            System.Security.SecurityException or PlatformNotSupportedException)
        {
            return new([], UiLang.T("TCP接続を取得できませんでした。", "Could not read TCP connections."), false);
        }
    }

    static IPAddress Canonical(IPAddress ip) => ip.IsIPv4MappedToIPv6 ? ip.MapToIPv4() : ip;

    internal static GlobeRead Snapshot(IEnumerable<SocketRow> rows, IReadOnlySet<IPAddress> local,
        DateTimeOffset time, CancellationToken token)
    {
        var sockets = new List<GlobeEvent>();
        bool partial = false;
        foreach (var row in rows)
        {
            token.ThrowIfCancellationRequested();
            if (row.State != TcpState.Established || row.Remote.Port == 0) continue;
            var ip = Canonical(row.Remote.Address);
            if (IPAddress.IsLoopback(ip) || ip.Equals(IPAddress.Any) || ip.Equals(IPAddress.IPv6Any) ||
                local.Contains(ip)) continue;
            if (sockets.Count == Limit) { partial = true; break; }
            // Two sockets to the same address and port still count as two connections.
            sockets.Add(new(null, time, ip.ToString(), "TCP", "", row.Remote.Port));
        }
        string status = UiLang.T($"取得時刻 {time.ToLocalTime():HH:mm:ss}", $"As of {time.ToLocalTime():HH:mm:ss}");
        if (partial) status += UiLang.T($"  /  上限 {Limit:N0} 接続・一部のみ", $"  /  Partial · {Limit:N0} connection limit");
        return new(sockets, status, true, partial);
    }

    internal static string Ports(GlobePeer peer)
    {
        var ports = peer.Events.GroupBy(e => e.TcpPort).OrderByDescending(g => g.Count()).ThenBy(g => g.Key).ToList();
        return string.Join(", ", ports.Take(8).Select(g => g.Count() == 1 ? $"{g.Key}" : $"{g.Key} ×{g.Count()}"))
            + (ports.Count > 8 ? UiLang.T($"  ほか{ports.Count-8}種", $"  +{ports.Count-8} more") : "");
    }
}
