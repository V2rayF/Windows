namespace ServiceLib.Manager;

// The server must be reachable before the new tunnel can carry DNS.
internal static class ServiceTunEndpoint
{
    private static bool Supported(ProfileItem node) =>
        node.ConfigType is EConfigType.SOCKS or EConfigType.HTTP or EConfigType.VLESS
            or EConfigType.VMess or EConfigType.Trojan or EConfigType.Shadowsocks;

    // ChildItems is in device-to-exit order. Only the first socket is dialled
    // on this machine. A later hop can use a name private to its predecessor.
    private static ProfileItem? Entry(CoreConfigContext context)
    {
        var root = context.Node;
        var nodes = context.AllProxiesMap;
        if (root.ConfigType != EConfigType.ProxyChain)
            return Supported(root) && nodes.Count == 1 && context.ProtectDomainList.Count == 1 ? root : null;

        var ids = Utils.String2List(root.GetProtocolExtra().ChildItems);
        if (ids is not { Count: >= 2 } || nodes.Count != ids.Count + 1
            || !nodes.TryGetValue(root.IndexId, out var chain) || chain != root
            || ids.Distinct(StringComparer.Ordinal).Count() != ids.Count) return null;
        HashSet<string> hosts = new(StringComparer.OrdinalIgnoreCase);
        foreach (var id in ids)
        {
            if (!nodes.TryGetValue(id, out var child) || child.IndexId != id || !Supported(child)) return null;
            if (Uri.CheckHostName(child.Address) == UriHostNameType.Dns) hosts.Add(child.Address);
        }
        return hosts.SetEquals(context.ProtectDomainList) ? nodes[ids[0]] : null;
    }

    internal static bool CanResolve(CoreConfigContext context, AddressFamily family = AddressFamily.InterNetworkV6)
    {
        var dns = context.SimpleDnsItem;
        var ipv4 = family == AddressFamily.InterNetwork;
        return context.IsWindows && context.RunCoreType == ECoreType.Xray
            && (ipv4 || family == AddressFamily.InterNetworkV6 && context.HasGlobalIPv6Address)
            && Entry(context)?.Address is { } host
            && Uri.CheckHostName(host) == UriHostNameType.Dns && context.ProtectDomainList.Contains(host)
            && context.SystemVpnInterface.IsNullOrEmpty() && context.FullConfigTemplate is not { Enabled: true }
            && context.RawDnsItem is not { Enabled: true } && context.SwitchGroupConfig == null
            && context.AppConfig.CoreBasicItem.BindInterface.IsNullOrEmpty()
            && context.AppConfig.CoreBasicItem.SendThrough.IsNullOrEmpty()
            && dns.UseSystemHosts != true && dns.Hosts.IsNullOrEmpty() && (ipv4 || dns.BlockAAAAQuery != true)
            && (dns.Strategy4ProxyDial.IsNullOrEmpty() || dns.Strategy4ProxyDial == Global.AsIs);
    }

    private static IPAddress[] Usable(IPAddress[] answers, AddressFamily family) =>
        answers.Where(ip => ip.AddressFamily == family && !IPAddress.IsLoopback(ip)
            && (family == AddressFamily.InterNetwork
                ? ip.GetAddressBytes() is [> 0 and < 224, ..] and not [169, 254, ..]
                : !ip.IsIPv4MappedToIPv6 && !ip.IsIPv6LinkLocal && !ip.IsIPv6Multicast
                    && !ip.Equals(IPAddress.IPv6Any) && ip.ScopeId == 0)).Distinct().ToArray();

    // A strict service tunnel also captures Windows DNS. A failing exit can
    // therefore disable both resolvers just as the user chooses another exit.
    // Keep only recent first-hop answers from this session, never profiles.
    internal sealed record Answer(string Host, IPAddress[] Addresses, long Received);
    internal sealed record Session(WindowsSystemRouting.TunUplink Uplink, string Settings, Answer[] Answers)
    {
        internal Answer? Find(string name, long now) => Answers.FirstOrDefault(a =>
            a.Host.Equals(name, StringComparison.OrdinalIgnoreCase) && now - a.Received is >= 0 and < 300_000);

        internal Session Remember(Answer answer) => this with
        {
            Answers = [answer, .. Answers.Where(a => !a.Host.Equals(answer.Host, StringComparison.OrdinalIgnoreCase)).Take(7)]
        };
    }

    internal static async Task<CoreConfigContext> PrepareAsync(CoreConfigContext context, Func<bool> current,
        Func<string, CancellationToken, Task<IPAddress[]>>? lookup,
        Func<string, Uri, CancellationToken, Task<IPAddress[]>>? viaProxy = null,
        AddressFamily family = AddressFamily.InterNetworkV6) =>
        (await PrepareSwitchAsync(context, current, lookup, viaProxy, new("", family), null)).Config;

