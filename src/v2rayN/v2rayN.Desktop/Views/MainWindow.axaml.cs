using Avalonia.Animation;
using Avalonia.Animation.Easings;
using Avalonia.Controls.Primitives;
using DialogHostAvalonia;
using v2rayN.Desktop.Base;
using v2rayN.Desktop.Common;
using v2rayN.Desktop.Manager;
using v2rayN.Desktop.ViewModels;

namespace v2rayN.Desktop.Views;

public partial class MainWindow : WindowBase<MainWindowViewModel>
{
    private static Config _config;
    private CheckUpdateView? _checkUpdateView;
    private BackupAndRestoreView? _backupAndRestoreView;
    private bool _blCloseByUser = false;

    private MsgView? _msgView;
    private ProfilesView? _profilesView;
    private ClashConnectionsView? _clashConnectionsView;
    private ClashProxiesView? _clashProxiesView;

    public MainWindow()
    {
        InitializeComponent();

        _config = AppManager.Instance.Config;
        if (OperatingSystem.IsWindows()) menuRebootAsAdmin.IsEnabled = !Utils.IsAdministrator();
        var notifications = AppEvents.SendSnackMsgRequested.AsObservable()
            .ObserveOn(RxSchedulers.MainThreadScheduler)
            .Subscribe(ShowFooterNotification);
        Closed += (_, _) => notifications.Dispose();

        KeyDown += MainWindow_KeyDown;
#if V2RAYF_BETA
        // The offline beta does not redistribute the third-party UWP helper.
        menuSettingsSetUWP.IsVisible = false;
#else
        menuSettingsSetUWP.Click += MenuSettingsSetUWP_Click;
#endif
        menuCheckUpdate.Click += MenuCheckUpdate_Click;
        btnNewUpdate.Click += MenuCheckUpdate_Click;
        menuBackupAndRestore.Click += MenuBackupAndRestore_Click;

        InitializeAppearanceMenu();

        this.WhenActivated(disposables =>
        {
            //servers
            this.BindCommand(ViewModel, vm => vm.AddVmessServerCmd, v => v.menuAddVmessServer).DisposeWith(disposables);
            this.BindCommand(ViewModel, vm => vm.AddVlessServerCmd, v => v.menuAddVlessServer).DisposeWith(disposables);
            this.BindCommand(ViewModel, vm => vm.AddShadowsocksServerCmd, v => v.menuAddShadowsocksServer).DisposeWith(disposables);
            this.BindCommand(ViewModel, vm => vm.AddSocksServerCmd, v => v.menuAddSocksServer).DisposeWith(disposables);
            this.BindCommand(ViewModel, vm => vm.AddHttpServerCmd, v => v.menuAddHttpServer).DisposeWith(disposables);
            this.BindCommand(ViewModel, vm => vm.AddTrojanServerCmd, v => v.menuAddTrojanServer).DisposeWith(disposables);
            this.BindCommand(ViewModel, vm => vm.AddHysteria2ServerCmd, v => v.menuAddHysteria2Server).DisposeWith(disposables);
            this.BindCommand(ViewModel, vm => vm.AddTuicServerCmd, v => v.menuAddTuicServer).DisposeWith(disposables);
            this.BindCommand(ViewModel, vm => vm.AddWireguardServerCmd, v => v.menuAddWireguardServer).DisposeWith(disposables);
            this.BindCommand(ViewModel, vm => vm.AddAnytlsServerCmd, v => v.menuAddAnytlsServer).DisposeWith(disposables);
            this.BindCommand(ViewModel, vm => vm.AddNaiveServerCmd, v => v.menuAddNaiveServer).DisposeWith(disposables);
            this.BindCommand(ViewModel, vm => vm.AddMasqueServerCmd, v => v.menuAddMasqueServer).DisposeWith(disposables);
            this.BindCommand(ViewModel, vm => vm.AddCustomServerCmd, v => v.menuAddCustomServer).DisposeWith(disposables);
            this.BindCommand(ViewModel, vm => vm.AddCustomOutboundServerCmd, v => v.menuAddCustomOutboundServer).DisposeWith(disposables);
            this.BindCommand(ViewModel, vm => vm.AddPolicyGroupServerCmd, v => v.menuAddPolicyGroupServer).DisposeWith(disposables);
            this.BindCommand(ViewModel, vm => vm.AddProxyChainServerCmd, v => v.menuAddProxyChainServer).DisposeWith(disposables);
            this.BindCommand(ViewModel, vm => vm.AddServerViaClipboardCmd, v => v.menuAddServerViaClipboard).DisposeWith(disposables);
            this.BindCommand(ViewModel, vm => vm.AddServerViaScanCmd, v => v.menuAddServerViaScan).DisposeWith(disposables);
            this.BindCommand(ViewModel, vm => vm.AddServerViaImageCmd, v => v.menuAddServerViaImage).DisposeWith(disposables);

            //sub
            this.BindCommand(ViewModel, vm => vm.SubSettingCmd, v => v.menuSubSetting).DisposeWith(disposables);
            this.BindCommand(ViewModel, vm => vm.SubUpdateCmd, v => v.menuSubUpdate).DisposeWith(disposables);
            this.BindCommand(ViewModel, vm => vm.SubUpdateViaProxyCmd, v => v.menuSubUpdateViaProxy).DisposeWith(disposables);
            this.BindCommand(ViewModel, vm => vm.SubGroupUpdateCmd, v => v.menuSubGroupUpdate).DisposeWith(disposables);
            this.BindCommand(ViewModel, vm => vm.SubGroupUpdateViaProxyCmd, v => v.menuSubGroupUpdateViaProxy).DisposeWith(disposables);

            //setting
            this.BindCommand(ViewModel, vm => vm.OptionSettingCmd, v => v.menuOptionSetting).DisposeWith(disposables);
            this.BindCommand(ViewModel, vm => vm.OptionSettingCmd, v => v.btnOptionSettings).DisposeWith(disposables);
            this.BindCommand(ViewModel, vm => vm.RoutingSettingCmd, v => v.menuRoutingSetting).DisposeWith(disposables);
            this.BindCommand(ViewModel, vm => vm.DNSSettingCmd, v => v.menuDNSSetting).DisposeWith(disposables);
            this.BindCommand(ViewModel, vm => vm.FullConfigTemplateCmd, v => v.menuFullConfigTemplate).DisposeWith(disposables);
            this.BindCommand(ViewModel, vm => vm.GlobalHotkeySettingCmd, v => v.menuGlobalHotkeySetting).DisposeWith(disposables);
            this.BindCommand(ViewModel, vm => vm.RebootAsAdminCmd, v => v.menuRebootAsAdmin).DisposeWith(disposables);
            this.BindCommand(ViewModel, vm => vm.ClearServerStatisticsCmd, v => v.menuClearServerStatistics).DisposeWith(disposables);
            this.BindCommand(ViewModel, vm => vm.OpenTheFileLocationCmd, v => v.menuOpenTheFileLocation).DisposeWith(disposables);
            this.BindCommand(ViewModel, vm => vm.RegionalPresetDefaultCmd, v => v.menuRegionalPresetsDefault).DisposeWith(disposables);
            this.BindCommand(ViewModel, vm => vm.RegionalPresetRussiaCmd, v => v.menuRegionalPresetsRussia).DisposeWith(disposables);
            this.BindCommand(ViewModel, vm => vm.RegionalPresetIranCmd, v => v.menuRegionalPresetsIran).DisposeWith(disposables);

            this.BindCommand(ViewModel, vm => vm.ReloadCmd, v => v.menuReload).DisposeWith(disposables);
            this.OneWayBind(ViewModel, vm => vm.BlReloadEnabled, v => v.menuReload.IsEnabled).DisposeWith(disposables);
            this.OneWayBind(ViewModel, vm => vm.BlNewUpdate, v => v.btnNewUpdate.IsVisible).DisposeWith(disposables);

            this.OneWayBind(ViewModel, vm => vm.StatusBarViewModel, v => v.contentStatusBarView.Content).DisposeWith(disposables);

            InitializeContent(disposables);
            this.WhenAnyValue(v => v.ViewModel.BlReloadEnabled)
                .ObserveOn(RxSchedulers.MainThreadScheduler)
                .Subscribe(RefreshConnectionStatus)
                .DisposeWith(disposables);
            DispatcherTimer.Run(() =>
            {
                RefreshConnectionStatus(ViewModel.BlReloadEnabled);
                return true;
            }, TimeSpan.FromMilliseconds(500)).DisposeWith(disposables);

            ViewModel.ReadTextFromClipboardInteraction.RegisterHandler(async interaction =>
            {
                var result = await AvaUtils.GetClipboardData(this);
                interaction.SetOutput(result);
            }).DisposeWith(disposables);

            ViewModel.ScanScreenInteraction.RegisterHandler(async interaction =>
            {
                ShowHideWindow(false);
                await Task.Delay(200);
                var result = QRCodeAvaloniaUtils.CaptureScreen();
                ShowHideWindow(true);
                interaction.SetOutput(result);
            }).DisposeWith(disposables);

            ViewModel.BrowseImageFileInteraction.RegisterHandler(async interaction =>
            {
                var result = await UI.OpenFileDialog(null);
                interaction.SetOutput(result);
            }).DisposeWith(disposables);

            ViewModel.ShowHideWindowInteraction.RegisterHandler(interaction =>
            {
                ShowHideWindow(interaction.Input);
                interaction.SetOutput(RxVoid.Default);
            }).DisposeWith(disposables);

            AppEvents.AppExitRequested
              .AsObservable()
              .ObserveOn(RxSchedulers.MainThreadScheduler)
              .Subscribe(_ => StorageUI())
              .DisposeWith(disposables);

            AppEvents.ShutdownRequested
              .AsObservable()
              .ObserveOn(RxSchedulers.MainThreadScheduler)
              .Subscribe(Shutdown)
              .DisposeWith(disposables);
        });

        if (Utils.IsWindows())
        {
            Title = AppBranding.Name;

            if (!Design.IsDesignMode)
            {
                ThreadPool.RegisterWaitForSingleObject(Program.ProgramStarted, OnProgramStarted, null, -1, false);
                HotkeyManager.Instance.Init(_config, OnHotkeyHandler);
            }
        }
        else
        {
            Title = AppBranding.Name;
            menuAddServerViaScan.IsVisible = false;
        }

        if (_config.UiItem.AutoHideStartup && Utils.IsWindows())
        {
            WindowState = WindowState.Minimized;
        }

        AddHelpMenuItem();
        if (ClientReleaseCheck.IsSupported && !Design.IsDesignMode) InitializeClientUpdates();
#if V2RAYF_BETA
        if (!Design.IsDesignMode) InitializeBetaSetup();
#endif
    }

