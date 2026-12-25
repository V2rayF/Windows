using Avalonia.Automation;
using Avalonia.Controls.Primitives;
using ServiceLib.Handler.SysProxy;
using v2rayN.Desktop.Common;

namespace v2rayN.Desktop.Views;

public partial class ConnectionModeTabs : UserControl
{
    private readonly ToggleButton[] _buttons;
    private readonly SolidColorBrush _fill = new();
    private readonly TranslateTransform _position = new();
    private readonly TabSlide _slide;
    private readonly bool _fa = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "fa";
    private DesktopMode? _mode;
    private bool _verified;
    private bool _paintedVerified;
    public event Action<DesktopMode>? Selected;
    public event Action? TestRequested;

    public ConnectionModeTabs()
    {
        InitializeComponent();
        _slide = new TabSlide(this, Paint);
        _buttons = [tun, proxy, off];
        testTun.Click += (_, _) => TestRequested?.Invoke();
        ToolTip.SetTip(testTun, _fa ? "بررسی مسیرهای TUN و تست اتصال فعلی" : "Check TUN routes and test the current connection");
        caption.Text = _fa ? "حالت" : "Mode";
        proxy.Content = proxyInk.Text = _fa ? "پروکسی" : "Proxy";
        off.Content = offInk.Text = _fa ? "خاموش" : "Off";
        indicator.Background = _fill;
        indicator.RenderTransform = _position;
        ToolTip.SetTip(tun, ResUI.TbEnableTunAs);
        ToolTip.SetTip(proxy, ResUI.menuSystemProxySet);
        ToolTip.SetTip(off, _fa ? "قطع TUN و پروکسی برنامه، بدون توقف هسته" : "Turn off TUN and the app’s system proxy. Keep the core running.");
        foreach (var button in _buttons)
        {
            AutomationProperties.SetName(button, button.Content!.ToString());
            button.Click += (_, _) => Choose(Array.IndexOf(_buttons, button));
            button.KeyDown += (_, e) =>
            {
                if (e.Key is not (Key.Left or Key.Right)) return;
                var index = (Array.IndexOf(_buttons, button) + (e.Key == Key.Left ? 2 : 1)) % 3;
                _buttons[index].Focus(NavigationMethod.Directional);
                Choose(index);
                e.Handled = true;
            };
        }
        ActualThemeVariantChanged += (_, _) => SetMode(_mode, false);
        AttachedToVisualTree += (_, _) => SetMode(_mode, false);
        SetMode(DesktopMode.Off, false);
    }

    private void Choose(int index)
    {
        var target = (DesktopMode)index;
        _verified = false;
        SetMode(target, true);
        Selected?.Invoke(target);
    }

    public void ShowConnection(DesktopConnection connection, bool animate = true)
    {
        var activeTun = connection is { Mode: DesktopMode.Tun, Pending: false };
        _verified = activeTun && connection.TunTest == TunTestState.Passed;
        testTun.IsVisible = activeTun;
        caption.IsVisible = !activeTun;
        testTun.IsEnabled = connection.TunTest != TunTestState.Testing;
        testTun.Content = _fa ? "تست اتصال" : "Test";
        var status = connection.TunTest switch
        {
            TunTestState.Testing => _fa ? "در حال تست" : "Testing…",
            TunTestState.Passed => _fa ? "تست موفق" : "Test passed",
            TunTestState.Failed => _fa ? "تأیید نشد" : "Unconfirmed",
            _ => _fa ? "تست نشده" : "Not tested"
        };
        AutomationProperties.SetName(testTun, (_fa ? "تست اتصال TUN، " : "Test TUN, ") + status);
        detail.Text = connection.Pending ? "" : connection.Proxy switch
        {
            WindowsProxyState.Other => _fa ? "پروکسی دیگر" : "Other proxy",
            WindowsProxyState.AutoDetect => _fa ? "تشخیص خودکار" : "Auto-detect",
            WindowsProxyState.Unknown => _fa ? "نامشخص" : "Unknown",
            WindowsProxyState.Pac => "PAC",
            _ => activeTun ? status : ""
        };
        detail.Foreground = activeTun && connection.TunTest != TunTestState.Failed ? ShellPalette.Secondary : ShellPalette.Warning;
        detail.IsVisible = detail.Text.Length != 0;
        SetMode(connection.Mode, animate);
    }

    private void SetMode(DesktopMode? mode, bool animate)
    {
        for (var i = 0; i < _buttons.Length; i++) _buttons[i].IsChecked = mode == (DesktopMode)i;
        if (animate && mode == _mode && _verified == _paintedVerified) return;
        _paintedVerified = _verified;
        animate &= _mode != null && mode != _mode;
        _mode = mode;
        indicator.IsVisible = ink.IsVisible = mode.HasValue;
        if (!mode.HasValue) return;
        var dark = ShellPalette.IsDark(ActualThemeVariant);
        var color = mode switch
        {
            DesktopMode.Tun when _verified => dark ? "#14784B" : "#137747",
            DesktopMode.Proxy => dark ? "#0567D2" : "#0063CF",
            _ => dark ? "#686E7D" : "#5C6170"
        };
        _slide.MoveTo(new Rect(1 + (int)mode.Value * 62, 3, 60, 26), Color.Parse(color), animate);
    }

    private void Paint(Rect rect, Color color)
    {
        _fill.Color = color;
        _position.X = rect.X;
        indicator.Width = rect.Width;
        // The compositor retains the platform clip when only Geometry.Rect changes.
        // Assign a new clip so the white labels travel with the indicator on screen.
        ink.Clip = new RectangleGeometry(rect, 8, 8);
    }
}
