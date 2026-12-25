using System.Buffers.Binary;

namespace ServiceLib.Common;

[SupportedOSPlatform("windows")]
internal static class WindowsSwitchReadiness
{
    // No external connection is made. A listening port alone could belong to an
    // old core or an unrelated process which won the race to bind the port.
    internal static async Task<bool> CheckListenerAsync(int port, int mainId, int? preId, CancellationToken token)
    {
        using var client = new TcpClient(AddressFamily.InterNetwork);
        return await OpenSocksAsync(client, port, mainId, preId, token);
    }

    // Verify the exact socket used for the request, including after a core restart.
    internal static async Task<bool> OpenSocksAsync(TcpClient client, int port, int mainId, int? preId, CancellationToken token)
    {
        await client.ConnectAsync(IPAddress.Loopback, port, token);
        var stream = client.GetStream();
        await stream.WriteAsync(new byte[] { 5, 1, 0 }, token);
        var reply = new byte[2];
        await stream.ReadExactlyAsync(reply, token);
        if (reply[0] != 5 || reply[1] != 0) return false;
        var peer = ((IPEndPoint)client.Client.LocalEndPoint!).Port;
        return OwnsConnection(false, port, peer, mainId, preId)
            || OwnsConnection(true, port, peer, mainId, preId);
    }

    private static bool OwnsConnection(bool ipv6, int port, int peer, int mainId, int? preId)
    {
        // TCP_TABLE_OWNER_PID_CONNECTIONS. Go dual-stack listeners can expose
        // an IPv4 loopback client as a mapped IPv6 connection.
        const uint connections = 4, insufficientBuffer = 122;
        var family = (uint)(ipv6 ? AddressFamily.InterNetworkV6 : AddressFamily.InterNetwork);
        var size = 0;
        if (GetExtendedTcpTable(null, ref size, false, family, connections, 0) != insufficientBuffer) return false;
        var table = new byte[size + 4096];
        size = table.Length;
        if (GetExtendedTcpTable(table, ref size, false, family, connections, 0) != 0) return false;

        var loopback = (ipv6 ? IPAddress.Loopback.MapToIPv6() : IPAddress.Loopback).GetAddressBytes();
        // MIB_TCP{6}ROW_OWNER_PID stores ports in network byte order.
        var rowSize = ipv6 ? 56 : 24;
        var count = BitConverter.ToInt32(table, 0);
        for (var i = 0; i < count; i++)
        {
            var row = table.AsSpan(4 + i * rowSize, rowSize);
            var pid = BitConverter.ToInt32(row[^4..]);
            if (pid != mainId && pid != preId) continue;
            if (BinaryPrimitives.ReadUInt16BigEndian(row[(ipv6 ? 20 : 8)..]) == port
                && BinaryPrimitives.ReadUInt16BigEndian(row[(ipv6 ? 44 : 16)..]) == peer
                && row[(ipv6 ? 0 : 4)..].StartsWith(loopback)
                && row[(ipv6 ? 24 : 12)..].StartsWith(loopback)) return true;
        }
        return false;
    }

    internal static bool TunReady(ECoreType type, bool requireIPv6, List<string>? excluded = null)
    {
        var name = WindowsSystemRouting.GetTunInterfaceName(type);
        var adapter = NetworkInterface.GetAllNetworkInterfaces().FirstOrDefault(n =>
            n.OperationalStatus == OperationalStatus.Up && name.Equals(n.Name, StringComparison.OrdinalIgnoreCase));
        if (adapter == null || !adapter.Supports(NetworkInterfaceComponent.IPv4)) return false;
        var properties = adapter.GetIPProperties();
        var v4 = properties.GetIPv4Properties()?.Index;
        var routes = WindowsSystemRouting.ReadRoutes(includeSpecific: true);
        if (v4 is not > 0 || !Covers(routes, (uint)v4, AddressFamily.InterNetwork, excluded, BestInterface)) return false;
        if (!requireIPv6 && !Utils.HasGlobalIPv6Address()) return true;
        if (!adapter.Supports(NetworkInterfaceComponent.IPv6)) return false;
        var v6 = properties.GetIPv6Properties()?.Index;
        return v6 is > 0 && Covers(routes, (uint)v6, AddressFamily.InterNetworkV6, excluded, BestInterface);
    }

    // Require complete coverage on this adapter (including split routes).
    // Separately check the OS choice against competing defaults. Addresses
    // are lookup keys only, never pinged or contacted.
    internal static bool Covers(IEnumerable<WindowsSystemRouting.Route> routes, uint index, AddressFamily family,
        List<string>? excluded, Func<string, uint?> best)
    {
        var own = routes.Where(r => r.InterfaceIndex == index && r.Destination.AddressFamily == family).ToArray();
        if (own.Length == 0) return false;
        var exceptions = new List<IPNetwork2>();
        foreach (var text in excluded ?? [])
        {
            if (IPNetwork2.TryParse(text, out var network) && network.AddressFamily == family)
                exceptions.Add(network);
        }
        if (!own.Any(r => r.PrefixLength == 0))
        {
            var ranges = own.Select(r => IPNetwork2.Parse($"{r.Destination}/{r.PrefixLength}")).Concat(exceptions);
            if (!IPNetwork2.Supernet(ranges.ToArray()).Any(net => net.Cidr == 0)) return false;
        }
        string[] probes = family == AddressFamily.InterNetwork
            ? ["45.67.89.123", "185.73.92.41", "9.9.9.9", "208.67.222.222"]
            : ["2001:4860:4860::8888", "2606:4700:4700::1111", "2a00:1450:4001::1"];
        var checkedRoute = false;
        foreach (var address in probes)
        {
            if (exceptions.Any(net => net.Contains(IPAddress.Parse(address)))) continue;
            if (best(address) != index) return false;
            checkedRoute = true;
        }
        return checkedRoute;
    }

    internal static uint? BestInterface(string address)
    {
        var socketAddress = new IPEndPoint(IPAddress.Parse(address), 0).Serialize();
        return GetBestInterfaceEx(socketAddress.Buffer.ToArray(), out var index) == 0 ? index : null;
    }

    [DllImport("iphlpapi.dll", ExactSpelling = true)]
    private static extern uint GetBestInterfaceEx(byte[] address, out uint index);

    [DllImport("iphlpapi.dll", ExactSpelling = true)]
    private static extern uint GetExtendedTcpTable([Out] byte[]? table, ref int size, bool order, uint family, uint type, uint reserved);
}
