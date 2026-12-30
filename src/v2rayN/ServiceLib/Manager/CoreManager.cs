namespace ServiceLib.Manager;

/// <summary>
/// Core process processing class
/// </summary>
public class CoreManager
{
    private static readonly Lazy<CoreManager> _instance = new(() => new());
    public static CoreManager Instance => _instance.Value;
    private Config _config;

    [SupportedOSPlatform("windows")]
    private WindowsJobService? _processJob;

    private ProcessService? _processService;
    private ProcessService? _processPreService;
    private bool _linuxSudo = false;
    private Func<bool, string, Task>? _updateFunc;
    private const string _tag = "CoreHandler";

    // RunningCoreType describes the last chosen core, not its process lifetime.
    // The desktop shell needs the actual main process and the profile it loaded.
    public bool IsRunning
    {
        get
        {
            try
            {
                return _processService is { HasExited: false };
            }
            catch (InvalidOperationException)
            {
                // A concurrent stop may already have disposed the process.
                return false;
            }
        }
    }

    public string? RunningProfileId { get; private set; }
    public string? RunningProfileName { get; private set; }

    private ConnectionSwitchGuard? _switchGuard;
    private ECoreType? _tunCore;
    private bool _requiresPre;
    private bool _serviceTun;
    private ServiceTunEndpoint.Session? _tunSession;

    public bool SwitchBlocked => _switchGuard?.Blocked == true || WindowsNetworkService.Blocked;
    internal bool ProtectSwitches => _switchGuard != null;
    internal bool RunningTun
    {
        get
        {
            try { return IsRunning && _tunCore.HasValue && (!_serviceTun || WindowsNetworkService.Tunnel && !WindowsNetworkService.Unavailable)
                    && (!_requiresPre || _processPreService is { HasExited: false }); }
            catch (InvalidOperationException) { return false; }
        }
    }
    internal bool HasTunCore => _tunCore.HasValue;
    // Set only inside an explicit Off request holding the desktop reload lock.
    internal bool LeavingTunForOff { get; set; }

    [SupportedOSPlatform("windows")]
    public void EnableSwitchProtection() => _switchGuard ??= new(() => new WindowsSwitchBlock());

    [SupportedOSPlatform("windows")]
    internal void ProtectElevatedRestart()
    {
        EnableSwitchProtection();
        _switchGuard!.BeforeStop(true, true, ESysProxyType.ForcedClear);
    }

    internal bool VerifyingProxy => _switchGuard?.ProxyPending == true;

    internal async Task<bool> ApplyConnectionAsync(Func<bool> superseded)
    {
        var mode = _config.SystemProxyItem.SysProxyType;
        var port = AppManager.Instance.GetLocalPort(EInboundProtocol.socks);
        var applied = await SysProxyHandler.UpdateSysProxy(_config, false);
        if (!OperatingSystem.IsWindows() || (!SwitchBlocked && !VerifyingProxy))
        {
            if (!applied && ProtectSwitches) NoticeManager.Instance.Enqueue($"Windows proxy · {ResUI.OperationFailed}");
            return true;
        }
        return await ConfirmWindowsSwitchAsync(superseded, mode, port, applied);
    }

