using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.Windows.Forms;

namespace BarracudaOverlay
{
    internal sealed class NocturneColorDialog : Form
    {
        internal static readonly int[] Palette = {
            0x9bfa42, 0x41efc3, 0x58b7ff, 0xb188ff, 0xff609c, 0xff7047, 0xffcf59, 0xffffff
        };
        private readonly MouseUi ui;
        private readonly ColorSurface shade, hue;
        private readonly TextBox[] fields = new TextBox[4];
        private readonly Button choose;
        private readonly Label error;
        private readonly Button original, preview;
        private bool updating;
        internal int SelectedRgb { get; private set; }

        internal static int? Pick(Control source, int rgb)
        {
            var owner = source.FindForm();
            var area = Screen.FromControl(source).WorkingArea;
            float scale;
            using (var g = source.CreateGraphics()) scale = g.DpiX / 96f;
            scale = Math.Min(scale, Math.Min((area.Width - 16) / 410f, (area.Height - 16) / 480f));
            using (var dialog = new NocturneColorDialog(rgb, scale))
            {
                Rectangle bounds = owner == null ? area : owner.Bounds;
                dialog.Location = new Point(
                    Math.Max(area.Left, Math.Min(area.Right - dialog.Width, bounds.Left + (bounds.Width-dialog.Width)/2)),
                    Math.Max(area.Top, Math.Min(area.Bottom - dialog.Height, bounds.Top + (bounds.Height-dialog.Height)/2)));
                if (dialog.ShowDialog(owner) != DialogResult.OK) return null;
                return dialog.SelectedRgb;
            }
        }

        internal NocturneColorDialog(int rgb, float scale)
        {
            ui = new MouseUi(scale);
            NocturneHelp.Install(this);
            AutoScaleMode = AutoScaleMode.None;
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.Manual;
            ShowInTaskbar = false;
            DoubleBuffered = true;
            BackColor = MouseUi.Page;
            Text = AccessibleName = "Выбор цвета";
            ClientSize = new Size(ui.S(410), ui.S(480));
            using (var path = NocturneTheme.Rounded(ClientRectangle, ui.S(16))) Region = new Region(path);
            NocturneHelp.Mark(ui.Label(this,Text,22,14,290,32,20,true));
            var close = ui.Button(this,"×",364,14,32,32,Close,MouseStyle.Close,false,21);
            close.AccessibleName = "Закрыть";
            close.TabStop = false;

            shade = ui.Put(this,new ColorSurface(ui,false),12,50,386,196);
            hue = ui.Put(this,new ColorSurface(ui,true),12,245,386,34);
            shade.Changed = hue.Changed = SurfaceChanged;

            string[] names = { "HEX", "R", "G", "B" };
            for (int i=0; i<fields.Length; ++i)
            {
                int x = i == 0 ? 22 : 151 + (i-1)*82;
                int width = i == 0 ? 120 : 73;
                ui.Label(this,names[i],x+2,286,width-2,18,12,true,MouseUi.Muted);
                var input = new TextBox {
                    AccessibleName=names[i], BorderStyle=BorderStyle.None, BackColor=MouseUi.Inset,
                    ForeColor=MouseUi.Ink, Font=ui.Face(15), TextAlign=HorizontalAlignment.Center,
                    CharacterCasing=CharacterCasing.Upper
                };
                var frame = ui.Put(this,new MousePanel(ui.S(8),MouseUi.Inset,MouseUi.C(0x363e48)),x,309,width,36);
                frame.Paint += delegate(object sender, PaintEventArgs e)
                {
                    if (input.ContainsFocus || input.ForeColor == NocturneTheme.Danger)
                        MouseUi.Box(e.Graphics,frame.ClientRectangle,ui.S(8),Color.Transparent,
                            input.ForeColor == NocturneTheme.Danger ? NocturneTheme.Danger : MouseUi.Green);
                };
                frame.Click += delegate { input.Focus(); };
                input.Enter += delegate { frame.Invalidate(); input.SelectAll(); };
                input.Leave += delegate { frame.Invalidate(); };
                frame.Controls.Add(input);
                input.SetBounds(ui.S(5),(frame.Height-input.PreferredHeight)/2,frame.Width-ui.S(10),input.PreferredHeight);
                input.TextChanged += FieldChanged;
                fields[i] = input;
            }

            // The same quick colors as the mouse editor, plus neutral grey and black.
            for (int i=0; i<10; ++i)
            {
                int value = i < Palette.Length ? Palette[i] : i == 8 ? 0x808080 : 0;
                var swatch = ui.Button(this,"",18+38*i,363,28,28,
                    () => SetColor(MouseUi.C(value)),MouseStyle.Swatch);
                swatch.AccessibleName = "#" + value.ToString("X6");
                swatch.Value = value;
            }
            error = ui.Label(this,"",22,346,366,18,12,false,NocturneTheme.Danger);
            ui.Put(this,new Panel { BackColor=MouseUi.Line },22,407,366,1);
            original = Sample("Было",22);
            preview = Sample("Стало",91);
            original.BackColor = MouseUi.C(rgb);
            original.AccessibleName = "Вернуть исходный цвет #" + rgb.ToString("X6");
            original.Click += delegate { SetColor(original.BackColor); };
            preview.TabStop = false;
            preview.Cursor = Cursors.Default;
            var cancel = ui.Button(this,"Отмена",178,424,96,36,Close,MouseStyle.Secondary);
            cancel.DialogResult = DialogResult.Cancel;
            CancelButton = cancel;
            choose = ui.Button(this,"Выбрать",284,424,104,36,
                delegate { DialogResult = DialogResult.OK; },MouseStyle.Primary);
            AcceptButton = choose;
            SetColor(original.BackColor);
            ActiveControl = shade;
        }

