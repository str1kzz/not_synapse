using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;

namespace BarracudaOverlay
{
    internal sealed partial class BatteryOverlay
    {
        private readonly HeadsetSessionHistory headsetSession = new HeadsetSessionHistory();

        private async void OpenHeadsetSection(int section, Control anchor)
        {
            if (closing || cancellation.IsCancellationRequested || settingsDialog == null ||
                anchor == null || anchor.IsDisposed || !anchor.IsHandleCreated) return;

            switch (section)
            {
                case 0:
                case 1:
                    OpenAudio(section == 0);
                    break;
                case 2:
                    // DropDown.Show bypasses the owning tray item's DropDownOpening.
                    if (!equalizerBusy) ResetSynapseMenu();
                    var refresh = UpdateEqualizer(null);
                    equalizerItem.DropDown.Show(anchor, anchor.Width, 0);
                    await refresh;
                    break;
                // The lighting page (3) belongs to SettingsDialog itself.
                case 4:
                    autoOffMenu.ShowFromSettings(anchor);
                    break;
                case 5:
                    using (var history = new HeadsetSessionDialog(headsetSession))
                        history.ShowDialog(settingsDialog);
                    break;
            }
        }
    }

    // Only the overlay's existing UI-thread readings are observed. No polling, logs or files.
    internal sealed class HeadsetSessionHistory
    {
        internal const int Limit = 100;
        private readonly List<string> rows = new List<string>();
        private BatteryStatus previous;
        internal event Action Changed;

        internal string[] Snapshot() { return rows.ToArray(); }

        internal void Observe(BatteryStatus reading, DateTime now)
        {
            if (previous != null && previous.Percent == reading.Percent && previous.Charging == reading.Charging &&
                previous.Link == reading.Link && previous.IsLastKnown == reading.IsLastKnown) return;

            previous = reading;
            string state = reading.Link == HeadsetLink.Disconnected ? "Нет связи" :
                reading.IsLastKnown ? "Последнее показание" :
                !reading.Percent.HasValue ? "Нет показания" :
                reading.Charging ? "Зарядка" : "Уровень заряда";
            string charge = reading.Percent.HasValue && reading.Link != HeadsetLink.Disconnected ?
                reading.Percent.Value + "%" : "—";

            rows.Insert(0, now.ToString("dd.MM   HH:mm:ss") + "      " + charge + "      " + state);
            if (rows.Count > Limit) rows.RemoveAt(Limit);
            if (Changed != null) Changed();
        }
    }

    internal sealed class HeadsetSessionDialog : Form
    {
        private readonly HeadsetSessionHistory history;
        private readonly ListBox rows = new ListBox();

        internal HeadsetSessionDialog(HeadsetSessionHistory history)
        {
            this.history = history;
            Text = AccessibleName = "История заряда";
            ShowInTaskbar = false;
            ShowIcon = false;
            StartPosition = FormStartPosition.CenterParent;
            FormBorderStyle = FormBorderStyle.None;
            AutoScaleDimensions = new SizeF(96, 96);
            AutoScaleMode = AutoScaleMode.Dpi;
            BackColor = Color.FromArgb(23, 27, 33);
            ClientSize = new Size(464, 370);
            Controls.Add(new Label {
                Text = Text, Font = NocturneTheme.PercentFont,
                ForeColor = NocturneTheme.Ink, Bounds = new Rectangle(18, 16, 382, 24)
            });
            var close = new NocturneSettingsIconButton {
                Icon = NocturneIcon.Close, AccessibleName = "Закрыть историю",
                Bounds = new Rectangle(418, 10, 32, 32)
            };
            close.Click += delegate { Close(); };
            Controls.Add(close);
            Controls.Add(new Label {
                Text = "Barracuda X Chroma · последние 100 изменений за сеанс",
                Font = NocturneTheme.ActionFont, ForeColor = NocturneTheme.Muted,
                Bounds = new Rectangle(18, 46, 428, 24)
            });
            rows.AccessibleName = Text;
            rows.Font = NocturneTheme.ActionFont;
            rows.ForeColor = NocturneTheme.Ink;
            rows.BackColor = Color.FromArgb(17, 21, 26);
            rows.BorderStyle = BorderStyle.None;
            rows.IntegralHeight = false;
            rows.Bounds = new Rectangle(18, 76, 428, 276);
            Controls.Add(rows);
            history.Changed += RefreshRows;
            RefreshRows();
        }

        protected override void OnSizeChanged(EventArgs e)
        {
            base.OnSizeChanged(e);
            if (Width < 20 || Height < 20) return;
            Region old = Region;
            using (var path = NocturneTheme.Rounded(ClientRectangle, 16)) Region = new Region(path);
            if (old != null) old.Dispose();
        }

        private void RefreshRows()
        {
            int top = rows.TopIndex;
            string[] entries = history.Snapshot();
            rows.BeginUpdate();
            try
            {
                rows.Items.Clear();
                if (entries.Length == 0) rows.Items.Add("Ожидаем первое показание гарнитуры.");
                else rows.Items.AddRange(entries);
                if (top > 0) rows.TopIndex = Math.Min(top + 1, rows.Items.Count - 1);
            }
            finally { rows.EndUpdate(); }
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            if (keyData != Keys.Escape) return base.ProcessCmdKey(ref msg, keyData);
            Close();
            return true;
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) history.Changed -= RefreshRows;
            base.Dispose(disposing);
        }
    }
}
