using System.ComponentModel;
using System.Diagnostics;
using Avalonia.Automation;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.VisualTree;
using v2rayN.Desktop.Common;

namespace v2rayN.Desktop.Views;

public partial class ProfilesView
{
    internal bool IsGroupingByCountry => btnGroupByCountry.IsChecked == true;

    private bool SortingByCountry => InlineSortColumn == "Country";
    private bool _countryLocationChanged;

    internal bool AllCountryRowsSelected => IsGroupingByCountry && _inlineRows.Count > 0
        && lstProfiles.SelectedItems.Count == _inlineRows.Count;

    private const string CountryFoldsFile = "collapsed-countries.txt";
    private const string CountryFilterFile = "country-filter.txt";
    private readonly HashSet<string> _collapsedCountries = [];
    private readonly HashSet<string> _collapsedSearchResults = [];
    private readonly HashSet<string> _countryFilter = [];
    private readonly Dictionary<string, (ToggleButton Button, TextBlock Count)> _countryButtons = [];
    private string? _countrySearch;
    private IReadOnlyList<ProfileItemModel> _countrySources = [];
    private readonly DispatcherTimer _countryTimer = new() { Interval = TimeSpan.FromMilliseconds(180) };
    private (double From, double To, long Start)? _countryMotion;
    private long? _countryFrameRequested;

    private HashSet<string> CountryFolds => _countryFilter.Count == 0 && string.IsNullOrWhiteSpace(_countrySearch)
        ? _collapsedCountries : _collapsedSearchResults;

    private static void LoadCountryCodes(string file, HashSet<string> codes)
    {
        try
        {
            var path = Utils.GetConfigPath(file);
            if (!File.Exists(path)) return;
            foreach (var line in File.ReadAllLines(path))
            {
                var code = line.Trim().ToUpperInvariant();
                if (code == QuickSwitchCountry.Unknown || QuickSwitchCountry.IsCountry(code))
                    codes.Add(code);
            }
        }
        catch (Exception ex) { Logging.SaveLog(nameof(LoadCountryCodes), ex); }
    }

    private static void SaveCountryCodes(string file, HashSet<string> codes)
    {
        try
        {
            // Keep countries outside the current subscription and replace the old file only after writing.
            var path = Utils.GetConfigPath(file);
            var staging = path + ".tmp";
            File.WriteAllLines(staging, codes.Order(StringComparer.Ordinal));
            File.Move(staging, path, overwrite: true);
        }
        catch (Exception ex) { Logging.SaveLog(nameof(SaveCountryCodes), ex); }
    }

    private void InitializeCountryGrouping()
    {
        LoadCountryCodes(CountryFoldsFile, _collapsedCountries);
        LoadCountryCodes(CountryFilterFile, _countryFilter);
        btnCountryFilter.IsCheckedChanged += (_, _) =>
        {
            _countryMotion = null;
            UpdateCountryBarVisibility(animate: true);
            SaveViewPreference();
        };
        AutomationProperties.SetName(previousCountries, L("Previous countries", "کشورهای قبلی"));
        AutomationProperties.SetName(nextCountries, L("Next countries", "کشورهای بعدی"));
        previousCountries.Click += (_, _) => ScrollCountries(-CountryArrowStep);
        nextCountries.Click += (_, _) => ScrollCountries(CountryArrowStep);
        countryScroll.ScrollChanged += (_, _) => UpdateCountryArrows();
        countryRail.SizeChanged += (_, _) => UpdateCountryArrows();
        countryScroll.DetachedFromVisualTree += (_, _) =>
        {
            _countryMotion = null;
            _countryFrameRequested = null;
        };
        countryScroll.AddHandler(PointerPressedEvent, (_, _) => _countryMotion = null, RoutingStrategies.Tunnel);
        countryOptions.GotFocus += (_, e) =>
        {
            if (e.NavigationMethod == NavigationMethod.Tab && e.Source is ToggleButton flag)
                RevealCountry(flag);
        };
        countryBar.AddHandler(PointerWheelChangedEvent, (_, e) =>
        {
            if (!nextCountries.IsVisible) return;
            var delta = Math.Abs(e.Delta.Y) > Math.Abs(e.Delta.X) ? e.Delta.Y : e.Delta.X;
            ScrollCountries(-delta * 48);
            e.Handled = true;
        }, RoutingStrategies.Tunnel);
        countryBar.KeyDown += CountryNavigation;
        // Keep Select All reachable when the toolbar or a folded grid has focus.
        AddHandler(KeyDownEvent, (_, e) =>
        {
            if (!IsGroupingByCountry || e.Key != Key.A || e.KeyModifiers is not (KeyModifiers.Control or KeyModifiers.Meta)
                || (e.Source as Visual)?.FindAncestorOfType<TextBox>(includeSelf: true) != null) return;
            e.Handled = true;
            lstProfiles.SelectAll();
        }, RoutingStrategies.Tunnel);
        btnGroupByCountry.IsCheckedChanged += (_, _) =>
        {
            RebuildInlineRows();
            SaveViewPreference();
            RevealSelection();
        };
        _countryTimer.Tick += (_, _) =>
        {
            _countryTimer.Stop();
            if (SortingByCountry || IsGroupingByCountry || _countryFilter.Count != 0)
                RefreshInlineRows(latencyOnly: !_countryLocationChanged);
            else UpdateCountryBar(InlineGroupPresentation.Countries(_countrySources), _countrySources.Count);
            _countryLocationChanged = false;
        };
    }

