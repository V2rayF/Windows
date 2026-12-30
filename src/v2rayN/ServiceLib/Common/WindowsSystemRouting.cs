#if NETWORK_SERVICE
using System.Collections.Generic;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
#else
using System.Runtime.CompilerServices;

[assembly: InternalsVisibleTo("ServiceLib.Tests")]
#endif

namespace ServiceLib.Common;

/// <summary>Reads the system's full-tunnel routes without changing network settings.</summary>
public static class WindowsSystemRouting
{
    internal record Adapter(string Name, string Description, NetworkInterfaceType Type, uint Index, bool GlobalIPv6 = true);
    internal record Route(uint InterfaceIndex, IPAddress Destination, int PrefixLength, uint Metric);

#if !NETWORK_SERVICE
    // Separate installations must not reuse each other's TUN adapter, or mistake it for
    // their own when choosing an upstream VPN. Keep the name stable across app restarts.
    public static string GetTunInterfaceName(ECoreType coreType)
    {
        var directory = Path.GetFullPath(Utils.GetBaseDirectory()).TrimEnd('\\', '/').ToUpperInvariant();
        var id = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(directory)))[..8];
        var suffix = coreType switch { ECoreType.Xray => "xray", ECoreType.mihomo => "mihomo", _ => "singbox" };
        return $"v2rayN_{id}_{suffix}";
    }

    public static string GetTunAddress(string? configuredAddress, bool isWindows, bool ipv6)
    {
        var candidates = ipv6 ? Global.TunIPv6Address : Global.TunIPv4Address;
        if (!configuredAddress.IsNullOrEmpty())
        {
            return configuredAddress;
        }
        if (!isWindows)
        {
            return candidates.First();
        }
        var ownInterfaces = new[] { GetTunInterfaceName(ECoreType.Xray), GetTunInterfaceName(ECoreType.sing_box), GetTunInterfaceName(ECoreType.mihomo) };
        var addresses = NetworkInterface.GetAllNetworkInterfaces()
            .Where(ni => ni.OperationalStatus == OperationalStatus.Up && !ownInterfaces.Contains(ni.Name, StringComparer.OrdinalIgnoreCase))
            .SelectMany(ni => ni.GetIPProperties().UnicastAddresses)
            .Select(ua => ua.Address);
        return SelectTunAddress(candidates, addresses);
    }

    internal static string SelectTunAddress(IReadOnlyList<string> candidates, IEnumerable<IPAddress> addresses)
    {
        var occupied = addresses.ToList();
        return candidates.First(candidate => !occupied.Any(IPNetwork2.Parse(candidate).Contains));
    }

    public static string? GetSystemVpnInterface()
    {
        if (!OperatingSystem.IsWindows())
        {
            return null;
        }

        try
        {
            return SelectVpnInterface(ReadActiveAdapters(vpnOnly: true), ReadRoutes(),
                [GetTunInterfaceName(ECoreType.Xray), GetTunInterfaceName(ECoreType.sing_box), GetTunInterfaceName(ECoreType.mihomo)]);
        }
        catch (Exception ex)
        {
            // Leave ordinary OS routing intact if route discovery is unavailable.
            Logging.SaveLog(nameof(WindowsSystemRouting), ex);
            return null;
        }
    }

#endif
    private static List<Adapter> ReadActiveAdapters(bool vpnOnly)
    {
        List<Adapter> adapters = [];
        foreach (var ni in NetworkInterface.GetAllNetworkInterfaces().Where(ni => ni.OperationalStatus == OperationalStatus.Up))
        {
            var adapter = new Adapter(ni.Name, ni.Description, ni.NetworkInterfaceType, 0);
            if (vpnOnly && !IsVpn(adapter)) continue;
            try
            {
                var properties = ni.GetIPProperties();
                var index = ni.Supports(NetworkInterfaceComponent.IPv4)
                    ? properties.GetIPv4Properties()?.Index
                    : ni.Supports(NetworkInterfaceComponent.IPv6) ? properties.GetIPv6Properties()?.Index : null;
                if (index is > 0)
                {
                    var global = !vpnOnly && properties.UnicastAddresses.Any(ua =>
                        ua.Address.AddressFamily == AddressFamily.InterNetworkV6 && (ua.Address.GetAddressBytes()[0] & 0xE0) == 0x20);
                    adapters.Add(adapter with { Index = (uint)index.Value, GlobalIPv6 = global });
                }
            }
            catch (NetworkInformationException)
            {
                // Filter/miniport adapters without an IP stack must not hide a working uplink.
            }
        }
        return adapters;
    }

