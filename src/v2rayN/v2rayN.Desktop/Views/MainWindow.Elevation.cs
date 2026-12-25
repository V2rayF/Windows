using ServiceLib.Handler.SysProxy;
using v2rayN.Desktop.Common;

namespace v2rayN.Desktop.Views;

public partial class MainWindow
{
    private bool _restartingAsAdministrator;
    private bool _skipServiceForSession = Program.Restart?.EnableTun == true;

    [SupportedOSPlatform("windows")]
    internal async Task<bool> ConfirmTunServiceAsync(Func<bool> cancelled)
    {
        if (_skipServiceForSession && Utils.IsAdministrator()) return true;
        var choice = await NetworkServiceConsent.ConfirmAsync(this, true, cancelled);
        if (choice == ButtonResult.Alternative && !cancelled())
        {
            if (Utils.IsAdministrator()) return _skipServiceForSession = true;
            await RequestAdministratorAsync(true, cancelled);
            return false;
        }
        return choice == ButtonResult.Yes && !cancelled() && WindowsNetworkService.Active;
    }

    [SupportedOSPlatform("windows")]
    internal async Task RequestAdministratorAsync(bool enableTun, Func<bool> cancelled)
    {
        if (_restartingAsAdministrator || Utils.IsAdministrator() || cancelled() || ViewModel is not { } main) return;
        _restartingAsAdministrator = true;
        try
        {
            var route = main.CurrentRoute;
            var member = main.GroupDisplay?.MemberId;
            var protect = (enableTun && CoreManager.Instance.IsRunning) ||
                main.StatusBarViewModel.Connection.Proxy is WindowsProxyState.Proxy or WindowsProxyState.Pac;
            var request = new DesktopRestart(enableTun, protect,
                Environment.GetEnvironmentVariable(Global.LocalAppData) == "1", route?.Ids.ToArray(), member);

            bool Obsolete() => cancelled() || main.CurrentRoute != route || !main.BlReloadEnabled;
            if (Obsolete())
            {
                NoticeManager.Instance.Enqueue(ResUI.OperationFailed);
                return;
            }
            IsEnabled = false;
            if (!await WindowsAdminRestart.LaunchAsync(request, Obsolete)) return;

            // Only the confirmed child may inherit this session. Keep the existing
            // core and Windows proxy intact through cancellation or a failed launch.
            await AppManager.Instance.AppExitAsync(false);
            Shutdown(true);
        }
        catch (OperationCanceledException) when (cancelled()) { }
        catch (Exception ex)
        {
            Logging.SaveLog(nameof(RequestAdministratorAsync), ex);
            NoticeManager.Instance.Enqueue(ShellStrings.RestartFailed);
        }
        finally
        {
            _restartingAsAdministrator = false;
            if (!_blCloseByUser) IsEnabled = true;
        }
    }
}

[SupportedOSPlatform("windows")]
internal static class NetworkServiceConsent
{
    private static bool _pending;

    internal static async Task<ButtonResult> ConfirmAsync(Window owner, bool tun, Func<bool> cancelled)
    {
        if (WindowsNetworkService.Active && !WindowsNetworkService.Unavailable) return ButtonResult.Yes;
        if (_pending || cancelled()) return ButtonResult.No;
        _pending = true;
        try
        {
            if (WindowsNetworkService.Installed)
            {
                if (await Task.Run(WindowsNetworkService.Initialize))
                {
                    if (!WindowsNetworkService.Busy) return ButtonResult.Yes;
                    NoticeManager.Instance.Enqueue(ShellStrings.ServiceBusy);
                    return ButtonResult.No;
                }
                NoticeManager.Instance.Enqueue(ShellStrings.ServiceUnavailable);
                if (WindowsNetworkService.SharedService) return ButtonResult.No;
                if (tun && !WindowsNetworkService.Active && !AppManager.Instance.Config.GuiItem.KillSwitch
                    && !Utils.IsAdministrator() && !cancelled())
                {
                    var fallback = new MessageBoxDialog(AppBranding.Name, ShellStrings.RestartForTun, ShellStrings.RestartAndEnable);
                    if (await fallback.ShowDialog<ButtonResult>(owner) == ButtonResult.Yes) return ButtonResult.Alternative;
                }
                return ButtonResult.No;
            }
            if (WindowsNetworkService.MachineInstall)
            {
                NoticeManager.Instance.Enqueue(ShellStrings.ServiceSetup);
                return ButtonResult.No;
            }
            var answer = await MessageBoxDialog.ServicePrompt(tun, Utils.IsAdministrator()).ShowDialog<ButtonResult>(owner);
            if (cancelled()) return ButtonResult.No;
            if (answer != ButtonResult.Yes) return answer;
            return await ChangeAsync(owner, false) ? ButtonResult.Yes : ButtonResult.No;
        }
        finally { _pending = false; }
    }

    internal static async Task<bool> ChangeAsync(Window owner, bool remove)
    {
        owner.IsEnabled = false;
        try
        {
            var result = await WindowsNetworkService.SetupAsync(remove);
            if (result == ServiceSetupResult.Success) return true;
            if (result != ServiceSetupResult.Cancelled)
            {
                var reason = result == ServiceSetupResult.WrongBundle ? ShellStrings.BundleMismatch : ShellStrings.ServiceUnavailable;
                NoticeManager.Instance.Enqueue(reason);
            }
            return false;
        }
        finally { owner.IsEnabled = true; }
    }
}
