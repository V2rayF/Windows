using Avalonia.Controls.DataGridDragDrop;
using Avalonia.Controls.Primitives;
using Avalonia.VisualTree;
using DialogHostAvalonia;
using v2rayN.Desktop.Common;
using ServiceLib.Handler.Builder;
using v2rayN.Desktop.ViewModels;

namespace v2rayN.Desktop.Views;

public partial class ProfilesView : ReactiveUserControl<ProfilesViewModel>
{
    private static Config _config;
    private static readonly string _tag = "ProfilesView";
    private bool _isDndRegistered = false;
    private bool _resizingColumns;
    private readonly SemaphoreSlim _sortSemaphore = new(1, 1);
    private SortScrollState? _sortScroll;
    private readonly DispatcherTimer _searchTimer = new() { Interval = TimeSpan.FromMilliseconds(250) };

    private sealed class SortScrollState(DataGridRowsPresenter presenter, Vector offset, bool autoScroll)
    {
        public DataGridRowsPresenter Presenter { get; } = presenter;
        public Vector Offset { get; } = offset;
        public bool AutoScroll { get; } = autoScroll;
        public TaskCompletionSource<bool> Completed { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }

    public ProfilesView()
    {
        InitializeComponent();
        _countryReveal = new(this, RenderCountryBar);
        _searchReveal = new(this, RenderSearch);
        if (CultureInfo.CurrentUICulture.TextInfo.IsRightToLeft)
            txtServerHeading.FlowDirection = FlowDirection.RightToLeft;

        _config = AppManager.Instance.Config;
        InitializeInlineGroups();
        InitializeRoute();
        columnChooser.DataGrid = lstProfiles;
        foreach (var column in lstProfiles.Columns)
        {
            column.PropertyChanged += (_, e) =>
            {
                if (e.Property == DataGridColumn.WidthProperty || e.Property == DataGridColumn.IsVisibleProperty)
                {
                    UpdateHorizontalScrollBar();
                }
            };
        }

        menuSelectAll.Click += menuSelectAll_Click;
        btnAutofitColumnWidth.Click += BtnAutofitColumnWidth_Click;
        // At the 880-unit minimum, leave room for a full subscription tab and both arrows.
        void FitSearch()
        {
            var width = serverBar.Bounds.Width;
            txtServerFilter.MaxWidth = lstGroup.IsVisible
                ? Math.Clamp(124 + (width - 880), 124, 224)
                : width < 960 ? 180 : 224;
            if (_searchReveal.Progress > 0) RenderSearch(_searchReveal.Progress);
        }
        serverBar.SizeChanged += (_, _) => FitSearch();
        lstGroup.PropertyChanged += (_, e) => { if (e.Property == IsVisibleProperty) FitSearch(); };
        txtServerFilter.KeyDown += TxtServerFilter_KeyDown;
        txtServerFilter.TextChanged += (_, _) =>
        {
            _searchTimer.Stop();
            UpdateSearchIndicator();
            if (txtServerFilter.Text.IsNotEmpty()) _searchTimer.Start();
        };
        _searchTimer.Tick += async (_, _) =>
        {
            _searchTimer.Stop();
            if (ViewModel != null)
            {
                await ViewModel.RefreshServers();
            }
        };
        Window? searchWindow = null;
        AttachedToVisualTree += (_, _) =>
        {
            if (TopLevel.GetTopLevel(this) is not Window window) return;
            searchWindow = window;
            window.AddHandler(PointerPressedEvent, SearchWindowPointerPressed, RoutingStrategies.Tunnel, handledEventsToo: true);
            window.Deactivated += SearchWindowDeactivated;
        };
        DetachedFromVisualTree += (_, _) =>
        {
            if (searchWindow is { } window)
            {
                window.RemoveHandler(PointerPressedEvent, SearchWindowPointerPressed);
                window.Deactivated -= SearchWindowDeactivated;
                searchWindow = null;
            }
            _searchReveal.Finish();
            _countryReveal.Finish();
            _searchTimer.Stop();
            if (_sortScroll is { } state)
            {
                FinishSortScroll(state);
            }
        };
        lstProfiles.KeyDown += LstProfiles_KeyDown;
        lstProfiles.SelectionChanged += lstProfiles_SelectionChanged;
        lstProfiles.DoubleTapped += LstProfiles_DoubleTapped;
        lstProfiles.Sorting += LstProfiles_Sorting;
        lstProfiles.AddHandler(PointerPressedEvent, LstProfiles_HeaderPointerPressed, RoutingStrategies.Tunnel);
        lstProfiles.AddHandler(PointerReleasedEvent, LstProfiles_HeaderPointerReleased, RoutingStrategies.Tunnel);
        if (lstProfiles.ContextMenu is { } contextMenu)
        {
            if (CultureInfo.CurrentUICulture.TextInfo.IsRightToLeft)
                contextMenu.FlowDirection = FlowDirection.RightToLeft;
            contextMenu.Opened += (_, _) =>
            {
                var count = SelectedRealProfiles().Count();
                menuSetDefaultServer.IsEnabled = menuEditServer.IsEnabled = count == 1;
                menuTests.Header = count > 1 ? $"{ShellStrings.Tests} ({count})" : ShellStrings.Tests;
                menuRemoveServer.Header = count > 1 ? $"{ShellStrings.DeleteProxies} ({count})" : ShellStrings.DeleteProxy;
                menuConnectVia.IsEnabled = count == 1 && ViewModel?.SelectedProfile is { } selected
                    && selected.ConfigType is not (EConfigType.Custom or EConfigType.Outbound)
                    && !selected.ConfigType.IsGroupType();
            };
            contextMenu.Closed += (_, _) =>
            {
                contextMenu.PlacementTarget = null;
                contextMenu.Placement = PlacementMode.Pointer;
            };
        }

        this.WhenActivated(disposables =>
        {
            this.Bind(ViewModel, vm => vm.SelectedSub, v => v.lstGroup.SelectedItem).DisposeWith(disposables);
            this.Bind(ViewModel, vm => vm.ServerFilter, v => v.txtServerFilter.Text).DisposeWith(disposables);
            this.BindCommand(ViewModel, vm => vm.AddSubCmd, v => v.btnAddSub).DisposeWith(disposables);
            this.BindCommand(ViewModel, vm => vm.EditSubCmd, v => v.btnEditSub).DisposeWith(disposables);
            this.BindCommand(ViewModel, vm => vm.DeleteSubCmd, v => v.menuSubDelete).DisposeWith(disposables);
            this.BindCommand(ViewModel, vm => vm.FastRealPingCmd, v => v.btnTestLatency).DisposeWith(disposables);
            this.WhenAnyValue(v => v.ViewModel.ProfileItems.Count, v => v.ViewModel.ServerFilter, v => v.ViewModel.SelectedSub)
                .ObserveOn(RxSchedulers.MainThreadScheduler)
                .Subscribe(_ => UpdateServerSummary())
                .DisposeWith(disposables);

            //servers delete
            this.BindCommand(ViewModel, vm => vm.EditServerCmd, v => v.menuEditServer).DisposeWith(disposables);
            this.BindCommand(ViewModel, vm => vm.RemoveServerCmd, v => v.menuRemoveServer).DisposeWith(disposables);
            this.BindCommand(ViewModel, vm => vm.RemoveDuplicateServerCmd, v => v.menuRemoveDuplicateServer).DisposeWith(disposables);
            this.BindCommand(ViewModel, vm => vm.CopyServerCmd, v => v.menuCopyServer).DisposeWith(disposables);
            this.BindCommand(ViewModel, vm => vm.SetDefaultServerCmd, v => v.menuSetDefaultServer).DisposeWith(disposables);
            this.BindCommand(ViewModel, vm => vm.ShareServerCmd, v => v.menuShareServer).DisposeWith(disposables);
            this.BindCommand(ViewModel, vm => vm.GenGroupAllServerCmd, v => v.menuGenGroupAllServer).DisposeWith(disposables);
            this.BindCommand(ViewModel, vm => vm.GenGroupRegionServerCmd, v => v.menuGenGroupRegionServer).DisposeWith(disposables);

            //servers move
            this.BindCommand(ViewModel, vm => vm.MoveTopCmd, v => v.menuMoveTop).DisposeWith(disposables);
            this.BindCommand(ViewModel, vm => vm.MoveUpCmd, v => v.menuMoveUp).DisposeWith(disposables);
            this.BindCommand(ViewModel, vm => vm.MoveDownCmd, v => v.menuMoveDown).DisposeWith(disposables);
            this.BindCommand(ViewModel, vm => vm.MoveBottomCmd, v => v.menuMoveBottom).DisposeWith(disposables);

            //servers ping
            this.BindCommand(ViewModel, vm => vm.MixedTestServerCmd, v => v.menuMixedTestServer).DisposeWith(disposables);
            this.BindCommand(ViewModel, vm => vm.TcpingServerCmd, v => v.menuTcpingServer).DisposeWith(disposables);
            this.BindCommand(ViewModel, vm => vm.RealPingServerCmd, v => v.menuRealPingServer).DisposeWith(disposables);
            this.BindCommand(ViewModel, vm => vm.UdpTestServerCmd, v => v.menuUdpTestServer).DisposeWith(disposables);
            this.BindCommand(ViewModel, vm => vm.SpeedServerCmd, v => v.menuSpeedServer).DisposeWith(disposables);
            this.BindCommand(ViewModel, vm => vm.RemoveInvalidServerResultCmd, v => v.menuRemoveInvalidServerResult).DisposeWith(disposables);
            this.BindCommand(ViewModel, vm => vm.FastRealPingCmd, v => v.btnFastRealPing).DisposeWith(disposables);

            //servers export
            this.BindCommand(ViewModel, vm => vm.Export2ClientConfigCmd, v => v.menuExport2ClientConfig).DisposeWith(disposables);
            this.BindCommand(ViewModel, vm => vm.Export2ClientConfigClipboardCmd, v => v.menuExport2ClientConfigClipboard).DisposeWith(disposables);
            this.BindCommand(ViewModel, vm => vm.Export2ShareUrlCmd, v => v.menuExport2ShareUrl).DisposeWith(disposables);
            this.BindCommand(ViewModel, vm => vm.Export2ShareUrlBase64Cmd, v => v.menuExport2ShareUrlBase64).DisposeWith(disposables);
            this.BindCommand(ViewModel, vm => vm.Export2InnerUriCmd, v => v.menuExport2InnerUri).DisposeWith(disposables);

            if (_config.UiItem.EnableDragDropSort && !_isDndRegistered)
            {
                lstProfiles.CanUserReorderRows = _countryFilter.Count == 0;
                lstProfiles.HeadersVisibility = DataGridHeadersVisibility.All;
                lstProfiles.RowDragHandle = DataGridRowDragHandle.RowHeader;
                lstProfiles.RowDragHandleVisible = true;
                var rowDragDropOptions = new DataGridRowDragDropOptions()
                {
                    AllowedEffects = DragDropEffects.Move,
                    DragSelectedRows = true,
                    SuppressSelectionDragFromDragHandle = true,
                };
                lstProfiles.RowDragDropOptions = rowDragDropOptions;
                lstProfiles.RowDropHandler = new ProfileRowDropHandler(ViewModel);
                _isDndRegistered = true;
            }

            ViewModel.ShowYesNoInteraction.RegisterHandler(async interaction =>
            {
                var message = interaction.Input;
                var result = await UI.ShowYesNo(message);
                interaction.SetOutput(result == ButtonResult.Yes);
            }).DisposeWith(disposables);

            ViewModel.SaveFileDialogInteraction.RegisterHandler(async interaction =>
            {
                var viewModel = ViewModel;
                if (viewModel is null)
                {
                    interaction.SetOutput(false);
                    return;
                }
                var profileItem = interaction.Input;
                var fileName = await UI.SaveFileDialog("");
                if (fileName.IsNullOrEmpty())
                {
                    interaction.SetOutput(false);
                    return;
                }
                await viewModel.Export2ClientConfigResult(fileName, profileItem);
                interaction.SetOutput(true);
            }).DisposeWith(disposables);

            ViewModel.SetClipboardDataInteraction.RegisterHandler(async interaction =>
            {
                var strData = interaction.Input;
                await AvaUtils.SetClipboardData(this, strData);
                interaction.SetOutput(RxVoid.Default);
            }).DisposeWith(disposables);

            ViewModel.ProfilesFocusInteraction.RegisterHandler(interaction =>
            {
                if (!lstGroup.IsKeyboardFocusWithin)
                {
                    lstProfiles.Focus();
                }
                interaction.SetOutput(RxVoid.Default);
            }).DisposeWith(disposables);

            ViewModel.ShareServerInteraction.RegisterHandler(async interaction =>
            {
                var url = interaction.Input;
                if (url.IsNullOrEmpty())
                {
                    interaction.SetOutput(RxVoid.Default);
                    return;
                }
                await ShareServer(url);
                interaction.SetOutput(RxVoid.Default);
            }).DisposeWith(disposables);

            ViewModel.DispatcherRefreshServersBizInteraction.RegisterHandler(interaction =>
            {
                if (_sortScroll != null && Dispatcher.UIThread.CheckAccess())
                {
                    RefreshServersBiz();
                }
                else
                {
                    Dispatcher.UIThread.Post(RefreshServersBiz, DispatcherPriority.Default);
                }
                interaction.SetOutput(RxVoid.Default);
            }).DisposeWith(disposables);

            ViewModel.AdjustMainLvColWidthInteraction.RegisterHandler(interaction =>
            {
                //AutofitColumnWidth();
                interaction.SetOutput(RxVoid.Default);
            }).DisposeWith(disposables);

            AppEvents.AppExitRequested
              .AsObservable()
              .ObserveOn(RxSchedulers.MainThreadScheduler)
              .Subscribe(_ => StorageUI())
              .DisposeWith(disposables);
        });

        RestoreUI();
        UpdateHorizontalScrollBar();
    }

