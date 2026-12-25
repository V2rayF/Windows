using Avalonia.Animation;
using Avalonia.Controls.Primitives;
using Avalonia.Data;
using Avalonia.Layout;
using Avalonia.VisualTree;
using v2rayN.Desktop.Common;
using v2rayN.Desktop.Converters;
using v2rayN.Desktop.ViewModels;

namespace v2rayN.Desktop.Views;

public partial class ProfilesView
{
    private static string ViewPreference => Utils.GetConfigPath("proxy-view.txt");
    private const string HiddenFlagsSuffix = "-no-flags";
    private readonly Dictionary<ProfileItemModel, Border> _tiles = [];
    private static readonly Geometry PinIcon = Geometry.Parse("M6,2 H18 V4 H16 V10 L19,13 V15 H13 V21 L12,23 L11,21 V15 H5 V13 L8,10 V4 H6 Z");
    private int _tileColumns;

    private static Avalonia.Controls.Shapes.Path ListGlyph()
    {
        // Keep equal space above and below the three rows in the square icon slot.
        var rows = new GeometryGroup();
        foreach (var y in new[] { 3, 9, 15 })
        {
            rows.Children.Add(new EllipseGeometry(new Rect(0.2, y - 1.3, 2.6, 2.6)));
            rows.Children.Add(new RectangleGeometry(new Rect(5, y - 0.8, 13, 1.6), 0.8, 0.8));
        }
        return new() { Data = rows, Width = 18, Height = 18, Stretch = Stretch.None };
    }

    private void InitializeTiles()
    {
        viewModes.Children.Add(ActionButton(ListGlyph(), L("List", "فهرست"), () => SetTiles(false)));
        viewModes.Children.Add(ActionButton(Glyph("M1,1 H7 V7 H1 Z M11,1 H17 V7 H11 Z M1,11 H7 V17 H1 Z M11,11 H17 V17 H11 Z"), L("Grid", "شبکه"), () => SetTiles(true)));
        tileScroll.SizeChanged += (_, _) =>
        {
            if (tileScroll.IsVisible && Columns != _tileColumns) BuildTiles();
        };
        lstProfiles.SelectionChanged += (_, _) =>
        {
            if (!_updatingInlineRows && tileScroll.IsVisible) PaintSelection();
        };
        tileScroll.KeyDown += (_, e) =>
        {
            if (e.Handled) return;
            if (e.Key is not (Key.Enter or Key.Space)) LstProfiles_KeyDown(tileScroll, e);
        };
        var preference = "list";
        try { if (File.Exists(ViewPreference)) preference = File.ReadAllText(ViewPreference).Trim(); }
        catch (Exception ex) { Logging.SaveLog(nameof(InitializeTiles), ex); }
        if (preference.EndsWith(HiddenFlagsSuffix, StringComparison.Ordinal))
        {
            btnCountryFilter.IsChecked = false;
            preference = preference[..^HiddenFlagsSuffix.Length];
        }
        btnGroupByCountry.IsChecked = preference is "list-country" or "grid-country";
        InitializeCountryGrouping();
        SetTiles(preference is "grid" or "grid-country", false);
    }

    private int Columns => Math.Max(1, (int)((tileScroll.Bounds.Width - 18) / 218));

    private void SetTiles(bool grid, bool save = true)
    {
        tileScroll.IsVisible = grid;
        lstProfiles.IsVisible = !grid;
        for (var i = 0; i < 2; i++)
        {
            var button = (Button)viewModes.Children[i];
            var selected = grid == (i == 1);
            button.Background = selected ? ShellPalette.Segment : Brushes.Transparent;
            button.Height = 26;
            button.CornerRadius = new CornerRadius(8);
            var icon = (Avalonia.Controls.Shapes.Path)button.Content!;
            var color = selected ? ShellPalette.Text : ShellPalette.Secondary;
            if (i == 0) icon.Fill = color;
            else icon.Stroke = color;
        }
        if (grid) BuildTiles();
        else { tileRows.Children.Clear(); _tiles.Clear(); }
        if (!save) return;
        Lift(grid ? tileScroll : lstProfiles, 10);
        SaveViewPreference();
        RevealSelection();
    }

    private void SaveViewPreference()
    {
        var layout = tileScroll.IsVisible ? "grid" : "list";
        if (IsGroupingByCountry) layout += "-country";
        if (btnCountryFilter.IsChecked != true) layout += HiddenFlagsSuffix;
        try { File.WriteAllText(ViewPreference, layout); }
        catch (Exception ex) { Logging.SaveLog(nameof(SaveViewPreference), ex); }
    }

    private void RevealSelection()
    {
        var grid = tileScroll.IsVisible;
        if (lstProfiles.SelectedItem is ProfileItemModel selectedItem)
            Dispatcher.UIThread.Post(() =>
            {
                if (grid && _tiles.TryGetValue(selectedItem, out var tile)) tile.BringIntoView();
                else if (!grid) lstProfiles.ScrollIntoView(selectedItem, null);
            }, DispatcherPriority.Loaded);
    }

