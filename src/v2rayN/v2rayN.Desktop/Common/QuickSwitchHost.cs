using System.Net;
using ServiceLib.Services;

namespace v2rayN.Desktop.Common;

public sealed record QuickServer(string Id, string Name, string Country, int Delay, decimal Speed = 0);
public sealed record QuickRoute(string? Id, string? Name, bool Running, bool Ready, long Network, ESysProxyType Proxy,
    DesktopConnection? Connection = null);

public interface IQuickSwitchHost
{
    QuickRoute Route { get; }
    string LastCountry { get; set; }
    string[] PinnedCountries { get; set; }
    Task<List<QuickServer>> LoadAsync();
    Task MeasureAsync(string[] ids, bool download, Action<SpeedTestResult> report, CancellationToken token);
    Task<int> ProbeAsync(CancellationToken token);
    Task SwitchAsync(string id);
    void SetProxy(ESysProxyType mode);
}

public sealed class QuickSwitchPinStore(string path)
{
    public string[] Read()
    {
        if (!File.Exists(path)) return [];
        return File.ReadLines(path).Select(line => line.Trim().ToUpperInvariant())
            .Where(QuickSwitchCountry.IsCountry).Distinct().Take(QuickSwitchCountry.ShortcutLimit).ToArray();
    }

    public void Write(string[] codes)
    {
        // Replace the preference only after the entire new list has been written.
        var staging = path + ".tmp";
        File.WriteAllLines(staging, codes);
        File.Move(staging, path, overwrite: true);
    }
}

internal sealed class QuickSwitchHost(MainWindowViewModel main) : IQuickSwitchHost
{
    // Let cancelled test cores release their ports before starting the next batch.
    private readonly SemaphoreSlim _measureGate = new(1, 1);
    private static string Preference => Utils.GetConfigPath("quick-switch-country.txt");
    private readonly QuickSwitchPinStore _pins = new(Utils.GetConfigPath("quick-switch-pins.txt"));

    public string[] PinnedCountries
    {
        get
        {
            try { return _pins.Read(); }
            catch (Exception ex) { Logging.SaveLog(nameof(QuickSwitchHost), ex); return []; }
        }
        set => _pins.Write(value);
    }

    public string LastCountry
    {
        get
        {
            try { return File.Exists(Preference) ? File.ReadAllText(Preference).Trim() : QuickSwitchCountry.All; }
            catch (Exception ex) { Logging.SaveLog(nameof(QuickSwitchHost), ex); return QuickSwitchCountry.All; }
        }
        set
        {
            try { File.WriteAllText(Preference, value); }
            catch (Exception ex) { Logging.SaveLog(nameof(QuickSwitchHost), ex); }
        }
    }

    public QuickRoute Route
    {
        get
        {
            var core = CoreManager.Instance;
            var group = main.GroupDisplay;
            var running = core.IsRunning && !core.SwitchBlocked;
            var member = running && group != null && (core.RunningProfileId == group.MemberId
                || core.RunningProfileId?.StartsWith("switch-group-", StringComparison.Ordinal) == true);
            return new(running ? member ? group!.MemberId : main.RunningRouteExit ?? core.RunningProfileId : null,
                running ? member ? group!.MemberName : core.RunningProfileName : null,
                running, main.BlReloadEnabled, SystemNetworkState.Version,
                main.StatusBarViewModel.Connection.ProxyType, main.StatusBarViewModel.Connection);
        }
    }

    public async Task<List<QuickServer>> LoadAsync()
    {
        var rows = await ProfileModelSource.LoadAsync(AppManager.Instance.Config, "", "");
        var fixedHops = main.CurrentRoute?.Ids.SkipLast(1).ToHashSet();
        return rows.Where(p => fixedHops == null || (!p.ConfigType.IsComplexType() && !fixedHops.Contains(p.IndexId)))
            .Where(p => p.ConfigType != EConfigType.Custom && (p.ConfigType.IsComplexType() || p.Port > 0))
            .Select(p => new QuickServer(p.IndexId, string.IsNullOrWhiteSpace(p.Remarks) ? p.ConfigType.ToString() : p.Remarks,
                QuickSwitchCountry.Detect(p.IpInfo, p.Remarks), p.Delay)).ToList();
    }

    public async Task MeasureAsync(string[] ids, bool download, Action<SpeedTestResult> report, CancellationToken token)
    {
        var profiles = await AppManager.Instance.GetProfileItemsOrderedByIndexIds(ids);
        if (profiles.Count == 0) return;
        token.ThrowIfCancellationRequested();
        var service = new SpeedtestService(AppManager.Instance.Config, async result =>
        {
            if (string.IsNullOrEmpty(result.IndexId) || token.IsCancellationRequested) return;
            await Dispatcher.UIThread.InvokeAsync(() =>
            {
                if (token.IsCancellationRequested) return;
                _ = main.ProfilesViewModel.SetSpeedTestResult(result);
                report(result);
            });
        }) { PreserveMeasuredCountry = true };
        await _measureGate.WaitAsync(token);
        try
        {
            token.ThrowIfCancellationRequested();
            await service.RunLoop(download ? ESpeedActionType.Speedtest : ESpeedActionType.Realping, profiles, token);
        }
        finally { _measureGate.Release(); }
    }

    public Task<int> ProbeAsync(CancellationToken token)
    {
        var port = AppManager.Instance.GetLocalPort(EInboundProtocol.socks);
        var proxy = new WebProxy($"socks5://{Global.Loopback}:{port}");
        return ConnectionHandler.GetRealPingTime(proxy, token);
    }

    public async Task SwitchAsync(string id)
    {
        var core = CoreManager.Instance;
        if (main.CurrentRoute is { } route)
        {
            if (main.RunningRouteExit != id && !await main.ApplyRouteAsync([.. route.Ids.SkipLast(1), id]))
                throw new InvalidOperationException(ResUI.OperationFailed);
            return;
        }
        if (id == AppManager.Instance.Config.IndexId && main.GroupDisplay == null &&
            AppManager.Instance.Config.SelectedSwitchGroupId == null)
        {
            if (core.SwitchBlocked || !core.IsRunning || core.RunningProfileId != id) await main.Reload();
            return;
        }
        await main.ProfilesViewModel.SetDefaultServer(id);
    }

    public void SetProxy(ESysProxyType mode) => _ = main.StatusBarViewModel.SelectDesktopProxyAsync(mode);
}