    private async void LstProfiles_Sorting(object? sender, DataGridColumnEventArgs e)
    {
        e.Handled = true;
        // The country is derived from measurements and names. Sort only the
        // displayed rows, without saving a database order or toggling grouping.
        if (e.Column?.Tag is "Country")
        {
            RecordInlineSort("Country");
            RebuildInlineRows();
            return;
        }
        await _sortSemaphore.WaitAsync();
        SortScrollState? state = null;
        try
        {
            if (ViewModel == null || e.Column?.Tag?.ToString() is not { } columnName)
            {
                return;
            }
            if (ViewModel.ProfileItems.Count > 0) RecordInlineSort(columnName);
            var presenter = lstProfiles.GetVisualDescendants().OfType<DataGridRowsPresenter>().FirstOrDefault();
            if (presenter == null || ViewModel.ProfileItems.Count == 0)
            {
                await ViewModel.SortServer(columnName);
                return;
            }
            state = new SortScrollState(presenter, presenter.Offset, lstProfiles.AutoScrollToSelectedItem);
            _sortScroll = state;
            lstProfiles.AutoScrollToSelectedItem = false;
            var refreshRequested = false;
            using var refreshSubscription = ViewModel.RefreshServersRequested.AsObservable().Subscribe(_ => refreshRequested = true);
            await ViewModel.SortServer(columnName);
            // SortServer queues the refresh; it does not await the refreshed rows.
            if (refreshRequested)
            {
                await state.Completed.Task;
            }
        }
        finally
        {
            if (state != null)
            {
                FinishSortScroll(state);
            }
            _sortSemaphore.Release();
            e.Handled = false;
        }
    }

