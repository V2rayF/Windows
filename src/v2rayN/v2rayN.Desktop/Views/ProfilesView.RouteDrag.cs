using Avalonia.Animation;
using Avalonia.Controls.Primitives;
using Avalonia.Animation.Easings;
using Avalonia.Layout;
using Avalonia.VisualTree;
using v2rayN.Desktop.Common;

namespace v2rayN.Desktop.Views;

public partial class ProfilesView
{
    private sealed record RouteGesture(IPointer Pointer, Point Start, string Id, int Source);
    private RouteGesture? _gesture;
    private Border? _dragChip;
    private bool _removePreview;

    private void InitializeRouteDrag()
    {
        AddHandler(PointerPressedEvent, RoutePress, RoutingStrategies.Tunnel, true);
        AddHandler(PointerMovedEvent, RouteMove, RoutingStrategies.Tunnel, true);
        AddHandler(PointerReleasedEvent, RouteRelease, RoutingStrategies.Tunnel, true);
        PointerCaptureLost += (_, e) =>
        {
            if (_gesture?.Pointer == e.Pointer && e.Pointer.Captured != this && _dragChip != null) CancelDrag();
        };
    }

    private void RoutePress(object? sender, PointerPressedEventArgs e)
    {
        if (_applyingRoute || RouteHost is { BlReloadEnabled: false } || e.Source is not Visual v || !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        var button = v.FindAncestorOfType<Button>(includeSelf: true);
        var source = button == null ? -1 : _stops.FindIndex(stop => stop.Button == button);
        if (source >= 0)
        {
            if (_via == null && source < _pathIds.Length)
                _gesture = new(e.Pointer, e.GetPosition(this), _pathIds[source], source);
            return;
        }
        if (button != null) return;
        var card = v.GetSelfAndVisualAncestors().OfType<Border>().FirstOrDefault(c => c.Classes.Contains("routeTile"));
        var row = v.FindAncestorOfType<DataGridRow>(includeSelf: true);
        var profile = (card?.DataContext ?? row?.DataContext) as ProfileItemModel;
        if (profile is null or ServerSectionHeader || v.FindAncestorOfType<DataGridRowHeader>(includeSelf: true) != null) return;
        _gesture = new(e.Pointer, e.GetPosition(this), profile.IndexId, -1);
        if (_picked == null) return;
        e.Pointer.Capture(this);
        e.Handled = true;
    }

    private void RouteMove(object? sender, PointerEventArgs e)
    {
        if (_gesture is not { } drag || drag.Pointer != e.Pointer) return;
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) { CancelDrag(); return; }
        var point = e.GetPosition(this);
        if (_dragChip == null)
        {
            if (((Vector)(point - drag.Start)).Length < 6) return;
            e.Pointer.Capture(this);
            var label = Caption(NameOf(drag.Id), 13);
            var chip = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
            chip.Children.Add(new CountryMark { Country = CountryOf(drag.Id), Width = 21, Height = 14 });
            label.MaxWidth = 114;
            chip.Children.Add(label);
            _dragChip = new Border
            {
                Background = ShellPalette.Raised, BorderBrush = ShellPalette.Accent, BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(12), Child = chip, Padding = new Thickness(12,9),
                BoxShadow = BoxShadows.Parse("0 5 14 0 #46000000")
            };
            routeOverlay.Children.Add(_dragChip);
            Lift(_dragChip, 8);
            if (tileScroll.IsVisible && drag.Source < 0)
            {
                _dragChip.Width = Math.Clamp(tileScroll.Bounds.Width / Columns - 14, 180, 360);
                _dragChip.Height = 90;
                _dragChip.Transitions =
                [
                    new DoubleTransition { Property = WidthProperty, Duration = TimeSpan.FromMilliseconds(220), Easing = new CubicEaseOut() },
                    new DoubleTransition { Property = HeightProperty, Duration = TimeSpan.FromMilliseconds(220), Easing = new CubicEaseOut() }
                ];
                _dragChip.Width = 170;
                _dragChip.Height = 42;
            }
            if (drag.Source >= 0) _stops[drag.Source].Button.Opacity = 0.4;
        }
        e.Handled = true;
        Canvas.SetLeft(_dragChip, Math.Clamp(point.X + 12, 0, Math.Max(0, Bounds.Width - 178)));
        Canvas.SetTop(_dragChip, Math.Max(1, point.Y + 14));
        var local = e.GetPosition(routeScroll);
        var inside = new Rect(routeScroll.Bounds.Size).Contains(local);
        var remove = drag.Source >= 0 && _pathIds.Length > 1 && point.Y > routeScroll.Bounds.Height + 32
            && new Rect(Bounds.Size).Contains(point);
        if (remove != _removePreview)
        {
            _removePreview = remove;
            _dragChip.BorderBrush = remove ? ShellPalette.Error : ShellPalette.Accent;
            _dragChip.Child = Caption(remove ? L("Remove from route", "حذف از مسیر") : NameOf(drag.Id));
            _dragChip.MaxWidth = 178;
        }
        if (inside)
        {
            var step = local.X < 24 ? -12 : local.X > routeScroll.Bounds.Width - 24 ? 12 : 0;
            if (step != 0) routeScroll.Offset += new Vector(step, 0);
        }
        var target = inside ? HitRoute(e.GetPosition(routeLine).X) : _picked;
        if (target == _preview) return;
        _preview = target;
        Highlight(target);
    }

