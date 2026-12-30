using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace BarracudaOverlay
{
    internal sealed class BasiliskPreview : Control
    {
        // mockups/nocturne-basilisk.html, #mouse, viewBox="-10 -10 220 345" at 2x.
        // Top half: unlit RGBA. Bottom: RGB coverage of wheel, logo and rim,
        // including occlusion, gradients and glow. Both views use the same art.
        private const int ArtWidth = 440, ArtHeight = 690;
        private static readonly byte[] Atlas = LoadAtlas();
        private static readonly Point[] Pins = {
            new Point(65,43), new Point(146,43), new Point(104,51), new Point(71,76),
            new Point(137,76), new Point(104,99), new Point(104,135), new Point(40,119),
            new Point(38,161), new Point(13,90), new Point(103,280)
        };
        private readonly BasiliskProfile profile;
        private readonly Action<int> pick;
        private readonly int active;
        private int hot = -1, focus;
        private Bitmap art;

        private static byte[] LoadAtlas()
        {
            using (var stream = typeof(BasiliskPreview).Assembly.GetManifestResourceStream("basilisk.png"))
            using (var image = new Bitmap(stream))
            {
                var src = image.LockBits(new Rectangle(0,0,ArtWidth,ArtHeight*2),
                    ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
                try
                {
                    var values = new byte[ArtWidth*ArtHeight*8];
                    Marshal.Copy(src.Scan0,values,0,values.Length);
                    return values;
                }
                finally { image.UnlockBits(src); }
            }
        }

        internal BasiliskPreview(BasiliskProfile profile, int active = -1, Action<int> pick = null)
        {
            this.profile = profile;
            this.active = active;
            focus = active >= Pins.Length ? 2 : active;
            this.pick = pick;
            DoubleBuffered = true;
            SetStyle(ControlStyles.SupportsTransparentBackColor | ControlStyles.ResizeRedraw, true);
            BackColor = Color.Transparent;
            TabStop = pick != null;
            AccessibleName = pick == null ? "Razer Basilisk V3 Pro" : "Схема кнопок мыши";
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing && art != null) art.Dispose();
            base.Dispose(disposing);
        }

        internal void Relight()
        {
            if (art != null) art.Dispose();
            art = null;
            Invalidate();
        }

        private Bitmap Render()
        {
            int size = Atlas.Length / 2;
            var pixels = new byte[size];
            Buffer.BlockCopy(Atlas,0,pixels,0,size);
            for (int zone = 0; zone < 3; zone++)
            {
                int rgb = profile.Colors[zone];
                int level = profile.Brightness[zone];
                int red = ((rgb >> 16) * level + 50) / 100;
                int green = ((rgb >> 8 & 255) * level + 50) / 100;
                int blue = ((rgb & 255) * level + 50) / 100;
                for (int i = 0; i < size; i += 4)
                {
                    int mask = Atlas[size + i + 2 - zone];
                    if (mask == 0) continue;
                    pixels[i] = (byte)Math.Min(255,pixels[i] + (mask*blue+127)/255);
                    pixels[i+1] = (byte)Math.Min(255,pixels[i+1] + (mask*green+127)/255);
                    pixels[i+2] = (byte)Math.Min(255,pixels[i+2] + (mask*red+127)/255);
                }
            }
            var bitmap = new Bitmap(ArtWidth, ArtHeight, PixelFormat.Format32bppArgb);
            var dest = bitmap.LockBits(new Rectangle(0,0,ArtWidth,ArtHeight),ImageLockMode.WriteOnly,bitmap.PixelFormat);
            try { Marshal.Copy(pixels,0,dest.Scan0,size); }
            finally { bitmap.UnlockBits(dest); }
            return bitmap;
        }

        private float Zoom { get { return Math.Min(Width / 210f, Height / 325f); } }
        private int Hit(Point pt)
        {
            if (pick == null) return -1;
            float x = (pt.X - Width / 2f) / Zoom + 101, y = (pt.Y - Height / 2f) / Zoom + 162.5f;
            for (int i = 0; i < Pins.Length; i++)
            {
                float dx = x - Pins[i].X, dy = y - Pins[i].Y;
                if (dx * dx + dy * dy <= 225) return i;
            }
            return -1;
        }
        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            int next = Hit(e.Location);
            if (hot == next) return;
            hot = next;
            Cursor = hot < 0 ? Cursors.Default : Cursors.Hand;
            Invalidate();
        }
        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); hot = -1; Invalidate(); }
        protected override void OnMouseClick(MouseEventArgs e)
        {
            base.OnMouseClick(e);
            int index = Hit(e.Location);
            if (index >= 0 && e.Button == MouseButtons.Left) pick(index);
        }
        protected override bool IsInputKey(Keys key)
        {
            return key == Keys.Left || key == Keys.Up || key == Keys.Right || key == Keys.Down ||
                key == Keys.Enter || base.IsInputKey(key);
        }
        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (pick == null) return;
            if (e.KeyCode == Keys.Enter || e.KeyCode == Keys.Space) pick(focus);
            else if (e.KeyCode == Keys.Left || e.KeyCode == Keys.Up) focus = (focus + Pins.Length - 1) % Pins.Length;
            else if (e.KeyCode == Keys.Right || e.KeyCode == Keys.Down) focus = (focus + 1) % Pins.Length;
            else return;
            e.SuppressKeyPress = true;
            Invalidate();
        }
        protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
        protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.TranslateTransform(Width / 2f, Height / 2f);
            if (pick == null)
            {
                float z = Math.Min(Width / 260f, Height / 155f) * .505f;
                g.RotateTransform(57);
                g.ScaleTransform(z, z);
                g.TranslateTransform(-100, -162);
                using (var ellipse = new GraphicsPath())
                {
                    ellipse.AddEllipse(1,2,210,334);
                    using (var shadow = new PathGradientBrush(ellipse))
                    {
                        shadow.CenterColor = Color.FromArgb(153,Color.Black);
                        shadow.SurroundColors = new[]{ Color.Transparent };
                        shadow.FocusScales = new PointF(.84f,.90f);
                        g.FillPath(shadow,ellipse);
                    }
                }
            }
            else
            {
                g.ScaleTransform(Zoom, Zoom);
                g.TranslateTransform(-101, -162.5f);
            }
            if (art == null) art = Render();
            g.DrawImage(art, -10, -10, 220, 345);
            if (pick == null) return;
            using (var pen = new Pen(MouseUi.C(0xa2afbf)))
            {
                g.DrawLine(pen, 75, 76, 100, 56);
                g.DrawLine(pen, 133, 76, 108, 56);
                g.DrawLine(pen, 15, 90, 33, 103);
            }
            using (var font = new Font("Segoe UI Semibold", 17, GraphicsUnit.Pixel))
            using (var fmt = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
            for (int i = 0; i < Pins.Length; i++)
            {
                bool on = i == active || i == hot || (Focused && ShowFocusCues && i == focus);
                var pin = new Rectangle(Pins[i].X - 14, Pins[i].Y - 14, 28, 28);
                using (var fill = new SolidBrush(on ? MouseUi.Green : MouseUi.C(0x222931)))
                using (var edge = new Pen(MouseUi.C(on ? 0xdaffae : 0x9baaba), 1.5f))
                {
                    g.FillEllipse(fill, pin);
                    g.DrawEllipse(edge, pin);
                    g.DrawString((i + 1).ToString(), font, on ? Brushes.Black : Brushes.White, pin, fmt);
                }
            }
        }
    }
}
