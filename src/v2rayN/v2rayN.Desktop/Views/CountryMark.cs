using v2rayN.Desktop.Common;
using ShapePath = Avalonia.Controls.Shapes.Path;

namespace v2rayN.Desktop.Views;

/// <summary>Compact country marks for Windows, where most fonts show flag pairs as letters.</summary>
public sealed class CountryMark : Border
{
    public static readonly StyledProperty<string?> CountryProperty =
        AvaloniaProperty.Register<CountryMark, string?>(nameof(Country));

    public string? Country
    {
        get => GetValue(CountryProperty);
        set => SetValue(CountryProperty, value);
    }

    public CountryMark()
    {
        CornerRadius = new CornerRadius(3);
        ClipToBounds = true;
        HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Center;
        VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center;
        Update();
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == CountryProperty) Update();
    }

    private static readonly Lazy<Dictionary<string, CroppedBitmap>> Marks = new(() =>
    {
        const string path = "avares://v2rayN/Assets/CountryMarks/";
        using var stream = AssetLoader.Open(new Uri(path + "marks.png"));
        using var codes = new StreamReader(AssetLoader.Open(new Uri(path + "iso.txt")));
        var bitmap = new Bitmap(stream);
        return codes.ReadToEnd().Trim().Split(' ').Select((code, i) =>
            (code, image: new CroppedBitmap(bitmap, new PixelRect(i % 16 * 64, i / 16 * 48, 64, 48))))
            .ToDictionary(item => item.code, item => item.image);
    });

    private void Update()
    {
        Background = Brushes.Transparent;
        if (Country is { } code && Marks.Value.TryGetValue(code, out var image))
        {
            Child = new Image { Source = image, Stretch = Stretch.Fill };
        }
        else if (Country == QuickSwitchCountry.Unknown)
        {
            Child = new ShapePath { Width = 14, Height = 14, Stroke = ShellPalette.Secondary, StrokeThickness = 1.15,
                Stretch = Stretch.Uniform, HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Center,
                Data = Geometry.Parse("M22,12 A10,10 0 1 1 2,12 A10,10 0 1 1 22,12 M2,12 H22 M12,2 C5,8 5,16 12,22 C19,16 19,8 12,2") };
        }
        else
        {
            Child = new TextBlock { Text = QuickSwitchCountry.Label(Country ?? "—"), FontSize = 10,
                FontWeight = FontWeight.SemiBold, Foreground = ShellPalette.Text,
                HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Center,
                VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center };
        }
    }
}
