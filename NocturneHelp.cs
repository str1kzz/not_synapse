using System;
using System.Drawing;
using System.Linq;
using System.Drawing.Drawing2D;
using System.Runtime.CompilerServices;
using System.Windows.Forms;

namespace BarracudaOverlay
{
    internal sealed class HelpTopic
    {
        internal readonly string Title, Body, Advice;
        internal readonly NocturneIcon Icon;
        internal readonly bool Warning;

        internal HelpTopic(string title, string body, string advice, NocturneIcon icon = NocturneIcon.Info, bool warning = false)
        {
            Title = title;
            Body = body;
            Advice = advice;
            Icon = icon;
            Warning = warning;
        }
    }

    // One session per visible dialog. The overlay itself never gets a hit-test surface.
    internal sealed class NocturneHelp : IMessageFilter
    {
        private static readonly ConditionalWeakTable<Control, Func<HelpTopic>> bindings =
            new ConditionalWeakTable<Control, Func<HelpTopic>>();
        private readonly Form owner;
        private readonly Func<Point> pointer;
        private readonly Timer timer = new Timer { Interval = 70 };
        private Control target;
        private HelpCard card;
        private HelpTopic topic;
        private Rectangle anchor;
        private int started;
        private bool pinned, keyboard, watching;

        internal static void Bind(Control control, Func<HelpTopic> provider)
        {
            bindings.Remove(control);
            bindings.Add(control,provider);
        }

        internal static void Bind(Control control, string name)
        {
            Bind(control, () => HelpTopics.Get(name));
        }

        internal static HelpTopic Lookup(Control control)
        {
            var badge = control as HelpBadge;
            if (badge != null && !(badge.Parent is Form)) control = badge.Parent;
            if (control == null) return null;
            Func<HelpTopic> provider;
            return bindings.TryGetValue(control,out provider) ? provider() : HelpTopics.ForControl(control);
        }

        internal static void Mark(Control title, int offset = 0)
        {
            var entry = Lookup(title);
            if (entry == null || title.Controls.OfType<HelpBadge>().Any()) return;
            title.AccessibleDescription = entry.Body + " " + entry.Advice;
            var mark = new HelpBadge { AccessibleName = "Подсказка. " + entry.Title };
            title.Controls.Add(mark);
            Action arrange = delegate {
                float scale = title.Font.SizeInPoints * 96f / 72f / 14f;
                if (title is NocturneSettingsCheckBox) scale = title.Height / 30f;
                int size = Math.Min(title.Height, Math.Max(16,(int)Math.Round(20 * scale)));
                int text = title is MouseLabel ? MouseUi.Measure(title.Text,title.Font) :
                    NocturneSettingsText.MeasureText(title.Text,title.Font,4096,false).Width;
                int x = text + (int)Math.Round((offset + 5)*scale);
                mark.SetBounds(x,(title.Height-size)/2,size,size);
                mark.Visible = size >= 14 && x+size <= title.Width;
            };
            title.SizeChanged += delegate { arrange(); };
            title.FontChanged += delegate { arrange(); };
            title.TextChanged += delegate { arrange(); };
            arrange();
        }

        internal static void Install(Form form) { new NocturneHelp(form); }

        internal NocturneHelp(Form form, Func<Point> pointer = null)
        {
            owner = form;
            this.pointer = pointer ?? (() => Cursor.Position);
            timer.Tick += delegate { Check(); };
            owner.Activated += delegate { Watch(true); };
            owner.Deactivate += delegate { Watch(false); };
            owner.VisibleChanged += delegate {
                if (!owner.Visible || owner is NocturneUpdateNotification) Watch(owner.Visible);
            };
            owner.LocationChanged += delegate { Hide(); };
            owner.SizeChanged += delegate { Hide(); };
            owner.Disposed += delegate {
                Watch(false);
                timer.Dispose();
                if (card != null) card.Dispose();
            };
        }

        private void Watch(bool enable)
        {
            if (watching == enable) return;
            watching = enable;
            if (enable) Application.AddMessageFilter(this);
            else { Application.RemoveMessageFilter(this); Hide(); }
        }

        internal void Hide()
        {
            timer.Stop();
            if (card != null && !card.IsDisposed) card.Hide();
            var badge = target as HelpBadge;
            if (badge != null && !badge.IsDisposed) badge.Lit = false;
            target = null;
            pinned = keyboard = false;
        }

