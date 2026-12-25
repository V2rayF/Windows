using System.ComponentModel;
using Avalonia.Automation;
using Avalonia.VisualTree;
using Avalonia.Layout;
using v2rayN.Desktop.Common;

namespace v2rayN.Desktop.Views;

/// <summary>Follows the model as rows are recycled and IP measurements arrive.</summary>
public sealed class ProxyCountry : StackPanel
{
    private readonly CountryMark _mark = new() { Width = 21, Height = 14 };
    private readonly TextBlock _caption = new()
    {
        VerticalAlignment = VerticalAlignment.Center, FontSize = 12, Foreground = ShellPalette.Secondary,
        MaxLines = 1, MaxWidth = 124, TextTrimming = TextTrimming.CharacterEllipsis
    };
    private ProfileItemModel? _model;
    public bool FullName { get; set; }

    public ProxyCountry()
    {
        Orientation = Orientation.Horizontal;
        VerticalAlignment = VerticalAlignment.Center;
        Spacing = 7;
        Children.Add(_mark);
        Children.Add(_caption);
        DataContextChanged += (_, _) => Connect(DataContext as ProfileItemModel);
        AttachedToVisualTree += (_, _) => Connect(DataContext as ProfileItemModel);
        DetachedFromVisualTree += (_, _) => Connect(null);
    }

    private void Connect(ProfileItemModel? model)
    {
        if (_model != null) _model.PropertyChanged -= OnMeasurement;
        _model = model;
        IsVisible = model is not null and not InlineGroupHeader;
        if (IsVisible && _model != null)
        {
            if (this.IsAttachedToVisualTree()) _model.PropertyChanged += OnMeasurement;
            Update(_model);
        }
    }

    private void OnMeasurement(object? sender, PropertyChangedEventArgs e)
    {
        if (_model != null && e.PropertyName == nameof(ProfileItemModel.IpInfo)) Update(_model);
    }

    private void Update(ProfileItemModel model)
    {
        var code = model is CountryHeader header ? header.Code : QuickSwitchCountry.Detect(model.IpInfo, model.Remarks);
        _mark.Country = code;
        var name = QuickSwitchCountry.DisplayName(code);
        _caption.IsVisible = FullName;
        _caption.Text = name;
        AutomationProperties.SetName(this, name);
        ToolTip.SetTip(this, name);
    }
}
