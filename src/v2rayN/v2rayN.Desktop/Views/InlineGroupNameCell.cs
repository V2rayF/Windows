using Avalonia.VisualTree;
using Avalonia.Layout;
using Avalonia.Automation;
using v2rayN.Desktop.Common;
using v2rayN.Desktop.ViewModels;

namespace v2rayN.Desktop.Views;

/// <summary>Displays a proxy name or a separate group header; clicking its arrow only changes disclosure.</summary>
public sealed class InlineGroupNameCell : Grid
{
    private readonly Grid _groupGutter;
    private static readonly Geometry FolderGeometry = StreamGeometry.Parse("M2,5 Q2,3 4,3 H9 L12,6 H20 Q22,6 22,8 V18 Q22,20 20,20 H4 Q2,20 2,18 Z");
    private readonly PathIcon _folder;
    private readonly CountryMark _countryFlag = new() { Width = 21, Height = 14, Margin = new Thickness(3,0), IsVisible = false };
    private readonly TextBlock _address;
    private readonly Button _arrow;
    private readonly Border _groupConnection;
    private readonly RotateTransform _chevronRotation = new();
    private readonly TextBlock _name;
    private readonly TextBlock _count;
    private readonly Border _active;
    private readonly TextBlock _hiddenActive;
    private readonly TextBlock _default;
    private ProfilesView? _host;