        private Button Sample(string label, int x)
        {
            var button = new Button { Text=label, FlatStyle=FlatStyle.Flat, Cursor=Cursors.Hand,
                Font=ui.Face(12,true), UseVisualStyleBackColor=false };
            button.FlatAppearance.BorderSize = 0;
            ui.Put(this,button,x,424,66,36);
            button.Paint += delegate(object sender, PaintEventArgs e)
            {
                Color c = button.BackColor;
                e.Graphics.Clear(BackColor);
                MouseUi.Box(e.Graphics,button.ClientRectangle,ui.S(9),c,
                    button.Focused && button.TabStop ? MouseUi.Green : Color.Transparent);
                Color ink = c.R*299 + c.G*587 + c.B*114 > 120000 ? Color.Black : Color.White;
                MouseUi.TextAt(e.Graphics,label,button.Font,button.ClientRectangle,ink,TextFormatFlags.HorizontalCenter);
            };
            return button;
        }

        private void FieldChanged(object sender, EventArgs e)
        {
            if (updating) return;
            Color color;
            if (sender == fields[0])
            {
                string text = fields[0].Text.Trim();
                if (text.StartsWith("#")) text = text.Substring(1);
                int rgb;
                if (text.Length != 6 || !Int32.TryParse(text,NumberStyles.AllowHexSpecifier,
                    CultureInfo.InvariantCulture,out rgb))
                {
                    InvalidField(fields[0],"Введите 6 цифр HEX, например #6779F8");
                    return;
                }
                color = MouseUi.C(rgb);
            }
            else
            {
                byte[] channels = new byte[3];
                for (int i=0; i<3; ++i)
                {
                    if (!Byte.TryParse(fields[i+1].Text,NumberStyles.None,CultureInfo.InvariantCulture,out channels[i]))
                    {
                        InvalidField(fields[i+1],"Введите число от 0 до 255");
                        return;
                    }
                }
                color = Color.FromArgb(channels[0],channels[1],channels[2]);
            }
            SetColor(color,(TextBox)sender);
        }

        private void InvalidField(TextBox input,string message)
        {
            choose.Enabled = false;
            error.Text = message;
            foreach (var box in fields)
            {
                box.ForeColor = box == input ? NocturneTheme.Danger : MouseUi.Ink;
                box.Parent.Invalidate();
            }
        }

        private void SetColor(Color color, TextBox input = null)
        {
            int max = Math.Max(color.R,Math.Max(color.G,color.B));
            int min = Math.Min(color.R,Math.Min(color.G,color.B));
            // Neutral colors do not define a hue. Keep it available for the next drag.
            if (max != min) hue.X = color.GetHue()/360.0;
            shade.X = max == 0 ? 0 : 1 - (double)min/max;
            shade.Y = 1 - max/255.0;
            UpdatePreview(color,input);
        }

        private void SurfaceChanged()
        {
            Color pure = MouseUi.C(LightingPatterns.Hue(360*hue.X));
            Func<byte,int> component = c => (int)Math.Round((255 - (255-c)*shade.X)*(1-shade.Y));
            UpdatePreview(Color.FromArgb(component(pure.R),component(pure.G),component(pure.B)),null);
        }

        private void UpdatePreview(Color color, TextBox input)
        {
            SelectedRgb = color.ToArgb() & 0xffffff;
            shade.Tint = MouseUi.C(LightingPatterns.Hue(360*hue.X));
            shade.Invalidate();
            hue.Invalidate();
            preview.BackColor = color;
            string hex = "#" + (color.ToArgb() & 0xffffff).ToString("X6");
            preview.AccessibleName = "Новый цвет " + hex;
            choose.Enabled = true;
            error.Text = "";
            updating = true;
            try
            {
                string[] values = { hex, color.R.ToString(), color.G.ToString(), color.B.ToString() };
                for (int i=0; i<fields.Length; ++i)
                {
                    var box = fields[i];
                    if (box != input) box.Text = values[i];
                    if (box.ForeColor != MouseUi.Ink) { box.ForeColor = MouseUi.Ink; box.Parent.Invalidate(); }
                }
            }
            finally { updating = false; }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            MouseUi.Box(e.Graphics,ClientRectangle,ui.S(16),Color.Transparent,MouseUi.C(0x404750));
        }

