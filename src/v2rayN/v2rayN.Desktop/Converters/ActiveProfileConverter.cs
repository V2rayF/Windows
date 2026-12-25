using Avalonia.Data.Converters;

namespace v2rayN.Desktop.Converters;

public sealed class ActiveProfileConverter : IMultiValueConverter
{
    public object Convert(IList<object?> values, Type targetType, object? parameter, CultureInfo culture)
    {
        var active = values.Count >= 2 && values[0] is string id && id.Length > 0 && values[1] is string runningId && id == runningId;
        return parameter is "default" ? values.Count == 3 && values[2] is true && !active : active;
    }
}
