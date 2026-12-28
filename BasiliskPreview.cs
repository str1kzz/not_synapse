using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace BarracudaOverlay
{
    internal sealed class BasiliskPreview : Control
    {
        private static readonly Point[] Pins = { new Point(64, 40), new Point(146, 40), new Point(104, 51),
            new Point(65, 78), new Point(143, 78), new Point(104, 96), new Point(104, 134),
            new Point(44, 119), new Point(39, 160), new Point(16, 86), new Point(98, 282) };
        private static readonly Font Marker = new Font("Segoe UI", 17, FontStyle.Bold, GraphicsUnit.Pixel);
        private readonly BasiliskProfile profile;
        private readonly Action<int> select;
        private readonly int active;

        internal BasiliskPreview(BasiliskProfile profile, int active = -1, Action<int> select = null)
        {
            this.profile = profile;
            this.active = active;
            this.select = select;
            SetStyle(ControlStyles.SupportsTransparentBackColor | ControlStyles.ResizeRedraw, true);
            DoubleBuffered = true;
            BackColor = Color.Transparent;
            AccessibleName = "Razer Basilisk V3 Pro";
            TabStop = false;
            if (select != null) Cursor = Cursors.Hand;
        }

        private float Zoom
        {
            get { return select == null ? Math.Min(Width / 336f, Height / 277f) : Math.Min(Width / 210f, Height / 326f); }
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (select == null || e.Button != MouseButtons.Left || Zoom <= 0) return;
            float x = (e.X - Width / 2f) / Zoom + 100, y = (e.Y - Height / 2f) / Zoom + 163;
            for (int i = 0; i < Pins.Length; i++)
            {
                float dx = x - Pins[i].X, dy = y - Pins[i].Y;
                if (dx * dx + dy * dy <= 18 * 18) { select(i); return; }
            }
        }

        private Color Led(int index)
        {
            Color c = Color.FromArgb(profile.Colors[index]);
            int n = profile.Brightness[index];
            return Color.FromArgb(c.R * n / 100, c.G * n / 100, c.B * n / 100);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            if (Zoom <= 0) return;
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TranslateTransform(Width / 2f, Height / 2f);
            if (select == null) g.RotateTransform(57);
            g.ScaleTransform(Zoom, Zoom);
            g.TranslateTransform(-100, -163);
            using (var body = new GraphicsPath())
            using (var shell = new LinearGradientBrush(new Rectangle(35, 40, 135, 250),
                Color.FromArgb(72, 77, 85), Color.FromArgb(12, 14, 17), 55f))
            using (var seam = new Pen(Color.FromArgb(7, 9, 12), 4))
            using (var rim = new Pen(Led(2), 5))
            using (var logo = new Pen(Led(1), 2))
            using (var wheel = new SolidBrush(Led(0)))
            {
                body.AddBezier(40, 72, 45, 114, -6, 197, 15, 221);
                body.AddBezier(15, 221, 65, 268, 74, 320, 130, 312);
                body.AddBezier(130, 312, 222, 302, 179, 196, 171, 78);
                body.CloseFigure();
                g.FillPath(Brushes.Black, body);
                g.DrawPath(rim, body);
                g.FillPolygon(Brushes.Black, new[] { new Point(39, 55), new Point(47, 14), new Point(154, 16),
                    new Point(174, 76), new Point(82, 166) });
                g.FillPath(shell, body);
                g.FillPolygon(Brushes.Black, new[] { new Point(38, 68), new Point(60, 160), new Point(55, 247),
                    new Point(16, 210) });
                for (int y = 121; y < 221; y += 6)
                    for (int x = 22 + Math.Abs(y - 194) / 4; x < 53; x += 6)
                        g.FillEllipse(Brushes.DarkSlateGray, x, y, 2, 2);
                Point[] left = { new Point(45, 16), new Point(87, 7), new Point(95, 137),
                    new Point(53, 158), new Point(37, 77) };
                Point[] right = { new Point(117, 10), new Point(160, 15), new Point(176, 76),
                    new Point(165, 100), new Point(116, 128) };
                foreach (Point[] part in new[] { left, right })
                {
                    g.FillPolygon(shell, part);
                    g.DrawPolygon(seam, part);
                    g.DrawLine(Pens.Gray, part[0], part[1]);
                }
                g.DrawLine(seam, 52, 159, 166, 100);
                NocturneTheme.FillRounded(g, Brushes.Black, new RectangleF(89, 15, 30, 147), 12);
                NocturneTheme.FillRounded(g, wheel, new RectangleF(92, 24, 24, 59), 9);
                NocturneTheme.FillRounded(g, shell, new RectangleF(95, 24, 18, 59), 6);
                for (int y = 28; y < 82; y += 5) g.DrawLine(Pens.Black, 95, y, 113, y);
                for (int i = 0; i < 2; i++)
                {
                    g.FillRectangle(shell, 96, 91 + 26 * i, 17, 21);
                    g.FillRectangle(shell, 36 - 3 * i, 108 + 36 * i, 12, 32);
                }
                var transform = g.Save();
                g.TranslateTransform(121, 247);
                for (int i = 0; i < 3; i++)
                {
                    g.DrawBezier(logo, 0, 7, -18, 7, -12, -16, -6, -9);
                    g.DrawBezier(logo, -6, -9, -2, -4, -12, 0, -4, 3);
                    g.DrawBezier(logo, -4, 3, 5, 1, -8, -20, 7, -17);
                    g.RotateTransform(120);
                }
                g.Restore(transform);
            }
            if (select == null) return;
            using (var fill = new SolidBrush(Color.FromArgb(36, 43, 52)))
            using (var accent = new SolidBrush(NocturneTheme.Accent))
            using (var format = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
                for (int i = 0; i < Pins.Length; i++)
                {
                    var r = new RectangleF(Pins[i].X - 15, Pins[i].Y - 15, 30, 30);
                    g.FillEllipse(active == i ? accent : fill, r);
                    g.DrawEllipse(Pens.LightGray, r);
                    g.DrawString((i + 1).ToString(), Marker, active == i ? Brushes.Black : Brushes.White, r, format);
                }
        }
    }

    // Paired with a numeric field for precise input and keyboard navigation.
    internal sealed class BasiliskTrack : Control
    {
        private readonly NumericUpDown number;
        internal BasiliskTrack(NumericUpDown number)
        {
            this.number = number;
            TabStop = false;
            DoubleBuffered = true;
            SetStyle(ControlStyles.ResizeRedraw | ControlStyles.SupportsTransparentBackColor, true);
            BackColor = Color.Transparent;
            Cursor = Cursors.Hand;
            number.ValueChanged += delegate { Invalidate(); };
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            if (Width <= 20) return;
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            float y = Height / 2f;
            float x = 8 + (Width - 16) * (float)((number.Value - number.Minimum) / (number.Maximum - number.Minimum));
            using (var line = new Pen(Color.FromArgb(63, 70, 81), 4))
            using (var fill = new SolidBrush(NocturneTheme.Accent))
            {
                g.DrawLine(line, 8, y, Width - 8, y);
                line.Color = NocturneTheme.Accent;
                g.DrawLine(line, 8, y, x, y);
                g.FillEllipse(fill, x - 6, y - 6, 12, 12);
            }
        }

        private void SetValue(int x)
        {
            decimal part = Math.Min(1m, Math.Max(0m, (x - 8m) / Math.Max(1, Width - 16)));
            decimal steps = (number.Maximum - number.Minimum) / number.Increment;
            number.Value = number.Minimum + Math.Round(part * steps) * number.Increment;
        }
        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button == MouseButtons.Left) { Capture = true; SetValue(e.X); }
        }
        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (Capture && e.Button == MouseButtons.Left) SetValue(e.X);
        }
    }
}