    public InlineGroupNameCell()
    {
        ColumnDefinitions = new ColumnDefinitions("Auto,*");
        Margin = new Thickness(0, 0, 8, 0);
        _groupGutter = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,Auto,Auto"), Background = Brushes.Transparent };
        _groupGutter.Classes.Add("groupGutter");
        Children.Add(_groupGutter);
        _folder = new PathIcon { Data = FolderGeometry, Width = 14, Height = 12, VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(3, 0), Opacity = 0.92, IsHitTestVisible = false };
        _groupGutter.Children.Add(_folder);
        _groupGutter.Children.Add(_countryFlag);
        var chevron = new Avalonia.Controls.Shapes.Polyline
        {
            Width = 14, Height = 14, Points = [new(4.75, 2.5), new(9.25, 7), new(4.75, 11.5)],
            StrokeThickness = 1.75,
            StrokeLineCap = PenLineCap.Round, StrokeJoin = PenLineJoin.Round,
            RenderTransform = _chevronRotation, RenderTransformOrigin = RelativePoint.Center,
            IsHitTestVisible = false
        };
        _arrow = new Button { Content = chevron, Width = 20, Height = 28, MinWidth = 0, MinHeight = 0,
            HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center,
            Padding = new Thickness(0), CornerRadius = new CornerRadius(4),
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0), VerticalAlignment = VerticalAlignment.Center,
            Focusable = false };
        _arrow.Classes.Add("shell");
        chevron.Bind(Avalonia.Controls.Shapes.Shape.StrokeProperty, _arrow.GetObservable(Button.ForegroundProperty));
        AutomationProperties.SetAutomationId(_arrow, "InlineGroupDisclosure");
        // Capture Select All before the grid moves its current row on a pointer press.
        var allOnPress = false;
        _arrow.AddHandler(PointerPressedEvent, (_, e) =>
        {
            if (!e.GetCurrentPoint(_arrow).Properties.IsLeftButtonPressed) return;
            if (e.ClickCount % 2 == 0) { e.Handled = true; return; }
            allOnPress = DataContext is CountryHeader &&
                (e.KeyModifiers.HasFlag(KeyModifiers.Alt) || _host?.AllCountryRowsSelected == true);
        }, RoutingStrategies.Tunnel);
        _arrow.PointerCaptureLost += (_, _) => allOnPress = false;
        _arrow.Click += async (_, e) =>
        {
            e.Handled = true;
            if (_host != null && DataContext is ServerSectionHeader header)
            {
                var all = allOnPress;
                allOnPress = false;
                await _host.ToggleSectionAsync(header, all);
            }
        };
        SetColumn(_arrow, 1);
        _groupGutter.Children.Add(_arrow);
        var groupLabel = new InkCenteredTextBlock { Text = InlineGroupStrings.GroupConnection, FontSize = 11 };
        TextOptions.SetBaselinePixelAlignment(groupLabel, BaselinePixelAlignment.Unaligned);
        TextOptions.SetTextHintingMode(groupLabel, TextHintingMode.None);
        groupLabel.Classes.Add("groupConnectionLabel");
        _groupConnection = new Border { Child = groupLabel, CornerRadius = new CornerRadius(4),
            BorderThickness = new Thickness(1), Padding = new Thickness(5, 0), Margin = new Thickness(2, 0, 6, 0),
            VerticalAlignment = VerticalAlignment.Center, IsVisible = false };
        _groupConnection.Classes.Add("groupConnection");
        AutomationProperties.SetAutomationId(_groupConnection, "InlineGroupConnection");
        SetColumn(_groupConnection, 2);
        _groupGutter.Children.Add(_groupConnection);
        var details = new DockPanel { VerticalAlignment = VerticalAlignment.Center };
        SetColumn(details, 1);
        Children.Add(details);
        var content = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto,Auto,Auto,Auto") };
        DockPanel.SetDock(content, Dock.Left);
        details.Children.Add(content);
        _name = new TextBlock { VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis };
        _name.Classes.Add("serverName");
        content.Children.Add(_name);
        _count = AddText(content, 1);
        _count.FontSize = 12;
        _active = new Border { Background = ShellPalette.SuccessFill, CornerRadius = new CornerRadius(9),
            Padding = new Thickness(7, 1), Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center,
            Child = new TextBlock { Text = ResUI.TipActiveServer, Foreground = ShellPalette.Success, FontSize = 11 } };
        SetColumn(_active, 2);
        content.Children.Add(_active);
        _hiddenActive = AddText(content, 3);
        _hiddenActive.FontSize = 12;
        _hiddenActive.MaxWidth = 240;
        _hiddenActive.Foreground = ShellPalette.Success;
        _default = AddText(content, 4);
        _default.FontSize = 12;
        _default.Text = ShellStrings.DefaultServer;
        _address = new TextBlock { VerticalAlignment = VerticalAlignment.Center, FontSize = 11,
            Margin = new Thickness(8, 0, 0, 0), TextTrimming = TextTrimming.CharacterEllipsis, IsHitTestVisible = false };
        _address.Classes.Add("hoverAddress");
        details.Children.Add(_address);
        DataContextChanged += (_, _) => Refresh();
    }

    private static TextBlock AddText(Grid parent, int column)
    {
        var text = new TextBlock { Margin = new Thickness(8, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Center, Foreground = ShellPalette.Secondary,
            TextTrimming = TextTrimming.CharacterEllipsis };
        SetColumn(text, column);
        parent.Children.Add(text);
        return text;
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _host = this.FindAncestorOfType<ProfilesView>();
        if (_host != null) _host.InlineRowsChanged += Refresh;
        Refresh();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        if (_host != null) _host.InlineRowsChanged -= Refresh;
        _host = null;
        base.OnDetachedFromVisualTree(e);
    }

    internal void FocusDisclosure() => _arrow.Focus(NavigationMethod.Directional);

    public void Refresh()
    {
        if (DataContext is not ProfileItemModel profile) return;
        var header = profile as ServerSectionHeader;
        var country = header as CountryHeader;
        var group = (header as InlineGroupHeader)?.Group ?? _host?.GetInlineGroupInfo(profile.IndexId);
        var running = CompactShellViewModel.Instance.RunningProfileId;
        _name.Text = profile.Remarks;
        // Align members just beyond the folder and disclosure arrow without indenting unrelated rows.
        _name.Margin = header == null && group != null ? new Thickness(32, 0, 0, 0) : default;
        ToolTip.SetTip(_name, profile.Remarks);
        _countryFlag.IsVisible = country != null && this.FindAncestorOfType<DataGridRow>() == null;
        if (country != null) _countryFlag.Country = country.Code;
        _name.Classes.Set("groupName", header != null);
        _folder.IsVisible = header is InlineGroupHeader;
        _folder.Foreground = group?.Color is { } color ? SolidColorBrush.Parse(color) : ShellPalette.Accent;
        var connectedGroup = header is InlineGroupHeader saved && saved.Group.Id == CompactShellViewModel.Instance.RunningGroupId;
        _address.Text = connectedGroup && running != null ? _host?.FindInlineMemberAddress(running)
            : header != null || profile.ConfigType.IsComplexType() ? null : profile.Address;
        _address.Classes.Set("hasAddress", !string.IsNullOrWhiteSpace(_address.Text));
        _arrow.IsVisible = header != null;
        _arrow.Focusable = country != null && this.FindAncestorOfType<DataGridRow>() == null;
        _groupConnection.IsVisible = connectedGroup;
        _chevronRotation.Angle = header?.IsCollapsed == true ? 0 : 90;
        var disclosureLabel = header?.IsCollapsed == true ? InlineGroupStrings.Expand : InlineGroupStrings.Collapse;
        ToolTip.SetTip(_arrow, country == null ? disclosureLabel : $"{disclosureLabel}\n{InlineGroupStrings.AllCountriesHint}");
        AutomationProperties.SetName(_arrow, country == null ? disclosureLabel : $"{disclosureLabel} {country.Remarks}");
        _count.Text = header == null ? null : InlineGroupStrings.GroupCount(header.MemberIds.Count);
        if (header is InlineGroupHeader && _host?.ViewModel?.ListFilterIds is { } matches)
        {
            var shown = header.MemberIds.Count(matches.Contains);
            if (shown != header.MemberIds.Count)
                _count.Text = InlineGroupStrings.FilteredGroupCount(shown, header.MemberIds.Count);
        }
        _count.IsVisible = header != null;
        _active.IsVisible = header == null && profile.IndexId == running;
        _default.IsVisible = profile.IsActive && profile.IndexId != running;
        var hiddenActive = header?.IsCollapsed == true
            && header.MemberIds.Contains(running ?? string.Empty);
        _hiddenActive.IsVisible = hiddenActive;
        _hiddenActive.Text = hiddenActive ? string.Format(InlineGroupStrings.HiddenActive,
            _host?.FindInlineProfileName(running!) ?? running) : string.Empty;
    }
}