    private void BuildTiles()
    {
        var offset = tileScroll.Offset;
        // Rebuilding after Ctrl+G or folding removes the focused element. Restore keyboard access.
        var focusedSection = tileRows.IsKeyboardFocusWithin
            ? tileRows.Children.FirstOrDefault(c => c.IsKeyboardFocusWithin)?.DataContext as ServerSectionHeader
            : null;
        var focusedTile = tileRows.IsKeyboardFocusWithin ? _tiles.FirstOrDefault(p => p.Value.IsKeyboardFocusWithin).Key : null;
        _tileColumns = Columns;
        tileRows.Children.Clear();
        _tiles.Clear();
        Grid? band = null;
        var col = 0;
        string? block = null;
        foreach (var profile in _inlineRows)
        {
            if (profile is ServerSectionHeader header)
            {
                band = null;
                var bar = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto,Auto"), Height = 38,
                    Margin = new Thickness(5,4,5,0), DataContext = header, Background = Brushes.Transparent };
                if (header is CountryHeader)
                {
                    var highlight = new Border { CornerRadius = new CornerRadius(8), IsHitTestVisible = false };
                    highlight.Classes.Add("countrySelection");
                    bar.Children.Add(highlight);
                }
                var label = new InlineGroupNameCell();
                bar.Children.Add(label);
                bar.Tapped += async (_, e) =>
                {
                    if ((e.Source as Visual)?.FindAncestorOfType<Button>(true) == null) await ToggleSectionAsync(header);
                };
                if (header is InlineGroupHeader saved)
                {
                    bar.Focusable = true;
                    bar.PointerPressed += (_, _) => bar.Focus();
                    bar.GotFocus += (_, e) =>
                    {
                        if (e.Source == bar) lstProfiles.SelectedItem = saved;
                    };
                    bar.ContextRequested += (_, e) => { e.Handled = true; OpenInlineGroupMenu(saved, bar); };
                    var pin = TilePin(saved);
                    Grid.SetColumn(pin, 1);
                    bar.Children.Add(pin);
                    var more = MoreButton(() => OpenInlineGroupMenu(saved, bar));
                    Grid.SetColumn(more, 2);
                    bar.Children.Add(more);
                }
                tileRows.Children.Add(bar);
                if (header.IndexId == focusedSection?.IndexId)
                {
                    if (header is CountryHeader) label.FocusDisclosure();
                    else bar.Focus();
                }
                continue;
            }
            var group = GetInlineGroupInfo(profile.IndexId)?.Id;
            if (band == null || col == _tileColumns || group != block)
            {
                block = group;
                col = 0;
                band = new Grid { ColumnDefinitions = new ColumnDefinitions(string.Join(",", Enumerable.Repeat("*", _tileColumns))) };
                tileRows.Children.Add(band);
            }
            var tile = Tile(profile);
            Grid.SetColumn(tile, col++);
            band.Children.Add(tile);
            _tiles[profile] = tile;
        }
        PaintSelection();
        tileScroll.Offset = offset;
        if (focusedTile != null && _tiles.TryGetValue(focusedTile, out var card)) card.Focus();
    }

    private Button MoreButton(Action open) => ActionButton(new PathIcon
    {
        Data = (Geometry)this.FindResource("SemiIconMore")!, Foreground = ShellPalette.Secondary
    }, ShellStrings.MoreActions, open, 26);

    private Button TilePin(ProfileItemModel profile)
    {
        var group = profile is InlineGroupHeader;
        var pinned = _pins.ContainsKey(SelectionKey(profile));
        var pin = ActionButton(new PathIcon { Data = PinIcon, Width = 13, Height = 14, Foreground = pinned ? ShellPalette.Accent : ShellPalette.Secondary },
            group ? (pinned ? InlineGroupStrings.UnpinGroup : InlineGroupStrings.PinGroup)
                  : (pinned ? InlineGroupStrings.UnpinProxy : InlineGroupStrings.PinProxy), () => { }, 25);
        if (group) pin.Classes.Add("groupPin");
        pin.AddHandler(Button.ClickEvent, Pin_Click, RoutingStrategies.Bubble, true);
        return pin;
    }

    private Border Tile(ProfileItemModel profile)
    {
        var card = new Border
        {
            DataContext = profile, Margin = new Thickness(5), CornerRadius = new CornerRadius(16),
            Padding = new Thickness(14,7,12,11), BorderThickness = new Thickness(1), Focusable = true
        };
        card.Classes.Add("routeTile");
        var grouped = IsGroupingByCountry;
        var content = new Grid { RowDefinitions = new RowDefinitions(grouped ? "36,23" : "32,31,21"), ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        card.Child = content;
        if (!grouped) content.Children.Add(new ProxyCountry { FullName = true, ClipToBounds = true });
        void Menu()
        {
            if (!lstProfiles.SelectedItems.Contains(profile)) lstProfiles.SelectedItem = profile;
            lstProfiles.ContextMenu?.Open(card);
        }
        var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 1 };
        Grid.SetColumn(actions, 1);
        var pin = TilePin(profile);
        actions.Children.Add(pin);
        var more = MoreButton(Menu);
        actions.Children.Add(more);
        content.Children.Add(actions);
        var label = Caption(profile.Remarks, 15);
        label.FontWeight = FontWeight.SemiBold;
        ToolTip.SetTip(label, profile.Remarks);
        Grid.SetRow(label, grouped ? 0 : 1);
        Grid.SetColumnSpan(label, grouped ? 1 : 2);
        content.Children.Add(label);
        var active = CompactShellViewModel.Instance.RunningProfileId == profile.IndexId;
        var type = Caption((active ? ResUI.TipActiveServer + "  ·  " : "") + profile.ConfigType, 12, active ? ShellPalette.Success : ShellPalette.Secondary);
        Grid.SetRow(type, grouped ? 1 : 2);
        content.Children.Add(type);
        var delay = Caption("", 12);
        delay.HorizontalAlignment = HorizontalAlignment.Right;
        delay.Bind(TextBlock.TextProperty, new Binding(nameof(ProfileItemModel.DelayVal)) { Converter = new LatencyConverter() });
        delay.Bind(TextBlock.ForegroundProperty, new Binding(nameof(ProfileItemModel.DelayVal)) { Converter = new LatencyBrushConverter() });
        Grid.SetRow(delay, grouped ? 1 : 2);
        Grid.SetColumn(delay, 1);
        content.Children.Add(delay);
        var pinned = _pins.ContainsKey(SelectionKey(profile));
        void Hover(bool show)
        {
            pin.Opacity = pinned || show ? 1 : 0;
            more.Opacity = show ? 1 : 0;
            PaintTile(profile, card);
        }
        foreach (var b in new[] { pin, more })
            b.Transitions = [new DoubleTransition { Property = OpacityProperty, Duration = FadeTime }];
        Hover(false);
        card.PointerEntered += (_, _) => Hover(true);
        card.PointerExited += (_, _) => Hover(card.IsKeyboardFocusWithin);
        card.GotFocus += (_, _) => Hover(true);
        card.LostFocus += (_, _) => Hover(card.IsPointerOver);
        card.PointerPressed += (_, e) =>
        {
            if (IsPickingRoute || (e.Source as Visual)?.FindAncestorOfType<Button>(true) != null) return;
            card.Focus();
            if (e.KeyModifiers.HasFlag(KeyModifiers.Control))
            {
                if (lstProfiles.SelectedItems.Contains(profile)) lstProfiles.SelectedItems.Remove(profile);
                else lstProfiles.SelectedItems.Add(profile);
            }
            else if (!e.GetCurrentPoint(card).Properties.IsRightButtonPressed || !lstProfiles.SelectedItems.Contains(profile))
                lstProfiles.SelectedItem = profile;
        };
        card.ContextRequested += (_, e) => { e.Handled = true; Menu(); };
        card.DoubleTapped += async (_, e) =>
        {
            if (IsPickingRoute || _applyingRoute || (e.Source as Visual)?.FindAncestorOfType<Button>(true) != null || ViewModel == null) return;
            if (_config.UiItem.DoubleClick2Activate || RouteHost?.CurrentRoute != null) await ViewModel.SetDefaultServer(profile.IndexId);
            else await ViewModel.EditServerAsync();
        };
        card.KeyDown += async (_, e) =>
        {
            if (e.Source != card || ViewModel == null) return;
            if (e.Key == Key.Enter)
            {
                e.Handled = true;
                if (IsPickingRoute) await PickRouteMemberAsync(profile);
                else await ViewModel.SetDefaultServer(profile.IndexId);
            }
            if (e.Key == Key.Space) { lstProfiles.SelectedItem = profile; e.Handled = true; }
        };
        return card;
    }

    private void PaintSelection()
    {
        tileRows.Classes.Set("allCountriesSelected", AllCountryRowsSelected);
        foreach (var (profile, card) in _tiles) PaintTile(profile, card);
    }

    private void PaintTile(ProfileItemModel profile, Border card)
    {
        var selected = lstProfiles.SelectedItems.Contains(profile);
        var active = CompactShellViewModel.Instance.RunningProfileId == profile.IndexId;
        card.BorderBrush = card.IsKeyboardFocusWithin ? ShellPalette.Accent : Brushes.Transparent;
        card.Background = selected ? (card.IsPointerOver ? ShellPalette.SelectedHover : ShellPalette.Selected)
            : active ? ShellPalette.ActiveRow : card.IsPointerOver ? ShellPalette.Raised : ShellPalette.Panel;
    }
}
