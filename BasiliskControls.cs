using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Windows.Forms;

namespace BarracudaOverlay
{
    // Geometry is expressed in 96-DPI pixels. Scale edges, including shared edges, only once.
    internal sealed class MouseUi : IDisposable
    {
        internal static Color C(int rgb) { return Color.FromArgb(unchecked((int)0xff000000) | rgb); }
        internal static readonly Color Green = C(0xa2e954), Ink = C(0xf2f5fa), Muted = C(0xa4b1c2),
            Page = C(0x181b20), Card = C(0x1d2128), Line = C(0x2e333c), Inset = C(0x101419);
        private readonly Dictionary<int, Font> fonts = new Dictionary<int, Font>();
        internal readonly float Scale;
        internal MouseUi(float scale) { Scale = scale; }
        internal int S(float n) { return (int)Math.Round(n * Scale); }
        internal Font Face(int size = 14, bool bold = false)
        {
            int key = bold ? -size : size;
            Font f;
            if (!fonts.TryGetValue(key, out f))
                fonts[key] = f = new Font(bold ? "Segoe UI Semibold" : "Segoe UI", (float)Math.Floor(size * Scale), GraphicsUnit.Pixel);
            return f;
        }
        public void Dispose() { foreach (var f in fonts.Values) f.Dispose(); }

        [System.Runtime.InteropServices.DllImport("uxtheme.dll", CharSet=System.Runtime.InteropServices.CharSet.Unicode)]
        private static extern int SetWindowTheme(IntPtr window,string app,string id);

        private static void ThemeScrollBar(object sender,EventArgs e)
        {
            if (!SystemInformation.HighContrast) SetWindowTheme(((Control)sender).Handle,"DarkMode_Explorer",null);
        }