    private void UpdateCountryBarVisibility(bool animate = false)
    {
        btnCountryFilter.IsEnabled = _countryButtons.Count > 0;
        _countryReveal.Set(btnCountryFilter.IsEnabled && btnCountryFilter.IsChecked == true, animate);
        // The highlight shows whether the strip is open. The count always tracks the filter.
        countryFilterBadge.IsVisible = _countryFilter.Count > 0;
        countryFilterCount.Text = ShellStrings.FormatNumber(_countryFilter.Count);
        var tip = _countryReveal.IsOpen ? InlineGroupStrings.HideCountryFilter : InlineGroupStrings.ShowCountryFilter;
        if (countryFilterBadge.IsVisible) tip += "\n" + string.Join(", ", _countryFilter.Select(QuickSwitchCountry.DisplayName).Order());
        ToolTip.SetTip(btnCountryFilter, tip);
        AutomationProperties.SetName(btnCountryFilter, tip);
    }

    private double CountryScrollLimit => Math.Max(0, countryScroll.Extent.Width - countryScroll.Viewport.Width);
    // Keep at least two thirds of the flags in view, even on a narrow window.
    private double CountryArrowStep => Math.Min(224, countryScroll.Viewport.Width / 3);

    private void ScrollCountries(double distance)
    {
        // Accumulate rapid steps, but reverse immediately from the displayed position.
        var current = countryScroll.Offset.X;
        var pending = _countryMotion?.To ?? current;
        var origin = (pending - current) * distance > 0 ? pending : current;
        ScrollCountriesTo(origin + distance);
    }

    private void ScrollCountriesTo(double position)
    {
        var target = Math.Clamp(position, 0, CountryScrollLimit);
        if (_countryMotion?.To == target) return;
        var current = countryScroll.Offset.X;
        if (current == target || !AvaUtils.AnimationsEnabled() || TopLevel.GetTopLevel(this) is not { } window)
        {
            _countryMotion = null;
            countryScroll.Offset = new Vector(target, 0);
            return;
        }

        // Multiple wheel events can arrive between display frames. Keep one
        // callback and the same start time so a continuous gesture keeps moving.
        if (_countryFrameRequested == null)
        {
            _countryFrameRequested = Stopwatch.GetTimestamp();
            window.RequestAnimationFrame(AdvanceCountryScroll);
        }
        _countryMotion = (current, target, _countryFrameRequested.Value);
    }

    private void AdvanceCountryScroll(TimeSpan timestamp)
    {
        _countryFrameRequested = null;
        if (_countryMotion is not { } motion) return;
        if (!countryScroll.IsEffectivelyVisible || TopLevel.GetTopLevel(this) is not { } window)
        {
            _countryMotion = null;
            return;
        }

        var now = Stopwatch.GetTimestamp();
        var distance = motion.To - motion.From;
        var duration = Math.Clamp(220 + Math.Abs(distance) * .35, 240, 420);
        var t = Math.Min(1, Stopwatch.GetElapsedTime(motion.Start, now).TotalMilliseconds / duration);
        // Start near the average speed so wheel retargets stay responsive without a fast initial jump.
        var eased = t + t * t * (1 - t);
        var x = t == 1 ? motion.To : motion.From + distance * eased;
        countryScroll.Offset = new Vector(Math.Min(x, CountryScrollLimit), 0);
        if (t == 1 || x >= CountryScrollLimit) _countryMotion = null;
        else
        {
            _countryFrameRequested = now;
            window.RequestAnimationFrame(AdvanceCountryScroll);
        }
    }

