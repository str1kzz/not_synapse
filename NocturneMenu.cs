using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Windows.Forms;

namespace BarracudaOverlay
{
    internal enum NocturneIcon
    {
        Overlay,
        EyeOff,
        Clock,
        Equalizer,
        Move,
        Settings,
        Copy,
        Exit,
        Headset,
        Mouse,
        Check,
        Chevron,
        Animation,
        Keyboard,
        Replay,
        Reset,
        Info,
        Close,
        Power,
        Timer,
        Tray,
        Game,
        Music,
        Movie,
        Star,
        Eye,
        Pencil,
        Plus,
        Trash,
        Lock,
        Volume,
        Minimize,
        Maximize,
        Restore,
        Pin,
        Pinned,
        Microphone
    }

    internal static class NocturneTheme
    {
        internal static readonly Color Ink = Color.FromArgb(241, 243, 245);
        internal static readonly Color Muted = Color.FromArgb(160, 169, 179);
        internal static readonly Color Icon = Color.FromArgb(160, 169, 180);
        internal static readonly Color Accent = Color.FromArgb(155, 234, 85);
        internal static readonly Color Danger = Color.FromArgb(255, 155, 155);
        internal static readonly Font ActionFont = new Font("Segoe UI Variable Text", 14, FontStyle.Regular, GraphicsUnit.Pixel);
        internal static readonly Font CaptionFont = new Font("Segoe UI Variable Text", 13, FontStyle.Bold, GraphicsUnit.Pixel);
        internal static readonly Font SecondaryFont = new Font("Segoe UI Variable Text", 11, FontStyle.Regular, GraphicsUnit.Pixel);
        internal static readonly Font DeviceFont = new Font("Segoe UI Variable Text", 12, FontStyle.Bold, GraphicsUnit.Pixel);
        internal static readonly Font DeviceDetailFont = new Font("Segoe UI Variable Text", 10, FontStyle.Regular, GraphicsUnit.Pixel);
        internal static readonly Font PercentFont = new Font("Segoe UI Variable Text", 16, FontStyle.Bold, GraphicsUnit.Pixel);

        internal static GraphicsPath Rounded(RectangleF bounds, float radius)
        {
            float diameter = Math.Min(radius * 2, Math.Min(bounds.Width, bounds.Height));
            var path = new GraphicsPath();
            path.AddArc(bounds.X, bounds.Y, diameter, diameter, 180, 90);
            path.AddArc(bounds.Right - diameter, bounds.Y, diameter, diameter, 270, 90);
            path.AddArc(bounds.Right - diameter, bounds.Bottom - diameter, diameter, diameter, 0, 90);
            path.AddArc(bounds.X, bounds.Bottom - diameter, diameter, diameter, 90, 90);
            path.CloseFigure();
            return path;
        }

        internal static void FillRounded(Graphics graphics, Brush brush, RectangleF bounds, float radius)
        {
            using (GraphicsPath path = Rounded(bounds, radius))
                graphics.FillPath(brush, path);
        }

        internal static void DrawRounded(Graphics graphics, Pen pen, RectangleF bounds, float radius)
        {
            using (GraphicsPath path = Rounded(bounds, radius))
                graphics.DrawPath(pen, path);
        }
    }

    internal sealed class NocturneCaptionItem : ToolStripMenuItem
    {
        public NocturneCaptionItem()
        {
            Text = "Меню оверлея";
            Enabled = false;
            AutoSize = false;
            Size = new Size(384, 54);
        }
    }

    internal class NocturneActionItem : ToolStripMenuItem
    {
        internal NocturneIcon Icon { get; private set; }
        internal bool ShowCheck { get; set; }
        internal bool Danger { get; set; }
        internal string TrailingText { get; set; }

        public NocturneActionItem(string text, NocturneIcon icon) : base(text)
        {
            Icon = icon;
            AutoSize = false;
            Size = new Size(384, 44);
        }

        public NocturneActionItem(string text, NocturneIcon icon, EventHandler onClick) : this(text, icon)
        {
            Click += onClick;
        }
    }

    internal sealed class NocturnePresetItem : NocturneActionItem
    {
        private bool secondaryClick;

        internal NocturneIcon SecondaryIcon { get; private set; }
        internal bool ApplyEnabled { get; set; }
        internal event EventHandler SecondaryClick;

        internal NocturnePresetItem(string text, NocturneIcon icon, NocturneIcon secondaryIcon) : base(text, icon)
        {
            SecondaryIcon = secondaryIcon;
            ApplyEnabled = true;
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            secondaryClick = e.Button == MouseButtons.Left && e.X >= Width - 36;
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            secondaryClick = false;
        }

        protected override void OnClick(EventArgs e)
        {
            if (secondaryClick)
            {
                secondaryClick = false;
                EventHandler handler = SecondaryClick;
                if (handler != null)
                    handler(this, e);
                return;
            }
            if (ApplyEnabled)
                base.OnClick(e);
        }
    }

    internal sealed class NocturneMenuSectionItem : ToolStripMenuItem
    {
        internal string TrailingText { get; set; }
        internal NocturneIcon? Glyph { get; private set; }

