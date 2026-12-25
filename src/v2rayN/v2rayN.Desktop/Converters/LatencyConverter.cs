using Avalonia.Data.Converters;
using v2rayN.Desktop.Common;

namespace v2rayN.Desktop.Converters;

public sealed class LatencyConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (!int.TryParse(value?.ToString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var delay))
        {
            return string.IsNullOrEmpty(value?.ToString()) ? "—" : value.ToString()!;
        }
        return delay switch
        {
            < 0 => ShellStrings.Failed,
            0 => "—",
            _ => $"{delay} ms"
        };
    }

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => null;
}