    private void FinishSortScroll(SortScrollState state)
    {
        if (!ReferenceEquals(_sortScroll, state))
        {
            return;
        }
        _sortScroll = null;
        lstProfiles.AutoScrollToSelectedItem = state.AutoScroll;
        state.Completed.TrySetResult(true);
    }

    #region Event

    public async Task ShareServer(string url)
    {
        if (url.IsNullOrEmpty())
        {
            return;
        }

        var dialog = new QrcodeView(url);
        await DialogHost.Show(dialog);
    }

    public void RefreshServersBiz()
    {
        RebuildInlineRows();
        if (_sortScroll is { } state)
        {
            lstProfiles.UpdateLayout();
            state.Presenter.Offset = state.Offset;
            // Keep selection-driven scrolling disabled until bindings and layout settle.
            Dispatcher.UIThread.Post(() =>
            {
                if (!ReferenceEquals(_sortScroll, state))
                {
                    return;
                }
                try
                {
                    lstProfiles.UpdateLayout();
                    state.Presenter.Offset = state.Offset;
                }
                finally
                {
                    FinishSortScroll(state);
                }
            }, DispatcherPriority.Loaded);
            return;
        }
        if (lstProfiles.SelectedIndex >= 0)
        {
            lstProfiles.ScrollIntoView(lstProfiles.SelectedItem, null);
        }
    }

