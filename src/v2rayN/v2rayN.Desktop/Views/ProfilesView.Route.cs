using Avalonia.Animation;
using Avalonia.Controls.Primitives;
using Avalonia.Animation.Easings;
using Avalonia.Automation;
using Avalonia.Layout;
using Avalonia.VisualTree;
using ServiceLib.Handler.Builder;
using v2rayN.Desktop.Common;
using v2rayN.Desktop.ViewModels;
using ShapePath = Avalonia.Controls.Shapes.Path;

namespace v2rayN.Desktop.Views;

public partial class ProfilesView
{
    private static string L(string en, string fa) => CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "fa" ? fa : en;
    private MainWindowViewModel? RouteHost => (TopLevel.GetTopLevel(this) as MainWindow)?.ViewModel;
    private readonly List<(Button Button, RoutePlus Plus, Border Slot)> _links = [];
    private sealed record RouteStop(Button Button, string Role, CountryMark Flag, TextBlock Heading, TextBlock Title);
    private readonly List<RouteStop> _stops = [];
    private string[] _pathIds = [];
    private string[]? _undoRoute, _via;
    private RouteTarget? _picked, _preview;
    private bool _applyingRoute;
    private bool? _routeReady;
    private bool IsPickingRoute => _picked != null;
    private static RouteBookmarks Bookmarks => new(Utils.GetConfigPath("route-bookmarks.json"));
    private static readonly TimeSpan FadeTime = TimeSpan.FromMilliseconds(120);

    private void InitializeRoute()
    {
        InitializeTiles();
        InitializeRouteDrag();
        routeBar.ContextRequested += (_, e) =>
        {
            e.Handled = true;
            ShowRouteMenu(routeBar);
        };
        btnRoutes.Content = L("Routes", "مسیرها");
        btnRoutes.Click += (_, _) =>
        {
            btnServerActions.Flyout?.Hide();
            ShowRouteMenu(btnServerActions);
        };
        routeScroll.SizeChanged += (_, _) => FitRoute(_preview ?? _picked);
        InlineRowsChanged += () =>
        {
            if (RouteHost is { } main) RefreshRoute(main);
            if (tileScroll.IsVisible) BuildTiles();
        };
        AddHandler(KeyDownEvent, (_, e) =>
        {
            if (e.Key == Key.Escape && (_gesture != null || _picked != null || _via != null))
            {
                CancelDrag();
                CancelPick();
                e.Handled = true;
            }
        }, RoutingStrategies.Tunnel);
        DetachedFromVisualTree += (_, _) => CancelDrag();
    }

    private static TextBlock Caption(string text, double size = 13, IBrush? brush = null) => new()
    {
        Text = text, FontSize = size, Foreground = brush ?? ShellPalette.Text, VerticalAlignment = VerticalAlignment.Center,
        TextTrimming = TextTrimming.CharacterEllipsis, MaxLines = 1,
        FlowDirection = text.Any(c => c >= 0x590 && c <= 0x8FF) ? FlowDirection.RightToLeft : FlowDirection.LeftToRight
    };

    private static ShapePath Glyph(string data, double size = 16) => new()
    {
        Data = Geometry.Parse(data), Stroke = ShellPalette.Secondary, StrokeThickness = 1.55, StrokeLineCap = PenLineCap.Round,
        StrokeJoin = PenLineJoin.Round, Width = size, Height = size, Stretch = Stretch.Uniform,
        VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center
    };

    private static Button ActionButton(Control content, string label, Action click, double width = 32)
    {
        var button = new Button
        {
            Content = content, Width = width, Height = 32, MinWidth = 0, MinHeight = 0,
            Padding = default, CornerRadius = new CornerRadius(9), Background = Brushes.Transparent,
            BorderThickness = default, HorizontalContentAlignment = HorizontalAlignment.Center,
            VerticalContentAlignment = VerticalAlignment.Center, VerticalAlignment = VerticalAlignment.Center
        };
        button.Classes.Add("shell");
        ToolTip.SetTip(button, label);
        AutomationProperties.SetName(button, label);
        button.Click += (_, e) => { e.Handled = true; click(); };
        return button;
    }

    private string NameOf(string id) => FindInlineProfileName(id) is { Length: > 0 } name
        ? name : L("Unavailable", "ناموجود");

