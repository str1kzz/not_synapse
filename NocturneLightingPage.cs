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
        private const int FieldHeight = 40;
        private const int ParameterRowHeight = 48;
        private readonly LightingControl controller;
        private readonly NocturneScrollPanel scroll = new NocturneScrollPanel { Dock = DockStyle.Fill, AutoScroll = true };
        private readonly LightingPreview preview = new LightingPreview();
        private readonly Timer timer = new Timer { Interval = 60 };
        private readonly Stopwatch time = Stopwatch.StartNew();
        private readonly Panel quick = new Panel { BackColor = Card };
        private readonly Panel profiles = new Panel { BackColor = Card };
        private readonly Panel parameters = new Panel { BackColor = Card };
        private readonly Panel layerList = new Panel { BackColor = Card };
        private readonly NocturneSettingsCard layerEditor = new NocturneSettingsCard { Dark = true, BackColor = Card };
        private readonly NocturneSettingsComboBox profile, layerEffect, owner, idle;
        private readonly NocturneMuteSwitch power, screenOff;
        private readonly NocturneAudioSlider brightness;
        private readonly Label deviceStatus;
        private readonly Label deviceName;
        private readonly NocturneDialogButton quickMode, profileMode, pause;
        private readonly NocturneDialogButton openIntegration, reset, createProfile, addLayer;
        private readonly NocturneDialogButton deleteProfile, deleteLayer, layerUp, layerDown, allZones;
        private readonly Label layerPosition, layerEditorTitle, zoneSummary, profileHint;
        private readonly NocturneSettingsCard display, level, modeTrack, profileNameEditor;
        private readonly NocturneSettingsCard effectCard, automatic, integration;
        private readonly NocturneDialogButton[] effects = new NocturneDialogButton[8], zones = new NocturneDialogButton[6];
        private readonly TextBox profileName;
        private LightingSettings draft;
        private LightingLayer[] previewLayers;
        private int layerIndex;
        private bool updating, dirty, arranging;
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

            display = AddCard(24, 97, 254, 161, true);
            LabelAt(display, "Предпросмотр", new Rectangle(12, 8, 155, 22), Body, true);
            pause = ButtonAt(display, "Ⅱ", new Rectangle(213, 7, 29, 25), TogglePreview);
            pause.AccessibleName = "Пауза предпросмотра";
            preview.Bounds = new Rectangle(12, 35, 229, 99);
            display.Controls.Add(preview);
            LabelAt(display, "6 зон · обе чашки", new Rectangle(12, 135, 220, 19), Body, true);

            level = AddCard(287, 97, 181, 161);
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
            reset = ButtonAt(level, "Сбросить", new Rectangle(12, 121, 157, 28), ResetDraft);

            effectCard = AddCard(24, 270, 444, 324);
            LabelAt(effectCard, "Эффекты", new Rectangle(12, 9, 100, 25), Title);
            LabelAt(effectCard, "Режим подсветки", new Rectangle(12, 35, 420, 22), Body, true);
            modeTrack = new NocturneSettingsCard {
                Bounds = new Rectangle(12, 60, 420, 48), Dark = true, Radius = 10, BackColor = Card,
                AccessibleName = "Режим подсветки", AccessibleRole = AccessibleRole.PageTabList
            };
            effectCard.Controls.Add(modeTrack);
            quickMode = ButtonAt(modeTrack, "Быстрые эффекты", new Rectangle(4, 4, 204, 40), () => SelectMode(false));
            profileMode = ButtonAt(modeTrack, "Профили Chroma", new Rectangle(212, 4, 204, 40), () => SelectMode(true));
            foreach (var mode in new[] { quickMode, profileMode })
            {
                mode.Quiet = true;
                mode.AccessibleRole = AccessibleRole.PageTab;
                mode.PreviewKeyDown += (_, e) => { if (e.KeyCode == Keys.Left || e.KeyCode == Keys.Right) e.IsInputKey = true; };
                mode.KeyDown += (_, e) =>
                {
                    if (e.KeyCode != Keys.Left && e.KeyCode != Keys.Right) return;
                    var other = mode == quickMode ? profileMode : quickMode;
                    other.PerformClick();
                    other.Focus();
                    e.Handled = true;
                };
            }
            quick.Bounds = new Rectangle(12, 120, 420, 94);
            profiles.Bounds = new Rectangle(12, 120, 420, 180);
            effectCard.Controls.Add(quick);
            effectCard.Controls.Add(profiles);
            LabelAt(quick, "Эффект", new Rectangle(0, 0, 420, 23), Body);
            for (int i = 0; i < effects.Length; i++)
            {
                int effect = i;
                effects[i] = ButtonAt(quick, LightingPatterns.Names[i],
                    new Rectangle(i % 4 * 106, 27 + i / 4 * 35, 102, 31), () =>
                    {
                        draft.Quick.Effect = (LightingEffect)effect;
                        Edit(true);
                    });
            }

            LabelAt(profiles, "Профиль", new Rectangle(0, 0, 100, 24), Title);
            profileHint = LabelAt(profiles, "Выберите сохранённый или создайте новый", new Rectangle(100, 2, 314, 22), Body, true);
            profileHint.TextAlign = ContentAlignment.MiddleRight;
            profile = ComboAt(profiles, "Сохранённые профили", new Rectangle(0, 28, 270, FieldHeight));
            profile.SelectedIndexChanged += delegate
            {
                if (updating || profile.SelectedIndex < 0) return;
                draft.LastProfile = draft.Profile = profile.SelectedIndex;
                layerIndex = 0;
                Edit(true);
            };
            LabelAt(profiles, "Название", new Rectangle(0, 78, 80, FieldHeight), Body);
            profileNameEditor = new NocturneSettingsCard {
                Bounds = new Rectangle(90, 78, 330, FieldHeight), Dark = true, Radius = 8, BackColor = Card
            };
            profileName = new TextBox {
                Bounds = new Rectangle(10, 11, 310, 18), BorderStyle = BorderStyle.None,
                BackColor = Inset, ForeColor = NocturneTheme.Ink,
                Font = Body, MaxLength = 24, AccessibleName = "Название профиля"
            };
            profileName.TextChanged += delegate
            {
                if (updating || draft.Profile < 0) return;
                CurrentProfile.Name = profileName.Text;
                Edit(false);
            };
            profileName.Leave += delegate { if (draft.Profile >= 0) RefreshEditors(); };
            profileNameEditor.Controls.Add(profileName);
            profiles.Controls.Add(profileNameEditor);
            createProfile = ButtonAt(profiles, "+ Создать", new Rectangle(278, 31, 100, 34), AddProfile);
            deleteProfile = ButtonAt(profiles, "×", new Rectangle(386, 31, 34, 34), RemoveProfile);
            deleteProfile.AccessibleName = "Удалить текущий профиль";
            LabelAt(profiles, "Слои профиля", new Rectangle(0, 132, 170, 24), Title);
            LabelAt(profiles, "Нажмите на слой, чтобы настроить его", new Rectangle(0, 156, 270, 20), Body, true);
            addLayer = ButtonAt(profiles, "+ Добавить слой", new Rectangle(278, 133, 142, 32), AddLayer);
            layerList.Bounds = new Rectangle(0, 183, 420, 0);
            profiles.Controls.Add(layerList);

            layerEditor.Bounds = new Rectangle(0, 183, 420, 200);
            profiles.Controls.Add(layerEditor);
            layerPosition = LabelAt(layerEditor, "Верхний слой", new Rectangle(12, 6, 180, 17), Body, true);
            layerEditorTitle = LabelAt(layerEditor, "1. Дыхание", new Rectangle(12, 24, 250, 25), Title);
            layerUp = ButtonAt(layerEditor, "↑", new Rectangle(302, 12, 30, 27), () => MoveLayer(-1));
            layerDown = ButtonAt(layerEditor, "↓", new Rectangle(340, 12, 30, 27), () => MoveLayer(1));
            deleteLayer = ButtonAt(layerEditor, "×", new Rectangle(378, 12, 34, 27), RemoveLayer);
            layerUp.AccessibleName = "Поднять слой";
            layerDown.AccessibleName = "Опустить слой";
            deleteLayer.AccessibleName = "Удалить слой";
            LabelAt(layerEditor, "Эффект слоя", new Rectangle(12, 55, 100, FieldHeight), Body);
            layerEffect = ComboAt(layerEditor, "Эффект слоя", new Rectangle(112, 55, 296, FieldHeight));
            layerEffect.Items.AddRange(LightingPatterns.Names);
            layerEffect.SelectedIndexChanged += delegate
            {
                if (updating || layerEffect.SelectedIndex < 0) return;
                ActiveLayer.Effect = (LightingEffect)layerEffect.SelectedIndex;
                Edit(true);
            };
            LabelAt(layerEditor, "Зоны на кольце · обе чашки", new Rectangle(12, 105, 280, 22), Body);
            allZones = ButtonAt(layerEditor, "Выбрать все", new Rectangle(296, 103, 112, 27), ToggleAllZones);
            for (int i = 0; i < zones.Length; i++)
            {
                int zone = i;
                zones[i] = ButtonAt(layerEditor, (i + 1).ToString(), new Rectangle(12 + i * 67, 137, 61, 27), () =>
                {
                    ActiveLayer.Zones ^= 1 << zone;
                    Edit(true);
                });
                zones[i].AccessibleName = "Зона " + (i + 1);
            }
            zoneSummary = LabelAt(layerEditor, "Выбрано 6 из 6 зон", new Rectangle(12, 168, 260, 20), Body, true);
            effectCard.Controls.Add(parameters);

            automatic = AddCard(24, 606, 444, 90);
            LabelAt(automatic, "Автоотключение колец", new Rectangle(12, 7, 258, 24), Title);
            screenOff = SwitchAt(automatic, "При выключении экрана", new Rectangle(12, 40, 216, 32),
                value => draft.ScreenOff = value);
            idle = ComboAt(automatic, "Отключение при бездействии", new Rectangle(244, 36, 188, FieldHeight));
            idle.Items.Add("Бездействие · выкл.");
            for (int i = 1; i <= 60; i++) idle.Items.Add("Бездействие · " + i + " мин");
            idle.SelectedIndexChanged += delegate
            {
                if (updating || idle.SelectedIndex < 0) return;
                draft.IdleMinutes = idle.SelectedIndex;
                Edit(false);
            };

            integration = AddCard(24, 708, 444, 124);
            LabelAt(integration, "Управление и синхронизация", new Rectangle(12, 7, 405, 24), Title);
            owner = ComboAt(integration, "Контроллер подсветки", new Rectangle(12, 37, 220, FieldHeight));
            owner.Items.AddRange(new[] { "Оверлей", "Windows Dynamic Lighting", "Razer Chroma" });
            owner.SelectedIndexChanged += delegate
            {
                if (updating || owner.SelectedIndex < 0) return;
                draft.Owner = (LightingOwner)owner.SelectedIndex;
                Edit(false);
            };
            openIntegration = ButtonAt(integration, "Открыть Chroma", new Rectangle(240, 39, 192, 36), OpenChroma);
            LabelAt(integration, "Синхронизация игр и устройств настраивается в Razer Chroma.",
                new Rectangle(12, 86, 420, 25), Body, true);

            draft = controller.Current == null ? new LightingSettings() : controller.Current.Copy();
            if (controller.Current == null && controller.Brightness >= 0)
            {
                draft.Enabled = controller.Brightness > 0;
                if (draft.Enabled) draft.Brightness = controller.Brightness;
            }
            RefreshEditors();
            timer.Tick += delegate { PaintPreview(); };
            VisibleChanged += delegate
            {
                if (Visible) { PaintPreview(); timer.Start(); }
                else timer.Stop();
            };
            scroll.ClientSizeChanged += delegate { ArrangeContent(); };
            ArrangeContent();
        }

        private int ScaleLength(int value)
        {
            return (int)Math.Round(value * (DeviceDpi / 96f));
        }

        private void ArrangeContent()
        {
            if (arranging)
                return;
            arranging = true;
            bool wasUpdating = updating;
            updating = true;
            scroll.SuspendLayout();
            try
            {
                scroll.AutoScrollPosition = Point.Empty;
                int margin = ScaleLength(24);
                int contentWidth = Math.Max(ScaleLength(280), scroll.Width - ScaleLength(53));
                deviceName.Left = margin + contentWidth - ScaleLength(248);
                deviceName.Width = ScaleLength(248);
                deviceStatus.Width = contentWidth;

                int extra = Math.Max(0, contentWidth - ScaleLength(444));
                int displayWidth = ScaleLength(254) + extra * 2 / 3;
                display.SetBounds(margin, ScaleLength(97), displayWidth, ScaleLength(161));
                level.SetBounds(display.Right + ScaleLength(9), display.Top,
                    contentWidth - displayWidth - ScaleLength(9), display.Height);
                pause.Left = display.Width - ScaleLength(12) - pause.Width;
                preview.Width = display.Width - ScaleLength(25);
                power.Width = brightness.Width = reset.Width = level.Width - ScaleLength(24);

                effectCard.Width = automatic.Width = integration.Width = contentWidth;
                int inner = contentWidth - ScaleLength(24);
                modeTrack.Width = inner;
                quickMode.Width = (inner - ScaleLength(12)) / 2;
                profileMode.Left = quickMode.Right + ScaleLength(4);
                profileMode.Width = inner - profileMode.Left - ScaleLength(4);
                quick.Width = profiles.Width = inner;
                int effectGap = ScaleLength(4);
                int effectWidth = (inner - 3 * effectGap) / 4;
                for (int index = 0; index < effects.Length; index++)
                {
                    effects[index].Left = index % 4 * (effectWidth + effectGap);
                    effects[index].Width = index % 4 == 3 ? inner - effects[index].Left : effectWidth;
                }

                profile.Width = inner - ScaleLength(150);
                createProfile.Left = profile.Right + ScaleLength(8);
                deleteProfile.Left = inner - ScaleLength(34);
                profileHint.Width = inner - ScaleLength(106);
                profileNameEditor.Width = inner - ScaleLength(90);
                profileName.Width = profileNameEditor.Width - ScaleLength(20);
                addLayer.Left = inner - ScaleLength(142);
                layerList.Width = layerEditor.Width = inner;
                foreach (Control row in layerList.Controls)
                    row.Width = layerList.Width;

                deleteLayer.Left = inner - ScaleLength(42);
                layerDown.Left = deleteLayer.Left - ScaleLength(38);
                layerUp.Left = layerDown.Left - ScaleLength(38);
                layerEffect.Width = inner - ScaleLength(124);
                allZones.Left = inner - ScaleLength(124);
                int zoneGap = ScaleLength(6);
                int zoneWidth = (inner - ScaleLength(24) - 5 * zoneGap) / 6;
                for (int index = 0; index < zones.Length; index++)
                {
                    zones[index].Left = ScaleLength(12) + index * (zoneWidth + zoneGap);
                    zones[index].Width = index == zones.Length - 1 ? inner - ScaleLength(12) - zones[index].Left : zoneWidth;
                }
                zoneSummary.Width = Math.Max(ScaleLength(80), allZones.Left - ScaleLength(24));

                idle.Left = automatic.Width - ScaleLength(12) - idle.Width;
                screenOff.Width = Math.Max(ScaleLength(80), idle.Left - ScaleLength(28));
                int integrationWidth = contentWidth - ScaleLength(24);
                int integrationGap = ScaleLength(8);
                owner.Width = ScaleLength(220) + (integrationWidth - ScaleLength(412)) / 2;
                openIntegration.Left = ScaleLength(12) + owner.Width + integrationGap;
                openIntegration.Width = integrationWidth - owner.Width - integrationGap;
                RebuildParameters(draft.Profile >= 0);
            }
            finally
            {
                scroll.ResumeLayout(true);
                updating = wasUpdating;
                arranging = false;
            }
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
            layerIndex = 0;
            Edit(true);
        }

        private void SelectMode(bool enableProfiles)
        {
            if (enableProfiles == (draft.Profile >= 0)) return;
            if (enableProfiles)
            {
                if (draft.Profiles.Length == 0) { AddProfile(); return; }
                draft.Profile = draft.LastProfile;
            }
            else draft.Profile = -1;
            layerIndex = 0;
            Edit(true);
        }

        private void AddProfile()
        {
            if (draft.Profiles.Length >= 24) return;
            draft.Profiles = draft.Profiles.Concat(new[] { new LightingProfile() }).ToArray();
            draft.Profile = draft.LastProfile = draft.Profiles.Length - 1;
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
            draft.LastProfile = Math.Max(0, removed - 1);
            draft.Profile = draft.Profiles.Length == 0 ? -1 : draft.LastProfile;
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

        private void ToggleAllZones()
        {
            ActiveLayer.Zones = ActiveLayer.Zones == 63 ? 0 : 63;
            Edit(true);
        }

        private void RebuildLayerList()
        {
            foreach (Control old in layerList.Controls.Cast<Control>().ToArray()) old.Dispose();
            for (int i = 0; i < CurrentProfile.Layers.Length; i++)
            {
                int index = i;
                LightingLayer layer = CurrentProfile.Layers[i];
                var row = new LightingLayerRow {
                    Number = i + 1,
                    Text = LightingPatterns.Names[(int)layer.Effect],
                    ZoneCount = CountZones(layer),
                    Position = i == 0 ? "Верхний" : "Нижний",
                    Selected = i == layerIndex,
                    Bounds = new Rectangle(0, i * 58, layerList.Width, 52)
                };
                row.Click += delegate { layerIndex = index; RefreshEditors(); };
                layerList.Controls.Add(row);
            }
            layerList.Height = CurrentProfile.Layers.Length * 58 - 6;
            layerEditor.Top = layerList.Bottom + 12;
        }

        private static int CountZones(LightingLayer layer)
        {
            int count = 0;
            for (int i = 0; i < 6; i++) if ((layer.Zones & (1 << i)) != 0) count++;
            return count;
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
                quickMode.AccessibleDescription = advanced ? "" : "Выбранный режим";
                profileMode.AccessibleDescription = advanced ? "Выбранный режим" : "";
                quickMode.TabStop = !advanced;
                profileMode.TabStop = advanced;
                for (int i = 0; i < effects.Length; i++)
                    Pressed(effects[i], i == (int)draft.Quick.Effect);
                if (advanced)
                {
                    Fill(profile, draft.Profiles.Select(item => String.IsNullOrWhiteSpace(item.Name) ? "Мой профиль" : item.Name), draft.Profile);
                    profileName.Text = CurrentProfile.Name;
                    layerPosition.Text = layerIndex == 0 ? "Верхний слой" : "Слой " + (layerIndex + 1);
                    layerEditorTitle.Text = (layerIndex + 1) + ". " + LightingPatterns.Names[(int)ActiveLayer.Effect];
                    layerEffect.SelectedIndex = (int)ActiveLayer.Effect;
                    for (int i = 0; i < zones.Length; i++) Pressed(zones[i], (ActiveLayer.Zones & (1 << i)) != 0);
                    zoneSummary.Text = "Выбрано " + CountZones(ActiveLayer) + " из 6 зон";
                    allZones.Text = ActiveLayer.Zones == 63 ? "Снять выбор" : "Выбрать все";
                    RebuildLayerList();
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
            if (advanced) layerEditor.Controls.Add(parameters);
            else effectCard.Controls.Add(parameters);
            parameters.BackColor = advanced ? Inset : Card;
            parameters.Bounds = new Rectangle(12, advanced ? zoneSummary.Bottom + 9 : quick.Bottom + 8,
                advanced ? layerEditor.Width - 24 : quick.Width, 0);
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
                    if (active.Colors > 1) AddColor(active, true, advanced ? row + 1 : row);
                    row += advanced ? 2 : 1;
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
                row = 1;
            }
            if (row == 0)
                LabelAt(parameters, active.Effect == LightingEffect.Fire ? "Мерцание тёплых цветов." : "Плавная смена цветов.",
                    new Rectangle(0, 0, parameters.Width, 28), Body, true);
            parameters.Height = parameters.Controls.Cast<Control>().Max(control => control.Bottom);
            if (advanced)
            {
                layerEditor.Height = parameters.Bottom + 12;
                profiles.Height = layerEditor.Bottom;
                effectCard.Height = profiles.Bottom + 10;
            }
            else effectCard.Height = parameters.Bottom + 9;
            automatic.Top = effectCard.Bottom + 12;
            integration.Top = automatic.Bottom + 12;
            scroll.AutoScrollMinSize = new Size(0, integration.Bottom - scroll.AutoScrollPosition.Y + 22);
        }

        private void AddChoice(string title, string[] values, int index, int row, Action<int> setter)
        {
            int y = row * ParameterRowHeight;
            LabelAt(parameters, title, new Rectangle(0, y, 132, FieldHeight), Body);
            var combo = ComboAt(parameters, title, new Rectangle(140, y, parameters.Width - 140, FieldHeight));
            Fill(combo, values, index);
            combo.SelectedIndexChanged += delegate { if (!updating && combo.SelectedIndex >= 0) setter(combo.SelectedIndex); };
        }

        private void AddColor(LightingLayer active, bool second, int row)
        {
            bool advanced = draft.Profile >= 0;
            int y = row * ParameterRowHeight + 5, x = second && !advanced ? 213 : 5;
            string label = second ? "Цвет 2" : active.Colors > 1 ? "Цвет 1" : "Цвет";
            int value = second ? active.Second : active.Color;
            var button = ButtonAt(parameters, label + "  #" + value.ToString("X6"), new Rectangle(x + 24, y, advanced ? 260 : 169, 27), () =>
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
                AccessibleName = name, Font = Body, Bounds = bounds, BackColor = Inset, ForeColor = NocturneTheme.Ink
            };
            parent.Controls.Add(combo);
            return combo;
        }

        private static void Fill(NocturneSettingsComboBox combo, System.Collections.Generic.IEnumerable<string> items, int selection)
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

    internal sealed class LightingLayerRow : Control
    {
        private static readonly Font RowTitle = new Font("Segoe UI Semibold", 14, GraphicsUnit.Pixel);
        private static readonly Font RowBody = new Font("Segoe UI", 13, GraphicsUnit.Pixel);
        private int zoneCount;
        private bool selected;
        private string position;

        internal int Number { get; set; }
        internal string Position
        {
            get { return position; }
            set { position = value; UpdateAccessibleName(); Invalidate(); }
        }
        internal int ZoneCount
        {
            get { return zoneCount; }
            set { zoneCount = value; UpdateAccessibleName(); Invalidate(); }
        }
        internal bool Selected
        {
            get { return selected; }
            set { selected = value; Invalidate(); }
        }

        public LightingLayerRow()
        {
            Number = 1;
            SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint |
                ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
            BackColor = Color.FromArgb(28, 33, 39);
            AccessibleRole = AccessibleRole.ListItem;
            Cursor = Cursors.Hand;
        }

        protected override void OnTextChanged(EventArgs e)
        {
            base.OnTextChanged(e);
            UpdateAccessibleName();
        }

        private void UpdateAccessibleName()
        {
            AccessibleName = "Слой " + Number + ": " + Text + ", " + zoneCount + " из 6 зон, " + position;
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button == MouseButtons.Left) Focus();
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (e.KeyCode != Keys.Enter && e.KeyCode != Keys.Space) return;
            e.Handled = e.SuppressKeyPress = true;
            OnClick(EventArgs.Empty);
        }

        protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
        protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }

        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.Clear(BackColor);
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            var bounds = new RectangleF(.5f, .5f, Width - 1f, Height - 1f);
            using (var fill = new SolidBrush(Selected ? Color.FromArgb(42, 55, 40) : Color.FromArgb(26, 33, 41)))
                NocturneTheme.FillRounded(e.Graphics, fill, bounds, 8);
            using (var border = new Pen(Selected ? Color.FromArgb(113, 143, 88) : Focused ?
                Color.FromArgb(113, 128, 145) : Color.FromArgb(53, 64, 76)))
                NocturneTheme.DrawRounded(e.Graphics, border, bounds, 8);
            var order = new RectangleF(10, (Height - 25) / 2f, 25, 25);
            using (var fill = new SolidBrush(Selected ? Color.FromArgb(39, 65, 36) : Color.FromArgb(36, 44, 54)))
                NocturneTheme.FillRounded(e.Graphics, fill, order, 6);
            NocturneSettingsText.DrawText(e.Graphics, Number.ToString(), RowBody,
                new Rectangle(10, order.Y > 0 ? (int)order.Y : 0, 25, 25),
                Selected ? Color.FromArgb(223, 244, 206) : Color.FromArgb(164, 176, 188),
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine);
            NocturneSettingsText.DrawText(e.Graphics, Text, RowTitle, new Rectangle(47, 5, Width - 170, 23),
                Selected ? Color.FromArgb(227, 244, 213) : NocturneTheme.Ink,
                TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
            NocturneSettingsText.DrawText(e.Graphics, zoneCount + " из 6 зон", RowBody,
                new Rectangle(47, 27, Width - 170, 20), NocturneTheme.Muted,
                TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter);
            NocturneSettingsText.DrawText(e.Graphics, position ?? "", RowBody,
                new Rectangle(Width - 100, 0, 88, Height), Selected ? Color.FromArgb(217, 239, 202) : NocturneTheme.Muted,
                TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter | TextFormatFlags.Right | TextFormatFlags.EndEllipsis);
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
