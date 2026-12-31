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
        // The bottom half stores RGB coverage. Only wheel and logo come from
        // the atlas. A single tapered guide replaces the old double rim.
        private const int ArtWidth = 440, ArtHeight = 690;
        private static readonly byte[] Atlas = LoadAtlas();
        // Positions of numbered callouts and their anchor points on the same 13-input map.
        private static readonly Point[] StandardPins = {
            new Point(-24,17),new Point(232,17),new Point(253,82),
            new Point(-40,73),new Point(250,128),new Point(250,174),
            new Point(250,220),new Point(-52,164),new Point(-52,211),
            new Point(-48,118),new Point(199,314),new Point(104,-20),new Point(159,-20)
        };
        // In the stacked layout the image is shorter. Move labels into the side
        // margins so each number keeps a readable, separate click target.
        private static readonly Point[] CompactPins = {
            new Point(-168,0),new Point(370,0),new Point(370,64),
            new Point(-168,67),new Point(370,128),new Point(370,192),
            new Point(370,256),new Point(-168,201),new Point(-168,268),
            new Point(-168,134),new Point(250,318),new Point(77,-10),new Point(150,-10)
        };
        private bool ShortView { get { return Width > Height*1.82f; } }
        private Point[] Pins { get { return ShortView ? CompactPins : StandardPins; } }
        private int Radius { get { return ShortView ? 26 : 15; } }
        private static readonly Point[] Anchors = {
            new Point(64,46),new Point(143,46),new Point(104,55),
            new Point(93,56),new Point(116,56),new Point(104,102),
            new Point(104,127),new Point(40,123),new Point(39,162),
            new Point(31,106),new Point(105,278),new Point(104,32),new Point(111,77)
        };
        private readonly BasiliskProfile profile;
        private readonly Action<int> pick;
        private readonly int active;
        private int hot = -1, focus;
        private Bitmap art;
        private bool zones;
        private bool dark;
        private static readonly Point[] ZonePins={new Point(-51,50),new Point(251,218),new Point(-51,275)};
        private static readonly Point[] ZoneAnchors={new Point(103,54),new Point(122,248),new Point(64,281)};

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
            focus = active>=0 && active<Pins.Length ? active : 0;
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

        internal void LightingView(bool off)
        {
            zones=true;
            dark=off;
            AccessibleName=pick==null ? "Предпросмотр подсветки" : "Выбор зоны подсветки";
            Relight();
        }

        // Same curve as the accepted mockup, in 440x690 atlas coordinates.
        // Draw the diffuse light and narrow guide together so they stay aligned.
        private static void DrawGuide(Bitmap bitmap,Color color,int level)
        {
            if (level<=0 || color.ToArgb()==Color.Black.ToArgb()) return;
            using (var graphics=Graphics.FromImage(bitmap))
            using (var guide=new GraphicsPath())
            {
                graphics.SmoothingMode=SmoothingMode.AntiAlias;
                guide.AddBezier(36,405,24,445,33,486,70,513);
                guide.AddBezier(70,513,126,552,132,590,180,626);
                guide.AddBezier(180,626,210,651,242,657,282,656);
                guide.AddBezier(282,656,380,654,409,585,404,495);
                guide.AddBezier(404,495,402,429,389,384,389,295);
                using(var brush=new LinearGradientBrush(new Point(34,400),new Point(119,699),
                    Color.Transparent,color))
                {
                    brush.WrapMode=WrapMode.TileFlipXY;
                    foreach(int width in new[]{46,38,30,22,14,9,4})
                    {
                        int alpha=(width==4?250:width<15?18:9)*level/100;
                        brush.InterpolationColors=new ColorBlend(4) {
                            Positions=new[]{0f,.26f,.75f,1f},
                            Colors=new[]{Color.FromArgb(0,color),Color.FromArgb(alpha*2/3,color),
                                Color.FromArgb(alpha,color),Color.FromArgb(alpha,color)}
                        };
                        using(var pen=new Pen(brush,width) {StartCap=LineCap.Round,EndCap=LineCap.Round})
                            graphics.DrawPath(pen,guide);
                    }
                }
            }
        }

        private Bitmap Render()
        {
            int size = Atlas.Length / 2;
            var pixels = new byte[size];
            Buffer.BlockCopy(Atlas,0,pixels,0,size);
            bool off=dark || profile.LightOff;
            int[] colors=profile.Colors;
            for (int zone = 0; !off && zone < 2; zone++)
            {
                int rgb = colors[zone];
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
            if (!off) DrawGuide(bitmap,MouseUi.C(colors[2]),profile.Brightness[2]);
            return bitmap;
        }

        private float Zoom { get { return Math.Min(Width / (zones?400f:350f), Height / 390f); } }
        private int Hit(Point pt)
        {
            if (pick == null || Zoom <= 0) return -1;
            int reach = Radius + 3;
            float x = (pt.X - Width / 2f) / Zoom + 101, y = (pt.Y - Height / 2f) / Zoom + 155f;
            if (zones)
            {
                for(int i=0;i<ZonePins.Length;i++)
                    if ((Math.Abs(x-ZonePins[i].X)<=45 && Math.Abs(y-ZonePins[i].Y)<=19) ||
                        (Math.Abs(x-ZoneAnchors[i].X)<=21 && Math.Abs(y-ZoneAnchors[i].Y)<=20)) return i;
                return -1;
            }
            for (int i = 0; i < Pins.Length; i++)
            {
                float dx = x - Pins[i].X, dy = y - Pins[i].Y;
                if (dx * dx + dy * dy <= reach * reach) return i;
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
            int count=zones ? ZonePins.Length : Pins.Length;
            if (e.KeyCode == Keys.Enter || e.KeyCode == Keys.Space) pick(focus);
            else if (e.KeyCode == Keys.Left || e.KeyCode == Keys.Up) focus = (focus + count - 1) % count;
            else if (e.KeyCode == Keys.Right || e.KeyCode == Keys.Down) focus = (focus + 1) % count;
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
            if (pick == null && !zones)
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
                g.TranslateTransform(-101, -155f);
            }
            if (art == null) art = Render();
            g.DrawImage(art, -10, -10, 220, 345);
            if (pick == null) return;
            if(zones) { DrawZones(g); return; }
            for (int i=0;i<Pins.Length;i++)
            {
                bool on=i==active || i==hot || (Focused && ShowFocusCues && i==focus);
                Color color=on ? MouseUi.Green : MouseUi.C(0x8996a6);
                using (var pen=new Pen(color,(on ? 1.65f : 1f)/Zoom))
                using (var brush=new SolidBrush(color))
                {
                    if (i==10) pen.DashStyle=DashStyle.Dash;
                    var anchor=Anchors[i];
                    var elbow=new Point((anchor.X+Pins[i].X)/2,Pins[i].Y);
                    if (i>=11) elbow=new Point(Pins[i].X,4);
                    g.DrawLines(pen,new[]{Pins[i],elbow,anchor});
                    g.FillEllipse(brush,anchor.X-3,anchor.Y-3,6,6);
                }
            }
            using (var font = new Font("Segoe UI Semibold", Radius, GraphicsUnit.Pixel))
            using (var fmt = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
            for (int i = 0; i < Pins.Length; i++)
            {
                bool on = i == active || i == hot || (Focused && ShowFocusCues && i == focus);
                var pin = new Rectangle(Pins[i].X - Radius, Pins[i].Y - Radius, 2*Radius, 2*Radius);
                using (var fill = new SolidBrush(on ? MouseUi.Green : MouseUi.C(0x222931)))
                using (var edge = new Pen(MouseUi.C(on ? 0xdaffae : 0x9baaba), 1.5f))
                {
                    g.FillEllipse(fill, pin);
                    g.DrawEllipse(edge, pin);
                    g.DrawString((i + 1).ToString(), font, on ? Brushes.Black : Brushes.White, pin, fmt);
                }
            }
        }
        private void DrawZones(Graphics g)
        {
            using(var font=new Font("Segoe UI Semibold",14,GraphicsUnit.Pixel))
            using(var format=new StringFormat { Alignment=StringAlignment.Center,LineAlignment=StringAlignment.Center })
            for(int i=0;i<ZonePins.Length;i++)
            {
                bool selected=i==active || i==hot || (Focused && ShowFocusCues && i==focus);
                Color ink=selected ? Color.White : MouseUi.Muted;
                Color color=MouseUi.C(profile.Colors[i]);
                var pin=ZonePins[i];
                var anchor=ZoneAnchors[i];
                var label=new Rectangle(pin.X-44,pin.Y-15,88,30);
                using(var line=new Pen(selected ? ControlPaint.Light(color) : MouseUi.Muted,1.25f))
                using(var brush=new SolidBrush(color))
                using(var text=new SolidBrush(ink))
                {
                    g.DrawLines(line,new[]{pin,new Point((pin.X+anchor.X)/2,pin.Y),anchor});
                    g.FillEllipse(brush,anchor.X-3,anchor.Y-3,6,6);
                    MouseUi.Box(g,label,8,MouseUi.C(0x181e25),selected ? MouseUi.Green : MouseUi.Line);
                    g.FillEllipse(brush,label.X+8,pin.Y-4,8,8);
                    g.DrawString(BasiliskProfile.Zones[i],font,text,new RectangleF(label.X+17,label.Y,68,30),format);
                }
            }
        }
    }
}