    internal static async Task<(CoreConfigContext Config, Session? Next)> PrepareSwitchAsync(
        CoreConfigContext context, Func<bool> current, Func<string, CancellationToken, Task<IPAddress[]>>? lookup,
        Func<string, Uri, CancellationToken, Task<IPAddress[]>>? viaProxy,
        WindowsSystemRouting.TunUplink uplink, Session? previous)
    {
        var family = uplink.Family;
        var settingsKey = JsonUtils.Serialize(context.SimpleDnsItem);
        var session = lookup == null || string.IsNullOrEmpty(uplink.Network) ? null
            : previous?.Uplink == uplink && previous.Settings == settingsKey ? previous : new Session(uplink, settingsKey, []);
        var entry = Entry(context);
        var name = entry?.Address;
        var order = context.Node.ConfigType == EConfigType.ProxyChain ? context.Node.GetProtocolExtra().ChildItems : null;
        var fa = System.Globalization.CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "fa";
        void CheckCurrent()
        {
            if (!current() || settingsKey != JsonUtils.Serialize(context.SimpleDnsItem) || entry == null || entry != Entry(context) || name != entry.Address
                || order != null && order != context.Node.GetProtocolExtra().ChildItems)
                throw new SwitchProtectionException(fa ? "اتصال تغییر کرد. دوباره تلاش کنید." : "Connection changed. Try again.");
        }

        CheckCurrent();
        var recent = session?.Find(name!, Environment.TickCount64);
        IPAddress[] addresses = [];
        if (viaProxy != null)
        {
            var settings = context.SimpleDnsItem.RemoteDNS;
            if (string.IsNullOrWhiteSpace(settings)) settings = Global.DomainRemoteDNSAddress.First();
            var limit = recent == null ? 5000 : 2000;
            using var budget = new CancellationTokenSource(TimeSpan.FromMilliseconds(limit));
            var servers = settings.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Distinct().ToArray();
            foreach (var item in servers)
            {
                if (budget.IsCancellationRequested) break;
                CheckCurrent();
                using var attempt = CancellationTokenSource.CreateLinkedTokenSource(budget.Token);
                attempt.CancelAfter(TimeSpan.FromMilliseconds(Math.Max(500, limit / servers.Length)));
                try
                {
                    if (TunProxyDns.Resolver(item) is not { } resolver) continue;
                    addresses = Usable(await viaProxy(name!, resolver, attempt.Token).WaitAsync(attempt.Token), family);
                }
                catch (Exception ex) when (ex is IOException or SocketException or OperationCanceledException
                    or InvalidDataException or HttpRequestException or ArgumentException or FormatException or IndexOutOfRangeException)
                {
                    // The next configured remote resolver gets a chance before a local lookup.
                }
                CheckCurrent();
                if (addresses.Length != 0) break;
            }
        }
        CheckCurrent();
        // Always prefer a fresh result. Never refresh the age of a reused answer.
        var reuse = addresses.Length == 0 ? session?.Find(name!, Environment.TickCount64) : null;
        if (reuse != null) addresses = Usable(reuse.Addresses, family);
        if (addresses.Length == 0)
        {
            // A standalone adapter already has its own configured bootstrap resolver.
            if (lookup == null) return (context, null);
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            try { addresses = Usable(await lookup(name!, timeout.Token).WaitAsync(timeout.Token), family); }
            catch (Exception ex) when (ex is SocketException or OperationCanceledException or ArgumentException)
            {
                addresses = [];
            }
            CheckCurrent();
        }
        if (addresses.Length == 0)
            throw new SwitchProtectionException(fa
                ? "آدرس سرور روی این شبکه پیدا نشد. سرور دیگری انتخاب کنید یا دوباره تلاش کنید."
                : $"Could not find an {(family == AddressFamily.InterNetwork ? "IPv4" : "IPv6")} address for this server. Choose another server or try again.");

        // Keep the original name for TLS, SNI and the profile. Only this
        // generated Xray configuration receives the transport addresses.
        var dns = JsonUtils.DeepCopy(context.SimpleDnsItem) ?? throw new SwitchProtectionException("TUN DNS");
        dns.Hosts = name + " " + string.Join(" ", addresses.Select(ip => ip.ToString()));
        dns.Strategy4ProxyDial = family == AddressFamily.InterNetwork ? "ForceIPv4" : "ForceIPv6";
        if (reuse == null) session = session?.Remember(new Answer(name!, addresses, Environment.TickCount64));
        return (context with { SimpleDnsItem = dns, WindowsTunDialHost = name }, session);
    }
}
