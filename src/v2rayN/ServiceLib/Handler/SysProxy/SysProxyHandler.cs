namespace ServiceLib.Handler.SysProxy;

public static class SysProxyHandler
{
    private static readonly string _tag = "SysProxyHandler";
    private static readonly Lazy<PacManager> _pacManager = new(() => new PacManager());

    [SupportedOSPlatform("windows")]
    private static readonly WindowsProxySession Desktop = new(ProxySettingWindows.ReadConnection,
        ProxySettingWindows.WriteConnection, ProxySettingWindows.EnumerateRasEntries);

    private static string PacPrefix => $"{Global.HttpProtocol}{Global.Loopback}:{AppManager.Instance.GetLocalPort(EInboundProtocol.pac)}/pac?";

    internal static WindowsProxyState InspectWindows(Config config)
    {
        if (!OperatingSystem.IsWindows() || !CoreManager.Instance.ProtectSwitches) return WindowsProxyState.Unknown;
        try
        {
            var (server, _) = GetWindowsProxyString(config, AppManager.Instance.GetLocalPort(EInboundProtocol.socks));
            return Desktop.Inspect(server, PacPrefix);
        }
        catch (Exception ex) when (ex is ExternalException or DllNotFoundException or EntryPointNotFoundException)
        {
            return WindowsProxyState.Unknown;
        }
    }

    internal static bool ExternalOverride => OperatingSystem.IsWindows() && Desktop.Yielded;

    private static async Task<bool> UpdateDesktopAsync(Config config, int port, bool stop, bool requested)
    {
        if (!OperatingSystem.IsWindows()) return false;
        var (server, bypass) = GetWindowsProxyString(config, port);
        var type = config.SystemProxyItem.SysProxyType;
        if (type == ESysProxyType.Unchanged && !stop) return true;
        if (stop || type is ESysProxyType.ForcedClear or ESysProxyType.Unchanged)
        {
            var released = Desktop.Release(server, PacPrefix, requested);
            if (released && _pacManager.IsValueCreated) _pacManager.Value.Stop();
            return released;
        }

        var pac = type == ESysProxyType.Pac;
        if (pac) await _pacManager.Value.StartAsync(port, AppManager.Instance.GetLocalPort(EInboundProtocol.pac));
        var target = pac
            ? new WindowsProxySettings(WindowsProxySettings.Direct | WindowsProxySettings.Automatic, "", "", $"{PacPrefix}t={DateTime.Now.Ticks}")
            : new WindowsProxySettings(WindowsProxySettings.Direct | WindowsProxySettings.Manual, server, bypass, "");
        var applied = Desktop.Apply(target, server, PacPrefix, requested);
        if (applied && (!pac || Desktop.Yielded) && _pacManager.IsValueCreated) _pacManager.Value.Stop();
        return applied;
    }

    public static async Task<bool> UpdateSysProxy(Config config, bool forceDisable, bool requested = false)
    {
        var type = config.SystemProxyItem.SysProxyType;

        if (forceDisable && type != ESysProxyType.Unchanged)
        {
            type = ESysProxyType.ForcedClear;
        }

        try
        {
            var port = AppManager.Instance.GetLocalPort(EInboundProtocol.socks);
            if (port <= 0)
            {
                return false;
            }
            if (OperatingSystem.IsWindows() && CoreManager.Instance.ProtectSwitches)
                return await Task.Run(() => UpdateDesktopAsync(config, port, forceDisable, requested));
            switch (type)
            {
                case ESysProxyType.ForcedChange when Utils.IsWindows():
                    var (strProxy, strExceptions) = GetWindowsProxyString(config, port);
                    if (!ProxySettingWindows.SetProxy(strProxy, strExceptions, 2)) return false;
                    break;

                case ESysProxyType.ForcedChange when Utils.IsLinux():
                    var exceptions = SanitizeExceptions(config);
                    await ProxySettingLinux.SetProxy(Global.Loopback, port, exceptions);
                    break;

                case ESysProxyType.ForcedChange when Utils.IsMacOS():
                    var exceptions2 = SanitizeExceptions(config);
                    await ProxySettingOSX.SetProxy(Global.Loopback, port, exceptions2);
                    break;

                case ESysProxyType.ForcedClear when Utils.IsWindows():
                    if (!ProxySettingWindows.UnsetProxy()) return false;
                    break;

                case ESysProxyType.ForcedClear when Utils.IsLinux():
                    await ProxySettingLinux.UnsetProxy();
                    break;

                case ESysProxyType.ForcedClear when Utils.IsMacOS():
                    await ProxySettingOSX.UnsetProxy();
                    break;

                case ESysProxyType.Pac when Utils.IsWindows():
                    if (!await SetWindowsProxyPac(port)) return false;
                    break;
            }

            if (type != ESysProxyType.Pac && Utils.IsWindows())
            {
                _pacManager.Value.Stop();
            }
        }
        catch (Exception ex)
        {
            Logging.SaveLog(_tag, ex);
            return false;
        }
        return true;
    }

    private static string SanitizeExceptions(Config config)
    {
        var exceptions = config.SystemProxyItem.SystemProxyExceptions;
        if (exceptions.IsNullOrEmpty())
        {
            return string.Empty;
        }

        var items = exceptions
            .Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            .Select(item => item.Replace(" ", string.Empty))
            .Where(item => item.Length > 0);

        return string.Join(',', items);
    }

    private static (string strProxy, string strExceptions) GetWindowsProxyString(Config config, int port)
    {
        var strExceptions = config.SystemProxyItem.SystemProxyExceptions?.Replace(" ", "") ?? "";
        if (config.SystemProxyItem.NotProxyLocalAddress)
        {
            strExceptions = $"<local>;{strExceptions}";
        }

        var strProxy = string.Empty;
        if (config.SystemProxyItem.SystemProxyAdvancedProtocol.IsNullOrEmpty())
        {
            strProxy = $"{Global.Loopback}:{port}";
        }
        else
        {
            strProxy = config.SystemProxyItem.SystemProxyAdvancedProtocol
                .Replace("{ip}", Global.Loopback)
                .Replace("{http_port}", port.ToString())
                .Replace("{socks_port}", port.ToString());
        }

        return (strProxy, strExceptions);
    }

    [SupportedOSPlatform("windows")]
    internal static bool MatchesCurrentProxy(Config config, int port)
    {
        if (!OperatingSystem.IsWindows()) return false;
        var mode = config.SystemProxyItem.SysProxyType;
        if (mode == ESysProxyType.ForcedChange)
            return ProxySettingWindows.Matches(GetWindowsProxyString(config, port).strProxy, false);
        if (mode == ESysProxyType.Pac)
            return ProxySettingWindows.Matches($"{Global.HttpProtocol}{Global.Loopback}:{AppManager.Instance.GetLocalPort(EInboundProtocol.pac)}/pac?", true);
        return config.TunModeItem.EnableTun;
    }

    [SupportedOSPlatform("windows")]
    private static async Task<bool> SetWindowsProxyPac(int port)
    {
        var portPac = AppManager.Instance.GetLocalPort(EInboundProtocol.pac);
        await _pacManager.Value.StartAsync(port, portPac);
        var strProxy = $"{Global.HttpProtocol}{Global.Loopback}:{portPac}/pac?t={DateTime.Now.Ticks}";
        return ProxySettingWindows.SetProxy(strProxy, "", 4);
    }
}
