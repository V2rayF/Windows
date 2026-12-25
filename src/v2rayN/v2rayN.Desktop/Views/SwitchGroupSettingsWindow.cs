using Avalonia.Layout;
using v2rayN.Desktop.Common;

namespace v2rayN.Desktop.Views;

public sealed class SwitchGroupSettingsWindow : Window
{
    private readonly Config _config = AppManager.Instance.Config;
    private static string Label(string en, string fa) => CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "fa" ? fa : en;

    public SwitchGroupSettingsWindow()
    {
        Title = Label("Auto-switch settings", "تنظیمات سوییچ خودکار");
        Width = 460;
        SizeToContent = SizeToContent.Height;
        CanResize = false;
        ShowInTaskbar = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        var options = (_config.SwitchGroupOptions ?? new()).Normalized();
        var panel = new StackPanel { Spacing = 12, Margin = new Thickness(20) };
        var health = AddNumber(panel, Label("Health check (seconds)", "فاصلهٔ بررسی سلامت (ثانیه)"), options.HealthIntervalSeconds, 5, 600);
        var compare = new CheckBox { Content = Label("Switch for a sustained download speed gain", "سوییچ در صورت بهبود پایدار سرعت دانلود"),
            IsChecked = options.CompareDownloadSpeed };
        panel.Children.Add(compare);
        var speedPanel = new StackPanel { Spacing = 12, IsEnabled = options.CompareDownloadSpeed };
        panel.Children.Add(speedPanel);
        compare.IsCheckedChanged += (_, _) => speedPanel.IsEnabled = compare.IsChecked == true;
        var speed = AddNumber(speedPanel, Label("Download test (minutes)", "فاصلهٔ تست دانلود (دقیقه)"), options.SpeedIntervalMinutes, 1, 120);
        var gain = AddNumber(speedPanel, Label("Minimum gain (%)", "حداقل افزایش سرعت (درصد)"), options.MinimumGainPercent, 10, 500);
        var stay = AddNumber(speedPanel, Label("Minimum stay for speed switches (minutes)", "حداقل ماندن برای بهبود سرعت (دقیقه)"),
            options.MinimumStayMinutes, 1, 60);
        panel.Children.Add(new TextBlock { TextWrapping = TextWrapping.Wrap,
            Text = Label("Applies to all groups. A speed check downloads up to 4 MiB per tested member.",
                "این تنظیمات برای همهٔ گروه‌هاست. هر تست سرعت حداکثر ۴ مِبی‌بایت به‌ازای هر عضو دانلود می‌کند.") });
        var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right };
        var cancel = new Button { Content = ResUI.TbCancel, IsCancel = true };
        cancel.Click += (_, _) => Close();
        var save = new Button { Content = Label("Save", "ذخیره"), IsDefault = true };
        save.Click += async (_, _) =>
        {
            if (health.Value == null || speed.Value == null || gain.Value == null || stay.Value == null) return;
            save.IsEnabled = false;
            var prior = _config.SwitchGroupOptions;
            _config.SwitchGroupOptions = new() { HealthIntervalSeconds = (int)health.Value, CompareDownloadSpeed = compare.IsChecked == true,
                SpeedIntervalMinutes = (int)speed.Value, MinimumGainPercent = (int)gain.Value, MinimumStayMinutes = (int)stay.Value };
            if (await ConfigHandler.SaveConfig(_config) == 0) Close();
            else
            {
                _config.SwitchGroupOptions = prior;
                save.IsEnabled = true;
                NoticeManager.Instance.Enqueue(Label("Could not save settings.", "ذخیرهٔ تنظیمات انجام نشد."));
            }
        };
        actions.Children.Add(cancel);
        actions.Children.Add(save);
        panel.Children.Add(actions);
        Content = panel;
    }

    private static NumericUpDown AddNumber(StackPanel panel, string label, int value, int min, int max)
    {
        var number = new NumericUpDown { Minimum = min, Maximum = max, Value = value, Increment = 1, FormatString = "0",
            Width = 95, HorizontalAlignment = HorizontalAlignment.Right };
        Avalonia.Automation.AutomationProperties.SetName(number, label);
        var row = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 10 };
        row.Children.Add(new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap });
        Grid.SetColumn(number, 1);
        row.Children.Add(number);
        panel.Children.Add(row);
        return number;
    }
}