    private void lstProfiles_SelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        SynchronizeInlineSelection();
    }

    private void QuickAction_Click(object? sender, RoutedEventArgs e)
    {
        lstProfiles.ContextMenu?.Close();
    }

    private void QuickActions_KeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key is not (Key.Left or Key.Right or Key.Enter or Key.Space)) return;
        if (sender is not MenuItem { Header: Panel panel }) return;
        var buttons = panel.Children.OfType<Button>().Where(b => b.IsEffectivelyEnabled).ToArray();
        if (buttons.Length == 0) return;
        var index = Array.FindIndex(buttons, b => b.IsKeyboardFocusWithin);
        if (index >= 0 && e.Key is Key.Enter or Key.Space) return;
        var forward = (e.Key == Key.Right) == (panel.FlowDirection == FlowDirection.LeftToRight);
        var next = index < 0 ? 0 : (index + (forward ? 1 : -1) + buttons.Length) % buttons.Length;
        buttons[next].Focus(NavigationMethod.Directional);
        e.Handled = true;
    }

    private async void LstProfiles_DoubleTapped(object? sender, TappedEventArgs e)
    {
        if (e.Source is not Visual source
            || source.FindAncestorOfType<Button>(includeSelf: true) != null
            || source.FindAncestorOfType<DataGridRow>(includeSelf: true)?.DataContext is not ProfileItemModel profile)
            return;

        if (profile is ServerSectionHeader header)
        {
            e.Handled = true;
            await ToggleSectionAsync(header);
            return;
        }

        if (_applyingRoute || IsPickingRoute) return;
        if (_config.UiItem.DoubleClick2Activate || RouteHost?.CurrentRoute != null)
        {
            ViewModel?.SetDefaultServer();
        }
        else
        {
            ViewModel?.EditServerAsync();
        }
    }

    //private void LstProfiles_ColumnHeader_Click(object? sender, RoutedEventArgs e)
    //{
    //    var colHeader = sender as DataGridColumnHeader;
    //    if (colHeader == null || colHeader.TabIndex < 0 || colHeader.Column == null)
    //    {
    //        return;
    //    }

    //    var colName = ((MyDGTextColumn)colHeader.Column).ExName;
    //    ViewModel?.SortServer(colName);
    //}

    private void menuSelectAll_Click(object? sender, RoutedEventArgs e)
    {
        lstProfiles.SelectAll();
    }

    private void LstProfiles_KeyDown(object? sender, KeyEventArgs e)
    {
        if (lstProfiles.SelectedItem is ServerSectionHeader && !SelectedRealProfiles().Any()
            && !(e.Key == Key.A && e.KeyModifiers is KeyModifiers.Control or KeyModifiers.Meta)
            && e.Key != Key.Escape) return;
        if (e.KeyModifiers is KeyModifiers.Control or KeyModifiers.Meta)
        {
            switch (e.Key)
            {
                case Key.A:
                    menuSelectAll_Click(null, null);
                    break;

                case Key.C:
                    ViewModel?.Export2ShareUrlAsync(false);
                    break;

                case Key.D:
                    ViewModel?.EditServerAsync();
                    break;

                case Key.F:
                    ViewModel?.ShareServerAsync();
                    break;

                case Key.O:
                    ViewModel?.ServerSpeedtest(ESpeedActionType.Tcping);
                    break;

                case Key.R:
                    ViewModel?.ServerSpeedtest(ESpeedActionType.Realping);
                    break;

                case Key.T:
                    ViewModel?.ServerSpeedtest(ESpeedActionType.Speedtest);
                    break;

                case Key.E:
                    ViewModel?.ServerSpeedtest(ESpeedActionType.Mixedtest);
                    break;
            }
        }
        else
        {
            switch (e.Key)
            {
                case Key.Delete:
                case Key.Back:
                    ViewModel?.RemoveServerAsync();
                    break;

                case Key.T:
                    ViewModel?.MoveServer(EMove.Top);
                    break;

                case Key.U:
                    ViewModel?.MoveServer(EMove.Up);
                    break;

                case Key.D:
                    ViewModel?.MoveServer(EMove.Down);
                    break;

                case Key.B:
                    ViewModel?.MoveServer(EMove.Bottom);
                    break;

                case Key.Escape:
                    ViewModel?.ServerSpeedtestStop();
                    break;
            }
        }
    }

    private void BtnAutofitColumnWidth_Click(object? sender, RoutedEventArgs e)
    {
        AutofitColumnWidth();
    }

    private void LstProfiles_HeaderPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        _resizingColumns = false;
        var header = (e.Source as Visual)?.FindAncestorOfType<DataGridColumnHeader>(includeSelf: true);
        if (header == null || !e.GetCurrentPoint(header).Properties.IsLeftButtonPressed)
        {
            return;
        }
        var x = e.GetPosition(header).X;
        if (x > 6 && x < header.Bounds.Width - 6)
        {
            return;
        }

        // A manual resize should change one column without redistributing the width
        // of its neighbours through the Name column's initial star allocation.
        foreach (var column in lstProfiles.Columns.Where(c => c.IsVisible && c.Width.IsStar))
        {
            column.Width = new DataGridLength(column.ActualWidth, DataGridLengthUnitType.Pixel);
        }
        _resizingColumns = true;
    }

    private void LstProfiles_HeaderPointerReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (_resizingColumns)
        {
            _resizingColumns = false;
            Dispatcher.UIThread.Post(StorageUI, DispatcherPriority.Background);
        }
    }

    private void AutofitColumnWidth()
    {
        try
        {
            //First scroll horizontally to the initial position to avoid the control crash bug
            if (lstProfiles.SelectedIndex >= 0)
            {
                lstProfiles.ScrollIntoView(lstProfiles.SelectedItem, lstProfiles.Columns[0]);
            }
            else
            {
                var model = lstProfiles.ItemsSource.Cast<ProfileItemModel>();
                if (model.Any())
                {
                    lstProfiles.ScrollIntoView(model.First(), lstProfiles.Columns[0]);
                }
                else
                {
                    return;
                }
            }

            foreach (var it in lstProfiles.Columns.Where(c => c.IsVisible && c.CanUserResize != false))
            {
                it.Width = new DataGridLength(1, DataGridLengthUnitType.Auto);
            }
        }
        catch (Exception ex)
        {
            Logging.SaveLog(_tag, ex);
        }
    }

    private void TxtServerFilter_KeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            txtServerFilter.Text = string.Empty;
            _searchReveal.Set(false);
            btnSearch.Focus();
            e.Handled = true;
        }
        else if (e.Key is Key.Enter or Key.Return)
        {
            _searchTimer.Stop();
            ViewModel?.RefreshServers();
        }
    }

    private void UpdateServerSummary()
    {
        var total = ViewModel?.ProfileItems.Count ?? 0;
        var count = ViewModel?.ListFilterIds?.Count ?? total;
        txtServerHeading.Text = ShellStrings.FormatServerCount(count, _countryFilter.Count > 0 ? total : null);
        txtEmptyState.IsVisible = count == 0;
        if (txtEmptyState.IsVisible && ViewModel != null)
        {
            lstProfiles.SelectedItem = null;
            ViewModel.SelectedProfile = null;
            ViewModel.SelectedProfiles = [];
        }
        txtEmptyState.Text = _countryFilter.Count > 0 || ViewModel?.ServerFilter.IsNotEmpty() == true || ViewModel?.SelectedSub?.Id.IsNotEmpty() == true
            ? ShellStrings.NoMatches : ShellStrings.NoServers;
    }

    private void ConnectVia_Click(object? sender, RoutedEventArgs e)
    {
        if (ViewModel?.SelectedProfile is { } exit)
            BeginVia(exit);
    }

    private void AddServer_Click(object? sender, RoutedEventArgs e)
    {
        if (TopLevel.GetTopLevel(this) is not MainWindow { ViewModel: { } main })
        {
            return;
        }
        var menu = new MenuFlyout();
        menu.Items.Add(new MenuItem { Header = ResUI.menuAddServerViaClipboard, Command = main.AddServerViaClipboardCmd });
        if (Utils.IsWindows())
        {
            menu.Items.Add(new MenuItem { Header = ResUI.menuAddServerViaScan, Command = main.AddServerViaScanCmd });
        }
        menu.Items.Add(new MenuItem { Header = ResUI.menuAddServerViaImage, Command = main.AddServerViaImageCmd });
        menu.Items.Add(new Separator());
        menu.Items.Add(new MenuItem { Header = ResUI.menuAddVlessServer, Command = main.AddVlessServerCmd });
        menu.Items.Add(new MenuItem { Header = ResUI.menuAddVmessServer, Command = main.AddVmessServerCmd });
        menu.Items.Add(new MenuItem { Header = ResUI.menuAddShadowsocksServer, Command = main.AddShadowsocksServerCmd });
        menu.Items.Add(new MenuItem { Header = ResUI.menuAddTrojanServer, Command = main.AddTrojanServerCmd });
        menu.Items.Add(new MenuItem { Header = ResUI.menuAddHysteria2Server, Command = main.AddHysteria2ServerCmd });
        menu.Items.Add(new MenuItem { Header = ResUI.menuAddSocksServer, Command = main.AddSocksServerCmd });
        menu.Items.Add(new MenuItem { Header = ResUI.menuAddCustomServer, Command = main.AddCustomServerCmd });
        menu.ShowAt(btnAddServer);
    }

    #endregion Event

    #region UI

    private void UpdateHorizontalScrollBar()
    {
        var flexibleName = lstProfiles.Columns.Single(c => Equals(c.Tag, "Remarks")).Width.IsStar;
        var compactColumns = lstProfiles.Columns.All(c => !c.IsVisible || c.Tag is null or "Country" or "Remarks" or "DelayVal");
        // The flexible compact layout fits the viewport. Avoid the grid theme's
        // extra horizontal scroll range when its vertical scrollbar appears.
        lstProfiles.HorizontalScrollBarVisibility = flexibleName && compactColumns
            ? ScrollBarVisibility.Disabled
            : ScrollBarVisibility.Auto;
    }

    private void RestoreUI()
    {
        try
        {
            var path = Utils.GetConfigPath("compact-shell-layout-v2.json");
            var layout = File.Exists(path)
                ? System.Text.Json.JsonSerializer.Deserialize(File.ReadAllText(path), CompactShellJsonContext.Default.CompactColumnLayout)
                : null;
            var legacyPath = Utils.GetConfigPath("compact-shell-columns.json");
            var legacyLayout = layout?.Version != 2;
            var lvColumnItem = (legacyLayout
                ? File.Exists(legacyPath) ? JsonUtils.Deserialize<List<ColumnItem>>(File.ReadAllText(legacyPath)) : null
                : layout!.Columns)?.OrderBy(t => t.Index).ToList();
            if (lvColumnItem == null)
            {
                return;
            }
            // Older layouts drew the flag inside Name. Keep the new column at the leading edge.
            var displayIndex = lvColumnItem.Any(c => c.Name == "Country") ? 0 : 1;
            foreach (var item in lvColumnItem)
            {
                foreach (var item2 in lstProfiles.Columns)
                {
                    if (item2.Tag == null)
                    {
                        continue;
                    }
                    if (item2.Tag.Equals(item.Name))
                    {
                        if (item.Width < 0)
                        {
                            item2.IsVisible = false;
                        }
                        else
                        {
                            item2.IsVisible = true;
                            // Legacy layouts use the compact view's default name and latency widths.
                            if (item.Name == "Remarks" && (legacyLayout || layout!.FlexibleName))
                                item2.Width = new DataGridLength(1, DataGridLengthUnitType.Star);
                            // Country is now a fixed flag slot, including on previously saved layouts.
                            else if (item.Name != "Country" && (!legacyLayout || item.Name != "DelayVal"))
                                item2.Width = new DataGridLength(item.Width, DataGridLengthUnitType.Pixel);
                            item2.DisplayIndex = displayIndex++;
                        }
                        if (item.Name.StartsWith("to", StringComparison.CurrentCultureIgnoreCase) && !_config.GuiItem.EnableStatistics)
                        {
                            item2.IsVisible = false;
                        }
                        if (item.Name.Equals("IpInfo", StringComparison.CurrentCultureIgnoreCase)
                            && (_config.SpeedTestItem.IPAPIUrl.IsNullOrEmpty() || _config.UiItem.HideColumnIpInfo))
                        {
                            item2.IsVisible = false;
                        }
                    }
                }
            }
        }
        catch (Exception ex)
        {
            Logging.SaveLog(_tag, ex);
        }
    }

    private async void CopyIpInfo_Click(object? sender, RoutedEventArgs e)
    {
        try
        {
            if (sender is MenuItem { CommandParameter: string text } && !text.IsNullOrEmpty())
            {
                await AvaUtils.SetClipboardData(this, text);
            }
        }
        catch
        {
            // Ignore
        }
    }

    private void StorageUI()
    {
        try
        {
            List<ColumnItem> lvColumnItem = [];
            foreach (var item2 in lstProfiles.Columns)
            {
                if (item2.Tag == null)
                {
                    continue;
                }
                lvColumnItem.Add(new()
                {
                    Name = (string)item2.Tag,
                    Width = (int)(item2.IsVisible == true ? item2.ActualWidth : -1),
                    Index = item2.DisplayIndex
                });
            }
            var layout = new CompactColumnLayout
            {
                FlexibleName = lstProfiles.Columns.Single(c => Equals(c.Tag, "Remarks")).Width.IsStar,
                Columns = lvColumnItem
            };
            File.WriteAllText(Utils.GetConfigPath("compact-shell-layout-v2.json"),
                System.Text.Json.JsonSerializer.Serialize(layout, CompactShellJsonContext.Default.CompactColumnLayout));
        }
        catch (Exception ex)
        {
            Logging.SaveLog(_tag, ex);
        }
    }

    #endregion UI

    private sealed class ProfileRowDropHandler(ProfilesViewModel viewModel) : IDataGridRowDropHandler
    {
        private readonly DataGridRowReorderHandler _reorderHandler = new();

        public bool Validate(DataGridRowDropEventArgs args)
        {
            ArgumentNullException.ThrowIfNull(args);
            return _reorderHandler.Validate(args);
        }

        public bool Execute(DataGridRowDropEventArgs args)
        {
            ArgumentNullException.ThrowIfNull(args);

            if (!_reorderHandler.Execute(args))
            {
                return false;
            }

            if (viewModel?.ProfileItems != null)
            {
                for (var index = 0; index < viewModel.ProfileItems.Count; index++)
                {
                    var item = viewModel.ProfileItems[index];
                    var sort = (index + 1) * 10;
                    item.Sort = sort;
                    ProfileExManager.Instance.SetSort(item.IndexId, sort);
                }
            }

            return true;
        }
    }
}
