namespace ServiceLib.ViewModels;

public sealed record SwitchGroupDisplay(string GroupId, string? MemberId, string? MemberName, string Status);

public partial class MainWindowViewModel
{
    private volatile string? _requestedGroupId;
    private volatile SwitchGroupDisplay? _groupDisplay;
    private string? _resumedMember;
    private volatile string[] _groupMembers = [];
    private readonly object _groupOperationLock = new();
    private CancellationTokenSource? _groupOperation;
    private SwitchGroupRuntime? _groupRuntime;
    private string? _lastGroupRuntimeId;
    private Task _groupWorker = Task.CompletedTask;
    private bool _observingGroups;
    private int _profilesChanging;
    private volatile bool _stopPending;
    public SwitchGroupDisplay? GroupDisplay => _groupDisplay;

    private static string GroupText(string english, string persian) =>
        System.Globalization.CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "fa" ? persian : english;

    public async Task ConnectSwitchGroupAsync(string groupId)
    {
        if (!Utils.IsWindows() || DesignMode || _stopPending) return;
        if (_config.TunModeItem.EnableTun)
        {
            NoticeManager.Instance.Enqueue(GroupText("Auto-switch is paused while TUN is on.", "سوییچ خودکار هنگام استفاده از TUN متوقف است."));
            return;
        }
        if (_routeChanging) return;
        _sessionRoute = null;
        ObserveSwitchGroups();
        CancelGroupOperation();
        _requestedGroupId = groupId;
        await Reload();
    }

    private void ObserveSwitchGroups()
    {
        if (_observingGroups) return;
        _observingGroups = true;
        InlineGroupStore.Instance.ProfilesChanging += OnGroupProfilesChanging;
        InlineGroupStore.Instance.Changed += OnGroupsChanged;
        ProfilesViewModel.LeaveSwitchGroup = LeaveGroupForIndividualProfile;
        ProfilesViewModel.IsSwitchGroupMember = id => _requestedGroupId != null && _groupMembers.Contains(id);
        StatusBarViewModel.TunEnabling = CancelGroupOperation;
        AppManager.Instance.StopSwitchGroupOnExit = StopSwitchGroupOnExitAsync;
    }

    private bool LeaveGroupForIndividualProfile()
    {
        // SetDefaultServerIndex saves both selections together, even for the same member.
        var hadSavedGroup = _config.SelectedSwitchGroupId != null;
        _config.SelectedSwitchGroupId = null;
        return EndSwitchGroup() || hadSavedGroup;
    }

    private async Task SaveSelectedGroupAsync(string? groupId)
    {
        _config.SelectedSwitchGroupId = groupId;
        if (await ConfigHandler.SaveConfig(_config) != 0)
            NoticeManager.Instance.Enqueue(GroupText("Could not save the connection selection.", "انتخاب اتصال ذخیره نشد."));
    }

    private void OnGroupProfilesChanging(IReadOnlyCollection<string> ids)
    {
        if (_requestedGroupId != null && _groupMembers.Any(ids.Contains))
        {
            Interlocked.Exchange(ref _profilesChanging, 1);
            CancelGroupOperation();
        }
    }

    private void OnGroupsChanged()
    {
        var id = _requestedGroupId;
        if (id == null) return;
        RxSchedulers.MainThreadScheduler.Schedule(async () =>
        {
            try
            {
                var group = (await InlineGroupStore.Instance.LoadAsync()).Find(g => g.Id == id);
                if (id != _requestedGroupId) return;
                if (Interlocked.Exchange(ref _profilesChanging, 0) != 0 || group == null ||
                    !_groupMembers.ToHashSet(StringComparer.Ordinal).SetEquals(group.MemberIds))
                {
                    CancelGroupOperation();
                    await Reload();
                }
            }
            catch (Exception ex) { Logging.SaveLog(nameof(OnGroupsChanged), ex); }
        });
    }

    private bool EndSwitchGroup()
    {
        var wasActive = _requestedGroupId != null;
        _requestedGroupId = null;
        _groupDisplay = null;
        _groupMembers = [];
        CancelGroupOperation();
        return wasActive;
    }

    private void CancelGroupOperation()
    {
        lock (_groupOperationLock) _groupOperation?.Cancel();
    }