    [SupportedOSPlatform("windows")]
    private async Task<bool> ConfirmWindowsSwitchAsync(Func<bool> superseded, ESysProxyType mode, int port, bool applied)
    {
        var main = _processService;
        var pre = _processPreService;
        var tun = _tunCore;
        bool Current() => !superseded() && mode == _config.SystemProxyItem.SysProxyType
            && tun.HasValue == _config.TunModeItem.EnableTun
            && port == AppManager.Instance.GetLocalPort(EInboundProtocol.socks);
        bool Alive() => main != null && main == _processService && !main.HasExited
            && (!_requiresPre || (pre != null && pre == _processPreService && !pre.HasExited));

        if (!Current()) return false;
        var off = (LeavingTunForOff || WindowsNetworkService.Active) && tun == null && mode == ESysProxyType.ForcedClear;
        if (!applied || (!off && tun == null && mode is not (ESysProxyType.ForcedChange or ESysProxyType.Pac)))
            throw new SwitchProtectionException($"Windows proxy · {ResUI.OperationFailed}");

        var ready = await _switchGuard!.CompleteAsync(() => !Current(), Alive,
            token => WindowsSwitchReadiness.CheckListenerAsync(port, main!.Id, pre?.Id, token),
            () => tun == null || (!_serviceTun || WindowsNetworkService.Tunnel) && WindowsSwitchReadiness.TunReady(tun.Value, _config.TunModeItem.EnableIPv6Address,
                _config.TunModeItem.RouteExcludeAddress),
            () => off ? SysProxyHandler.InspectWindows(_config) is WindowsProxyState.Off or WindowsProxyState.Other or WindowsProxyState.AutoDetect
                : SysProxyHandler.MatchesCurrentProxy(_config, port), TimeSpan.FromSeconds(10));
        if (ready && WindowsNetworkService.Active && WindowsNetworkService.Blocked)
        {
            if (!Current() || !Alive()) return false;
            if (off) await WindowsNetworkService.ResetAsync();
            else await WindowsNetworkService.ReadyAsync(main!.Id, pre?.Id, _config.GuiItem.KillSwitch, _serviceTun);
        }
        return ready;
    }

    public async Task Init(Config config, Func<bool, string, Task> updateFunc)
    {
        _config = config;
        _updateFunc = updateFunc;

        //Copy the bin folder to the storage location (for init)
        if (Environment.GetEnvironmentVariable(Global.LocalAppData) == "1")
        {
            var fromPath = Utils.GetBaseDirectory("bin");
            var toPath = Utils.GetBinPath("");
            if (fromPath != toPath)
            {
                FileUtils.CopyDirectory(fromPath, toPath, true, false);
            }
        }

        if (Utils.IsNonWindows())
        {
            var coreInfo = CoreInfoManager.Instance.GetCoreInfo();
            foreach (var it in coreInfo)
            {
                if (it.CoreType == ECoreType.v2rayN)
                {
                    if (Utils.UpgradeAppExists(out var upgradeFileName))
                    {
                        await Utils.SetLinuxChmod(upgradeFileName);
                    }
                    continue;
                }

                foreach (var name in it.CoreExes)
                {
                    var exe = Utils.GetBinPath(Utils.GetExeName(name), it.CoreType.ToString());
                    if (File.Exists(exe))
                    {
                        await Utils.SetLinuxChmod(exe);
                    }
                }
            }
        }
    }

