using v2rayN.Desktop.Common;
using v2rayN.Desktop.Manager;

namespace v2rayN.Desktop;

internal class Program
{
    public static EventWaitHandle ProgramStarted;
    internal static DesktopRestart? Restart { get; private set; }
    internal static string? StartupNotice { get; private set; }

    // Initialization code. Don't use any Avalonia, third-party APIs or any
    // SynchronizationContext-reliant code before AppMain is called: things aren't initialized
    // yet and stuff might break.
    [STAThread]
    public static void Main(string[] args)
    {
        if (OnStartup(args) == false)
        {
            Environment.Exit(0);
            return;
        }

        BuildAvaloniaApp()
            .StartWithClassicDesktopLifetime(args);
    }

    private static bool OnStartup(string[]? Args)
    {
        if (Utils.IsWindows())
        {
            var exePathKey = Utils.GetMd5(Utils.GetExePath());
            var args = Args ?? [];
            const string restartArgument = WindowsAdminRestart.Argument;
            var handoff = args.FirstOrDefault(t => t.StartsWith(restartArgument, StringComparison.Ordinal));
            bool bCreatedNew;
            try { ProgramStarted = new EventWaitHandle(false, EventResetMode.AutoReset, exePathKey, out bCreatedNew); }
            catch (UnauthorizedAccessException) { return false; }
            if (handoff != null)
            {
                try
                {
                    if (bCreatedNew || (Restart = WindowsAdminRestart.Receive(handoff)) == null) return false;
                    if (Restart.LocalData) Environment.SetEnvironmentVariable(Global.LocalAppData, "1");
                }
                catch (Exception) { return false; } // The original instance reports an unsuccessful handoff.
            }
            else if (!bCreatedNew && !args.Contains(Global.RebootAs))
            {
                ProgramStarted.Set();
                return false;
            }
        }
        else
        {
            _ = new Mutex(true, "v2rayN", out var bOnlyOneInstance);
            if (!bOnlyOneInstance)
            {
                return false;
            }
        }

        if (!AppManager.Instance.InitApp())
        {
            return false;
        }

        if (OperatingSystem.IsWindows())
        {
            var config = AppManager.Instance.Config;
            var elevated = Utils.IsAdministrator();
            if (!elevated && config.GuiItem.StartAsAdministrator && Restart == null)
            {
                var request = new DesktopRestart(false, false, Environment.GetEnvironmentVariable(Global.LocalAppData) == "1", null, null);
                try
                {
                    if (WindowsAdminRestart.LaunchAsync(request, () => false).GetAwaiter().GetResult()) return false;
                }
                catch (Exception e)
                {
                    Logging.SaveLog(nameof(OnStartup), e);
                    StartupNotice = ShellStrings.RestartFailed;
                }
            }
            var service = WindowsNetworkService.Initialize();
            if (!service && config.GuiItem.KillSwitch)
                StartupNotice = ShellStrings.ServiceUnavailable;
            else if (!service && WindowsAdminRestart.UseProxyOnStartup(config, elevated, Restart?.EnableTun == true))
                StartupNotice = ShellStrings.StartedInProxy;
            if (service && Restart?.EnableTun == true) config.TunModeItem.EnableTun = true;
        }

        AppManager.Instance.WindowDialog = new WindowDialog();
        return true;
    }

    // Avalonia configuration, don't remove; also used by visual designer.
    public static AppBuilder BuildAvaloniaApp()
    {
        var builder = AppBuilder.Configure<App>()
           .UsePlatformDetect()
           //.WithInterFont()
           .WithFontByDefault()
#if DEBUG
           .WithDeveloperTools()
#endif
           .LogToTrace()
           .UseReactiveUI(_ => { });

        if (OperatingSystem.IsMacOS())
        {
            var showInDock = Design.IsDesignMode || AppManager.Instance.Config.UiItem.MacOSShowInDock;
            builder = builder.With(new MacOSPlatformOptions { ShowInDock = showInDock });
        }

        return builder;
    }
}
