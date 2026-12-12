using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace BarracudaOverlay
{
    internal sealed class NocturneLightingPage : Panel
    {
        private static readonly Color Page = Color.FromArgb(23, 27, 33);
        private static readonly Color Card = Color.FromArgb(28, 33, 39);
        private static readonly Color Inset = Color.FromArgb(17, 21, 26);
        private static readonly Font Heading = new Font("Segoe UI Semibold", 22, GraphicsUnit.Pixel);
        private static readonly Font Title = new Font("Segoe UI Semibold", 15, GraphicsUnit.Pixel);
        private static readonly Font Body = new Font("Segoe UI", 13, GraphicsUnit.Pixel);
        private readonly LightingControl controller;
        private readonly NocturneScrollPanel scroll = new NocturneScrollPanel { Dock = DockStyle.Fill, AutoScroll = true };
        private readonly LightingPreview preview = new LightingPreview();
        private readonly Timer timer = new Timer { Interval = 60 };
        private readonly Stopwatch time = Stopwatch.StartNew();
        private readonly Panel quick = new Panel { BackColor = Color.Transparent };
        private readonly Panel profiles = new Panel { BackColor = Color.Transparent };
        private readonly Panel parameters = new Panel { BackColor = Color.Transparent };
        private readonly NocturneSettingsComboBox profile, layers, layerEffect, owner, idle;
        private readonly NocturneMuteSwitch power, screenOff;
        private readonly NocturneAudioSlider brightness;
        private readonly Label deviceStatus;
        private readonly Label deviceName;
        private readonly NocturneDialogButton quickMode, profileMode, pause;
        private readonly NocturneDialogButton openIntegration;
        private readonly NocturneDialogButton deleteProfile, deleteLayer, layerUp, layerDown;
        private readonly NocturneSettingsCard effectCard, automatic, integration;
        private readonly NocturneDialogButton[] effects = new NocturneDialogButton[8], zones = new NocturneDialogButton[6];
        private readonly TextBox profileName;
        private LightingSettings draft;
        private LightingLayer[] previewLayers;
        private int layerIndex, selectedProfile;
        private bool updating, dirty;
        private double? pausedAt;

        internal event Action Changed;
        internal bool HasChanges { get { return dirty; } }

        internal NocturneLightingPage(LightingControl controller)
        {
            this.controller = controller;
            BackColor = scroll.BackColor = Page;
            TabStop = false;
            scroll.AutoScrollMinSize = new Size(0, 796);
            Controls.Add(scroll);
            LabelAt(scroll, "Подсветка", new Rectangle(24, 15, 190, 33), Heading);
            deviceName = LabelAt(scroll, "Barracuda X Chroma", new Rectangle(220, 17, 248, 28), Body, true);
            deviceName.TextAlign = ContentAlignment.MiddleRight;
            deviceStatus = LabelAt(scroll, "", new Rectangle(24, 48, 454, 42), Body, true);

            var display = AddCard(24, 97, 254, 161, true);
            LabelAt(display, "Предпросмотр", new Rectangle(12, 8, 155, 22), Body, true);
            pause = ButtonAt(display, "Ⅱ", new Rectangle(213, 7, 29, 25), TogglePreview);
            pause.AccessibleName = "Пауза предпросмотра";
            preview.Bounds = new Rectangle(12, 35, 229, 99);
            display.Controls.Add(preview);
            LabelAt(display, "6 зон · обе чашки", new Rectangle(12, 135, 220, 19), Body, true);

            var level = AddCard(287, 97, 181, 161);
            power = SwitchAt(level, "Подсветка колец", new Rectangle(12, 15, 157, 30), value => draft.Enabled = value);
            brightness = new NocturneAudioSlider("Яркость", 100, NocturneTheme.Accent) {
                Bounds = new Rectangle(12, 61, 157, 55), BackColor = Card
            };
            brightness.UserChanged += value =>
            {
                draft.Brightness = Math.Max(1, value);
                if (value == 0) draft.Enabled = false;
                power.Checked = draft.Enabled;
                Edit(false);
            };
            level.Controls.Add(brightness);
            ButtonAt(level, "Сбросить", new Rectangle(12, 121, 157, 28), ResetDraft);

            effectCard = AddCard(24, 270, 444, 273);
            LabelAt(effectCard, "Эффекты", new Rectangle(12, 9, 100, 25), Title);
            quickMode = ButtonAt(effectCard, "Быстрые эффекты", new Rectangle(180, 7, 127, 28), () => SelectMode(false));
            profileMode = ButtonAt(effectCard, "Профили Chroma", new Rectangle(310, 7, 122, 28), () => SelectMode(true));
            quick.Bounds = new Rectangle(10, 43, 424, 72);
            profiles.Bounds = new Rectangle(10, 43, 424, 112);
            effectCard.Controls.Add(quick);
            effectCard.Controls.Add(profiles);
            for (int i = 0; i < effects.Length; i++)
            {
                int effect = i;
                effects[i] = ButtonAt(quick, LightingPatterns.Names[i],
                    new Rectangle(i % 4 * 106, i / 4 * 35, 102, 31), () =>
                    {
                        draft.Quick.Effect = (LightingEffect)effect;
                        Edit(true);
                    });
            }

            profile = ComboAt(profiles, "Сохранённые профили", new Rectangle(0, 1, 142, 25));
            profile.SelectedIndexChanged += delegate
            {
                if (updating || profile.SelectedIndex < 0) return;
                selectedProfile = draft.Profile = profile.SelectedIndex;
                layerIndex = 0;
                Edit(true);
            };
            profileName = new TextBox {
                Bounds = new Rectangle(148, 1, 142, 25), BackColor = Inset, ForeColor = NocturneTheme.Ink,
                Font = Body, MaxLength = 24, AccessibleName = "Название профиля"
            };
            profileName.TextChanged += delegate
            {
                if (updating || draft.Profile < 0) return;
                CurrentProfile.Name = profileName.Text;
                Edit(false);
            };
            profileName.Leave += delegate { if (draft.Profile >= 0) RefreshEditors(); };
            profiles.Controls.Add(profileName);
            ButtonAt(profiles, "+ Профиль", new Rectangle(296, 0, 76, 26), AddProfile);
            deleteProfile = ButtonAt(profiles, "×", new Rectangle(376, 0, 43, 26), RemoveProfile);
            deleteProfile.AccessibleName = "Удалить профиль";
            layers = ComboAt(profiles, "Слои профиля", new Rectangle(0, 34, 142, 25));
            layers.SelectedIndexChanged += delegate
            {
                if (updating || layers.SelectedIndex < 0) return;
                layerIndex = layers.SelectedIndex;
                RefreshEditors();
            };
            layerEffect = ComboAt(profiles, "Эффект слоя", new Rectangle(148, 34, 142, 25));
            layerEffect.Items.AddRange(LightingPatterns.Names);
            layerEffect.SelectedIndexChanged += delegate
            {
                if (updating || layerEffect.SelectedIndex < 0) return;
                ActiveLayer.Effect = (LightingEffect)layerEffect.SelectedIndex;
                Edit(true);
            };
            ButtonAt(profiles, "+ Слой", new Rectangle(296, 33, 76, 26), AddLayer);
            deleteLayer = ButtonAt(profiles, "×", new Rectangle(376, 33, 43, 26), RemoveLayer);
            deleteLayer.AccessibleName = "Удалить слой";
            for (int i = 0; i < zones.Length; i++)
            {
                int zone = i;
                zones[i] = ButtonAt(profiles, (i + 1).ToString(), new Rectangle(i * 35, 70, 31, 26), () =>
                {
                    ActiveLayer.Zones ^= 1 << zone;
                    Edit(true);
                });
                zones[i].AccessibleName = "Зона " + (i + 1);
            }
            layerUp = ButtonAt(profiles, "↑", new Rectangle(280, 70, 50, 26), () => MoveLayer(-1));
            layerDown = ButtonAt(profiles, "↓", new Rectangle(338, 70, 50, 26), () => MoveLayer(1));
            layerUp.AccessibleName = "Поднять слой";
            layerDown.AccessibleName = "Опустить слой";
            effectCard.Controls.Add(parameters);

            automatic = AddCard(24, 555, 444, 82);
            LabelAt(automatic, "Автоотключение колец", new Rectangle(12, 7, 258, 24), Title);
            screenOff = SwitchAt(automatic, "При выключении экрана", new Rectangle(12, 36, 216, 32),
                value => draft.ScreenOff = value);
            idle = ComboAt(automatic, "Отключение при бездействии", new Rectangle(244, 36, 186, 28));
            idle.Items.Add("Бездействие · выкл.");
            for (int i = 1; i <= 60; i++) idle.Items.Add("Бездействие · " + i + " мин");
            idle.SelectedIndexChanged += delegate
            {
                if (updating || idle.SelectedIndex < 0) return;
                draft.IdleMinutes = idle.SelectedIndex;
                Edit(false);
            };

            integration = AddCard(24, 659, 444, 103);
            LabelAt(integration, "Управление и синхронизация", new Rectangle(12, 7, 405, 24), Title);
            owner = ComboAt(integration, "Контроллер подсветки", new Rectangle(12, 37, 220, 26));
            owner.Items.AddRange(new[] { "Оверлей", "Windows Dynamic Lighting", "Razer Chroma" });
            owner.SelectedIndexChanged += delegate
            {
                if (updating || owner.SelectedIndex < 0) return;
                draft.Owner = (LightingOwner)owner.SelectedIndex;
                Edit(false);
            };
            openIntegration = ButtonAt(integration, "Открыть Chroma", new Rectangle(240, 36, 190, 29), OpenChroma);
            LabelAt(integration, "Синхронизация игр и устройств настраивается в Razer Chroma.",
                new Rectangle(12, 70, 418, 25), Body, true);

            draft = controller.Current == null ? new LightingSettings() : controller.Current.Copy();
            if (controller.Current == null && controller.Brightness >= 0)
            {
                draft.Enabled = controller.Brightness > 0;
                if (draft.Enabled) draft.Brightness = controller.Brightness;
            }
            selectedProfile = Math.Max(0, draft.Profile);
            RefreshEditors();
            timer.Tick += delegate { PaintPreview(); };
            VisibleChanged += delegate
            {
                if (Visible) { PaintPreview(); timer.Start(); }
                else timer.Stop();
            };
        }

        private LightingProfile CurrentProfile { get { return draft.Profiles[draft.Profile]; } }
        private LightingLayer ActiveLayer { get { return draft.Profile < 0 ? draft.Quick : CurrentProfile.Layers[layerIndex]; } }

        internal string ApplyDraft()
        {
            if (!dirty) return null;
            try
            {
                controller.Save(draft);
                draft = controller.Current.Copy();
                dirty = false;
                RefreshEditors();
                return null;
            }
            catch (IOException) { return "Не удалось сохранить подсветку."; }
            catch (UnauthorizedAccessException) { return "Нет доступа к настройкам подсветки."; }
        }

        private void Edit(bool rebuild)
        {
            dirty = true;
            if (rebuild) RefreshEditors();
            else
            {
                SetDeviceControls();
                previewLayers = draft.ActiveLayers;
            }
            PaintPreview();
            if (Changed != null) Changed();
        }

        private void ResetDraft()
        {
            draft = new LightingSettings();
            selectedProfile = layerIndex = 0;
            Edit(true);
        }

        private void SelectMode(bool enableProfiles)
        {
            if (enableProfiles == (draft.Profile >= 0)) return;
            if (enableProfiles)
            {
                if (draft.Profiles.Length == 0) { AddProfile(); return; }
                draft.Profile = Math.Min(selectedProfile, draft.Profiles.Length - 1);
            }
            else draft.Profile = -1;
            layerIndex = 0;
            Edit(true);
        }

        private void AddProfile()
        {
            if (draft.Profiles.Length >= 24) return;
            draft.Profiles = draft.Profiles.Concat(new[] { new LightingProfile() }).ToArray();
            draft.Profile = selectedProfile = draft.Profiles.Length - 1;
            layerIndex = 0;
            Edit(true);
            profileName.Focus();
            profileName.SelectAll();
        }

        private void RemoveProfile()
        {
            if (draft.Profile < 0) return;
            int removed = draft.Profile;
            draft.Profiles = draft.Profiles.Where((item, index) => index != removed).ToArray();
            selectedProfile = Math.Max(0, removed - 1);
            draft.Profile = draft.Profiles.Length == 0 ? -1 : selectedProfile;
            layerIndex = 0;
            Edit(true);
        }

        private void AddLayer()
        {
            if (CurrentProfile.Layers.Length >= 24) return;
            CurrentProfile.Layers = new[] { new LightingLayer { Effect = LightingEffect.Wave } }
                .Concat(CurrentProfile.Layers).ToArray();
            layerIndex = 0;
            Edit(true);
        }

        private void RemoveLayer()
        {
            if (CurrentProfile.Layers.Length <= 1) return;
            CurrentProfile.Layers = CurrentProfile.Layers.Where((layer, index) => index != layerIndex).ToArray();
            layerIndex = Math.Max(0, layerIndex - 1);
            Edit(true);
        }

        private void MoveLayer(int delta)
        {
            int target = layerIndex + delta;
            if (target < 0 || target >= CurrentProfile.Layers.Length) return;
            LightingLayer other = CurrentProfile.Layers[target];
            CurrentProfile.Layers[target] = ActiveLayer;
            CurrentProfile.Layers[layerIndex] = other;
            layerIndex = target;
            Edit(true);
        }

        private void RefreshEditors()
        {
            updating = true;
            try
            {
                bool advanced = draft.Profile >= 0;
                quick.Visible = !advanced;
                profiles.Visible = advanced;
                Pressed(quickMode, !advanced);
                Pressed(profileMode, advanced);
                for (int i = 0; i < effects.Length; i++)
                    Pressed(effects[i], i == (int)draft.Quick.Effect);
                if (advanced)
                {
                    Fill(profile, draft.Profiles.Select(item => String.IsNullOrWhiteSpace(item.Name) ? "Мой профиль" : item.Name), draft.Profile);
                    profileName.Text = CurrentProfile.Name;
                    Fill(layers, CurrentProfile.Layers.Select((item, index) =>
                        (index + 1) + ". " + LightingPatterns.Names[(int)item.Effect]), layerIndex);
                    layerEffect.SelectedIndex = (int)ActiveLayer.Effect;
                    for (int i = 0; i < zones.Length; i++) Pressed(zones[i], (ActiveLayer.Zones & (1 << i)) != 0);
                    deleteProfile.Enabled = true;
                    deleteLayer.Enabled = CurrentProfile.Layers.Length > 1;
                    layerUp.Enabled = layerIndex > 0;
                    layerDown.Enabled = layerIndex < CurrentProfile.Layers.Length - 1;
                }
                owner.SelectedIndex = (int)draft.Owner;
                idle.SelectedIndex = draft.IdleMinutes;
                power.Checked = draft.Enabled;
                brightness.SetReading(draft.Enabled ? draft.Brightness : 0);
                screenOff.Checked = draft.ScreenOff;
                previewLayers = draft.ActiveLayers;
                SetDeviceControls();
                RebuildParameters(advanced);
            }
            finally { updating = false; }
        }

        private void SetDeviceControls()
        {
            bool local = draft.Owner == LightingOwner.Overlay;
            power.Enabled = brightness.Enabled = screenOff.Enabled = idle.Enabled = local;
            openIntegration.Text = draft.Owner == LightingOwner.Windows ? "Параметры Windows" : "Открыть Chroma";
            if (local) brightness.SetReading(draft.Enabled ? draft.Brightness : 0);
        }

        private void RebuildParameters(bool advanced)
        {
            foreach (Control old in parameters.Controls.Cast<Control>().ToArray()) old.Dispose();
            parameters.Bounds = new Rectangle(12, advanced ? 156 : 122, 419, advanced ? 104 : 143);
            LightingLayer active = ActiveLayer;
            int row = 0;
            if (active.Effect == LightingEffect.Static || active.Effect == LightingEffect.Wave)
                AddColor(active, false, row++);
            if (active.Effect == LightingEffect.Breathing || active.Effect == LightingEffect.Starlight)
            {
                AddChoice("Цвета", new[] { "Случайные", "Один цвет", "Два цвета" }, active.Colors, row++,
                    value => { active.Colors = value; Edit(true); });
                if (active.Colors > 0)
                {
                    AddColor(active, false, row);
                    if (active.Colors > 1) AddColor(active, true, row);
                    row++;
                }
                if (active.Effect == LightingEffect.Starlight)
                    AddChoice("Длительность", new[] { "Короткая", "Средняя", "Длинная" }, active.Duration - 1, row++,
                        value => { active.Duration = value + 1; Edit(false); });
            }
            if (active.Effect == LightingEffect.Wheel || active.Effect == LightingEffect.Wave)
                AddChoice("Направление", new[] { "По часовой", "Против часовой" }, active.Reverse ? 1 : 0, row++,
                    value => { active.Reverse = value == 1; Edit(false); });
            if (active.Effect == LightingEffect.Ambient)
                AddChoice("Область экрана", LightingPatterns.Regions, active.Region, row++,
                    value => { active.Region = value; Edit(false); });
            if (active.Effect == LightingEffect.Audio)
            {
                var boost = new NocturneAudioSlider("Усиление цвета", 100, NocturneTheme.Accent)
                    { Bounds = new Rectangle(5, 1, 310, 45), BackColor = Card };
                boost.SetReading(active.Boost);
                boost.UserChanged += value => { active.Boost = value; Edit(false); };
                parameters.Controls.Add(boost);
                row = 2;
            }
            if (row == 0)
                LabelAt(parameters, active.Effect == LightingEffect.Fire ? "Мерцание тёплых цветов." : "Плавная смена цветов.",
                    new Rectangle(5, 0, 405, 28), Body, true);
            parameters.Height = Math.Max(row, 1) * 32;
            effectCard.Height = parameters.Bottom + 9;
            automatic.Top = effectCard.Bottom + 12;
            integration.Top = automatic.Bottom + 12;
            scroll.AutoScrollMinSize = new Size(0, 270 + effectCard.Height + automatic.Height + integration.Height + 46);
        }

        private void AddChoice(string title, string[] values, int index, int row, Action<int> setter)
        {
            LabelAt(parameters, title, new Rectangle(5, row * 32, 132, 28), Body);
            var combo = ComboAt(parameters, title, new Rectangle(140, row * 32, 268, 27));
            Fill(combo, values, index);
            combo.SelectedIndexChanged += delegate { if (!updating && combo.SelectedIndex >= 0) setter(combo.SelectedIndex); };
        }

        private void AddColor(LightingLayer active, bool second, int row)
        {
            int y = row * 32, x = second ? 213 : 5;
            string label = second ? "Цвет 2" : "Цвет";
            int value = second ? active.Second : active.Color;
            var button = ButtonAt(parameters, label + "  #" + value.ToString("X6"), new Rectangle(x + 24, y, 169, 27), () =>
            {
                using (var picker = new ColorDialog { Color = Color.FromArgb(unchecked((int)0xFF000000) | value), FullOpen = true })
                {
                    if (picker.ShowDialog(this) != DialogResult.OK) return;
                    if (second) active.Second = picker.Color.ToArgb() & 0xFFFFFF;
                    else active.Color = picker.Color.ToArgb() & 0xFFFFFF;
                    Edit(true);
                }
            });
            button.AccessibleName = label;
            var mark = new Panel { Bounds = new Rectangle(x, y + 5, 18, 17), BackColor = Color.FromArgb(unchecked((int)0xFF000000) | value) };
            parameters.Controls.Add(mark);
        }

        private void TogglePreview()
        {
            pausedAt = pausedAt.HasValue ? (double?)null : time.Elapsed.TotalSeconds;
            pause.Text = pausedAt.HasValue ? "▶" : "Ⅱ";
            pause.AccessibleName = pausedAt.HasValue ? "Продолжить предпросмотр" : "Пауза предпросмотра";
        }

        private void PaintPreview()
        {
            string message = controller.Status;
            if (deviceStatus.Text != message) deviceStatus.Text = message;
            deviceName.ForeColor = controller.Brightness >= 0 ? NocturneTheme.Accent : NocturneTheme.Muted;
            preview.ShowFrame(previewLayers, draft.Enabled ? draft.Brightness : 0,
                pausedAt ?? time.Elapsed.TotalSeconds);
        }

        private void OpenChroma()
        {
            try
            {
                if (owner.SelectedIndex == (int)LightingOwner.Windows)
                {
                    Process.Start("ms-settings:personalization-lighting");
                    return;
                }
                string menu = Environment.GetFolderPath(Environment.SpecialFolder.CommonStartMenu);
                string link = Path.Combine(menu, "Programs", "Razer", "Razer Chroma.lnk");
                if (!File.Exists(link)) link = Path.Combine(menu, "Programs", "Razer", "Razer Synapse.lnk");
                if (File.Exists(link)) Process.Start(link);
                else MessageBox.Show(this, "Установленное приложение Razer Chroma не найдено.", "Razer Chroma");
            }
            catch (System.ComponentModel.Win32Exception error) { MessageBox.Show(this, error.Message, "Подсветка Razer"); }
        }

        private NocturneSettingsCard AddCard(int x, int y, int width, int height, bool dark = false)
        {
            var card = new NocturneSettingsCard { Bounds = new Rectangle(x, y, width, height), Dark = dark };
            scroll.Controls.Add(card);
            return card;
        }

        private static Label LabelAt(Control parent, string text, Rectangle bounds, Font font, bool muted = false)
        {
            var label = new NocturneSettingsLabel {
                Bounds = bounds, Text = text, Font = font, ForeColor = muted ? NocturneTheme.Muted : NocturneTheme.Ink,
                BackColor = Color.Transparent, TextAlign = ContentAlignment.MiddleLeft, UseMnemonic = false, AutoEllipsis = true
            };
            parent.Controls.Add(label);
            return label;
        }

        private static NocturneDialogButton ButtonAt(Control parent, string text, Rectangle bounds, Action click)
        {
            var button = new NocturneDialogButton { Text = text, Bounds = bounds, Font = Body };
            button.Click += delegate { click(); };
            parent.Controls.Add(button);
            return button;
        }

        private NocturneMuteSwitch SwitchAt(Control parent, string text, Rectangle bounds, Action<bool> update)
        {
            var control = new NocturneMuteSwitch {
                Text = text, Bounds = bounds, BackColor = Card, AutoCheck = true, Font = Body, AccentWhenOn = true
            };
            control.CheckedChanged += delegate
            {
                if (updating) return;
                update(control.Checked);
                Edit(false);
            };
            parent.Controls.Add(control);
            return control;
        }

        private static NocturneSettingsComboBox ComboAt(Control parent, string name, Rectangle bounds)
        {
            var combo = new NocturneSettingsComboBox {
                Bounds = bounds, AccessibleName = name, DropDownStyle = ComboBoxStyle.DropDownList,
                Font = Body, BackColor = Inset, ForeColor = NocturneTheme.Ink
            };
            parent.Controls.Add(combo);
            return combo;
        }

        private static void Fill(ComboBox combo, System.Collections.Generic.IEnumerable<string> items, int selection)
        {
            combo.Items.Clear();
            combo.Items.AddRange(items.Cast<object>().ToArray());
            combo.SelectedIndex = selection;
        }

        private static void Pressed(NocturneDialogButton button, bool selected)
        {
            button.Accent = button.SoftAccent = selected;
            button.Invalidate();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) timer.Dispose();
            base.Dispose(disposing);
        }
    }

    internal sealed class LightingPreview : Control
    {
        private readonly int[] colors = new int[6];
        private readonly int[] demoScreen = { 0x86A2FF, 0xAE94FF, 0xE879AD, 0x6C98F1, 0x9C78FA, 0xF08686, 0x62DBC0, 0x6DB9F5, 0xFFAB76 };
        private readonly Func<int, int> demoColor;
        private int brightness;

        internal LightingPreview()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                ControlStyles.SupportsTransparentBackColor | ControlStyles.OptimizedDoubleBuffer, true);
            BackColor = Color.Transparent;
            AccessibleName = "Предпросмотр шести зон на обеих чашках";
            AccessibleRole = AccessibleRole.Graphic;
            demoColor = index => demoScreen[index];
        }

        internal void ShowFrame(LightingLayer[] layers, int level, double time)
        {
            brightness = level;
            float peak = (float)(.1 + .85 * Math.Abs(Math.Sin(time * 2.8)));
            LightingPatterns.Render(layers, time, peak, demoColor, colors);
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            DrawCup(e.Graphics, Width * .31f, Height / 2f, -14, false);
            DrawCup(e.Graphics, Width * .69f, Height / 2f, 14, true);
        }

        private void DrawCup(Graphics graphics, float x, float y, int rotation, bool mirror)
        {
            GraphicsState state = graphics.Save();
            graphics.TranslateTransform(x, y);
            graphics.RotateTransform(rotation);
            if (mirror) graphics.ScaleTransform(-1, 1);
            var cup = new RectangleF(-33, -47, 66, 94);
            using (var surface = new LinearGradientBrush(cup, Color.FromArgb(51, 58, 72), Color.FromArgb(20, 25, 34), 135))
                graphics.FillEllipse(surface, cup);
            using (var edge = new Pen(Color.FromArgb(65, 76, 94)))
                graphics.DrawEllipse(edge, cup);
            var ring = new RectangleF(-25, -39, 50, 78);
            for (int zone = 0; zone < colors.Length; zone++)
            {
                int rgb = LightingPatterns.Scale(colors[zone], brightness / 100.0);
                var color = Color.FromArgb(20 + (rgb >> 16) * 235 / 255,
                    24 + ((rgb >> 8) & 255) * 231 / 255, 31 + (rgb & 255) * 224 / 255);
                using (var halo = new Pen(Color.FromArgb(55, color), 7))
                    graphics.DrawArc(halo, ring, zone * 60 - 90, 58);
                using (var line = new Pen(color, 2.7f))
                    graphics.DrawArc(line, ring, zone * 60 - 90, 58);
            }
            using (var center = new Pen(Color.FromArgb(52, 62, 78)))
                graphics.DrawEllipse(center, -13, -17, 26, 34);
            graphics.Restore(state);
        }
    }
}
