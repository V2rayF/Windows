#if V2RAYF_BETA
using v2rayN.Desktop.Common;

namespace v2rayN.Desktop.Views;

public partial class MainWindow
{
    private void InitializeBetaSetup()
    {
        Title = AppBranding.Version;
        var fa = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "fa";
        string Text(string en, string persian) => fa ? persian : en;
        menuCheckUpdate.Header = Text("Check core and routing updates", "بررسی به‌روزرسانی هسته‌ها و مسیریابی");
        var install = new MenuItem { Header = Text("Set up connection cores…", "راه‌اندازی هسته‌های اتصال…") };
        menuHelp.Items.Insert(0, install);
        install.Click += async (_, _) => await Setup();
        if (BetaCores.NeedsFirstInstall(Utils.StartupPath(), AppContext.BaseDirectory) &&
            !File.Exists(Utils.GetPath("guiTemps/core-setup-offered")))
            Opened += OfferOnFirstOpen;

        async void OfferOnFirstOpen(object? sender, EventArgs e)
        {
            Opened -= OfferOnFirstOpen;
            await Setup();
        }

        async Task Setup()
        {
            if (!install.IsEnabled) return;
            install.IsEnabled = false;
            try
            {
                var root = Utils.StartupPath();
                if (BetaCores.Ready(root))
                {
                    ShowFooterNotification(Text("Cores installed. Use Check core and routing updates.", "هسته‌ها نصب شده‌اند. از بررسی به‌روزرسانی استفاده کنید."));
                    return;
                }
                var local = Path.Combine(AppContext.BaseDirectory, BetaCores.FileName);
                var offline = File.Exists(local);
                var question = offline
                    ? Text($"Install connection cores from {BetaCores.FileName} beside the app?", $"هسته‌های اتصال از فایل {BetaCores.FileName} کنار برنامه نصب شوند؟")
                    : Text("Download and install Xray, sing-box, mihomo and routing data from 2dust/v2rayN-core-bin on GitHub (82 MB)?",
                        "هسته‌های Xray و sing-box و mihomo و فایل‌های مسیریابی از مخزن 2dust/v2rayN-core-bin در GitHub دانلود و نصب شوند؟ (۸۲ مگابایت)");
                var choice = await new MessageBoxDialog(Title!, question + "\n\n" +
                    Text("V2rayF checks the file before installation. You can also do this later from Help → Set up connection cores.",
                        "فایل پیش از نصب بررسی می‌شود. از منوی راهنما هم می‌توانید بعداً هسته‌ها را نصب کنید.")).ShowDialog<ButtonResult>(this);
                if (choice != ButtonResult.Yes)
                {
                    File.WriteAllText(Utils.GetTempPath("core-setup-offered"), "");
                    return;
                }
                ShowFooterNotification(Text("Preparing connection cores…", "در حال آماده‌سازی هسته‌های اتصال…"));
                await Task.Run(() => BetaCores.InstallAsync(root, offline ? local : null));
                ShowFooterNotification(Text("Cores ready. Import your subscription or add a server.", "هسته‌ها آماده‌اند. اشتراک یا سرور خود را اضافه کنید."));
            }
            catch (Exception ex)
            {
                Logging.SaveLog("Beta core setup", ex);
                ShowFooterNotification(Text("Setup failed. Check the ZIP and use Help to retry. ", "نصب انجام نشد. فایل را بررسی و از راهنما دوباره تلاش کنید. ") + ex.Message);
            }
            finally { install.IsEnabled = true; }
        }
    }
}
#endif
