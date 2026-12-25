using v2rayN.Desktop.Common;
using v2rayN.Desktop.Views;
using ServiceLib.Handler.Builder;

namespace v2rayN.Desktop;

public partial class App : Application
{
    private QuickSwitchWindow? _quickSwitch;

    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);

        AppDomain.CurrentDomain.UnhandledException += CurrentDomain_UnhandledException;
        TaskScheduler.UnobservedTaskException += TaskScheduler_UnobservedTaskException;
    }

    public override void OnFrameworkInitializationCompleted()
    {
        var viewLocator = SimpleViewLocator.Instance;
        DataTemplates.Add(viewLocator);

        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            if (!Design.IsDesignMode)
            {
                if (OperatingSystem.IsWindows())
                {
                    CoreManager.Instance.EnableSwitchProtection();
                    CoreInfoManager.Instance.UsesOwnClientUpdates = ClientReleaseCheck.IsSupported;
                }
                AppManager.Instance.InitComponents();
                DataContext = StatusBarViewModel.Instance;
            }

            var resume = Program.Restart;
            var route = resume?.Route is { Length: > 1 } ids
                ? new SessionRoute("route-" + Utils.GetGuid(false), Array.AsReadOnly(ids)) : null;
            var mainWindowViewModel = new MainWindowViewModel(restoreSwitchGroup: OperatingSystem.IsWindows() && !Design.IsDesignMode,
                resumedRoute: route, resumedMember: resume?.GroupMember);
            var mainWindow = (MainWindow)viewLocator.Build(mainWindowViewModel);
            mainWindow.ViewModel = mainWindowViewModel;
            desktop.MainWindow = mainWindow;

            if (OperatingSystem.IsWindows() && !Design.IsDesignMode)
            {
                mainWindowViewModel.RequestAdministratorAsync = mainWindow.RequestAdministratorAsync;
                mainWindowViewModel.ConfirmTunServiceAsync = mainWindow.ConfirmTunServiceAsync;
                if (Program.StartupNotice is { } notice)
                    mainWindow.Opened += (_, _) => NoticeManager.Instance.Enqueue(notice);
                var status = mainWindowViewModel.StatusBarViewModel;
                status.RefreshDesktopMode();
                var blocked = false;
                var monitoring = false;
                var stopped = false;
                var pending = Task.CompletedTask;
                async Task PollServiceAsync()
                {
                    var result = await WindowsNetworkService.PollAsync();
                    if (stopped || !WindowsNetworkService.Active || !mainWindowViewModel.BlReloadEnabled) return;
                    mainWindow.ObserveServicePoll(result);
                }

                var monitor = DispatcherTimer.Run(() =>
                {
                    if (WindowsNetworkService.Active && mainWindowViewModel.BlReloadEnabled)
                    {
                        monitoring = true;
                        if (pending.IsCompleted) pending = PollServiceAsync();
                        if (!blocked && WindowsNetworkService.Blocked) NoticeManager.Instance.Enqueue(ShellStrings.CrashBlocked);
                        blocked = WindowsNetworkService.Blocked;
                    }
                    else if (monitoring && !WindowsNetworkService.Active)
                    {
                        monitoring = false;
                        blocked = false;
                        mainWindow.ObserveServicePoll(ServicePollResult.Available);
                    }
                    if (mainWindowViewModel.BlReloadEnabled) status.RefreshDesktopMode();
                    return true;
                }, TimeSpan.FromMilliseconds(500));
                desktop.Exit += (_, _) => { stopped = true; monitor.Dispose(); };
            }

            if (OperatingSystem.IsWindows() && !Design.IsDesignMode && TrayIcon.GetIcons(this) is { Count: > 0 } icons)
            {
                icons[0].Command = ReactiveCommand.Create(() =>
                {
                    if (_quickSwitch == null)
                    {
                        _quickSwitch = new QuickSwitchWindow();
                        _quickSwitch.Closed += (_, _) => _quickSwitch = null;
                    }
                    _quickSwitch.ShowFromTray();
                });
            }

            if (OperatingSystem.IsMacOS())
            {
                Current?.TryGetFeature<IActivatableLifetime>()?.Activated += OnMacOSActivated;
            }
        }

        base.OnFrameworkInitializationCompleted();
    }

    #region MacOS Activation

    private void OnMacOSActivated(object? sender, ActivatedEventArgs args)
    {
        if (args.Kind != ActivationKind.Reopen)
        {
            return;
        }

        if ((ApplicationLifetime as IClassicDesktopStyleApplicationLifetime)?.MainWindow is not MainWindow mainWindow)
        {
            return;
        }

        var isMiniaturized = MacAppUtils.IsWindowMiniaturized(mainWindow);

        Dispatcher.UIThread.Post(() =>
        {
            if (isMiniaturized)
            {
                RestoreMacOSAccessoryPolicyAfterMiniaturize(mainWindow);
                mainWindow.ShowHideWindow(true);
                return;
            }

            if (!AppManager.Instance.Config.UiItem.MacOSShowInDock)
            {
                MacAppUtils.SetActivationPolicyAccessory();
            }

            mainWindow.ShowHideWindow(true);
        });
    }

    private static void RestoreMacOSAccessoryPolicyAfterMiniaturize(MainWindow mainWindow)
    {
        if (AppManager.Instance.Config.UiItem.MacOSShowInDock)
        {
            return;
        }

        mainWindow
            .GetObservable(Window.WindowStateProperty)
            .Skip(1)
            .Where(state => state != WindowState.Minimized)
            .Take(1)
            .ObserveOn(RxSchedulers.MainThreadScheduler)
            .Subscribe(_ => QueueMacOSAccessoryPolicyRestore(mainWindow));
    }

    private static void QueueMacOSAccessoryPolicyRestore(MainWindow mainWindow)
    {
        // AppKit may keep isMiniaturized set until the Dock restore animation finishes.
        DispatcherTimer.RunOnce(() => RestoreMacOSAccessoryPolicy(mainWindow), TimeSpan.FromMilliseconds(300));
    }

    private static void RestoreMacOSAccessoryPolicy(MainWindow mainWindow)
    {
        if (AppManager.Instance.Config.UiItem.MacOSShowInDock || MacAppUtils.IsWindowMiniaturized(mainWindow))
        {
            return;
        }

        MacAppUtils.SetActivationPolicyAccessory();
        mainWindow.Activate();
        mainWindow.Focus();
    }

    #endregion MacOS Activation

    #region App Event

    private void ShowMainWindowClick(object? sender, EventArgs e)
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime { MainWindow: MainWindow main })
            main.ShowHideWindow(true);
    }

    private void CurrentDomain_UnhandledException(object sender, UnhandledExceptionEventArgs e)
    {
        if (e.ExceptionObject != null)
        {
            Logging.SaveLog("CurrentDomain_UnhandledException", (Exception)e.ExceptionObject);
        }
    }

    private void TaskScheduler_UnobservedTaskException(object? sender, UnobservedTaskExceptionEventArgs e)
    {
        Logging.SaveLog("TaskScheduler_UnobservedTaskException", e.Exception);
    }

    private async void MenuAddServerViaClipboardClick(object? sender, EventArgs e)
    {
        try
        {
            if (Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime { MainWindow: not null })
            {
                AppEvents.AddServerViaClipboardRequested.Publish();
                await Task.Delay(1000);
            }
        }
        catch (Exception ex)
        {
            Logging.SaveLog("MenuAddServerViaClipboardClick", ex);
        }
    }

    private async void MenuExit_Click(object? sender, EventArgs e)
    {
        await AppManager.Instance.AppExitAsync(false);
        AppManager.Instance.Shutdown(true);
    }

    #endregion App Event
}