        internal T Put<T>(Control parent, T item, int x, int y, int w, int h) where T : Control
        {
            item.Bounds = Rectangle.FromLTRB(S(x), S(y), S(x + w), S(y + h));
            // TextBox and ListBox own native scroll bars. Grids create child scroll bars instead.
            var edit=item as TextBox;
            if (item is ListBox || edit!=null && edit.Multiline)
                item.HandleCreated+=ThemeScrollBar;
            if (item is DataGridView)
                foreach (ScrollBar bar in item.Controls.OfType<ScrollBar>()) bar.HandleCreated+=ThemeScrollBar;
            parent.Controls.Add(item);
            return item;
        }
        internal const TextFormatFlags Flags = TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix |
            TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter;
        internal static int Measure(string text, Font font)
        {
            return TextRenderer.MeasureText(text, font, new Size(int.MaxValue,int.MaxValue), Flags).Width;
        }
        internal static void TextAt(Graphics g, string text, Font f, Rectangle r, Color c,
            TextFormatFlags align = TextFormatFlags.Left)
        {
            TextRenderer.DrawText(g, text, f, r, c, Flags | align);
        }
        internal static void Box(Graphics g, Rectangle r, float radius, Color fill, Color edge)
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            var bounds = new RectangleF(r.X, r.Y, r.Width - 1, r.Height - 1);
            if (fill.A != 0)
                using (var b = new SolidBrush(fill)) NocturneTheme.FillRounded(g, b, bounds, radius);
            if (edge.A != 0)
                using (var p = new Pen(edge)) NocturneTheme.DrawRounded(g, p, bounds, radius);
        }
        internal Label Label(Control parent, string text, int x, int y, int w, int h,
            int size = 14, bool bold = false, Color? color = null, bool right = false)
        {
            return Put(parent, new MouseLabel {
                Text = text, AutoSize = false, BackColor = Color.Transparent, ForeColor = color ?? Ink,
                Font = Face(size, bold), UseMnemonic = false, RightAligned = right
            }, x, y, w, h);
        }
        internal int Note(Control parent, string text, int x, int y, int w, Color? color = null)
        {
            string line = "";
            int top = y;
            int available = S(x+w)-S(x);
            foreach (string word in text.Split(' '))
            {
                string next = line.Length == 0 ? word : line + " " + word;
                if (line.Length > 0 && Measure(next, Face(13)) > available)
                {
                    Label(parent, line, x, y, w, 20, 13, false, color ?? Muted);
                    y += 20;
                    line = word;
                }
                else line = next;
            }
            Label(parent, line, x, y, w, 20, 13, false, color ?? Muted);
            return y + 20 - top;
        }
        internal MouseButton Button(Control parent, string text, int x, int y, int w, int h,
            Action action, MouseStyle style = MouseStyle.Link, bool selected = false, int size = 13)
        {
            var b = new MouseButton(this, style, selected) { Text = text, AccessibleName = text,
                Font = Face(size, style == MouseStyle.Tab || style == MouseStyle.Primary ||
                    style == MouseStyle.Secondary || (selected && (style == MouseStyle.Step || style == MouseStyle.Segment))) };
            b.Click += delegate { action(); };
            return Put(parent, b, x, y, w, h);
        }
        internal MouseSelect Select(Control parent, string name, string[] items, int selected, int x, int y,
            int w, Action<int> action, bool profile = false)
        {
            var box = new MouseSelect(this, profile) { AccessibleName = name, Font = Face() };
            box.Items.AddRange(items);
            box.SelectedIndex = selected;
            box.SelectedIndexChanged += delegate { action(box.SelectedIndex); };
            return Put(parent, box, x, y, w, profile ? 34 : 36);
        }
    }

    internal sealed class MouseLabel : Label
    {
        internal bool RightAligned;
        protected override void OnPaint(PaintEventArgs e)
        {
            MouseUi.TextAt(e.Graphics, Text, Font, ClientRectangle, ForeColor,
                TextFormatFlags.EndEllipsis | (RightAligned ? TextFormatFlags.Right : TextFormatFlags.Left));
        }
    }

    internal sealed class MousePanel : Panel
    {
        private readonly float radius;
        private readonly Color edge;
        internal bool Hero;
        internal MousePanel(float radius, Color fill, Color edge)
        {
            DoubleBuffered = true;
            SetStyle(ControlStyles.ResizeRedraw, true);
            this.radius = radius;
            this.edge = edge;
            BackColor = fill;
            TabStop = false;
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            if (radius > 0 && Width > 1 && Height > 1)
            {
                g.Clear(Parent.BackColor);
                MouseUi.Box(g, ClientRectangle, radius, BackColor, edge);
                if (Hero)
                {
                    using (var clip = NocturneTheme.Rounded(new RectangleF(1,1,Width-2,Height-2), radius))
                    using (var gradient = new LinearGradientBrush(ClientRectangle, MouseUi.C(0x1c2229), MouseUi.C(0x101418), 20f))
                    using (var ellipse = new GraphicsPath())
                    {
                        g.FillPath(gradient, clip);
                        ellipse.AddEllipse(.37f*Width, -.87f*Height, .84f*Width, 2.5f*Height);
                        using (var glow = new PathGradientBrush(ellipse))
                        {
                            glow.InterpolationColors = new ColorBlend {
                                Positions = new[] { 0f, .48f, 1f },
                                Colors = new[] { Color.FromArgb(0,23,30,35), MouseUi.C(0x171e23), MouseUi.C(0x263135) }
                            };
                            g.FillPath(glow, clip);
                        }
                    }
                }
            }
            base.OnPaint(e);
        }
    }

    internal sealed class MouseSelect : NocturneSettingsComboBox
    {
        private readonly MouseUi ui;
        private readonly bool profile;
        private bool hot;
        internal MouseSelect(MouseUi ui, bool profile)
        {
            this.ui = ui;
            this.profile = profile;
            Cursor = Cursors.Hand;
            BackColor = profile ? MouseUi.C(0x12171c) : MouseUi.Inset;
        }
        protected override int MinimumMenuWidth
        {
            get { return Items.Max(item => MouseUi.Measure(item.ToString(), Font)) + ui.S(66); }
        }
        protected override int MenuRowHeight { get { return ui.S(34); } }
        protected override void ConfigureMenu(ToolStripDropDownMenu menu)
        {
            menu.Renderer = new MouseMenuRenderer(ui);
        }

        private sealed class MouseMenuRenderer : ToolStripRenderer
        {
            private readonly MouseUi ui;
            internal MouseMenuRenderer(MouseUi ui) { this.ui = ui; }
            protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e)
            {
                e.Graphics.Clear(MouseUi.Page);
                MouseUi.Box(e.Graphics,e.ToolStrip.ClientRectangle,18,MouseUi.Page,MouseUi.C(0x353d47));
            }
            protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e)
            {
                if (e.Item.Selected)
                    MouseUi.Box(e.Graphics,new Rectangle(Point.Empty,e.Item.Size),ui.S(7),MouseUi.C(0x333840),Color.Transparent);
            }
            protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
            {
                var item = (ToolStripMenuItem)e.Item;
                var r = new Rectangle(ui.S(11),0,item.Width-ui.S(42),item.Height);
                MouseUi.TextAt(e.Graphics,item.Text,ui.Face(),r,MouseUi.Ink);
                if (!item.Checked) return;
                int d = ui.S(17);
                NocturneIcons.Draw(e.Graphics,NocturneIcon.Check,
                    new RectangleF(item.Width-ui.S(27),(item.Height-d)/2,d,d),MouseUi.Green);
            }
        }
        protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); hot = true; Invalidate(); }
        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); hot = false; Invalidate(); }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(Parent.BackColor);
            MouseUi.Box(g, ClientRectangle, ui.S(8), Enabled ? BackColor : MouseUi.C(0x171b21),
                Focused && ShowFocusCues ? MouseUi.Green : MouseUi.C(!Enabled ? 0x292f37 : hot || DroppedDown ? 0x59616b : 0x353d47));
            int x = ui.S(profile ? 34 : 11);
            if (SelectedIndex >= 0)
                MouseUi.TextAt(g, Items[SelectedIndex].ToString(), Font, new Rectangle(x,0,Width-x-ui.S(26),Height),
                    Enabled ? MouseUi.Ink : MouseUi.C(0x868a90),TextFormatFlags.EndEllipsis);
            g.ScaleTransform(ui.Scale, ui.Scale);
            using (var p = new Pen(MouseUi.C(Enabled ? 0xacb7c4 : 0x636b73), 1.25f))
            {
                float cx = Width / ui.Scale - 18, cy = Height / ui.Scale / 2;
                g.DrawLines(p, new[] { new PointF(cx-3.5f,cy-2),new PointF(cx,cy+1.5f),new PointF(cx+3.5f,cy-2) });
                if (!profile) return;
                p.Width = 1;
                g.DrawEllipse(p, 16, 11, 5.3f, 5.3f);
                g.DrawArc(p, 12.5f, 17.5f, 12, 9, 180, 180);
                g.DrawLine(p, 12, 22, 25, 22);
            }
        }
    }

    internal enum MouseStyle { Link, Import, Tab, Step, Segment, Assignment, Mapping, Swatch, Picker, Nudge, Secondary, Primary, Close }

    internal sealed class MouseButton : Button
    {
        private readonly MouseUi ui;
        private readonly MouseStyle style;
        private bool selected;
        internal void SetSelected(bool value)
        {
            selected = value;
            Invalidate();
        }
        internal int Value { get; set; }
        internal string MappingAction { get; set; }
        private bool Hot, Down;
        internal MouseButton(MouseUi ui, MouseStyle style, bool selected)
        {
            this.ui = ui;
            this.style = style;
            this.selected = selected;
            SetStyle(ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer, true);
            FlatStyle = FlatStyle.Flat;
            FlatAppearance.BorderSize = 0;
            UseVisualStyleBackColor = false;
            Cursor = Cursors.Hand;
            UseMnemonic = false;
        }
        protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); Hot = true; Invalidate(); }
        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); Hot = false; Invalidate(); }
        protected override void OnMouseDown(MouseEventArgs e) { base.OnMouseDown(e); Down = e.Button == MouseButtons.Left; Invalidate(); }
        protected override void OnMouseUp(MouseEventArgs e) { Down = false; base.OnMouseUp(e); Invalidate(); }
        protected override void OnMouseCaptureChanged(EventArgs e) { base.OnMouseCaptureChanged(e); Down = false; Invalidate(); }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(Parent.BackColor);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            bool hover = Enabled && Hot;
            Color green = MouseUi.Green, muted = MouseUi.Muted, clear = Color.Transparent;
            Color ink = hover ? Color.White : MouseUi.C(0xc6d1de);
            Color over = MouseUi.C(Down ? 0x3c4652 : 0x292f37);
            var align = TextFormatFlags.HorizontalCenter;
            var r = ClientRectangle;
            int mid = Height / 2;
            switch (style)
            {
                case MouseStyle.Import:
                    using (var pen = new Pen(green, ui.Scale))
                    {
                        int cx = ui.S(8), d = ui.S(3);
                        g.DrawLine(pen,cx,mid-ui.S(7),cx,mid+ui.S(2));
                        g.DrawLines(pen,new[]{new Point(cx-d,mid-1), new Point(cx,mid+ui.S(2)),new Point(cx+d,mid-1)});
                        g.DrawLines(pen,new[]{new Point(ui.S(2),mid+d),new Point(ui.S(2),mid+2*d),
                            new Point(ui.S(14),mid+2*d),new Point(ui.S(14),mid+d)});
                    }
                    align = TextFormatFlags.Right;
                    break;
                case MouseStyle.Link: align = TextFormatFlags.Right; break;
                case MouseStyle.Tab:
                    ink = selected ? green : hover ? Color.White : muted;
                    int bar = ui.S(3);
                    if (selected) MouseUi.Box(g, new Rectangle(0,Height-bar,Width,bar),bar/2f,green,green);
                    break;
                case MouseStyle.Step:
                    MouseUi.Box(g,r,ui.S(8),selected ? MouseUi.C(0x26361e) : hover ? over : MouseUi.C(0x13171c),
                        MouseUi.C(selected ? 0x8cca4c : 0x323944));
                    ink = selected ? green : MouseUi.C(0xc5cfdb);
                    if (selected)
                    {
                        int offset = Math.Min(Width - MouseUi.Measure(Text,Font) - ui.S(4),ui.S(Font.Size / ui.Scale < 14 ? 9 : 13));
                        if (offset >= ui.S(7))
                        {
                            int left = (Width - MouseUi.Measure(Text,Font) - offset) / 2;
                            using (var b = new SolidBrush(MouseUi.C(Value))) g.FillEllipse(b,left,mid-ui.S(2),ui.S(5),ui.S(5));
                            r.X += offset/2;
                        }
                    }
                    break;
                case MouseStyle.Segment:
                    if (selected || hover) MouseUi.Box(g,r,ui.S(7),selected ? MouseUi.C(0x333840) : over,clear);
                    ink = selected ? Color.White : MouseUi.C(0xb8c5d5);
                    break;
                case MouseStyle.Assignment:
                    MouseUi.Box(g,r,ui.S(8),selected ? MouseUi.C(0x293720) : hover ? over : MouseUi.Card,
                        selected ? MouseUi.C(0x6a9241) : hover ? MouseUi.C(0x59616b) : MouseUi.Line);
                    ink = selected ? green : MouseUi.Ink;
                    break;
                case MouseStyle.Mapping:
                    if (MappingAction!=null)
                    {
                        if (selected || hover) MouseUi.Box(g,r,ui.S(8),
                            selected ? MouseUi.C(0x273329) : over,selected ? MouseUi.C(0x44583b) : clear);
                        var badge=new Rectangle(ui.S(6),mid-ui.S(11),ui.S(22),ui.S(22));
                        MouseUi.Box(g,badge,ui.S(6),selected ? green : MouseUi.C(0x2a3038),clear);
                        MouseUi.TextAt(g,Value.ToString(),ui.Face(12,true),badge,selected ? Color.Black : muted,align);
                        bool stack=Height>=ui.S(40) && Width<ui.S(300);
                        int left=ui.S(36);
                        int split=stack ? Width-ui.S(5) : Math.Min(ui.S(196),Math.Max(ui.S(147),Width/2));
                        int line=stack ? Height/2 : Height;
                        MouseUi.TextAt(g,Text,Font,new Rectangle(left,0,split-left,line),MouseUi.Ink,TextFormatFlags.EndEllipsis);
                        int x=stack ? left : split+ui.S(5);
                        MouseUi.TextAt(g,MappingAction,ui.Face(stack ? 12 : 13),
                            new Rectangle(x,stack ? line : 0,Width-x-ui.S(6),line),
                            selected ? green : muted,TextFormatFlags.EndEllipsis | (stack ? TextFormatFlags.Left : TextFormatFlags.Right));
                        if (Focused && ShowFocusCues) MouseUi.Box(g,r,ui.S(8),clear,green);
                        return;
                    }
                    if (selected) MouseUi.Box(g,r,ui.S(6),MouseUi.C(0x293720),clear);
                    ink = hover ? Color.White : selected ? green : MouseUi.C(0xb7c1ce);
                    MouseUi.TextAt(g,Value.ToString(),ui.Face(12),new Rectangle(ui.S(6),0,ui.S(18),Height),ink,align);
                    r.X = ui.S(32);
                    r.Width -= r.X;
                    align = TextFormatFlags.Left;
                    break;
                case MouseStyle.Swatch:
                    int diameter = ui.S(20);
                    using (var color = new SolidBrush(MouseUi.C(Value)))
                        g.FillEllipse(color, (Width-diameter)/2f, (Height-diameter)/2f,diameter,diameter);
                    if (selected || hover)
                        using (var pen = new Pen(hover ? muted : Color.White,ui.Scale))
                            g.DrawEllipse(pen,1,1,Width-2,Height-2);
                    break;
                case MouseStyle.Picker:
                    MouseUi.Box(g,r,ui.S(6),MouseUi.C(0x13171d),hover ? muted : MouseUi.C(0x48515a));
                    using (var b = new SolidBrush(MouseUi.C(Value)))
                        g.FillRectangle(b,ui.S(5),ui.S(6),Width-ui.S(10),Height-ui.S(12));
                    break;
                case MouseStyle.Nudge: ink = hover ? green : muted; break;
                case MouseStyle.Close:
                    if (hover) MouseUi.Box(g,r,ui.S(8),over,clear);
                    break;
                case MouseStyle.Primary:
                    MouseUi.Box(g,r,ui.S(9),!Enabled ? MouseUi.C(0x485f34) : hover ? MouseUi.C(0xb8fa74) : green,clear);
                    ink = Enabled ? MouseUi.C(0x19230f) : MouseUi.C(0xb6c1ca);
                    break;
                case MouseStyle.Secondary:
                    MouseUi.Box(g,r,ui.S(9),MouseUi.C(hover ? 0x333943 : 0x272d35),MouseUi.C(0x363c45));
                    ink = MouseUi.Ink;
                    break;
            }
            if (!Enabled && style != MouseStyle.Primary) ink = MouseUi.C(0x858b96);
            if (Down && hover) r.Offset(0,1);
            MouseUi.TextAt(g,Text,Font,r,ink,align | TextFormatFlags.EndEllipsis);
            if (Focused && ShowFocusCues) MouseUi.Box(g,ClientRectangle,ui.S(6),clear,green);
        }
    }

    internal sealed class MouseSwitch : CheckBox
    {
        private readonly MouseUi ui;
        private bool hot;
        internal MouseSwitch(MouseUi ui)
        {
            this.ui = ui;
            BackColor = Color.Transparent;
            Cursor = Cursors.Hand;
            AutoSize = false;
            DoubleBuffered = true;
            // CheckBox skips background painting when opaque, leaving stale pixels in the paint buffer.
            SetStyle(ControlStyles.Opaque, false);
        }
        protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); hot = true; Invalidate(); }
        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); hot = false; Invalidate(); }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            int left = Width - ui.S(31), top = (Height - ui.S(17))/2;
            if (Text.Length > 0) MouseUi.TextAt(g,Text,Font,new Rectangle(0,0,left-ui.S(8),Height),
                MouseUi.C(0xb8c5d5),TextFormatFlags.Right);
            Color track = !Enabled ? MouseUi.C(0x30363e) : Checked ? MouseUi.Green : MouseUi.C(0x434b55);
            MouseUi.Box(g,new Rectangle(left,top,ui.S(31),ui.S(17)),ui.S(8),track,
                Enabled && (hot || Focused && ShowFocusCues) ? MouseUi.Ink : track);
            using (var b = new SolidBrush(MouseUi.C(!Enabled ? 0x85898f : Checked ? 0x1d2b14 : 0xe4e9ef)))
                g.FillEllipse(b,left+ui.S(Checked ? 17 : 3),top+ui.S(3),ui.S(11),ui.S(11));
        }
    }

    // Keep native repeat, accessibility and keyboard input in standalone number editors.
    internal sealed class MouseStepper : NumericUpDown
    {
        internal MouseStepper()
        {
            BorderStyle=BorderStyle.FixedSingle;
            TextAlign=HorizontalAlignment.Center;
            foreach(Control child in Controls)
            {
                if(child is TextBox) continue;
                child.Paint+=PaintArrows;
                child.MouseMove+=delegate {child.Invalidate();};
                child.MouseLeave+=delegate {child.Invalidate();};
            }
        }

        private void PaintArrows(object sender,PaintEventArgs e)
        {
            var buttons=(Control)sender;
            var cursor=buttons.PointToClient(Cursor.Position);
            int w=buttons.Width,h=buttons.Height;
            e.Graphics.SmoothingMode=SmoothingMode.AntiAlias;
            for(int i=0;i<2;i++)
            {
                var half=new Rectangle(0,i*h/2,w,(i+1)*h/2-i*h/2);
                bool hover=Enabled && half.Contains(cursor);
                using(var brush=new SolidBrush(hover?MouseUi.C(0x3a434c):MouseUi.C(0x252b32)))
                    e.Graphics.FillRectangle(brush,half);
                float x=w*.5f,y=half.Top+half.Height*.5f,d=Math.Min(w*.19f,half.Height*.27f);
                float dy=i==0?d*.5f:-d*.5f;
                using(var pen=new Pen(!Enabled?Color.Gray:hover?MouseUi.Green:MouseUi.Muted,Math.Max(1.3f,d*.45f)))
                    e.Graphics.DrawLines(pen,new[]{new PointF(x-d,y+dy),new PointF(x,y-dy),new PointF(x+d,y+dy)});
            }
        }
    }

    // Keep NumericUpDown's validation, exact values and keyboard handling, replacing only the spinner.
    internal sealed class MouseNumber : NumericUpDown
    {
        internal bool HideSpinner;
        internal void CommitText() { if (UserEdit && !IsDisposed) ValidateEditText(); }
        internal MouseNumber()
        {
            BorderStyle = BorderStyle.None;
            TextAlign = HorizontalAlignment.Center;
            ForeColor = MouseUi.Ink;
            BackColor = MouseUi.C(0x12161c);
        }
        protected override void OnCreateControl()
        {
            base.OnCreateControl();
            // UpDownBase always reserves the system spinner width, even if it is hidden.
            // Size the actual edit to the requested width and clip the spinner out of hit testing.
            var editor = Controls.OfType<TextBox>().Single();
            if (HideSpinner)
                foreach (Control child in Controls) if (child!=editor) child.Visible=false;
            if (Region != null) return;
            int requested = Width;
            Width += Width-editor.Width;
            Region = new Region(new Rectangle(0,0,requested,Height));
        }
        protected override bool ProcessCmdKey(ref Message msg, Keys key)
        {
            if (key != Keys.Enter) return base.ProcessCmdKey(ref msg,key);
            ValidateEditText();
            Select(0,Text.Length);
            return true;
        }
    }

    internal sealed class BasiliskTrack : Control
    {
        private readonly MouseUi ui;
        private readonly NumericUpDown number;
        private bool hot;
        internal BasiliskTrack(MouseUi ui, NumericUpDown number)
        {
            this.ui = ui;
            this.number = number;
            AccessibleName = number.AccessibleName;
            AccessibleDescription = number.Value.ToString();
            AccessibleRole = AccessibleRole.Slider;
            DoubleBuffered = true;
            Cursor = Cursors.Hand;
            number.ValueChanged += delegate { AccessibleDescription = number.Value.ToString(); Invalidate(); };
        }
        protected override bool IsInputKey(Keys key)
        {
            return key == Keys.Left || key == Keys.Up || key == Keys.Down || key == Keys.Right || base.IsInputKey(key);
        }
        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            switch (e.KeyCode)
            {
                case Keys.Left: case Keys.Down: number.DownButton(); break;
                case Keys.Right: case Keys.Up: number.UpButton(); break;
                case Keys.Home: number.Value = number.Minimum; break;
                case Keys.End: number.Value = number.Maximum; break;
                default: return;
            }
            e.SuppressKeyPress = true;
        }
        protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
        protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }
        protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); hot = true; Invalidate(); }
        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); hot = false; Invalidate(); }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(Parent.BackColor);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            int edge = ui.S(12);
            float y = Height / 2f, x = edge + (Width - 2*edge) *
                (float)((number.Value - number.Minimum)/(number.Maximum - number.Minimum));
            using (var pen = new Pen(MouseUi.C(0x3e4651),ui.S(4)) { StartCap=LineCap.Round, EndCap=LineCap.Round })
            using (var b = new SolidBrush(MouseUi.Green))
            {
                g.DrawLine(pen,ui.S(8),y,Width-ui.S(8),y);
                pen.Color = MouseUi.Green;
                g.DrawLine(pen,ui.S(8),y,x,y);
                if (hot || Capture || (Focused && ShowFocusCues))
                    using (var halo = new SolidBrush(Color.FromArgb(40,MouseUi.Green)))
                        g.FillEllipse(halo,x-ui.S(11),y-ui.S(11),ui.S(22),ui.S(22));
                float r = ui.S(13)/2f;
                g.FillEllipse(b,x-r,y-r,2*r,2*r);
            }
        }
        private void SetValue(int x)
        {
            int edge = ui.S(12);
            decimal part = Math.Min(1m,Math.Max(0m,(decimal)(x-edge)/Math.Max(1,Width-2*edge)));
            decimal steps = (number.Maximum-number.Minimum)/number.Increment;
            number.Value = number.Minimum + Math.Round(part*steps)*number.Increment;
        }
        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button == MouseButtons.Left) { Focus(); Capture = true; SetValue(e.X); }
        }
        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (Capture && e.Button == MouseButtons.Left) SetValue(e.X);
        }
    }
}
