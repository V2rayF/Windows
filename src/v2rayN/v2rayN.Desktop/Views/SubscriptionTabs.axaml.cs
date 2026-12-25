using Avalonia.Controls.Primitives;

namespace v2rayN.Desktop.Views;

public partial class SubscriptionTabs : ListBox
{
    private ScrollViewer? _scroll;
    private Button? _previous;
    private Button? _next;
    private Border? _indicator;
    private readonly TranslateTransform _position = new();
    private readonly TabSlide _slide;
    private Rect _target;
    private int _targetIndex = -1;

    public SubscriptionTabs()
    {
        InitializeComponent();
        _slide = new TabSlide(this, Paint);
        IsVisible = false;
        SelectionChanged += (_, _) => UpdateSelection();
        LayoutUpdated += (_, _) => UpdateIndicator();
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property != ItemCountProperty) return;

        // All three sources prepend All. Only actual subscriptions count.
        IsVisible = ItemCount > 2;
        UpdateSelection();
    }

    private void UpdateSelection()
    {
        if (ItemCount == 2 && SelectedIndex == 1)
        {
            // Let the two-way binding finish restoring the saved selection first.
            // A hidden group filter would leave ungrouped servers inaccessible.
            Dispatcher.UIThread.Post(() =>
            {
                if (ItemCount == 2 && SelectedIndex == 1) SelectedIndex = 0;
            });
        }
        UpdateIndicator();
    }

    private void UpdateIndicator()
    {
        if (_indicator == null) return;
        if (!IsVisible || SelectedIndex < 0 || ContainerFromIndex(SelectedIndex) is not { Bounds.Width: > 0 } item)
        {
            _targetIndex = -1;
            _indicator.IsVisible = false;
            return;
        }

        // The highlight and the horizontal panel share the scroll content's origin.
        // Measure the actual tab so long names, DPI and resizing stay aligned.
        if (_targetIndex == SelectedIndex && _target == item.Bounds) return;
        var animate = _targetIndex >= 0 && _targetIndex != SelectedIndex;
        _targetIndex = SelectedIndex;
        _target = item.Bounds;
        _indicator.IsVisible = true;
        _slide.MoveTo(_target, default, animate);
    }

    private void Paint(Rect rect, Color _)
    {
        if (_indicator == null) return;
        _position.X = rect.X;
        _position.Y = rect.Y;
        _indicator.Width = rect.Width;
        _indicator.Height = rect.Height;
    }

    protected override void OnApplyTemplate(TemplateAppliedEventArgs e)
    {
        if (_scroll != null) _scroll.ScrollChanged -= UpdateNavigation;
        if (_previous != null) _previous.Click -= ScrollGroups;
        if (_next != null) _next.Click -= ScrollGroups;
        base.OnApplyTemplate(e);
        _indicator = e.NameScope.Get<Border>("groupIndicator");
        _indicator.RenderTransform = _position;
        _targetIndex = -1;
        _scroll = e.NameScope.Get<ScrollViewer>("PART_ScrollViewer");
        _previous = e.NameScope.Get<Button>("previousGroups");
        _next = e.NameScope.Get<Button>("nextGroups");
        _previous.Click += ScrollGroups;
        _next.Click += ScrollGroups;
        _scroll.ScrollChanged += UpdateNavigation;
    }

    private void UpdateNavigation(object? sender, ScrollChangedEventArgs e)
    {
        if (_scroll == null || _previous == null || _next == null) return;

        // Compare with the whole strip so the arrows disappear as soon as the tabs fit.
        var overflow = _scroll.Extent.Width > Bounds.Width + 0.5;
        _previous.IsVisible = _next.IsVisible = overflow;
        _previous.IsEnabled = _scroll.Offset.X > 0.5;
        _next.IsEnabled = _scroll.Offset.X + _scroll.Viewport.Width < _scroll.Extent.Width - 0.5;
        if (overflow && e.ViewportDelta.X != 0 && SelectedIndex >= 0)
        {
            ContainerFromIndex(SelectedIndex)?.BringIntoView();
        }
    }

    private void ScrollGroups(object? sender, RoutedEventArgs e)
    {
        if (_scroll == null) return;
        var step = _scroll.Viewport.Width * 0.8;
        _scroll.Offset += new Vector(sender == _previous ? -step : step, 0);
    }

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        base.OnPointerWheelChanged(e);
        if (!e.Handled && _scroll != null && _scroll.Extent.Width > _scroll.Viewport.Width && e.Delta.Y != 0)
        {
            _scroll.Offset -= new Vector(e.Delta.Y * 56, 0);
            e.Handled = true;
        }
    }
}
