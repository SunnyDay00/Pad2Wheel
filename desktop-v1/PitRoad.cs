using System.Windows;
using System.Windows.Media;

namespace G7Pro;

internal sealed class PitRoad(Colorset colors) : FrameworkElement
{
    private readonly RoadMotion pose = new();
    private readonly Pen line = Stroke(colors.Muted, .19, 1);
    private readonly Pen cross = Stroke(colors.Muted, .12, 1);
    private readonly Pen rail = Stroke(colors.Accent, .67, 1.4);
    private readonly Pen trail = Stroke(colors.Accent, .95, 2.8);

    private static Pen Stroke(Brush paint, double opacity, double thickness)
    {
        var brush = paint.Clone();
        brush.Opacity = opacity;
        var pen = new Pen(brush, thickness) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
        pen.Freeze();
        return pen;
    }

    internal void Sample(double? angle, bool live, bool animate)
    {
        if (pose.Sample(angle, live, animate, System.Diagnostics.Stopwatch.GetTimestamp(), System.Diagnostics.Stopwatch.Frequency))
            InvalidateVisual();
    }

    protected override void OnRender(DrawingContext dc)
    {
        if (ActualWidth < 1 || ActualHeight < 1) return;
        dc.PushClip(new RectangleGeometry(new Rect(RenderSize)));
        double center = ActualWidth / 2;
        Point At(int side, double t, double lane = 0) => new(
            center + side * (58 + (379 + lane * 34) * Math.Pow(t, 1.44)) + pose.Bend * 72 * t * t,
            ActualHeight * (.36 + .63 * t) + lane * 3);
        // Only draw the lateral track; leave a clear gap under the detailed wheel.
        for (int side = -1; side <= 1; side += 2)
        {
            for (int i = 3; i < 12; i++)
            {
                double t = i / 12.0;
                dc.DrawLine(cross, At(side, t, -.94), At(side, t, 1.1));
            }
            for (int lane = -1; lane <= 1; lane++)
            {
                var path = new StreamGeometry();
                using (var builder = path.Open())
                {
                    builder.BeginFigure(At(side, .18, lane), false, false);
                    for (int j = 1; j <= 18; j++) builder.LineTo(At(side, .18 + .82 * j / 18, lane), true, true);
                }
                path.Freeze();
                if (lane == 0 && pose.Intensity > 0)
                {
                    dc.PushOpacity(pose.Intensity);
                    dc.DrawGeometry(null, rail, path);
                    if (pose.Trails)
                        for (int n = 0; n < 2; n++)
                        {
                            double end = .35 + .65 * ((pose.Phase + .5 * n) % 1);
                            dc.DrawLine(trail, At(side, end - .085), At(side, end));
                        }
                    dc.Pop();
                }
                else dc.DrawGeometry(null, line, path);
            }
        }
        dc.Pop();
    }
}
