using Avalonia.Data.Converters;
using v2rayN.Desktop.Common;

namespace v2rayN.Desktop.Converters;

public sealed class LatencyBrushConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
        => int.TryParse(value?.ToString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var delay) ? delay switch
        {
            < 0 => ShellPalette.Error,
            0 => ShellPalette.Secondary,
            >= 200 => ShellPalette.Warning,
            _ => ShellPalette.Label
        } : ShellPalette.Secondary;

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => null;
}
