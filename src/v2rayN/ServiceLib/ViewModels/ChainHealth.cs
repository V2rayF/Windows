namespace ServiceLib.ViewModels;

/// <summary>One loaded chain. The desktop UI polls this on its existing status tick.</summary>
public sealed class ChainHealth(string runtimeId, RoutingItem? routing, Func<CancellationToken, Task<int>> measure)
{
    public enum Mode { Proxy, Direct, Unknown }
    public string RuntimeId { get; } = runtimeId;
    public Mode Routing { get; } = Classify(routing);
    public int? Latency { get; private set; }
    private CancellationTokenSource? _pending;
    private Task _measurement = Task.CompletedTask;
    private long _network;
    private long _nextCheck;

    // A preset can be edited without changing its label. Only credit the chain
    // for public TCP requests under the standard Global rules or an all-proxy rule.
    private static Mode Classify(RoutingItem? routing)
    {
        if (string.IsNullOrEmpty(routing?.RuleSet)) return Mode.Unknown;
        var rules = JsonUtils.Deserialize<List<RulesItem>>(routing.RuleSet);
        if (rules == null) return Mode.Unknown;
        foreach (var rule in rules)
        {
            if (rule == null) return Mode.Unknown;
            if (!rule.Enabled || rule.RuleType == ERuleType.DNS || rule.Network == "udp") continue;
            if (rule.OutboundTag == Global.DirectTag &&
                ((rule.Ip is ["geoip:private"] && !(rule.Domain?.Count > 0)) ||
                 (rule.Domain is ["geosite:private"] && !(rule.Ip?.Count > 0))))
            {
                var url = AppManager.Instance.Config.SpeedTestItem.SpeedPingTestUrl;
                if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.IsLoopback ||
                    Utils.IsPrivateNetwork(uri.IdnHost) || !uri.IdnHost.Contains('.') && uri.HostNameType == UriHostNameType.Dns ||
                    uri.IdnHost.EndsWith(".local", StringComparison.OrdinalIgnoreCase) ||
                    uri.IdnHost.EndsWith(".lan", StringComparison.OrdinalIgnoreCase)) return Mode.Unknown;
                continue;
            }
            if (rule.Ip?.Count > 0 || rule.Domain?.Count > 0 || rule.Process?.Count > 0 ||
                rule.InboundTag?.Count > 0 || rule.Protocol?.Count > 0 ||
                rule.Port is not (null or "" or "0-65535" or "1-65535")) return Mode.Unknown;
            return rule.OutboundTag switch
            {
                Global.ProxyTag => Mode.Proxy,
                Global.DirectTag => Mode.Direct,
                _ => Mode.Unknown
            };
        }
        return Mode.Unknown;
    }

    public void Reset()
    {
        var pending = _pending;
        _pending = null;
        Latency = null;
        pending?.Cancel();
    }

    public Task RefreshAsync(long network, bool force = false)
    {
        if (Routing != Mode.Proxy) return Task.CompletedTask;
        if (_network != network) Reset();
        if (_pending != null) return _measurement;
        if (!force && Latency.HasValue && Environment.TickCount64 < _nextCheck) return Task.CompletedTask;
        _network = network;
        Latency = null;
        return _measurement = MeasureAsync();
    }

    private async Task MeasureAsync()
    {
        using var request = _pending = new CancellationTokenSource();
        var time = -1;
        try { time = await measure(request.Token); }
        catch (OperationCanceledException) when (request.IsCancellationRequested) { }
        catch (Exception ex) { Logging.SaveLog(nameof(ChainHealth), ex); }
        finally
        {
            if (_pending == request)
            {
                _pending = null;
                Latency = time;
                _nextCheck = Environment.TickCount64 + (time > 0 ? 30_000 : 10_000);
            }
        }
    }

    // Share the initial measurement with the route bar. Only startup requests IP info.
    internal async Task<AvailabilityCheckResult?> CheckAvailabilityAsync()
    {
        var version = SystemNetworkState.Version;
        await RefreshAsync(version);
        if (Latency is not int time || version != SystemNetworkState.Version ||
            !CoreManager.Instance.IsRunning || CoreManager.Instance.RunningProfileId != RuntimeId) return null;
        var sample = _measurement;
        var ip = time > 0 ? await ConnectionHandler.GetIPInfo() : Global.None;
        return sample == _measurement && Latency == time && version == SystemNetworkState.Version && CoreManager.Instance.IsRunning
            && CoreManager.Instance.RunningProfileId == RuntimeId ? new(time, ip ?? Global.None) : null;
    }
}
