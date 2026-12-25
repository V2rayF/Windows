namespace v2rayN.Desktop.Views;

public sealed class InkCenteredTextBlock : TextBlock
{
    protected override Type StyleKeyOverride => typeof(TextBlock);

    protected override void RenderTextLayout(DrawingContext context, Point origin)
    {
        var layout = TextLayout;
        if (layout.Extent > 0)
        {
            // The visible glyphs can sit above or below the center of the font's line box.
            var inkBottom = layout.Height + layout.OverhangAfter;
            var inkCenter = inkBottom - layout.Extent / 2;
            origin = new Point(origin.X, Bounds.Height / 2 - inkCenter);
        }
        base.RenderTextLayout(context, origin);
    }
}