    #region Event

    private void OnProgramStarted(object state, bool timeout)
    {
        Dispatcher.UIThread.Post(() =>
                ShowHideWindow(true),
            DispatcherPriority.Default);
    }

    private int _failedServicePolls;
    private ServicePollResult _lastServiceNotice = ServicePollResult.Available;
    private enum MonitorNotice { None, Service, Block }
    private MonitorNotice _monitorNotice;
    private bool _serviceBlocked;

    internal void ObserveServiceBlock(bool blocked)
    {
        if (_serviceBlocked == blocked) return;
        _serviceBlocked = blocked;
        if (blocked)
        {
            ShowFooterNotification(ShellStrings.CrashBlocked);
            _monitorNotice = MonitorNotice.Block;
        }
        else if (_monitorNotice == MonitorNotice.Block)
        {
            _ = DismissFooterNotificationAsync();
        }
    }

    internal void ObserveServicePoll(ServicePollResult result)
    {
        // Only the advisory is delayed. The first IPC failure already invalidated Tunnel.
        if (result == ServicePollResult.Skipped) return;
        if (result == ServicePollResult.Failed)
        {
            if (++_failedServicePolls < 3) return;
        }
        else _failedServicePolls = 0;

        if (_lastServiceNotice == result) return;
        _lastServiceNotice = result;
        if (result == ServicePollResult.Available)
        {
            if (_monitorNotice == MonitorNotice.Service) _ = DismissFooterNotificationAsync();
            return;
        }

        ShowFooterNotification(result == ServicePollResult.Busy ? ShellStrings.ServiceBusy : ShellStrings.ServiceUnavailable);
        _monitorNotice = MonitorNotice.Service;
    }

