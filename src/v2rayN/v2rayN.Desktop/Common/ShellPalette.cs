namespace v2rayN.Desktop.Common;

/// <summary>
/// App-wide semantic colors shared by XAML, custom drawing and recycled rows.
/// Keep brush identities stable so a theme change also updates existing icons,
/// converter results and route cards without rebuilding the user's selection.
/// </summary>
public static class ShellPalette
{
    private static readonly List<(SolidColorBrush Brush, Color Light, Color Dark)> Colors = [];

    public static SolidColorBrush Canvas { get; } = Pair("#F3F4F7", "#19191C");
    public static SolidColorBrush Panel { get; } = Pair("#FFFFFF", "#242428");
    public static SolidColorBrush Toolbar { get; } = Pair("#F8F9FB", "#222226");
    public static SolidColorBrush Raised { get; } = Pair("#FFFFFF", "#343439");
    public static SolidColorBrush Fill { get; } = Pair("#E8E9EE", "#39393F");
    public static SolidColorBrush Track { get; } = Pair("#E2E3E9", "#303035");
    public static SolidColorBrush Segment { get; } = Pair("#FFFFFF", "#59595F");
    public static SolidColorBrush Stroke { get; } = Pair("#14101324", "#16FFFFFF");
    public static SolidColorBrush Divider { get; } = Pair("#0A101324", "#0BFFFFFF");
    public static SolidColorBrush Connector { get; } = Pair("#B6B8C2", "#62626B");
    public static SolidColorBrush Hover { get; } = Pair("#100D1024", "#17FFFFFF");
    public static SolidColorBrush Pressed { get; } = Pair("#220D1024", "#28FFFFFF");
    public static SolidColorBrush Selected { get; } = Pair("#DCEBFF", "#203F65");
    public static SolidColorBrush SelectedHover { get; } = Pair("#CDE4FF", "#294F7D");

    public static SolidColorBrush Text { get; } = Pair("#1C1C1E", "#F5F5F7");
    public static SolidColorBrush Label { get; } = Pair("#404049", "#DCDCE2");
    public static SolidColorBrush Secondary { get; } = Pair("#61616C", "#B6B6C0");
    public static SolidColorBrush Accent { get; } = Pair("#005FCA", "#78BBFF");
    public static SolidColorBrush Action { get; } = Pair("#0069DD", "#0873E8");
    public static SolidColorBrush Success { get; } = Pair("#10703C", "#67E49A");
    public static SolidColorBrush SuccessFill { get; } = Pair("#D7F5E3", "#204733");
    public static SolidColorBrush ActiveRow { get; } = Pair("#EBF9F1", "#20352D");
    public static SolidColorBrush Warning { get; } = Pair("#9B5700", "#FFC15A");
    public static SolidColorBrush UpdateFill { get; } = Pair("#FFB833", "#FFC24A");
    public static SolidColorBrush UpdatePanel { get; } = Pair("#EDF3FC", "#292E37");
    public static SolidColorBrush Error { get; } = Pair("#BF291D", "#FF938B");
    public static SolidColorBrush SwitchOff { get; } = Pair("#BABBC5", "#686872");
    public static SolidColorBrush SwitchOn { get; } = Pair("#26B654", "#30C95B");

    static ShellPalette()
    {
        if (Application.Current is not { } app) return;
        Apply(app.ActualThemeVariant);
        app.ActualThemeVariantChanged += (_, _) => Apply(app.ActualThemeVariant);
    }

    private static SolidColorBrush Pair(string light, string dark)
    {
        var brush = new SolidColorBrush(Color.Parse(light));
        Colors.Add((brush, brush.Color, Color.Parse(dark)));
        return brush;
    }

    internal static bool IsDark(ThemeVariant? theme)
    {
        // Editors constructed for inactive tabs have no inherited theme yet.
        theme ??= Application.Current?.ActualThemeVariant;
        return theme == ThemeVariant.Dark || theme?.InheritVariant == ThemeVariant.Dark;
    }

    private static void Apply(ThemeVariant theme)
    {
        var dark = IsDark(theme);
        foreach (var color in Colors)
            color.Brush.Color = dark ? color.Dark : color.Light;
    }
}
