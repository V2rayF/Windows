using v2rayN.Desktop.Common;

namespace v2rayN.Desktop.ViewModels;

public partial class CompactShellViewModel : ReactiveObject
{
    public static CompactShellViewModel Instance { get; } = new();
    private bool _stopping;
    private bool _toggling;

    [Reactive] public partial bool IsRunning { get; set; }
    [Reactive] public partial bool IsBlocked { get; set; }
    [Reactive] public partial bool ShowStart { get; set; } = true;
    [Reactive] public partial bool CanToggle { get; set; }
    [Reactive] public partial string? RunningProfileId { get; set; }
    [Reactive] public partial string? RunningGroupId { get; set; }
    [Reactive] public partial string? GroupHeading { get; set; }
    [Reactive] public partial string ServerName { get; set; } = ShellStrings.NoActiveServer;
    [Reactive] public partial string Status { get; set; } = ShellStrings.CoreStopped;
    [Reactive] public partial string ToggleText { get; set; } = ShellStrings.Start;

    public void Refresh(bool reloadEnabled, SwitchGroupDisplay? group = null, string? groupName = null, string? routeExit = null)
    {
        var core = CoreManager.Instance;
        var blocked = core.SwitchBlocked;
        IsBlocked = blocked;
        IsRunning = !blocked && core.IsRunning;
        ShowStart = !IsRunning && !blocked;
        var groupRuntime = IsRunning && group != null
            && core.RunningProfileId?.StartsWith("switch-group-", StringComparison.Ordinal) == true;
        // During TUN pause the core runs the physical profile and still reports the pause reason.
        var showGroup = groupRuntime || (IsRunning && group != null && core.RunningProfileId == group.MemberId);
        RunningProfileId = IsRunning ? (showGroup ? group!.MemberId : routeExit ?? core.RunningProfileId) : null;
        RunningGroupId = groupRuntime ? group!.GroupId : null;
        GroupHeading = !groupRuntime ? null : string.IsNullOrWhiteSpace(groupName)
            ? InlineGroupStrings.GroupConnection : InlineGroupStrings.ConnectedToGroup(groupName);
        ServerName = showGroup ? group!.MemberName ?? ShellStrings.NoActiveServer
            : IsRunning ? core.RunningProfileName ?? ShellStrings.NoActiveServer : ShellStrings.NoActiveServer;
        Status = _stopping ? ShellStrings.Stopping
            : blocked ? (CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "fa" ? "شبکه مسدود است" : "Network blocked")
            : !reloadEnabled ? ShellStrings.Starting
            : showGroup ? group!.Status
            : IsRunning ? ShellStrings.CoreRunning : ShellStrings.CoreStopped;
        ToggleText = IsRunning || blocked ? ShellStrings.Stop : ShellStrings.Start;
        CanToggle = reloadEnabled && !_toggling && (blocked || IsRunning || AppManager.Instance.Config.IndexId.IsNotEmpty());
    }

    public async Task ToggleCoreAsync(MainWindowViewModel main)
    {
        if (!CanToggle)
        {
            return;
        }

        _toggling = true;
        CanToggle = false;
        try
        {
            if (CoreManager.Instance.IsRunning || CoreManager.Instance.SwitchBlocked)
            {
                _stopping = true;
                Refresh(main.BlReloadEnabled);
                await main.StopDesktopConnectionAsync();
            }
            else
            {
                await main.Reload();
            }
        }
        catch (Exception ex)
        {
            Logging.SaveLog(nameof(CompactShellViewModel), ex);
            NoticeManager.Instance.Enqueue(ex.Message);
        }
        finally
        {
            _stopping = false;
            _toggling = false;
            Refresh(main.BlReloadEnabled, routeExit: main.RunningRouteExit);
        }
    }
}
