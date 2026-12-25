using System.Runtime.InteropServices;
using Avalonia.Automation;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using ServiceLib.Handler.SysProxy;
using v2rayN.Desktop.Common;
using v2rayN.Desktop.ViewModels;
using static v2rayN.Desktop.Common.QuickSwitchCountry;
using static v2rayN.Desktop.ViewModels.QuickSwitchViewModel;

namespace v2rayN.Desktop.Views;

public sealed record QuickSwitchRow(string Id, string Country, string Name, string Value, bool Current, bool Best)
{
    public string Hint => $"{Name} · {QuickSwitchCountry.Name(Country)} · {Value}";
    public string Badge => Text("Best", "برتر");
}

public sealed record CountryOption(string Code, string Name, bool Selected, bool Available, bool Pinned, bool PinEnabled)
{
    public bool CanShowPin => Code != Unknown;
    public string Hint => Available ? $"{Name} · {Label(Code)}" : Name + Text(" · No servers", " · بدون سرور");
    public string PinHint => (Pinned ? Text("Unpin ", "برداشتن سنجاق ") : Text("Pin ", "سنجاق کردن ")) + Name;
    public IBrush PinInk => Pinned ? Brushes.White : ShellPalette.Label;
    public IBrush PinBackground => Pinned ? ShellPalette.Action : Brushes.Transparent;
}

