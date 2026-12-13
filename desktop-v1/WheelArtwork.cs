using System.Globalization;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace G7Pro;

// Keep the original textured wheel, applying the existing live rotation to one cached drawing.
internal static class WheelArtwork
{
    internal static readonly DrawingGroup Drawing = Create();

    private static DrawingGroup Create()
    {
        var wheel = new DrawingGroup();
        var original = new BitmapImage(new Uri("pack://application:,,,/Assets/Wheel.png"));
        using (var dc = wheel.Open())
        {
            // Author the badge in the asset's native 800 × 800 coordinates. All four
            // edges are solid #202A34, clear of the lower stripe, screws and frame.
            dc.PushTransform(new ScaleTransform(608.0 / 800, 608.0 / 800));
            dc.DrawImage(original, new Rect(0, 0, 800, 800));
            dc.DrawRectangle(Colorset.Brush("#202A34"), null, new Rect(345, 374, 110, 60));
            var mark = new FormattedText("P2W", CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
                new Typeface("Bahnschrift"), 46, Colorset.Brush("#DBE5EB"), 1);
            dc.DrawText(mark, new Point(400 - mark.Width / 2, 404 - mark.Height / 2));
            dc.Pop();
        }
        if (wheel.CanFreeze) wheel.Freeze();
        return wheel;
    }
}