    private void ShowFooterNotification(string message)
    {
        if (string.IsNullOrWhiteSpace(message)) return;

        _monitorNotice = MonitorNotice.None;
        notificationHistory.Items.Insert(0, message);

        var previous = latestNotification.Text;
        var showLeaving = _noticeShowing && !string.IsNullOrEmpty(previous);
        latestNotification.Text = message.ReplaceLineEndings(" ").Trim();
        latestNotification.IsVisible = true;
        noticeListIcon.IsVisible = false;
        btnNotifications.Classes.Set("idle", false);
        btnNotifications.IsVisible = true;
        _noticeShowing = true;

        _noticeAnimation?.Cancel();
        _noticeAnimation = new CancellationTokenSource();
        _ = PlayNoticeAnimationAsync(previous, showLeaving, _noticeAnimation.Token);

        // The latest notice stays for a while, then leaves; the list remains reachable.
        _noticeTimer ??= new DispatcherTimer();
        _noticeTimer.Stop();
        _noticeTimer.Interval = NoticeLifetime;
        _noticeTimer.Tick -= NoticeTimer_Tick;
        _noticeTimer.Tick += NoticeTimer_Tick;
        _noticeTimer.Start();

        if (btnNotifications.Flyout?.IsOpen == true)
        {
            Dispatcher.UIThread.Post(() =>
            {
                if (notificationHistory.ContainerFromIndex(0) is Control card)
                {
                    _ = RunNoticeAnimationAsync(card, NoticeEnter, CancellationToken.None);
                }
            }, DispatcherPriority.Loaded);
        }
    }

