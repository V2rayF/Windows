namespace ServiceLib.ViewModels;

public partial class MainWindowViewModel
{
    private volatile SessionRoute? _sessionRoute;
    private volatile bool _routeChanging;
    public SessionRoute? CurrentRoute => _sessionRoute;
    public string? RunningRouteExit => _sessionRoute is { } route && !CoreManager.Instance.SwitchBlocked && CoreManager.Instance.IsRunning
        && CoreManager.Instance.RunningProfileId == route.RuntimeId ? route.ExitId : null;

    // The Avalonia shell opts in. All ordinary activations, including the tray, use the same exit rule.
    public void EnableRouteEditing()
    {
        if (ProfilesViewModel.SelectRouteExit != null) return;
        InlineGroupStore.Instance.ProfilesRemapped += RemapRoute;
        ProfilesViewModel.PreserveMeasuredCountry = true;
        ProfilesViewModel.IsRouteMember = id => _sessionRoute?.Ids.Contains(id) == true;
        ProfilesViewModel.SelectRouteExit = async id =>
        {
            if (_routeChanging) return true;
            if (_sessionRoute is not { } route) return false;
            if (id == route.ExitId && RunningRouteExit == id) return true;
            await ApplyRouteAsync([.. route.Ids.SkipLast(1), id]);
            return true;
        };
    }

    private void RemapRoute(IReadOnlyDictionary<string, string> replacements)
    {
        var current = _sessionRoute;
        if (current == null || !current.Ids.Any(replacements.ContainsKey)) return;
        var newIds = current.Ids.Select(id => replacements.GetValueOrDefault(id, id)).ToArray();
        if (newIds.Distinct().Count() == newIds.Length)
            Interlocked.CompareExchange(ref _sessionRoute, current with { Ids = Array.AsReadOnly(newIds) }, current);
    }

    public async Task<bool> ApplyRouteAsync(IReadOnlyList<string> selection)
    {
        if (DesignMode || _stopPending || _routeChanging || !await _reloadSemaphore.WaitAsync(0))
        {
            NoticeManager.Instance.Enqueue(GroupText("Please wait for the current change to finish.", "تا پایان تغییر فعلی صبر کنید."));
            return false;
        }
        _routeChanging = true;
        var ids = selection.ToArray();
        var next = new SessionRoute("route-" + Utils.GetGuid(false), Array.AsReadOnly(ids));
        try
        {
            // Reject a bad edit before leaving a running group or interrupting the current core.
            var node = await SessionRoute.ResolveAsync(next.Ids, next.RuntimeId);
            var check = await CoreConfigContextBuilder.BuildAll(_config, node);
            if (!check.Success)
                throw new InvalidOperationException(string.Join(Environment.NewLine, check.CombinedValidatorResult.Errors));
            foreach (var part in new[] { check.MainResult, check.PreSocksResult })
            {
                if (part == null) continue;
                var generated = await CoreConfigHandler.GenerateClientConfig(part.Context, null);
                if (!generated.Success) throw new InvalidOperationException(generated.Msg ?? ResUI.FailedGenDefaultConfiguration);
            }
            if (_stopPending) return false;
            var groupEnded = LeaveGroupForIndividualProfile();
            _sessionRoute = ids.Length > 1 ? next : null;
            if (ids.Length == 1)
            {
                await ConfigHandler.SetDefaultServerIndex(_config, ids[0]);
                await ProfilesViewModel.RefreshServers();
            }
            else if (groupEnded) await SaveSelectedGroupAsync(null);
            _hasNextReloadJob = true;
        }
        catch (Exception ex)
        {
            Logging.SaveLog(nameof(ApplyRouteAsync), ex);
            NoticeManager.Instance.Enqueue(ex.Message);
            return false;
        }
        finally
        {
            _reloadSemaphore.Release();
            try
            {
                if (_hasNextReloadJob)
                {
                    _hasNextReloadJob = false;
                    await Reload();
                }
            }
            finally { _routeChanging = false; }
        }
        if (ids.Length > 1) return RunningRouteExit == next.ExitId;
        var running = CoreManager.Instance.RunningProfileId;
        return !CoreManager.Instance.SwitchBlocked && CoreManager.Instance.IsRunning && _sessionRoute == null
            && (running == ids[0] || running?.StartsWith("inner-", StringComparison.Ordinal) == true);
    }

    public ChainHealth? ActiveChain { get; private set; }

    private void ClearChainHealth()
    {
        ActiveChain?.Reset();
        ActiveChain = null;
    }

    private async Task CheckRouteAsync(SessionRoute route, ChainHealth health)
    {
        try
        {
            // A route's latency must never be written to the standalone exit or the saved default.
            var version = SystemNetworkState.Version;
            var result = await health.CheckAvailabilityAsync();
            if (result == null || ActiveChain != health || _sessionRoute != route || RunningRouteExit == null || version != SystemNetworkState.Version) return;
            NoticeManager.Instance.SendMessageEx(string.Format(ResUI.TestMeOutput, result.Time, result.Ip));
            var info = result.GetValidIp();
            if (!string.IsNullOrEmpty(info) && ProfileExManager.Instance.TrySetTestIpInfo(route.ExitId, info, version))
                await ProfilesViewModel.SetSpeedTestResult(new() { IndexId = route.ExitId, IpInfo = info, NetworkVersion = version });
        }
        catch (Exception ex) { Logging.SaveLog(nameof(CheckRouteAsync), ex); }
    }
}