        // Descend from the parent so controls disabled by Synapse still explain why.
        internal Control AtPoint(Point screen)
        {
            Control current = owner;
            if (!owner.ClientRectangle.Contains(owner.PointToClient(screen))) return null;
            while (current.HasChildren)
            {
                var child = current.GetChildAtPoint(current.PointToClient(screen),GetChildAtPointSkip.Invisible);
                if (child == null || child == current) break;
                current = child;
            }
            return current;
        }

        private void Request(Control source, bool byKey, bool pin)
        {
            if (pinned && !pin) return;
            if (source == target && !pin && !byKey) return;
            if (source == target && pin && pinned) { Hide(); return; }
            Hide();
            while (source != null && source != owner)
            {
                topic = Lookup(source);
                if (topic != null) break;
                source = source.Parent;
            }
            if (source == null || source == owner) return;
            target = source;
            pinned = pin;
            keyboard = byKey;
            anchor = target.RectangleToScreen(target.ClientRectangle);
            started = Environment.TickCount;
            timer.Start();
            if (byKey || pin) Present();
        }

        private void Present()
        {
            if (card == null || card.IsDisposed) card = new HelpCard();
            var badge = target as HelpBadge;
            if (badge != null) badge.Lit = true;
            card.Present(owner,anchor,topic);
        }

        private void Check()
        {
            if (target == null || target.IsDisposed || !target.Visible || !target.IsHandleCreated ||
                !owner.Visible || target.FindForm() != owner || anchor != target.RectangleToScreen(target.ClientRectangle) ||
                (!pinned && !keyboard && !anchor.Contains(pointer())))
            {
                Hide();
                return;
            }
            if (card != null && card.Visible) return;
            if (unchecked(Environment.TickCount-started) >= (target is HelpBadge ? 120 : 420)) Present();
        }

        public bool PreFilterMessage(ref Message msg)
        {
            if (!watching || owner.IsDisposed || msg.Msg < 0xa1 || msg.Msg > 0x20e) return false;
            // Several dialogs and the tray share a UI thread. Never intercept a sibling's input.
            var source = Control.FromChildHandle(msg.HWnd);
            if (source != owner && (source == null || !owner.Contains(source))) return false;
            var actions = owner as BasiliskActionDialog;
            if (actions != null && actions.RecordingShortcut) { if (target != null) Hide(); return false; }
            switch (msg.Msg)
            {
                case 0x200: // WM_MOUSEMOVE
                    if (Control.MouseButtons != MouseButtons.None) break;
                    if (!pinned && (keyboard || target == null || !anchor.Contains(pointer()) || target.HasChildren))
                    {
                        Control hit = AtPoint(pointer());
                        if (hit != target || keyboard) Request(hit,false,false);
                    }
                    break;
                case 0x201: // WM_LBUTTONDOWN
                    if (card != null && card.Visible && card.Bounds.Contains(pointer()))
                    {
                        Hide();
                        return true;
                    }
                    var badge = AtPoint(pointer()) as HelpBadge;
                    if (badge != null)
                    {
                        Request(badge,false,true);
                        return true;
                    }
                    Hide();
                    break;
                case 0x204: case 0x207: case 0x20a: case 0x20e: case 0xa1:
                    Hide();
                    break;
                case 0x100: // WM_KEYDOWN
                    Keys key = (Keys)msg.WParam.ToInt32();
                    if (key == Keys.Escape && card != null && card.Visible && !(source is HotkeyBox))
                    {
                        Hide();
                        return true;
                    }
                    var focused = source;
                    if (focused is HelpBadge && (key == Keys.Space || key == Keys.Enter))
                    {
                        Request(focused,true,true);
                        return true;
                    }
                    if (key == Keys.F1 && !(focused is HotkeyBox) && Control.ModifierKeys == Keys.None)
                    {
                        Request(focused,true,true);
                        return target != null;
                    }
                    Hide();
                    break;
                case 0x101:
                    if ((Keys)msg.WParam.ToInt32() == Keys.Tab && !pinned && !(source is HotkeyBox))
                        Request(source,true,false);
                    break;
            }
            return false;
        }

