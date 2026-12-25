using DialogHostAvalonia;
using v2rayN.Desktop.Common;
using v2rayN.Desktop.ViewModels;

namespace v2rayN.Desktop.Views;

public partial class StatusBarView : ReactiveUserControl<StatusBarViewModel>
{
    private static Config _config;

    public StatusBarView()
    {
        InitializeComponent();
        if (CultureInfo.CurrentUICulture.TextInfo.IsRightToLeft)
        {
            txtConnectedGroup.FlowDirection = txtGroupMember.FlowDirection = FlowDirection.RightToLeft;
        }

        _config = AppManager.Instance.Config;
        connectionMode.IsVisible = OperatingSystem.IsWindows();
        legacyProxy.IsVisible = spEnableTun.IsVisible = !connectionMode.IsVisible;
        connectionMode.Selected += mode => _ = ViewModel?.SelectModeAsync(mode);
        connectionMode.TestRequested += () => _ = ViewModel?.TestCurrentTunAsync();
        if (connectionMode.IsVisible)
        {
            // When the Update button appears, trim long server names before wrapping Routing.
            SizeChanged += (_, e) =>
            {
                const double indicatorAndGaps = 16 + 12 + 12 + 16 + 12;
                var reserved = indicatorAndGaps + btnToggleCore.DesiredSize.Width +
                    connectionMode.DesiredSize.Width + routingControls.DesiredSize.Width;
                serverSummary.MaxWidth = groupSummary.MaxWidth = Math.Clamp(Math.Floor(e.NewSize.Width - reserved), 112, 176);
            };
        }

        txtRunningServerDisplay.Tapped += TxtRunningServerDisplay_Tapped;

        this.WhenActivated(disposables =>
        {
            if (connectionMode.IsVisible)
            {
                var model = ViewModel;
                void Display(DesktopConnection state, bool animate)
                {
                    coreIndicator.Classes.Set("unverified", state.Pending || state.Mode == null ||
                        state.Mode == DesktopMode.Tun && state.TunTest != TunTestState.Passed);
                    connectionMode.ShowConnection(state, animate);
                    if (!state.Pending) RefreshIcon();
                }
                Display(model.Connection, false);
                model.ConnectionChanged.AsObservable().ObserveOn(RxSchedulers.MainThreadScheduler)
                    .Subscribe(state => Display(state, true)).DisposeWith(disposables);
            }
            else
            {
                this.Bind(ViewModel, vm => vm.EnableTun, v => v.togEnableTun.IsChecked).DisposeWith(disposables);
                this.Bind(ViewModel, vm => vm.SystemProxySelected, v => v.cmbSystemProxy.SelectedIndex).DisposeWith(disposables);
            }
            new RoutingPicker(cmbRoutings2, ViewModel).DisposeWith(disposables);

            ViewModel.SetClipboardDataInteraction.RegisterHandler(async interaction =>
            {
                var strData = interaction.Input;
                await AvaUtils.SetClipboardData(this, strData);
                interaction.SetOutput(RxVoid.Default);
            }).DisposeWith(disposables);

            ViewModel.PasswordInputInteraction.RegisterHandler(async interaction =>
            {
                var result = await PasswordInputAsync();
                interaction.SetOutput(result);
            }).DisposeWith(disposables);

            ViewModel.DispatcherRefreshIconInteraction.RegisterHandler(interaction =>
            {
                Dispatcher.UIThread.Post(RefreshIcon, DispatcherPriority.Default);
                interaction.SetOutput(RxVoid.Default);
            }).DisposeWith(disposables);
        });

        if (Utils.IsNonWindows() && cmbSystemProxy.Items.IsReadOnly == false)
        {
            cmbSystemProxy.Items.RemoveAt(cmbSystemProxy.Items.Count - 1);
        }

        // Because this view has not yet been initialized when DispatcherRefreshIconInteraction is first called.
        RefreshIcon();
    }

    private void RefreshIcon()
    {
        if (Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            if (desktop.MainWindow == null) return;
            desktop.MainWindow.Icon = AvaUtils.GetAppIcon(OperatingSystem.IsWindows() && ViewModel != null
                ? ViewModel.Connection.ProxyType : _config.SystemProxyItem.SysProxyType);
            var iconslist = TrayIcon.GetIcons(Application.Current);
            if (iconslist is not { Count: > 0 }) return;
            iconslist[0].Icon = desktop.MainWindow.Icon;
            TrayIcon.SetIcons(Application.Current, iconslist);
        }
    }

    private async Task<string?> PasswordInputAsync()
    {
        var dialog = new SudoPasswordInputView();
        var obj = await DialogHost.Show(dialog);

        var password = obj?.ToString();
        if (password.IsNullOrEmpty())
        {
            togEnableTun.IsChecked = false;
            return password;
        }

        AppManager.Instance.LinuxSudoPwd = password;
        return password;
    }

    private void TxtRunningServerDisplay_Tapped(object? sender, Avalonia.Input.TappedEventArgs e)
    {
        if (ViewModel?.Connection.Mode == DesktopMode.Tun)
        {
            _ = ViewModel.TestCurrentTunAsync();
            return;
        }
        if (CoreManager.Instance.IsRunning && CoreManager.Instance.RunningProfileId == _config.IndexId)
        {
            _ = ViewModel?.TestServerAvailability();
        }
    }

    private async void ToggleCore_Click(object? sender, RoutedEventArgs e)
    {
        if (TopLevel.GetTopLevel(this) is MainWindow { ViewModel: { } main })
        {
            await CompactShellViewModel.Instance.ToggleCoreAsync(main);
        }
    }
}
