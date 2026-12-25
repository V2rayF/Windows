using System.Resources;

namespace v2rayN.Desktop.Common;

/// <summary>Strings used only by the compact desktop shell.</summary>
public static class ShellStrings
{
    private static readonly ResourceManager Resources = new("v2rayN.Desktop.Resources.ShellStrings", typeof(ShellStrings).Assembly);
    private static string Get(string key) => Resources.GetString(key, CultureInfo.CurrentUICulture) ?? key;

    public static string CoreRunning => Get(nameof(CoreRunning));
    public static string CoreStopped => Get(nameof(CoreStopped));
    public static string Starting => Get(nameof(Starting));
    public static string Stopping => Get(nameof(Stopping));
    public static string Start => Get(nameof(Start));
    public static string Stop => Get(nameof(Stop));
    public static string CoreStatusTip => Get(nameof(CoreStatusTip));
    public static string Notifications => Get(nameof(Notifications));
    public static string ActivityLog => Get(nameof(ActivityLog));
    public static string PreviousGroups => Get(nameof(PreviousGroups));
    public static string NextGroups => Get(nameof(NextGroups));
    public static string SearchServers => Get(nameof(SearchServers));
    public static string StartAsAdministrator => Get(nameof(StartAsAdministrator));
    public static string AdministratorHint => Get(nameof(AdministratorHint));
    public static string KillSwitch => Get(nameof(KillSwitch));
    public static string KillHint => Get(nameof(KillHint));
    public static string ServiceTitle => Get(nameof(ServiceTitle));
    public static string ServiceInstalled => Get(nameof(ServiceInstalled));
    public static string ServiceBusy => Get(nameof(ServiceBusy));
    public static string ServiceManaged => Get(nameof(ServiceManaged));
    public static string ServiceSetup => Get(nameof(ServiceSetup));
    public static string ServiceMissing => Get(nameof(ServiceMissing));
    public static string RemoveService => Get(nameof(RemoveService));
    public static string RemoveQuestion => Get(nameof(RemoveQuestion));
    public static string StopFirst => Get(nameof(StopFirst));
    public static string InstallTun => Get(nameof(InstallTun));
    public static string InstallKill => Get(nameof(InstallKill));
    public static string InstallEnable => Get(nameof(InstallEnable));
    public static string UseAdminOnce => Get(nameof(UseAdminOnce));
    public static string WithoutService => Get(nameof(WithoutService));
    public static string ServiceUnavailable => Get(nameof(ServiceUnavailable));
    public static string BundleMismatch => Get(nameof(BundleMismatch));
    public static string CrashBlocked => Get(nameof(CrashBlocked));
    public static string RestartForTun => Get(nameof(RestartForTun));
    public static string RestartAndEnable => Get(nameof(RestartAndEnable));
    public static string RestartFailed => Get(nameof(RestartFailed));
    public static string StartedInProxy => Get(nameof(StartedInProxy));
    public static string FormatNumber(int count)
    {
        var digits = CultureInfo.CurrentUICulture.NumberFormat.NativeDigits;
        return string.Concat(count.ToString(CultureInfo.InvariantCulture).Select(digit => digits[digit - '0']));
    }
    public static string FormatServerCount(int count, int? total = null)
    {
        var number = FormatNumber(count);
        if (total.HasValue)
        {
            var separator = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "fa" ? " از " : " / ";
            number += separator + FormatNumber(total.Value);
        }
        return string.Format(CultureInfo.CurrentUICulture, Get((total ?? count) == 1 ? "ServerCountOne" : "ServerCountOther"), number);
    }
    public static string TestLatency => Get(nameof(TestLatency));
    public static string MenuRename => Get(nameof(MenuRename));
    public static string MenuAddMembers => Get(nameof(MenuAddMembers));
    public static string MenuSettings => Get(nameof(MenuSettings));
    public static string MenuConnect => Get(nameof(MenuConnect));
    public static string MenuEdit => Get(nameof(MenuEdit));
    public static string CopyLink => Get(nameof(CopyLink));
    public static string Organize => Get(nameof(Organize));
    public static string ShareExport => Get(nameof(ShareExport));
    public static string MoveToSubscription => Get(nameof(MoveToSubscription));
    public static string DeleteProxy => Get(nameof(DeleteProxy));
    public static string DeleteProxies => Get(nameof(DeleteProxies));
    public static string Tests => Get(nameof(Tests));
    public static string AddServer => Get(nameof(AddServer));
    public static string Name => Get(nameof(Name));
    public static string Latency => Get(nameof(Latency));
    public static string NoServers => Get(nameof(NoServers));
    public static string NoMatches => Get(nameof(NoMatches));
    public static string NoActiveServer => Get(nameof(NoActiveServer));
    public static string MoreActions => Get(nameof(MoreActions));
    public static string Off => Get(nameof(Off));
    public static string On => Get(nameof(On));
    public static string Unchanged => Get(nameof(Unchanged));
    public static string Failed => Get(nameof(Failed));
    public static string DefaultServer => Get(nameof(DefaultServer));
    public static string ConnectVia => Get(nameof(ConnectVia));
    public static string SaveAndConnect => Get(nameof(SaveAndConnect));
    public static string EntryProxy => Get(nameof(EntryProxy));
    public static string ExitProxy => Get(nameof(ExitProxy));
    public static string ChooseEntry => Get(nameof(ChooseEntry));
    public static string SwapProxies => Get(nameof(SwapProxies));
    public static string ChainName => Get(nameof(ChainName));
    public static string ChainDescription => Get(nameof(ChainDescription));
    public static string ThisDevice => Get(nameof(ThisDevice));
    public static string Internet => Get(nameof(Internet));
    public static string ChainCore => Get(nameof(ChainCore));
    public static string ChainSameMember => Get(nameof(ChainSameMember));
    public static string ChainOrdinaryOnly => Get(nameof(ChainOrdinaryOnly));
    public static string ChainNoCompatibleCore => Get(nameof(ChainNoCompatibleCore));
    public static string ChainUdpThroughHttp => Get(nameof(ChainUdpThroughHttp));
    public static string ChainMembersChanged => Get(nameof(ChainMembersChanged));
    public static string ChainNeedsTwo => Get(nameof(ChainNeedsTwo));
    public static string ChainNoEntriesInGroup => Get(nameof(ChainNoEntriesInGroup));
    public static string Advanced => Get(nameof(Advanced));
    public static string RouteEntry => Get(nameof(RouteEntry));
    public static string RouteExit => Get(nameof(RouteExit));
    public static string RouteChoose => Get(nameof(RouteChoose));
    public static string ChainNameRequired => Get(nameof(ChainNameRequired));
    public static string ClientCheck => Get(nameof(ClientCheck));
    public static string ComponentCheck => Get(nameof(ComponentCheck));
    public static string ClientUpdate => Get(nameof(ClientUpdate));
    public static string ClientChecking => Get(nameof(ClientChecking));
    public static string ClientAvailable => Get(nameof(ClientAvailable));
    public static string ClientCurrent => Get(nameof(ClientCurrent));
    public static string ClientBaseline => Get(nameof(ClientBaseline));
    public static string ClientFailed => Get(nameof(ClientFailed));
    public static string ClientNoRelease => Get(nameof(ClientNoRelease));
    public static string ClientNetwork => Get(nameof(ClientNetwork));
    public static string ClientProxy => Get(nameof(ClientProxy));
    public static string ClientRateLimit => Get(nameof(ClientRateLimit));
    public static string ClientView => Get(nameof(ClientView));
    public static string ClientDetails => Get(nameof(ClientDetails));
    public static string ClientRetry => Get(nameof(ClientRetry));
    public static string ClientDone => Get(nameof(ClientDone));
    public static string ClientCollapse => Get(nameof(ClientCollapse));
    public static string ClientLinkError => Get(nameof(ClientLinkError));
}