    /// <param name="mainContext">Resolved main context (with pre-socks ports already merged if applicable).</param>
    /// <param name="preContext">Optional pre-socks context passed to <see cref="CoreStartPreService"/>.</param>
    public async Task LoadCore(CoreConfigContext? mainContext, CoreConfigContext? preContext, Func<bool>? superseded = null)
    {
        if (ProtectSwitches && _config.GuiItem.KillSwitch && !WindowsNetworkService.Active)
            throw new SwitchProtectionException("Kill Switch · V2rayF Network Service unavailable.");
        if (mainContext == null)
        {
            await UpdateFunc(false, ResUI.CheckServerSettings);
            return;
        }

        if (WindowsNetworkService.Active && _config.TunModeItem.EnableTun)
        {
            // Validate service settings before removing the current working route.
            try { await WindowsNetworkService.ValidateTunnelAsync(_config, AppManager.Instance.GetLocalPort(EInboundProtocol.socks)); }
            catch (Exception error) { throw new SwitchProtectionException("TUN · " + error.Message, error); }
        }
        var tunnel = preContext?.IsTunEnabled == true ? preContext : mainContext;
        WindowsSystemRouting.TunUplink? upstream = null;
        ServiceTunEndpoint.Session? session = null;
        Func<bool>? endpointCurrent = null;
        var service = WindowsNetworkService.Active;
        var standalone = ProtectSwitches && !service && CoreConfigSingboxService.CanAdaptTun(tunnel);
        if (ProtectSwitches && OperatingSystem.IsWindows() && _config.TunModeItem.EnableTun
            && _config.TunModeItem.AutoRoute && _config.TunModeItem.StrictRoute
            && (service && preContext == null || standalone && preContext == tunnel && IsRunning))
        {
            // A service tunnel redirects DNS back through Xray. Resolve the
            // first transport before that route replaces the working proxy.
            if (WindowsSystemRouting.GetSingleStackUplink() is { } uplink
                && (service || uplink.Family == AddressFamily.InterNetworkV6 && mainContext.Node.ConfigType != EConfigType.ProxyChain)
                && ServiceTunEndpoint.CanResolve(mainContext, uplink.Family))
            {
                upstream = uplink;
                var network = SystemNetworkState.Version;
                var main = _processService;
                var pre = _processPreService;
                var port = AppManager.Instance.GetLocalPort(EInboundProtocol.socks);
                bool Current() => superseded?.Invoke() != true && WindowsNetworkService.Active == service
                    && main == _processService && pre == _processPreService
                    && port == AppManager.Instance.GetLocalPort(EInboundProtocol.socks)
                    && _config.TunModeItem.EnableTun && _config.TunModeItem.AutoRoute && _config.TunModeItem.StrictRoute
                    && network == SystemNetworkState.Version;
                endpointCurrent = Current;
                Task<Stream> Open(string host, int targetPort, CancellationToken token)
                {
                    if (!OperatingSystem.IsWindows() || !Current() || !IsRunning || SwitchBlocked)
                        throw new IOException("Proxy unavailable.");
                    return TunProxyDns.OpenAsync(port, main!.Id, pre?.Id, host, targetPort, token);
                }
                var previous = service && _serviceTun && RunningTun && !SwitchBlocked ? _tunSession : null;
                (mainContext, session) = await ServiceTunEndpoint.PrepareSwitchAsync(mainContext, Current,
                    service ? (host, token) => Dns.GetHostAddressesAsync(host, uplink.Family, token) : null,
                    IsRunning && !SwitchBlocked ? (host, resolver, token) => TunProxyDns.ResolveAsync(host, resolver, Open, token, uplink.Family) : null,
                    uplink, previous);
            }
        }
        if (standalone)
        {
            if ((upstream ?? WindowsSystemRouting.GetSingleStackUplink()) is { Family: AddressFamily.InterNetworkV6 } uplink)
            {
                upstream = uplink;
                var resolver = CoreConfigSingboxService.TunDnsDestination(tunnel);
                if (resolver != null && !WindowsSystemRouting.HasUplinkRoute(uplink.Name, resolver))
                    throw new SwitchProtectionException(System.Globalization.CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "fa"
                        ? "این شبکه به DNS انتخابی دسترسی ندارد. از پروکسی استفاده کنید یا با شبکهٔ دیگری دوباره تلاش کنید."
                        : "This network has no route to the selected DNS server. Use Proxy or try another network.");
                if (ReferenceEquals(tunnel, preContext)) preContext = tunnel with { WindowsTunUplink = uplink.Name };
                else mainContext = tunnel with { WindowsTunUplink = uplink.Name };
            }
        }

        var node = mainContext.Node;
        var fileName = Utils.GetBinConfigPath(Global.CoreConfigFileName);
        var result = await CoreConfigHandler.GenerateClientConfig(mainContext, fileName);
        if (result.Success != true)
        {
            if (node.ConfigType == EConfigType.ProxyChain)
            {
                await CoreStop();
            }
            await UpdateFunc(true, result.Msg);
            if (SwitchBlocked) throw new SwitchProtectionException(ResUI.FailedGenDefaultConfiguration);
            return;
        }

        await UpdateFunc(false, $"{node.GetSummary()}");
        await UpdateFunc(false, $"{Utils.GetRuntimeInfo()}");
        await UpdateFunc(false, string.Format(ResUI.StartService, DateTime.Now.ToString("yyyy/MM/dd HH:mm:ss")));
        if (upstream != null && (superseded?.Invoke() == true || endpointCurrent?.Invoke() == false
            || upstream != WindowsSystemRouting.GetSingleStackUplink()))
            throw new SwitchProtectionException(System.Globalization.CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "fa"
                ? "شبکه تغییر کرد. دوباره TUN را بزنید." : "The network changed. Select TUN again.");
        await CoreStop();
        await Task.Delay(100);

        _requiresPre = preContext != null;
        _serviceTun = WindowsNetworkService.Active && _config.TunModeItem.EnableTun;
        _tunCore = _serviceTun ? ECoreType.sing_box : preContext?.IsTunEnabled == true ? preContext.RunCoreType
            : mainContext.IsTunEnabled ? mainContext.RunCoreType : null;
        if (Utils.IsWindows() && _tunCore != null && !_serviceTun)
        {
            await Task.Delay(100);
            await WindowsUtils.RemoveTunDevice();
        }

        await CoreStart(mainContext);
        await WaitForProxyPort(preContext);
        await CoreStartPreService(preContext);
        if (_serviceTun && OperatingSystem.IsWindows())
        {
            if (!IsRunning || (_requiresPre && _processPreService == null))
                throw new SwitchProtectionException(ResUI.FailedToRunCore);
            var port = AppManager.Instance.GetLocalPort(EInboundProtocol.socks);
            await WindowsNetworkService.StartTunnelAsync(_config, port, _processService!.Id, _processPreService?.Id);
            _tunSession = session;
        }

        AppManager.Instance.RunningCoreType = preContext?.RunCoreType ?? mainContext.RunCoreType;

        if (_processService != null)
        {
            await UpdateFunc(true, $"{node.GetSummary()}");
        }
    }

