namespace ServiceLib.ViewModels;

public enum DesktopMode { Tun, Proxy, Off }

public readonly record struct DesktopConnection(DesktopMode? Mode, WindowsProxyState Proxy, bool Pending = false,
    TunTestState TunTest = TunTestState.Untested)
{
    internal static DesktopConnection Observe(bool tun, WindowsProxyState proxy) => new(tun ? DesktopMode.Tun : proxy switch
    {
        WindowsProxyState.Proxy or WindowsProxyState.Pac => DesktopMode.Proxy,
        WindowsProxyState.Unknown => null,
        _ => DesktopMode.Off
    }, proxy);

    public ESysProxyType ProxyType => Proxy switch
    {
        WindowsProxyState.Proxy => ESysProxyType.ForcedChange,
        WindowsProxyState.Pac => ESysProxyType.Pac,
        WindowsProxyState.Off => ESysProxyType.ForcedClear,
        _ => ESysProxyType.Unchanged
    };
}

public partial class StatusBarViewModel
{
    internal Func<DesktopMode, ESysProxyType, bool, Func<bool>, Task>? ChangeDesktopMode { get; set; }
    private int _selection;
    private readonly ManualTunTest _tunTest = new();

    private TunTarget? ActiveTun()
    {
        var core = CoreManager.Instance;
        return core.RunningTun && !core.SwitchBlocked && !WindowsNetworkService.Unavailable
            ? new(core.TunGeneration, SystemNetworkState.Version, AppManager.Instance.GetLocalPort(EInboundProtocol.socks), core.RunningProfileId)
            : null;
    }

    // User action only. Use the same test URL and local SOCKS listener as
    // the existing latency test. Never retry directly or update a server row.
    public async Task TestCurrentTunAsync()
    {
        if (!OperatingSystem.IsWindows() || Connection is not { Mode: DesktopMode.Tun, Pending: false }) return;
        var finished = await _tunTest.RunAsync(ActiveTun, CoreManager.Instance.TunPathsReady,
            (port, ct) => ConnectionHandler.GetRealPingTime(new WebProxy($"socks5://{Global.Loopback}:{port}"), ct),
            RefreshDesktopMode);
        if (finished && _tunTest.State == TunTestState.Failed)
            NoticeManager.Instance.Enqueue(System.Globalization.CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "fa"
                ? "اتصال تأیید نشد. برای اتصال دوباره TUN را بزنید یا پروکسی را انتخاب کنید. بعضی برنامه‌ها از پروکسی استفاده نمی‌کنند."
                : "Connection unconfirmed. Select TUN to reconnect or choose Proxy. Some apps ignore Proxy.");
    }
    public DesktopConnection Connection { get; private set; } = new(DesktopMode.Off, WindowsProxyState.Off);
    public EventChannel<DesktopConnection> ConnectionChanged { get; } = new();

    private void PublishConnection(DesktopConnection next)
    {
        if (Connection == next) return;
        Connection = next;
        ConnectionChanged.Publish(next);
    }

    public void RefreshDesktopMode() => ReadMode(false);

    internal void CancelDesktopSelection()
    {
        // A Stop arriving during the click coalescing delay must win over Start.
        ++_selection;
        if (Connection.Pending) ReadMode(true);
    }

    private void ReadMode(bool finish)
    {
        if (ChangeDesktopMode == null || Connection.Pending && !finish) return;
        var core = CoreManager.Instance;
        var state = SysProxyHandler.InspectWindows(_config);
        var next = DesktopConnection.Observe(core.RunningTun, state);
        if (core.SwitchBlocked || (core.HasTunCore && !core.RunningTun)) next = next with { Mode = null };
        next = next with { TunTest = _tunTest.Observe(next.Mode == DesktopMode.Tun ? ActiveTun() : null) };
        BlSystemProxyClear = state == WindowsProxyState.Off;
        BlSystemProxySet = state == WindowsProxyState.Proxy;
        BlSystemProxyNothing = state == WindowsProxyState.Other;
        BlSystemProxyPac = state == WindowsProxyState.Pac;
        PublishConnection(next);
    }

    public Task SelectModeAsync(DesktopMode mode) => SelectAsync(mode,
        mode == DesktopMode.Proxy ? ESysProxyType.ForcedChange : ESysProxyType.ForcedClear);

    public Task SelectDesktopProxyAsync(ESysProxyType type) => SelectAsync(type switch
    {
        ESysProxyType.ForcedChange or ESysProxyType.Pac => DesktopMode.Proxy,
        ESysProxyType.Unchanged when EnableTun => DesktopMode.Tun,
        _ => DesktopMode.Off
    }, type);

