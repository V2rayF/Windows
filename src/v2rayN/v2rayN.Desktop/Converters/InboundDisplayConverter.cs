using Avalonia.Data.Converters;
using v2rayN.Desktop.Common;

namespace v2rayN.Desktop.Converters;

/// <summary>Formats existing status text without changing listener configuration.</summary>
public sealed class InboundDisplayConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var text = value as string ?? string.Empty;
        if (parameter is "lan" && text.EndsWith($":{Global.None}", StringComparison.Ordinal))
        {
            return $"{text[..^(Global.None.Length + 1)]} {ShellStrings.Off.ToLower(culture)}";
        }

        const string marker = ":[mixed:";
        var split = text.IndexOf(marker, StringComparison.Ordinal);
        if (split < 0 || !text.EndsWith(']'))
        {
            return text;
        }
        var ports = text[(split + marker.Length)..^1].Split(',');
        var endpoints = ports.Select(port => parameter is "lan" ? port : $"{Global.Loopback}:{port}");
        return $"{text[..split]} {string.Join(", ", endpoints)}";
    }

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => null;
}