    private string CountryOf(string id)
    {
        var model = ViewModel?.ProfileItems.FirstOrDefault(p => p.IndexId == id);
        return QuickSwitchCountry.Detect(model?.IpInfo ?? _routeCountries.GetValueOrDefault(id), NameOf(id));
    }

    private readonly Dictionary<string, string> _routeCountries = [];
    private readonly Dictionary<string, string[]> _explicitChains = [];
    internal void RefreshRoute(MainWindowViewModel main)
    {
        if (_gesture != null || _applyingRoute) return;
        var group = main.GroupDisplay;
        var current = main.CurrentRoute;
        var id = group?.MemberId ?? _config.IndexId;
        string[] ids = current?.Ids.ToArray() ?? (string.IsNullOrEmpty(id) ? [] : [id]);
        if (current == null && group == null && id != null && _explicitChains.TryGetValue(id, out var saved)) ids = saved;
        RefreshChainHealth(main, ids.Length > 1, current?.RuntimeId ?? id);
        RefreshRouteLine(ids, group != null, main.BlReloadEnabled);
    }

    private void RefreshRouteLine(string[] ids, bool grouped, bool ready)
    {
        var changed = !_pathIds.SequenceEqual(ids);
        if (changed)
        {
            if (_pathIds.Length > 0 && !grouped) _undoRoute = _pathIds;
            if (grouped) _undoRoute = null;
            _picked = null;
            _via = null;
            _pathIds = ids;
        }
        var shown = _via ?? ids;
        if (!changed && _routeReady == ready)
        {
            RefreshStopLabels(shown);
            return;
        }
        _routeReady = ready;
        DrawRoute(shown);
    }

    private static readonly Cursor RetestCursor = new(StandardCursorType.Hand);
    private (ChainHealth.Mode? Mode, int? Time)? _healthDisplay;

    private void RetestChain(object? sender, RoutedEventArgs e)
    {
        if (RouteHost is { } main)
            RefreshChainHealth(main, _pathIds.Length > 1, main.CurrentRoute?.RuntimeId ?? _config.IndexId, true);
    }

    private void RefreshChainHealth(MainWindowViewModel main, bool isChain, string? runtimeId, bool force = false)
    {
        if (!isChain || !main.BlReloadEnabled || !IsEffectivelyVisible ||
            TopLevel.GetTopLevel(this) is not Window { IsVisible: true, WindowState: not WindowState.Minimized })
        {
            _healthDisplay = null;
            routeHealth.IsVisible = false;
            return;
        }

        var chain = main.ActiveChain;
        if (chain == null || chain.RuntimeId != runtimeId || !CoreManager.Instance.IsRunning ||
            CoreManager.Instance.RunningProfileId != runtimeId)
        {
            ShowChainHealth(null, null);
            return;
        }
        _ = chain.RefreshAsync(SystemNetworkState.Version, force);
        ShowChainHealth(chain.Routing, chain.Latency);
    }