    // Prefer the centre of a node for replacement. Its edges belong to the adjacent gaps.
    private RouteTarget HitRoute(double x)
    {
        for (var i = 0; i < _stops.Count; i++)
        {
            var r = _stops[i].Button.Bounds;
            if (x < r.Left + 18) return new(i, false);
            if (x <= r.Right - 18) return new(i, true);
        }
        return new(_stops.Count, false);
    }

    private async void RouteRelease(object? sender, PointerReleasedEventArgs e)
    {
        if (_gesture is not { } drag || drag.Pointer != e.Pointer) return;
        var dragged = _dragChip != null;
        var target = dragged ? _preview : _picked;
        var remove = _removePreview && new Rect(Bounds.Size).Contains(e.GetPosition(this));
        var inside = new Rect(routeScroll.Bounds.Size).Contains(e.GetPosition(routeScroll));
        CancelDrag();
        if (!dragged && (drag.Source >= 0 || target == null)) return;
        e.Handled = true;
        if (remove) await RemoveHopAsync(drag.Source);
        else if (target is { } slot && (!dragged || inside))
            await PlaceAsync(slot, drag.Id, drag.Source);
    }

    private void CancelDrag()
    {
        var pointer = _gesture?.Pointer;
        _gesture = null;
        if (pointer?.Captured == this) pointer.Capture(null);
        if (_dragChip == null) return;
        routeOverlay.Children.Clear();
        _dragChip = null;
        _removePreview = false;
        _preview = null;
        foreach (var node in _stops) node.Button.Opacity = 1;
        Highlight(_picked);
    }

    private static void Lift(Control control, double offset)
    {
        control.RenderTransform = new TranslateTransform();
        var animation = new Animation
        {
            Duration = TimeSpan.FromMilliseconds(290), Easing = new CubicEaseOut(),
            Children =
            {
                new KeyFrame { Cue = new Cue(0), Setters = { new Setter(TranslateTransform.YProperty, offset), new Setter(OpacityProperty, 0.35) } },
                new KeyFrame { Cue = new Cue(.83), Setters = { new Setter(TranslateTransform.YProperty, -1d), new Setter(OpacityProperty, 1d) } },
                new KeyFrame { Cue = new Cue(1), Setters = { new Setter(TranslateTransform.YProperty, 0d), new Setter(OpacityProperty, 1d) } }
            }
        };
        _ = animation.RunAsync(control);
    }
}