    private void RevealCountry(Control flag)
    {
        var margin = countryOptions.Margin;
        // Keep the focused flag and its outline clear of both fades.
        var right = flag.Bounds.Right + margin.Left + margin.Right + nextCountryFade.Width;
        var left = flag.Bounds.Left - previousCountryFade.Width;
        var offset = _countryMotion?.To ?? countryScroll.Offset.X;
        ScrollCountriesTo(Math.Min(left, Math.Max(offset, right - countryScroll.Viewport.Width)));
    }

    private void UpdateCountryArrows()
    {
        // Compare with the whole rail, including the space occupied by the arrows.
        var overflow = countryScroll.Extent.Width > countryRail.Bounds.Width + .5;
        previousCountries.IsVisible = nextCountries.IsVisible = overflow;
        var left = countryScroll.Offset.X;
        var right = CountryScrollLimit - left;
        previousCountries.IsEnabled = overflow && left > .5;
        nextCountries.IsEnabled = overflow && right > .5;
        // Ramp each fade in as content passes its edge. Leave the end flags fully readable.
        previousCountryFade.Opacity = previousCountries.IsEnabled ? Math.Min(1, left / previousCountryFade.Width) : 0;
        nextCountryFade.Opacity = nextCountries.IsEnabled ? Math.Min(1, right / nextCountryFade.Width) : 0;
    }

    private void CountryNavigation(object? sender, KeyEventArgs e)
    {
        if (e.Source is not ToggleButton button || e.KeyModifiers != KeyModifiers.None ||
            e.Key is not (Key.Home or Key.End or Key.Left or Key.Right)) return;
        var flags = countryOptions.Children;
        var current = flags.IndexOf(button); // All is immediately before the first flag.
        var index = e.Key switch
        {
            Key.Home => -1,
            Key.End => flags.Count - 1,
            Key.Left => Math.Max(-1, current - 1),
            _ => Math.Min(flags.Count - 1, current + 1)
        };
        var target = index < 0 ? allCountries : flags[index];
        target.Focus(NavigationMethod.Directional);
        if (index < 0) ScrollCountriesTo(0);
        else RevealCountry(target);
        e.Handled = true;
    }

    private void CountryFilter_Click(object? sender, RoutedEventArgs e)
    {
        e.Handled = true;
        if (sender == allCountries) _countryFilter.Clear();
        else if (sender is ToggleButton { Tag: string code } && !_countryFilter.Add(code))
            _countryFilter.Remove(code);
        // Only explicit flag actions change the saved filter. An empty set restores All.
        SaveCountryCodes(CountryFilterFile, _countryFilter);
        _collapsedSearchResults.Clear();
        RebuildInlineRows();
        tileScroll.Offset = default;
        if (lstProfiles.IsVisible && _inlineRows.Count > 0) lstProfiles.ScrollIntoView(_inlineRows[0], null);
    }

