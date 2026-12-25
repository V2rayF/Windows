using Avalonia.Automation;
using Avalonia.VisualTree;
using v2rayN.Desktop.Common;

namespace v2rayN.Desktop.Views;

public partial class ProfilesView
{
    private readonly ToolbarReveal _countryReveal;
    private readonly ToolbarReveal _searchReveal;
    private double _countryLabelWidth;

    private void RenderCountryBar(double progress)
    {
        countryBar.IsVisible = _countryReveal.IsOpen || progress > 0;
        countryBar.IsHitTestVisible = _countryReveal.IsOpen;
        countryBar.ClipToBounds = progress < 1;
        countryBar.Height = countryRail.Height * progress;
        countryBar.Margin = new Thickness(12, 0, 12, 5 * progress);
        countryBar.Opacity = progress;
    }

    private void RenderSearch(double progress)
    {
        var open = _searchReveal.IsOpen;
        btnSearch.IsVisible = !open || progress < 1;
        btnSearch.IsHitTestVisible = btnSearch.Focusable = !open;
        btnSearch.Opacity = Math.Max(0, 1 - 2 * progress);
        txtServerFilter.IsVisible = open || progress > 0;
        txtServerFilter.IsHitTestVisible = txtServerFilter.Focusable = open;
        txtServerFilter.Opacity = progress;
        searchSlot.Width = btnSearch.Width + (txtServerFilter.MaxWidth - btnSearch.Width) * progress;
        countryLabelSlot.Width = progress == 0 ? double.NaN : _countryLabelWidth * (1 - progress);
        countryLabelSlot.Opacity = 1 - progress;
    }

    private void UpdateSearchIndicator()
    {
        searchIndicator.IsVisible = txtServerFilter.Text.IsNotEmpty();
        var tip = ShellStrings.SearchServers;
        if (searchIndicator.IsVisible) tip += "\n" + txtServerFilter.Text;
        ToolTip.SetTip(btnSearch, tip);
        AutomationProperties.SetName(btnSearch, tip);
    }

    private void OpenSearch_Click(object? sender, RoutedEventArgs e)
    {
        if (_searchReveal.Progress == 0)
            _countryLabelWidth = countryLabelSlot.Bounds.Width;
        _searchReveal.Set(true);
        txtServerFilter.Focus();
        txtServerFilter.SelectAll();
    }

    private void ServerFilter_LostFocus(object? sender, RoutedEventArgs e)
    {
        if (!txtServerFilter.IsKeyboardFocusWithin) _searchReveal.Set(false);
    }

    private void SearchWindowPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        // Empty surfaces need not take focus. Leave the press for the destination.
        if (!_searchReveal.IsOpen || e.Source is Visual source &&
            (source == searchSlot || searchSlot.IsVisualAncestorOf(source))) return;
        _searchReveal.Set(false);
    }

    private void SearchWindowDeactivated(object? sender, EventArgs e) => _searchReveal.Set(false);
}