        internal NocturneMenuSectionItem(string text, string trailing = null, NocturneIcon? glyph = null) : base(text)
        {
            TrailingText = trailing;
            Glyph = glyph;
            Enabled = false;
            AutoSize = false;
        }
    }

    internal sealed class NocturneMenuNoteItem : ToolStripMenuItem
    {
        internal string Detail { get; private set; }

        internal NocturneMenuNoteItem(string title, string detail) : base(title)
        {
            Detail = detail;
            AccessibleDescription = detail;
            Enabled = false;
        }
    }

    internal enum NocturneSynapseState { Action, Closing, Success, Error }

    internal sealed class NocturneSynapseActionItem : ToolStripMenuItem
    {
        internal string Detail { get; set; }
        internal NocturneSynapseState State { get; set; }

        public NocturneSynapseActionItem()
        {
            Text = "Закрыть Synapse";
            Detail = "Пресеты станут доступны";
            AutoSize = false;
            Size = new Size(250, 62);
            AccessibleRole = AccessibleRole.PushButton;
        }
    }

    internal sealed class NocturneDeviceItem : ToolStripMenuItem
    {
        internal string DeviceName { get; private set; }
        internal string Detail { get; private set; }
        internal int? Percent { get; private set; }
        internal Color Accent { get; private set; }
        internal NocturneIcon Glyph { get; private set; }
        internal bool? MicrophoneMuted { get; private set; }

        public NocturneDeviceItem(string name, NocturneIcon glyph)
        {
            DeviceName = name;
            Glyph = glyph;
            Detail = "Чтение заряда";
            Accent = NocturneTheme.Muted;
            Enabled = false;
            AutoSize = false;
            Size = new Size(384, glyph == NocturneIcon.Headset ? 89 : 70);
        }

        internal void UpdateReading(BatteryStatus reading, string description, Color accent)
        {
            Text = description;
            Percent = reading.Percent;
            Accent = accent;
            Detail = BatteryTime.Detail(reading);
            Invalidate();
        }

        internal void UpdateMicrophone(bool? muted)
        {
            MicrophoneMuted = muted;
            AccessibleDescription = "Микрофон на гарнитуре " + MicrophoneLabel;
            Invalidate();
        }

        internal string MicrophoneLabel
        {
            get { return !MicrophoneMuted.HasValue ? "—" : MicrophoneMuted.Value ? "отключён" : "включён"; }
        }

    }

    internal sealed class NocturneMenuRenderer : ToolStripProfessionalRenderer
    {
        private static readonly NocturneMenuRenderer Instance = new NocturneMenuRenderer();

        internal static void Apply(ToolStripDropDown strip)
        {
            strip.Renderer = Instance;
            strip.Font = NocturneTheme.ActionFont;
            strip.BackColor = Color.FromArgb(20, 23, 29);
            strip.ForeColor = NocturneTheme.Ink;
            var menu = strip as ToolStripDropDownMenu;
            if (menu != null)
            {
                menu.ShowImageMargin = false;
                menu.ShowCheckMargin = false;
            }
            int horizontalMargin = strip is ContextMenuStrip ? 8 : 6;
            strip.Padding = new Padding(horizontalMargin);
            if (strip is ContextMenuStrip)
                SetFixedWidth(strip, 400);
            strip.ItemAdded += delegate(object sender, ToolStripItemEventArgs e)
            {
                e.Item.Margin = new Padding(horizontalMargin, e.Item.Margin.Top, horizontalMargin, e.Item.Margin.Bottom);
            };
            strip.Opened += delegate { UpdateRegion(strip); };
            strip.SizeChanged += delegate { UpdateRegion(strip); };
        }

        internal static void StyleDropDown(ToolStripDropDown strip, int width)
        {
            Apply(strip);
            const int horizontalMargin = 6;
            SetFixedWidth(strip, width + horizontalMargin * 2);
            foreach (ToolStripItem item in strip.Items)
            {
                item.Margin = new Padding(horizontalMargin, item.Margin.Top, horizontalMargin, item.Margin.Bottom);
                if (item is ToolStripSeparator)
                    continue;
                item.AutoSize = false;
                item.Size = new Size(width, item is NocturneSynapseActionItem ? 62 : item is NocturneMenuNoteItem ? 56 :
                    item is NocturneMenuSectionItem ? ((NocturneMenuSectionItem)item).Glyph.HasValue ? 34 : 27 : 40);
                item.Font = NocturneTheme.ActionFont;
            }
        }

        private static void SetFixedWidth(ToolStripDropDown strip, int width)
        {
            // WinForms measures the full Text of owner-drawn rows even when their sizes are fixed.
            strip.MinimumSize = strip.MaximumSize = new Size(width, 0);
        }

        private static void UpdateRegion(ToolStripDropDown strip)
        {
            if (strip.Width <= 0 || strip.Height <= 0)
                return;
            Region previous = strip.Region;
            using (GraphicsPath path = NocturneTheme.Rounded(new RectangleF(0, 0, strip.Width, strip.Height), 18))
                strip.Region = new Region(path);
            if (previous != null)
                previous.Dispose();
        }

        protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e)
        {
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            e.Graphics.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
            using (var brush = new LinearGradientBrush(e.ToolStrip.ClientRectangle,
                Color.FromArgb(37, 42, 49), Color.FromArgb(20, 23, 29), 125f))
                e.Graphics.FillRectangle(brush, e.ToolStrip.ClientRectangle);
        }

        protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e)
        {
            using (var pen = new Pen(Color.FromArgb(55, 60, 68)))
                NocturneTheme.DrawRounded(e.Graphics, pen,
                    new RectangleF(.5f, .5f, e.ToolStrip.Width - 1.5f, e.ToolStrip.Height - 1.5f), 18);
        }

        protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e)
        {
            var synapse = e.Item as NocturneSynapseActionItem;
            if (synapse != null)
            {
                Color background = synapse.State == NocturneSynapseState.Success ? Color.FromArgb(30, 46, 27) :
                    e.Item.Selected ? Color.FromArgb(63, 54, 38) : Color.FromArgb(49, 43, 32);
                using (var brush = new SolidBrush(background))
                    NocturneTheme.FillRounded(e.Graphics, brush,
                        new RectangleF(2, 1, e.Item.Bounds.Width - 4, e.Item.Bounds.Height - 2), 9);
                using (var pen = new Pen(synapse.State == NocturneSynapseState.Success ? Color.FromArgb(60, 85, 43) : Color.FromArgb(91, 73, 43)))
                    NocturneTheme.DrawRounded(e.Graphics, pen,
                        new RectangleF(2.5f, 1.5f, e.Item.Bounds.Width - 5, e.Item.Bounds.Height - 3), 9);
                return;
            }
            var preset = e.Item as NocturnePresetItem;
            if (preset != null && preset.Checked)
            {
                using (var brush = new SolidBrush(e.Item.Selected ? Color.FromArgb(45, 65, 37) : Color.FromArgb(35, 51, 31)))
                    NocturneTheme.FillRounded(e.Graphics, brush,
                        new RectangleF(2, 1, e.Item.Bounds.Width - 4, e.Item.Bounds.Height - 2), 9);
                return;
            }
            var action = e.Item as NocturneActionItem;
            bool expanded = action != null && action.TrailingText != null && action.DropDown.Visible;
            if (!e.Item.Enabled || (!e.Item.Selected && !expanded))
                return;
            Color color = Color.FromArgb(48, 53, 61);
            if (expanded)
                color = Color.FromArgb(37, 51, 35);
            else if (action != null && action.Danger)
                color = Color.FromArgb(45, 36, 41);
            using (var brush = new SolidBrush(color))
                NocturneTheme.FillRounded(e.Graphics, brush,
                    new RectangleF(2, 1, e.Item.Bounds.Width - 4, e.Item.Bounds.Height - 2), 9);
        }

        protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
        {
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            e.Graphics.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
            if (e.Item is NocturneCaptionItem)
            {
                DrawCaption(e.Graphics, new Rectangle(0, 0, e.Item.Bounds.Width, e.Item.Bounds.Height));
                return;
            }
            var synapse = e.Item as NocturneSynapseActionItem;
            if (synapse != null)
            {
                DrawSynapseAction(e.Graphics, synapse);
                return;
            }
            var device = e.Item as NocturneDeviceItem;
            if (device != null)
            {
                DrawDevice(e.Graphics, device);
                return;
            }
            var section = e.Item as NocturneMenuSectionItem;
            if (section != null)
            {
                DrawSection(e.Graphics, section);
                return;
            }
            var preset = e.Item as NocturnePresetItem;
            if (preset != null)
            {
                DrawPreset(e.Graphics, preset);
                return;
            }
            var note = e.Item as NocturneMenuNoteItem;
            if (note != null)
            {
                var textFlags = TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine |
                    TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis;
                TextRenderer.DrawText(e.Graphics, note.Text, NocturneTheme.CaptionFont,
                    new Rectangle(12, 6, note.Width - 24, 22), NocturneTheme.Ink, textFlags);
                TextRenderer.DrawText(e.Graphics, note.Detail, NocturneTheme.SecondaryFont,
                    new Rectangle(12, 28, note.Width - 24, 19), NocturneTheme.Muted, textFlags);
                return;
            }
            DrawAction(e.Graphics, e.Item);
        }

        protected override void OnRenderItemImage(ToolStripItemImageRenderEventArgs e)
        {
        }

        protected override void OnRenderImageMargin(ToolStripRenderEventArgs e)
        {
        }

        protected override void OnRenderArrow(ToolStripArrowRenderEventArgs e)
        {
            Rectangle bounds = new Rectangle(0, 0, e.Item.Bounds.Width, e.Item.Bounds.Height);
            NocturneIcons.Draw(e.Graphics, NocturneIcon.Chevron,
                new RectangleF(bounds.Right - 26, bounds.Top + (bounds.Height - 14) / 2f, 14, 14), NocturneTheme.Muted);
        }

        protected override void OnRenderSeparator(ToolStripSeparatorRenderEventArgs e)
        {
            int y = e.Item.Bounds.Height / 2;
            using (var pen = new Pen(Color.FromArgb(51, 56, 64)))
                e.Graphics.DrawLine(pen, 12, y, e.Item.Bounds.Width - 12, y);
        }

        private static void DrawCaption(Graphics graphics, Rectangle bounds)
        {
            using (var brush = new SolidBrush(Color.FromArgb(37, 55, 30)))
                NocturneTheme.FillRounded(graphics, brush, new RectangleF(bounds.Left + 10, bounds.Top + 9, 34, 34), 11);
            NocturneIcons.Draw(graphics, NocturneIcon.Overlay,
                new RectangleF(bounds.Left + 18, bounds.Top + 17, 18, 18), NocturneTheme.Accent);
            TextRenderer.DrawText(graphics, "Меню оверлея", NocturneTheme.CaptionFont,
                new Rectangle(bounds.Left + 56, bounds.Top + 7, 220, 23), NocturneTheme.Ink,
                TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter);
            TextRenderer.DrawText(graphics, "2 устройства на связи", NocturneTheme.SecondaryFont,
                new Rectangle(bounds.Left + 56, bounds.Top + 28, 220, 19), NocturneTheme.Muted,
                TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter);
            using (var brush = new SolidBrush(NocturneTheme.Accent))
                graphics.FillEllipse(brush, bounds.Right - 23, bounds.Top + 23, 7, 7);
        }

        private static void DrawDevice(Graphics graphics, NocturneDeviceItem item)
        {
            Rectangle bounds = new Rectangle(0, 0, item.Bounds.Width, item.Bounds.Height);
            var card = new RectangleF(bounds.Left + 2, bounds.Top + 3, bounds.Width - 4, bounds.Height - 6);
            using (var brush = new SolidBrush(Color.FromArgb(29, 33, 40)))
                NocturneTheme.FillRounded(graphics, brush, card, 13);
            using (var pen = new Pen(Color.FromArgb(43, 48, 56)))
                NocturneTheme.DrawRounded(graphics, pen, card, 13);
            NocturneIcons.Draw(graphics, item.Glyph, new RectangleF(card.X + 10, card.Y + 8, 18, 18), NocturneTheme.Icon);

            var nameBounds = new Rectangle((int)card.X + 37, (int)card.Y + 3, (int)card.Width - 119, 25);
            TextRenderer.DrawText(graphics, item.DeviceName, NocturneTheme.DeviceFont, nameBounds, NocturneTheme.Ink,
                TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
            TextRenderer.DrawText(graphics, item.Detail ?? String.Empty, NocturneTheme.DeviceDetailFont,
                new Rectangle(nameBounds.Left, (int)card.Y + 27, nameBounds.Width + 39, 20), NocturneTheme.Muted,
                TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
            TextRenderer.DrawText(graphics, item.Percent.HasValue ? item.Percent + "%" : "—", NocturneTheme.PercentFont,
                new Rectangle((int)card.Right - 72, (int)card.Y + 8, 60, 27), NocturneTheme.Ink,
                TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter | TextFormatFlags.Right);
            if (item.Glyph == NocturneIcon.Headset)
                TextRenderer.DrawText(graphics, "Микрофон на гарнитуре " + item.MicrophoneLabel, NocturneTheme.SecondaryFont,
                    new Rectangle(nameBounds.Left, (int)card.Y + 45, nameBounds.Width + 39, 20),
                    item.MicrophoneMuted == true ? Color.FromArgb(242, 189, 106) : NocturneTheme.Muted,
                    TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);

            float left = card.X + 37;
            float width = card.Width - 47;
            var track = new RectangleF(left, card.Bottom - 10, width, 3);
            using (var brush = new SolidBrush(Color.FromArgb(51, 56, 64)))
                NocturneTheme.FillRounded(graphics, brush, track, 1.5f);
            if (item.Percent.HasValue && item.Percent.Value > 0)
            {
                float fill = width * Math.Min(100, item.Percent.Value) / 100f;
                using (var brush = new SolidBrush(item.Accent))
                    NocturneTheme.FillRounded(graphics, brush, new RectangleF(left, track.Y, fill, 3), 1.5f);
            }
        }

        private static void DrawSection(Graphics graphics, NocturneMenuSectionItem item)
        {
            int left = 9;
            if (item.Glyph.HasValue)
            {
                NocturneIcons.Draw(graphics, item.Glyph.Value, new RectangleF(8, 9, 16, 16), NocturneTheme.Accent);
                left = 33;
            }
            Font font = item.Glyph.HasValue ? NocturneTheme.CaptionFont : NocturneTheme.SecondaryFont;
            Color color = item.Glyph.HasValue ? NocturneTheme.Ink : NocturneTheme.Muted;
            TextRenderer.DrawText(graphics, item.Text, font,
                new Rectangle(left, 0, item.Width - left - (item.TrailingText == null ? 9 : 65), item.Height), color,
                TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
            if (item.TrailingText != null)
                TextRenderer.DrawText(graphics, item.TrailingText, NocturneTheme.SecondaryFont,
                    new Rectangle(item.Width - 65, 0, 56, item.Height), NocturneTheme.Muted,
                    TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter | TextFormatFlags.Right);
        }

        private static void DrawPreset(Graphics graphics, NocturnePresetItem item)
        {
            Color textColor = item.ApplyEnabled ? item.Checked ? Color.FromArgb(228, 249, 211) : NocturneTheme.Ink : NocturneTheme.Muted;
            NocturneIcons.Draw(graphics, item.Icon, new RectangleF(11, (item.Height - 17) / 2f, 17, 17),
                item.Checked ? NocturneTheme.Accent : NocturneTheme.Icon);
            int right = item.Checked ? 76 : 48;
            TextRenderer.DrawText(graphics, item.Text, NocturneTheme.ActionFont,
                new Rectangle(40, 0, item.Width - 40 - right, item.Height), textColor,
                TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
            if (item.Checked)
                NocturneIcons.Draw(graphics, NocturneIcon.Check, new RectangleF(item.Width - 59, (item.Height - 15) / 2f, 15, 15), NocturneTheme.Accent);
            NocturneIcons.Draw(graphics, item.SecondaryIcon, new RectangleF(item.Width - 28, (item.Height - 16) / 2f, 16, 16),
                item.Selected ? NocturneTheme.Ink : NocturneTheme.Muted);
        }

        private static void DrawSynapseAction(Graphics graphics, NocturneSynapseActionItem item)
        {
            bool success = item.State == NocturneSynapseState.Success;
            Color accent = success ? NocturneTheme.Accent : Color.FromArgb(242, 189, 106);
            NocturneIcons.Draw(graphics, success ? NocturneIcon.Check : NocturneIcon.Power,
                new RectangleF(12, 22, 17, 17), accent);
            TextRenderer.DrawText(graphics, item.Text, NocturneTheme.ActionFont,
                new Rectangle(41, 7, item.Bounds.Width - 53, 22), success ? Color.FromArgb(220, 247, 196) : accent,
                TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
            TextRenderer.DrawText(graphics, item.Detail ?? String.Empty, NocturneTheme.SecondaryFont,
                new Rectangle(41, 30, item.Bounds.Width - 53, 19), success ? Color.FromArgb(159, 183, 148) : Color.FromArgb(185, 170, 148),
                TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
        }

        private static void DrawAction(Graphics graphics, ToolStripItem item)
        {
            Rectangle bounds = new Rectangle(0, 0, item.Bounds.Width, item.Bounds.Height);
            var action = item as NocturneActionItem;
            var menuItem = item as ToolStripMenuItem;
            bool checkedValue = menuItem != null && menuItem.Checked;
            bool check = checkedValue || (action != null && action.ShowCheck);
            bool hasDropDown = menuItem != null && menuItem.HasDropDownItems;
            int left = action != null ? bounds.Left + 42 : bounds.Left + 12;
            int right = 12 + (hasDropDown ? 17 : 0) + (check ? 25 : 0);
            if (action != null && action.TrailingText != null)
            {
                TextRenderer.DrawText(graphics, action.TrailingText, NocturneTheme.SecondaryFont,
                    new Rectangle(bounds.Right - right - 64, bounds.Top, 64, bounds.Height),
                    action.TrailingText == "—" ? NocturneTheme.Muted : NocturneTheme.Accent,
                    TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter | TextFormatFlags.Right);
                right += 72;
            }
            Color color = !item.Enabled ? NocturneTheme.Muted : NocturneTheme.Ink;
            if (action != null && action.Danger && item.Selected)
                color = NocturneTheme.Danger;
            TextRenderer.DrawText(graphics, item.Text, NocturneTheme.ActionFont,
                new Rectangle(left, bounds.Top, Math.Max(0, bounds.Right - right - left), bounds.Height), color,
                TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
            if (action != null)
                NocturneIcons.Draw(graphics, action.Icon,
                    new RectangleF(bounds.Left + 12, bounds.Top + (bounds.Height - 18) / 2f, 18, 18),
                    action.Danger && item.Selected ? NocturneTheme.Danger :
                        action.TrailingText != null ? NocturneTheme.Accent : NocturneTheme.Icon);
            if (check)
                DrawCheck(graphics, new RectangleF(bounds.Right - 29, bounds.Top + (bounds.Height - 17) / 2f, 17, 17), checkedValue);
        }

        private static void DrawCheck(Graphics graphics, RectangleF bounds, bool checkedValue)
        {
            using (var brush = new SolidBrush(checkedValue ? NocturneTheme.Accent : Color.FromArgb(54, 59, 67)))
                NocturneTheme.FillRounded(graphics, brush, bounds, 5);
            if (!checkedValue)
            {
                using (var pen = new Pen(Color.FromArgb(112, 121, 131)))
                    NocturneTheme.DrawRounded(graphics, pen, bounds, 5);
                return;
            }
            NocturneIcons.Draw(graphics, NocturneIcon.Check,
                new RectangleF(bounds.X + 3, bounds.Y + 3, 11, 11), Color.FromArgb(27, 43, 14));
        }
    }

    internal static class NocturneIcons
    {
        internal static void Draw(Graphics graphics, NocturneIcon icon, RectangleF bounds, Color color)
        {
            GraphicsState state = graphics.Save();
            graphics.TranslateTransform(bounds.X, bounds.Y);
            graphics.ScaleTransform(bounds.Width / 24f, bounds.Height / 24f);
            graphics.SmoothingMode = SmoothingMode.AntiAlias;
            using (var pen = new Pen(color, 1.65f) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
            {
                switch (icon)
                {
                    case NocturneIcon.Volume:
                        graphics.DrawPolygon(pen, new[] { new Point(4, 9), new Point(8, 9), new Point(12, 5),
                            new Point(12, 19), new Point(8, 15), new Point(4, 15) });
                        graphics.DrawArc(pen, 9, 7, 9, 10, -48, 96);
                        graphics.DrawArc(pen, 9, 4, 14, 16, -48, 96);
                        break;
                    case NocturneIcon.Overlay:
                        using (GraphicsPath path = NocturneTheme.Rounded(new RectangleF(3, 4, 18, 16), 3))
                            graphics.DrawPath(pen, path);
                        graphics.DrawLine(pen, 3, 9, 21, 9);
                        graphics.DrawLine(pen, 8, 9, 8, 20);
                        break;
                    case NocturneIcon.EyeOff:
                        graphics.DrawLine(pen, 3, 3, 21, 21);
                        graphics.DrawBezier(pen, 3, 12, 6, 6, 18, 6, 21, 12);
                        graphics.DrawBezier(pen, 3, 12, 6, 18, 18, 18, 21, 12);
                        graphics.DrawArc(pen, 9, 9, 6, 6, 25, 150);
                        break;
                    case NocturneIcon.Clock:
                        graphics.DrawEllipse(pen, 3, 3, 18, 18);
                        graphics.DrawLine(pen, 12, 7, 12, 12);
                        graphics.DrawLine(pen, 12, 12, 15, 14);
                        break;
                    case NocturneIcon.Equalizer:
                        graphics.DrawLine(pen, 5, 3, 5, 21);
                        graphics.DrawLine(pen, 12, 3, 12, 21);
                        graphics.DrawLine(pen, 19, 3, 19, 21);
                        graphics.DrawLine(pen, 2, 8, 8, 8);
                        graphics.DrawLine(pen, 9, 15, 15, 15);
                        graphics.DrawLine(pen, 16, 7, 22, 7);
                        break;
                    case NocturneIcon.Move:
                        graphics.DrawLine(pen, 12, 3, 12, 21);
                        graphics.DrawLine(pen, 3, 12, 21, 12);
                        graphics.DrawLines(pen, new[] { new PointF(9, 6), new PointF(12, 3), new PointF(15, 6) });
                        graphics.DrawLines(pen, new[] { new PointF(9, 18), new PointF(12, 21), new PointF(15, 18) });
                        graphics.DrawLines(pen, new[] { new PointF(6, 9), new PointF(3, 12), new PointF(6, 15) });
                        graphics.DrawLines(pen, new[] { new PointF(18, 9), new PointF(21, 12), new PointF(18, 15) });
                        break;
                    case NocturneIcon.Settings:
                        graphics.DrawEllipse(pen, 9, 9, 6, 6);
                        graphics.DrawEllipse(pen, 5, 5, 14, 14);
                        for (int index = 0; index < 8; index++)
                        {
                            double angle = index * Math.PI / 4;
                            float x1 = 12 + (float)Math.Cos(angle) * 8;
                            float y1 = 12 + (float)Math.Sin(angle) * 8;
                            float x2 = 12 + (float)Math.Cos(angle) * 10;
                            float y2 = 12 + (float)Math.Sin(angle) * 10;
                            graphics.DrawLine(pen, x1, y1, x2, y2);
                        }
                        break;
                    case NocturneIcon.Copy:
                        using (GraphicsPath front = NocturneTheme.Rounded(new RectangleF(8, 8, 12, 12), 2))
                        using (GraphicsPath back = NocturneTheme.Rounded(new RectangleF(4, 4, 12, 12), 2))
                        {
                            graphics.DrawPath(pen, back);
                            graphics.DrawPath(pen, front);
                        }
                        break;
                    case NocturneIcon.Exit:
                        graphics.DrawLines(pen, new[] { new PointF(10, 4), new PointF(5, 4), new PointF(4, 5), new PointF(4, 19), new PointF(5, 20), new PointF(10, 20) });
                        graphics.DrawLine(pen, 8, 12, 19, 12);
                        graphics.DrawLines(pen, new[] { new PointF(15, 8), new PointF(19, 12), new PointF(15, 16) });
                        break;
                    case NocturneIcon.Headset:
                        graphics.DrawArc(pen, 4, 3, 16, 17, 180, 180);
                        using (GraphicsPath left = NocturneTheme.Rounded(new RectangleF(3, 11, 5, 8), 2))
                        using (GraphicsPath right = NocturneTheme.Rounded(new RectangleF(16, 11, 5, 8), 2))
                        {
                            graphics.DrawPath(pen, left);
                            graphics.DrawPath(pen, right);
                        }
                        graphics.DrawBezier(pen, 19, 18, 19, 22, 15, 22, 13, 22);
                        break;
                    case NocturneIcon.Mouse:
                        using (GraphicsPath path = NocturneTheme.Rounded(new RectangleF(6, 2, 12, 20), 6))
                            graphics.DrawPath(pen, path);
                        graphics.DrawLine(pen, 12, 2, 12, 9);
                        graphics.DrawLine(pen, 6, 10, 18, 10);
                        break;
                    case NocturneIcon.Check:
                        graphics.DrawLines(pen, new[] { new PointF(5, 12), new PointF(10, 17), new PointF(20, 6) });
                        break;
                    case NocturneIcon.Chevron:
                        graphics.DrawLines(pen, new[] { new PointF(9, 5), new PointF(16, 12), new PointF(9, 19) });
                        break;
                    case NocturneIcon.Animation:
                        graphics.DrawLines(pen, new[] { new PointF(2, 12), new PointF(5, 12), new PointF(8, 5), new PointF(12, 19), new PointF(15, 10), new PointF(18, 14), new PointF(22, 8) });
                        break;
                    case NocturneIcon.Keyboard:
                        using (GraphicsPath path = NocturneTheme.Rounded(new RectangleF(2, 5, 20, 14), 3))
                            graphics.DrawPath(pen, path);
                        graphics.DrawLine(pen, 7, 15, 17, 15);
                        for (int index = 0; index < 4; index++)
                        {
                            float x = 6 + index * 4;
                            graphics.DrawLine(pen, x, 9, x + .01f, 9);
                            graphics.DrawLine(pen, x, 12, x + .01f, 12);
                        }
                        break;
                    case NocturneIcon.Replay:
                        graphics.DrawArc(pen, 4, 4, 16, 16, 35, 285);
                        graphics.DrawLines(pen, new[] { new PointF(4, 4), new PointF(4, 10), new PointF(10, 10) });
                        break;
                    case NocturneIcon.Reset:
                        graphics.DrawArc(pen, 5, 5, 14, 14, 40, 280);
                        graphics.DrawLines(pen, new[] { new PointF(5, 7), new PointF(5, 12), new PointF(10, 12) });
                        break;
                    case NocturneIcon.Info:
                        graphics.DrawEllipse(pen, 3, 3, 18, 18);
                        graphics.DrawLine(pen, 12, 11, 12, 17);
                        graphics.DrawLine(pen, 12, 7, 12.01f, 7);
                        break;
                    case NocturneIcon.Close:
                        graphics.DrawLine(pen, 6, 6, 18, 18);
                        graphics.DrawLine(pen, 18, 6, 6, 18);
                        break;
                    case NocturneIcon.Minimize:
                        graphics.DrawLine(pen, 5, 16, 19, 16);
                        break;
                    case NocturneIcon.Pin:
                    case NocturneIcon.Pinned:
                        if (icon == NocturneIcon.Pinned)
                        {
                            graphics.TranslateTransform(12, 12);
                            graphics.RotateTransform(-45f);
                            graphics.TranslateTransform(-12, -12);
                        }
                        graphics.DrawPolygon(pen, new[] {
                            new PointF(15, 3), new PointF(21, 9), new PointF(18.5f, 9.5f), new PointF(14.5f, 13.5f),
                            new PointF(15, 17), new PointF(13.5f, 18.5f), new PointF(5.5f, 10.5f),
                            new PointF(7, 9), new PointF(10.5f, 9.5f), new PointF(14.5f, 5.5f)
                        });
                        graphics.DrawLine(pen, 9.5f, 14.5f, 4, 20);
                        break;
                    case NocturneIcon.Maximize:
                        graphics.DrawRectangle(pen, 6, 6, 12, 12);
                        break;
                    case NocturneIcon.Restore:
                        graphics.DrawRectangle(pen, 4, 8, 12, 12);
                        graphics.DrawLines(pen, new[] {
                            new PointF(8, 8), new PointF(8, 4), new PointF(20, 4), new PointF(20, 16), new PointF(16, 16)
                        });
                        break;
                    case NocturneIcon.Power:
                        graphics.DrawLine(pen, 12, 2, 12, 11);
                        graphics.DrawArc(pen, 4, 5, 16, 16, 125, 290);
                        break;
                    case NocturneIcon.Tray:
                        using (GraphicsPath path = NocturneTheme.Rounded(new RectangleF(3, 5, 18, 14), 3))
                            graphics.DrawPath(pen, path);
                        graphics.DrawLine(pen, 3, 14, 21, 14);
                        graphics.DrawLine(pen, 14.5f, 16.5f, 14.51f, 16.5f);
                        graphics.DrawLine(pen, 18, 16.5f, 18.01f, 16.5f);
                        break;
                    case NocturneIcon.Timer:
                        graphics.DrawEllipse(pen, 5, 6, 14, 14);
                        graphics.DrawLine(pen, 12, 9, 12, 13);
                        graphics.DrawLine(pen, 12, 13, 15, 15);
                        graphics.DrawLine(pen, 10, 3, 14, 3);
                        graphics.DrawLine(pen, 12, 3, 12, 6);
                        graphics.DrawLine(pen, 17, 7, 19, 5);
                        break;
                    case NocturneIcon.Game:
                        using (GraphicsPath path = NocturneTheme.Rounded(new RectangleF(2, 6, 20, 13), 5))
                            graphics.DrawPath(pen, path);
                        graphics.DrawLine(pen, 7, 10, 7, 14);
                        graphics.DrawLine(pen, 5, 12, 9, 12);
                        graphics.DrawLine(pen, 16, 11, 16.01f, 11);
                        graphics.DrawLine(pen, 19, 14, 19.01f, 14);
                        break;
                    case NocturneIcon.Microphone:
                        using (var capsule=NocturneTheme.Rounded(new RectangleF(8,2,8,13),4))
                            graphics.DrawPath(pen,capsule);
                        graphics.DrawArc(pen,5,5,14,13,0,180);
                        graphics.DrawLine(pen,12,18,12,22);
                        graphics.DrawLine(pen,8,22,16,22);
                        break;
                    case NocturneIcon.Music:
                        graphics.DrawLine(pen, 9, 18, 9, 5);
                        graphics.DrawLine(pen, 9, 5, 20, 3);
                        graphics.DrawLine(pen, 20, 3, 20, 16);
                        graphics.DrawLine(pen, 9, 8, 20, 6);
                        graphics.DrawEllipse(pen, 3, 15, 6, 6);
                        graphics.DrawEllipse(pen, 14, 13, 6, 6);
                        break;
                    case NocturneIcon.Movie:
                        using (GraphicsPath path = NocturneTheme.Rounded(new RectangleF(3, 8, 18, 13), 2))
                            graphics.DrawPath(pen, path);
                        graphics.DrawLines(pen, new[] { new PointF(4, 8), new PointF(6, 3), new PointF(21, 6), new PointF(20, 10) });
                        graphics.DrawLine(pen, 8, 4, 11, 9);
                        graphics.DrawLine(pen, 13, 5, 16, 10);
                        graphics.DrawLine(pen, 18, 6, 20, 9);
                        break;
                    case NocturneIcon.Star:
                        graphics.DrawLines(pen, new[] { new PointF(12, 3), new PointF(14.8f, 8.7f), new PointF(21, 9.6f),
                            new PointF(16.5f, 14), new PointF(17.6f, 20.2f), new PointF(12, 17.2f),
                            new PointF(6.4f, 20.2f), new PointF(7.5f, 14), new PointF(3, 9.6f),
                            new PointF(9.2f, 8.7f), new PointF(12, 3) });
                        break;
                    case NocturneIcon.Eye:
                        graphics.DrawBezier(pen, 2.5f, 12, 6, 6, 18, 6, 21.5f, 12);
                        graphics.DrawBezier(pen, 2.5f, 12, 6, 18, 18, 18, 21.5f, 12);
                        graphics.DrawEllipse(pen, 9.5f, 9.5f, 5, 5);
                        break;
                    case NocturneIcon.Pencil:
                        graphics.DrawLines(pen, new[] { new PointF(4, 20), new PointF(8.5f, 19), new PointF(19.5f, 8),
                            new PointF(16.5f, 5), new PointF(5.5f, 16), new PointF(4, 20) });
                        graphics.DrawLine(pen, 14.5f, 7, 17, 9.5f);
                        break;
                    case NocturneIcon.Plus:
                        graphics.DrawLine(pen, 12, 5, 12, 19);
                        graphics.DrawLine(pen, 5, 12, 19, 12);
                        break;
                    case NocturneIcon.Trash:
                        graphics.DrawLine(pen, 4, 7, 20, 7);
                        graphics.DrawLine(pen, 9, 7, 9, 4);
                        graphics.DrawLine(pen, 9, 4, 15, 4);
                        graphics.DrawLine(pen, 15, 4, 15, 7);
                        graphics.DrawLines(pen, new[] { new PointF(7, 7), new PointF(8, 21), new PointF(16, 21), new PointF(17, 7) });
                        graphics.DrawLine(pen, 10, 11, 10, 17);
                        graphics.DrawLine(pen, 14, 11, 14, 17);
                        break;
                    case NocturneIcon.Lock:
                        using (GraphicsPath path = NocturneTheme.Rounded(new RectangleF(4, 10, 16, 11), 2))
                            graphics.DrawPath(pen, path);
                        graphics.DrawArc(pen, 8, 3, 8, 10, 180, 180);
                        graphics.DrawLine(pen, 12, 14, 12, 17);
                        break;
                }
            }
            graphics.Restore(state);
        }
    }
}
