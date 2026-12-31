using System;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Windows.Forms;

namespace BarracudaOverlay
{
    internal sealed class NocturneUpdateNotification : Form
    {
        private readonly Timer lifetime = new Timer { Interval = 20000 };

        internal NocturneUpdateNotification(Version version, Action openRelease, Action remindLater)
        {
            Text = "Обновление not_synapse";
            NocturneHelp.Install(this);
            AutoScaleMode = AutoScaleMode.Dpi;
            AutoScaleDimensions = new SizeF(96, 96);
            AutoSize = true;
            AutoSizeMode = AutoSizeMode.GrowAndShrink;
            StartPosition = FormStartPosition.Manual;
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            TopMost = true;
            KeyPreview = true;
            BackColor = Color.FromArgb(25, 30, 38);
            ForeColor = NocturneTheme.Ink;
            Font = NocturneTheme.ActionFont;
            Padding = new Padding(16);

            var layout = new TableLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
                ColumnCount = 1, Dock = DockStyle.Fill };
            Controls.Add(layout);

            var header = new Panel { Dock = DockStyle.Top, Height = 32, MinimumSize = new Size(310, 32), Margin = Padding.Empty };
            var appName = new Label { Text = "not_synapse", ForeColor = NocturneTheme.Muted,
                Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft };
            var close = new NocturneSettingsIconButton { Icon = NocturneIcon.Close, AccessibleName = "Закрыть",
                Width = 32, Dock = DockStyle.Right };
            close.Click += delegate { Close(); };
            header.Controls.Add(appName);
            header.Controls.Add(close);
            layout.Controls.Add(header);
            layout.Controls.Add(new Label { Text = "Доступна версия " + version, AutoSize = true,
                Font = NocturneTheme.PercentFont, Margin = new Padding(0, 7, 0, 4) });
            layout.Controls.Add(new Label { Text = "Что изменилось и как обновиться — в разделе «Обновления».",
                AutoSize = true, MaximumSize = new Size(310, 0), ForeColor = NocturneTheme.Muted,
                Margin = new Padding(0, 0, 0, 12) });

            var actions = new FlowLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
                WrapContents = false, Margin = Padding.Empty };
            actions.Controls.Add(CreateButton("Что нового", true, delegate { Close(); openRelease(); }));
            actions.Controls.Add(CreateButton("Позже", false, delegate { remindLater(); Close(); }));
            layout.Controls.Add(actions);
            lifetime.Tick += delegate
            {
                if (!Bounds.Contains(Cursor.Position) && !ContainsFocus)
                    Close();
            };
        }

        protected override bool ShowWithoutActivation { get { return true; } }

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

        private static Button CreateButton(string label, bool primary, Action click)
        {
            var button = new Button { Text = label, AutoSize = true, FlatStyle = FlatStyle.Flat,
                MinimumSize = new Size(90, 36), Padding = new Padding(10, 0, 10, 0),
                Margin = new Padding(0, 0, 10, 0), Cursor = Cursors.Hand,
                ForeColor = primary ? NocturneTheme.Accent : NocturneTheme.Ink,
                BackColor = primary ? Color.FromArgb(38, 57, 34) : Color.FromArgb(36, 43, 53) };
            button.FlatAppearance.BorderColor = primary ? Color.FromArgb(81, 110, 67) : Color.FromArgb(62, 73, 87);
            button.Click += delegate { click(); };
            return button;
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
