using System.Diagnostics;
using Avalonia.Automation;
using v2rayN.Desktop.Common;

namespace v2rayN.Desktop.Views;

public partial class MainWindow
{
    private ToolbarReveal? _clientPanel;
    private ClientRelease? _availableClient;
    private Action? _clientAction;
    private bool _checkingClient;
    private bool _showClientResult;
    private readonly CancellationTokenSource _clientLifetime = new();

    private void InitializeClientUpdates()
    {
        menuClientCheck.IsVisible = true;
        menuCheckUpdate.Header = ShellStrings.ComponentCheck;
        if (CultureInfo.CurrentUICulture.TextInfo.IsRightToLeft)
            clientUpdateCopy.FlowDirection = FlowDirection.RightToLeft;

        _clientPanel = new ToolbarReveal(connectionBar, progress =>
        {
            clientUpdateClip.Height = progress * clientUpdatePanel.Height;
            clientUpdateClip.IsVisible = _clientPanel.IsOpen || progress > 0;
            clientUpdateClip.IsEnabled = _clientPanel.IsOpen;
        }, 330);

        menuClientCheck.Click += async (_, _) => await CheckClientAsync(true);
        btnClientUpdate.Click += (_, _) => ShowClientRelease();
        btnClientAction.Click += (_, _) => _clientAction?.Invoke();
        btnFoldClientUpdate.Click += (_, _) => CollapseClientPanel();
        clientUpdateClip.KeyDown += (_, e) =>
        {
            if (e.Key != Key.Escape) return;
            e.Handled = true;
            CollapseClientPanel();
        };
        Opened += StartClientChecks;
    }

    private async void StartClientChecks(object? sender, EventArgs args)
    {
        Opened -= StartClientChecks;
        Closed += (_, _) => _clientLifetime.Cancel();
        var token = _clientLifetime.Token;
        try
        {
            await Task.Delay(TimeSpan.FromSeconds(10), token);
            while (!token.IsCancellationRequested)
            {
                if (!_clientPanel.IsOpen && !_checkingClient) await CheckClientAsync(false);
                await Task.Delay(TimeSpan.FromHours(6), token);
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
    }

    private async Task CheckClientAsync(bool manual)
    {
        if (manual)
        {
            _showClientResult = true;
            ShowClientPanel(ShellStrings.ClientChecking, BaselineText(), null, null);
        }
        if (_checkingClient) return;
        _checkingClient = true;
        menuClientCheck.IsEnabled = false;
        var token = _clientLifetime.Token;
        try
        {
            // Windows proxy discovery can block even before an HTTP request starts.
            var result = await Task.Run(() => ClientReleaseCheck.CheckAsync(token), token);
            if (!token.IsCancellationRequested) ApplyClientResult(result, _showClientResult);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        finally
        {
            _checkingClient = false;
            _showClientResult = false;
            if (!token.IsCancellationRequested) menuClientCheck.IsEnabled = true;
        }
    }

    private static string BaselineText() => string.Format(ShellStrings.ClientBaseline, ClientReleaseCheck.Baseline.Label);

    private void ApplyClientResult(ReleaseResult result, bool manual)
    {
        // Keep a known offer if a subsequent check fails. Background checks never
        // open a panel or take focus away from connection controls.
        if (result.Status == ReleaseStatus.Available)
        {
            _availableClient = result.Release;
            var caption = string.Format(ShellStrings.ClientAvailable, _availableClient.Label);
            ToolTip.SetTip(btnClientUpdate, caption);
            AutomationProperties.SetName(btnClientUpdate, $"{ShellStrings.ClientUpdate} · {caption}");
            if (manual)
            {
                CollapseClientPanel();
                ShowFooterNotification(caption);
            }
            else if (!_clientPanel.IsOpen) clientUpdateSlot.IsVisible = true;
            return;
        }
        if (result.Status == ReleaseStatus.Current)
        {
            _availableClient = null;
            clientUpdateSlot.IsVisible = false;
            if (manual) ShowClientPanel(ShellStrings.ClientCurrent, BaselineText(), ShellStrings.ClientDone, CollapseClientPanel);
            return;
        }
        if (!manual) return;
        var reason = result.Status switch
        {
            ReleaseStatus.NoRelease => ShellStrings.ClientNoRelease,
            ReleaseStatus.RateLimited => ShellStrings.ClientRateLimit,
            ReleaseStatus.ProxyRequired => ShellStrings.ClientProxy,
            _ => ShellStrings.ClientNetwork
        };
        ShowClientPanel(ShellStrings.ClientFailed, reason, ShellStrings.ClientRetry, () => _ = CheckClientAsync(true));
    }

    private void ShowClientRelease()
    {
        if (_availableClient is not { } release) return;
        ShowClientPanel(string.Format(ShellStrings.ClientAvailable, release.Label), ShellStrings.ClientDetails,
            ShellStrings.ClientView, async () =>
            {
                try
                {
                    if (await Task.Run(() => ClientReleaseCheck.SystemProxyFor(release.Page)) == null)
                    {
                        ShowFooterNotification(ShellStrings.ClientProxy);
                        return;
                    }
                    Process.Start(new ProcessStartInfo(release.Page.AbsoluteUri) { UseShellExecute = true });
                }
                catch (Exception)
                {
                    ShowFooterNotification(ShellStrings.ClientLinkError);
                }
            });
    }

    private void ShowClientPanel(string heading, string detail, string? action, Action? execute)
    {
        clientUpdateSlot.IsVisible = false;
        clientUpdateTitle.Text = heading;
        clientUpdateDetail.Text = detail;
        ToolTip.SetTip(clientUpdateDetail, detail);
        btnClientAction.Content = action;
        btnClientAction.IsVisible = execute != null;
        _clientAction = execute;
        _clientPanel.Set(true);
        Dispatcher.UIThread.Post(() =>
        {
            if (_clientPanel.IsOpen) (btnClientAction.IsVisible ? btnClientAction : btnFoldClientUpdate).Focus();
        }, DispatcherPriority.Input);
    }

    private void CollapseClientPanel()
    {
        _showClientResult = false;
        _clientPanel.Set(false);
        clientUpdateSlot.IsVisible = _availableClient != null;
        if (clientUpdateSlot.IsVisible) btnClientUpdate.Focus();
        else menuMoreActions.Focus();
    }
}