    public async Task<ProcessService?> LoadCoreConfigSpeedtest(List<ServerTestItem> selecteds)
    {
        var coreType = selecteds.FirstOrDefault()?.CoreType == ECoreType.sing_box ? ECoreType.sing_box : ECoreType.Xray;
        var fileName = string.Format(Global.CoreSpeedtestConfigFileName, Utils.GetGuid(false));
        var configPath = Utils.GetBinConfigPath(fileName);
        var result = await CoreConfigHandler.GenerateClientSpeedtestConfig(_config, configPath, selecteds, coreType);
        await UpdateFunc(false, result.Msg);
        if (result.Success != true)
        {
            return null;
        }

        await UpdateFunc(false, string.Format(ResUI.StartService, DateTime.Now.ToString("yyyy/MM/dd HH:mm:ss")));
        await UpdateFunc(false, configPath);

        var coreInfo = CoreInfoManager.Instance.GetCoreInfo(coreType);
        return await RunProcess(coreInfo, fileName, true, false, isSpeedtest: true);
    }

    public async Task<ProcessService?> LoadCoreConfigSpeedtest(ServerTestItem testItem)
    {
        var node = await AppManager.Instance.GetProfileItem(testItem.IndexId);
        if (node is null)
        {
            return null;
        }

        var fileName = string.Format(Global.CoreSpeedtestConfigFileName, Utils.GetGuid(false));
        var configPath = Utils.GetBinConfigPath(fileName);
        var (context, _) = await CoreConfigContextBuilder.Build(_config, node);
        var result = await CoreConfigHandler.GenerateClientSpeedtestConfig(_config, context, testItem, configPath);
        if (result.Success != true)
        {
            return null;
        }

        var coreType = context.RunCoreType;
        var coreInfo = CoreInfoManager.Instance.GetCoreInfo(coreType);
        return await RunProcess(coreInfo, fileName, true, false, isSpeedtest: true);
    }

