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
        private static readonly Font Heading = new Font("Segoe UI Semibold", 26, GraphicsUnit.Pixel);
        private static readonly Font Title = new Font("Segoe UI Semibold", 15, GraphicsUnit.Pixel);
        private static readonly Font Body = new Font("Segoe UI", 13, GraphicsUnit.Pixel);
        private const int FieldHeight = 40;
        private const int ParameterRowHeight = 48;
        private readonly LightingControl controller;
        private readonly NocturneResponsiveScrollPanel scroll = new NocturneResponsiveScrollPanel { Dock = DockStyle.Fill, AutoScroll = true };
        private readonly LightingPreview preview = new LightingPreview();
        private readonly LightingPreview zonePreview = new LightingPreview();
        private readonly NocturneSettingsCard zoneEditor = new NocturneSettingsCard { Dark = true, BackColor = Card };
        private readonly Timer timer = new Timer { Interval = 60 };
        private readonly Stopwatch time = Stopwatch.StartNew();
        private readonly Panel quick = new Panel { BackColor = Card };
        private readonly Panel profiles = new Panel { BackColor = Card };
        private readonly Panel parameters = new Panel { BackColor = Card };
        private readonly Panel layerList = new Panel { BackColor = Card };
        private readonly FlowLayoutPanel sceneList = new FlowLayoutPanel {
            AutoScroll = true, BackColor = Card
        };
        private readonly NocturneSettingsCard layerEditor = new NocturneSettingsCard { Dark = true, BackColor = Card };
        private readonly NocturneSettingsComboBox layerEffect, owner, idle;
        private readonly NocturneMuteSwitch power, screenOff;
        private readonly NocturneAudioSlider brightness;
        private readonly Label heading,deviceStatus,zoneCaption,zoneHint,policyHint,policyTitle;
        private readonly Label deviceName;
        private readonly NocturneDialogButton pause, copyEffect;
        private readonly NocturneDialogButton loadScene, saveScene, hideLayer, copyLayer, soloLayer;
        private bool solo;
        private readonly NocturneDialogButton openIntegration, reset, createProfile, addLayer;
        private readonly NocturneDialogButton deleteProfile, deleteLayer, layerUp, layerDown, allZones;
        private readonly NocturneDialogButton selectPaintZones, clearPaintZones, paintZones, darkenZones;
        private readonly Label layerPosition, layerEditorTitle, zoneSummary, layerHeading, layerHint;
        private readonly Label paintSelection, sceneTitle, displayHint;
        private readonly NocturneSettingsCard display, level, library, profileNameEditor;
        private readonly NocturneSettingsCard effectCard, automatic, integration;
        private const int QuickEffectCount = 8;
        private readonly NocturneDialogButton[] zones = new NocturneDialogButton[6];
        private readonly NocturneDialogButton[] paintZoneButtons = new NocturneDialogButton[6];
        private readonly TextBox profileName;
        private LightingSettings draft;
        private LightingLayer[] previewLayers;
        private string[] sceneNames = new string[0];
        private int layerIndex, selectedPaintZones;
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
            heading=LabelAt(scroll, "Подсветка", new Rectangle(24, 15, 190, 36), Heading);
            deviceName = LabelAt(scroll, "Barracuda X Chroma", new Rectangle(220, 17, 248, 28), Body, true);
            deviceName.TextAlign = ContentAlignment.MiddleRight;
            deviceStatus = LabelAt(scroll, "", new Rectangle(24, 48, 454, 42), Body, true);

            display = AddCard(24, 97, 254, 161, true);
            LabelAt(display, "Предпросмотр", new Rectangle(12, 8, 155, 22), Body, true);
            pause = ButtonAt(display, "Ⅱ", new Rectangle(213, 7, 29, 25), TogglePreview);
            pause.AccessibleName = "Пауза предпросмотра";
            preview.Bounds = new Rectangle(12, 35, 229, 99);
            display.Controls.Add(preview);
            displayHint = LabelAt(display, "6 зон · обе чашки", new Rectangle(12, 135, 220, 19), Body, true);

            library = AddCard(24, 97, 444, 84);
            LabelAt(library, "Библиотека", new Rectangle(12, 8, 145, 24), Title);
            sceneList.AccessibleName = "Быстрые эффекты и профили Chroma";
            library.Controls.Add(sceneList);
            loadScene = ButtonAt(library,"Импорт…",Rectangle.Empty,ImportProfile);
            saveScene = ButtonAt(library,"Экспорт…",Rectangle.Empty,ExportProfile);
            loadScene.AccessibleName = "Добавить профиль из файла .blight или .ChromaEffects";
            saveScene.AccessibleName = "Сохранить эффект или профиль в файл .blight";
            NocturneHelp.Bind(loadScene,()=>new HelpTopic("Импорт подсветки","Выберите профиль .blight или стандартный спектр из .ChromaEffects.",
                "Добавляет копию в черновик. Для применения нажмите «Сохранить на ПК»."));
            NocturneHelp.Bind(saveScene,()=>new HelpTopic("Экспорт подсветки","Выбранный эффект или профиль из черновика.",
                "Яркость, таймер и способ управления остаются на этом ПК."));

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
            NocturneHelp.Bind(reset,"Сбросить подсветку");

            effectCard = AddCard(24, 270, 444, 324);
            sceneTitle = LabelAt(effectCard, "", new Rectangle(12, 9, 420, 25), Title);
            quick.Bounds = new Rectangle(12, 38, 420, 65);
            profiles.Bounds = new Rectangle(12, 38, 420, 180);
            effectCard.Controls.Add(quick);
            effectCard.Controls.Add(profiles);
            copyEffect = ButtonAt(quick, "Создать профиль из эффекта", new Rectangle(0, 0, 248, 32),
                () => AddProfileFromQuick());
            LabelAt(quick, "В профиле доступны слои и цвета по сегментам.", new Rectangle(0, 38, 360, 24), Body, true);

            LabelAt(profiles, "Название", new Rectangle(0, 0, 80, FieldHeight), Body);
            profileNameEditor = new NocturneSettingsCard {
                Bounds = new Rectangle(90, 0, 330, FieldHeight), Dark = true, Radius = 8, BackColor = Card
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
            profileName.Leave += delegate
            {
                if (draft.Profile < 0 || updating) return;
                sceneTitle.Text = ProfileLabel(CurrentProfile);
                RefreshLibrary();
                ArrangeContent();
            };
            profileNameEditor.Controls.Add(profileName);
            profiles.Controls.Add(profileNameEditor);
            createProfile = ButtonAt(profiles, "+ Создать профиль", new Rectangle(0, 48, 150, 34), AddProfile);
            deleteProfile = ButtonAt(profiles, "Удалить профиль", new Rectangle(160, 48, 130, 34), RemoveProfile);
            deleteProfile.AccessibleName = "Удалить текущий профиль";
            zoneEditor.Bounds = new Rectangle(0, 130, 420, 184);
            profiles.Controls.Add(zoneEditor);
            LabelAt(zoneEditor, "Цвет по сегментам", new Rectangle(12, 8, 205, 24), Title);
            zoneHint=LabelAt(zoneEditor, "Выберите сегменты на кольцах", new Rectangle(12, 32, 205, 20), Body, true);
            zonePreview.Bounds = new Rectangle(12, 55, 190, 118);
            zonePreview.ZoneClicked += TogglePaintZone;
            zoneEditor.Controls.Add(zonePreview);
            paintSelection = LabelAt(zoneEditor, "", new Rectangle(216, 8, 192, 24), Body, true);
            for (int i = 0; i < paintZoneButtons.Length; i++)
            {
                int zone = i;
                paintZoneButtons[i] = ButtonAt(zoneEditor, (i + 1).ToString(),
                    new Rectangle(216 + i * 32, 36, 28, 29), () => TogglePaintZone(zone));
                paintZoneButtons[i].AccessibleName = "Выбрать зону " + (i + 1);
            }
            selectPaintZones = ButtonAt(zoneEditor, "Выбрать все", new Rectangle(216, 71, 108, 27), () => SelectPaintZones(63));
            clearPaintZones = ButtonAt(zoneEditor, "Снять выбор", new Rectangle(330, 71, 78, 27), () => SelectPaintZones(0));
            paintZones = ButtonAt(zoneEditor, "Задать цвет…", new Rectangle(216, 104, 192, 30), PickZoneColor);
            darkenZones = ButtonAt(zoneEditor, "Погасить выбранные", new Rectangle(216, 140, 192, 30), () => ApplyZoneColor(0));

            layerHeading = LabelAt(profiles, "Слои профиля", new Rectangle(0, 326, 170, 24), Title);
            layerHint = LabelAt(profiles, "Нажмите на слой, чтобы настроить его", new Rectangle(0, 350, 270, 20), Body, true);
            foreach (var action in new[]{paintZones,darkenZones})
                NocturneHelp.Bind(action,() => selectedPaintZones != 0 ? HelpTopics.Get("Цвет по сегментам") :
                    HelpTopics.Locked("Цвет по сегментам","Нет выбранных участков кольца.",
                        "Выберите сегменты на схеме или нажмите «Выбрать все»."));
            addLayer = ButtonAt(profiles, "+ Добавить слой", new Rectangle(278, 327, 142, 32), AddLayer);
            hideLayer = ButtonAt(profiles,"Скрыть слой",Rectangle.Empty,delegate {
                ActiveLayer.Hidden = !ActiveLayer.Hidden;
                solo = false;
                Edit(true);
            });
            copyLayer = ButtonAt(profiles,"Дублировать",Rectangle.Empty,DuplicateLayer);
            NocturneHelp.Bind(hideLayer,()=>new HelpTopic(hideLayer.Text,
                "Скрытый слой остаётся в профиле. Его зоны открываются для следующих слоёв.",
                "Чтобы вернуть эффект с теми же параметрами, нажмите «Показать слой»."));
            NocturneHelp.Bind(copyLayer,()=>copyLayer.Enabled ? new HelpTopic("Дублировать слой",
                "Копия появится над выбранным слоем и сохранит его настройки.",
                "Измените зоны или цвет копии, чтобы разделить эффекты.") :
                HelpTopics.Locked("Дублировать слой","В профиле уже 24 слоя.","Удалите ненужный слой и повторите."));
            soloLayer = ButtonAt(profiles,"Только слой",Rectangle.Empty,delegate {
                solo = !solo;
                Pressed(soloLayer,solo);
                UpdatePreviewLayers();
                PaintPreview();
            });
            soloLayer.AccessibleName = "Предпросмотр только выбранного слоя";
            NocturneHelp.Bind(soloLayer,()=>new HelpTopic("Показать один слой","В предпросмотре останется только выбранный слой.",
                "Показ скрытого слоя не меняет настройки и не отправляет кадры в гарнитуру."));
            layerList.Bounds = new Rectangle(0, 377, 420, 0);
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
            zoneCaption=LabelAt(layerEditor, "Зоны на кольце · обе чашки", new Rectangle(12, 105, 280, 22), Body);
            allZones = ButtonAt(layerEditor, "Выбрать все", new Rectangle(296, 103, 112, 27), ToggleAllZones);
            NocturneHelp.Bind(allZones,"Зоны на кольце · обе чашки");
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
            policyTitle=LabelAt(integration, "Управление и синхронизация", new Rectangle(12, 7, 405, 24), Title);
            owner = ComboAt(integration, "Контроллер подсветки", new Rectangle(12, 37, 220, FieldHeight));
            owner.Items.AddRange(new[] { "Оверлей", "Windows Dynamic Lighting", "Razer Chroma" });
            owner.SelectedIndexChanged += delegate
            {
                if (updating || owner.SelectedIndex < 0) return;
                draft.Owner = (LightingOwner)owner.SelectedIndex;
                Edit(false);
            };
            openIntegration = ButtonAt(integration, "Открыть Chroma", new Rectangle(240, 39, 192, 36), OpenChroma);
            policyHint=LabelAt(integration, "Синхронизация игр и устройств настраивается в Razer Chroma.",
                new Rectangle(12, 86, 420, 25), Body, true);

            ReloadSaved();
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
            if (arranging || draft == null)
                return;
            arranging = true;
            bool wasUpdating = updating;
            updating = true;
            scroll.SuspendLayout();
            Point position = scroll.AutoScrollPosition;
            try
            {
                scroll.AutoScrollPosition = Point.Empty;
                int usable=scroll.Width-SystemInformation.VerticalScrollBarWidth;
                int margin=Math.Max(ScaleLength(12),Math.Min(ScaleLength(24),(usable-ScaleLength(444))/2));
                int contentWidth=Math.Max(ScaleLength(374),usable-2*margin);
                heading.Left=deviceStatus.Left=margin;
                bool wide = contentWidth >= ScaleLength(1010);
                bool libraryOnLeft = contentWidth >= ScaleLength(620);
                bool advanced = draft.Profile >= 0;
                bool largeZones = libraryOnLeft && advanced;
                int top = ScaleLength(97), gap = ScaleLength(12), inset = ScaleLength(12);
                deviceName.Left=heading.Right;
                deviceName.Width=contentWidth-heading.Width;
                deviceStatus.Width = contentWidth;

                int libraryWidth = libraryOnLeft
                    ? Math.Max(ScaleLength(160), Math.Min(ScaleLength(260), contentWidth / 5))
                    : contentWidth;
                int remainingWidth = libraryOnLeft ? contentWidth - libraryWidth - gap : contentWidth;
                int centerWidth = wide ? Math.Min(ScaleLength(640), (remainingWidth - gap) * 47 / 100) : remainingWidth;
                int centerLeft = libraryOnLeft ? margin + libraryWidth + gap : margin;
                int inspectorLeft = wide ? centerLeft + centerWidth + gap : centerLeft;
                int inspectorWidth = contentWidth - (inspectorLeft - margin);
                ArrangeLibrary(margin, top, libraryWidth, libraryOnLeft);

                int displayTop = libraryOnLeft ? top : library.Bottom + gap;
                int displayWidth = libraryOnLeft ? centerWidth : Math.Min(contentWidth-ScaleLength(192),
                    ScaleLength(254) + (contentWidth - ScaleLength(444)) * 2 / 3);
                int displayHeight = libraryOnLeft ? Math.Min(ScaleLength(350), centerWidth * 3 / 5) : ScaleLength(161);
                display.SetBounds(centerLeft, displayTop, displayWidth, displayHeight);
                preview.SetBounds(inset, ScaleLength(35), display.Width - 2 * inset, displayHeight - ScaleLength(62));
                displayHint.Top = preview.Bottom + ScaleLength(2);
                displayHint.Width=preview.Width;
                display.Visible = !largeZones;
                ArrangeZoneEditor(largeZones, centerLeft, top, centerWidth, inspectorWidth - 2 * inset);
                Control previewCard = largeZones ? (Control)zoneEditor : display;
                if (pause.Parent != previewCard) previewCard.Controls.Add(pause);
                if(!largeZones)
                    display.Controls.OfType<Label>().First().Width=displayWidth-pause.Width-3*inset;
                pause.Left = previewCard.Width - inset - pause.Width;
                level.SetBounds(libraryOnLeft ? centerLeft : display.Right + ScaleLength(9),
                    libraryOnLeft ? previewCard.Bottom + gap : displayTop,
                    libraryOnLeft ? centerWidth : contentWidth - displayWidth - ScaleLength(9), ScaleLength(161));
                power.Width = brightness.Width = reset.Width = level.Width - ScaleLength(24);

                effectCard.SetBounds(inspectorLeft, wide ? top : level.Bottom + gap, inspectorWidth, effectCard.Height);
                automatic.Left = integration.Left = inspectorLeft;
                automatic.Width = integration.Width = inspectorWidth;
                int inner = inspectorWidth - 2 * inset;
                sceneTitle.Width = inner;
                quick.Width = profiles.Width = inner;
                profileNameEditor.Width = inner - profileNameEditor.Left;
                profileName.Width = profileNameEditor.Width - ScaleLength(20);
                layerHeading.Top = largeZones ? ScaleLength(94) : zoneEditor.Bottom + gap;
                layerHint.Top = layerHeading.Bottom+ScaleLength(7);
                layerHint.Width=inner;
                int buttonWidth = (inner - ScaleLength(12))/3;
                int toolsTop = layerHint.Bottom + ScaleLength(7);
                hideLayer.SetBounds(0,toolsTop,buttonWidth,ScaleLength(32));
                copyLayer.SetBounds(hideLayer.Right+ScaleLength(6),toolsTop,buttonWidth,hideLayer.Height);
                soloLayer.SetBounds(copyLayer.Right+ScaleLength(6),toolsTop,inner-copyLayer.Right-ScaleLength(6),hideLayer.Height);
                layerList.Top = hideLayer.Bottom + ScaleLength(8);
                layerEditor.Top = layerList.Bottom + gap;
                addLayer.Left = inner - ScaleLength(142);
                addLayer.Top=layerHeading.Top-ScaleLength(3);
                layerList.Width = layerEditor.Width = inner;
                foreach (Control row in layerList.Controls)
                    row.Width = layerList.Width;

                deleteLayer.Left = inner - ScaleLength(42);
                layerDown.Left = deleteLayer.Left - ScaleLength(38);
                layerUp.Left = layerDown.Left - ScaleLength(38);
                layerEditorTitle.Width=layerUp.Left-ScaleLength(20);
                layerEffect.Width = inner - ScaleLength(124);
                allZones.Left = inner - ScaleLength(124);
                zoneCaption.Width=allZones.Left-ScaleLength(18);
                int zoneGap = ScaleLength(6);
                int zoneWidth = (inner - ScaleLength(24) - 5 * zoneGap) / 6;
                for (int index = 0; index < zones.Length; index++)
                {
                    zones[index].Left = ScaleLength(12) + index * (zoneWidth + zoneGap);
                    zones[index].Width = index == zones.Length - 1 ? inner - ScaleLength(12) - zones[index].Left : zoneWidth;
                }
                zoneSummary.Width = Math.Max(ScaleLength(80), allZones.Left - ScaleLength(24));

                bool stacked=inspectorWidth<ScaleLength(444);
                automatic.Height=ScaleLength(stacked?136:90);
                idle.Width=stacked ? inner : ScaleLength(188);
                idle.Left=automatic.Width-inset-idle.Width;
                idle.Top=ScaleLength(stacked?82:36);
                screenOff.Width=stacked ? inner : idle.Left-ScaleLength(28);
                int integrationWidth = inspectorWidth - ScaleLength(24);
                int integrationGap = ScaleLength(8);
                owner.Width = stacked ? inner : ScaleLength(220) + (integrationWidth - ScaleLength(412)) / 2;
                openIntegration.Left=stacked?inset:inset+owner.Width+integrationGap;
                openIntegration.Width=stacked?inner:integrationWidth-owner.Width-integrationGap;
                openIntegration.Top=ScaleLength(stacked?85:39);
                policyHint.Width=policyTitle.Width=inner;
                policyHint.Top=ScaleLength(stacked?127:84);
                policyHint.Height=ScaleLength(stacked?42:28);
                integration.Height=policyHint.Bottom+inset;
                ArrangeParameters(advanced);
            }
            finally
            {
                scroll.ResumeLayout(true);
                scroll.AutoScrollPosition = new Point(0, -position.Y);
                scroll.HideHorizontalScrollBar();
                updating = wasUpdating;
                arranging = false;
            }
        }

        private void ArrangeZoneEditor(bool large, int left, int top, int centerWidth, int inner)
        {
            Control parent = large ? (Control)scroll : profiles;
            if (zoneEditor.Parent != parent) parent.Controls.Add(zoneEditor);
            int inset = ScaleLength(12);
            int width = large ? centerWidth : inner;
            bool vertical=large || width<ScaleLength(414);
            int paintLeft = vertical ? inset : Math.Min(width / 2, ScaleLength(310));
            zoneHint.Text=vertical?"Выберите сегменты на кольцах":"Выберите сегменты";
            zoneHint.Width=(vertical?width:paintLeft)-2*inset;
            int previewHeight = large ? Math.Min(ScaleLength(310), centerWidth / 2) : ScaleLength(118);
            zonePreview.SetBounds(inset, ScaleLength(55),
                (vertical ? width : paintLeft) - 2 * inset, previewHeight);
            int controlsTop = vertical ? zonePreview.Bottom + ScaleLength(6) : ScaleLength(8);
            int controlsWidth = width - paintLeft - inset;
            paintSelection.SetBounds(paintLeft, controlsTop, controlsWidth, ScaleLength(24));
            int gap = ScaleLength(4);
            int buttonWidth = (controlsWidth - 5 * gap) / 6;
            for (int i = 0; i < paintZoneButtons.Length; i++)
            {
                var button = paintZoneButtons[i];
                int x = paintLeft + i * (buttonWidth + gap);
                button.SetBounds(x, paintSelection.Bottom + gap,
                    i == paintZoneButtons.Length - 1 ? width - inset - x : buttonWidth, ScaleLength(29));
            }
            int half = (controlsWidth - gap) / 2;
            selectPaintZones.SetBounds(paintLeft, paintZoneButtons[0].Bottom + gap, half, ScaleLength(27));
            clearPaintZones.SetBounds(selectPaintZones.Right + gap, selectPaintZones.Top,
                controlsWidth - half - gap, selectPaintZones.Height);
            paintZones.SetBounds(paintLeft, selectPaintZones.Bottom + gap, controlsWidth, ScaleLength(30));
            darkenZones.SetBounds(paintLeft, paintZones.Bottom + gap, controlsWidth, ScaleLength(30));
            zoneEditor.SetBounds(large ? left : 0, large ? top : ScaleLength(94), width,
                Math.Max(zonePreview.Bottom, darkenZones.Bottom) + inset);
        }

        private LightingProfile CurrentProfile { get { return draft.Profiles[draft.Profile]; } }
        private LightingLayer ActiveLayer { get { return draft.Profile < 0 ? draft.Quick : CurrentProfile.Layers[layerIndex]; } }

        internal void ReloadSaved()
        {
            if (dirty || IsDisposed) return;
            var saved = controller.Saved;
            draft = saved == null ? new LightingSettings() : saved.Copy();
            if (saved == null && controller.Brightness >= 0)
            {
                draft.Enabled = controller.Brightness > 0;
                if (draft.Enabled) draft.Brightness = controller.Brightness;
            }
            layerIndex = selectedPaintZones = 0;
            solo = false;
            RefreshEditors();
            PaintPreview();
        }

        internal string ApplyDraft()
        {
            if (!dirty) return null;
            try
            {
                controller.Save(draft);
                draft = controller.Saved.Copy();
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
                UpdatePreviewLayers();
            }
            PaintPreview();
            if (Changed != null) Changed();
        }

        private void ResetDraft()
        {
            draft = new LightingSettings();
            solo = false;
            layerIndex = 0;
            selectedPaintZones = 0;
            Edit(true);
        }

        private int SelectedScene
        {
            get { return draft.Profile < 0 ? (int)draft.Quick.Effect : QuickEffectCount + draft.Profile; }
        }

        private void SelectScene(int index)
        {
            if (index == SelectedScene) return;
            solo = false;
            if (index < QuickEffectCount)
            {
                draft.Profile = -1;
                draft.Quick.Effect = (LightingEffect)index;
            }
            else draft.Profile = draft.LastProfile = index - QuickEffectCount;
            layerIndex = 0;
            selectedPaintZones = 0;
            Edit(true);
        }

        private void AddProfile()
        {
            AddProfile(new LightingProfile());
        }

        private void AddProfileFromQuick()
        {
            var layer = draft.Quick.Copy();
            AddProfile(new LightingProfile {
                Name = LightingPatterns.Names[(int)layer.Effect], Layers = new[] { layer }
            });
        }

        private void AddProfile(LightingProfile item)
        {
            if (draft.Profiles.Length >= LightingSettings.MaxProfiles) return;
            solo = false;
            draft.Profiles = draft.Profiles.Concat(new[] { item }).ToArray();
            draft.Profile = draft.LastProfile = draft.Profiles.Length - 1;
            layerIndex = 0;
            selectedPaintZones = 0;
            Edit(true);
            profileName.Focus();
            profileName.SelectAll();
        }

        private void ImportProfile()
        {
            if (draft.Profiles.Length >= LightingSettings.MaxProfiles)
            {
                MessageBox.Show(this,"Заняты все 24 места. Освободите одно место для импорта.","Библиотека");
                return;
            }
            using (var dialog = new OpenFileDialog { Filter="Подсветка Barracuda|*.blight;*.ChromaEffects|Профиль Barracuda|*.blight|Razer Chroma Studio|*.ChromaEffects",
                Title="Добавить профиль подсветки", CheckFileExists=true, RestoreDirectory=true })
            {
                if (dialog.ShowDialog(FindForm()) != DialogResult.OK) return;
                try
                {
                    LightingProfile item;
                    if (dialog.FileName.EndsWith(".ChromaEffects",StringComparison.OrdinalIgnoreCase))
                    {
                        bool mouse;
                        item = HeadsetStudio.ImportStudio(dialog.FileName,out mouse);
                        var info = mouse ? "В проекте указана Barracuda, но слой назначен только мыши Basilisk (13 зон)." :
                            "В проекте найден слой спектра для шести зон Barracuda.";
                        if (MessageBox.Show(this,info+"\n\nСоздать аналог «Спектр» для 6 зон Barracuda? Программа использует свою палитру и скорость смены цветов.",
                            "Импорт Chroma Studio",MessageBoxButtons.YesNo,MessageBoxIcon.Question,MessageBoxDefaultButton.Button2)
                            != DialogResult.Yes) return;
                    }
                    else item = HeadsetStudio.Import(dialog.FileName);
                    if (draft.Profiles.Any(profile=>String.Equals(ProfileLabel(profile),item.Name,StringComparison.OrdinalIgnoreCase)) &&
                        MessageBox.Show(this,"Профиль «"+item.Name+"» уже есть. Добавить отдельную копию?",
                            "Импорт подсветки",MessageBoxButtons.YesNo,MessageBoxIcon.Question) != DialogResult.Yes) return;
                    AddProfile(item);
                }
                catch (InvalidDataException ex) { MessageBox.Show(this,ex.Message,"Импорт подсветки"); }
                catch (IOException) { MessageBox.Show(this,"Не удалось открыть профиль.","Импорт подсветки"); }
                catch (UnauthorizedAccessException) { MessageBox.Show(this,"Нет доступа к профилю.","Импорт подсветки"); }
            }
        }

        private void ExportProfile()
        {
            using (var dialog = new SaveFileDialog { Filter="Профиль Barracuda (*.blight)|*.blight", DefaultExt="blight",
                Title="Экспорт подсветки", FileName="Barracuda.blight", RestoreDirectory=true, OverwritePrompt=true })
            {
                if (dialog.ShowDialog(FindForm()) != DialogResult.OK) return;
                try { HeadsetStudio.Export(dialog.FileName,HeadsetStudio.Selected(draft)); }
                catch (InvalidDataException ex) { MessageBox.Show(this,ex.Message,"Экспорт подсветки"); }
                catch (IOException) { MessageBox.Show(this,"Не удалось сохранить профиль.","Экспорт подсветки"); }
                catch (UnauthorizedAccessException) { MessageBox.Show(this,"Нет доступа к папке.","Экспорт подсветки"); }
            }
        }

        private static string ProfileLabel(LightingProfile item)
        {
            return String.IsNullOrWhiteSpace(item.Name) ? "Мой профиль" : item.Name.Trim();
        }

        private void RefreshLibrary()
        {
            var names = LightingPatterns.Names.Take(QuickEffectCount).Concat(draft.Profiles.Select(ProfileLabel)).ToArray();
            if (!names.SequenceEqual(sceneNames))
            {
                sceneNames = names;
                sceneList.SuspendLayout();
                try
                {
                    foreach (Control old in sceneList.Controls.Cast<Control>().ToArray()) old.Dispose();
                    AddSceneHeading("Быстрые эффекты");
                    for (int i = 0; i < names.Length; i++)
                    {
                        int index = i;
                        if (index == QuickEffectCount) AddSceneHeading("Профили Chroma");
                        var button = ButtonAt(sceneList, names[i], Rectangle.Empty, () => SelectScene(index));
                        NocturneHelp.Bind(button,index >= QuickEffectCount ? "Профиль подсветки" :
                            index == (int)LightingEffect.Wheel ? "Цветовое колесо" : names[i]);
                        button.Tag = index;
                    }
                }
                finally { sceneList.ResumeLayout(true); }
            }
            foreach (var button in sceneList.Controls.OfType<NocturneDialogButton>())
            {
                bool selected = (int)button.Tag == SelectedScene;
                Pressed(button, selected);
                button.AccessibleDescription = selected ? "Текущий эффект или профиль" : "";
            }
        }

        private void AddSceneHeading(string text)
        {
            LabelAt(sceneList, text, Rectangle.Empty, Body, true);
        }

        private void ArrangeLibrary(int left, int top, int width, bool onLeft)
        {
            int inset = ScaleLength(12), heading = ScaleLength(36), gap = ScaleLength(4);
            int buttonHeight = ScaleLength(30), headingHeight = ScaleLength(22);
            int listWidth = width - 2 * inset;
            int columns = onLeft ? 1 : Math.Max(2, listWidth / ScaleLength(126));
            int profiles = draft.Profiles.Length;
            int rows = (QuickEffectCount + columns - 1) / columns + (profiles + columns - 1) / columns;
            int contentHeight = rows * (buttonHeight + gap) + (profiles > 0 ? 2 : 1) * (headingHeight + gap);
            int listHeight = Math.Min(ScaleLength(onLeft ? 456 : 230), contentHeight);
            int usableWidth = listWidth - (contentHeight > listHeight ? SystemInformation.VerticalScrollBarWidth : 0);
            int buttonWidth = usableWidth / columns - (columns == 1 ? 0 : gap);
            bool stack = listWidth < ScaleLength(184);
            int actionTop = heading + listHeight + gap;
            int actionWidth = stack ? listWidth : (listWidth-gap)/2;
            loadScene.SetBounds(inset,actionTop,actionWidth,buttonHeight);
            saveScene.SetBounds(stack?inset:loadScene.Right+gap,stack?loadScene.Bottom+gap:actionTop,actionWidth,buttonHeight);
            library.SetBounds(left,top,width,saveScene.Bottom+inset);
            sceneList.SuspendLayout();
            try
            {
                sceneList.SetBounds(inset, heading, listWidth, listHeight);
                foreach (Control item in sceneList.Controls)
                {
                    bool isButton = item is NocturneDialogButton;
                    item.Size = new Size(isButton ? buttonWidth : usableWidth, isButton ? buttonHeight : headingHeight);
                    item.Margin = new Padding(0, 0, isButton && columns > 1 ? gap : 0, gap);
                }
            }
            finally { sceneList.ResumeLayout(true); }
        }

        private void RemoveProfile()
        {
            if (draft.Profile < 0) return;
            solo = false;
            int removed = draft.Profile;
            draft.Profiles = draft.Profiles.Where((item, index) => index != removed).ToArray();
            draft.LastProfile = Math.Max(0, removed - 1);
            draft.Profile = draft.Profiles.Length == 0 ? -1 : draft.LastProfile;
            layerIndex = 0;
            selectedPaintZones = 0;
            Edit(true);
        }

        private void AddLayer()
        {
            if (CurrentProfile.Layers.Length >= LightingProfile.MaxLayers) return;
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

        private void DuplicateLayer()
        {
            if (draft.Profile < 0 || CurrentProfile.Layers.Length >= LightingProfile.MaxLayers) return;
            var layers = CurrentProfile.Layers.ToList();
            layers.Insert(layerIndex,ActiveLayer.Copy());
            CurrentProfile.Layers = layers.ToArray();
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

        private void TogglePaintZone(int zone)
        {
            SelectPaintZones(selectedPaintZones ^ (1 << zone));
        }

        private void SelectPaintZones(int mask)
        {
            selectedPaintZones = mask;
            zonePreview.HighlightedZones = mask;
            int count = 0;
            for (int i = 0; i < paintZoneButtons.Length; i++)
            {
                bool selected = (mask & (1 << i)) != 0;
                Pressed(paintZoneButtons[i], selected);
                paintZoneButtons[i].AccessibleDescription = selected ? "Зона выбрана" : "";
                if (selected) count++;
            }
            paintSelection.Text = "Выбрано " + count + " из 6 зон";
            selectPaintZones.Enabled = mask != 63;
            clearPaintZones.Enabled = paintZones.Enabled = darkenZones.Enabled = mask != 0;
        }

        private void PickZoneColor()
        {
            int zone = Enumerable.Range(0, paintZoneButtons.Length)
                .First(index => (selectedPaintZones & (1 << index)) != 0);
            int? color = NocturneColorDialog.Pick(this, zonePreview.GetZoneColor(zone).ToArgb() & 0xFFFFFF);
            if (color.HasValue) ApplyZoneColor(color.Value);
        }

        private void ApplyZoneColor(int color)
        {
            if (!CurrentProfile.TrySetZoneColor(selectedPaintZones, color))
            {
                MessageBox.Show(this, "В профиле достигнут предел слоёв. Удалите один слой и повторите.",
                    "Цвет по сегментам", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            layerIndex = 0;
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
                    Position = layer.Hidden ? "Скрыт" : i == 0 ? "Верхний" :
                        i == CurrentProfile.Layers.Length-1 ? "Нижний" : "Слой " + (i+1),
                    Selected = i == layerIndex,
                    Bounds = new Rectangle(0, i * ScaleLength(58), layerList.Width, ScaleLength(52))
                };
                row.Click += delegate { layerIndex = index; RefreshEditors(); };
                layerList.Controls.Add(row);
            }
            layerList.Height = CurrentProfile.Layers.Length * ScaleLength(58) - ScaleLength(6);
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
                sceneTitle.Text = advanced ? ProfileLabel(CurrentProfile) : LightingPatterns.Names[SelectedScene];
                copyEffect.Enabled = createProfile.Enabled = draft.Profiles.Length < LightingSettings.MaxProfiles;
                RefreshLibrary();
                if (advanced)
                {
                    profileName.Text = CurrentProfile.Name;
                    SelectPaintZones(selectedPaintZones);
                    layerPosition.Text = layerIndex == 0 ? "Верхний слой" : "Слой " + (layerIndex + 1);
                    layerEditorTitle.Text = (layerIndex + 1) + ". " + LightingPatterns.Names[(int)ActiveLayer.Effect];
                    layerEffect.SelectedIndex = (int)ActiveLayer.Effect;
                    for (int i = 0; i < zones.Length; i++) Pressed(zones[i], (ActiveLayer.Zones & (1 << i)) != 0);
                    zoneSummary.Text = "Выбрано " + CountZones(ActiveLayer) + " из 6 зон";
                    allZones.Text = ActiveLayer.Zones == 63 ? "Снять выбор" : "Выбрать все";
                    RebuildLayerList();
                    deleteProfile.Enabled = true;
                    hideLayer.Text = ActiveLayer.Hidden ? "Показать слой" : "Скрыть слой";
                    Pressed(soloLayer,solo);
                    addLayer.Enabled = copyLayer.Enabled = CurrentProfile.Layers.Length < LightingProfile.MaxLayers;
                    deleteLayer.Enabled = CurrentProfile.Layers.Length > 1;
                    layerUp.Enabled = layerIndex > 0;
                    layerDown.Enabled = layerIndex < CurrentProfile.Layers.Length - 1;
                }
                owner.SelectedIndex = (int)draft.Owner;
                idle.Items[0] = draft.SavedIdleMinutes > 0 ? "Выкл. · " + draft.SavedIdleMinutes + " мин" : "Бездействие · выкл.";
                idle.SelectedIndex = draft.IdleMinutes;
                power.Checked = draft.Enabled;
                brightness.SetReading(draft.Brightness);
                screenOff.Checked = draft.ScreenOff;
                UpdatePreviewLayers();
                SetDeviceControls();
                RebuildParameters(advanced);
                ArrangeContent();
            }
            finally { updating = false; }
        }

        private void SetDeviceControls()
        {
            bool local = draft.Owner == LightingOwner.Overlay;
            power.Enabled = brightness.Enabled = screenOff.Enabled = idle.Enabled = local;
            openIntegration.Text = draft.Owner == LightingOwner.Windows ? "Параметры Windows" : "Открыть Chroma";
            brightness.Text = draft.Enabled ? "Яркость" : "При включении";
            if (local) brightness.SetReading(draft.Brightness);
            brightness.Invalidate();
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
            if (active.Effect == LightingEffect.Static || active.Effect == LightingEffect.Wave || active.Effect == LightingEffect.AudioPulse)
                AddColor(active, false, row++);
            if (active.Effect == LightingEffect.Breathing || active.Effect == LightingEffect.Starlight)
            {
                AddChoice("Цвета", new[] { "Случайные", "Один цвет", "Два цвета" }, active.Colors, row++,
                    value => { active.Colors = value; Edit(true); });
                if (active.Colors > 0)
                {
                    AddColor(active, false, row);
                    row++;
                    if (active.Colors > 1) AddColor(active, true, row++);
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
            if (active.Effect == LightingEffect.Audio || active.Effect == LightingEffect.AudioPulse)
            {
                var boost = new NocturneAudioSlider("Усиление цвета", 100, NocturneTheme.Accent)
                    { Bounds = new Rectangle(5, 1 + row*ParameterRowHeight, 310, 45), BackColor = Card };
                if (active.Effect == LightingEffect.AudioPulse)
                    NocturneHelp.Bind(boost,()=>new HelpTopic("Пульс звука",
                        "Яркость выбранного цвета зависит от уровня воспроизведения в гарнитуре.",
                        "Увеличьте усиление для тихого звука. В предпросмотре используется пример."));
                else NocturneHelp.Bind(boost,"Усиление цвета аудиометра");
                boost.SetReading(active.Boost);
                boost.UserChanged += value => { active.Boost = value; Edit(false); };
                parameters.Controls.Add(boost);
                row++;
            }
            if (row == 0)
                LabelAt(parameters, active.Effect == LightingEffect.Fire ? "Мерцание тёплых цветов." : "Плавная смена цветов.",
                    new Rectangle(0, 0, parameters.Width, 28), Body, true);
            parameters.Height = parameters.Controls.Cast<Control>().Max(control => control.Bottom);
        }

        private void ArrangeParameters(bool advanced)
        {
            int inset = ScaleLength(12);
            parameters.SetBounds(inset, advanced ? zoneSummary.Bottom + ScaleLength(9) : quick.Bottom + ScaleLength(8),
                advanced ? layerEditor.Width - 2 * inset : quick.Width, parameters.Height);
            foreach (var combo in parameters.Controls.OfType<NocturneSettingsComboBox>())
                combo.Width = Math.Max(0, parameters.Width - combo.Left);
            foreach(var slider in parameters.Controls.OfType<NocturneAudioSlider>())
                slider.Width=parameters.Width-slider.Left*2;
            foreach(var note in parameters.Controls.OfType<Label>().Where(c=>c.Height==28))
                note.Width=parameters.Width;
            if (advanced)
            {
                layerEditor.Height = parameters.Bottom + inset;
                profiles.Height = layerEditor.Bottom;
                effectCard.Height = profiles.Bottom + inset;
            }
            else effectCard.Height = parameters.Bottom + inset;
            automatic.Top = effectCard.Bottom + inset;
            integration.Top = automatic.Bottom + inset;
            int bottom = Math.Max(integration.Bottom, Math.Max(library.Bottom, level.Bottom));
            scroll.AutoScrollMinSize = new Size(0, bottom - scroll.AutoScrollPosition.Y + ScaleLength(22));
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
            int y = row * ParameterRowHeight + 5, x = 5;
            string label = second ? "Цвет 2" : active.Colors > 1 ? "Цвет 1" : "Цвет";
            int value = second ? active.Second : active.Color;
            var button = ButtonAt(parameters, label + "  #" + value.ToString("X6"), new Rectangle(x + 24, y, advanced ? 260 : 169, 27), () =>
            {
                int? color = NocturneColorDialog.Pick(this, value);
                if (!color.HasValue) return;
                if (second) active.Second = color.Value;
                else active.Color = color.Value;
                Edit(true);
            });
            button.AccessibleName = label;
            NocturneHelp.Bind(button,"Выбор цвета");
            var mark = new Panel { Bounds = new Rectangle(x, y + 5, 18, 17), BackColor = Color.FromArgb(unchecked((int)0xFF000000) | value) };
            parameters.Controls.Add(mark);
        }

        private void TogglePreview()
        {
            pausedAt = pausedAt.HasValue ? (double?)null : time.Elapsed.TotalSeconds;
            pause.Text = pausedAt.HasValue ? "▶" : "Ⅱ";
            pause.AccessibleName = pausedAt.HasValue ? "Продолжить предпросмотр" : "Пауза предпросмотра";
        }

        private void UpdatePreviewLayers()
        {
            soloLayer.Text = solo ? "Все слои" : "Только слой";
            soloLayer.AccessibleName = solo ? "Показать все слои в предпросмотре" : "Предпросмотр только выбранного слоя";
            layerHint.Text = solo ? "Показан только слой " + (layerIndex + 1) : "Нажмите на слой, чтобы настроить его";
            if (!solo || draft.Profile < 0) { previewLayers = draft.ActiveLayers; return; }
            var layer = ActiveLayer.Copy();
            layer.Hidden = false;
            previewLayers = new[] { layer };
        }

        private void PaintPreview()
        {
            string message = controller.Status;
            if (deviceStatus.Text != message) deviceStatus.Text = message;
            deviceName.ForeColor = controller.Brightness >= 0 ? NocturneTheme.Accent : NocturneTheme.Muted;
            double seconds = pausedAt ?? time.Elapsed.TotalSeconds;
            preview.ShowFrame(previewLayers, draft.Enabled ? draft.Brightness : 0, seconds);
            if (draft.Profile >= 0)
                zonePreview.ShowFrame(previewLayers, draft.Brightness, seconds);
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
            if (font == Title || text == "Предпросмотр" || text == "Зоны на кольце · обе чашки") NocturneHelp.Mark(label);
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
        private static readonly RectangleF Ring = new RectangleF(-25, -39, 50, 78);
        private readonly int[] colors = new int[6];
        private readonly int[] demoScreen = { 0x86A2FF, 0xAE94FF, 0xE879AD, 0x6C98F1, 0x9C78FA, 0xF08686, 0x62DBC0, 0x6DB9F5, 0xFFAB76 };
        private readonly Func<int, int> demoColor;
        private int brightness, highlightedZones;

        internal event Action<int> ZoneClicked;

        internal int HighlightedZones
        {
            set { highlightedZones = value; Invalidate(); }
        }

        internal Color GetZoneColor(int zone)
        {
            return Color.FromArgb(unchecked((int)0xFF000000) | colors[zone]);
        }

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
            DrawCup(e.Graphics, false);
            DrawCup(e.Graphics, true);
        }

        private Matrix CupTransform(bool mirror)
        {
            float left = ZoneClicked == null ? .31f : .26f;
            var transform = new Matrix();
            transform.Translate(Width * (mirror ? 1 - left : left), Height / 2f);
            transform.Rotate(mirror ? 14 : -14);
            float scale = Math.Min(3f, Math.Min(Height / 106f, Width / (ZoneClicked == null ? 198f : 166f)));
            if (scale > 0) transform.Scale(mirror ? -scale : scale, scale);
            return transform;
        }

        private int FindZone(Point point)
        {
            using (var path = new GraphicsPath())
            using (var target = new Pen(Color.Black, 16))
            {
                for (int cup = 0; cup < 2; cup++)
                {
                    using (var transform = CupTransform(cup == 1))
                    {
                        transform.Invert();
                        var local = new[] { (PointF)point };
                        transform.TransformPoints(local);
                        for (int zone = 0; zone < colors.Length; zone++)
                        {
                            path.Reset();
                            path.AddArc(Ring, zone * 60 - 90, 58);
                            if (path.IsOutlineVisible(local[0], target)) return zone;
                        }
                    }
                }
            }
            return -1;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (ZoneClicked != null)
                Cursor = FindZone(e.Location) >= 0 ? Cursors.Hand : Cursors.Default;
        }

        protected override void OnMouseClick(MouseEventArgs e)
        {
            base.OnMouseClick(e);
            if (ZoneClicked == null || e.Button != MouseButtons.Left) return;
            int zone = FindZone(e.Location);
            if (zone >= 0) ZoneClicked(zone);
        }

        private void DrawCup(Graphics graphics, bool mirror)
        {
            GraphicsState state = graphics.Save();
            using (var transform = CupTransform(mirror))
                graphics.MultiplyTransform(transform);
            var cup = new RectangleF(-33, -47, 66, 94);
            using (var surface = new LinearGradientBrush(cup, Color.FromArgb(51, 58, 72), Color.FromArgb(20, 25, 34), 135))
                graphics.FillEllipse(surface, cup);
            using (var edge = new Pen(Color.FromArgb(65, 76, 94)))
                graphics.DrawEllipse(edge, cup);
            var outline = RectangleF.Inflate(Ring, 5, 5);
            for (int zone = 0; zone < colors.Length; zone++)
            {
                int rgb = LightingPatterns.Scale(colors[zone], brightness / 100.0);
                var color = Color.FromArgb(20 + (rgb >> 16) * 235 / 255,
                    24 + ((rgb >> 8) & 255) * 231 / 255, 31 + (rgb & 255) * 224 / 255);
                using (var halo = new Pen(Color.FromArgb(55, color), 7))
                    graphics.DrawArc(halo, Ring, zone * 60 - 90, 58);
                using (var line = new Pen(color, 2.7f))
                    graphics.DrawArc(line, Ring, zone * 60 - 90, 58);
                if ((highlightedZones & (1 << zone)) != 0)
                    using (var selected = new Pen(NocturneTheme.Accent, 1.6f) { DashStyle = DashStyle.Dash })
                        graphics.DrawArc(selected, outline, zone * 60 - 90, 58);
            }
            using (var center = new Pen(Color.FromArgb(52, 62, 78)))
                graphics.DrawEllipse(center, -13, -17, 26, 34);
            graphics.Restore(state);
        }
    }
}
