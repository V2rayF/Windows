using Avalonia.Animation;
using Avalonia.Animation.Easings;
using v2rayN.Desktop.Common;

namespace v2rayN.Desktop.Views;

/// <summary>The connector keeps a fixed hit area. Only the small mark reacts to proximity.</summary>
internal sealed class RoutePlus : Control
{
    private static readonly StyledProperty<double> ScaleProperty =
        AvaloniaProperty.Register<RoutePlus, double>("MarkScale", .88);
    private static readonly IPen Stroke = new Pen(ShellPalette.Accent, 1.6, lineCap: PenLineCap.Round);
    private static readonly IPen Ring = new Pen(ShellPalette.Stroke, 1);
    private bool _keyboard;
    private double _proximity;
    private bool _pressed;

    static RoutePlus() => AffectsRender<RoutePlus>(ScaleProperty);

    public RoutePlus(Button button)
    {
        Width = Height = 32;
        ActualThemeVariantChanged += (_, _) => InvalidateVisual();
        IsHitTestVisible = false;
        Opacity = 0;
        Transitions =
        [
            new DoubleTransition { Property = OpacityProperty, Duration = TimeSpan.FromMilliseconds(120), Easing = new CubicEaseOut() },
            new DoubleTransition { Property = ScaleProperty, Duration = TimeSpan.FromMilliseconds(110), Easing = new CubicEaseOut() }
        ];

        void Track(object? sender, PointerEventArgs e)
        {
            var p = e.GetPosition(button);
            var offset = (Vector)(p - new Rect(button.Bounds.Size).Center);
            var distance = Math.Clamp((offset.Length - 9) / 25, 0, 1);
            _proximity = new Rect(button.Bounds.Size).Contains(p) ? 1 - .68 * distance * distance : 0;
            Refresh();
        }

        button.PointerEntered += Track;
        button.PointerMoved += Track;
        button.PointerExited += (_, _) => { _proximity = 0; Refresh(); };
        button.GotFocus += (_, e) =>
        {
            _keyboard = e.NavigationMethod is NavigationMethod.Tab or NavigationMethod.Directional;
            Refresh();
        };
        button.LostFocus += (_, _) => { _keyboard = false; Refresh(); };
        button.AddHandler(PointerPressedEvent, (_, _) => { _keyboard = false; Refresh(); }, RoutingStrategies.Tunnel);
        button.PropertyChanged += (_, e) =>
        {
            if (e.Property != Button.IsPressedProperty) return;
            _pressed = button.IsPressed;
            Refresh();
        };
    }

    private void Refresh()
    {
        var intensity = _keyboard || _pressed ? 1 : _proximity;
        Opacity = intensity;
        SetValue(ScaleProperty, _pressed ? .91 : .88 + .12 * intensity);
        InvalidateVisual();
    }

    public override void Render(DrawingContext context)
    {
        var c = new Rect(Bounds.Size).Center;
        var scale = GetValue(ScaleProperty);
        var r = 12 * scale;
        var arm = 5.3 * scale;
        context.DrawEllipse(ShellPalette.Toolbar, null, c, r + 3, r + 3);
        context.DrawEllipse(_pressed ? ShellPalette.SelectedHover : ShellPalette.Selected, Ring, c, r - .5, r - .5);
        if (_keyboard) context.DrawEllipse(null, Stroke, c, 15, 15);
        context.DrawLine(Stroke, new Point(c.X - arm, c.Y), new Point(c.X + arm, c.Y));
        context.DrawLine(Stroke, new Point(c.X, c.Y - arm), new Point(c.X, c.Y + arm));
    }
}
