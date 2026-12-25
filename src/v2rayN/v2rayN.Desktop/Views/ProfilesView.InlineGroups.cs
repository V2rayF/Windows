using System.Collections.Specialized;
using System.ComponentModel;
using Avalonia.VisualTree;
using Avalonia.Controls.Primitives;
using v2rayN.Desktop.Common;
using v2rayN.Desktop.ViewModels;

namespace v2rayN.Desktop.Views;

public partial class ProfilesView
{
    private readonly BulkObservableCollection<ProfileItemModel> _inlineRows = [];
    public BulkObservableCollection<ProfileItemModel> InlineVisibleRows => _inlineRows;
    private List<InlineGroup> _inlineGroups = [];
    private Dictionary<string, long> _pins = [];
    private readonly Dictionary<string, IBrush> _inlineRowTints = new(StringComparer.OrdinalIgnoreCase);
    private InlineGroupPresentation _inlinePresentation = new();
    private bool _updatingInlineRows;
    private int _inlineLoadVersion;
    private int _inlineRowsVersion;
    private readonly MenuItem _createInlineGroupMenu = new();
    private readonly MenuItem _addInlineGroupMenu = new();
    private readonly MenuItem _removeInlineGroupMenu = new();
    private readonly MenuItem _inlineGroupActionsMenu = new();
    private static readonly KeyGesture UngroupGesture = new(Key.G, KeyModifiers.Control | KeyModifiers.Shift);
    private ContextMenu? _openInlineGroupMenu;
    private readonly Dictionary<string, (string Name, string? Address)> _inlineProfiles = [];
    private readonly Dictionary<string, string> _inlineGroupLabels = [];
    private readonly Dictionary<string, bool> _inlineSortDirections = [];
    private string? _inlineSortColumn;
    private bool _inlineSortAscending = true;
    public event Action? InlineRowsChanged;

    internal string? InlineSortColumn => _inlineSortColumn;
    internal bool InlineSortAscending => _inlineSortAscending;

    internal InlineGroup? GetInlineGroupInfo(string profileId) =>
        _inlinePresentation.Details.GetValueOrDefault(profileId);

    public string? FindInlineProfileName(string profileId) =>
        ViewModel?.ProfileItems.FirstOrDefault(profile => profile.IndexId == profileId)?.Remarks
        ?? _inlineProfiles.GetValueOrDefault(profileId).Name;

    internal string? FindInlineMemberAddress(string profileId)
    {
        var profile = ViewModel?.ProfileItems.FirstOrDefault(p => p.IndexId == profileId);
        return profile == null ? _inlineProfiles.GetValueOrDefault(profileId).Address
            : profile.ConfigType.IsComplexType() ? null : profile.Address;
    }

    private sealed class InlineSubscription(Action dispose) : IDisposable
    {
        public void Dispose() => dispose();
    }

