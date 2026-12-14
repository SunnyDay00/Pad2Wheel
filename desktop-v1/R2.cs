using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace G7Pro;

internal sealed class Colorset
{
    internal PitPalette Palette { get; }
    internal bool Light => Palette.Light;
    internal Brush Canvas { get; }
    internal Brush Panel { get; }
    internal Brush Recess { get; }
    internal Brush Edge { get; }
    internal Brush Ink { get; }
    internal Brush Muted { get; }
    internal Brush Accent { get; }
    internal Brush Solid { get; }
    internal Brush SelectedInk { get; }
    internal Brush Ready { get; }
    internal Brush Good { get; }
    internal Brush Bad { get; }
    internal Brush Warm { get; }

    internal Colorset(Preferences prefs)
    {
        Palette = PitPalette.Resolve(prefs);
        Canvas = Brush(Palette.Canvas);
        Panel = Brush(Palette.Panel);
        Recess = Brush(Palette.Recess);
        Edge = Brush(Palette.Edge);
        Ink = Brush(Palette.Ink);
        Muted = Brush(Palette.Muted);
        Accent = Brush(Palette.Accent);
        Solid = Brush(Palette.Solid);
        SelectedInk = Brush(Palette.SelectedInk);
        Ready = Brush(Palette.Ready);
        Good = Brush(Palette.Good);
        Bad = Brush(Palette.Bad);
        Warm = Brush(Palette.Warm);
    }

    internal static SolidColorBrush Brush(string hex)
    {
        var value = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
        value.Freeze();
        return value;
    }
}

internal sealed class CutPanel : System.Windows.Controls.Decorator
{
    internal Brush Fill { get; init; }
    internal Brush Line { get; init; }
    internal Brush Highlight { get; init; }
    internal double Cut { get; init; } = 0;
    internal Thickness Inset { get; init; }

    protected override Size MeasureOverride(Size size)
    {
        if (Child is null) return default;
        Child.Measure(new Size(Math.Max(0, size.Width - Inset.Left - Inset.Right),
            Math.Max(0, size.Height - Inset.Top - Inset.Bottom)));
        return new Size(Child.DesiredSize.Width + Inset.Left + Inset.Right,
            Child.DesiredSize.Height + Inset.Top + Inset.Bottom);
    }

    protected override Size ArrangeOverride(Size size)
    {
        Child?.Arrange(new Rect(Inset.Left, Inset.Top, Math.Max(0, size.Width - Inset.Left - Inset.Right),
            Math.Max(0, size.Height - Inset.Top - Inset.Bottom)));
        return size;
    }

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth - 0.5, h = ActualHeight - 0.5;
        if (w < 1 || h < 1) return;
        if (Cut <= 0)
        {
            dc.DrawRoundedRectangle(Fill, Line==null ? null : new Pen(Line,1), new Rect(.5,.5,w-.5,h-.5),9,9);
            return;
        }
        double cut = Math.Min(Cut, Math.Min(w, h) / 2);
        var geometry = new StreamGeometry();
        using (var path = geometry.Open())
        {
            path.BeginFigure(new Point(0.5, 0.5), true, true);
            path.PolyLineTo([new Point(w - cut, 0.5), new Point(w, 0.5 + cut), new Point(w, h), new Point(0.5, h)], true, false);
        }
        dc.DrawGeometry(Fill, Line is null ? null : new Pen(Line, 1), geometry);
        if (Highlight is not null)
            dc.DrawLine(new Pen(Highlight, 2), new Point(0.5, 1), new Point(Math.Min(w - cut, 82), 1));
    }
}

internal sealed class Gauge : FrameworkElement
{
    private readonly Colorset colors;
    private readonly RotateTransform wheelPose = new(0, 304, 304);
    private readonly RotateTransform markerPose = new(0, 304, 304);
    private double degrees;
    private int range = 900;
    internal double Angle
    {
        get => degrees;
        set
        {
            degrees = value;
            wheelPose.Angle = value % 360;
            markerPose.Angle = Math.Clamp(value / (range / 2.0), -1, 1) * 120;
        }
    }
    internal int Range
    {
        get => range;
        set { if (range == value) return; range = value; Angle = degrees; InvalidateVisual(); }
    }
    internal Gauge(Colorset palette) => colors = palette;
    private static Point PointAt(double radius, double angle)
    {
        double rad = angle * Math.PI / 180;
        return new Point(304 + Math.Sin(rad) * radius, 304 - Math.Cos(rad) * radius);
    }