#if NETWORK_SERVICE
    internal static string? GetIPv6OnlyInterface(string adapterName)
    {
        // Derive the uplink from the service's own route snapshot. The pipe
        // must never accept an interface name supplied by a desktop client.
        try { return SelectIPv6OnlyInterface(ReadActiveAdapters(false), ReadRoutes(), new[] { adapterName }); }
        catch (Exception) { return null; }
    }
#else
    // A previous TUN can still own the best route while we prepare its replacement.
    // Look on the selected uplink itself, including a local DNS server's subnet.
    internal static bool HasUplinkRoute(string upstream, string address)
    {
        var adapter = ReadActiveAdapters(false).FirstOrDefault(a => a.Name == upstream);
        if (adapter == null) return false;
        return MatchesRoute(adapter.Index, IPAddress.Parse(address), ReadRoutes(includeSpecific: true));
    }

    internal static bool MatchesRoute(uint index, IPAddress destination, IEnumerable<Route> routes) =>
        routes.Any(r => r.InterfaceIndex == index && r.Destination.AddressFamily == destination.AddressFamily
            && new System.Net.IPNetwork(r.Destination, r.PrefixLength).Contains(destination));

    internal static string? GetIPv6OnlyInterface() =>
        GetSingleStackUplink() is { Family: AddressFamily.InterNetworkV6 } uplink ? uplink.Name : null;

    internal static TunUplink? GetSingleStackUplink()
    {
        if (!OperatingSystem.IsWindows()) return null;
        try
        {
            var selected = SelectSingleStackUplink(ReadActiveAdapters(vpnOnly: false), ReadRoutes(),
                [GetTunInterfaceName(ECoreType.Xray), GetTunInterfaceName(ECoreType.sing_box), GetTunInterfaceName(ECoreType.mihomo)]);
            if (selected == null) return null;
            // TUN itself changes the route generation. Compare the underlying
            // adapter and its addresses across two completed switches instead.
            var adapter = NetworkInterface.GetAllNetworkInterfaces().FirstOrDefault(n => n.Name == selected.Name);
            if (adapter == null) return null;
            var properties = adapter.GetIPProperties();
            string Addresses(IEnumerable<IPAddress> values) => string.Join(",", values
                .Where(a => a.AddressFamily == selected.Family).Select(a => a.ToString()).Order(StringComparer.Ordinal));
            var local = Addresses(properties.UnicastAddresses.Select(a => a.Address));
            var gateways = Addresses(properties.GatewayAddresses.Select(a => a.Address));
            return selected with { Network = local.Length == 0 ? null : $"{adapter.Id}|{local}|{gateways}" };
        }
        catch (Exception ex)
        {
            Logging.SaveLog(nameof(GetSingleStackUplink), ex);
            return null;
        }
    }