    private CancellationTokenSource? _noticeAnimation;
    private DispatcherTimer? _noticeTimer;
    private bool _noticeShowing;
    private static TimeSpan NoticeLifetime = TimeSpan.FromMinutes(3);

    private void NoticeTimer_Tick(object? sender, EventArgs e) => _ = DismissFooterNotificationAsync();

    private async Task DismissFooterNotificationAsync()
    {
        _noticeTimer?.Stop();
        if (!_noticeShowing) return;
        _noticeShowing = false;
        _monitorNotice = MonitorNotice.None;

        _noticeAnimation?.Cancel();
        _noticeAnimation = new CancellationTokenSource();
        var token = _noticeAnimation.Token;
        leavingNotification.IsVisible = false;
        leavingNotification.Text = null;
        await RunNoticeAnimationAsync(latestNotification, NoticeLeave, token);
        if (token.IsCancellationRequested) return;

        // Only a quiet list icon is left, dimmer than a notice so it does not read as a new one.
        latestNotification.IsVisible = false;
        latestNotification.Text = null;
        btnNotifications.Classes.Set("idle", true);
        noticeListIcon.IsVisible = true;
        await RunNoticeAnimationAsync(noticeListIcon, NoticeFadeIn, token);
    }

    // Each notice slides up and fades in; the one it replaces slides up and fades out.
    private static Animation NoticeAnimation(double from, double to, double fromOpacity, double toOpacity) => new()
    {
        Duration = TimeSpan.FromMilliseconds(220),
        Easing = new CubicEaseOut(),
        FillMode = FillMode.Forward,
        Children =
        {
            new KeyFrame
            {
                Cue = new Cue(0),
                Setters =
                {
                    new Setter(OpacityProperty, fromOpacity),
                    new Setter(TranslateTransform.YProperty, from),
                },
            },
            new KeyFrame
            {
                Cue = new Cue(1),
                Setters =
                {
                    new Setter(OpacityProperty, toOpacity),
                    new Setter(TranslateTransform.YProperty, to),
                },
            },
        },
    };

    private static readonly Animation NoticeFadeIn = NoticeAnimation(0, 0, 0, 1);
    private static readonly Animation NoticeEnter = NoticeAnimation(10, 0, 0, 1);
    private static readonly Animation NoticeLeave = NoticeAnimation(0, -10, 1, 0);

    private static async Task RunNoticeAnimationAsync(Visual target, Animation animation, CancellationToken token)
    {
        // The slide animates TranslateTransform.Y, so the target needs that transform.
        if (target.RenderTransform is not TranslateTransform)
        {
            target.RenderTransform = new TranslateTransform();
        }

        try
        {
            await animation.RunAsync(target, token);
        }
        catch (OperationCanceledException)
        {
        }
    }

    private async Task PlayNoticeAnimationAsync(string? previous, bool showLeaving, CancellationToken token)
    {
        var entering = RunNoticeAnimationAsync(latestNotification, NoticeEnter, token);
        if (showLeaving)
        {
            leavingNotification.Text = previous;
            leavingNotification.IsVisible = true;
            await RunNoticeAnimationAsync(leavingNotification, NoticeLeave, token);
            if (!token.IsCancellationRequested)
            {
                leavingNotification.IsVisible = false;
                leavingNotification.Text = null;
            }
        }
        else
        {
            leavingNotification.IsVisible = false;
            leavingNotification.Text = null;
        }
        await entering;
    }

    private void OnHotkeyHandler(EGlobalHotkey e)
    {
        switch (e)
        {
            case EGlobalHotkey.ShowForm:
                Dispatcher.UIThread.Post(() => ShowHideWindow(null));
                break;

            case EGlobalHotkey.SystemProxyClear:
            case EGlobalHotkey.SystemProxySet:
            case EGlobalHotkey.SystemProxyUnchanged:
            case EGlobalHotkey.SystemProxyPac:
                AppEvents.SysProxyChangeRequested.Publish((ESysProxyType)((int)e - 1));
                break;
        }
    }