        internal static void Menu(ToolStripDropDown strip)
        {
            // ToolStrip popups do not activate a Form. Run only while a menu is open.
            strip.ShowItemToolTips = false;
            var timer = new Timer { Interval = 100 };
            HelpCard popup = null;
            ToolStripItem previous = null;
            int ticks = 0;
            timer.Tick += delegate {
                var item = strip.GetItemAt(strip.PointToClient(Cursor.Position));
                var child = item as ToolStripDropDownItem;
                if (child != null && child.HasDropDownItems && child.DropDown.Visible) item = null;
                if (previous != item)
                {
                    if (popup != null) popup.Hide();
                    previous = item;
                    ticks = 0;
                }
                if (item == null || ++ticks != 6) return;
                var text = HelpTopics.ForMenu(item);
                if (text == null) return;
                if (popup == null || popup.IsDisposed) popup = new HelpCard();
                popup.Present(strip,strip.RectangleToScreen(item.Bounds),text);
            };
            strip.Opened += delegate { timer.Start(); };
            strip.Closed += delegate {
                previous = null;
                timer.Stop();
                if (popup != null) { popup.Dispose(); popup = null; }
            };
            strip.Disposed += delegate { timer.Dispose(); if (popup != null) popup.Dispose(); };
        }
    }

    internal sealed class HelpBadge : Control
    {
        private bool hot,lit;
        internal bool Lit { set { lit = value; Invalidate(); } }
        internal HelpBadge()
        {
            SetStyle(ControlStyles.SupportsTransparentBackColor | ControlStyles.UserPaint |
                ControlStyles.Selectable | ControlStyles.OptimizedDoubleBuffer, true);
            BackColor = Color.Transparent;
            Cursor = Cursors.Help;
            AccessibleRole = AccessibleRole.HelpBalloon;
            TabStop = true;
        }

        protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); hot=true; Invalidate(); }
        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); hot=false; Invalidate(); }
        protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
        protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }
        protected override void OnPaint(PaintEventArgs e)
        {
            bool on = hot || lit || Focused;
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            if (on) using (var b = new SolidBrush(Color.FromArgb(32,MouseUi.Green)))
                e.Graphics.FillEllipse(b,0,0,Width-1,Height-1);
            NocturneIcons.Draw(e.Graphics,NocturneIcon.Info,
                new RectangleF(Width*.09f,Height*.09f,Width*.82f,Height*.82f),on ? MouseUi.Green : MouseUi.Muted);
        }
    }

    internal sealed class HelpCard : Form
    {
        private MouseUi ui;
        private HelpTopic topic;
        private int arrow, titleHeight, bodyHeight, adviceHeight;
        private bool above;
        private GraphicsPath outline;
        private const TextFormatFlags Wrap = TextFormatFlags.WordBreak | TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix;

        internal HelpCard()
        {
            AutoScaleMode = AutoScaleMode.None;
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.Manual;
            ShowInTaskbar = false;
            DoubleBuffered = true;
            BackColor = MouseUi.C(0x292f39);
            AccessibleRole = AccessibleRole.ToolTip;
        }
        protected override bool ShowWithoutActivation { get { return true; } }
        protected override CreateParams CreateParams
        {
            get
            {
                var cp = base.CreateParams;
                cp.ExStyle |= 0x08000000 | 0x80 | 0x20; // NOACTIVATE, TOOLWINDOW, TRANSPARENT
                return cp;
            }
        }
        protected override void WndProc(ref Message m)
        {
            if (m.Msg == 0x84) { m.Result = new IntPtr(-1); return; } // HTTRANSPARENT
            base.WndProc(ref m);
        }

        internal void Present(Control owner, Rectangle anchor, HelpTopic text)
        {
            float scale;
            using (var g = owner.CreateGraphics()) scale = g.DpiX/96f;
            LayoutTip(anchor,Screen.FromRectangle(anchor).WorkingArea,scale,text);
            Show(owner);
            Invalidate();
        }

        internal void LayoutTip(Rectangle anchor, Rectangle work, float factor, HelpTopic text)
        {
            if (ui == null || ui.Scale != factor)
            {
                if (ui != null) ui.Dispose();
                ui = new MouseUi(factor);
            }
            topic = text;
            AccessibleName = text.Title;
            AccessibleDescription = text.Body + " " + text.Advice;
            int edge = ui.S(7);
            work.Inflate(-edge,-edge);
            int width = Math.Min(work.Width,ui.S(318));
            int space = Math.Max(anchor.Top-work.Top,work.Bottom-anchor.Bottom)-edge;
            int height;
            // A high-DPI tooltip can cover the very control that opened it.
            // Trade additional width for fewer lines only when neither side fits.
            for (;;)
            {
                int inner = width-2*ui.S(17);
                titleHeight = Measure(text.Title,ui.Face(14,true),inner-ui.S(25));
                bodyHeight = Measure(text.Body,ui.Face(13),inner);
                adviceHeight = String.IsNullOrWhiteSpace(text.Advice) ? 0 : Measure(text.Advice,ui.Face(13),inner);
                height = titleHeight+bodyHeight+adviceHeight+ui.S(adviceHeight==0 ? 37 : 57)+edge;
                if (height<=space || width>=work.Width) break;
                width = Math.Min(work.Width,width+ui.S(56));
            }
            int center = anchor.Left+anchor.Width/2;
            int left = Math.Max(work.Left, Math.Min(center-ui.S(43),work.Right-width));
            arrow = Math.Max(ui.S(21),Math.Min(width-ui.S(21),center-left));
            above = anchor.Top-work.Top >= height+edge ||
                (anchor.Bottom+height+edge > work.Bottom && anchor.Top-work.Top > work.Bottom-anchor.Bottom);
            int top = above ? anchor.Top-height-edge : anchor.Bottom+edge;
            Bounds = new Rectangle(left,Math.Max(work.Top,Math.Min(work.Bottom-height,top)),width,height);
            int y = above ? height-edge-1 : edge;
            int tip = above ? height-1 : 0;
            if (outline != null) outline.Dispose();
            outline = new GraphicsPath();
            float d=ui.S(24), bottom=above ? y : height-1, upper=above ? 0 : y;
            outline.AddArc(0,upper,d,d,180,90);
            if (!above) Pointer(y,tip,edge);
            outline.AddArc(width-1-d,upper,d,d,270,90);
            outline.AddArc(width-1-d,bottom-d,d,d,0,90);
            if (above) Pointer(y,tip,-edge);
            outline.AddArc(0,bottom-d,d,d,90,90);
            outline.CloseFigure();
            using (var shape = new Region(outline))
            using (var border = (GraphicsPath)outline.Clone())
            using (var pen = new Pen(Color.Black,2))
            {
                border.Widen(pen);
                shape.Union(border);
                Region = shape.Clone();
            }
        }

        private void Pointer(int y,int tip,int offset)
        {
            outline.AddLine(arrow-offset,y,arrow,tip);
            outline.AddLine(arrow,tip,arrow+offset,y);
        }

        private int Measure(string value,Font font,int width)
        {
            return TextRenderer.MeasureText(value,font,new Size(width,4096),Wrap).Height + ui.S(2);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            if (topic == null) return;
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var p = new Pen(MouseUi.C(0x515c69),Math.Max(1f,ui.Scale))) g.DrawPath(p,outline);
            int x = ui.S(17), y = ui.S(above ? 14 : 21), w = Width-2*x, skip = ui.S(25);
            var accent = topic.Warning ? MouseUi.C(0xffcf88) : MouseUi.Green;
            NocturneIcons.Draw(g,topic.Icon,new RectangleF(x,y,ui.S(17),ui.S(17)),accent);
            TextRenderer.DrawText(g,topic.Title,ui.Face(14,true),new Rectangle(x+skip,y,w-skip,titleHeight),MouseUi.Ink,Wrap);
            y += titleHeight + ui.S(6);
            TextRenderer.DrawText(g,topic.Body,ui.Face(13),new Rectangle(x,y,w,bodyHeight),MouseUi.C(0xd4deea),Wrap);
            if (adviceHeight == 0) return;
            y += bodyHeight+ui.S(10);
            using (var p = new Pen(MouseUi.C(0x424c58))) g.DrawLine(p,x,y,Width-x,y);
            y += ui.S(10);
            TextRenderer.DrawText(g,topic.Advice,ui.Face(13),new Rectangle(x,y,w,adviceHeight),
                topic.Warning ? accent : MouseUi.C(0xc1df9e),Wrap);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                if (outline != null) outline.Dispose();
                if (ui != null) ui.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}