    private (ToggleButton Button, TextBlock Count) CreateCountryFilter(string code)
    {
        var content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, VerticalAlignment = VerticalAlignment.Center };
        content.Children.Add(new CountryMark { Country = code, Width = 21, Height = 14 });
        var name = QuickSwitchCountry.DisplayName(code);
        var label = new TextBlock
        {
            Text = code == QuickSwitchCountry.Unknown ? name : QuickSwitchCountry.Label(code),
            FontSize = 12, FontWeight = FontWeight.Medium, VerticalAlignment = VerticalAlignment.Center
        };
        label.Classes.Add("countryCode");
        content.Children.Add(label);
        var count = Caption("", 12, ShellPalette.Secondary);
        content.Children.Add(count);
        var button = new ToggleButton { Content = content, Tag = code };
        button.Classes.Add("countryFilter");
        ToolTip.SetTip(button, name);
        button.Click += CountryFilter_Click;
        return (button, count);
    }

    private void UpdateCountryBar(IEnumerable<IGrouping<string, ProfileItemModel>> countries, int total)
    {
        // Counts reflect the subscription and text query, before applying the country filter.
        // Keep selected countries with no matches so they can always be deselected.
        var counts = countries.ToDictionary(g => g.Key, g => g.Count());
        var codes = counts.Keys.Union(_countryFilter)
            .OrderBy(code => code == QuickSwitchCountry.Unknown)
            .ThenBy(QuickSwitchCountry.Name, StringComparer.OrdinalIgnoreCase).ToArray();
        allCountries.IsChecked = _countryFilter.Count == 0;
        allCountryCount.Text = ShellStrings.FormatNumber(total);
        AutomationProperties.SetName(allCountries, $"{InlineGroupStrings.AllCountries} · {ShellStrings.FormatServerCount(total)}");

        // Reuse the controls so focus and scroll position survive a selection or measurement.
        foreach (var old in _countryButtons.Keys.Except(codes).ToArray())
        {
            var button = _countryButtons[old].Button;
            if (button.IsKeyboardFocusWithin) allCountries.Focus();
            countryOptions.Children.Remove(button);
            _countryButtons.Remove(old);
        }
        for (var i = 0; i < codes.Length; i++)
        {
            var code = codes[i];
            if (!_countryButtons.TryGetValue(code, out var item))
            {
                item = _countryButtons[code] = CreateCountryFilter(code);
                countryOptions.Children.Insert(i, item.Button);
            }
            var count = counts.GetValueOrDefault(code);
            item.Count.Text = ShellStrings.FormatNumber(count);
            item.Button.IsChecked = _countryFilter.Contains(code);
            AutomationProperties.SetName(item.Button, $"{QuickSwitchCountry.DisplayName(code)} · {ShellStrings.FormatServerCount(count)}");
        }
        UpdateCountryBarVisibility();
    }

    private InlineGroupPresentation ProjectServers(ServerListSource source, ProfilesViewModel model)
    {
        StopWatchingCountries();
        var search = model.ServerFilter;
        // A new query reveals matches without changing the normal disclosure state.
        if (search != _countrySearch)
        {
            _countrySearch = search;
            _collapsedSearchResults.Clear();
        }
        if (this.IsAttachedToVisualTree())
        {
            _countrySources = source.Models;
            foreach (var profile in _countrySources) profile.PropertyChanged += CountryMeasured;
        }
        var countries = InlineGroupPresentation.Countries(source.Models).ToArray();
        UpdateCountryBar(countries, source.Models.Count);
        if (_countryFilter.Count > 0)
            countries = countries.Where(g => _countryFilter.Contains(g.Key)).ToArray();
        var matches = _countryFilter.Count == 0 ? null
            : countries.SelectMany(g => g).Select(p => p.IndexId).ToHashSet();
        model.ListFilterIds = matches;
        var reveal = !string.IsNullOrWhiteSpace(search);
        if (IsGroupingByCountry || SortingByCountry)
        {
            var ordered = InlineGroupPresentation.OrderCountries(countries, descending: SortingByCountry && !InlineSortAscending);
            return IsGroupingByCountry
                ? InlineGroupPresentation.ByCountry(source, CountryFolds, ordered)
                : InlineGroupPresentation.Build(ordered.SelectMany(g => g), source.Groups, reveal, source.Pins);
        }
        return source.Project(matches == null ? null : p => matches.Contains(p.IndexId), revealCollapsed: reveal);
    }

    private void StopWatchingCountries()
    {
        _countryTimer.Stop();
        _countryLocationChanged = false;
        foreach (var profile in _countrySources) profile.PropertyChanged -= CountryMeasured;
        _countrySources = [];
    }

    private void CountryMeasured(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is not (nameof(ProfileItemModel.IpInfo) or nameof(ProfileItemModel.Delay))) return;
        // Batch measurements from a test round, including members of folded sections.
        void Schedule()
        {
            if (_countrySources.Count == 0) return;
            if (e.PropertyName == nameof(ProfileItemModel.IpInfo)) _countryLocationChanged = true;
            else if (!SortingByCountry && !(IsGroupingByCountry && InlineSortColumn == "DelayVal")) return;
            if (!_countryTimer.IsEnabled) _countryTimer.Start();
        }
        if (Dispatcher.UIThread.CheckAccess()) Schedule();
        else Dispatcher.UIThread.Post(Schedule);
    }

    internal Task ToggleSectionAsync(ServerSectionHeader header, bool allCountries = false)
    {
        if (header is InlineGroupHeader saved) return ToggleInlineGroupAsync(saved.Group);
        if (header is CountryHeader country && IsGroupingByCountry)
        {
            // Apply the clicked direction to the current results, including off-screen sections.
            var folds = CountryFolds;
            if (allCountries || AllCountryRowsSelected)
            {
                var codes = _inlineRows.OfType<CountryHeader>().Select(h => h.Code);
                if (country.IsCollapsed) folds.ExceptWith(codes);
                else folds.UnionWith(codes);

                // The grid may already have reduced Select All to the pressed header.
                // Finish the bulk action so the next click can reopen just one country.
                lstProfiles.SelectedItems.Clear();
            }
            else if (country.IsCollapsed) folds.Remove(country.Code);
            else folds.Add(country.Code);

            // Filtered disclosure lasts only for the current query.
            if (folds == _collapsedCountries) SaveCountryCodes(CountryFoldsFile, _collapsedCountries);
            RebuildInlineRows();
        }
        return Task.CompletedTask;
    }
}
