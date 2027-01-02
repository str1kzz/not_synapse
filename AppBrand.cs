using System.Drawing;
using System.Drawing.Drawing2D;
using System.Reflection;

[assembly: AssemblyTitle(BarracudaOverlay.AppBrand.Name)]
[assembly: AssemblyProduct(BarracudaOverlay.AppBrand.Name)]

namespace BarracudaOverlay
{
    internal static class AppBrand
    {
        internal const string Name = "Nocturne";
        private static readonly Color Green = Color.FromArgb(177, 245, 117);

        internal static void DrawMark(Graphics graphics, RectangleF bounds)
        {
            float scaleX = bounds.Width / 28f;
            using (var brush = new SolidBrush(Green))
            {
                for (int stripe = 0; stripe < 3; stripe++)
                {
                    float x = bounds.Left + stripe * 8 * scaleX;
                    graphics.FillPolygon(brush, new[] {
                        new PointF(x + 7 * scaleX, bounds.Top),
                        new PointF(x + 12 * scaleX, bounds.Top),
                        new PointF(x + 5 * scaleX, bounds.Bottom),
                        new PointF(x, bounds.Bottom)
                    });
                }
            }
        }

        internal static void DrawIcon(Graphics graphics, RectangleF bounds)
        {
            GraphicsState state = graphics.Save();
            try
            {
                graphics.TranslateTransform(bounds.Left, bounds.Top);
                graphics.ScaleTransform(bounds.Width / 16f, bounds.Height / 16f);
                graphics.SmoothingMode = SmoothingMode.AntiAlias;
                var plate = new RectangleF(.65f, .65f, 14.7f, 14.7f);
                using (var path = NocturneTheme.Rounded(plate, 3.65f))
                using (var fill = new SolidBrush(Color.FromArgb(25, 34, 30)))
                using (var edge = new Pen(Color.FromArgb(89, 113, 79), .55f))
                {
                    graphics.FillPath(fill, path);
                    graphics.DrawPath(edge, path);
                }
                DrawMark(graphics, new RectangleF(2.4f, 3.3f, 11.2f, 9.6f));
            }
            finally { graphics.Restore(state); }
        }
    }
}
