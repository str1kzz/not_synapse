using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace BarracudaOverlay
{
    internal sealed class NocturneMousePage : NocturneResponsiveScrollPanel
    {
        private static readonly string[] Tabs = { "Сенсор", "Кнопки", "Колесо", "Подсветка", "Питание" };
        private static readonly Font Heading = new Font("Segoe UI Semibold", 22, FontStyle.Regular, GraphicsUnit.Pixel);
        private static readonly Font Title = new Font("Segoe UI Semibold", 17, FontStyle.Regular, GraphicsUnit.Pixel);
        private static readonly Font Body = new Font("Segoe UI", 14, FontStyle.Regular, GraphicsUnit.Pixel);
        private static readonly Font Small = new Font("Segoe UI", 13, FontStyle.Regular, GraphicsUnit.Pixel);
        private readonly Func<int, int> scale;
        private readonly Action changed;
        private readonly List<Action> layout = new List<Action>();
        private readonly System.Windows.Forms.Timer refresh = new System.Windows.Forms.Timer { Interval = 1000 };
        private readonly Panel content = new Panel();
        private readonly BasiliskProfiles data;
        private readonly string loadError;
        private string saved;
        private int tab, key = 9, zone, bottom;
        private Label status;
        private BasiliskPreview preview;
        private BasiliskProfile Profile { get { return data.Current; } }
        internal Action ArrangeContent;
        internal bool HasChanges { get; private set; }

        internal NocturneMousePage(Func<int, int> scale, Action changed)
        {
            this.scale = scale;
            this.changed = changed;
            AutoScroll = true;
            AccessibleName = "Мышь";
            BackColor = content.BackColor = Color.FromArgb(23, 27, 33);
            Controls.Add(content);
            data = BasiliskProfiles.Load(BasiliskProfiles.FileName, out loadError);
            saved = data.Serialize();
            refresh.Tick += delegate { RefreshStatus(); };
            VisibleChanged += delegate
            {
                refresh.Enabled = Visible;
                if (Visible) RefreshStatus();
            };
            Build();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                refresh.Dispose();
            }
            base.Dispose(disposing);
        }

        internal string ApplyDraft()
        {
            if (loadError != null) return loadError;
            string error = data.Save(BasiliskProfiles.FileName);
            if (error == null)
            {
                saved = data.Serialize();
                HasChanges = false;
            }
            return error;
        }

        private void Edit()
        {
            HasChanges = saved != data.Serialize();
            changed();
        }

        internal int Arrange(int width, bool wide)
        {
            content.SetBounds(scale(24), scale(15), Math.Min(width, scale(840)), scale(bottom));
            foreach (Action place in layout) place();
            return content.Bottom;
        }

        // Negative x anchors to the right. Non-positive width fills up to a right inset.
        private T Put<T>(Control parent, T item, int x, int y, int width, int height) where T : Control
        {
            parent.Controls.Add(item);
            layout.Add(delegate
            {
                int left = scale(x) + (x < 0 ? parent.ClientSize.Width : 0);
                int w = width > 0 ? scale(width) : parent.ClientSize.Width - left + scale(width);
                item.SetBounds(left, scale(y), Math.Max(1, w), scale(height));
            });
            return item;
        }

        private Panel Card(int y, int height)
        {
            bottom = y + height;
            return Put(content, new NocturneSettingsCard(), 0, y, 0, height);
        }

        private Label LabelAt(Control parent, string text, int x, int y, int w, int h, Font font, bool muted = false)
        {
            return Put(parent, new NocturneSettingsLabel {
                Text = text, AutoSize = false, AutoEllipsis = true, Font = font,
                ForeColor = muted ? NocturneTheme.Muted : NocturneTheme.Ink,
                TextAlign = ContentAlignment.MiddleLeft, BackColor = Color.Transparent
            }, x, y, w, h);
        }

        private NocturneDialogButton ButtonAt(Control parent, string title, int x, int y, int w, Action click)
        {
            var button = Put(parent, new NocturneDialogButton { Text = title }, x, y, w, 34);
            button.Click += delegate { click(); };
            return button;
        }

        private NocturneSettingsComboBox Combo(Control parent, string name, string[] items, int current,
            int x, int y, int w, Action<int> select)
        {
            var combo = Put(parent, new NocturneSettingsComboBox { AccessibleName = name, Font = Body }, x, y, w, 34);
            combo.Items.AddRange(items);
            combo.SelectedIndex = current;
            combo.SelectedIndexChanged += delegate { select(combo.SelectedIndex); };
            return combo;
        }

        private CheckBox Check(Control parent, string text, bool value, int x, int y, int w, Action<bool> update)
        {
            var box = Put(parent, new NocturneSettingsCheckBox {
                Text = text, Checked = value, AutoSize = false, Font = Body, AccessibleName = text
            }, x, y, w, 30);
            box.CheckedChanged += delegate { update(box.Checked); };
            return box;
        }

        private NocturneSettingsOption[] Row(Control parent, string[] labels, int active,
            int margin, int y, Action<int> select, bool highlightValue = false)
        {
            var buttons = new NocturneSettingsOption[labels.Length];
            for (int i = 0; i < labels.Length; i++)
            {
                int index = i;
                var button = new NocturneSettingsOption {
                    Text = labels[i], Segment = true, Selected = i == active, Font = Small,
                    Underline = labels == Tabs, HighlightValue = highlightValue
                };
                buttons[i] = button;
                parent.Controls.Add(button);
                button.Click += delegate { select(index); };
                layout.Add(delegate
                {
                    int available = parent.Width - 2 * scale(margin);
                    int left = available * index / labels.Length;
                    int right = available * (index + 1) / labels.Length;
                    button.SetBounds(scale(margin) + left, scale(y), right - left - scale(2), scale(36));
                });
            }
            return buttons;
        }

        private void Slider(Control parent, string name, int min, int max, int step, int value, int y, Action<int> change)
        {
            LabelAt(parent, name, 12, y, 48, 32, Small, true);
            var field = Put(parent, new NumericUpDown {
                Minimum = min, Maximum = max, Increment = step, Value = value, AccessibleName = name,
                Font = Body, ForeColor = NocturneTheme.Ink, BackColor = Color.FromArgb(17, 21, 26),
                BorderStyle = BorderStyle.FixedSingle, TextAlign = HorizontalAlignment.Center
            }, -100, y + 3, 86, 28);
            Put(parent, new BasiliskTrack(field), 60, y, -110, 32);
            field.ValueChanged += delegate { change((int)field.Value); Edit(); };
        }

        private void RefreshStatus()
        {
            if (status == null || status.IsDisposed) return;
            BatteryStatus value = BasiliskCharge.Latest;
            status.Text = value == null ? "Нет подключения  ·  —" :
                value.Percent.HasValue ? value.Detail.Split('·')[0].Trim() + "  ·  " + value.Percent + "%" +
                    (value.Charging ? "  ·  Заряжается" : "") : "—  ·  " + value.Detail;
        }

        private void Rebuild(bool resetScroll = false)
        {
            // Let the current click or drop-down finish before disposing its sender.
            if (!IsHandleCreated || IsDisposed) return;
            BeginInvoke(new Action(delegate
            {
                if (IsDisposed || Disposing) return;
                if (resetScroll) AutoScrollPosition = Point.Empty;
                Build();
            }));
        }

        private void Build()
        {
            content.SuspendLayout();
            try
            {
                layout.Clear();
                while (content.Controls.Count != 0) content.Controls[0].Dispose();
                LabelAt(content, "Мышь", 0, 0, 104, 34, Heading);
                LabelAt(content, "Профили на ПК", 105, 2, -180, 34, Small, true);
                ButtonAt(content, "Перенос из Synapse", -177, 0, 177, BeginTransfer).Enabled = loadError == null;
                Panel header = Card(45, 114);
                LabelAt(header, "Razer Basilisk V3 Pro", 14, 8, 217, 25, Title);
                status = LabelAt(header, "", 14, 33, 241, 26, Small, true);
                RefreshStatus();
                Combo(header, "Локальный профиль", BasiliskProfiles.Names.Select(n => "Профиль · " + n).ToArray(),
                    data.Selected, 14, 65, 201, i => { data.Selected = i; Edit(); Rebuild(); });
                preview = Put(header, new BasiliskPreview(Profile), 246, 1, -6, 112);
                Row(content, Tabs, tab, 0, 169, i => { tab = i; Rebuild(true); });
                if (loadError != null)
                {
                    LabelAt(Card(216, 112), loadError, 12, 4, -12, 102, Body);
                }
                else
                {
                    switch (tab)
                    {
                        case 0: Sensor(); break;
                        case 1: Buttons(); break;
                        case 2: Wheel(); break;
                        case 3: Lighting(); break;
                        case 4: Power(); break;
                    }
                }
                LabelAt(content, "Локальный профиль · запись в мышь отключена", 2, bottom + 6, 0, 26, Small, true);
                bottom += 34;
                if (ArrangeContent != null) ArrangeContent();
            }
            finally { content.ResumeLayout(true); }
        }

        private void Sensor()
        {
            var p = Profile;
            int extra = p.Split ? 38 : 0;
            Panel card = Card(216, 182 + extra);
            LabelAt(card, "Чувствительность DPI", 13, 9, -160, 30, Body);
            Check(card, "Раздельно X и Y", p.Split, -159, 9, 151, split =>
            {
                p.Split = split;
                if (!split) p.Y = (int[])p.X.Clone();
                Edit(); Rebuild();
            });
            var stages = Row(card, p.X.Select(v => v.ToString("N0")).ToArray(), p.Stage, 12, 46,
                i => { p.Stage = i; Edit(); Rebuild(); }, true);
            Slider(card, p.Split ? "X" : "DPI", 100, 30000, 50, p.X[p.Stage], 91, v =>
            {
                p.X[p.Stage] = v;
                if (!p.Split) p.Y[p.Stage] = v;
                stages[p.Stage].Text = v.ToString("N0");
                stages[p.Stage].Invalidate();
            });
            if (p.Split) Slider(card, "Y", 100, 30000, 50, p.Y[p.Stage], 129, v => p.Y[p.Stage] = v);
            LabelAt(card, "Ступени DPI", 13, 134 + extra, 150, 34, Body);
            Combo(card, "Число ступеней", new[] { "1 из 5", "2 из 5", "3 из 5", "4 из 5", "5 из 5" },
                p.X.Length - 1, -118, 134 + extra, 104, i => { p.ResizeStages(i + 1); Edit(); Rebuild(); });
            Panel poll = Card(bottom + 12, 90);
            LabelAt(poll, "Частота опроса  ·  " + (1000 / data.Rate) + " мс", 13, 7, -13, 28, Body);
            Row(poll, BasiliskProfiles.Rates.Select(rate => rate + " Гц").ToArray(),
                Array.IndexOf(BasiliskProfiles.Rates, data.Rate), 12, 42,
                i => { data.Rate = BasiliskProfiles.Rates[i]; Edit(); Rebuild(); });
        }

        private void Pick(int index) { key = index; Rebuild(); }

        private void Buttons()
        {
            var p = Profile;
            Panel card = Card(216, 432);
            LabelAt(card, "Назначения кнопок", 13, 10, -127, 32, Body);
            ButtonAt(card, "Сбросить", -121, 9, 108, delegate
            {
                p.Bindings = Enumerable.Range(0, p.Bindings.Length).ToArray();
                Edit(); Rebuild();
            });
            LabelAt(card, (key + 1) + ". " + BasiliskProfile.Buttons[key], 13, 52, -216, 34, Body);
            Combo(card, "Действие кнопки", BasiliskProfile.Actions, p.Bindings[key], -212, 52, 199,
                i => { p.Bindings[key] = i; Edit(); }).Enabled = key != 0;
            Put(card, new BasiliskPreview(p, key, Pick), 10, 104, -219, 300);
            for (int i = 0; i < p.Bindings.Length; i++)
            {
                int index = i;
                var item = Put(card, new NocturneSettingsOption {
                    Text = (i + 1) + ". " + BasiliskProfile.Buttons[i], Selected = key == i,
                    Font = Small, Segment = true
                }, -210, 96 + i * 29, 198, 28);
                item.Click += delegate { Pick(index); };
            }
        }

        private void Wheel()
        {
            var p = Profile;
            Panel card = Card(216, 231);
            LabelAt(card, "Прокрутка HyperScroll", 13, 9, -14, 30, Body);
            Row(card, new[] { "С отсечками", "Свободная" }, p.FreeSpin ? 1 : 0, 12, 46, i =>
            {
                p.FreeSpin = i == 1;
                if (p.FreeSpin) p.Smart = false;
                Edit(); Rebuild();
            });
            Check(card, "Smart-Reel", p.Smart, 12, 96, -12, v => { p.Smart = v; Edit(); }).Enabled = !p.FreeSpin;
            LabelAt(card, p.FreeSpin ? "Доступно в режиме с отсечками." :
                "Быстрая прокрутка включает свободный ход.", 14, 127, -14, 27, Small, true);
            Check(card, "Ускорение прокрутки", p.Acceleration, 12, 163, -12, v => { p.Acceleration = v; Edit(); });
            LabelAt(card, "Быстрый поворот прокручивает больше строк.", 14, 193, -14, 26, Small, true);
            ButtonAt(content, "Назначить наклоны колеса", 0, bottom + 12, 0, delegate { tab = 1; key = 3; Rebuild(true); });
            bottom += 46;
        }

        private void Lighting()
        {
            var p = Profile;
            Panel card = Card(216, 238);
            LabelAt(card, "Статичный цвет", 13, 8, -161, 34, Body);
            ButtonAt(card, "Для всех зон", -154, 8, 140, delegate
            {
                for (int i = 0; i < 3; ++i)
                {
                    p.Colors[i] = p.Colors[zone];
                    p.Brightness[i] = p.Brightness[zone];
                }
                Edit(); Rebuild();
            });
            Row(card, BasiliskProfile.Zones, zone, 12, 51, i => { zone = i; Rebuild(); });
            int[] palette = { 0x9bfa42, 0x41efc3, 0x58b7ff, 0xb188ff, 0xff609c, 0xff7047, 0xffcf59, 0xffffff };
            for (int i = 0; i < palette.Length; i++)
            {
                int rgb = palette[i];
                var swatch = Put(card, new Button { FlatStyle = FlatStyle.Flat, BackColor = Color.FromArgb(
                    rgb | unchecked((int)0xff000000)), AccessibleName = "#" + rgb.ToString("X6"), Cursor = Cursors.Hand },
                    14 + i * 32, 102, 25, 25);
                swatch.FlatAppearance.BorderColor = NocturneTheme.Ink;
                swatch.FlatAppearance.BorderSize = p.Colors[zone] == rgb ? 2 : 0;
                swatch.Click += delegate { p.Colors[zone] = rgb; Edit(); Rebuild(); };
            }
            ButtonAt(card, "#" + p.Colors[zone].ToString("X6"), -118, 97, 104, delegate
            {
                using (var dialog = new ColorDialog { FullOpen = true, Color = Color.FromArgb(
                    p.Colors[zone] | unchecked((int)0xff000000)) })
                {
                    if (dialog.ShowDialog(this) != DialogResult.OK) return;
                    p.Colors[zone] = dialog.Color.ToArgb() & 0xffffff;
                    Edit(); Rebuild();
                }
            });
            LabelAt(card, "Яркость зоны", 13, 146, -13, 30, Body);
            Slider(card, "%", 0, 100, 1, p.Brightness[zone], 184, v => { p.Brightness[zone] = v; preview.Invalidate(); });
        }

        private void Power()
        {
            Panel card = Card(216, 226);
            LabelAt(card, "Сон при бездействии", 13, 9, -13, 30, Body);
            Slider(card, "мин", 1, 15, 1, data.Minutes, 45, v => data.Minutes = v);
            LabelAt(card, "Порог энергосбережения", 13, 91, -13, 30, Body);
            Slider(card, "%", 5, 25, 1, data.Threshold, 128, v => data.Threshold = v);
            LabelAt(card, "Питание и частота опроса общие для всех профилей.", 13, 171, -13, 42, Small, true);
        }

        private void BeginTransfer()
        {
            using (var dialog = new BasiliskImportDialog(data))
            {
                if (dialog.ShowDialog(this) != DialogResult.OK) return;
                Edit();
                Rebuild(true);
            }
        }
    }

    internal sealed class BasiliskImportDialog : Form
    {
        private readonly BasiliskProfiles target;
        private readonly Label info = new NocturneSettingsLabel();
        private readonly NocturneSettingsComboBox banks = new NocturneSettingsComboBox();
        private readonly NocturneDialogButton retry = new NocturneDialogButton();
        private readonly NocturneDialogButton copy = new NocturneDialogButton();
        private readonly CheckBox[] groups = new CheckBox[6];
        private readonly CancellationTokenSource cancellation = new CancellationTokenSource();
        private BasiliskSnapshot source;
        private bool updating;

        internal BasiliskImportDialog(BasiliskProfiles target)
        {
            this.target = target;
            Text = "Перенос из Synapse";
            AutoScaleDimensions = new SizeF(96, 96);
            AutoScaleMode = AutoScaleMode.Dpi;
            StartPosition = FormStartPosition.CenterParent;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = MinimizeBox = ShowInTaskbar = false;
            ClientSize = new Size(466, 513);
            BackColor = Color.FromArgb(23, 27, 33);
            ForeColor = NocturneTheme.Ink;
            Font = NocturneTheme.ActionFont;
            Controls.Add(new NocturneSettingsLabel {
                Bounds = new Rectangle(18, 12, 432, 68), ForeColor = NocturneTheme.Muted,
                Text = "Сохраните профиль в памяти мыши через Synapse и закройте Synapse. Выберите, что перенести в локальный профиль «" +
                    BasiliskProfiles.Names[target.Selected] + "»."
            });
            banks.Bounds = new Rectangle(18, 88, 280, 36);
            banks.AccessibleName = "Память мыши";
            banks.SelectedIndexChanged += delegate
            {
                if (!updating && source != null && banks.SelectedIndex >= 0)
                    ReadSlot(source.Slots[banks.SelectedIndex]);
            };
            Controls.Add(banks);
            retry.Bounds = new Rectangle(310, 88, 138, 36);
            retry.Text = "Прочитать";
            retry.Click += delegate { ReadSlot(0); };
            Controls.Add(retry);
            info.Bounds = new Rectangle(18, 132, 430, 50);
            info.ForeColor = NocturneTheme.Muted;
            Controls.Add(info);
            for (int i = 0; i < groups.Length; ++i)
            {
                var check = new NocturneSettingsCheckBox { Bounds = new Rectangle(18, 184 + 34 * i, 430, 30) };
                check.CheckedChanged += delegate { if (!updating) UpdateCopy(); };
                Controls.Add(check);
                groups[i] = check;
            }
            Controls.Add(new NocturneSettingsLabel {
                Bounds = new Rectangle(18, 397, 430, 54), ForeColor = NocturneTheme.Muted,
                Text = "Неизвестные значения и макросы пропускаются. Частота и питание общие для всех профилей на ПК."
            });
            copy.Text = "В черновик";
            copy.Accent = true;
            copy.Bounds = new Rectangle(301, 460, 147, 36);
            copy.Click += delegate
            {
                if (source == null || updating) return;
                source.Merge(target, groups.Select(c => c.Enabled && c.Checked).ToArray());
                DialogResult = DialogResult.OK;
            };
            Controls.Add(copy);
            var cancel = new NocturneDialogButton { Text = "Отмена", Bounds = new Rectangle(181, 460, 108, 36) };
            cancel.Click += delegate { Close(); };
            Controls.Add(cancel);
            CancelButton = cancel;
            Shown += delegate { ReadSlot(0); };
        }

        private void UpdateCopy()
        {
            copy.Enabled = source != null && groups.Any(c => c.Enabled && c.Checked);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing && !cancellation.IsCancellationRequested)
            {
                cancellation.Cancel();
                if (!updating) cancellation.Dispose();
            }
            base.Dispose(disposing);
        }

        private async void ReadSlot(byte slot)
        {
            if (updating) return;
            updating = true;
            banks.Enabled = retry.Enabled = copy.Enabled = false;
            source = null;
            info.Text = "Чтение памяти Basilisk V3 Pro…";
            info.ForeColor = NocturneTheme.Muted;
            foreach (var group in groups) group.Visible = false;
            var token = cancellation.Token;
            try
            {
                var snapshot = await Task.Run(() => BasiliskCharge.ReadProfile(slot, token), token);
                if (token.IsCancellationRequested || IsDisposed) return;
                source = snapshot;
                banks.SelectedIndex = -1;
                banks.Items.Clear();
                foreach (byte id in source.Slots)
                    banks.Items.Add("Слот " + id + (id == source.Active ? "  ·  активный" : ""));
                banks.SelectedIndex = Array.IndexOf(source.Slots, source.Slot);
                string[] summary = source.Summary();
                for (int i = 0; i < groups.Length; i++)
                {
                    groups[i].Text = summary[i] ?? "";
                    groups[i].Enabled = groups[i].Visible = summary[i] != null;
                    groups[i].Checked = summary[i] != null && i < 4;
                }
                info.Text = source.Link + "  ·  " + (summary.Any(s => s != null)
                    ? "Показаны только распознанные параметры." : "Поддержанные настройки не найдены.");
            }
            catch (OperationCanceledException) { }
            catch (Exception ex)
            {
                if (IsDisposed || token.IsCancellationRequested) return;
                source = null;
                info.Text = ex.Message;
                info.ForeColor = NocturneTheme.Danger;
            }
            finally
            {
                updating = false;
                if (token.IsCancellationRequested) cancellation.Dispose();
                if (!token.IsCancellationRequested && !IsDisposed)
                {
                    banks.Enabled = source != null;
                    retry.Enabled = true;
                    UpdateCopy();
                }
            }
        }
    }
}