    protected override async void OnClosing(WindowClosingEventArgs e)
    {
        if (_blCloseByUser)
        {
            return;
        }

        Logging.SaveLog("OnClosing -> " + e.CloseReason.ToString());

        switch (e.CloseReason)
        {
            case WindowCloseReason.OwnerWindowClosing or WindowCloseReason.WindowClosing:
                e.Cancel = true;
                ShowHideWindow(false);
                break;

            case WindowCloseReason.ApplicationShutdown or WindowCloseReason.OSShutdown:
                await AppManager.Instance.AppExitAsync(false);
                break;
        }

        base.OnClosing(e);
    }

    private async void MainWindow_KeyDown(object? sender, KeyEventArgs e)
    {
        if (e.KeyModifiers is KeyModifiers.Control or KeyModifiers.Meta)
        {
            switch (e.Key)
            {
                case Key.V:
                    await AddServerViaClipboardAsync();
                    break;

                case Key.S:
                    await ScanScreenTaskAsync();
                    break;
            }
        }
        else
        {
            if (e.Key == Key.F5)
            {
                ViewModel?.Reload();
            }
        }
    }

    private void MenuSettingsSetUWP_Click(object? sender, RoutedEventArgs e)
    {
        ProcUtils.ProcessStart(Utils.GetBinPath("EnableLoopback.exe"));
    }

    public async Task AddServerViaClipboardAsync()
    {
        var clipboardData = await AvaUtils.GetClipboardData(this);
        if (clipboardData.IsNotEmpty() && ViewModel != null)
        {
            await ViewModel.AddServerViaClipboardAsync(clipboardData);
        }
    }

    public async Task ScanScreenTaskAsync()
    {
        ShowHideWindow(false);

        await Task.Delay(200);

        var bytes = QRCodeAvaloniaUtils.CaptureScreen();
        if (bytes != null && ViewModel != null)
        {
            await ViewModel.ScanScreenResult(bytes);
        }

        ShowHideWindow(true);
    }

    private void MenuCheckUpdate_Click(object? sender, RoutedEventArgs e)
    {
        _checkUpdateView ??= new CheckUpdateView();
        _checkUpdateView.ViewModel = ViewModel?.CheckUpdateViewModel;
        DialogHost.Show(_checkUpdateView);

        AppEvents.HasUpdateNotified.Publish(false);
    }

    private void MenuBackupAndRestore_Click(object? sender, RoutedEventArgs e)
    {
        _backupAndRestoreView ??= new BackupAndRestoreView();
        _backupAndRestoreView.ViewModel = ViewModel?.BackupAndRestoreViewModel;
        DialogHost.Show(_backupAndRestoreView);
    }

    private void Shutdown(bool obj)
    {
        if (obj is bool b && _blCloseByUser == false)
        {
            _blCloseByUser = b;
        }
        StorageUI();
        if (Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            HotkeyManager.Instance.Dispose();
            desktop.Shutdown();
        }
    }

    #endregion Event

    #region UI

    public void ShowHideWindow(bool? blShow)
    {
        var bl = blShow ??
                    (Utils.IsLinux() || Utils.IsMacOS()
                    ? (!AppManager.Instance.ShowInTaskbar ^ (WindowState == WindowState.Minimized))
                    : !AppManager.Instance.ShowInTaskbar);
        if (bl)
        {
            Show();
            if (WindowState == WindowState.Minimized)
            {
                WindowState = WindowState.Normal;
            }
            Activate();
            Focus();
        }
        else
        {
            if (Utils.IsLinux() && _config.UiItem.Hide2TrayWhenClose == false)
            {
                WindowState = WindowState.Minimized;
                return;
            }

            foreach (var ownedWindow in OwnedWindows)
            {
                ownedWindow.Close();
            }
            Hide();
        }

        AppManager.Instance.ShowInTaskbar = bl;
    }

    protected override void OnLoaded(object? sender, RoutedEventArgs e)
    {
        base.OnLoaded(sender, e);
        if (_config.UiItem.AutoHideStartup)
        {
            ShowHideWindow(false);
        }
    }

