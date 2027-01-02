using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.IO;
using System.Windows.Forms;

namespace BarracudaOverlay
{
    internal sealed class NocturneUpdateNotification : Form
    {
        private const int NotificationWidth = 380;
        private static readonly Color Surface = Color.FromArgb(24, 34, 31);
        private static readonly Color Border = Color.FromArgb(59, 78, 69);
        private static readonly Color Muted = Color.FromArgb(183, 200, 189);
        private static readonly Color Accent = Color.FromArgb(182, 239, 134);
        private readonly Timer lifetime = new Timer { Interval = 20000 };

        internal NocturneUpdateNotification(Version version, Action openRelease, Action remindLater)
        {
            Text = "Обновление " + AppBrand.Name;
            NocturneHelp.Install(this);
            SuspendLayout();
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);
            AutoScaleDimensions = new SizeF(96, 96);
            AutoScaleMode = AutoScaleMode.Dpi;
            StartPosition = FormStartPosition.Manual;
            FormBorderStyle = FormBorderStyle.None;
            ClientSize = new Size(NotificationWidth, 220);
            ShowInTaskbar = false;
            TopMost = true;
            KeyPreview = true;
            BackColor = Surface;
            ForeColor = NocturneTheme.Ink;

            var appName = new Label
            {
                Text = AppBrand.Name,
                Bounds = new Rectangle(47, 15, 262, 30),
                ForeColor = Muted,
                Font = NocturneTheme.DeviceFont,
                TextAlign = ContentAlignment.MiddleLeft
            };
            var close = CreateButton(string.Empty, new Rectangle(331, 15, 30, 30), Close);
            close.AccessibleName = "Закрыть";

            var versionPanel = new VersionPanel(version.ToString()) { Bounds = new Rectangle(19, 57, 342, 93) };
            var whatsNew = CreateButton("Что нового", new Rectangle(19, 164, 125, 38),
                delegate { Close(); openRelease(); }, primary: true);
            var later = CreateButton("Позже", new Rectangle(152, 164, 73, 38),
                delegate { remindLater(); Close(); });
            Controls.AddRange(new Control[] { appName, close, versionPanel, whatsNew, later });
            ResumeLayout(true);

            lifetime.Tick += delegate
            {
                if (!Bounds.Contains(Cursor.Position) && !ContainsFocus)
                    Close();
            };
        }

        protected override bool ShowWithoutActivation { get { return true; } }

        protected override void OnSizeChanged(EventArgs e)
        {
            base.OnSizeChanged(e);
            SetRoundedRegion(this, ClientSize.Width * (18f / NotificationWidth));
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            float scale = ClientSize.Width / (float)NotificationWidth;
            GraphicsState state = e.Graphics.Save();
            try
            {
                e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                AppBrand.DrawMark(e.Graphics, new RectangleF(20 * scale, 21 * scale, 21 * scale, 18 * scale));
            }
            finally { e.Graphics.Restore(state); }
            DrawBorder(e.Graphics, ClientSize, ClientSize.Width * (18f / NotificationWidth), Border);
        }