public partial class QuickSwitchWindow : Window
{
    private readonly QuickSwitchViewModel _model;
    private readonly Action _open;
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(600) };
    private string _segmentsKey = "";
    private string _countryListKey = "";
    private bool _pinned;
    private bool _small;
    private bool _menuOpen;
    private const int FullHeight = 332, BarHeight = 76;

    [DllImport("user32.dll")]
    private static extern bool GetCursorPos(out PointNative point);

    [StructLayout(LayoutKind.Sequential)]
    private struct PointNative { public int X, Y; }

    public QuickSwitchWindow() : this((Application.Current?.ApplicationLifetime as IClassicDesktopStyleApplicationLifetime)
        ?.MainWindow as MainWindow ?? throw new InvalidOperationException("The desktop shell is not initialized.")) { }

    private QuickSwitchWindow(MainWindow main) : this(new QuickSwitchViewModel(new QuickSwitchHost(main.ViewModel!)),
        () => main.ShowHideWindow(true)) { }

    public QuickSwitchWindow(QuickSwitchViewModel model, Action open)
    {
        InitializeComponent();
        Title = AppBranding.Name;
        _model = model;
        _open = open;
        _model.Changed += RenderPanel;
        _timer.Tick += (_, _) => _model.Poll();
        Closed += (_, _) =>
        {
            _timer.Stop();
            _model.Changed -= RenderPanel;
            _model.Cancel();
        };
        Deactivated += (_, _) => Dispatcher.UIThread.Post(() =>
        {
            if (IsVisible && !IsActive && !_menuOpen) Dismiss();
        });
        KeyDown += (_, e) =>
        {
            if (e.Key != Key.Escape || _menuOpen) return;
            if (_model.Measuring) _model.Cancel();
            else Dismiss();
            e.Handled = true;
        };
        proxyTitle.Text = Text("System proxy", "پروکسی سیستم");
        Describe(openMain, Text("Open ", "باز کردن ") + AppBranding.Name);
        Describe(expand, Text("Show servers", "نمایش سرورها"));
        Describe(unpin, Text("Unpin", "برداشتن سنجاق"));
        more.Flyout!.Opened += (_, _) => _menuOpen = true;
        more.Flyout.Closed += (_, _) => _menuOpen = false;
        Describe(drag, Text("Drag to move", "برای جابه‌جایی بکشید"));
        Describe(proxy, proxyTitle.Text);
        Describe(miniProxy, proxyTitle.Text);
        Describe(metric, Text("Sort by latency or test download", "مرتب‌سازی بر اساس تأخیر یا تست دانلود"));
        RenderPanel();
    }

    private static void Describe(Control target, string text)
    {
        ToolTip.SetTip(target, text);
        AutomationProperties.SetName(target, text);
    }

    public void ShowFromTray()
    {
        if (IsVisible)
        {
            if (_small) SetSmall(false);
            else if (IsActive) { Dismiss(); return; }
            Activate();
            return;
        }
        var anchor = GetCursorPos(out var cursor) ? new PixelPoint(cursor.X, cursor.Y) : Position;
        var screen = Screens.ScreenFromPoint(anchor) ?? Screens.Primary;
        if (screen != null)
        {
            var area = screen.WorkingArea;
            var w = (int)Math.Ceiling(Width * screen.Scaling);
            var h = (int)Math.Ceiling(Height * screen.Scaling);
            Position = Clamp(area, anchor.X - w / 2, anchor.Y - h, w, h);
        }
        Show();
        Activate();
        _timer.Start();
        _ = _model.LoadAsync();
    }

    public static PixelPoint Clamp(PixelRect area, int x, int y, int width, int height) =>
        new(Math.Clamp(x, area.X, Math.Max(area.X, area.Right - width)),
            Math.Clamp(y, area.Y, Math.Max(area.Y, area.Bottom - height)));

    private void Dismiss()
    {
        if (_pinned) { SetSmall(true); return; }
        _timer.Stop();
        Hide();
    }

    private void SetSmall(bool small)
    {
        var screen = Screens.ScreenFromWindow(this);
        var position = Position;
        var before = Height;
        _small = small;
        mini.IsVisible = small;
        panel.IsVisible = !small;
        Height = small ? BarHeight : FullHeight;
        if (screen != null)
        {
            var scale = screen.Scaling;
            Position = Clamp(screen.WorkingArea, position.X, position.Y + (int)Math.Round((before - Height) * scale),
                (int)Math.Ceiling(Width * scale), (int)Math.Ceiling(Height * scale));
        }
        Describe(pin, _pinned ? Text("Unpin", "برداشتن سنجاق") : Text("Pin floating bar", "نوار شناور"));
        pin.Background = _pinned ? ShellPalette.Action : ShellPalette.Fill;
        pin.Foreground = _pinned ? Brushes.White : ShellPalette.Label;
        if (!small) _ = _model.LoadAsync();
    }

    private void PinClick(object? sender, RoutedEventArgs e)
    {
        _pinned = !_pinned;
        SetSmall(_pinned);
    }

    private void UnpinClick(object? sender, RoutedEventArgs e)
    {
        _pinned = false;
        SetSmall(false);
    }

    private void ExpandClick(object? sender, RoutedEventArgs e) => SetSmall(false);
    private void DragPressed(object? sender, PointerPressedEventArgs e)
    {
        if (e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) BeginMoveDrag(e);
    }

    private void OpenClick(object? sender, RoutedEventArgs e)
    {
        Dismiss();
        _open();
    }

    private async void TestClick(object? sender, RoutedEventArgs e)
    {
        if (_model.Measuring) _model.Cancel();
        else await _model.TestAsync();
    }

    private async void ServerClick(object? sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string id }) await _model.SwitchAsync(id);
    }

    private static MenuItem Option(string name, Action action, bool enabled = true)
    {
        var item = new MenuItem { Header = name, IsEnabled = enabled };
        item.Click += (_, _) => action();
        return item;
    }

    private void Menu(Control anchor, IEnumerable<MenuItem> items)
    {
        var menu = new MenuFlyout();
        foreach (var item in items) menu.Items.Add(item);
        menu.Closed += (_, _) => _menuOpen = false;
        _menuOpen = true;
        menu.ShowAt(anchor);
    }

    private void ProxyClick(object? sender, RoutedEventArgs e)
    {
        _model.Poll();
        var mode = _model.Route.Proxy;
        if (_model.Route.Connection is { } current)
        {
            if (!current.Pending && current.Proxy != WindowsProxyState.Unknown)
                _model.SetProxy(current.Mode == DesktopMode.Proxy ? ESysProxyType.ForcedClear : ESysProxyType.ForcedChange);
            RenderPanel();
            return;
        }
        if (mode is ESysProxyType.Pac or ESysProxyType.Unchanged)
        {
            RenderPanel();
            Menu((Control)sender!, [
                Option(ResUI.menuSystemProxySet, () => _model.SetProxy(ESysProxyType.ForcedChange)),
                Option(ResUI.menuSystemProxyClear, () => _model.SetProxy(ESysProxyType.ForcedClear))]);
            return;
        }
        _model.SetProxy(mode == ESysProxyType.ForcedChange ? ESysProxyType.ForcedClear : ESysProxyType.ForcedChange);
        RenderPanel();
    }

    private void MetricClick(object? sender, RoutedEventArgs e) => Menu(metric, [
        Option(Text("Lowest latency", "کمترین تأخیر"), _model.ShowLatency),
        Option(_model.CanDownload ? Text("Test download · top 3", "تست دانلود · ۳ مورد اول") :
            Text("Download · test latency first", "دانلود · اول تأخیر را تست کنید"),
            () => _ = _model.TestAsync(true), _model.CanDownload)]);

    private static string CountryName(string code) => code switch
    {
        All => Text("All", "همه"),
        Unknown => Text("Unknown", "نامشخص"),
        _ => QuickSwitchCountry.Name(code)
    };

    private async void CountryClick(object? sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string code }) return;
        more.Flyout?.Hide();
        await _model.SelectAsync(code);
    }

    private void CountryPinClick(object? sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string code }) _model.TogglePin(code);
    }

    private void RefreshCountryList()
    {
        var m = _model;
        var key = string.Join(",", m.Countries) + ":" + string.Join(",", m.Pins) + ":" + m.Country + ":" + m.PinError;
        if (_countryListKey == key) return;
        _countryListKey = key;
        pinCount.Text = $"{m.Pins.Count} / {ShortcutLimit}";
        pinHint.Text = m.PinError ?? (m.Pins.Count == ShortcutLimit
            ? Text("Unpin one to add another", "برای تغییر، یک سنجاق را بردارید")
            : Text("Pin up to three countries", "تا سه کشور را سنجاق کنید"));
        // Keep the list in place when pinning several countries in succession.
        countryList.ItemsSource = m.Countries.Union(m.Pins).OrderBy(CountryName)
            .Select(code => new CountryOption(code, CountryName(code), code == m.Country,
                m.Countries.Contains(code), m.Pins.Contains(code), m.CanPin(code))).ToArray();
    }

    private void RefreshCountries()
    {
        RefreshCountryList();
        var visible = segments.Children.OfType<Button>().Select(b => b.Tag).OfType<string>();
        var codes = _model.Shortcuts(visible).Prepend(All).ToArray();
        var key = string.Join(",", codes) + ":" + _model.Country;
        if (_segmentsKey == key) return;
        _segmentsKey = key;
        var outside = !codes.Contains(_model.Country);
        countryArrow.IsVisible = !outside;
        outsideCode.IsVisible = outside;
        outsideCode.Text = outside ? Label(_model.Country) : "";
        Describe(more, outside ? CountryName(_model.Country) + Text(" · All countries", " · همه کشورها")
            : Text("All countries", "همه کشورها"));
        segments.Children.Clear();
        foreach (var code in codes)
        {
            var b = new Button { Classes = { "segment" }, Tag = code, HorizontalAlignment = HorizontalAlignment.Stretch,
                VerticalAlignment = VerticalAlignment.Stretch, Content = code == All ? CountryName(code) : Label(code) };
            if (code != All)
            {
                var mark = new CountryMark { Country = code, Width = 18, Height = 12 };
                if (mark.Child is not TextBlock) b.Content = mark;
            }
            b.Classes.Set("selected", code == _model.Country);
            Describe(b, CountryName(code));
            b.Click += async (_, _) => await _model.SelectAsync(code);
            segments.Children.Add(b);
        }
    }

    private void RenderPanel()
    {
        var m = _model;
        var route = m.Route;
        var good = m.ActiveDelay > 0;
        var state = m.Checking ? Text("Checking…", "در حال بررسی…")
            : !route.Ready ? ShellStrings.Starting
            : !route.Running ? ShellStrings.CoreStopped
            : good ? Text("Reachable", "در دسترس\u200e") + $" · {m.ActiveDelay} ms"
            : m.ActiveDelay.HasValue ? Text("No response", "بدون پاسخ") : ShellStrings.CoreRunning;
        activeName.Text = miniName.Text = string.IsNullOrWhiteSpace(route.Name) ? AppBranding.Name : route.Name;
        ToolTip.SetTip(activeName, activeName.Text);
        ToolTip.SetTip(expand, $"{activeName.Text} · {state}");
        activeFlag.Country = m.ActiveCountry;
        activeStatus.Text = state;
        miniDelay.Text = good ? $"{m.ActiveDelay} ms" : m.Checking ? "…" :
            m.ActiveDelay.HasValue ? Text("Failed", "ناموفق") : route.Running ? "—" : ShellStrings.Off;
        dot.Fill = activeStatus.Foreground = miniDelay.Foreground = good ? ShellPalette.Success : m.ActiveDelay.HasValue ? ShellPalette.Error : ShellPalette.Secondary;
        testLabel.Text = m.Measuring ? ShellStrings.Stop : Text("Test", "تست");
        Describe(test, m.Measuring ? ShellStrings.Stop : ShellStrings.TestLatency);
        test.IsEnabled = m.Measuring || !m.Locked && (m.HasServers || route.Running);
        RefreshCountries();
        segments.IsEnabled = !m.Locked;
        more.IsEnabled = (m.HasServers || m.Pins.Count > 0) && !m.Locked;
        summary.Text = m.Summary;
        ToolTip.SetTip(summary, m.Summary);
        metricLabel.Text = m.Download ? Text("Download ↓", "دانلود ↓") : ShellStrings.Latency + " ↑";
        metric.IsEnabled = !m.Locked;
        results.IsEnabled = !m.Locked && route.Ready;
        var top = m.Top;
        var rows = top.Select((p, i) => new QuickSwitchRow(p.Id, p.Country, p.Name,
            m.Download && p.Speed > 0 ? $"{p.Speed:0.#} MB/s" : p.Delay > 0 ? $"{p.Delay} ms" : m.Measuring ? "…" : "—",
            p.Id == route.Id, i == 0 && m.Fresh && !m.Measuring)).ToArray();
        if (results.ItemsSource is not QuickSwitchRow[] old || !old.SequenceEqual(rows)) results.ItemsSource = rows;
        empty.IsVisible = top.Count == 0;
        empty.Text = m.Measuring ? Text("Testing…", "در حال تست…") :
            !m.HasServers ? ShellStrings.NoServers : Text("No response · try again", "بدون پاسخ · دوباره تست کنید");
        proxy.IsChecked = miniProxy.IsChecked = route.Connection is { } connection
            ? connection.Mode == DesktopMode.Proxy : route.Proxy == ESysProxyType.ForcedChange;
        proxy.IsEnabled = miniProxy.IsEnabled = route.Connection is not { Pending: true } and not { Proxy: WindowsProxyState.Unknown };
        proxyState.Text = route.Proxy switch
        {
            ESysProxyType.Pac => "PAC",
            ESysProxyType.Unchanged => ShellStrings.Unchanged,
            ESysProxyType.ForcedChange => ShellStrings.On,
            _ => ShellStrings.Off
        };
        miniProxyState.Text = route.Proxy is ESysProxyType.Unchanged or ESysProxyType.Pac ? proxyState.Text : Text("Proxy", "پروکسی");
        if (route.Connection is { } live)
        {
            var hint = live switch
            {
                { Pending: true } => "…",
                { Proxy: WindowsProxyState.Unknown } => Text("Unknown", "نامشخص"),
                { Mode: DesktopMode.Tun } => "TUN",
                { Proxy: WindowsProxyState.Other } => Text("Other proxy", "پروکسی دیگر"),
                { Proxy: WindowsProxyState.AutoDetect } => Text("Auto-detect", "تشخیص خودکار"),
                _ => null
            };
            if (hint != null) proxyState.Text = miniProxyState.Text = hint;
        }
    }
}