    public async Task CoreStop(bool disconnect = false)
    {
        // This must succeed before touching either process, including when a
        // required proxy chain is rejected and the old core must be stopped.
        if (!disconnect && _switchGuard != null)
        {
            // A manual Windows edit can arrive between two toolbar polls.
            var proxy = SysProxyHandler.InspectWindows(_config);
            var mode = SysProxyHandler.ExternalOverride && proxy is (WindowsProxyState.Off or WindowsProxyState.Other or WindowsProxyState.AutoDetect)
                ? ESysProxyType.Unchanged : _config.SystemProxyItem.SysProxyType;
            if (WindowsNetworkService.Active)
            {
                var protectedProxy = mode is (ESysProxyType.ForcedChange or ESysProxyType.Pac)
                    && (proxy is WindowsProxyState.Proxy or WindowsProxyState.Pac ||
                        (_config.GuiItem.KillSwitch && proxy != WindowsProxyState.Other));
                if (_tunCore != null || _config.TunModeItem.EnableTun || WindowsNetworkService.Blocked ||
                    WindowsNetworkService.Armed || protectedProxy)
                {
                    // The service owns this lease through the replacement and any retries.
                    await WindowsNetworkService.BlockAsync();
                    await WindowsNetworkService.StopTunnelAsync();
                }
            }
            else
                _switchGuard.BeforeStop(_processService != null || _processPreService != null,
                    _tunCore != null || _config.TunModeItem.EnableTun, mode, standardUser: !Utils.IsAdministrator());
        }
        if (disconnect && WindowsNetworkService.Active)
        {
            try { await WindowsNetworkService.ResetAsync(); }
            catch (Exception ex) { Logging.SaveLog(_tag, ex); NoticeManager.Instance.Enqueue(ex.Message); }
        }
        try
        {
            if (_linuxSudo)
            {
                await CoreAdminManager.Instance.KillProcessAsLinuxSudo();
                _linuxSudo = false;
            }

            if (_processService != null)
            {
                await _processService.StopAsync();
                _processService.Dispose();
                _processService = null;
            }

            if (_processPreService != null)
            {
                await _processPreService.StopAsync();
                _processPreService.Dispose();
                _processPreService = null;
            }

            RunningProfileId = null;
            RunningProfileName = null;
            _tunCore = null;
            _serviceTun = false;
            _tunSession = null;
            _requiresPre = false;
        }
        catch (Exception ex)
        {
            Logging.SaveLog(_tag, ex);
        }
        if (disconnect) _switchGuard?.Disconnect();
    }

    #region Private

    private async Task CoreStart(CoreConfigContext context)
    {
        var node = context.Node;
        var coreType = AppManager.Instance.GetCoreType(node, node.ConfigType);
        var coreInfo = CoreInfoManager.Instance.GetCoreInfo(coreType);

        var displayLog = node.ConfigType != EConfigType.Custom || node.DisplayLog;
        var proc = await RunProcess(coreInfo, Global.CoreConfigFileName, displayLog, true, context.IsTunEnabled);
        if (proc is null)
        {
            return;
        }
        _processService = proc;
        RunningProfileId = node.IndexId;
        RunningProfileName = node.Remarks;
    }

    private async Task CoreStartPreService(CoreConfigContext? preContext)
    {
        if (_processService is { HasExited: false } && preContext != null)
        {
            var preCoreType = preContext?.Node?.CoreType ?? ECoreType.sing_box;
            var fileName = Utils.GetBinConfigPath(Global.CorePreConfigFileName);
            var result = await CoreConfigHandler.GenerateClientConfig(preContext, fileName);
            if (result.Success)
            {
                var coreInfo = CoreInfoManager.Instance.GetCoreInfo(preCoreType);
                var proc = await RunProcess(coreInfo, Global.CorePreConfigFileName, true, true, preContext.IsTunEnabled);
                if (proc is null)
                {
                    return;
                }
                _processPreService = proc;
            }
        }
    }

    private async Task UpdateFunc(bool notify, string msg)
    {
        await _updateFunc?.Invoke(notify, msg);
    }

    private static async Task WaitForProxyPort(CoreConfigContext? preContext)
    {
        if (preContext is null)
        {
            return;
        }
        if (!preContext.IsTunEnabled)
        {
            return;
        }

        using var rootCts = new CancellationTokenSource(Global.LocalFetch);
        var rootToken = rootCts.Token;

        var port = preContext.Node.Port;
        // SOCKS5 client greeting: VER=5, NMETHODS=1, METHOD=0x00 (no auth)
        ReadOnlyMemory<byte> greeting = new byte[] { 0x05, 0x01, 0x00 };
        var buf = new byte[2];

        while (!rootToken.IsCancellationRequested)
        {
            using var tcp = new TcpClient();
            using var attemptCts = new CancellationTokenSource(TimeSpan.FromMilliseconds(50));
            using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(rootToken, attemptCts.Token);
            var linkedToken = linkedCts.Token;
            try
            {
                await tcp.ConnectAsync(Global.Loopback, port, linkedToken);
                var stream = tcp.GetStream();

                await stream.WriteAsync(greeting, linkedToken);

                var read = await stream.ReadAsync(buf.AsMemory(0, 2), linkedToken);

                // Server selection: VER=5, METHOD=0x00 — proxy is fully ready
                if (read == 2 && buf[0] == 0x05)
                {
                    return;
                }
            }
            catch (OperationCanceledException)
            {
                if (!rootToken.IsCancellationRequested)
                {
                    continue;
                }
                Logging.SaveLog($"WaitForProxyPort Timeout waiting for proxy port {port} to be ready.");
                return;
            }
            catch (SocketException ex) when (ex.SocketErrorCode == SocketError.ConnectionRefused)
            {
                // Connection refused, proxy not ready yet, wait 50ms before retrying
                try
                {
                    await Task.Delay(50, rootToken);
                }
                catch (OperationCanceledException)
                {
                    Logging.SaveLog($"WaitForProxyPort Timeout waiting for proxy port {port} to be ready.");
                    return;
                }
            }
            catch
            {
                // Ignore other exceptions and continue
            }
        }
    }