    private void ShowChainHealth(ChainHealth.Mode? mode, int? time)
    {
        if (_healthDisplay == (mode, time)) return;
        _healthDisplay = (mode, time);
        var retry = L("Test the entire chain again", "آزمایش دوبارهٔ کل مسیر");
        var (label, detail, color, tip) = (mode, time) switch
        {
            (null, _) => (L("Stopped", "متوقف"), "—", ShellPalette.Secondary, ShellStrings.CoreStopped),
            (ChainHealth.Mode.Direct, _) => ("Direct", "—", ShellPalette.Secondary,
                L("Direct routing bypasses the chain", "در حالت Direct ترافیک از زنجیره عبور نمی‌کند")),
            (ChainHealth.Mode.Unknown, _) => (L("Unverified", "نامشخص"), "—", ShellPalette.Secondary,
                L("The routing rules may bypass the chain for this test", "ممکن است این تست طبق قوانین مسیریابی از زنجیره عبور نکند")),
            (_, null) => (L("Checking…", "در حال بررسی…"), "—", ShellPalette.Accent, L("Testing the entire chain", "در حال آزمایش کل مسیر")),
            (_, > 0) => (L("Connected", "متصل"), $"{time} ms", ShellPalette.Success, retry),
            _ => (L("Test failed", "تست ناموفق"), L("Retry", "تلاش مجدد"), ShellPalette.Error, retry)
        };
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 5, HorizontalAlignment = HorizontalAlignment.Center };
        row.Children.Add(new Border { Width = 7, Height = 7, Background = color, CornerRadius = new CornerRadius(4),
            VerticalAlignment = VerticalAlignment.Center });
        row.Children.Add(Caption(label, 12, color));
        var value = Caption(detail, 13, time.HasValue ? ShellPalette.Text : ShellPalette.Secondary);
        value.FontWeight = FontWeight.SemiBold;
        value.HorizontalAlignment = HorizontalAlignment.Center;
        routeHealth.Content = new StackPanel { Spacing = 1, Children = { row, value } };
        routeHealth.Focusable = time.HasValue;
        routeHealth.Cursor = time.HasValue ? RetestCursor : null;
        ToolTip.SetTip(routeHealth, tip);
        AutomationProperties.SetName(routeHealth, $"{label} {detail}. {tip}");
        routeHealth.IsVisible = _picked == null && _preview == null && !_applyingRoute && _via == null;
    }

    private void DrawRoute(string[] ids)
    {
        // The controls and handlers are positional. Only a different number
        // of hops needs a new layout, even when replacing the active exit.
        if (_links.Count != ids.Length + 1)
        {
            routeLine.Children.Clear();
            _links.Clear();
            _stops.Clear();
            routeLine.Children.Add(Endpoint("M3,4 H21 V17 H3 Z M1,20 H23", ShellStrings.ThisDevice));
            for (var i = 0; i <= ids.Length; i++)
            {
                AddLink(i);
                if (i < ids.Length) AddStop(i, ids.Length);
            }
            routeLine.Children.Add(Endpoint("M22,12 A10,10 0 1 1 2,12 A10,10 0 1 1 22,12 M2,12 H22 M12,2 C5,8 5,16 12,22 C19,16 19,8 12,2", ShellStrings.Internet));
        }
        RefreshStopLabels(ids);
        UpdateRouteTools();
        Highlight(_picked);
    }

    private static Control Endpoint(string path, string label)
    {
        var icon = new Border { Width = 32, Height = 44, Child = Glyph(path, 21), Background = Brushes.Transparent };
        ToolTip.SetTip(icon, label);
        AutomationProperties.SetName(icon, label);
        return icon;
    }

    private void AddLink(int index)
    {
        var target = new RouteTarget(index, false);
        var grid = new Grid { ClipToBounds = true, Background = Brushes.Transparent };
        grid.Children.Add(new Border { Background = ShellPalette.Connector, Height = 1, VerticalAlignment = VerticalAlignment.Center });
        var button = ActionButton(grid, L("Insert proxy", "افزودن پروکسی"), () => Pick(target), 50);
        button.Theme = (ControlTheme)Resources["RouteConnector"]!;
        button.FocusAdorner = null;
        var plus = new RoutePlus(button);
        var placeholder = Caption(L("Choose proxy", "انتخاب پروکسی"), 12, ShellPalette.Accent);
        placeholder.HorizontalAlignment = HorizontalAlignment.Center;
        var slot = new Border { CornerRadius = new CornerRadius(12), Height = 46, Margin = new Thickness(8,0),
            Background = ShellPalette.Selected, BorderBrush = ShellPalette.Accent, BorderThickness = new Thickness(1),
            Child = placeholder, IsVisible = false };
        grid.Children.Add(plus);
        grid.Children.Add(slot);
        button.Height = 60;
        button.HorizontalContentAlignment = HorizontalAlignment.Stretch;
        button.VerticalContentAlignment = VerticalAlignment.Stretch;
        button.Transitions = [new DoubleTransition { Property = WidthProperty, Duration = TimeSpan.FromMilliseconds(240), Easing = new CubicEaseOut() }];
        _links.Add((button, plus, slot));
        routeLine.Children.Add(button);
    }

    private void AddStop(int index, int count)
    {
        var exit = index == count - 1;
        var role = exit ? ShellStrings.RouteExit : index == 0 ? ShellStrings.RouteEntry : L("Hop ", "مرحله ") + (index + 1);
        var line = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*"), ColumnSpacing = 9, Margin = new Thickness(10,0) };
        var flag = new CountryMark { Width = 23, Height = 16 };
        line.Children.Add(flag);
        var labels = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Spacing = 1 };
        var heading = Caption(role, 12, exit ? ShellPalette.Success : ShellPalette.Accent);
        labels.Children.Add(heading);
        var title = Caption("");
        title.FontWeight = FontWeight.SemiBold;
        labels.Children.Add(title);
        Grid.SetColumn(labels, 1);
        line.Children.Add(labels);
        var button = ActionButton(line, role, () => Pick(new(index, true)), 158);
        button.Height = 48;
        button.HorizontalContentAlignment = HorizontalAlignment.Stretch;
        button.CornerRadius = new CornerRadius(12);
        button.Classes.Add("routeCard");
        button.BorderThickness = new Thickness(1);
        button.Tag = new RouteTarget(index, true);
        button.Transitions = [new DoubleTransition { Property = WidthProperty, Duration = TimeSpan.FromMilliseconds(240), Easing = new CubicEaseOut() }];
        _stops.Add(new(button, role, flag, heading, title));
        routeLine.Children.Add(button);
    }

    private void RefreshStopLabels(string[] ids)
    {
        for (var i = 0; i < ids.Length; i++)
        {
            var stop = _stops[i];
            var name = NameOf(ids[i]);
            var country = CountryOf(ids[i]);
            if (stop.Flag.Country != country)
            {
                stop.Flag.Country = country;
                stop.Heading.Text = country == "?" ? stop.Role : stop.Role + "  ·  " + QuickSwitchCountry.Label(country);
            }
            if (stop.Title.Text == name) continue;
            stop.Title.Text = name;
            stop.Title.FlowDirection = name.Any(c => c >= 0x590 && c <= 0x8FF) ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;
            var label = stop.Role + " · " + name;
            ToolTip.SetTip(stop.Button, label);
            AutomationProperties.SetName(stop.Button, label);
        }
    }

    private void FitRoute(RouteTarget? target)
    {
        if (_stops.Count == 0 || routeScroll.Bounds.Width <= 0) return;
        var budget = routeScroll.Bounds.Width - 68 - 50 * _links.Count - (target is { Replace: false } ? 114 : 0);
        var width = Math.Clamp(Math.Floor(budget / _stops.Count), 124, 196);
        foreach (var stop in _stops) stop.Button.Width = width;
    }

    private void Highlight(RouteTarget? target)
    {
        routeHealth.IsVisible = _healthDisplay != null && target == null && !_applyingRoute && _via == null;
        FitRoute(target);
        for (var i = 0; i < _links.Count; i++)
        {
            var (button, plus, slot) = _links[i];
            var active = target == new RouteTarget(i, false);
            button.Width = active ? 164 : 50;
            plus.IsVisible = !active;
            slot.IsVisible = active;
        }
        for (var i = 0; i < _stops.Count; i++)
        {
            var active = target == new RouteTarget(i, true);
            _stops[i].Button.BorderBrush = active ? ShellPalette.Accent : Brushes.Transparent;
            _stops[i].Button.Background = active ? ShellPalette.Selected : ShellPalette.Raised;
        }
    }

    private void Pick(RouteTarget target)
    {
        if (_applyingRoute || RouteHost is { BlReloadEnabled: false }) return;
        if (_picked == target) { CancelPick(); return; }
        _picked = target;
        Highlight(target);
        UpdateRouteTools();
        if (!target.Replace) _links[target.Index].Button.BringIntoView();
    }

    private void BeginVia(ProfileItemModel exit)
    {
        if (_applyingRoute) return;
        _via = [exit.IndexId];
        _picked = new(0, false);
        DrawRoute(_via);
    }

    private void CancelPick()
    {
        _picked = null;
        if (_via != null) { _via = null; DrawRoute(_pathIds); }
        else { Highlight(null); UpdateRouteTools(); }
    }

    private void UpdateRouteTools()
    {
        routeTools.Children.Clear();
        var busy = _applyingRoute || RouteHost is { BlReloadEnabled: false };
        routeTools.IsVisible = busy || _picked != null;
        btnRoutes.IsEnabled = !routeTools.IsVisible;
        if (busy)
        {
            routeTools.Children.Add(Caption(L("Reconnecting…", "اتصال مجدد…"), 12, ShellPalette.Accent));
            return;
        }
        if (_picked != null)
        {
            if (_picked is { Replace: true })
                routeTools.Children.Add(Caption(L("Replace", "جایگزینی"), 12, ShellPalette.Accent));
            if (_picked is { Replace: true } t && _via == null && _pathIds.Length > 1)
                routeTools.Children.Add(ActionButton(new Border { Background = ShellPalette.Error,
                    Width = 14, Height = 2, CornerRadius = new CornerRadius(1) }, L("Remove from route", "حذف از مسیر"),
                    () => _ = RemoveHopAsync(t.Index)));
            routeTools.Children.Add(ActionButton(Glyph("M3,3 L13,13 M3,13 L13,3"), L("Cancel", "لغو"), CancelPick));
        }
    }

    private void ShowRouteMenu(Control anchor)
    {
        if (!btnRoutes.IsEnabled || _gesture != null) return;
        try
        {
            var menu = new ContextMenu();
            if (anchor == btnServerActions) menu.Placement = PlacementMode.BottomEdgeAlignedRight;
            void Add(string text, Action run)
            {
                var item = new MenuItem { Header = Caption(text), MaxWidth = 460 };
                item.Click += (_, _) => run();
                menu.Items.Add(item);
            }
            var ids = _pathIds;
            var saved = Bookmarks.Read();
            if (_undoRoute is { } previous)
                Add(L("Undo route change", "بازگردانی مسیر"), () => _ = SubmitRouteAsync(previous));
            if (ids.Length > 1)
            {
                Add(L("Keep exit only", "فقط خروجی"), () => _ = SubmitRouteAsync([ids[^1]]));
                Add(saved.Any(s => s.SequenceEqual(ids)) ? L("Unsave route", "حذف از مسیرهای ذخیره‌شده")
                    : L("Save route", "ذخیرهٔ مسیر"), () => ToggleSaved(ids));
            }
            Add(L("Add proxy", "افزودن پروکسی"), () => Pick(new(0, false)));
            if (saved.Count > 0) menu.Items.Add(new Separator());
            foreach (var savedIds in saved)
            {
                var entry = new MenuItem { Header = Caption(string.Join(" → ", savedIds.Select(NameOf))), MaxWidth = 480 };
                var connect = new MenuItem { Header = ShellStrings.MenuConnect };
                connect.Click += (_, _) => _ = SubmitRouteAsync(savedIds);
                var forget = new MenuItem { Header = L("Unsave route", "حذف از مسیرهای ذخیره‌شده") };
                forget.Click += (_, _) => ToggleSaved(savedIds);
                entry.Items.Add(connect);
                entry.Items.Add(forget);
                menu.Items.Add(entry);
            }
            menu.Open(anchor);
        }
        catch (Exception ex) { NoticeManager.Instance.Enqueue(ex.Message); }
    }

    private static void ToggleSaved(string[] ids)
    {
        try { Bookmarks.Toggle(ids); }
        catch (Exception ex) { NoticeManager.Instance.Enqueue(ex.Message); }
    }

    private Task RemoveHopAsync(int index) => SubmitRouteAsync(_pathIds.Where((_, i) => i != index).ToArray());

    private Task PickRouteMemberAsync(ProfileItemModel item) =>
        _picked is { } slot ? PlaceAsync(slot, item.IndexId) : Task.CompletedTask;

    private async Task PlaceAsync(RouteTarget slot, string id, int source = -1)
    {
        try { await SubmitRouteAsync(slot.Apply(_via ?? _pathIds, id, source)); }
        catch (Exception ex) { NoticeManager.Instance.Enqueue(ex.Message); }
    }

    private async Task SubmitRouteAsync(string[] next)
    {
        if (_applyingRoute || next.Length == 0 || RouteHost is not { } main) return;
        if (next.SequenceEqual(_pathIds) && CoreManager.Instance.IsRunning) { CancelPick(); return; }
        _applyingRoute = true;
        routeLine.IsEnabled = false;
        _picked = null;
        _via = null;
        DrawRoute(next);
        for (var i = 0; i < next.Length; i++)
            if (i >= _pathIds.Length || next[i] != _pathIds[i]) Lift(_stops[i].Button, 9);
        try
        {
            if (await main.ApplyRouteAsync(next))
            {
                _undoRoute = _pathIds.Length == 0 ? null : _pathIds;
                _pathIds = next;
            }
        }
        catch (Exception ex) { NoticeManager.Instance.Enqueue(ex.Message); }
        finally
        {
            routeLine.IsEnabled = true;
            _applyingRoute = false;
            _routeReady = null;
            RefreshRoute(main);
        }
    }
}
