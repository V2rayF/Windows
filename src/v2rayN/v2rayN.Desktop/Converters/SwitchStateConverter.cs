using Avalonia.Data.Converters;
using v2rayN.Desktop.Common;

namespace v2rayN.Desktop.Converters;

public sealed class SwitchStateConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
        => value is true ? ShellStrings.On : ShellStrings.Off;

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => null;
}