    private async Task SelectAsync(DesktopMode mode, ESysProxyType proxy)
    {
        if (ChangeDesktopMode == null) return;
        var request = ++_selection;
        var retry = mode == DesktopMode.Tun && Connection is { Mode: DesktopMode.Tun, TunTest: TunTestState.Failed };
        _tunTest.Observe(null);
        bool Superseded() => request != _selection;
        PublishConnection(new(mode, Connection.Proxy, true));
        try
        {
            // Start the indicator immediately. Coalesce clicks before the expensive core change.
            await Task.Delay(100);
            if (!Superseded()) await ChangeDesktopMode(mode, proxy, retry, Superseded);
        }
        catch (Exception ex)
        {
            Logging.SaveLog(nameof(SelectAsync), ex);
            NoticeManager.Instance.Enqueue(ResUI.OperationFailed);
        }
        finally
        {
            if (!Superseded()) ReadMode(true);
        }
    }

    internal void UpdateDesktopSelection(bool tun, ESysProxyType proxy)
    {
        // Assign the backing configuration first so reactive legacy bindings are inert.
        _config.TunModeItem.EnableTun = tun;
        _config.SystemProxyItem.SysProxyType = proxy;
        EnableTun = tun;
        SystemProxySelected = (int)proxy;
    }
}

public partial class MainWindowViewModel
{
    public Func<bool, Func<bool>, Task>? RequestAdministratorAsync { get; set; }
    public Func<Func<bool>, Task<bool>>? ConfirmTunServiceAsync { get; set; }

    private async Task ChangeDesktopModeAsync(DesktopMode mode, ESysProxyType proxy, bool retry, Func<bool> superseded)
    {
        if (DesignMode || _stopPending) return;
        var core = CoreManager.Instance;
        var tun = mode == DesktopMode.Tun;
        if (tun && (!WindowsNetworkService.Active || WindowsNetworkService.Unavailable) && ConfirmTunServiceAsync != null)
        {
            if (!await ConfirmTunServiceAsync(() => _stopPending || superseded())) return;
        }
        if (tun && !WindowsNetworkService.Active && !Utils.IsAdministrator())
        {
            // The desktop owner confirms and starts the replacement before changing
            // any live state. Exit needs the reload semaphore, so do not hold it here.
            if (RequestAdministratorAsync != null)
                await RequestAdministratorAsync(true, () => _stopPending || superseded());
            else
                NoticeManager.Instance.Enqueue(ResUI.OperationFailed);
            return;
        }
        await _reloadSemaphore.WaitAsync();
        var oldTun = _config.TunModeItem.EnableTun;
        var oldProxy = _config.SystemProxyItem.SysProxyType;
        try
        {
            if (superseded() || _stopPending) return;
            if (core.SwitchBlocked && mode == DesktopMode.Off)
            {
                NoticeManager.Instance.Enqueue(GroupText("Network blocked. Use Stop to disconnect.",
                    "شبکه مسدود است. برای قطع اتصال، توقف را بزنید."));
                return;
            }
            if (tun && WindowsNetworkService.Active)
            {
                try { await WindowsNetworkService.ValidateTunnelAsync(_config, AppManager.Instance.GetLocalPort(EInboundProtocol.socks)); }
                catch (Exception error)
                {
                    NoticeManager.Instance.Enqueue(error.Message);
                    return;
                }
            }
            var wasTun = core.HasTunCore;
            var restart = retry || wasTun != tun || (tun && !core.RunningTun) || core.SwitchBlocked ||
                (WindowsNetworkService.Active && _config.GuiItem.KillSwitch && core.IsRunning &&
                    (mode == DesktopMode.Off || !WindowsNetworkService.Armed)) ||
                (!core.IsRunning && mode != DesktopMode.Off);
            StatusBarViewModel.UpdateDesktopSelection(tun, proxy);
            // Keep the existing listener until the new tunnel is protected. In the reverse
            // direction install the system proxy before tearing down the tunnel.
            if (!tun || !restart)
            {
                if (!await SysProxyHandler.UpdateSysProxy(_config, false, requested: true))
                    throw new InvalidOperationException("Windows proxy");
            }
            if (restart)
            {
                core.LeavingTunForOff = wasTun && mode == DesktopMode.Off;
                if (_observingGroups) _requestedGroupId ??= _config.SelectedSwitchGroupId;
                CancelGroupOperation();
                await ReloadLockedAsync();
                if (!core.SwitchBlocked && (!core.IsRunning || core.RunningTun != tun || core.HasTunCore != tun))
                    throw new InvalidOperationException("Connection mode");
            }
            if (await ConfigHandler.SaveConfig(_config) != 0) NoticeManager.Instance.Enqueue(ResUI.OperationFailed);
        }
        catch
        {
            if (!core.SwitchBlocked)
            {
                StatusBarViewModel.UpdateDesktopSelection(oldTun, oldProxy);
                await SysProxyHandler.UpdateSysProxy(_config, !core.IsRunning);
            }
            throw;
        }
        finally
        {
            core.LeavingTunForOff = false;
            await FinishReloadAsync();
        }
    }
}
