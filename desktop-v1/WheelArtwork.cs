using System.Windows;
using System.Windows.Media;

namespace G7Pro;

// One immutable vector wheel; the gauge only changes its existing rotation transform.
internal static class WheelArtwork
{
    internal static readonly DrawingGroup Drawing = Create();

    private static DrawingGroup Create()
    {
        var wheel = new DrawingGroup();
        using (var dc = wheel.Open())
        {
            var ink = Colorset.Brush("#070B10");
            var lime = Colorset.Brush("#D7F874");
            var edge = Colorset.Brush("#606D78");
            var recess = Colorset.Brush("#151C23");
            static Brush Metal(string top, string bottom) => new LinearGradientBrush(
                Colorset.Brush(top).Color, Colorset.Brush(bottom).Color, 90);
            var grip = Metal("#404953", "#10161C");
            var alloy = Metal("#8A96A1", "#24313C");
            var face = Metal("#35404C", "#111820");
            void Shape(string path, Brush fill, Brush outline = null, double width = 1) =>
                dc.DrawGeometry(fill, outline == null ? null : new Pen(outline, width), Geometry.Parse(path));
            void Ring(double radius, Brush color, double width) =>
                dc.DrawEllipse(null, new Pen(color, width), new Point(304, 304), radius, radius);

            Ring(210, ink, 62);
            Ring(210, grip, 56);
            Ring(236, edge, 1.5);
            Ring(187, recess, 3);
            dc.DrawEllipse(null, new Pen(edge, 1.6) { DashStyle = new DashStyle([3, 3], 0) },
                new Point(304, 304), 194, 194);
            Shape("M292 66 Q304 64 316 66 L314 122 L294 122 Z", lime, ink, 2);

            // Paired thumb rests, open side spokes and a split lower spoke.
            for (int side = 0; side < 2; side++)
            {
                if (side == 1) dc.PushTransform(new MatrixTransform(-1, 0, 0, 1, 608, 0));
                Shape("M107 172 L151 204 Q158 232 143 257 Q126 282 140 309 L150 334 Q132 358 144 400 L102 427 C49 348 57 247 107 172 Z", face, ink, 3);
                Shape("M106 185 Q50 285 96 401", null, edge, 2);
                Shape("M141 247 L260 271 L277 350 L225 355 L133 319 Q116 282 141 247 Z", alloy, ink, 4);
                Shape("M147 261 L235 279 L221 338 L142 310 Q132 283 147 261 Z", face, recess, 2);
                Shape("M154 279 L209 289 L205 311 L154 299 Z", ink, edge);
                Shape("M163 286 L194 292 L192 297 L162 291 Z", lime);
                Shape("M244 341 L271 351 L300 481 L265 477 L227 356 Z", alloy, ink, 4);
                Shape("M244 371 L256 375 L280 464 L273 462 Z", ink);
                if (side == 1) dc.Pop();
            }
            var hub = new Point(304, 304);
            dc.DrawEllipse(face, new Pen(ink, 5), hub, 89, 89);
            Ring(82, edge, 1);
            dc.DrawEllipse(recess, new Pen(ink, 3), hub, 60, 60);
            for (int n = 0; n < 6; n++)
            {
                dc.PushTransform(new RotateTransform(60 * n, 304, 304));
                dc.DrawEllipse(ink, new Pen(edge, 1.5), new Point(304, 232), 6, 6);
                dc.Pop();
            }
            // Italic P2W monogram drawn as paths to avoid font fallback.
            dc.PushTransform(new MatrixTransform(1, 0, -.2, 1, 60.8, 0));
            Shape("M260 320 V288 H280 L285 293 V305 L280 310 H268 V320 Z M268 295 V303 H277 V295 Z", Brushes.White);
            Shape("M289 288 H310 L315 293 V302 L297 313 H315 V320 H288 V309 L307 298 V295 H289 Z", lime);
            Shape("M318 288 H325 L328 308 L332 295 H338 L341 308 L344 288 H351 L345 320 H338 L335 310 L332 320 H324 Z", Brushes.White);
            dc.Pop();
        }
        wheel.Freeze();
        return wheel;
    }
}