    private void RefreshConnectionStatus(bool reloadEnabled)
    {
        var group = ViewModel?.GroupDisplay;
        var name = group == null ? null : _profilesView?.GetInlineGroupDisplayName(group.GroupId);
        CompactShellViewModel.Instance.Refresh(reloadEnabled, group, name, ViewModel?.RunningRouteExit);
        if (ViewModel != null) _profilesView?.RefreshRoute(ViewModel);
    }

    private void StorageUI()
    {
        ConfigHandler.SaveWindowSizeItem(_config, GetType().Name, Width, Height);
    }

    private sealed class RouteSubscription(Action dispose) : IDisposable
    {
        public void Dispose() => dispose();
    }

    private void InitializeContent(MultipleDisposable disposables)
    {
        _msgView ??= new MsgView { DataContext = ViewModel?.MsgViewModel };
        ViewModel?.EnableRouteEditing();
        void RemapBookmarks(IReadOnlyDictionary<string, string> map) => Dispatcher.UIThread.Post(() =>
        {
            try { new RouteBookmarks(Utils.GetConfigPath("route-bookmarks.json")).Remap(map); }
            catch (Exception ex) { Logging.SaveLog(nameof(RemapBookmarks), ex); }
        });
        InlineGroupStore.Instance.ProfilesRemapped += RemapBookmarks;
        new RouteSubscription(() => InlineGroupStore.Instance.ProfilesRemapped -= RemapBookmarks).DisposeWith(disposables);
        _profilesView ??= new ProfilesView { DataContext = ViewModel?.ProfilesViewModel };
        _clashProxiesView ??= new ClashProxiesView { DataContext = ViewModel?.ClashProxiesViewModel };
        _clashConnectionsView ??= new ClashConnectionsView { DataContext = ViewModel?.ClashConnectionsViewModel };
        tabProfiles.Content = _profilesView;
        tabContent.Content = _msgView;

        this.WhenAnyValue(x => x.ViewModel!.ShowClashUI)
            .ObserveOn(RxSchedulers.MainThreadScheduler)
            .Subscribe(show =>
            {
                tabStripH.ItemsSource = new[] { ResUI.MsgInformationTitle, ResUI.TbProxies, ResUI.TbConnections };
                tabStripH.IsVisible = show;
                tabStripH.SelectedIndex = 0;
                tabContent.Content = _msgView;
            }).DisposeWith(disposables);
        tabStripH.GetObservable(SelectingItemsControl.SelectedIndexProperty)
            .Subscribe(index => tabContent.Content = index switch
            {
                1 => _clashProxiesView,
                2 => _clashConnectionsView,
                _ => _msgView,
            }).DisposeWith(disposables);
    }

    private void InitializeAppearanceMenu()
    {
        var settings = new ThemeSettingViewModel();
        var currentTheme = string.IsNullOrEmpty(settings.CurrentTheme) ? nameof(ETheme.FollowSystem) : settings.CurrentTheme;
        foreach (var theme in Utils.GetEnumNames<ETheme>())
        {
            AddChoice(menuTheme, theme, theme == currentTheme, () => settings.CurrentTheme = theme);
        }
        foreach (var size in Enumerable.Range(Global.MinFontSize, Global.MinFontSizeCount))
        {
            AddChoice(menuFontSize, size.ToString(CultureInfo.CurrentCulture), size == settings.EffectiveFontSize, () => settings.CurrentFontSize = size);
        }
        foreach (var language in Global.LanguageOptions)
        {
            AddChoice(menuLanguage, language.Display, language.Value == settings.CurrentLanguage, () => settings.CurrentLanguage = language.Value);
        }

        static void AddChoice(MenuItem parent, string label, bool selected, Action select)
        {
            var item = new MenuItem { Header = label, ToggleType = MenuItemToggleType.Radio, GroupName = parent.Name, IsChecked = selected };
            item.Click += (_, _) => select();
            parent.Items.Add(item);
        }
    }

    private void AddHelpMenuItem()
    {
        var coreInfo = CoreInfoManager.Instance.GetCoreInfo();
        foreach (var it in coreInfo
            .Where(t => t.CoreType is not ECoreType.v2fly
                        and not ECoreType.hysteria))
        {
            var item = new MenuItem()
            {
                Tag = it.Url?.Replace(@"/releases", ""),
                Header = string.Format(ResUI.menuWebsiteItem, it.CoreType.ToString().Replace("_", " ")).UpperFirstChar()
            };
            item.Click += MenuItem_Click;
            menuHelp.Items.Add(item);
        }
    }

    private void MenuItem_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is MenuItem item)
        {
            ProcUtils.ProcessStart(item.Tag?.ToString());
        }
    }

    #endregion UI
}