    #endregion Private

    #region Process

    /// <summary>
    ///     Decides whether a core launch must be elevated on non-Windows platforms.
    ///     The TUN state comes from the immutable <see cref="CoreConfigContext" /> snapshot that
    ///     generated the config, never from the live mutable config: the generated config and the
    ///     launch mode must always agree, even if TUN is toggled while a reload is in flight.
    /// </summary>
    public static bool ShouldRunAsSudo(bool isTunLaunch, ECoreType? coreType, bool isNonWindows)
    {
        return isTunLaunch
            && coreType is ECoreType.sing_box or ECoreType.mihomo or ECoreType.Xray
            && isNonWindows;
    }

    private async Task<ProcessService?> RunProcess(CoreInfo? coreInfo, string configPath, bool displayLog, bool mayNeedSudo, bool isTunLaunch = false, bool isSpeedtest = false)
    {
        var fileName = CoreInfoManager.Instance.GetCoreExecFile(coreInfo, out var msg);
        if (fileName.IsNullOrEmpty())
        {
            await UpdateFunc(false, msg);
            return null;
        }

        try
        {
            if (isSpeedtest && Utils.IsWindows())
            {
                fileName = await SpeedtestCoreFiles.Prepare(fileName, coreInfo!.CoreType);
            }
            if (mayNeedSudo
                && ShouldRunAsSudo(isTunLaunch, coreInfo.CoreType, Utils.IsNonWindows()))
            {
                _linuxSudo = true;
                await CoreAdminManager.Instance.Init(_config, _updateFunc);
                return await CoreAdminManager.Instance.RunProcessAsLinuxSudo(fileName, coreInfo, configPath);
            }

            return await RunProcessNormal(fileName, coreInfo, configPath, displayLog, isSpeedtest);
        }
        catch (Exception ex)
        {
            Logging.SaveLog(_tag, ex);
            await UpdateFunc(mayNeedSudo, ex.Message);
            return null;
        }
    }

    private async Task<ProcessService?> RunProcessNormal(string fileName, CoreInfo? coreInfo, string configPath, bool displayLog, bool isSpeedtest = false)
    {
        var environmentVars = new Dictionary<string, string>();
        foreach (var kv in coreInfo.Environment)
        {
            environmentVars[kv.Key] = string.Format(kv.Value, coreInfo.AbsolutePath ? Utils.GetBinConfigPath(configPath).AppendQuotes() : configPath);
        }

        if (isSpeedtest && Utils.IsWindows())
        {
            foreach (var name in new[] { "HTTP_PROXY", "HTTPS_PROXY", "ALL_PROXY" }) environmentVars[name] = string.Empty;
        }

        var procService = new ProcessService(
            fileName: fileName,
            arguments: string.Format(coreInfo.Arguments, coreInfo.AbsolutePath ? Utils.GetBinConfigPath(configPath).AppendQuotes() : configPath),
            workingDirectory: Utils.GetBinConfigPath(),
            displayLog: displayLog,
            redirectInput: false,
            environmentVars: environmentVars,
            updateFunc: _updateFunc
        );

        await procService.StartAsync();

        await Task.Delay(100);

        if (procService is null or { HasExited: true })
        {
            throw new Exception(ResUI.FailedToRunCore);
        }
        AddProcessJob(procService.Handle);

        return procService;
    }

    private void AddProcessJob(nint processHandle)
    {
        if (Utils.IsWindows())
        {
            _processJob ??= new();
            try
            {
                _processJob?.AddProcess(processHandle);
            }
            catch { }
        }
    }

    #endregion Process
}
