namespace ServiceLib.Manager;

// The server must be reachable before the new tunnel can carry DNS.
internal static class ServiceTunEndpoint
{
    internal static bool CanResolve(CoreConfigContext context)
    {
        var dns = context.SimpleDnsItem;
        var host = context.Node.Address;
        return context.IsWindows && context.HasGlobalIPv6Address && context.RunCoreType == ECoreType.Xray
            && context.Node.ConfigType is EConfigType.SOCKS or EConfigType.HTTP or EConfigType.VLESS
                or EConfigType.VMess or EConfigType.Trojan or EConfigType.Shadowsocks
            && context.AllProxiesMap.Count == 1 && context.ProtectDomainList.Count == 1
            && Uri.CheckHostName(host) == UriHostNameType.Dns && context.ProtectDomainList.Contains(host)
            && context.SystemVpnInterface.IsNullOrEmpty() && context.FullConfigTemplate is not { Enabled: true }
            && context.RawDnsItem is not { Enabled: true } && context.SwitchGroupConfig == null
            && context.AppConfig.CoreBasicItem.BindInterface.IsNullOrEmpty()
            && context.AppConfig.CoreBasicItem.SendThrough.IsNullOrEmpty()
            && dns.UseSystemHosts != true && dns.Hosts.IsNullOrEmpty() && dns.BlockAAAAQuery != true
            && (dns.Strategy4ProxyDial.IsNullOrEmpty() || dns.Strategy4ProxyDial == Global.AsIs);
    }

    private static IPAddress[] Usable(IPAddress[] answers) =>
        answers.Where(ip => ip.AddressFamily == AddressFamily.InterNetworkV6
            && !ip.IsIPv4MappedToIPv6 && !ip.IsIPv6LinkLocal && !ip.IsIPv6Multicast
            && !ip.Equals(IPAddress.IPv6Any) && !IPAddress.IsLoopback(ip) && ip.ScopeId == 0).Distinct().ToArray();

    internal static async Task<CoreConfigContext> PrepareAsync(CoreConfigContext context, Func<bool> current,
        Func<string, CancellationToken, Task<IPAddress[]>>? lookup,
        Func<string, Uri, CancellationToken, Task<IPAddress[]>>? viaProxy = null)
    {
        var name = context.Node.Address;
        var fa = System.Globalization.CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "fa";
        void CheckCurrent()
        {
            if (!current() || name != context.Node.Address)
                throw new SwitchProtectionException(fa ? "اتصال تغییر کرد. دوباره تلاش کنید." : "Connection changed. Try again.");
        }

        CheckCurrent();
        IPAddress[] addresses = [];
        if (viaProxy != null)
        {
            var settings = context.SimpleDnsItem.RemoteDNS;
            if (string.IsNullOrWhiteSpace(settings)) settings = Global.DomainRemoteDNSAddress.First();
            using var budget = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            var servers = settings.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Distinct().ToArray();
            foreach (var item in servers)
            {
                if (budget.IsCancellationRequested) break;
                CheckCurrent();
                using var attempt = CancellationTokenSource.CreateLinkedTokenSource(budget.Token);
                attempt.CancelAfter(TimeSpan.FromMilliseconds(Math.Max(500, 5000 / servers.Length)));
                try
                {
                    if (TunProxyDns.Resolver(item) is not { } resolver) continue;
                    addresses = Usable(await viaProxy(name, resolver, attempt.Token).WaitAsync(attempt.Token));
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
        if (addresses.Length == 0)
        {
            // A standalone adapter already has its own configured bootstrap resolver.
            if (lookup == null) return context;
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            try { addresses = Usable(await lookup(name, timeout.Token).WaitAsync(timeout.Token)); }
            catch (Exception ex) when (ex is SocketException or OperationCanceledException or ArgumentException)
            {
                addresses = [];
            }
            CheckCurrent();
        }
        if (addresses.Length == 0)
            throw new SwitchProtectionException(fa
                ? "آدرس سرور روی این شبکه پیدا نشد. سرور دیگری انتخاب کنید یا دوباره تلاش کنید."
                : "Could not find an IPv6 address for this server. Choose another server or try again.");

        // Keep the original name for TLS, SNI and the profile. Only this
        // generated Xray configuration receives the transport addresses.
        var dns = JsonUtils.DeepCopy(context.SimpleDnsItem) ?? throw new SwitchProtectionException("TUN DNS");
        dns.Hosts = name + " " + string.Join(" ", addresses.Select(ip => ip.ToString()));
        dns.Strategy4ProxyDial = "ForceIPv6";
        return context with { SimpleDnsItem = dns };
    }
}
