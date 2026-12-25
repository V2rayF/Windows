using Semi.Avalonia;

namespace v2rayN.Desktop.ViewModels;

public partial class ThemeSettingViewModel : MyReactiveObject
{
    [Reactive] public partial string CurrentTheme { get; set; }

    [Reactive] public partial int CurrentFontSize { get; set; }

    private static int DefaultFontSize => OperatingSystem.IsWindows() ? 13 : 12;
    internal int EffectiveFontSize => CurrentFontSize >= Global.MinFontSize ? CurrentFontSize : DefaultFontSize;

    [Reactive] public partial string CurrentLanguage { get; set; }

    public ThemeSettingViewModel()
    {
        _config = AppManager.Instance.Config;

        BindingUI();
        RestoreUI();
    }

    private void RestoreUI()
    {
        ModifyTheme();
        ModifyFontFamily();
        ModifyFontSize();
    }

    private void BindingUI()
    {
        CurrentTheme = _config.UiItem.CurrentTheme;
        CurrentFontSize = _config.UiItem.CurrentFontSize;
        CurrentLanguage = _config.UiItem.CurrentLanguage;

        // Set Default Value
        ModifyFontSizeEx(DefaultFontSize);

        this.WhenAnyValue(x => x.CurrentTheme)
            .Where(y => y.IsNotEmpty())
            .SubscribeAsync(async _ =>
            {
                if (_config.UiItem.CurrentTheme != CurrentTheme)
                {
                    _config.UiItem.CurrentTheme = CurrentTheme;
                    ModifyTheme();
                    await ConfigHandler.SaveConfig(_config);
                }
            });

        this.WhenAnyValue(x => x.CurrentFontSize)
            .Where(y => y > 0)
            .SubscribeAsync(async _ =>
            {
                if (_config.UiItem.CurrentFontSize != CurrentFontSize && CurrentFontSize >= Global.MinFontSize)
                {
                    _config.UiItem.CurrentFontSize = CurrentFontSize;
                    ModifyFontSize();
                    await ConfigHandler.SaveConfig(_config);
                }
            });

        this.WhenAnyValue(x => x.CurrentLanguage)
            .Where(y => !y.IsNullOrEmpty())
            .SubscribeAsync(async _ =>
            {
                if (CurrentLanguage.IsNotEmpty() && _config.UiItem.CurrentLanguage != CurrentLanguage)
                {
                    _config.UiItem.CurrentLanguage = CurrentLanguage;
                    Thread.CurrentThread.CurrentUICulture = new(CurrentLanguage);
                    await ConfigHandler.SaveConfig(_config);
                    NoticeManager.Instance.Enqueue(ResUI.NeedRebootTips);
                }
            });
    }

    private void ModifyTheme()
    {
        var app = Application.Current;
        if (app is null)
        {
            return;
        }
        app.RequestedThemeVariant = CurrentTheme switch
        {
            nameof(ETheme.Dark) => ThemeVariant.Dark,
            nameof(ETheme.Light) => ThemeVariant.Light,
            nameof(ETheme.Aquatic) => SemiTheme.Aquatic,
            nameof(ETheme.Desert) => SemiTheme.Desert,
            nameof(ETheme.Dusk) => SemiTheme.Dusk,
            nameof(ETheme.NightSky) => SemiTheme.NightSky,
            _ => ThemeVariant.Default,
        };
    }

    private void ModifyFontSize()
    {
        double size = EffectiveFontSize;
        Application.Current!.Resources["AppFontSize"] = size;
        Application.Current.Resources["ShellHeadingFontSize"] = size + 4;
        Application.Current.Resources["ShellRowFontSize"] = size + 2;
        Application.Current.Resources["ShellMenuCaptionSize"] = size - 1;
        Application.Current.Resources["ShellMenuShortcutSize"] = size * 0.96;
        // The grid adds a one-unit horizontal rule below each row.
        Application.Current.Resources["ShellRowHeight"] = Math.Max(32, size + 16) - 1;
        Application.Current.Resources["ShellColumnHeaderHeight"] = Math.Max(28, size + 12);
        ModifyFontSizeEx(size);
    }

    private void ModifyFontSizeEx(double size)
    {
        //DataGrid
        var rowHeight = 20 + (size / 2);
        Application.Current!.Resources["DataGridRowHeight"] = rowHeight;
    }

    private void ModifyFontFamily()
    {
        var currentFontFamily = _config.UiItem.CurrentFontFamily;
        if (currentFontFamily.IsNullOrEmpty())
        {
            if (!OperatingSystem.IsWindows())
            {
                return;
            }
            currentFontFamily = "Segoe UI";
        }

        try
        {
            Application.Current!.Resources["AppFontFamily"] = new FontFamily(currentFontFamily);
        }
        catch (Exception ex)
        {
            Logging.SaveLog("ModifyFontFamily", ex);
        }
    }
}