    private void InitializeInlineGroups()
    {
        lstProfiles.LoadingRow += (_, e) => UpdateInlineRowAppearance(e.Row);
        lstProfiles.AddHandler(PointerPressedEvent, InlineGroupPointerPressed, RoutingStrategies.Tunnel);
        lstProfiles.AddHandler(ContextRequestedEvent, InlineGroupContextRequested, RoutingStrategies.Tunnel);
        lstProfiles.AddHandler(KeyDownEvent, InlineGroupKeyDown, RoutingStrategies.Tunnel);
        tileScroll.AddHandler(KeyDownEvent, InlineGroupKeyDown, RoutingStrategies.Tunnel);
        if (lstProfiles.ContextMenu is { } menu)
        {
            _createInlineGroupMenu.Header = InlineGroupStrings.GroupSelection;
            _createInlineGroupMenu.InputGesture = new KeyGesture(Key.G, KeyModifiers.Control);
            _createInlineGroupMenu.Click += async (_, _) => await CreateInlineGroupAsync();
            _addInlineGroupMenu.Header = InlineGroupStrings.AddToGroup;
            _removeInlineGroupMenu.Header = InlineGroupStrings.Remove;
            _removeInlineGroupMenu.Click += async (_, _) =>
                await InlineGroupStore.Instance.MoveMembersAsync(null, SelectedInlineProfileIds());
            _inlineGroupActionsMenu.Header = InlineGroupStrings.Group;
            menuOrganize.Items.Insert(0, new Separator());
            menuOrganize.Items.Insert(0, _inlineGroupActionsMenu);
            menuOrganize.Items.Insert(0, _removeInlineGroupMenu);
            menuOrganize.Items.Insert(0, _addInlineGroupMenu);
            menuOrganize.Items.Insert(0, _createInlineGroupMenu);
            menu.Opened += (_, _) => PopulateInlineMembershipMenu();
        }
        this.WhenActivated(disposables =>
        {
            if (ViewModel == null) return;
            var viewModel = ViewModel;
            var profiles = viewModel.ProfileItems;
            profiles.CollectionChanged += InlineProfilesChanged;
            InlineGroupStore.Instance.Changed += InlineGroupStoreChanged;
            CompactShellViewModel.Instance.PropertyChanged += InlineRunningChanged;
            viewModel.SwitchGroupRoundCompleted += InlineGroupRoundCompleted;
            new InlineSubscription(() =>
            {
                profiles.CollectionChanged -= InlineProfilesChanged;
                StopWatchingCountries();
                viewModel.ListFilterIds = null;
                InlineGroupStore.Instance.Changed -= InlineGroupStoreChanged;
                CompactShellViewModel.Instance.PropertyChanged -= InlineRunningChanged;
                viewModel.SwitchGroupRoundCompleted -= InlineGroupRoundCompleted;
            }).DisposeWith(disposables);
            _ = ReloadInlineGroupsAsync();
        });
    }