        protected override void Dispose(bool disposing)
        {
            base.Dispose(disposing);
            if (disposing) ui.Dispose();
        }

        private sealed class ColorSurface : Control
        {
            private readonly MouseUi ui;
            private readonly bool strip;
            internal double X, Y;
            internal Color Tint;
            internal Action Changed;

            internal ColorSurface(MouseUi ui, bool strip)
            {
                this.ui = ui;
                this.strip = strip;
                DoubleBuffered = true;
                TabStop = true;
                BackColor = MouseUi.Page;
                AccessibleName = strip ? "Оттенок" : "Насыщенность и яркость";
                Cursor = Cursors.Cross;
            }

            private Rectangle Track
            {
                get { return Rectangle.Inflate(ClientRectangle,-ui.S(10),-ui.S(10)); }
            }

            protected override void OnPaint(PaintEventArgs e)
            {
                var g = e.Graphics;
                var r = Track;
                g.SmoothingMode = SmoothingMode.AntiAlias;
                int radius = ui.S(strip ? 7 : 10);
                using (var path = NocturneTheme.Rounded(r,radius))
                using (var brush = new LinearGradientBrush(r,Color.White,Tint,0f))
                {
                    if (strip)
                    {
                        brush.InterpolationColors = new ColorBlend {
                            Colors = new[] {Color.Red,Color.Yellow,Color.Lime,Color.Cyan,Color.Blue,Color.Magenta,Color.Red},
                            Positions = new[] {0f,1f/6,2f/6,.5f,4f/6,5f/6,1f}
                        };
                    }
                    g.FillPath(brush,path);
                    if (!strip)
                    {
                        using (var dark = new LinearGradientBrush(r,Color.FromArgb(0,0,0,0),Color.Black,90f))
                            g.FillPath(dark,path);
                    }
                }
                if (Focused && ShowFocusCues)
                    MouseUi.Box(g,Rectangle.Inflate(r,ui.S(3),ui.S(3)),radius+ui.S(3),Color.Transparent,MouseUi.Green);
                int x = r.Left + (int)Math.Round(X*(r.Width-1));
                int y = r.Top + (strip ? r.Height/2 : (int)Math.Round(Y*(r.Height-1)));
                int d = ui.S(strip ? 8 : 7);
                var ring = new Rectangle(x-d,y-d,2*d,2*d);
                if (strip)
                    using (var fill = new SolidBrush(MouseUi.C(LightingPatterns.Hue(360*X)))) g.FillEllipse(fill,ring);
                using (var shadow = new Pen(Color.FromArgb(130,0,0,0),4*ui.Scale)) g.DrawEllipse(shadow,ring);
                using (var pen = new Pen(Color.White,2*ui.Scale)) g.DrawEllipse(pen,ring);
            }

            private static double Clamp(double x) { return Math.Min(1,Math.Max(0,x)); }

            private void MoveTo(Point point)
            {
                var r = Track;
                X = Clamp((point.X-r.Left)/(double)(r.Width-1));
                if (!strip) Y = Clamp((point.Y-r.Top)/(double)(r.Height-1));
                Changed();
            }

            protected override void OnMouseDown(MouseEventArgs e)
            {
                base.OnMouseDown(e);
                if (e.Button != MouseButtons.Left) return;
                Focus();
                Capture = true;
                MoveTo(e.Location);
            }
            protected override void OnMouseMove(MouseEventArgs e)
            {
                base.OnMouseMove(e);
                if (Capture && e.Button == MouseButtons.Left) MoveTo(e.Location);
            }
            protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
            protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }

            protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
            {
                double step = ((keyData & Keys.Shift) == 0 ? 1.0 : 10.0)/(strip ? 360 : 255);
                switch (keyData & Keys.KeyCode)
                {
                    case Keys.Left: X = Clamp(X-step); break;
                    case Keys.Right: X = Clamp(X+step); break;
                    case Keys.Up: if (strip) X = Clamp(X+step); else Y = Clamp(Y-step); break;
                    case Keys.Down: if (strip) X = Clamp(X-step); else Y = Clamp(Y+step); break;
                    default: return base.ProcessCmdKey(ref msg,keyData);
                }
                Changed();
                return true;
            }
        }
    }
}