        protected override void OnShown(EventArgs e)
        {
            Rectangle workArea = Screen.PrimaryScreen.WorkingArea;
            int margin = Math.Max(8, SystemInformation.SmallIconSize.Width);
            Location = new Point(Math.Max(workArea.Left, workArea.Right - Width - margin),
                Math.Max(workArea.Top, workArea.Bottom - Height - margin));
            base.OnShown(e);
            lifetime.Start();
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Escape)
            {
                e.Handled = true;
                Close();
            }
            base.OnKeyDown(e);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
                lifetime.Dispose();
            base.Dispose(disposing);
        }

        private static Button CreateButton(string label, Rectangle bounds, Action click, bool primary = false)
        {
            var button = new NotificationButton(label, bounds, primary);
            button.Click += delegate { click(); };
            return button;
        }

        private sealed class NotificationButton : Button
        {
            private readonly bool primary;
            private readonly float radiusPerPixel;

            internal NotificationButton(string label, Rectangle bounds, bool primary)
            {
                this.primary = primary;
                radiusPerPixel = 9f / bounds.Height;
                Text = label;
                Bounds = bounds;
                Font = NocturneTheme.CaptionFont;
                FlatStyle = FlatStyle.Flat;
                UseVisualStyleBackColor = false;
                Cursor = Cursors.Hand;
                ForeColor = primary ? Color.FromArgb(21, 33, 18) : NocturneTheme.Ink;
                BackColor = primary ? Accent : Color.FromArgb(33, 45, 39);
                FlatAppearance.MouseOverBackColor = primary ? Color.FromArgb(196, 247, 156) : Color.FromArgb(45, 60, 51);
                FlatAppearance.MouseDownBackColor = primary ? Color.FromArgb(161, 219, 114) : Color.FromArgb(53, 70, 59);
            }

            protected override void OnPaint(PaintEventArgs e)
            {
                Graphics graphics = e.Graphics;
                bool hovered = ClientRectangle.Contains(PointToClient(Cursor.Position));
                Color fill = !hovered ? BackColor : Capture && (MouseButtons & MouseButtons.Left) != 0
                    ? FlatAppearance.MouseDownBackColor : FlatAppearance.MouseOverBackColor;
                float radius = Height * radiusPerPixel;
                var bounds = new RectangleF(.5f, .5f, Width - 1f, Height - 1f);
                using (var background = new SolidBrush(Surface))
                    graphics.FillRectangle(background, ClientRectangle);
                graphics.SmoothingMode = SmoothingMode.AntiAlias;
                using (var brush = new SolidBrush(fill))
                    NocturneTheme.FillRounded(graphics, brush, bounds, radius);
                Color outline = Focused && ShowFocusCues ? Accent : primary ? Color.FromArgb(193, 244, 151) : Border;
                DrawBorder(graphics, ClientSize, radius, outline);

                if (Text.Length == 0)
                {
                    float size = Height * (14f / 30f);
                    NocturneIcons.Draw(graphics, NocturneIcon.Close,
                        new RectangleF((Width - size) / 2f, (Height - size) / 2f, size, size), Muted);
                    return;
                }

                const TextFormatFlags align = TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter;
                Rectangle textBounds = ClientRectangle;
                if (primary)
                {
                    textBounds.Width -= Height / 2;
                    NocturneSettingsText.DrawText(graphics, "→", Font,
                        new Rectangle(Width - Height, 0, Height, Height), ForeColor, align);
                }
                NocturneSettingsText.DrawText(graphics, Text, Font, textBounds, ForeColor, align);
            }
        }

        private static void SetRoundedRegion(Control control, float radius)
        {
            if (control.ClientSize.Width < 2 || control.ClientSize.Height < 2)
                return;
            Region previous = control.Region;
            using (GraphicsPath path = NocturneTheme.Rounded(control.ClientRectangle, radius))
                control.Region = new Region(path);
            if (previous != null)
                previous.Dispose();
        }

        private static void DrawBorder(Graphics graphics, Size size, float radius, Color color)
        {
            if (size.Width < 2 || size.Height < 2)
                return;
            graphics.SmoothingMode = SmoothingMode.AntiAlias;
            using (var pen = new Pen(color))
                NocturneTheme.DrawRounded(graphics, pen, new RectangleF(.5f, .5f, size.Width - 1f, size.Height - 1f), radius);
        }

        private sealed class VersionPanel : Panel
        {
            private static readonly Color PanelBackground = Color.FromArgb(38, 56, 46);
            private static readonly Color PanelBorder = Color.FromArgb(75, 102, 80);
            private static readonly Font VersionFont = new Font("Segoe UI Variable Text", 30f, FontStyle.Bold, GraphicsUnit.Point);

            internal VersionPanel(string version)
            {
                SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                    ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
                Controls.Add(new Label
                {
                    Text = "Доступна версия",
                    Bounds = new Rectangle(15, 13, 312, 20),
                    BackColor = Color.Transparent,
                    ForeColor = Color.FromArgb(211, 226, 213),
                    Font = NocturneTheme.CaptionFont,
                    TextAlign = ContentAlignment.MiddleLeft
                });
                Controls.Add(new Label
                {
                    Text = version,
                    Bounds = new Rectangle(15, 33, 312, 46),
                    BackColor = Color.Transparent,
                    ForeColor = Color.FromArgb(196, 247, 156),
                    Font = VersionFont,
                    AutoEllipsis = true,
                    TextAlign = ContentAlignment.MiddleLeft
                });
            }

            protected override void OnPaint(PaintEventArgs e)
            {
                base.OnPaint(e);
                if (Width < 2 || Height < 2)
                    return;

                Graphics graphics = e.Graphics;
                graphics.SmoothingMode = SmoothingMode.AntiAlias;
                float scale = Height / 93f;
                float radius = 13f * scale;
                var bounds = new RectangleF(.5f, .5f, Width - 1f, Height - 1f);
                using (GraphicsPath outline = NocturneTheme.Rounded(bounds, radius))
                using (var glow = new GraphicsPath())
                using (var background = new SolidBrush(PanelBackground))
                {
                    graphics.FillPath(background, outline);
                    glow.AddEllipse(bounds.Left, bounds.Top - bounds.Height * 1.4f, bounds.Width * 2f, bounds.Height * 2.8f);
                    using (var gradient = new PathGradientBrush(glow))
                    {
                        gradient.CenterColor = Color.FromArgb(64, 95, 64);
                        gradient.SurroundColors = new[] { PanelBackground };
                        graphics.FillPath(gradient, outline);
                    }

                    GraphicsState state = graphics.Save();
                    graphics.SetClip(outline, CombineMode.Intersect);
                    DrawRings(graphics, scale);
                    graphics.Restore(state);

                    using (var border = new Pen(PanelBorder))
                        graphics.DrawPath(border, outline);
                }
            }

            private void DrawRings(Graphics graphics, float scale)
            {
                var ring = new RectangleF(Width - 123f * scale, -53f * scale, 166f * scale, 166f * scale);
                using (var pen = new Pen(Color.FromArgb(12, Accent), 14f * scale))
                {
                    graphics.DrawEllipse(pen, ring);
                    ring.Inflate(-13f * scale, -13f * scale);
                    pen.Color = Color.FromArgb(17, Accent);
                    pen.Width = 12f * scale;
                    graphics.DrawEllipse(pen, ring);
                    ring.Inflate(-6f * scale, -6f * scale);
                    pen.Color = Color.FromArgb(64, Accent);
                    pen.Width = scale;
                    graphics.DrawEllipse(pen, ring);
                }
            }
        }
    }

    internal sealed class UpdateNotificationPreference
    {
        private readonly string path;
        private Version version;
        private DateTime remindAt;

        internal UpdateNotificationPreference(string settingsPath)
        {
            path = settingsPath != null ? settingsPath + ".update-notification" : Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "PeripheralBatteryOverlay", "update-notification.txt");
            try
            {
                string[] fields = File.ReadAllText(path).Split('|');
                DateTime savedReminder;
                if (fields.Length == 2 && DateTime.TryParseExact(fields[1], "o", CultureInfo.InvariantCulture,
                    DateTimeStyles.RoundtripKind, out savedReminder) && Version.TryParse(fields[0], out version))
                    remindAt = savedReminder;
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        internal bool ShouldShow(Version availableVersion)
        {
            return availableVersion != version || DateTime.UtcNow >= remindAt;
        }

        internal void Save(Version availableVersion, DateTime nextReminder)
        {
            version = availableVersion;
            remindAt = nextReminder;
            string temporary = path + ".tmp";
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path)));
                File.WriteAllText(temporary, version + "|" + remindAt.ToString("o", CultureInfo.InvariantCulture));
                if (File.Exists(path))
                    File.Replace(temporary, path, null);
                else
                    File.Move(temporary, path);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }
}