    private void InlineProfilesChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        // Let the shared refresh finish choosing its initial real row before projecting it.
        var version = ++_inlineRowsVersion;
        Dispatcher.UIThread.Post(() =>
        {
            if (version == _inlineRowsVersion) RebuildInlineRows();
        });
    }

    private void InlineGroupRoundCompleted() => RebuildInlineRows();

    private void RecordInlineSort(string column)
    {
        _inlineSortColumn = column;
        _inlineSortAscending = _inlineSortDirections.GetValueOrDefault(column, true);
        _inlineSortDirections[column] = !_inlineSortAscending;
        lstProfiles.Classes.Set("countryAsc", SortingByCountry && _inlineSortAscending);
        lstProfiles.Classes.Set("countryDesc", SortingByCountry && !_inlineSortAscending);
    }

    private void InlineRunningChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is not (nameof(CompactShellViewModel.RunningProfileId) or nameof(CompactShellViewModel.RunningGroupId))) return;
        RefreshInlineRowAppearance();
        InlineRowsChanged?.Invoke();
    }

    private void InlineGroupStoreChanged() => Dispatcher.UIThread.Post(async () => await ReloadInlineGroupsAsync());

    private async Task ReloadInlineGroupsAsync()
    {
        var version = ++_inlineLoadVersion;
        var groups = await InlineGroupStore.Instance.LoadAsync();
        if (version != _inlineLoadVersion) return;
        var profiles = await AppManager.Instance.ProfileItems(string.Empty) ?? [];
        var pins = await InlineGroupStore.Instance.LoadPinsAsync();
        var metadata = await ProfileExManager.Instance.GetProfileExs();
        if (version != _inlineLoadVersion) return;
        _inlineGroups = groups;
        _pins = pins;
        _inlineRowTints.Clear();
        foreach (var hex in groups.Select(group => group.Color).OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (Color.TryParse(hex, out var color))
                _inlineRowTints[hex] = new Avalonia.Media.Immutable.ImmutableSolidColorBrush(color, 0.03);
        }
        _routeCountries.Clear();
        foreach (var item in metadata)
            if (!string.IsNullOrEmpty(item.IpInfo)) _routeCountries[item.IndexId] = item.IpInfo;
        _inlineProfiles.Clear();
        _explicitChains.Clear();
        var ordinary = profiles.Where(ServiceLib.Handler.Builder.TwoHopProxyChain.IsOrdinaryMember)
            .Select(p => p.IndexId).ToHashSet();
        foreach (var profile in profiles)
        {
            _inlineProfiles[profile.IndexId] = (profile.Remarks, profile.ConfigType.IsComplexType() ? null : profile.Address);
            if (profile.ConfigType != EConfigType.ProxyChain) continue;
            var extra = profile.GetProtocolExtra();
            if (!string.IsNullOrEmpty(extra.SubChildItems)) continue;
            var members = Utils.String2List(extra.ChildItems);
            if (members is { Count: > 1 } && members.All(ordinary.Contains))
                _explicitChains[profile.IndexId] = members.ToArray();
        }
        RebuildInlineRows();
    }

    private void RefreshInlineRowAppearance()
    {
        var presenter = lstProfiles.GetVisualDescendants().OfType<DataGridRowsPresenter>().FirstOrDefault();
        if (presenter != null)
            foreach (var row in presenter.Children.OfType<DataGridRow>()) UpdateInlineRowAppearance(row);
    }

    private void UpdateInlineRowAppearance(DataGridRow row)
    {
        const string resource = "InlineGroupRowTint";
        var member = row.DataContext as ProfileItemModel;
        var header = member as ServerSectionHeader;
        var group = (header as InlineGroupHeader)?.Group ?? (member == null ? null : GetInlineGroupInfo(member.IndexId));
        row.Classes.Set("groupHeader", header != null);
        row.Classes.Set("countryHeader", header is CountryHeader);
        row.Classes.Set("collapsedGroup", header is InlineGroupHeader { IsCollapsed: true });
        row.Classes.Set("groupPinned", header is InlineGroupHeader && _pins.ContainsKey(header.IndexId));
        row.Classes.Set("proxyPinned", member != null && header == null && _pins.ContainsKey(ListPinItem.ProfileKey(member.IndexId)));
        var shell = CompactShellViewModel.Instance;
        row.Classes.Set("running", header == null && member != null && member.IndexId == shell.RunningProfileId);
        row.Classes.Set("connectedGroup", group != null && group.Id == shell.RunningGroupId);
        if (group?.Color is { } hex
            && _inlineRowTints.TryGetValue(hex, out var tint))
        {
            if (!row.Resources.TryGetValue(resource, out var previous) || !ReferenceEquals(previous, tint))
                row.Resources[resource] = tint;
            row.Classes.Set("inlineGroupColor", true);
        }
        else if (row.Classes.Remove("inlineGroupColor"))
        {
            row.Resources.Remove(resource);
        }
    }

    private void RebuildInlineRows() => RefreshInlineRows(latencyOnly: false);

    private void RefreshInlineRows(bool latencyOnly)
    {
        if (ViewModel == null) return;
        // Apply the measurement sort to the projection only. GroupBy preserves
        // that order within each country, and the original list stays intact.
        var source = new ServerListSource(ViewModel.ProfileItems, _inlineGroups, _pins,
            SortingByCountry ? "DelayVal" : InlineSortColumn, SortingByCountry || InlineSortAscending);
        var presentation = ProjectServers(source, ViewModel);
        // Latency labels are already bound. Leave the existing rows and cards
        // in place when a batch of results did not change any country's order.
        if (latencyOnly && presentation.Rows.Count == _inlineRows.Count &&
            presentation.Rows.Zip(_inlineRows).All(pair => ReferenceEquals(pair.First, pair.Second) ||
                pair.First is CountryHeader a && pair.Second is CountryHeader b && a.Code == b.Code &&
                a.IsCollapsed == b.IsCollapsed && a.MemberIds.SequenceEqual(b.MemberIds))) return;

        ++_inlineRowsVersion;
        var selected = lstProfiles.SelectedItems.OfType<ProfileItemModel>().Select(SelectionKey).ToHashSet();
        if (_inlineRows.Count == 0 && ViewModel.SelectedProfile != null)
            selected.Add(SelectionKey(ViewModel.SelectedProfile));
        _inlinePresentation = presentation;
        UpdateServerSummary();
        lstProfiles.Classes.Set("countryGroups", IsGroupingByCountry);
        _inlineGroupLabels.Clear();
        var hasVisibleGroups = _inlinePresentation.Rows.Any(row => row is ServerSectionHeader);
        var presenter = lstProfiles.GetVisualDescendants().OfType<DataGridRowsPresenter>().FirstOrDefault();
        var offset = presenter?.Offset;
        var autoScroll = lstProfiles.AutoScrollToSelectedItem;
        lstProfiles.AutoScrollToSelectedItem = false;
        _updatingInlineRows = true;
        try
        {
            _inlineRows.ReplaceRange(_inlinePresentation.Rows);
            lstProfiles.SelectedItems.Clear();
            foreach (var row in _inlineRows.Where(row => selected.Contains(SelectionKey(row))))
                lstProfiles.SelectedItems.Add(row);
        }
        finally
        {
            _updatingInlineRows = false;
            lstProfiles.UpdateLayout();
            if (presenter != null && offset.HasValue) presenter.Offset = offset.Value;
            lstProfiles.AutoScrollToSelectedItem = autoScroll;
        }
        SynchronizeInlineSelection();
        RefreshInlineRowAppearance();
        lstProfiles.CanUserReorderRows = _config.UiItem.EnableDragDropSort && !SortingByCountry && !hasVisibleGroups && _countryFilter.Count == 0
            && !_inlineRows.Any(row => _pins.ContainsKey(ListPinItem.ProfileKey(row.IndexId)));
        InlineRowsChanged?.Invoke();
    }

    private static string SelectionKey(ProfileItemModel row) =>
        row is ServerSectionHeader ? row.IndexId : ListPinItem.ProfileKey(row.IndexId);

    private IEnumerable<ProfileItemModel> SelectedRealProfiles() =>
        lstProfiles.SelectedItems.OfType<ProfileItemModel>().Where(row => row is not ServerSectionHeader);

    private void SynchronizeInlineSelection()
    {
        if (_updatingInlineRows || ViewModel == null) return;
        ViewModel.SelectedProfiles = SelectedRealProfiles().ToList();
        ViewModel.SelectedProfile = lstProfiles.SelectedItem is ProfileItemModel row and not ServerSectionHeader ? row : ViewModel.SelectedProfiles.FirstOrDefault();
    }

    private List<string> SelectedInlineProfileIds() => SelectedRealProfiles()
        .Select(profile => profile.IndexId).Where(id => !string.IsNullOrEmpty(id)).Distinct().ToList();

    private string InlineGroupDisplayName(InlineGroup group)
    {
        if (!string.IsNullOrWhiteSpace(group.Name)) return group.Name;
        var representative = _inlinePresentation.Rows.OfType<InlineGroupHeader>().FirstOrDefault(row => row.Group.Id == group.Id)?.Remarks;
        representative ??= group.MemberIds.Select(FindInlineProfileName).FirstOrDefault(name => name != null);
        if (representative == null) return InlineGroupStrings.Unnamed;
        return representative.Replace('\r', ' ').Replace('\n', ' ');
    }

    internal string? GetInlineGroupDisplayName(string groupId)
    {
        if (_inlineGroupLabels.TryGetValue(groupId, out var label)) return label;
        var group = _inlineGroups.Find(group => group.Id == groupId);
        if (group == null) return null;
        return _inlineGroupLabels[groupId] = InlineGroupDisplayName(group);
    }

    private static TextBlock InlineGroupMenuLabel(string text) => new()
    {
        Text = text, MaxWidth = 320, TextTrimming = TextTrimming.CharacterEllipsis
    };

    private async Task CreateInlineGroupAsync()
    {
        var selected = SelectedInlineProfileIds();
        if (selected.Count == 0) return;
        await InlineGroupStore.Instance.CreateAsync(selected);
    }

    private InlineGroup? SelectedInlineGroup()
    {
        // Ungroup dissolves one saved group. Never infer a target from a country or mixed selection.
        InlineGroup? target = null;
        foreach (var row in lstProfiles.SelectedItems.OfType<ProfileItemModel>())
        {
            var group = row is InlineGroupHeader header ? header.Group : GetInlineGroupInfo(row.IndexId);
            if (group == null || (target != null && target.Id != group.Id)) return null;
            target = group;
        }
        return target;
    }

    private async void InlineGroupKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.G && e.KeyModifiers == KeyModifiers.Control)
        {
            e.Handled = true;
            await CreateInlineGroupAsync();
            return;
        }
        if (UngroupGesture.Matches(e))
        {
            e.Handled = true;
            if (IsGroupingByCountry) return;
            var group = sender == tileScroll && (e.Source as Control)?.DataContext is InlineGroupHeader tile
                ? tile.Group : SelectedInlineGroup();
            if (group != null) await InlineGroupStore.Instance.DissolveAsync(group.Id);
            return;
        }
        if (sender == tileScroll) return;
        if (lstProfiles.SelectedItem is CountryHeader country && e.KeyModifiers == KeyModifiers.None
            && e.Key is Key.Enter or Key.Space or Key.Left or Key.Right)
        {
            e.Handled = true;
            if (e.Key is Key.Enter or Key.Space || (e.Key == Key.Right) == country.IsCollapsed)
                await ToggleSectionAsync(country);
            return;
        }
        if (lstProfiles.SelectedItem is InlineGroupHeader selectedHeader
            && (e.Key == Key.Apps || (e.Key == Key.F10 && e.KeyModifiers == KeyModifiers.Shift)))
        {
            e.Handled = true;
            OpenInlineGroupMenu(selectedHeader, lstProfiles);
            return;
        }
        if (e.Key == Key.Enter && e.KeyModifiers == KeyModifiers.None && lstProfiles.SelectedItem is ProfileItemModel row
            && (e.Source as Visual)?.FindAncestorOfType<Button>(includeSelf: true) == null)
        {
            e.Handled = true;
            if (row is InlineGroupHeader saved) await ConnectInlineGroupAsync(saved.Group);
            else if (IsPickingRoute) await PickRouteMemberAsync(row);
            else if (ViewModel != null) await ViewModel.SetDefaultServer(row.IndexId);
            return;
        }
    }

    private async Task ConnectInlineGroupAsync(InlineGroup group)
    {
        if (TopLevel.GetTopLevel(this) is MainWindow { ViewModel: { } main })
            await main.ConnectSwitchGroupAsync(group.Id);
    }

    internal async Task ToggleInlineGroupAsync(InlineGroup group)
    {
        group.IsCollapsed = !group.IsCollapsed;
        await InlineGroupStore.Instance.UpdateAsync(group);
    }

    private async void Pin_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is not Button { DataContext: ProfileItemModel profile } button) return;
        e.Handled = true;
        if (profile is CountryHeader) return;
        var isGroup = profile is InlineGroupHeader;
        if (isGroup != button.Classes.Contains("groupPin")) return;
        var id = profile is InlineGroupHeader header ? header.Group.Id : profile.IndexId;
        var key = isGroup ? ListPinItem.GroupKey(id) : ListPinItem.ProfileKey(id);
        try
        {
            await InlineGroupStore.Instance.SetPinnedAsync(id, isGroup, !_pins.ContainsKey(key));
            await ReloadInlineGroupsAsync();
        }
        catch (Exception ex)
        {
            Logging.SaveLog(_tag, ex);
            NoticeManager.Instance.SendMessage(ex.Message);
        }
    }

    private void PopulateInlineMembershipMenu()
    {
        var ids = SelectedInlineProfileIds();
        _createInlineGroupMenu.IsEnabled = ids.Count > 0;
        _removeInlineGroupMenu.IsVisible = ids.Any(id => _inlineGroups.Any(group => group.MemberIds.Contains(id)));
        _addInlineGroupMenu.Items.Clear();
        foreach (var group in _inlineGroups)
        {
            var id = group.Id;
            var entry = new MenuItem { Header = InlineGroupMenuLabel(InlineGroupDisplayName(group)) };
            entry.Click += async (_, _) => await InlineGroupStore.Instance.MoveMembersAsync(id, SelectedInlineProfileIds());
            _addInlineGroupMenu.Items.Add(entry);
        }
        _addInlineGroupMenu.IsEnabled = ids.Count > 0 && _inlineGroups.Count > 0;
        _inlineGroupActionsMenu.Items.Clear();
        var selectedGroup = ids.Count == 1
            ? GetInlineGroupInfo(ids[0]) ?? _inlineGroups.Find(group => group.MemberIds.Contains(ids[0]))
            : null;
        _inlineGroupActionsMenu.IsVisible = selectedGroup != null;
        if (selectedGroup != null)
        {
            var actions = BuildInlineGroupMenu(selectedGroup);
            var items = actions.Items.Cast<object>().ToList();
            actions.Items.Clear();
            foreach (var item in items) _inlineGroupActionsMenu.Items.Add(item);
        }
    }

    private void InlineGroupPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (e.Source is not Visual visual) return;
        var row = visual.FindAncestorOfType<DataGridRow>(includeSelf: true);
        if (row?.DataContext is not ProfileItemModel profile) return;
        var point = e.GetCurrentPoint(lstProfiles);
        if (!point.Properties.IsRightButtonPressed) return;
        if (profile is not ServerSectionHeader header)
        {
            if (!lstProfiles.SelectedItems.Contains(profile)) lstProfiles.SelectedItem = profile;
            return;
        }
        // The menu opens from the context request that follows the release.
        e.Handled = true;
        lstProfiles.SelectedItem = header;
    }

    private void InlineGroupContextRequested(object? sender, ContextRequestedEventArgs e)
    {
        var row = (e.Source as Visual)?.FindAncestorOfType<DataGridRow>(includeSelf: true);
        var header = row != null ? row.DataContext as ServerSectionHeader
            : e.TryGetPosition(lstProfiles, out _) ? null : lstProfiles.SelectedItem as ServerSectionHeader;
        if (header == null) return;
        // Handling the request keeps the shared server menu from opening as well.
        e.Handled = true;
        if (header is InlineGroupHeader saved && _openInlineGroupMenu is not { IsOpen: true })
            OpenInlineGroupMenu(saved, (Control?)row ?? lstProfiles);
    }

    private void OpenInlineGroupMenu(InlineGroupHeader header, Control target)
    {
        lstProfiles.ContextMenu?.Close();
        _openInlineGroupMenu?.Close();
        lstProfiles.SelectedItem = header;
        var menu = BuildInlineGroupMenu(header.Group, true);
        menu.Closed += (_, _) =>
        {
            if (ReferenceEquals(_openInlineGroupMenu, menu)) _openInlineGroupMenu = null;
        };
        _openInlineGroupMenu = menu;
        menu.Open(target);
    }

    private ContextMenu BuildInlineGroupMenu(InlineGroup group, bool headerMenu = false)
    {
        var menu = new ContextMenu { FlowDirection = lstProfiles.ContextMenu!.FlowDirection };
        MenuItem Add(string text, Func<Task> action)
        {
            var item = new MenuItem { Header = text };
            item.Click += async (_, _) => await action();
            menu.Items.Add(item);
            return item;
        }
        var connect = Add(InlineGroupStrings.Connect, () => ConnectInlineGroupAsync(group));
        connect.IsEnabled = !_config.TunModeItem.EnableTun;
        var settings = Add(InlineGroupStrings.Settings, async () =>
        {
            if (TopLevel.GetTopLevel(this) is Window owner)
                await new SwitchGroupSettingsWindow().ShowDialog(owner);
        });
        menu.Items.Add(new Separator());
        Add(group.IsCollapsed ? InlineGroupStrings.Expand : InlineGroupStrings.Collapse, async () =>
        {
            group.IsCollapsed = !group.IsCollapsed;
            await InlineGroupStore.Instance.UpdateAsync(group);
        });
        var rename = Add(InlineGroupStrings.Rename, async () =>
        {
            if (TopLevel.GetTopLevel(this) is Window owner)
            {
                var name = await InlineGroupDialogs.RenameAsync(owner, group.Name);
                if (name != null) { group.Name = name; await InlineGroupStore.Instance.UpdateAsync(group); }
            }
        });
        var colors = new MenuItem { Header = InlineGroupStrings.Color };
        foreach (var (hex, name) in InlineGroupStrings.ColorChoices)
        {
            var entry = new MenuItem { Header = name, ToggleType = MenuItemToggleType.Radio,
                IsChecked = string.Equals(group.Color, hex, StringComparison.OrdinalIgnoreCase) };
            if (hex != null) entry.Icon = new Border { Width = 12, Height = 12, CornerRadius = new CornerRadius(3), Background = SolidColorBrush.Parse(hex) };
            entry.Click += async (_, _) => { group.Color = hex; await InlineGroupStore.Instance.UpdateAsync(group); };
            colors.Items.Add(entry);
        }
        menu.Items.Add(colors);
        var members = Add(InlineGroupStrings.AddMembers, async () =>
        {
            if (TopLevel.GetTopLevel(this) is not Window owner) return;
            var profiles = await AppManager.Instance.ProfileItems(string.Empty) ?? [];
            var chosen = await InlineGroupDialogs.PickMembersAsync(owner, profiles, group.MemberIds);
            if (chosen is { Count: > 0 }) await InlineGroupStore.Instance.MoveMembersAsync(group.Id, chosen);
        });
        var ids = SelectedInlineProfileIds().Where(group.MemberIds.Contains).ToList();
        if (!headerMenu && ids.Count > 0)
            Add(InlineGroupStrings.Remove, async () => await InlineGroupStore.Instance.MoveMembersAsync(null, ids));
        menu.Items.Add(new Separator());
        var unavailableIds = group.MemberIds.Where(id => !_inlineProfiles.ContainsKey(id)).ToList();
        if (unavailableIds.Count > 0)
        {
            menu.Items.Add(new MenuItem { Header = InlineGroupStrings.Unavailable(unavailableIds.Count), IsEnabled = false });
            Add(InlineGroupStrings.RemoveUnavailable, async () =>
                await InlineGroupStore.Instance.MoveMembersAsync(null, unavailableIds));
        }
        Add(InlineGroupStrings.Dissolve, async () => await InlineGroupStore.Instance.DissolveAsync(group.Id))
            .InputGesture = UngroupGesture;
        if (headerMenu)
        {
            var panel = new UniformGrid { Rows = 1, Columns = 4, Margin = new Thickness(4, 0, 4, 3) };
            var strip = new MenuItem { Header = panel, Template = menuQuickActions.Template };
            strip.KeyDown += QuickActions_KeyDown;
            this.TryFindResource("ShellMenuAction", out var actionTheme);
            foreach (var (item, glyph, label) in new[] {
                (connect, "SemiIconPlay", ShellStrings.MenuConnect), (rename, "SemiIconEditStroked", ShellStrings.MenuRename),
                (members, "SemiIconPlus", ShellStrings.MenuAddMembers), (settings, "SemiIconSettingStroked", ShellStrings.MenuSettings) })
            {
                menu.Items.Remove(item);
                var icon = new PathIcon { Width = 14, Height = 14 };
                if (this.TryFindResource(glyph, out var resource)) icon.Data = resource as Geometry;
                var stack = new StackPanel { Spacing = 6.5 };
                stack.Children.Add(icon);
                stack.Children.Add(new TextBlock { Text = label, Classes = { "menuActionCaption" }, HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Center });
                var button = new Button { Content = stack, Theme = actionTheme as ControlTheme, MinWidth = 68,
                    Padding = new Thickness(5), Background = Brushes.Transparent, IsEnabled = item.IsEnabled };
                Avalonia.Automation.AutomationProperties.SetName(button, label);
                ToolTip.SetTip(button, item.Header);
                button.Click += (_, e) =>
                {
                    menu.Close();
                    item.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                    e.Handled = true;
                };
                panel.Children.Add(button);
            }
            menu.Items.Insert(0, strip);
        }
        return menu;
    }

    private void ManageInlineGroups_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is not Control anchor) return;
        var menu = new MenuFlyout();
        foreach (var group in _inlineGroups)
        {
            var entry = new MenuItem { Header = InlineGroupMenuLabel(InlineGroupDisplayName(group)
                + " · " + InlineGroupStrings.GroupCount(group.MemberIds.Count)) };
            var actions = BuildInlineGroupMenu(group);
            var children = actions.Items.Cast<object>().ToList();
            actions.Items.Clear();
            foreach (var child in children) entry.Items.Add(child);
            menu.Items.Add(entry);
        }
        if (menu.Items.Count == 0)
            menu.Items.Add(new MenuItem { Header = InlineGroupStrings.GroupSelection + " · Ctrl+G", IsEnabled = false });
        menu.ShowAt(anchor);
    }
}
