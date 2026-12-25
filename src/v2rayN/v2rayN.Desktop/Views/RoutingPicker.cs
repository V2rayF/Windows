using System.Collections.Specialized;
using System.ComponentModel;

namespace v2rayN.Desktop.Views;

/// <summary>Project the two toolbar modes without renaming or rewriting any saved rule set.</summary>
internal sealed class RoutingPicker : IDisposable
{
    private readonly ComboBox _picker;
    private readonly StatusBarViewModel _model;
    private RoutingItem[] _items = [];
    private bool _updating;

    public RoutingPicker(ComboBox picker, StatusBarViewModel model)
    {
        _picker = picker;
        _model = model;
        _model.RoutingItems.CollectionChanged += ItemsChanged;
        _model.PropertyChanged += SelectionChanged;
        _picker.SelectionChanged += Choose;
        Refresh();
    }

    private static string? Label(string? name)
    {
        var text = name?.Trim();
        foreach (var label in new[] { "Global", "Direct" })
        {
            if (string.Equals(text, label, StringComparison.OrdinalIgnoreCase)
                || text?.EndsWith($"({label})", StringComparison.OrdinalIgnoreCase) == true)
                return label;
        }
        return null;
    }

    private void ItemsChanged(object? sender, NotifyCollectionChangedEventArgs e) => Refresh();

    private void SelectionChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(StatusBarViewModel.SelectedRouting)) Refresh();
    }

    private void Refresh()
    {
        var active = _model.SelectedRouting?.Id;
        var choices = _model.RoutingItems.Select(item => (Item: item, Name: Label(item.Remarks)))
            .Where(x => x.Name != null)
            .OrderByDescending(x => x.Item.Id == active)
            .DistinctBy(x => x.Name)
            .OrderBy(x => x.Name == "Global" ? 0 : 1).ToArray();
        _updating = true;
        try
        {
            _items = choices.Select(x => x.Item).ToArray();
            _picker.ItemsSource = choices.Select(x => x.Name!).ToArray();
            _picker.SelectedIndex = Array.FindIndex(_items, item => item.Id == active);
            ToolTip.SetTip(_picker, _picker.SelectedItem ?? ResUI.menuRouting);
        }
        finally { _updating = false; }
    }

    private void Choose(object? sender, SelectionChangedEventArgs e)
    {
        var index = _picker.SelectedIndex;
        if (_updating || index < 0 || index >= _items.Length) return;
        var item = _items[index];
        if (item.Id != _model.SelectedRouting?.Id) _model.SelectedRouting = item;
    }

    public void Dispose()
    {
        _picker.SelectionChanged -= Choose;
        _model.PropertyChanged -= SelectionChanged;
        _model.RoutingItems.CollectionChanged -= ItemsChanged;
    }
}