    protected override void OnRender(DrawingContext dc)
    {
        dc.PushTransform(new ScaleTransform(ActualWidth / 608, ActualHeight / 608));
        dc.DrawEllipse(new RadialGradientBrush(Color.FromArgb(68, 118, 118, 118), Color.FromArgb(0, 118, 118, 118)),
            null, new Point(304, 300), 284, 269);
        for (int value = -120; value <= 120; value += 4)
        {
            bool large = value % 20 == 0;
            dc.DrawLine(new Pen(value == 0 ? colors.Accent : large ? colors.Muted : colors.Edge, large ? 1.65 : 1),
                PointAt(large ? 264 : 272, value), PointAt(280, value));
        }
        var arc = new StreamGeometry();
        using (var geometry = arc.Open())
        {
            geometry.BeginFigure(PointAt(280, -120), false, false);
            geometry.ArcTo(PointAt(280, 120), new Size(280, 280), 0, true, SweepDirection.Clockwise, true, false);
        }
        dc.DrawGeometry(null, new Pen(colors.Edge, 1), arc);
        dc.DrawEllipse(new SolidColorBrush(Color.FromArgb(85, 0, 0, 0)), null, new Point(304, 510), 216, 19);
        dc.PushTransform(wheelPose);
        dc.DrawDrawing(WheelArtwork.For(colors.Palette));
        dc.Pop();
        dc.PushTransform(markerPose);
        dc.DrawLine(new Pen(colors.Accent, 2.8), PointAt(257, 0), PointAt(284, 0));
        dc.Pop();
        foreach (int factor in new[] { -5, -3, 3, 5 })
        {
            int value = Range * factor / 10;
            Digits(dc, value.ToString("+0;-0") + "°", factor * 24, colors.Muted);
        }
        dc.Pop();
    }

    private void Digits(DrawingContext dc, string value, int angle, Brush color)
    {
        Point at = PointAt(angle == 0 ? 292 : 301, angle);
        var t = new FormattedText(value, CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
            new Typeface("Bahnschrift"), 15, color, VisualTreeHelper.GetDpi(this).PixelsPerDip);
        dc.DrawText(t, new Point(at.X - t.Width / 2, at.Y - t.Height / 2));
    }
}

internal sealed class Segments(Colorset colors, bool brake) : FrameworkElement
{
    internal byte Value { get; set; }

    protected override void OnRender(DrawingContext dc)
    {
        double cell = ActualWidth / 20;
        if (cell <= 3 || ActualHeight < 1) return;
        for (int index = 0; index < 20; index++)
        {
            double intensity = Math.Clamp(Value * 20.0 / 255 - index, 0, 1);
            var on = brake ? colors.Bad : colors.Good;
            var area = new Rect(index * cell, 0, cell - 3, ActualHeight);
            dc.DrawRectangle(colors.Edge, null, area);
            if (intensity <= 0) continue;
            dc.PushOpacity(0.45 + intensity * 0.55);
            dc.DrawRectangle(on, null, new Rect(area.X, 0, area.Width * intensity, area.Height));
            dc.Pop();
        }
    }
}

internal sealed class Plot(Colorset colors, bool curve) : FrameworkElement
{
    internal void Recolor(Colorset palette)
    {
        colors = palette;
        InvalidateVisual();
    }
    private readonly Queue<(double Angle, double Pulse)> samples = new();
    internal GameProfile Profile { get; set; } = Profiles.Forza;

    internal void Add(double angle, double pulse)
    {
        samples.Enqueue((angle, pulse));
        while (samples.Count > 150) samples.Dequeue();
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext dc)
    {
        var area = new Rect(0, 0, ActualWidth, ActualHeight);
        if (area.Width < 2 || area.Height < 2) return;
        dc.DrawRectangle(colors.Recess, new Pen(colors.Edge, 1), area);
        for (int x = 1; x < 10; x++) GridLine(dc, x * area.Width / 10, 0, x * area.Width / 10, area.Height);
        for (int y = 1; y < 4; y++) GridLine(dc, 0, y * area.Height / 4, area.Width, y * area.Height / 4);
        if (curve)
        {
            double width = area.Width * (2 * Profile.Deadzone / Profile.Range);
            dc.PushOpacity(0.18);
            dc.DrawRectangle(colors.Accent, null, new Rect((area.Width - width) / 2, 0, width, area.Height));
            dc.Pop();
            Curve(dc, 100, i => area.Height * (1 - Profile.Output((i / 99.0 - 0.5) * Profile.Range)) / 2, colors.Accent);
            return;
        }
        var values = samples.ToArray();
        Curve(dc, values.Length, i => area.Height * (0.25 - Math.Clamp(values[i].Angle / 900, -0.24, 0.24)), colors.Accent);
        Curve(dc, values.Length, i => area.Height * (0.88 - Math.Clamp(values[i].Pulse, 0, 1) * 0.33), colors.Good);
    }

    private void GridLine(DrawingContext dc, double x1, double y1, double x2, double y2) =>
        dc.DrawLine(new Pen(colors.Edge, 1), new Point(x1, y1), new Point(x2, y2));

    private void Curve(DrawingContext dc, int n, Func<int, double> y, Brush color)
    {
        if (n < 2) return;
        var line = new StreamGeometry();
        using (var path = line.Open())
        {
            path.BeginFigure(new Point(0, y(0)), false, false);
            for (int index = 1; index < n; index++) path.LineTo(new Point(index * ActualWidth / (n - 1), y(index)), true, false);
        }
        dc.DrawGeometry(null, new Pen(color, 1.6), line);
    }
}
