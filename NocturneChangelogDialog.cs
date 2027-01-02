using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace BarracudaOverlay
{
    internal sealed class NocturneChangelogDialog : Form
    {
        private const int DesignWidth = 680;
        private const int DesignHeight = 610;
        private const int NcHitTest = 0x0084;
        private static readonly CultureInfo Russian = CultureInfo.GetCultureInfo("ru-RU");
        private static readonly Color Page = Color.FromArgb(25, 30, 36);
        private static readonly Color Header = Color.FromArgb(29, 35, 42);
        private static readonly Color Sidebar = Color.FromArgb(22, 27, 33);
        private static readonly Color Line = Color.FromArgb(48, 57, 67);
        private static readonly Color Body = Color.FromArgb(194, 203, 213);
        private static readonly Color Muted = Color.FromArgb(157, 170, 186);
        private static readonly Color Green = Color.FromArgb(183, 232, 143);
        private static readonly Color GreenBack = Color.FromArgb(38, 54, 39);
        private static readonly Color Amber = Color.FromArgb(240, 196, 130);
        private static readonly Color AmberBack = Color.FromArgb(58, 48, 37);

        private enum Filter { All, Features, Fixes }

        private readonly NocturneScrollPanel releaseNav = CreateViewport(Sidebar, "Список версий");
        private readonly NocturneScrollPanel releaseDetail = CreateViewport(Page, "Изменения");
        private readonly NocturneSettingsCard viewTrack = new NocturneSettingsCard { Dark = true, BackColor = Header };
        private readonly NocturneChangelogButton versionsButton = new NocturneChangelogButton { Text = "По версиям", Selected = true };
        private readonly NocturneChangelogButton timelineButton = new NocturneChangelogButton { Text = "Лента" };
        private readonly NocturneChangelogButton closeButton = new NocturneChangelogButton { Text = "×", AccessibleName = "Закрыть историю изменений" };
        private readonly NocturneChangelogButton allButton = new NocturneChangelogButton { Text = "Все", Selected = true };
        private readonly NocturneChangelogButton featuresButton = new NocturneChangelogButton { Text = "Новое" };
        private readonly NocturneChangelogButton fixesButton = new NocturneChangelogButton { Text = "Исправления" };
        private readonly Panel searchBar = new Panel { BackColor = Sidebar, TabIndex = 2 };
        private readonly TextBox search = new TextBox {
            BorderStyle = BorderStyle.None, BackColor = Page, ForeColor = NocturneTheme.Ink,
            AccessibleName = "Поиск по истории", MaxLength = 200
        };
        private readonly Label searchHint = new NocturneSettingsLabel {
            Text = "Поиск по истории", BackColor = Page, ForeColor = Muted, AutoEllipsis = true
        };
        private readonly Label releaseCount = new NocturneSettingsLabel {
            BackColor = Sidebar, ForeColor = Muted, TextAlign = ContentAlignment.MiddleLeft
        };
        private readonly List<NocturneReleaseButton> releaseButtons = new List<NocturneReleaseButton>();
        private readonly Dictionary<AppRelease, int> releaseOffsets = new Dictionary<AppRelease, int>();
        private readonly List<Font> fonts = new List<Font>();
        private Font smallFont, strongFont, bodyFont, headingFont, titleFont;
        private AppRelease[] visibleReleases = AppChangelog.Releases;
        private AppRelease selectedRelease = AppChangelog.Releases[0];
        private Filter filter;
        private float dpiScale = 1f;
        private bool layoutReady, compact, stackedHeader;
        private int headerHeight, sidebarWidth, sidebarHeight;

        public NocturneChangelogDialog()
        {
            Text = "История изменений · " + AppBrand.Name;
            AccessibleName = Text;
            NocturneHelp.Install(this);
            AutoScaleMode = AutoScaleMode.None;
            StartPosition = FormStartPosition.CenterParent;
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            TopMost = true;
            BackColor = Page;
            ClientSize = new Size(DesignWidth, DesignHeight);
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                ControlStyles.ResizeRedraw, true);

            viewTrack.TabIndex = 0;
            viewTrack.Controls.AddRange(new Control[] { versionsButton, timelineButton });
            versionsButton.TabIndex = 0;
            timelineButton.TabIndex = 1;
            closeButton.TabIndex = 1;
            allButton.TabIndex = 3;
            featuresButton.TabIndex = 4;
            fixesButton.TabIndex = 5;
            releaseNav.TabIndex = 6;
            releaseDetail.TabIndex = 7;
            searchBar.Controls.Add(search);
            search.Controls.Add(searchHint);
            Controls.AddRange(new Control[] { viewTrack, closeButton, searchBar, allButton, featuresButton, fixesButton,
                releaseNav, releaseDetail, releaseCount });
            ActiveControl = versionsButton;

            versionsButton.Click += delegate { SetTimeline(false); };
            timelineButton.Click += delegate { SetTimeline(true); };
            closeButton.Click += delegate { Close(); };
            allButton.Click += delegate { SetFilter(Filter.All); };
            featuresButton.Click += delegate { SetFilter(Filter.Features); };
            fixesButton.Click += delegate { SetFilter(Filter.Fixes); };
            search.TextChanged += delegate { RefreshSearch(); UpdateResults(); };
            search.GotFocus += delegate { RefreshSearch(); };
            search.LostFocus += delegate { RefreshSearch(); };
            searchHint.Click += delegate { search.Focus(); };
            searchBar.Click += delegate { search.Focus(); };
            searchBar.Paint += PaintSearch;
        }

        protected override void OnLoad(EventArgs e)
        {
            dpiScale = DeviceDpi / 96f;
            smallFont = CreateFont(12);
            strongFont = CreateFont(13, true);
            bodyFont = CreateFont(14);
            headingFont = CreateFont(19, true);
            titleFont = CreateFont(27, true);
            foreach (Control button in new Control[] { versionsButton, timelineButton, allButton, featuresButton, fixesButton })
                button.Font = smallFont;
            closeButton.Font = CreateFont(22);
            search.Font = searchHint.Font = releaseCount.Font = smallFont;

            Rectangle workArea = Screen.FromControl(Owner ?? this).WorkingArea;
            ClientSize = new Size(Math.Min(S(DesignWidth), workArea.Width - S(20)),
                Math.Min(S(DesignHeight), workArea.Height - S(20)));
            // Center again after measuring the real DPI and work area.
            Rectangle anchor = Owner == null ? workArea : Owner.Bounds;
            Location = new Point(
                Math.Max(workArea.Left, Math.Min(workArea.Right - Width, anchor.Left + (anchor.Width - Width) / 2)),
                Math.Max(workArea.Top, Math.Min(workArea.Bottom - Height, anchor.Top + (anchor.Height - Height) / 2)));
            layoutReady = true;
            LayoutHistory();
            base.OnLoad(e);
        }

        protected override void OnSizeChanged(EventArgs e)
        {
            base.OnSizeChanged(e);
            if (layoutReady) LayoutHistory();
        }

        private void LayoutHistory()
        {
            int width = ClientSize.Width;
            int height = ClientSize.Height;
            compact = width < S(525);
            stackedHeader = width < S(480);
            headerHeight = S(stackedHeader ? 102 : 77);
            sidebarWidth = compact ? width : Math.Max(S(156), width * 26 / 100);
            sidebarHeight = compact ? Math.Min(S(157), (height - headerHeight) / 2) : height - headerHeight;
            int footerHeight = S(compact ? 26 : 37);
            int bodyX = compact ? 0 : sidebarWidth + 1;
            int filterY = compact ? headerHeight + sidebarHeight : headerHeight;
            int bodyY = filterY + S(54);

            SuspendLayout();
            viewTrack.Radius = S(9);
            viewTrack.SetBounds(stackedHeader ? S(14) : width - S(210), S(stackedHeader ? 61 : 20), S(152), S(36));
            versionsButton.SetBounds(S(3), S(3), S(94), S(30));
            timelineButton.SetBounds(S(98), S(3), S(51), S(30));
            closeButton.SetBounds(width - S(49), S(22), S(31), S(32));
            searchBar.SetBounds(S(11), headerHeight + S(13), sidebarWidth - S(22), S(34));
            int inputY = (searchBar.Height - search.PreferredHeight) / 2;
            search.SetBounds(S(27), inputY, searchBar.Width - S(34), search.PreferredHeight);
            searchHint.Bounds = search.ClientRectangle;
            releaseCount.SetBounds(S(18), headerHeight + sidebarHeight - footerHeight + 1,
                sidebarWidth - S(28), footerHeight - 1);
            releaseNav.SetBounds(0, searchBar.Bottom + S(7), sidebarWidth,
                Math.Max(1, releaseCount.Top - searchBar.Bottom - S(8)));

            int filtersX = bodyX + S(compact ? 12 : 22);
            allButton.SetBounds(filtersX, filterY + S(13), S(39), S(31));
            featuresButton.SetBounds(allButton.Right + S(6), allButton.Top, S(55), allButton.Height);
            fixesButton.SetBounds(featuresButton.Right + S(6), allButton.Top, S(97), allButton.Height);
            releaseDetail.SetBounds(bodyX, bodyY, width - bodyX, Math.Max(1, height - bodyY - S(2)));
            ResumeLayout(false);

            var oldRegion = Region;
            using (var path = NocturneTheme.Rounded(ClientRectangle, S(17)))
                Region = new Region(path);
            if (oldRegion != null) oldRegion.Dispose();
            BuildReleaseNavigation();
            RenderDetail();
            Invalidate();
        }

        private void RefreshSearch()
        {
            searchHint.Visible = search.TextLength == 0 && !search.Focused;
            searchBar.Invalidate();
        }

        private void SetFilter(Filter value)
        {
            if (value == filter) return;
            filter = value;
            allButton.Selected = value == Filter.All;
            featuresButton.Selected = value == Filter.Features;
            fixesButton.Selected = value == Filter.Fixes;
            UpdateResults();
        }

        private void SetTimeline(bool show)
        {
            if (timelineButton.Selected == show) return;
            versionsButton.Selected = !show;
            timelineButton.Selected = show;
            RenderDetail();
        }

        private void UpdateResults()
        {
            if (!layoutReady) return;
            string[] terms = Normalize(search.Text).Split((char[])null, StringSplitOptions.RemoveEmptyEntries);
            visibleReleases = AppChangelog.Releases.Where(release => Matches(release, terms)).ToArray();
            if (!visibleReleases.Contains(selectedRelease))
                selectedRelease = visibleReleases.FirstOrDefault();
            BuildReleaseNavigation();
            RenderDetail();
        }

        private bool Matches(AppRelease release, string[] terms)
        {
            if (filter == Filter.Features && release.Features.Length == 0 ||
                filter == Filter.Fixes && release.Fixes.Length == 0)
                return false;
            if (terms.Length == 0) return true;
            string text = "v" + release.Version + " " + release.Date + " " + release.Title + " " + release.Summary;
            if (filter != Filter.Fixes) text += " " + String.Join(" ", release.Features);
            if (filter != Filter.Features) text += " " + String.Join(" ", release.Fixes);
            string searchable = Normalize(text);
            return terms.All(searchable.Contains);
        }

        private static string Normalize(string text)
        {
            return text.ToLowerInvariant().Replace('ё', 'е');
        }

        private void BuildReleaseNavigation()
        {
            releaseNav.SuspendLayout();
            try
            {
                ClearViewport(releaseNav);
                releaseButtons.Clear();
                var controls = new List<Control>();
                int y = 0;
                int left = S(10);
                int width = releaseNav.Width - left - S(5) - SystemInformation.VerticalScrollBarWidth;
                string group = null;
                foreach (AppRelease release in visibleReleases)
                {
                    DateTime date;
                    string month = DateTime.TryParseExact(release.Date, "dd.MM.yyyy", CultureInfo.InvariantCulture,
                        DateTimeStyles.None, out date) ? Russian.TextInfo.ToTitleCase(date.ToString("MMMM yyyy", Russian)) : release.Date;
                    if (month != group)
                    {
                        controls.Add(LabelAt(month, left + S(8), y, width - S(8), S(23), smallFont, Muted));
                        y += S(23);
                        group = month;
                    }
                    var button = new NocturneReleaseButton(release, smallFont, strongFont, dpiScale) {
                        Bounds = new Rectangle(left, y, width, S(34)), Selected = release == selectedRelease,
                        TabStop = release == selectedRelease
                    };
                    button.Click += delegate { SelectRelease(button); };
                    button.KeyDown += OnReleaseKeyDown;
                    releaseButtons.Add(button);
                    controls.Add(button);
                    y += S(35);
                }
                releaseNav.Controls.AddRange(controls.ToArray());
                releaseNav.AutoScrollMinSize = new Size(0, y + S(5));
            }
            finally { releaseNav.ResumeLayout(true); }
            var selected = releaseButtons.FirstOrDefault(button => button.Selected);
            if (selected != null) releaseNav.ScrollControlIntoView(selected);
            int count = visibleReleases.Length;
            int total = AppChangelog.Releases.Length;
            string noun = total % 100 >= 11 && total % 100 <= 14 ? "версий" :
                total % 10 == 1 ? "версия" : total % 10 >= 2 && total % 10 <= 4 ? "версии" : "версий";
            releaseCount.Text = count == total ? count + " " + noun : count + " из " + total + " версий";
        }

        private void SelectRelease(NocturneReleaseButton selected)
        {
            selectedRelease = selected.Release;
            foreach (NocturneReleaseButton button in releaseButtons)
                button.TabStop = button.Selected = button == selected;
            if (timelineButton.Selected)
                JumpToRelease();
            else
                RenderDetail();
        }

        private void OnReleaseKeyDown(object sender, KeyEventArgs e)
        {
            int index = releaseButtons.IndexOf((NocturneReleaseButton)sender);
            switch (e.KeyCode)
            {
                case Keys.Up: index = Math.Max(0, index - 1); break;
                case Keys.Down: index = Math.Min(releaseButtons.Count - 1, index + 1); break;
                case Keys.Home: index = 0; break;
                case Keys.End: index = releaseButtons.Count - 1; break;
                default: return;
            }
            var next = releaseButtons[index];
            SelectRelease(next);
            releaseNav.ScrollControlIntoView(next);
            next.Focus();
            e.SuppressKeyPress = true;
        }

        private void RenderDetail()
        {
            releaseDetail.SuspendLayout();
            try
            {
                ClearViewport(releaseDetail);
                releaseOffsets.Clear();
                int x = S(compact ? 15 : 22);
                int width = releaseDetail.Width - x - S(7) - SystemInformation.VerticalScrollBarWidth;
                int y = S(22);
                var controls = new List<Control>();
                if (selectedRelease == null)
                {
                    controls.Add(LabelAt("Ничего не найдено", x, y, width, S(25), strongFont, NocturneTheme.Ink));
                    y = AddText(controls, "Измените запрос или выберите «Все».", x, y + S(28), width, bodyFont, Muted);
                }
                else if (timelineButton.Selected)
                {
                    foreach (AppRelease release in visibleReleases)
                    {
                        if (controls.Count > 0)
                        {
                            controls.Add(Separator(x, y, width));
                            y += S(23);
                        }
                        y = AddRelease(controls, release, x, y, width) + S(16);
                    }
                }
                else
                    y = AddRelease(controls, selectedRelease, x, y, width);
                releaseDetail.Controls.AddRange(controls.ToArray());
                releaseDetail.AutoScrollMinSize = new Size(0, y + S(14));
            }
            finally { releaseDetail.ResumeLayout(true); }
            if (timelineButton.Selected) JumpToRelease();
        }

        private int AddRelease(List<Control> controls, AppRelease release, int x, int y, int width)
        {
            releaseOffsets.Add(release, y - S(22));
            string version = "v" + release.Version;
            int versionWidth = NocturneSettingsLabel.Measure(version, strongFont, width, false).Width + S(2);
            controls.Add(LabelAt(version, x, y, versionWidth, S(21), strongFont, NocturneTheme.Ink));
            if (release == AppChangelog.Releases[0])
            {
                var badge = LabelAt("• Текущая", x + versionWidth + S(7), y + S(2), S(76), S(17), smallFont, Green);
                badge.TextAlign = ContentAlignment.MiddleCenter;
                badge.BackColor = GreenBack;
                controls.Add(badge);
            }
            var date = LabelAt(release.Date, x + width - S(90), y, S(90), S(21), smallFont, Muted);
            date.TextAlign = ContentAlignment.MiddleRight;
            controls.Add(date);
            y = AddText(controls, release.Title, x, y + S(30), HeadingWidth(release.Title, width), titleFont, NocturneTheme.Ink);
            y = AddText(controls, release.Summary, x, y + S(8), width, bodyFont, Body) + S(20);
            if (filter != Filter.Fixes && release.Features.Length > 0)
                y = AddChangeGroup(controls, release.Features, x, y, width, false);
            if (filter != Filter.Features && release.Fixes.Length > 0)
                y = AddChangeGroup(controls, release.Fixes, x, y, width, true);
            return y;
        }

        private int HeadingWidth(string title, int width)
        {
            if (NocturneSettingsLabel.Measure(title, titleFont, width, false).Width <= width)
                return width;
            int height = NocturneSettingsLabel.Measure(title, titleFont, width, true).Height;
            int low = width / 2;
            int high = width;
            while (low < high)
            {
                int middle = (low + high) / 2;
                if (NocturneSettingsLabel.Measure(title, titleFont, middle, true).Height > height)
                    low = middle + 1;
                else
                    high = middle;
            }
            return Math.Min(width, high + S(4));
        }

        private int AddChangeGroup(List<Control> controls, string[] changes, int x, int y, int width, bool fixes)
        {
            controls.Add(Separator(x, y, width));
            y += S(13);
            var tile = new NocturneHistoryGlyph(fixes ? NocturneIcon.Check : NocturneIcon.Plus,
                fixes ? Amber : Green, fixes ? AmberBack : GreenBack, Page, dpiScale) {
                Bounds = new Rectangle(x, y, S(27), S(27))
            };
            controls.Add(tile);
            int textX = x + S(37);
            int textWidth = width - S(37);
            controls.Add(LabelAt(fixes ? "Исправлено" : "Новое", textX, y, textWidth, S(21), strongFont, fixes ? Amber : Green));
            y += S(23);
            foreach (string change in changes)
            {
                int indent = changes.Length > 1 ? S(10) : 0;
                if (indent > 0) controls.Add(LabelAt("·", textX, y, indent, S(17), bodyFont, Muted));
                y = AddText(controls, change, textX + indent, y, textWidth - indent, bodyFont, Body) + S(5);
            }
            return y + S(8);
        }

        private int AddText(List<Control> controls, string text, int x, int y, int width, Font font, Color ink)
        {
            int height = NocturneSettingsLabel.Measure(text, font, width, true).Height + S(2);
            var label = LabelAt(text, x, y, width, height, font, ink);
            label.TextAlign = ContentAlignment.TopLeft;
            controls.Add(label);
            return y + height;
        }

        private void JumpToRelease()
        {
            int offset;
            if (selectedRelease != null && releaseOffsets.TryGetValue(selectedRelease, out offset))
                releaseDetail.AutoScrollPosition = new Point(0, offset);
        }

        private void PaintSearch(object sender, PaintEventArgs e)
        {
            var graphics = e.Graphics;
            graphics.SmoothingMode = SmoothingMode.AntiAlias;
            var bounds = new RectangleF(.5f, .5f, searchBar.Width - 1, searchBar.Height - 1);
            using (var brush = new SolidBrush(Page))
                NocturneTheme.FillRounded(graphics, brush, bounds, S(7));
            using (var pen = new Pen(search.Focused ? Green : Line))
                NocturneTheme.DrawRounded(graphics, pen, bounds, S(7));
            using (var pen = new Pen(Muted, 1.3f * dpiScale))
            {
                var lens = new RectangleF(S(10), S(10), S(9), S(9));
                graphics.DrawEllipse(pen, lens);
                graphics.DrawLine(pen, S(18), S(18), S(22), S(22));
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            if (!layoutReady) return;
            Graphics graphics = e.Graphics;
            graphics.SmoothingMode = SmoothingMode.AntiAlias;
            using (var brush = new SolidBrush(Header))
                graphics.FillRectangle(brush, 0, 0, ClientSize.Width, headerHeight);
            using (var brush = new SolidBrush(Sidebar))
                graphics.FillRectangle(brush, 0, headerHeight, sidebarWidth, sidebarHeight);
            var mark = new RectangleF(S(19), S(19), S(39), S(39));
            NocturneHistoryGlyph.Draw(graphics, mark, S(11), S(16), NocturneIcon.Clock, Green, GreenBack);
            NocturneSettingsText.DrawText(graphics, "История изменений", headingFont,
                new Rectangle(S(70), S(17), Math.Max(1, (stackedHeader ? closeButton.Left : viewTrack.Left) - S(78)), S(25)),
                NocturneTheme.Ink, TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.VerticalCenter);
            NocturneSettingsText.DrawText(graphics, AppBrand.Name, smallFont,
                new Rectangle(S(70), S(45), S(150), S(17)), Muted, TextFormatFlags.SingleLine);
            using (var pen = new Pen(Line))
            {
                graphics.DrawLine(pen, 0, headerHeight - 1, ClientSize.Width, headerHeight - 1);
                if (compact)
                    graphics.DrawLine(pen, 0, headerHeight + sidebarHeight - 1, ClientSize.Width, headerHeight + sidebarHeight - 1);
                else
                    graphics.DrawLine(pen, sidebarWidth, headerHeight, sidebarWidth, ClientSize.Height);
                graphics.DrawLine(pen, 0, releaseCount.Top - 1, sidebarWidth, releaseCount.Top - 1);
                graphics.DrawLine(pen, releaseDetail.Left, releaseDetail.Top - 1, ClientSize.Width, releaseDetail.Top - 1);
                NocturneTheme.DrawRounded(graphics, pen, new RectangleF(.5f, .5f,
                    ClientSize.Width - 1f, ClientSize.Height - 1f), S(17));
            }
        }

        protected override bool ProcessCmdKey(ref Message message, Keys keyData)
        {
            if (keyData == (Keys.Control | Keys.F))
            {
                search.Focus();
                search.SelectAll();
                return true;
            }
            if (keyData == Keys.Escape)
            {
                if (search.Focused && search.TextLength > 0) search.Clear();
                else Close();
                return true;
            }
            if (!search.Focused && (keyData == Keys.PageUp || keyData == Keys.PageDown))
            {
                int step = Math.Max(1, releaseDetail.ClientSize.Height - S(24));
                int scroll = -releaseDetail.AutoScrollPosition.Y + (keyData == Keys.PageDown ? step : -step);
                releaseDetail.AutoScrollPosition = new Point(0, Math.Max(0, scroll));
                return true;
            }
            return base.ProcessCmdKey(ref message, keyData);
        }

        protected override void WndProc(ref Message message)
        {
            base.WndProc(ref message);
            if (message.Msg != NcHitTest || message.Result.ToInt32() != 1) return;
            int raw = message.LParam.ToInt32();
            var point = PointToClient(new Point((short)(raw & 0xffff), (short)(raw >> 16)));
            if (point.Y < headerHeight && !viewTrack.Bounds.Contains(point) && !closeButton.Bounds.Contains(point))
                message.Result = new IntPtr(2);
        }

        protected override void Dispose(bool disposing)
        {
            base.Dispose(disposing);
            if (disposing)
            {
                foreach (Font font in fonts) font.Dispose();
                fonts.Clear();
            }
        }

        private int S(int value) { return (int)Math.Round(value * dpiScale); }

        private Font CreateFont(int size, bool strong = false)
        {
            var font = new Font(strong ? "Segoe UI Semibold" : "Segoe UI", S(size), FontStyle.Regular, GraphicsUnit.Pixel);
            fonts.Add(font);
            return font;
        }

        private static NocturneScrollPanel CreateViewport(Color background, string name)
        {
            return new NocturneScrollPanel { AutoScroll = true, BackColor = background, TabStop = false, AccessibleName = name };
        }

        private static void ClearViewport(Panel viewport)
        {
            viewport.AutoScrollPosition = Point.Empty;
            viewport.AutoScrollMinSize = Size.Empty;
            while (viewport.Controls.Count > 0) viewport.Controls[0].Dispose();
        }

        private static Label LabelAt(string text, int x, int y, int width, int height, Font font, Color ink)
        {
            return new NocturneSettingsLabel {
                Text = text, Bounds = new Rectangle(x, y, width, height), Font = font, ForeColor = ink,
                BackColor = Color.Transparent, TextAlign = ContentAlignment.MiddleLeft, UseMnemonic = false
            };
        }

        private static Control Separator(int x, int y, int width)
        {
            return new Panel { Bounds = new Rectangle(x, y, width, 1), BackColor = Line, TabStop = false };
        }
    }

    internal sealed class NocturneChangelogButton : NocturneSettingsClickable
    {
        private bool selected;
        internal bool Selected
        {
            get { return selected; }
            set
            {
                selected = value;
                AccessibleDescription = value ? "Выбрано" : null;
                Invalidate();
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            var bounds = new RectangleF(.5f, .5f, Width - 1, Height - 1);
            float radius = 6f * DeviceDpi / 96f;
            if (Selected || Hovered)
                using (var brush = new SolidBrush(Selected ? Color.FromArgb(48, 58, 69) : Color.FromArgb(41, 50, 59)))
                    NocturneTheme.FillRounded(e.Graphics, brush, bounds, radius);
            if (Focused && ShowFocusCues)
                using (var pen = new Pen(NocturneTheme.Accent))
                    NocturneTheme.DrawRounded(e.Graphics, pen, bounds, radius);
            NocturneSettingsText.DrawText(e.Graphics, Text, Font, ClientRectangle,
                Selected || Hovered ? NocturneTheme.Ink : NocturneTheme.Muted,
                TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter | TextFormatFlags.HorizontalCenter);
        }
    }

    internal sealed class NocturneReleaseButton : NocturneSettingsClickable
    {
        private readonly Font strongFont;
        private readonly float scale;
        private readonly string date;
        internal readonly AppRelease Release;
        private bool selected;
        internal bool Selected
        {
            get { return selected; }
            set
            {
                selected = value;
                AccessibleDescription = value ? "Выбрана" : null;
                Invalidate();
            }
        }

        internal NocturneReleaseButton(AppRelease release, Font regularFont, Font strongFont, float scale)
        {
            Release = release;
            Font = regularFont;
            this.strongFont = strongFont;
            this.scale = scale;
            date = release.Date.Length == 10 ? release.Date.Substring(0, 5) : release.Date;
            AccessibleName = "Версия " + release.Version + ", " + release.Date + ", " + release.Title;
        }

        protected override bool IsInputKey(Keys keyData)
        {
            return keyData == Keys.Up || keyData == Keys.Down || keyData == Keys.Home || keyData == Keys.End ||
                base.IsInputKey(keyData);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            var bounds = new RectangleF(.5f, .5f, Width - 1, Height - 1);
            if (Selected || Hovered)
                using (var brush = new SolidBrush(Selected ? Color.FromArgb(42, 54, 46) : Color.FromArgb(36, 45, 54)))
                    NocturneTheme.FillRounded(e.Graphics, brush, bounds, 6 * scale);
            if (Selected)
                using (var brush = new SolidBrush(NocturneTheme.Accent))
                    e.Graphics.FillRectangle(brush, 0, 8 * scale, 2 * scale, Height - 16 * scale);
            if (Focused && ShowFocusCues)
                using (var pen = new Pen(NocturneTheme.Accent))
                    NocturneTheme.DrawRounded(e.Graphics, pen, bounds, 6 * scale);

            int inset = (int)Math.Round(10 * scale);
            int dateWidth = (int)Math.Round(50 * scale);
            var textFlags = TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis;
            NocturneSettingsText.DrawText(e.Graphics, "v" + Release.Version, Selected ? strongFont : Font,
                new Rectangle(inset, 0, Width - dateWidth - inset, Height),
                Selected ? NocturneTheme.Ink : Color.FromArgb(194, 203, 213), textFlags);
            NocturneSettingsText.DrawText(e.Graphics, date, Font,
                new Rectangle(Width - dateWidth - inset, 0, dateWidth, Height), NocturneTheme.Muted,
                textFlags | TextFormatFlags.Right);
        }
    }

    internal sealed class NocturneHistoryGlyph : Control
    {
        private readonly NocturneIcon icon;
        private readonly Color ink, plate;
        private readonly float scale;

        internal NocturneHistoryGlyph(NocturneIcon icon, Color ink, Color plate, Color surface, float scale)
        {
            this.icon = icon;
            this.ink = ink;
            this.plate = plate;
            this.scale = scale;
            BackColor = surface;
            TabStop = false;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            Draw(e.Graphics, ClientRectangle, 7 * scale, 13 * scale, icon, ink, plate);
        }

        internal static void Draw(Graphics graphics, RectangleF bounds, float radius, float size,
            NocturneIcon icon, Color ink, Color plate)
        {
            graphics.SmoothingMode = SmoothingMode.AntiAlias;
            using (var brush = new SolidBrush(plate))
                NocturneTheme.FillRounded(graphics, brush, bounds, radius);
            NocturneIcons.Draw(graphics, icon, new RectangleF(bounds.X + (bounds.Width - size) / 2,
                bounds.Y + (bounds.Height - size) / 2, size, size), ink);
        }
    }

    internal class NocturneScrollPanel : Panel
    {
        [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)]
        private static extern int SetWindowTheme(IntPtr window, string subAppName, string subIdList);

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            SetWindowTheme(Handle, "DarkMode_Explorer", null);
        }
    }
}