#endif
    internal record TunUplink(string Name, AddressFamily Family, string? Network = null);

    internal static string? SelectIPv6OnlyInterface(IEnumerable<Adapter> adapters, IReadOnlyList<Route> routes,
        IReadOnlyList<string> ownInterfaces) =>
        SelectSingleStackUplink(adapters, routes, ownInterfaces) is { Family: AddressFamily.InterNetworkV6 } uplink
            ? uplink.Name : null;

    internal static TunUplink? SelectSingleStackUplink(IEnumerable<Adapter> adapters, IReadOnlyList<Route> routes,
        IReadOnlyList<string> ownInterfaces)
    {
        // A reload can still see the previous TUN's defaults. Never bind to it,
        // or guess between competing uplinks during a network change.
        var active = adapters.ToDictionary(a => a.Index);
        TunUplink? upstream = null;
        foreach (var group in routes.Where(r => r.PrefixLength <= 1).GroupBy(r => r.InterfaceIndex))
        {
            if (!active.TryGetValue(group.Key, out var adapter)) return null;
            if (ownInterfaces.Contains(adapter.Name, StringComparer.OrdinalIgnoreCase)) continue;
            var family = group.First().Destination.AddressFamily;
            if (upstream != null || IsVpn(adapter) || group.Any(r => r.Destination.AddressFamily != family)
                || (family == AddressFamily.InterNetworkV6 && !adapter.GlobalIPv6)
                || !HasFullCoverage(group)) return null;
            upstream = new TunUplink(adapter.Name, family);
        }
        return upstream;
    }

    internal static string? SelectVpnInterface(IEnumerable<Adapter> adapters, IReadOnlyList<Route> routes,
        IReadOnlyList<string> ownInterfaces)
    {
        // An installed/up adapter alone is not evidence of a global VPN. Require a
        // default route or both /1 routes (OpenVPN's redirect-gateway def1).
        return adapters
            .Where(a => !ownInterfaces.Contains(a.Name, StringComparer.OrdinalIgnoreCase) && IsVpn(a))
            .Select(a => new
            {
                a.Name,
                Routes = routes.Where(r => r.InterfaceIndex == a.Index).ToList(),
            })
            .SelectMany(a => a.Routes.GroupBy(r => r.Destination.AddressFamily)
                .Where(HasFullCoverage)
                .Select(group => new
                {
                    a.Name,
                    Family = group.Key,
                    Metric = group.Min(r => r.Metric),
                }))
            .OrderBy(a => a.Family == AddressFamily.InterNetwork ? 0 : 1)
            .ThenBy(a => a.Metric)
            .ThenBy(a => a.Name, StringComparer.OrdinalIgnoreCase)
            .Select(a => a.Name)
            .FirstOrDefault();
    }

    private static bool IsVpn(Adapter adapter)
    {
        // Wintun reports IANA ifType propVirtual (53), which has no named .NET enum value.
        if (adapter.Type is NetworkInterfaceType.Ppp or NetworkInterfaceType.Tunnel || (int)adapter.Type == 53)
        {
            return true;
        }
        var text = $"{adapter.Name} {adapter.Description}";
        return new[] { "vpn", "wintun", "wireguard", "sing-tun", "tap-windows", "tun/tap", "virtual", "tunnel" }
            .Any(keyword => text.IndexOf(keyword, StringComparison.OrdinalIgnoreCase) >= 0);
    }

    private static bool HasFullCoverage(IEnumerable<Route> routes)
    {
        var halves = 0;
        foreach (var route in routes)
        {
            var address = route.Destination.GetAddressBytes();
            if (route.PrefixLength == 0 && address.All(b => b == 0))
            {
                return true;
            }
            if (route.PrefixLength == 1 && address.Skip(1).All(b => b == 0))
            {
                halves |= address[0] switch { 0 => 1, 128 => 2, _ => 0 };
            }
        }
        return halves == 3;
    }

    internal static List<Route> ReadRoutes(bool includeSpecific = false)
    {
        var error = GetIpForwardTable2(0, out var table);
        if (error != 0)
        {
            throw new Win32Exception((int)error);
        }
        try
        {
            var count = Marshal.ReadInt32(table);
            var offset = Marshal.OffsetOf<NativeTable>(nameof(NativeTable.FirstRoute)).ToInt32();
            var size = Marshal.SizeOf<NativeRoute>();
            List<Route> routes = [];
            for (var i = 0; i < count; i++)
            {
                var row = Marshal.PtrToStructure<NativeRoute>(table + offset + i * size);
                var prefix = row.Destination;
                if (row.Loopback != 0 || row.ValidLifetime == 0 || (!includeSpecific && prefix.PrefixLength > 1)
                    || prefix.Address.Family is not (2 or 23))
                {
                    continue;
                }
                var address = prefix.Address.Family == 2
                    ? new IPAddress(BitConverter.GetBytes(prefix.Address.IPv4))
                    : new IPAddress([.. BitConverter.GetBytes(prefix.Address.IPv6Low), .. BitConverter.GetBytes(prefix.Address.IPv6High)]);
                routes.Add(new Route(row.InterfaceIndex, address, prefix.PrefixLength, row.Metric));
            }
            return routes;
        }
        finally
        {
            FreeMibTable(table);
        }
    }

    [StructLayout(LayoutKind.Explicit, Size = 28, Pack = 4)]
    private struct NativeAddress
    {
        [FieldOffset(0)] public ushort Family;
        [FieldOffset(4)] public uint IPv4;
        [FieldOffset(8)] public ulong IPv6Low;
        [FieldOffset(16)] public ulong IPv6High;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativePrefix
    {
        public NativeAddress Address;
        public byte PrefixLength;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRoute
    {
        public ulong InterfaceLuid;
        public uint InterfaceIndex;
        public NativePrefix Destination;
        public NativeAddress NextHop;
        public byte SitePrefixLength;
        public uint ValidLifetime;
        public uint PreferredLifetime;
        public uint Metric;
        public uint Protocol;
        public byte Loopback;
        public byte AutoconfigureAddress;
        public byte Publish;
        public byte Immortal;
        public uint Age;
        public uint Origin;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeTable
    {
        public uint Count;
        public NativeRoute FirstRoute;
    }

    [DllImport("iphlpapi.dll", ExactSpelling = true)]
    private static extern uint GetIpForwardTable2(ushort family, out nint table);

    [DllImport("iphlpapi.dll", ExactSpelling = true)]
    private static extern void FreeMibTable(nint memory);
}