    private async Task FinishGroupOperationAsync()
    {
        CancelGroupOperation();
        await _groupWorker;
        _groupWorker = Task.CompletedTask;
        _groupRuntime?.Dispose();
        _groupRuntime = null;
        lock (_groupOperationLock)
        {
            _groupOperation?.Dispose();
            _groupOperation = null;
        }
    }

    private async Task StopSwitchGroupOnExitAsync()
    {
        _stopPending = true;
        StatusBarViewModel.CancelDesktopSelection();
        EndSwitchGroup();
        await _reloadSemaphore.WaitAsync();
        try { await FinishGroupOperationAsync(); }
        finally { _reloadSemaphore.Release(); }
    }

    public async Task StopDesktopConnectionAsync()
    {
        _stopPending = true;
        StatusBarViewModel.CancelDesktopSelection();
        EndSwitchGroup();
        try
        {
            await _reloadSemaphore.WaitAsync();
            try
            {
                await FinishGroupOperationAsync();
                RxSchedulers.MainThreadScheduler.Schedule(ClearChainHealth);
                await SysProxyHandler.UpdateSysProxy(_config, true);
                await CoreManager.Instance.CoreStop(disconnect: true);
            }
            finally { _reloadSemaphore.Release(); }
        }
        finally { _stopPending = false; }
    }

    // Called under the same semaphore as ordinary profile and TUN reloads.
    // During a TUN session the selected physical member is loaded by the ordinary path.
    private async Task<ProfileItem?> LoadSwitchGroupAsync(string groupId)
    {
        CancellationToken ct;
        lock (_groupOperationLock)
        {
            _groupOperation = new();
            ct = _groupOperation.Token;
        }
        var group = (await InlineGroupStore.Instance.LoadAsync()).Find(g => g.Id == groupId);
        ct.ThrowIfCancellationRequested();
        if (group == null)
        {
            if (_config.SelectedSwitchGroupId == groupId) await SaveSelectedGroupAsync(null);
            throw new InvalidOperationException(GroupText("This group was removed.", "این گروه حذف شده است."));
        }
        _groupMembers = group.MemberIds.ToArray();
        var members = await AppManager.Instance.GetProfileItemsOrderedByIndexIds(_groupMembers);
        ct.ThrowIfCancellationRequested();
        var previous = Interlocked.Exchange(ref _resumedMember, null) ?? _groupDisplay?.MemberId ?? CoreManager.Instance.RunningProfileId;
        var initial = members.Find(p => p.IndexId == previous)
            ?? members.Find(p => p.IndexId == _config.IndexId) ?? members.FirstOrDefault()
            ?? throw new InvalidOperationException(GroupText("This group has no available members.", "این گروه عضو در دسترسی ندارد."));
        if (_config.TunModeItem.EnableTun)
        {
            _groupDisplay = new(groupId, initial.IndexId, initial.Remarks, GroupText("Auto-switch paused · TUN", "سوییچ خودکار متوقف · TUN"));
            return initial;
        }
        var runtime = await Task.Run(() => SwitchGroupRuntime.StartAsync(_config, members, initial.IndexId, ct), ct);
        _groupRuntime = runtime;
        _lastGroupRuntimeId = runtime.RuntimeProfileId;
        if (ct.IsCancellationRequested)
        {
            if (CoreManager.Instance.RunningProfileId == runtime.RuntimeProfileId) await CoreManager.Instance.CoreStop();
            ct.ThrowIfCancellationRequested();
        }
        _groupDisplay = new(groupId, initial.IndexId, initial.Remarks, GroupText("Auto-switch", "سوییچ خودکار"));
        if (_config.SelectedSwitchGroupId != groupId) await SaveSelectedGroupAsync(groupId);
        if (!await CoreManager.Instance.ApplyConnectionAsync(() => _hasNextReloadJob || _stopPending || ct.IsCancellationRequested))
            return null;
        _groupWorker = Task.Run(() => MonitorGroupAsync(groupId, runtime, members, initial.IndexId, ct));
        return null;
    }

    private async Task MonitorGroupAsync(string groupId, SwitchGroupRuntime runtime, List<ProfileItem> members,
        string initialId, CancellationToken stop)
    {
        var names = members.ToDictionary(p => p.IndexId, p => p.Remarks);
        var monitor = new SwitchGroupMonitor(runtime, names.Keys.ToArray(), initialId);
        var clock = Stopwatch.StartNew();
        var epoch = SystemNetworkState.Version;
        var allFailed = false;
        try
        {
            while (!stop.IsCancellationRequested && !_config.TunModeItem.EnableTun)
            {
                using var round = CancellationTokenSource.CreateLinkedTokenSource(stop);
                void CancelRound() => round.Cancel();
                SystemNetworkState.Changed += CancelRound;
                try
                {
                    var version = SystemNetworkState.Version;
                    if (version != epoch)
                    {
                        epoch = version;
                        monitor.ResetNetworkEvidence();
                    }
                    var primary = _config.SpeedTestItem.SpeedPingTestUrl;
                    const string appleCheck = "https://www.apple.com/library/test/success.html";
                    var confirm = string.Equals(new Uri(primary).Host, new Uri(appleCheck).Host, StringComparison.OrdinalIgnoreCase)
                        ? Global.SpeedPingTestUrls.First() : appleCheck;
                    var options = (_config.SwitchGroupOptions ?? new()).Normalized();
                    var result = await monitor.CheckAsync(options, primary, confirm, _config.SpeedTestItem.SpeedTestUrl, clock.Elapsed, round.Token);
                    stop.ThrowIfCancellationRequested();
                    if (_requestedGroupId != groupId || _config.TunModeItem.EnableTun) break;
                    var current = monitor.ActiveId;
                    var status = result.AllFailed ? GroupText("No healthy member", "عضو سالم پیدا نشد") : GroupText("Auto-switch", "سوییچ خودکار");
                    _groupDisplay = new(groupId, current, names[current], status);
                    if (result.Reason.HasValue)
                    {
                        var why = result.Reason == SwitchReason.Recovery
                            ? GroupText("previous member failed two checks", "عضو قبلی دو بار پاسخ نداد")
                            : GroupText("sustained higher download speed", "سرعت دانلود در دو آزمون بالاتر بود");
                        NoticeManager.Instance.SendMessageEx($"{status} · {names[current]} · {why}");
                    }
                    else if (result.AllFailed && !allFailed) NoticeManager.Instance.SendMessageEx(status);
                    allFailed = result.AllFailed;
                    if (version == SystemNetworkState.Version) PublishGroupMeasurements(result.Measurements, version);
                    await Task.Delay(result.NextCheck, round.Token);
                }
                catch (OperationCanceledException) when (round.IsCancellationRequested && !stop.IsCancellationRequested)
                {
                    monitor.ResetNetworkEvidence();
                    await Task.Delay(TimeSpan.FromSeconds(2), stop);
                }
                finally { SystemNetworkState.Changed -= CancelRound; }
            }
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested) { }
        catch (Exception ex)
        {
            Logging.SaveLog(nameof(MonitorGroupAsync), ex);
            RxSchedulers.MainThreadScheduler.Schedule(async () =>
            {
                await _reloadSemaphore.WaitAsync();
                try
                {
                    if (_groupRuntime != runtime || stop.IsCancellationRequested) return;
                    EndSwitchGroup();
                    await FinishGroupOperationAsync();
                    if (CoreManager.Instance.RunningProfileId == runtime.RuntimeProfileId) await CoreManager.Instance.CoreStop();
                    NoticeManager.Instance.SendMessageAndEnqueue(ex.Message);
                }
                finally { _reloadSemaphore.Release(); }
            });
        }
    }

    private void PublishGroupMeasurements(List<SwitchMeasurement> measurements, long version)
    {
        var updates = new List<SpeedTestResult>();
        foreach (var m in measurements)
        {
            if (!ProfileExManager.Instance.TrySetTestDelay(m.Id, m.Delay, version)) return;
            // The ordinary server-list speed column uses decimal MB/s, while the switch policy uses Mbps.
            var mbps = m.Mbps.HasValue ? Math.Round((decimal)m.Mbps.Value / 8, 2) : (decimal?)null;
            if (mbps.HasValue && !ProfileExManager.Instance.TrySetTestSpeed(m.Id, mbps.Value, version)) return;
            updates.Add(new() { IndexId = m.Id, Delay = m.Delay.ToString(), Speed = mbps?.ToString(), NetworkVersion = version });
        }
        RxSchedulers.MainThreadScheduler.Schedule(async () =>
        {
            foreach (var update in updates) await ProfilesViewModel.SetSpeedTestResult(update);
            ProfilesViewModel.SwitchGroupRoundCompleted?.Invoke();
        });
    }
}
