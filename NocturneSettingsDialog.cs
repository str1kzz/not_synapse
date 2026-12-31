using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.IO;
using System.Runtime.InteropServices;
using System.Security;
using System.Windows.Forms;

namespace BarracudaOverlay
{
    internal static class NocturneSettingsText
    {
        internal static void DrawText(Graphics graphics, string text, Font font, Rectangle bounds, Color color,
            TextFormatFlags flags)
        {
            graphics.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
            using (var format = new StringFormat())
            using (var brush = new SolidBrush(color))
            {
                format.Alignment = (flags & TextFormatFlags.HorizontalCenter) != 0 ? StringAlignment.Center :
                    (flags & TextFormatFlags.Right) != 0 ? StringAlignment.Far : StringAlignment.Near;
                format.LineAlignment = (flags & TextFormatFlags.VerticalCenter) != 0 ? StringAlignment.Center :
                    (flags & TextFormatFlags.Bottom) != 0 ? StringAlignment.Far : StringAlignment.Near;
                format.Trimming = (flags & TextFormatFlags.EndEllipsis) != 0 ?
                    StringTrimming.EllipsisCharacter : StringTrimming.None;
                format.FormatFlags = (flags & TextFormatFlags.WordBreak) != 0 ?
                    StringFormatFlags.LineLimit : StringFormatFlags.NoWrap;
                format.HotkeyPrefix = HotkeyPrefix.None;
                graphics.DrawString(text, font, brush, bounds, format);
            }
        }

        internal static Size MeasureText(string text, Font font, int width, bool wrap)
        {
            using (var bitmap = new Bitmap(1, 1))
            using (var graphics = Graphics.FromImage(bitmap))
            using (var format = new StringFormat())
            {
                format.FormatFlags = wrap ? StringFormatFlags.LineLimit : StringFormatFlags.NoWrap;
                return Size.Ceiling(graphics.MeasureString(text, font, width, format));
            }
        }

        internal static TextFormatFlags LabelFlags(ContentAlignment alignment, bool ellipsis)
        {
            TextFormatFlags flags = TextFormatFlags.NoPrefix | TextFormatFlags.WordBreak | TextFormatFlags.NoPadding;
            if (ellipsis)
                flags |= TextFormatFlags.EndEllipsis;
            if (alignment == ContentAlignment.TopCenter || alignment == ContentAlignment.MiddleCenter ||
                alignment == ContentAlignment.BottomCenter)
                flags |= TextFormatFlags.HorizontalCenter;
            else if (alignment == ContentAlignment.TopRight || alignment == ContentAlignment.MiddleRight ||
                alignment == ContentAlignment.BottomRight)
                flags |= TextFormatFlags.Right;
            if (alignment == ContentAlignment.MiddleLeft || alignment == ContentAlignment.MiddleCenter ||
                alignment == ContentAlignment.MiddleRight)
                flags |= TextFormatFlags.VerticalCenter;
            else if (alignment == ContentAlignment.BottomLeft || alignment == ContentAlignment.BottomCenter ||
                alignment == ContentAlignment.BottomRight)
                flags |= TextFormatFlags.Bottom;
            return flags;
        }
    }

    internal sealed class NocturneSettingsLabel : Label
    {
        internal static Size Measure(string text,Font font,int width,bool wrap)
        {
            var flags=NocturneSettingsText.LabelFlags(ContentAlignment.TopLeft,false);
            if(!wrap) flags=(flags & ~TextFormatFlags.WordBreak)|TextFormatFlags.SingleLine;
            return TextRenderer.MeasureText(text,font,new Size(Math.Max(1,width),Int32.MaxValue),flags);
        }

        internal NocturneSettingsLabel()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                ControlStyles.OptimizedDoubleBuffer | ControlStyles.SupportsTransparentBackColor |
                ControlStyles.ResizeRedraw, true);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaintBackground(e);
            var flags=NocturneSettingsText.LabelFlags(TextAlign,AutoEllipsis);
            if(Height<Font.Height*2) flags=(flags & ~TextFormatFlags.WordBreak)|TextFormatFlags.SingleLine;
            e.Graphics.TextRenderingHint=TextRenderingHint.ClearTypeGridFit;
            TextRenderer.DrawText(e.Graphics,Text,Font,ClientRectangle,ForeColor,flags);
        }
    }

    internal sealed class SettingsDialog : Form
    {
        private const int DesignWidth = 704;
        private const int DesignHeight = 682;
        private const int CaptionHeight = 75;
        private const int FooterHeight = 70;
        private const int SidebarWidth = 200;
        private const int ResizeBorder = 7;
        private const int ResizeCorner = 20;
        private const int PageWidth = DesignWidth - SidebarWidth - ResizeBorder;
        private const int PageHeight = DesignHeight - CaptionHeight - FooterHeight;
        private const int SizeMessage = 0x0005;
        private const int GetMinMaxInfoMessage = 0x0024;
        private const int WindowPositionChangedMessage = 0x0047;
        private const int NcCalcSizeMessage = 0x0083;
        private const int NcHitTestMessage = 0x0084;
        private const int NcActivateMessage = 0x0086;
        private const int ThickFrameStyle = 0x00040000;
        private const int SystemMenuStyle = 0x00080000;
        private const int MinimizeBoxStyle = 0x00020000;
        private const int MaximizeBoxStyle = 0x00010000;
        private const int CompositedStyle = 0x02000000;
        private const int ShowMaximized = 3;
        private const int ShowMinimized = 6;
        private const int ShowRestored = 9;
        private enum HitArea
        {
            Client = 1, Caption = 2, Left = 10, Right = 11, Top = 12, TopLeft = 13, TopRight = 14,
            Bottom = 15, BottomLeft = 16, BottomRight = 17
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct MinMaxInfo
        {
            internal Point Reserved, MaxSize, MaxPosition, MinTrackSize, MaxTrackSize;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct NativeRect
        {
            internal int Left, Top, Right, Bottom;
        }

        private static readonly Icon SettingsIcon = Icon.ExtractAssociatedIcon(typeof(SettingsDialog).Assembly.Location);
        private static readonly Color PageBack = Color.FromArgb(23, 27, 33);
        private static readonly Color SidebarBack = Color.FromArgb(22, 24, 29);
        private static readonly Font HeadingFont = new Font("Segoe UI Semibold", 26, FontStyle.Regular, GraphicsUnit.Pixel);
        private static readonly Font TitleFont = new Font("Segoe UI Semibold", 16, FontStyle.Regular, GraphicsUnit.Pixel);
        private static readonly Font BodyFont = new Font("Segoe UI Semibold", 15, FontStyle.Regular, GraphicsUnit.Pixel);
        private static readonly Font SecondaryFont = new Font("Segoe UI", 14, FontStyle.Regular, GraphicsUnit.Pixel);
        private static readonly Font SmallFont = new Font("Segoe UI", 14, FontStyle.Regular, GraphicsUnit.Pixel);
        private static readonly Font SmallBoldFont = new Font("Segoe UI Semibold", 13, FontStyle.Regular, GraphicsUnit.Pixel);

        private OverlaySettings current;
        private readonly Point currentLocation;
        private string shortcutWarning;
        private readonly Timer savedTimer = new Timer { Interval = 3000 };
        private readonly Timer draftTimer = new Timer { Interval = 250 };
        private readonly Func<OverlaySettings, string> apply;
        private readonly Action beginMove;
        private readonly AppUpdates updates;
        private readonly LightingControl lighting;
        private readonly WindowsStartupRegistration startupRegistration;
        private readonly string startupCommand = "\"" + Application.ExecutablePath + "\"";
        private string savedStartupCommand;
        private string draftStartupCommand;
        private bool startupAvailable;
        private NocturneSettingsCheckBox startupCheckBox;
        private NocturneDialogButton useCurrentCopy;
        private Label startupDetail;
        private readonly HotkeyBox hotkey = new HotkeyBox { AccessibleName = "Показать или скрыть оверлей" };
        private readonly HotkeyBox moveHotkey = new HotkeyBox { AccessibleName = "Переместить оверлей" };
        private readonly HotkeyBox modeHotkey = new HotkeyBox { AccessibleName = "Переключить режим оверлея" };
        private readonly HotkeyBox microphoneHotkey = new HotkeyBox { AccessibleName = "Включить / выключить микрофон" };
        private readonly NocturneSettingsComboBox disconnectAnimation = new NocturneSettingsComboBox { AccessibleName = "Анимация потери связи" };
        private readonly NocturneSettingsComboBox restoreAnimation = new NocturneSettingsComboBox { AccessibleName = "Анимация восстановления связи" };
        private readonly NocturneSettingsPreview preview = new NocturneSettingsPreview();
        private readonly NocturneSettingsCheckBox showDpi = new NocturneSettingsCheckBox();
        private readonly NocturneSettingsCheckBox overlayTopMost = new NocturneSettingsCheckBox();
        private readonly NocturneAudioSlider overlayTransparency = new NocturneAudioSlider(
            "Прозрачность оверлея", OverlaySettings.MaximumTransparency, NocturneTheme.Accent, rawPercent: true);
        private readonly NocturneSettingsAnimationPreview disconnectPreview = new NocturneSettingsAnimationPreview(false);
        private readonly NocturneSettingsAnimationPreview restorePreview = new NocturneSettingsAnimationPreview(true);
        private readonly NocturneDialogButton save = new NocturneDialogButton {
            Text = "Сохранить на ПК", Accent = true, Bounds = new Rectangle(588, 629, 94, 36), Font = BodyFont
        };
        private readonly NocturneDialogButton cancel = new NocturneDialogButton {
            Text = "Закрыть", Bounds = new Rectangle(486, 629, 90, 36), Font = BodyFont, DialogResult = DialogResult.Cancel
        };
        private readonly Label footerHelp = MakeLabel("Как смотреть подсказки", 22, 630, 225, 32, SmallFont, NocturneTheme.Muted);
        private readonly Label status = new NocturneSettingsLabel {
            AutoSize = false, BackColor = Color.Transparent, ForeColor = NocturneTheme.Muted,
            Font = BodyFont, TextAlign = ContentAlignment.MiddleLeft, Bounds = new Rectangle(22, 617, 452, 60),
            UseMnemonic = false
        };
        private readonly NocturneSettingsNavButton overlayTab = new NocturneSettingsNavButton {
            Text = "Оверлей", Icon = NocturneIcon.Overlay, Bounds = new Rectangle(12, 40, 176, 43)
        };
        private readonly NocturneSettingsNavButton trayTab = new NocturneSettingsNavButton {
            Text = "Трей", Icon = NocturneIcon.Tray, Bounds = new Rectangle(12, 88, 176, 43)
        };
        private readonly NocturneSettingsNavButton animationsTab = new NocturneSettingsNavButton {
            Text = "Анимации", Icon = NocturneIcon.Animation, Bounds = new Rectangle(12, 136, 176, 43)
        };
        private readonly NocturneSettingsNavButton hotkeysTab = new NocturneSettingsNavButton {
            Text = "Горячие клавиши", Icon = NocturneIcon.Keyboard, Bounds = new Rectangle(12, 184, 176, 43)
        };
        private readonly NocturneSettingsNavButton batteriesTab = new NocturneSettingsNavButton {
            Text = "Батареи", Icon = NocturneIcon.Power, Tag="прогноз заряд разряд время работы калибровка статистика сброс аккумулятор"
        };
        private readonly BatteryPage batteriesPage;
        private readonly SettingsGuidePage guidePage;
        internal void SelectBatteriesPage() { ShowPage(batteriesPage); sidebar.Reveal(batteriesTab); }
        internal void BindBatteries(BatteryForecast headset, BatteryForecast mouse,
            Func<BatteryStatus> headsetStatus,Func<BatteryStatus> mouseStatus,Func<bool> show,Action toggle,Action<bool> forecastReset)
        {
            preview.ReadRuntime=show;
            preview.Invalidate();
            batteriesPage.Bind(headset,mouse,headsetStatus,mouseStatus,show,toggle,forecastReset);
        }
        internal void RefreshRuntimePreview() { preview.Invalidate(); }
        private readonly NocturneSettingsNavButton mouseTab = new NocturneSettingsNavButton {
            Text = "Мышь", Icon = NocturneIcon.Mouse, Bounds = new Rectangle(12, 232, 176, 43),
            IsBeta = true, AccessibleName = "Мышь, бета"
        };
        private readonly NocturneSettingsNavButton updatesTab = new NocturneSettingsNavButton {
            Text = "Обновления", Icon = NocturneIcon.Replay, Bounds = new Rectangle(12, 232, 176, 43)
        };
        private readonly NocturneSettingsNavButton lightingTab = new NocturneSettingsNavButton {
            Text = "Подсветка", Icon = NocturneIcon.Star, Bounds = new Rectangle(12, 232, 176, 43),
            IsBeta = true, AccessibleName = "Подсветка, бета"
        };
        private readonly Label versionLabel = MakeLabel("Версия " + AppChangelog.CurrentVersion,
            21, 491, 100, 28, SmallFont, Color.FromArgb(152, 166, 178));
        private readonly NocturneSettingsIconButton versionHistory = new NocturneSettingsIconButton {
            Icon = NocturneIcon.Info, AccessibleName = "Открыть историю изменений, версия " + AppChangelog.CurrentVersion,
            Bounds = new Rectangle(119, 491, 28, 28)
        };
        private readonly NocturneTrayOption sharedTrayOption = new NocturneTrayOption(TrayIconMode.Shared);
        private readonly NocturneSettingsOption[] cornerButtons = new NocturneSettingsOption[4];
        private Panel overlayPage;
        private Panel trayPage;
        private TrayDesign trayAppearance;
        private Panel animationsPage;
        private Panel hotkeysPage;
        private NocturneUpdatePage updatesPage;
        private NocturneLightingPage lightingPage;
        private readonly HeadsetPage headsetPage;
        // The audio/device editors own their subscriptions and temporary resources only while open.
        private Panel headsetPanel;
        private int headsetRoute=-1;
        internal Func<int,Func<int,int>,Panel> CreateHeadsetPanel;
        internal HeadsetSessionHistory SessionHistory;
        internal Func<System.Threading.Tasks.Task<HeadsetSnapshot>> HeadsetCapture { set { headsetPage.ReadSample=value; } }
        internal Func<System.Threading.Tasks.Task<HeadsetSnapshot>> HeadsetClose { set { headsetPage.CloseAndRead=value; } }
        internal bool HeadsetLightDirty { get {return lightingPage!=null && lightingPage.HasChanges;} }
        internal void ReloadHeadsetLight() {if(lightingPage!=null && !lightingPage.HasChanges) lightingPage.ReloadSaved();}
        internal void RefreshHeadset() {headsetPage.RefreshSample();}
        internal void ObserveHeadset(BatteryStatus reading) {headsetPage.Observe(reading);}
        internal void AcceptHeadset(HeadsetSnapshot data) {headsetPage.Accept(data);}
        private readonly NocturneMousePage mousePage;
        private Panel cornerPanel;
        private Panel manualCard;
        private Panel startupCard;
        private Panel overlayPreviewCard, overlayPlacementCard, overlayBehaviorCard, overlayModeTrack;
        private Label overlayHeading, overlayPlacementHeading;
        private Label manualTitle;
        private Label manualDetail;
        private NocturneDialogButton move;
        private SettingsSidebar sidebar;
        private readonly NocturneDialogButton undoMouse = new NocturneDialogButton { Text="Отменить шаг", Font=BodyFont };
        private readonly NocturneDialogButton reviewMouse = new NocturneDialogButton { Text="Отменить всё", Font=BodyFont };
        private NocturneSettingsIconButton pin, minimize, maximize, close;
        private Panel activePage;
        private Size frameSize;
        private bool frameMaximized;
        private bool restorePending;
        private Action arrangeOverlay;
        private OverlayCorner selectedCorner;
        private bool manual;
        private bool ready;
        internal Func<Point> GetOverlayLocation { private get; set; }

        internal SettingsDialog(OverlaySettings current, Point currentLocation, string shortcutWarning,
            Func<OverlaySettings, string> apply, Action beginMove, AppUpdates updates, LightingControl lighting)
            : this(current, currentLocation, shortcutWarning, apply, beginMove, updates, lighting,
                new WindowsStartupRegistration()) { }

        internal SettingsDialog(OverlaySettings current, Point currentLocation, string shortcutWarning,
            Func<OverlaySettings, string> apply, Action beginMove, AppUpdates updates, LightingControl lighting,
            WindowsStartupRegistration startupRegistration)
        {
            this.current = current;
            this.currentLocation = currentLocation;
            this.shortcutWarning = shortcutWarning;
            this.apply = apply;
            this.beginMove = beginMove;
            this.updates = updates;
            this.lighting = lighting;
            this.startupRegistration = startupRegistration;
            selectedCorner = current.Corner;
            manual = current.CustomPosition.HasValue;

            Text = "Настройки оверлея";
            AccessibleName = "Настройки оверлея";
            AutoScaleDimensions = new SizeF(96, 96);
            NocturneHelp.Install(this);
            AutoScaleMode = AutoScaleMode.Dpi;
            StartPosition = FormStartPosition.CenterScreen;
            FormBorderStyle = FormBorderStyle.None;
            Icon = SettingsIcon;
            ShowInTaskbar = true;
            BackColor = Color.FromArgb(20, 23, 29);
            Size = new Size(1260, 900);
            DoubleBuffered = true;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);

            BuildCaption();
            BuildSidebar();
            BuildOverlayPage();
            NocturneHelp.Mark(overlayTopMost,28);
            NocturneHelp.Mark(showDpi,28);
            NocturneHelp.Bind(startupCheckBox,() => startupAvailable ? HelpTopics.Get("Добавить в автозагрузку") :
                HelpTopics.Locked("Автозагрузка", "Не удалось прочитать параметры запуска.",
                    "Проверьте раздел «Автозагрузка» в Windows."));
            NocturneHelp.Mark(startupCheckBox,28);
            NocturneHelp.Bind(versionHistory,() => new HelpTopic("История изменений",
                "Peripheral Battery Overlay · " + AppChangelog.CurrentVersion + " · " + AppChangelog.CurrentDate,
                "Нажмите, чтобы посмотреть изменения по версиям."));
            BuildTrayPage();
            BuildAnimationsPage();
            BuildHotkeysPage();
            mousePage = new NocturneMousePage(ScaleLength, UpdateStatus) { Bounds = InitialPageBounds, Visible = false };
            Controls.Add(mousePage);
            mousePage.CommitSettings=()=>ApplyCurrent(true);
            mousePage.ResumeProfiles=()=>{ if(MouseProfilesSaved!=null) MouseProfilesSaved(); };
            mousePage.ReviewRequested=compare=>ReviewMouse(compare);
            mousePage.ArrangeContent = BindResponsiveLayout(mousePage, mousePage.Arrange);
            headsetPage=new HeadsetPage(ScaleLength,sidebar.OpenAudioRoute,lighting!=null)
                { Bounds=InitialPageBounds, Visible=false };
            headsetPage.OpenBatteryStats=OpenHeadsetStats;
            headsetPage.CloseSynapseAtStartup=current.CloseSynapseAtStartup;
            headsetPage.StartupChanged=UpdateStatus;
            Controls.Add(headsetPage);
            headsetPage.ArrangeContent=BindResponsiveLayout(headsetPage,headsetPage.Arrange);
            batteriesPage=new BatteryPage(ScaleLength) { Bounds=InitialPageBounds, Visible=false };
            Controls.Add(batteriesPage);
            batteriesPage.ArrangeContent=BindResponsiveLayout(batteriesPage,batteriesPage.Arrange);
            guidePage=new SettingsGuidePage(ScaleLength,sidebar.FocusSearch,SelectBatteriesPage,
                sidebar.OpenMouseMemory,()=>sidebar.OpenAudioRoute(6)) { Bounds=InitialPageBounds, Visible=false };
            Controls.Add(guidePage);
            BindResponsiveLayout(guidePage,guidePage.Arrange);
            mousePage.SectionChanged+=delegate(int section) {
                if (activePage==mousePage) sidebar.SelectPage(true,false,section);
            };
            FormClosing += delegate(object sender, FormClosingEventArgs e)
            {
                if (e.CloseReason != CloseReason.UserClosing) return;
                if (MouseWriteTask != null && !MouseWriteTask.IsCompleted) {e.Cancel=true;return;}
                if (!CanLeaveHeadsetPanel()) {e.Cancel=true;return;}
                mousePage.CommitEditors();
                if(!HasUnsavedChanges) return;
                var answer=MouseDraftDialog.ConfirmExit(this,ScaleLength(100)/100f);
                if(answer==DialogResult.No) return;
                e.Cancel=true;
                if(answer==DialogResult.Yes) BeginInvoke(new Action(delegate {
                    if(mousePage.HasChanges) { ReviewMouse(false,true); return; }
                    save.PerformClick();
                    if(!HasUnsavedChanges && String.IsNullOrEmpty(shortcutWarning)) Close();
                }));
            };
            if (lighting != null)
            {
                lightingPage = new NocturneLightingPage(lighting) { Bounds = InitialPageBounds, Visible = false };
                lightingPage.Changed += UpdateStatus;
                Controls.Add(lightingPage);
            }
            if (updates != null)
            {
                updatesPage = new NocturneUpdatePage(updates) { Bounds = InitialPageBounds, Visible = false };
                Controls.Add(updatesPage);
                updates.Changed += UpdateNavigation;
                UpdateNavigation();
            }
            Controls.Add(status);
            Controls.Add(footerHelp);
            NocturneHelp.Mark(footerHelp);
            footerHelp.Cursor=Cursors.Hand;
            footerHelp.Click+=delegate {ShowPage(guidePage);};
            status.Visible = false;
            status.TextChanged += delegate
            {
                bool empty = String.IsNullOrEmpty(status.Text);
                status.Visible = !empty;
                footerHelp.Visible = empty;
                Invalidate(status.Bounds);
            };
            Controls.Add(undoMouse);
            Controls.Add(reviewMouse);
            NocturneHelp.Bind(undoMouse,()=>new HelpTopic("Отменить шаг","Возвращает предыдущее состояние черновика мыши.","Настройки в устройстве останутся прежними."));
            NocturneHelp.Bind(reviewMouse,()=>new HelpTopic("Сбросить правки","Отменяет все несохранённые правки мыши во всех разделах.","Записанные параметры не меняются."));
            undoMouse.Click+=delegate { mousePage.UndoDraft(); };
            reviewMouse.Click+=delegate {
                if(MessageBox.Show(this,"Отменить все несохранённые изменения мыши?","Черновик мыши",
                    MessageBoxButtons.YesNo,MessageBoxIcon.Question,MessageBoxDefaultButton.Button2)==DialogResult.Yes)
                    mousePage.DiscardMouse();
            };
            Controls.Add(cancel);
            Controls.Add(save);
            NocturneHelp.Bind(cancel,()=>new HelpTopic("Закрыть","Закрыть настройки.","При наличии несохранённых изменений появится вопрос."));
            NocturneHelp.Bind(save,() => mousePage.WaitingForDevice && !mousePage.CanSync && !mousePage.HasChanges && !save.Enabled ?
                HelpTopics.Locked("Сверить","Для записи нужен приёмник 2,4 ГГц.","Отключите кабель и закройте Synapse.") : save.Enabled ? (mousePage.HasChanges || mousePage.WaitingForDevice
                ? new HelpTopic("Проверка изменений","Сравните настройки ПК и активного слота перед записью.",
                    "Можно сохранить только на ПК. Автоматической записи после подключения нет.") : HelpTopics.Get("Сохранить")) :
                HelpTopics.Locked("Сохранить","Все изменения уже сохранены.","Кнопка станет доступна, когда вы измените настройки."));
            AcceptButton = save;
            CancelButton = cancel;

            hotkey.Hotkey = current.Hotkey;
            moveHotkey.Hotkey = current.MoveHotkey;
            modeHotkey.Hotkey = current.ModeHotkey;
            microphoneHotkey.Hotkey = current.MicrophoneHotkey;
            hotkey.HotkeyChanged += delegate { UpdateStatus(); };
            moveHotkey.HotkeyChanged += delegate { UpdateStatus(); };
            modeHotkey.HotkeyChanged += delegate { UpdateStatus(); };
            microphoneHotkey.HotkeyChanged += delegate { UpdateStatus(); };
            cancel.Click += delegate { Close(); };
            // Wait for a drag or a series of keystrokes to settle before comparing profiles.
            draftTimer.Tick += delegate
            {
                draftTimer.Stop();
                UpdateDraftSummary();
            };
            savedTimer.Tick += delegate
            {
                savedTimer.Stop();
                status.Text = "";
            };
            save.Click += delegate
            {
                if(reviewing || MouseWriteTask!=null) return;
                mousePage.CommitEditors();
                if(mousePage.HasChanges || mousePage.WaitingForDevice && !HasUnsavedChanges)
                {
                    ReviewMouse(false);
                    return;
                }
                mousePage.SaveNotice=null;
                if (!ApplyCurrent(true))
                    return;
                UpdateStatus();
                save.Enabled = false;
                status.ForeColor = NocturneTheme.Accent;
                status.Text = "✓  Настройки сохранены";
                savedTimer.Start();
            };

            ready = true;
            SetPositionMode(manual);
            SetCorner(selectedCorner);
            ShowPage(overlayPage);
            UpdateStatus();
            if (!String.IsNullOrEmpty(shortcutWarning))
                ShowPage(hotkeysPage);
        }

        public void CaptureRegisteredShortcut(Keys shortcut)
        {
            if (hotkey.Focused)
                hotkey.Record(shortcut);
            else if (moveHotkey.Focused)
                moveHotkey.Record(shortcut);
            else if (modeHotkey.Focused)
                modeHotkey.Record(shortcut);
            else if (microphoneHotkey.Focused)
                microphoneHotkey.Record(shortcut);
        }

        internal void SelectUpdatesPage()
        {
            if (updatesPage != null && activePage != updatesPage)
                ShowPage(updatesPage);
        }

        internal void ActivateFromTray()
        {
            if (WindowState == FormWindowState.Minimized)
                ShowWindow(Handle, ShowRestored);
            Activate();
        }

        [DllImport("user32.dll")]
        private static extern bool ShowWindow(IntPtr window, int command);

        [DllImport("user32.dll")]
        private static extern bool GetWindowRect(IntPtr window, out NativeRect rect);

        [DllImport("user32.dll")]
        private static extern bool IsZoomed(IntPtr window);

        [DllImport("user32.dll")]
        private static extern bool IsIconic(IntPtr window);

        private void BuildCaption()
        {
            pin = AddCaptionButton(545, NocturneIcon.Pin, "Закрепить окно настроек поверх всех окон", delegate
            {
                TopMost = !TopMost;
                pin.Icon = TopMost ? NocturneIcon.Pinned : NocturneIcon.Pin;
                pin.AccessibleName = TopMost ? "Открепить окно настроек" : "Закрепить окно настроек поверх всех окон";
                pin.Invalidate();
            });
            minimize = AddCaptionButton(580, NocturneIcon.Minimize, "Свернуть настройки",
                delegate { ShowWindow(Handle, ShowMinimized); });
            maximize = AddCaptionButton(615, NocturneIcon.Maximize, "Развернуть настройки", delegate
            {
                ShowWindow(Handle, WindowState == FormWindowState.Maximized ? ShowRestored : ShowMaximized);
            });
            close = AddCaptionButton(650, NocturneIcon.Close, "Закрыть настройки", Close);
        }

        private NocturneSettingsIconButton AddCaptionButton(int x, NocturneIcon icon, string label, Action click)
        {
            var button = new NocturneSettingsIconButton {
                Icon = icon, AccessibleName = label, Bounds = new Rectangle(x, 21, 32, 32)
            };
            button.Click += delegate { click(); };
            Controls.Add(button);
            return button;
        }

        private void BuildSidebar()
        {
            NocturneHelp.Bind(batteriesTab,()=>new HelpTopic("Батареи","Оценка времени работы и зарядки мыши и гарнитуры.",
                "Откройте расчёт, посмотрите историю или сбросьте одну из четырёх серий."));
            sidebar = new SettingsSidebar(ScaleLength,new[]{overlayTab,trayTab,animationsTab,hotkeysTab,batteriesTab},
                mouseTab,lighting==null ? null : lightingTab,updates==null ? null : updatesTab,versionLabel,versionHistory)
                { Font=SmallFont };
            sidebar.SetBounds(ResizeBorder,CaptionHeight,SidebarWidth-ResizeBorder,PageHeight);
            sidebar.HeadsetStatus=()=>ReadHeadsetStatus==null?null:ReadHeadsetStatus();
            sidebar.HeadsetSelected=ShowHeadsetPage;
            sidebar.MouseSelected=section=>{
                if(mousePage.WriteTask!=null || !ReleaseHeadsetPanel()) return;
                mousePage.NavigateSection(section);
                ShowPage(mousePage);
            };
            sidebar.HelpSelected=delegate { ShowPage(guidePage); };
            overlayTab.Click += delegate { ShowPage(overlayPage); };
            trayTab.Click += delegate { ShowPage(trayPage); };
            animationsTab.Click += delegate { ShowPage(animationsPage); };
            hotkeysTab.Click += delegate { ShowPage(hotkeysPage); };
            batteriesTab.Click += delegate { SelectBatteriesPage(); };
            lightingTab.Click += delegate { ShowPage(lightingPage); };
            updatesTab.Click += delegate { ShowPage(updatesPage); };
            versionHistory.Click += delegate {
                using (var dialog = new NocturneChangelogDialog()) dialog.ShowDialog(this);
            };
            Controls.Add(sidebar);
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            bool recording=hotkey.IsRecording || moveHotkey.IsRecording || modeHotkey.IsRecording || microphoneHotkey.IsRecording;
            if(!reviewing && !recording)
            {
                if(keyData==Keys.F1) {ShowPage(guidePage);return true;}
                if((keyData==Keys.PageUp || keyData==Keys.PageDown) && activePage!=null && !sidebar.Search.Focused)
                {
                    var target=activePage;
                    if(activePage==lightingPage)
                        foreach(Control c in activePage.Controls)
                            if(c is NocturneResponsiveScrollPanel) target=(Panel)c;
                    if(target.VerticalScroll.Visible)
                    {
                        int step=Math.Max(1,target.ClientSize.Height-ScaleLength(40));
                        int y=-target.AutoScrollPosition.Y+(keyData==Keys.PageUp?-step:step);
                        target.AutoScrollPosition=new Point(0,Math.Max(0,y));
                        return true;
                    }
                }
                if(keyData==(Keys.Control|Keys.S))
                {
                    mousePage.CommitEditors();
                    if(save.Enabled) save.PerformClick();
                    return true;
                }
                if(keyData==(Keys.Control|Keys.Z) && activePage==mousePage && !sidebar.Search.Focused)
                {
                    mousePage.CommitEditors();
                    mousePage.UndoDraft();
                    return true;
                }
            }
            if (keyData==(Keys.Control|Keys.K) && !reviewing && !recording)
            {
                sidebar.FocusSearch();
                return true;
            }
            return base.ProcessCmdKey(ref msg,keyData);
        }

        private void BuildOverlayPage()
        {
            overlayPage = MakePage();
            overlayHeading = AddPageHeading(overlayPage, "Оверлей");
            overlayPreviewCard = AddPageCard(overlayPage);
            overlayPlacementCard = AddPageCard(overlayPage);
            overlayBehaviorCard = AddPageCard(overlayPage);
            overlayTopMost.Text = "Оверлей поверх всех окон";
            overlayTopMost.Font = BodyFont;
            overlayTopMost.Checked = current.OverlayTopMost;
            overlayTopMost.Bounds = new Rectangle(25, 79, 470, 30);
            overlayTopMost.CheckedChanged += delegate { UpdateStatus(); };
            overlayBehaviorCard.Controls.Add(overlayTopMost);
            showDpi.Text = "Показывать DPI мыши";
            showDpi.Font = BodyFont;
            showDpi.Checked = current.ShowDpi;
            preview.ShowDpi = current.ShowDpi;
            preview.ReadRuntime=()=>current.ShowRuntime;
            showDpi.CheckedChanged += delegate { preview.ShowDpi = showDpi.Checked; UpdateStatus(); };
            overlayBehaviorCard.Controls.Add(showDpi);

            preview.Bounds = new Rectangle(25, 116, 470, 158);
            preview.Corner = selectedCorner;
            preview.Transparency = current.OverlayTransparency;
            overlayPreviewCard.Controls.Add(preview);

            overlayTransparency.Bounds = new Rectangle(25, 282, 470, 49);
            overlayTransparency.BackColor = Color.FromArgb(28, 33, 39);
            overlayTransparency.SetReading(current.OverlayTransparency);
            Action<int> previewTransparency = value => { preview.Transparency = value; UpdateStatus(); };
            overlayTransparency.ThumbMoved += previewTransparency;
            overlayTransparency.UserChanged += previewTransparency;
            overlayPreviewCard.Controls.Add(overlayTransparency);
            overlayPlacementHeading = AddPageHeading(overlayPlacementCard, "Положение на экране", BodyFont);

            var modeTrack = new NocturneSettingsCard {
                Bounds = new Rectangle(0, 0, 470, 43), Radius = 11, Dark = true
            };
            var cornerMode = new NocturneSettingsOption {
                Text = "По углу экрана", Segment = true, Bounds = new Rectangle(4, 4, 229, 35),
                AccessibleName = "Расположить по углу экрана"
            };
            var manualMode = new NocturneSettingsOption {
                Text = "Вручную", Segment = true, Bounds = new Rectangle(237, 4, 229, 35),
                AccessibleName = "Задать положение вручную"
            };
            cornerMode.Click += delegate { SetPositionMode(false); UpdateStatus(); };
            manualMode.Click += delegate { SetPositionMode(true); UpdateStatus(); };
            modeTrack.Controls.Add(cornerMode);
            modeTrack.Controls.Add(manualMode);
            modeTrack.SizeChanged += delegate { ArrangePair(modeTrack, cornerMode, manualMode, 4, 4); };
            overlayModeTrack = modeTrack;
            overlayPlacementCard.Controls.Add(overlayModeTrack);

            cornerPanel = new Panel { Bounds = new Rectangle(0, 0, 470, 86), BackColor = Color.Transparent };
            OverlayCorner[] corners = { OverlayCorner.TopLeft, OverlayCorner.TopRight, OverlayCorner.BottomLeft, OverlayCorner.BottomRight };
            string[] names = { "Слева вверху", "Справа вверху", "Слева внизу", "Справа внизу" };
            for (int index = 0; index < corners.Length; index++)
            {
                OverlayCorner corner = corners[index];
                var button = new NocturneSettingsOption {
                    Text = names[index], Corner = corner, Selected = corner == selectedCorner,
                    Bounds = new Rectangle(index % 2 == 0 ? 0 : 239, index < 2 ? 0 : 45, 231, 39),
                    AccessibleName = names[index], AccessibleRole = AccessibleRole.RadioButton
                };
                button.Click += delegate { SetPositionMode(false); SetCorner(corner); UpdateStatus(); };
                cornerButtons[index] = button;
                cornerPanel.Controls.Add(button);
            }
            cornerPanel.SizeChanged += delegate
            {
                ArrangePair(cornerPanel, cornerButtons[0], cornerButtons[1], 0, 8);
                ArrangePair(cornerPanel, cornerButtons[2], cornerButtons[3], 0, 8);
            };
            overlayPlacementCard.Controls.Add(cornerPanel);

            manualCard = new NocturneSettingsCard { Bounds = new Rectangle(0, 0, 470, 102), Radius = 8, Dark = true };
            manualCard.Controls.Add(new NocturneSettingsGlyph {
                Icon = NocturneIcon.Move, ForeColor = NocturneTheme.Accent, Bounds = new Rectangle(14, 17, 24, 24)
            });
            manualTitle = MakeLabel("Свободное положение", 50, 11, 280, 24, BodyFont, NocturneTheme.Ink);
            manualDetail = MakeLabel("Перетащите панель в нужное место.\nКоординаты сохранятся после завершения.",
                50, 36, 292, 46, SmallFont, NocturneTheme.Muted);
            manualCard.Controls.Add(manualTitle);
            manualCard.Controls.Add(manualDetail);
            move = new NocturneDialogButton {
                Text = "Переместить", Bounds = new Rectangle(354, 33, 100, 36), Font = BodyFont,
                AccessibleName = "Сохранить и переместить оверлей"
            };
            move.Click += delegate
            {
                if (!ApplyCurrent())
                    return;
                DialogResult = DialogResult.OK;
                Close();
                if (IsDisposed && beginMove != null)
                    beginMove();
            };
            manualCard.Controls.Add(move);
            overlayPlacementCard.Controls.Add(manualCard);
            BuildStartupCard();
            arrangeOverlay = BindResponsiveLayout(overlayPage, ArrangeOverlayContent);
            Controls.Add(overlayPage);

            overlayPage.Tag = new[] { cornerMode, manualMode };
        }

        private void BuildStartupCard()
        {
            startupCard = new NocturneSettingsCard { Bounds = new Rectangle(0, 0, 470, 72) };
            startupCheckBox = new NocturneSettingsCheckBox {
                Text = "Добавить в автозагрузку", Font = BodyFont,
                Bounds = new Rectangle(12, 8, 278, 30), AutoCheck = false
            };
            startupDetail = MakeLabel("", 40, 35, 415, 28, SecondaryFont, NocturneTheme.Muted);
            useCurrentCopy = new NocturneDialogButton {
                Text = "Выбрать эту копию", Font = SmallBoldFont,
                Bounds = new Rectangle(305, 8, 151, 29)
            };
            startupCheckBox.Click += delegate
            {
                draftStartupCommand = startupCheckBox.Checked ? null : savedStartupCommand ?? startupCommand;
                UpdateStartupCard();
                UpdateStatus();
            };
            useCurrentCopy.Click += delegate
            {
                draftStartupCommand = startupCommand;
                UpdateStartupCard();
                startupCheckBox.Focus();
                UpdateStatus();
            };
            startupCard.Controls.Add(startupCheckBox);
            startupCard.Controls.Add(startupDetail);
            startupCard.Controls.Add(useCurrentCopy);
            overlayPage.Controls.Add(startupCard);
            ReadStartupRegistration();
        }

        private int ArrangeOverlayContent(int width, bool wide)
        {
            int margin = ScaleLength(24), gap = ScaleLength(12), top = ScaleLength(62);
            int leftWidth = wide ? (width - gap) * 55 / 100 : width;
            int previewWidth = leftWidth - 2 * gap;
            overlayHeading.SetBounds(margin, ScaleLength(17), width, ScaleLength(33));
            preview.SetBounds(gap, gap, previewWidth, Math.Min(ScaleLength(350), previewWidth * 9 / 16));
            overlayTransparency.SetBounds(gap, preview.Bottom + gap, previewWidth, ScaleLength(49));
            overlayPreviewCard.SetBounds(margin, top, leftWidth, overlayTransparency.Bottom + gap);

            int right = wide ? overlayPreviewCard.Right + gap : margin;
            int rightWidth = wide ? width - leftWidth - gap : width;
            int rightTop = wide ? top : overlayPreviewCard.Bottom + gap;
            int inner = rightWidth - 2 * gap;
            overlayPlacementHeading.SetBounds(gap, ScaleLength(8), inner, ScaleLength(27));
            overlayModeTrack.SetBounds(gap, ScaleLength(38), inner, ScaleLength(43));
            cornerPanel.SetBounds(gap, overlayModeTrack.Bottom + gap, inner, ScaleLength(86));
            manualCard.SetBounds(gap, cornerPanel.Top, inner, ScaleLength(110));
            if (manual)
            {
                int textLeft = ScaleLength(50);
                int textWidth = Math.Max(1, inner - textLeft - gap);
                int titleHeight = NocturneSettingsText.MeasureText(manualTitle.Text, manualTitle.Font, textWidth, true).Height;
                manualTitle.SetBounds(textLeft, ScaleLength(10), textWidth, Math.Max(ScaleLength(24), titleHeight));
                manualDetail.SetBounds(textLeft, manualTitle.Bottom, textWidth, Math.Max(ScaleLength(40),
                    NocturneSettingsText.MeasureText(manualDetail.Text, manualDetail.Font, textWidth, true).Height + ScaleLength(4)));
                Size caption = TextRenderer.MeasureText(move.Text, move.Font);
                int buttonWidth = Math.Min(inner - 2 * gap, Math.Max(ScaleLength(110), caption.Width + gap));
                move.SetBounds(inner - gap - buttonWidth, manualDetail.Bottom + ScaleLength(5),
                    buttonWidth, Math.Max(ScaleLength(34), caption.Height + ScaleLength(6)));
                manualCard.Height = move.Bottom + gap;
            }
            overlayPlacementCard.SetBounds(right, rightTop, rightWidth, (manual ? manualCard.Bottom : cornerPanel.Bottom) + gap);
            overlayTopMost.SetBounds(gap, ScaleLength(8), inner, ScaleLength(32));
            showDpi.SetBounds(gap, overlayTopMost.Bottom, inner, ScaleLength(32));
            overlayBehaviorCard.SetBounds(right, overlayPlacementCard.Bottom + gap, rightWidth, ScaleLength(80));
            startupCard.SetBounds(right, overlayBehaviorCard.Bottom + gap, rightWidth, startupCard.Height);
            ArrangeStartupCard();
            return Math.Max(overlayPreviewCard.Bottom, startupCard.Bottom);
        }

        private void ArrangeStartupCard()
        {
            Size checkText = NocturneSettingsText.MeasureText(startupCheckBox.Text, startupCheckBox.Font, 4096, false);
            int checkHeight = Math.Max(ScaleLength(30), checkText.Height + ScaleLength(8));
            Size copyText = NocturneSettingsText.MeasureText(useCurrentCopy.Text, useCurrentCopy.Font, 4096, false);
            useCurrentCopy.Size = new Size(Math.Max(ScaleLength(151), copyText.Width + ScaleLength(16)),
                Math.Max(ScaleLength(29), copyText.Height + ScaleLength(8)));
            int copyLeft = startupCard.Width - ScaleLength(14) - useCurrentCopy.Width;
            bool stackCopy = useCurrentCopy.Visible && checkText.Width + ScaleLength(40) >
                copyLeft - ScaleLength(24);
            int checkRight = useCurrentCopy.Visible && !stackCopy ? copyLeft - ScaleLength(12) :
                startupCard.Width - ScaleLength(12);
            startupCheckBox.SetBounds(ScaleLength(12), ScaleLength(8),
                Math.Max(ScaleLength(40), checkRight - ScaleLength(12)), checkHeight);
            useCurrentCopy.Location = new Point(copyLeft, stackCopy ? startupCheckBox.Bottom + ScaleLength(4) :
                ScaleLength(8));
            int detailTop = stackCopy ? useCurrentCopy.Bottom + ScaleLength(4) :
                startupCheckBox.Bottom - ScaleLength(3);

            int detailWidth = Math.Max(ScaleLength(80), startupCard.Width - ScaleLength(55));
            int detailHeight = Math.Max(ScaleLength(28), NocturneSettingsText.MeasureText(startupDetail.Text,
                startupDetail.Font, detailWidth, true).Height + ScaleLength(4));
            startupDetail.SetBounds(ScaleLength(40), detailTop, detailWidth, detailHeight);
            startupCard.Height = Math.Max(ScaleLength(72), startupDetail.Bottom + ScaleLength(9));
        }

        private void ReadStartupRegistration()
        {
            startupAvailable = false;
            try
            {
                draftStartupCommand = savedStartupCommand = startupRegistration.Read();
                startupAvailable = true;
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            catch (SecurityException) { }
            UpdateStartupCard();
        }

        private void UpdateStartupCard()
        {
            bool anotherCopy = draftStartupCommand != null &&
                !String.Equals(draftStartupCommand, startupCommand, StringComparison.OrdinalIgnoreCase);
            startupCheckBox.Enabled = startupAvailable;
            startupCheckBox.Checked = startupAvailable && draftStartupCommand != null;
            useCurrentCopy.Visible = startupAvailable && anotherCopy;
            if (!startupAvailable)
                startupDetail.Text = "Не удалось прочитать параметры автозагрузки Windows.";
            else if (anotherCopy)
                startupDetail.Text = "В автозагрузке указана другая копия программы.";
            else if (draftStartupCommand != null)
                startupDetail.Text = "Запуском управляет раздел «Автозагрузка» в Windows.";
            else
                startupDetail.Text = "После входа в вашу учётную запись Windows.";
            if (arrangeOverlay != null) arrangeOverlay();
        }

        private string SaveStartupRegistration()
        {
            if (!HasStartupChanges)
                return null;
            if (draftStartupCommand != null && draftStartupCommand.Length > 260)
                return "Путь к EXE слишком длинный. Переместите файл в другую папку.";
            try
            {
                if (!startupRegistration.TrySave(savedStartupCommand, draftStartupCommand))
                {
                    ReadStartupRegistration();
                    save.Enabled = HasUnsavedChanges;
                    return "Автозагрузка изменилась. Проверьте текущий выбор.";
                }
                savedStartupCommand = draftStartupCommand;
                return null;
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            catch (SecurityException) { }
            return "Не удалось изменить автозагрузку Windows.";
        }

        private void BuildTrayPage()
        {
            trayPage = MakePage();
            trayPage.AccessibleName = "Трей";
            var title = AddPageHeading(trayPage, "Трей");
            var modeCard = AddPageCard(trayPage);
            var designCard = AddPageCard(trayPage);
            var previewCard = AddPageCard(trayPage);
            var modeHeading = AddPageHeading(modeCard, "Значки на панели задач", BodyFont);
            var designHeading = AddPageHeading(designCard, "Оформление значков", BodyFont);
            var previewHeading = AddPageHeading(previewCard, "Предпросмотр трея", BodyFont);
            var trayPreview = new NocturneTrayPreview();
            previewCard.Controls.Add(trayPreview);
            var previewMenu = new NocturneSettingsCard { Dark = true, Radius = 8, Visible = false };
            previewCard.Controls.Add(previewMenu);
            var headsetReading = AddPageHeading(previewMenu, "Razer Barracuda X Chroma   57%", SmallFont);
            var mouseReading = AddPageHeading(previewMenu, "Мышь   76%", SmallFont);
            var menuButton = new NocturneDialogButton { Text = "Показать меню трея", Font = SmallBoldFont };
            previewCard.Controls.Add(menuButton);
            bool menuOpen = false;

            var separate = new NocturneTrayOption(TrayIconMode.Separate) {
                Text = "Два значка с зарядом", Bounds = new Rectangle(25, 88, 470, 55),
                Font = BodyFont, TabIndex = 0, Checked = current.TrayMode == TrayIconMode.Separate
            };
            sharedTrayOption.Text = "Один общий без заряда";
            sharedTrayOption.Bounds = new Rectangle(25, 151, 470, 55);
            sharedTrayOption.Font = BodyFont;
            sharedTrayOption.TabIndex = 1;
            sharedTrayOption.Checked = current.TrayMode == TrayIconMode.Shared;
            Action updatePreview = () => trayPreview.UpdateIcons(sharedTrayOption.Checked, trayAppearance);
            sharedTrayOption.CheckedChanged += delegate { updatePreview(); UpdateStatus(); };
            modeCard.Controls.Add(separate);
            modeCard.Controls.Add(sharedTrayOption);
            trayAppearance = current.TrayAppearance;
            var designs = new[] { TrayDesign.Classic, TrayDesign.Windows11, TrayDesign.Battery };
            var labels = new[] { "Старый дизайн", "Windows 11", "Аккумулятор" };
            var buttons = new NocturneSettingsOption[designs.Length];
            for (int i = 0; i < buttons.Length; i++)
            {
                TrayDesign design = designs[i];
                var button = new NocturneSettingsOption {
                    Text = labels[i], Segment = true, Selected = design == trayAppearance,
                    Bounds = new Rectangle(25 + i * 154, 253, 146, 34), TabIndex = i + 2
                };
                button.Click += delegate
                {
                    trayAppearance = design;
                    foreach (NocturneSettingsOption option in buttons)
                        option.Selected = option == button;
                    updatePreview();
                    UpdateStatus();
                };
                buttons[i] = button;
                designCard.Controls.Add(button);
            }
            updatePreview();
            Action arrange = BindResponsiveLayout(trayPage, (width, wide) =>
            {
                int margin = ScaleLength(24), gap = ScaleLength(12), top = ScaleLength(62);
                int settingsWidth = wide ? (width - gap) / 2 : width;
                int inner = settingsWidth - 2 * gap;
                title.SetBounds(margin, ScaleLength(17), width, ScaleLength(33));
                modeHeading.SetBounds(gap, ScaleLength(8), inner, ScaleLength(25));
                separate.SetBounds(gap, ScaleLength(40), inner, ScaleLength(55));
                sharedTrayOption.SetBounds(gap, separate.Bottom + ScaleLength(6), inner, ScaleLength(55));
                modeCard.SetBounds(margin, top, settingsWidth, sharedTrayOption.Bottom + gap);
                designHeading.SetBounds(gap, ScaleLength(8), inner, ScaleLength(25));
                int optionGap = ScaleLength(5), optionWidth = (inner - 2 * optionGap) / 3;
                bool row = optionWidth >= ScaleLength(102);
                for (int i = 0; i < buttons.Length; i++)
                    buttons[i].SetBounds(row ? gap + i * (optionWidth + optionGap) : gap,
                        ScaleLength(39) + (row ? 0 : i * ScaleLength(39)), row ? optionWidth : inner, ScaleLength(34));
                designCard.SetBounds(margin, modeCard.Bottom + gap, settingsWidth, buttons[2].Bottom + gap);

                int previewWidth = wide ? width - settingsWidth - gap : width;
                int previewInner = previewWidth - 2 * gap;
                previewHeading.SetBounds(gap, ScaleLength(8), previewInner, ScaleLength(25));
                trayPreview.SetBounds(gap, ScaleLength(39), previewInner, Math.Min(ScaleLength(185), previewInner / 2));
                menuButton.SetBounds(gap, trayPreview.Bottom + ScaleLength(8), Math.Min(previewInner, ScaleLength(195)), ScaleLength(32));
                previewMenu.SetBounds(gap, menuButton.Bottom + ScaleLength(8), previewInner, ScaleLength(67));
                headsetReading.SetBounds(gap, ScaleLength(5), previewInner - 2 * gap, ScaleLength(27));
                mouseReading.SetBounds(gap, headsetReading.Bottom, previewInner - 2 * gap, ScaleLength(27));
                int previewBottom = menuOpen ? previewMenu.Bottom : menuButton.Bottom;
                previewCard.SetBounds(wide ? modeCard.Right + gap : margin, wide ? top : designCard.Bottom + gap,
                    previewWidth, previewBottom + gap);
                return Math.Max(previewCard.Bottom, designCard.Bottom);
            });
            menuButton.Click += delegate
            {
                menuOpen = !menuOpen;
                previewMenu.Visible = menuOpen;
                menuButton.Text = menuOpen ? "Скрыть меню трея" : "Показать меню трея";
                arrange();
                if(menuOpen) trayPage.ScrollControlIntoView(previewMenu);
            };
            Controls.Add(trayPage);
        }

        private void BuildAnimationsPage()
        {
            animationsPage = MakePage();
            var title = AddPageHeading(animationsPage, "Анимации");
            var intro = MakeLabel("Общие эффекты для наушников и мыши",
                25, 54, 437, 24, SecondaryFont, NocturneTheme.Muted);
            animationsPage.Controls.Add(intro);

            var disconnectCard = MakeAnimationCard(25, 111, "Потеря связи", false, disconnectPreview, disconnectAnimation);
            disconnectAnimation.Items.AddRange(new[] { "Двойной импульс", "Сбой сигнала" });
            disconnectAnimation.SelectedIndex = (int)current.HeadsetDisconnectAnimation;
            disconnectPreview.Disconnect = current.HeadsetDisconnectAnimation;
            animationsPage.Controls.Add(disconnectCard);

            var restoreCard = MakeAnimationCard(25, 351, "Восстановление связи", true, restorePreview, restoreAnimation);
            restoreAnimation.Items.AddRange(new[] { "Бегущий контур", "Зелёная волна" });
            restoreAnimation.SelectedIndex = (int)current.HeadsetRestoreAnimation;
            restorePreview.Restore = current.HeadsetRestoreAnimation;
            animationsPage.Controls.Add(restoreCard);

            disconnectAnimation.SelectedIndexChanged += delegate
            {
                disconnectPreview.Disconnect = (DisconnectAnimation)disconnectAnimation.SelectedIndex;
                disconnectPreview.Play();
                UpdateStatus();
            };
            restoreAnimation.SelectedIndexChanged += delegate
            {
                restorePreview.Restore = (RestoreAnimation)restoreAnimation.SelectedIndex;
                restorePreview.Play();
                UpdateStatus();
            };
            BindResponsiveLayout(animationsPage, (width, wide) =>
            {
                int margin = ScaleLength(24), gap = ScaleLength(12), top = ScaleLength(87);
                int first = wide ? (width - gap) / 2 : width;
                title.SetBounds(margin, ScaleLength(17), width, ScaleLength(33));
                intro.SetBounds(margin, ScaleLength(53), width, ScaleLength(25));
                int previewHeight = Math.Min(ScaleLength(185), first / 3);
                int height = previewHeight + ScaleLength(116);
                disconnectCard.SetBounds(margin, top, first, height);
                restoreCard.SetBounds(wide ? disconnectCard.Right + gap : margin, wide ? top : disconnectCard.Bottom + gap,
                    wide ? width - first - gap : width, height);
                return restoreCard.Bottom;
            });
            Controls.Add(animationsPage);
        }

        private Panel MakeAnimationCard(int x, int y, string title, bool restored,
            NocturneSettingsAnimationPreview animationPreview, NocturneSettingsComboBox picker)
        {
            var card = new NocturneSettingsCard { Bounds = new Rectangle(x, y, 437, 228), Radius = 14 };
            var heading = MakeLabel(title, 26, 11, 317, 28, BodyFont, NocturneTheme.Ink);
            NocturneHelp.Mark(heading);
            NocturneHelp.Bind(picker,title);
            NocturneHelp.Bind(animationPreview,title);
            card.Controls.Add(heading);
            var dot = new NocturneSettingsStatusDot {
                Color = restored ? NocturneTheme.Accent : Color.FromArgb(255, 133, 141), Bounds = new Rectangle(14, 21, 7, 7)
            };
            card.Controls.Add(dot);
            var replay = new NocturneSettingsIconButton {
                Icon = NocturneIcon.Replay, AccessibleName = "Повторить: " + title,
                Bounds = new Rectangle(395, 9, 28, 28)
            };
            replay.Click += delegate { animationPreview.Play(); };
            card.Controls.Add(replay);
            animationPreview.Bounds = new Rectangle(14, 47, 409, 86);
            card.Controls.Add(animationPreview);
            var pickerLabel = MakeLabel(restored ? "Анимация восстановления связи" : "Анимация потери связи",
                14, 138, 300, 19, SmallFont, NocturneTheme.Muted);
            card.Controls.Add(pickerLabel);
            picker.Bounds = new Rectangle(14, 160, 409, 38);
            card.Controls.Add(picker);
            card.SizeChanged += delegate
            {
                int inset = ScaleLength(14), inner = card.Width - 2 * inset;
                replay.SetBounds(card.Width - inset - ScaleLength(29), ScaleLength(9), ScaleLength(29), ScaleLength(29));
                heading.Width = replay.Left - heading.Left - ScaleLength(6);
                animationPreview.SetBounds(inset, ScaleLength(43), inner, Math.Max(1, card.Height - ScaleLength(116)));
                pickerLabel.SetBounds(inset, animationPreview.Bottom + ScaleLength(5), inner, ScaleLength(19));
                picker.SetBounds(inset, pickerLabel.Bottom + ScaleLength(3), inner, ScaleLength(36));
            };
            return card;
        }

        private void BuildHotkeysPage()
        {
            hotkeysPage = MakePage();
            var title = AddPageHeading(hotkeysPage, "Горячие клавиши");
            var cards = new[] {
                AddHotkeyCard("Показать / скрыть оверлей", "Переключить видимость панели", hotkey, "показа и скрытия"),
                AddHotkeyCard("Переместить оверлей", "Включить режим перетаскивания", moveHotkey, "перемещения"),
                AddHotkeyCard("Переключить режим оверлея", "Заряд / прогноз времени", modeHotkey, "переключения режима"),
                AddHotkeyCard("Включить / выключить микрофон", "Микрофон Barracuda в Windows", microphoneHotkey, "микрофона")
            };
            var hint = MakeLabel("Щёлкните по полю и нажмите сочетание. Для Ctrl + H + 6 удерживайте Ctrl и H, затем нажмите 6.",
                0, 0, 0, 0, SmallFont, NocturneTheme.Muted);
            hotkeysPage.Controls.Add(hint);
            BindResponsiveLayout(hotkeysPage, (width, wide) =>
            {
                int margin = ScaleLength(24), gap = ScaleLength(12);
                int cardWidth = wide ? (width - gap) / 2 : width;
                int height = ScaleLength(112), top = ScaleLength(62);
                title.SetBounds(margin, ScaleLength(17), width, ScaleLength(33));
                for (int i = 0; i < cards.Length; i++)
                {
                    bool right = wide && i % 2 == 1;
                    cards[i].SetBounds(right ? margin + cardWidth + gap : margin,
                        top + (wide ? i / 2 : i) * (height + gap),
                        right ? width - cardWidth - gap : cardWidth, height);
                }
                hint.SetBounds(margin, cards[3].Bottom + gap, width, Math.Max(ScaleLength(24),
                    NocturneSettingsText.MeasureText(hint.Text, hint.Font, width, true).Height + ScaleLength(4)));
                return hint.Bottom;
            });
            Controls.Add(hotkeysPage);
        }

        private Panel AddHotkeyCard(string title, string detail, HotkeyBox box, string resetName)
        {
            var card = AddPageCard(hotkeysPage);
            var heading = AddPageHeading(card, title, BodyFont);
            var description = AddPageHeading(card, detail, SmallFont);
            description.ForeColor = NocturneTheme.Muted;
            NocturneHelp.Bind(box,title);
            card.Controls.Add(box);
            var reset = new NocturneSettingsIconButton {
                Icon = NocturneIcon.Reset, AccessibleName = "Сбросить сочетание " + resetName,
                Bounds = new Rectangle(426, 70, 30, 34)
            };
            reset.Click += delegate { box.Hotkey = Keys.None; };
            card.Controls.Add(reset);
            card.SizeChanged += delegate
            {
                int inset = ScaleLength(12);
                int inner = card.Width - 2 * inset;
                heading.SetBounds(inset, ScaleLength(8), inner, ScaleLength(25));
                description.SetBounds(inset, ScaleLength(34), inner, ScaleLength(22));
                reset.SetBounds(card.Width - inset - ScaleLength(36), ScaleLength(64), ScaleLength(36), ScaleLength(36));
                box.SetBounds(inset, reset.Top, reset.Left - inset - ScaleLength(6), reset.Height);
            };
            return card;
        }

        private static readonly Rectangle InitialPageBounds = new Rectangle(SidebarWidth, CaptionHeight, PageWidth, PageHeight);

        private Panel MakePage()
        {
            return new NocturneResponsiveScrollPanel {
                Bounds = InitialPageBounds, BackColor = PageBack,
                Visible = false, TabStop = false, AutoScroll = true
            };
        }

        private static Panel AddPageCard(Control parent)
        {
            var card = new NocturneSettingsCard { Radius = 10 };
            parent.Controls.Add(card);
            return card;
        }

        private static Label AddPageHeading(Control parent, string text, Font font = null)
        {
            var label = MakeLabel(text, 0, 0, 0, 0, font ?? HeadingFont, NocturneTheme.Ink);
            parent.Controls.Add(label);
            if (font == BodyFont) NocturneHelp.Mark(label);
            return label;
        }

        private Action BindResponsiveLayout(Panel page, Func<int, bool, int> arrangeContent)
        {
            bool arranging = false;
            Action arrange = () =>
            {
                if (arranging || page.Width <= 0) return;
                arranging = true;
                Point previous = page.AutoScrollPosition;
                page.SuspendLayout();
                try
                {
                    page.AutoScrollPosition = Point.Empty;
                    int width = Math.Max(ScaleLength(240),
                        page.Width - ScaleLength(48) - SystemInformation.VerticalScrollBarWidth);
                    int bottom = arrangeContent(width, width >= ScaleLength(660));
                    page.AutoScrollMinSize = new Size(0, bottom + ScaleLength(16));
                }
                finally
                {
                    page.ResumeLayout(true);
                    page.AutoScrollPosition = new Point(0, -previous.Y);
                    ((NocturneResponsiveScrollPanel)page).HideHorizontalScrollBar();
                    arranging = false;
                }
            };
            page.SizeChanged += delegate { arrange(); };
            page.VisibleChanged += delegate { if (page.Visible) arrange(); };
            arrange();
            return arrange;
        }

        private void ArrangePair(Control container, Control left, Control right, int inset, int gap)
        {
            int margin = ScaleLength(inset);
            int spacing = ScaleLength(gap);
            int available = container.ClientSize.Width - 2 * margin - spacing;
            int leftWidth = available / 2;
            left.SetBounds(margin, 0, leftWidth, 0, BoundsSpecified.X | BoundsSpecified.Width);
            right.SetBounds(margin + leftWidth + spacing, 0, available - leftWidth, 0,
                BoundsSpecified.X | BoundsSpecified.Width);
        }

        private static Label MakeLabel(string text, int x, int y, int width, int height, Font font, Color color,
            ContentAlignment align = ContentAlignment.MiddleLeft)
        {
            return new NocturneSettingsLabel {
                Text = text, Bounds = new Rectangle(x, y, width, height), Font = font,
                ForeColor = color, BackColor = Color.Transparent, TextAlign = align,
                AutoSize = false, AutoEllipsis = true, UseMnemonic = false
            };
        }

        private void OpenHeadsetStats()
        {
            batteriesPage.SelectHeadset();
            SelectBatteriesPage();
        }

        private bool CanLeaveHeadsetPanel()
        {
            var guard=headsetPanel as IHeadsetPageGuard;
            return guard==null || guard.CanLeave();
        }

        private bool ReleaseHeadsetPanel()
        {
            if(headsetPanel==null) return true;
            if(!CanLeaveHeadsetPanel())
            {
                sidebar.SelectPage(false,true,mousePage.CurrentSection,headsetRoute);
                return false;
            }
            var previous=headsetPanel;
            headsetPanel=null;
            headsetRoute=-1;
            previous.Dispose();
            return true;
        }

        private void ShowHeadsetPage(int section)
        {
            if(headsetPanel!=null && section==headsetRoute)
            {
                sidebar.SelectPage(false,true,mousePage.CurrentSection,section);
                return;
            }
            if(!ReleaseHeadsetPanel()) return;
            if(section==6 || section==7)
            {
                headsetPage.Navigate(section);
                ShowPage(headsetPage);
                return;
            }
            if(section==5) headsetPanel=new HeadsetSessionPage(SessionHistory??new HeadsetSessionHistory(),ScaleLength,OpenHeadsetStats);
            else if(CreateHeadsetPanel!=null) headsetPanel=CreateHeadsetPanel(section,ScaleLength);
            if(headsetPanel==null)
            {
                headsetPage.Navigate(6);
                ShowPage(headsetPage);
                return;
            }
            headsetRoute=section;
            headsetPanel.Visible=false;
            Controls.Add(headsetPanel);
            ShowPage(headsetPanel);
        }

        private void ShowPage(Panel selected)
        {
            if (selected == null || (selected!=headsetPanel && !ReleaseHeadsetPanel()))
                return;
            activePage = selected;
            ArrangePage();
            overlayPage.Visible = selected == overlayPage;
            trayPage.Visible = selected == trayPage;
            animationsPage.Visible = selected == animationsPage;
            hotkeysPage.Visible = selected == hotkeysPage;
            mousePage.Visible = selected == mousePage;
            headsetPage.Visible=selected==headsetPage;
            batteriesPage.Visible=selected==batteriesPage;
            guidePage.Visible=selected==guidePage;
            sidebar.SelectHelp(selected==guidePage);
            if(selected==headsetPanel) selected.Visible=true;
            sidebar.SelectPage(selected==mousePage,selected==lightingPage || selected==headsetPage || selected==headsetPanel,
                mousePage.CurrentSection,selected==headsetPanel?headsetRoute:selected==headsetPage?headsetPage.Section:3);
            Invalidate(new Rectangle(0,0,Width,ScaleLength(CaptionHeight)));
            if (updatesPage != null)
                updatesPage.Visible = selected == updatesPage;
            if (lightingPage != null)
                lightingPage.Visible = selected == lightingPage;
            overlayTab.Selected = selected == overlayPage;
            trayTab.Selected = selected == trayPage;
            animationsTab.Selected = selected == animationsPage;
            hotkeysTab.Selected = selected == hotkeysPage;
            batteriesTab.Selected = selected == batteriesPage;
            updatesTab.Selected = selected == updatesPage;
            lightingTab.Selected = selected == lightingPage;
            selected.BringToFront();
            UpdateStatus();
            Invalidate(status.Bounds);
        }

        private void UpdateNavigation()
        {
            updatesTab.HasUpdate = updates.State == UpdateState.Available;
        }

        private void SetPositionMode(bool custom)
        {
            manual = custom;
            cornerPanel.Visible = !custom;
            manualCard.Visible = custom;
            if (overlayPage.Tag is NocturneSettingsOption[])
            {
                var modes = (NocturneSettingsOption[])overlayPage.Tag;
                modes[0].Selected = !custom;
                modes[1].Selected = custom;
            }
            if (arrangeOverlay != null) arrangeOverlay();
        }

        private void SetCorner(OverlayCorner corner)
        {
            selectedCorner = corner;
            preview.Corner = corner;
            foreach (NocturneSettingsOption button in cornerButtons)
                if (button != null)
                    button.Selected = button.Corner == corner;
        }

        private OverlaySettings ReadSettings()
        {
            Point location = GetOverlayLocation == null ? currentLocation : GetOverlayLocation();
            Point? customPosition = manual ? (current.CustomPosition ?? location) : (Point?)null;
            return new OverlaySettings(manual ? current.Corner : selectedCorner, hotkey.Hotkey, moveHotkey.Hotkey,
                modeHotkey.Hotkey, customPosition, (DisconnectAnimation)disconnectAnimation.SelectedIndex,
                (RestoreAnimation)restoreAnimation.SelectedIndex,
                sharedTrayOption.Checked ? TrayIconMode.Shared : TrayIconMode.Separate,
                current.ShowRuntime, current.OverlayHidden, current.MonitorLevel, microphoneHotkey.Hotkey,
                overlayTopMost.Checked, overlayTransparency.Value, trayAppearance, showDpi.Checked,
                headsetPage==null?current.CloseSynapseAtStartup:headsetPage.CloseSynapseAtStartup);
        }

        private bool ApplyCurrent(bool includeLighting = false)
        {
            savedTimer.Stop();
            OverlaySettings updated = ReadSettings();
            string problem = HasOverlayChanges || !String.IsNullOrEmpty(shortcutWarning) || !includeLighting
                ? apply(updated) : null;
            if (problem == null)
            {
                current = updated;
                shortcutWarning = null;
                if (includeLighting && lightingPage != null)
                    problem = lightingPage.ApplyDraft();
                if (problem==null) problem=SaveStartupRegistration();
                if (problem==null && includeLighting && mousePage.HasChanges)
                {
                    problem=mousePage.ApplyDraft();
                    if(problem!=null) mousePage.SaveNotice=problem;
                }
                if (problem == null)
                    return true;
            }
            if(reviewing && problem!=null) MessageBox.Show(this,problem,"Не удалось сохранить",MessageBoxButtons.OK,MessageBoxIcon.Warning);
            status.Text = problem;
            status.ForeColor = NocturneTheme.Danger;
            return false;
        }

        internal Action MouseProfilesSaved;
        internal Func<BatteryStatus> ReadHeadsetStatus;
        internal System.Threading.Tasks.Task MouseWriteTask { get { return mousePage.WriteTask; } }

        internal bool HasUnsavedChanges
        {
            get { return HasOverlayChanges || HasStartupChanges || (lightingPage != null && lightingPage.HasChanges)
                || (mousePage != null && mousePage.HasChanges); }
        }

        private bool HasStartupChanges
        {
            get { return startupAvailable && !String.Equals(savedStartupCommand, draftStartupCommand, StringComparison.Ordinal); }
        }

        private bool HasOverlayChanges
        {
            get
            {
                OverlaySettings draft = ReadSettings();
                return draft.Corner != current.Corner || draft.CustomPosition != current.CustomPosition ||
                    draft.Hotkey != current.Hotkey || draft.MoveHotkey != current.MoveHotkey ||
                    draft.ModeHotkey != current.ModeHotkey || draft.MicrophoneHotkey != current.MicrophoneHotkey ||
                    draft.TrayMode != current.TrayMode || draft.TrayAppearance != current.TrayAppearance ||
                    draft.OverlayTopMost != current.OverlayTopMost || draft.ShowDpi != current.ShowDpi ||
                    draft.CloseSynapseAtStartup != current.CloseSynapseAtStartup ||
                    draft.OverlayTransparency != current.OverlayTransparency ||
                    draft.HeadsetDisconnectAnimation != current.HeadsetDisconnectAnimation ||
                    draft.HeadsetRestoreAnimation != current.HeadsetRestoreAnimation;
            }
        }

        internal Func<bool> MouseLightingAvailable { set { mousePage.LightingAvailable=value; } }
        internal Func<System.Threading.Tasks.Task> PauseLiveLighting { set { mousePage.PauseLighting=value; } }
        private bool reviewing;

        private async void ReviewMouse(bool compareAll,bool closeAfter=false)
        {
            if(reviewing || MouseWriteTask!=null) return;
            reviewing=true;
            var page=activePage;
            sidebar.Enabled=false;
            if(page!=null && page!=mousePage) page.Enabled=false;
            try { await mousePage.ReviewSave(compareAll); }
            finally
            {
                reviewing=false;
                if(!IsDisposed && !Disposing)
                {
                    sidebar.Enabled=true;
                    if(page!=null && !page.IsDisposed) page.Enabled=true;
                    UpdateStatus();
                    if(closeAfter && !HasUnsavedChanges && !mousePage.NoticeWarning && !mousePage.WaitingForDevice)
                        Close();
                }
            }
        }

        private void UpdateDraftSummary()
        {
            var dirty=new bool[9];
            int count=mousePage.DraftChanges(dirty).Count;
            sidebar.MarkChanges(dirty);
            if (mousePage.HasChanges && status.Text=="Изменён черновик мыши")
                status.Text="Правок мыши · "+count;
        }

        private void UpdateStatus()
        {
            if (!ready) return;
            bool changed=HasUnsavedChanges, draft=mousePage.HasChanges;
            bool pending=mousePage.WaitingForDevice;
            bool mouse=activePage==mousePage;
            bool busy=reviewing || mousePage.WriteTask!=null;
            draftTimer.Stop();
            if(draft) draftTimer.Start(); else sidebar.MarkChanges(null);
            status.Width=Math.Max(1,ClientSize.Width-ScaleLength(draft?564:305));
            undoMouse.Visible=reviewMouse.Visible=draft;
            undoMouse.Enabled=mousePage.CanUndoDraft && !busy;
            reviewMouse.Enabled=draft && !busy;
            cancel.Enabled=!busy;
            save.Visible=(!mouse && activePage!=headsetPage && activePage!=headsetPanel && activePage!=batteriesPage && activePage!=guidePage) || changed || pending || busy || !String.IsNullOrEmpty(shortcutWarning);
            cancel.Left=ClientSize.Width-ScaleLength(!save.Visible ? 112 : 276);
            save.Text=busy ? "Проверка…" : draft ? "Сохранить…" :
                pending && !changed ? "Сверить…" : "Сохранить на ПК";
            save.Enabled=!busy && (changed || pending && mousePage.CanSync || !String.IsNullOrEmpty(shortcutWarning));
            if(!changed && savedTimer.Enabled && !busy) return;
            savedTimer.Stop();
            if((mouse || reviewing || !draft) && mousePage.SaveNotice!=null && (busy || !changed))
            {
                status.Text=pending && !busy && !mousePage.CanSync ? "На ПК сохранено · нужен приёмник 2,4 ГГц" : mousePage.SaveNotice;
                status.ForeColor=mousePage.NoticeWarning ? Color.FromArgb(249,194,115) : NocturneTheme.Accent;
                return;
            }
            status.ForeColor=changed || pending || mouse && shortcutWarning==null ? NocturneTheme.Muted : NocturneTheme.Danger;
            status.Text=changed ? (draft ? "Изменён черновик мыши" : "Есть несохранённые изменения") :
                shortcutWarning ?? (pending ? "На ПК сохранено · нужна сверка" : mouse ? "Все изменения сохранены" : "");
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                if (updates != null)
                    updates.Changed -= UpdateNavigation;
                updatesTab.Dispose();
                lightingTab.Dispose();
                savedTimer.Dispose();
                draftTimer.Dispose();
            }
            base.Dispose(disposing);
        }

        protected override void OnClientSizeChanged(EventArgs e)
        {
            base.OnClientSizeChanged(e);
            ArrangeWindow();
            UpdateWindowFrame();
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            ArrangeWindow();
            UpdateWindowFrame();
        }

        protected override void OnLoad(EventArgs e)
        {
            Rectangle workArea = Screen.FromControl(this).WorkingArea;
            MinimumSize = MinimumForWorkArea(workArea.Size);
            Size fitted = new Size(Math.Min(Width, workArea.Width), Math.Min(Height, workArea.Height));
            if (Size != fitted)
            {
                int left = Math.Max(workArea.Left, Math.Min(Left, workArea.Right - fitted.Width));
                int top = Math.Max(workArea.Top, Math.Min(Top, workArea.Bottom - fitted.Height));
                Bounds = new Rectangle(new Point(left, top), fitted);
            }
            base.OnLoad(e);
        }

        private Size MinimumForWorkArea(Size available)
        {
            return new Size(Math.Min(ScaleLength(DesignWidth), available.Width),
                Math.Min(ScaleLength(DesignHeight), available.Height));
        }

        private int ScaleLength(int value)
        {
            return (int)Math.Round(value * (CurrentAutoScaleDimensions.Width / 96f));
        }

        private int CurrentSidebarWidth
        {
            get {
                int extra = Math.Max(0,ClientSize.Width-ScaleLength(760));
                return ScaleLength(SidebarWidth)+Math.Min(ScaleLength(68),extra/5);
            }
        }

        private void ArrangeWindow()
        {
            if (activePage == null || WindowState == FormWindowState.Minimized)
                return;
            int width = ClientSize.Width;
            int bottom = ClientSize.Height;
            int left = CurrentSidebarWidth;
            int top = ScaleLength(CaptionHeight);
            int border = ScaleLength(ResizeBorder);
            int height = bottom - top - ScaleLength(FooterHeight);
            int captionY = ScaleLength(21);
            int footerY = bottom - ScaleLength(53);
            SuspendLayout();
            try
            {
                pin.Location = new Point(width - ScaleLength(159), captionY);
                minimize.Location = new Point(width - ScaleLength(124), captionY);
                maximize.Location = new Point(width - ScaleLength(89), captionY);
                close.Location = new Point(width - ScaleLength(54), captionY);
                save.SetBounds(width-ScaleLength(176),footerY,ScaleLength(154),ScaleLength(36));
                cancel.SetBounds(width-ScaleLength(!save.Visible ? 112 : 276),footerY,ScaleLength(90),ScaleLength(36));
                reviewMouse.SetBounds(width-ScaleLength(396),footerY,ScaleLength(110),ScaleLength(36));
                undoMouse.SetBounds(width-ScaleLength(532),footerY,ScaleLength(126),ScaleLength(36));
                status.SetBounds(ScaleLength(22),bottom-ScaleLength(65),Math.Max(1,width-ScaleLength(mousePage.HasChanges?564:305)),ScaleLength(60));
                footerHelp.SetBounds(status.Left,status.Top+(status.Height-ScaleLength(32))/2,ScaleLength(225),ScaleLength(32));
                sidebar.SetBounds(border, top, left - border, height);
                sidebar.LayoutItems(false);
                ArrangePage();
            }
            finally { ResumeLayout(true); }
        }

        private void ArrangePage()
        {
            int left = CurrentSidebarWidth;
            int top = ScaleLength(CaptionHeight);
            int height = ClientSize.Height - top - ScaleLength(FooterHeight);
            int available = ClientSize.Width - left - ScaleLength(ResizeBorder);
            int pageWidth = Math.Min(available, ScaleLength(activePage == lightingPage ? 1660 : 1380));
            var bounds = new Rectangle(left + (available - pageWidth) / 2, top, pageWidth, height);
            activePage.Bounds = bounds;
            var editor=activePage as NocturneResponsiveScrollPanel;
            if(editor!=null && editor==headsetPanel) editor.HideHorizontalScrollBar();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            e.Graphics.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
            float scale = CurrentAutoScaleDimensions.Width / 96f;
            int captionHeight = ScaleLength(CaptionHeight);
            int footerTop = ClientSize.Height - ScaleLength(FooterHeight);
            int sidebarWidth = CurrentSidebarWidth;
            using (var chrome = new LinearGradientBrush(ClientRectangle,
                Color.FromArgb(37, 42, 49), Color.FromArgb(20, 23, 29), 125f))
            {
                e.Graphics.FillRectangle(chrome, 0, 0, ClientSize.Width, captionHeight);
                e.Graphics.FillRectangle(chrome, 0, footerTop, ClientSize.Width, ClientSize.Height - footerTop);
            }
            using (var page = new SolidBrush(PageBack))
            using (var side = new SolidBrush(SidebarBack))
            {
                e.Graphics.FillRectangle(page, sidebarWidth, captionHeight, ClientSize.Width - sidebarWidth, footerTop - captionHeight);
                e.Graphics.FillRectangle(side, 0, captionHeight, sidebarWidth, footerTop - captionHeight);
            }
            using(var mark=new SolidBrush(Color.FromArgb(177,245,117)))
            {
                for(int i=0;i<3;i++)
                {
                    float x=22+8*i;
                    e.Graphics.FillPolygon(mark,new[]{new PointF((x+7)*scale,25*scale),
                        new PointF((x+12)*scale,25*scale),new PointF((x+5)*scale,49*scale),new PointF(x*scale,49*scale)});
                }
            }
            NocturneSettingsText.DrawText(e.Graphics,"not_synapse",TitleFont,Rect(59,15,145,44,scale),NocturneTheme.Ink,
                TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter);
            string heading=activePage==guidePage?"Справка":activePage==batteriesPage?"Настройки приложения   /   Батареи":
                activePage==mousePage?"Мышь   /   Basilisk V3 Pro":
                activePage==lightingPage || activePage==headsetPage || activePage==headsetPanel?"Гарнитура   /   Barracuda X Chroma":"Настройки приложения";
            NocturneSettingsText.DrawText(e.Graphics,heading,BodyFont,
                new Rectangle(sidebarWidth+ScaleLength(22),0,Math.Max(1,ClientSize.Width-sidebarWidth-ScaleLength(204)),captionHeight),
                NocturneTheme.Muted,TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
            using (var pen = new Pen(Color.FromArgb(48, 53, 61)))
            {
                e.Graphics.DrawLine(pen, 0, captionHeight - 1, ClientSize.Width, captionHeight - 1);
                e.Graphics.DrawLine(pen, 0, footerTop, ClientSize.Width, footerTop);
                if (WindowState != FormWindowState.Maximized)
                    NocturneTheme.DrawRounded(e.Graphics, pen,
                        new RectangleF(.5f, .5f, ClientSize.Width - 1.5f, ClientSize.Height - 1.5f), 18 * scale);
            }
            if (WindowState == FormWindowState.Normal)
                DrawResizeGrip(e.Graphics);
        }

        private void DrawResizeGrip(Graphics graphics)
        {
            int step = ScaleLength(4);
            int size = ScaleLength(2);
            int x = ClientSize.Width - ScaleLength(7);
            int y = ClientSize.Height - ScaleLength(9);
            using (var brush = new SolidBrush(Color.FromArgb(118, 129, 141)))
                for (int column = 0; column < 3; column++)
                    for (int row = 0; row < 3 - column; row++)
                        graphics.FillRectangle(brush, x - step * column, y - step * row, size, size);
        }

        protected override Size SizeFromClientSize(Size clientSize)
        {
            return clientSize;
        }

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams parameters = base.CreateParams;
                if (TopLevel)
                {
                    parameters.Style |= ThickFrameStyle | SystemMenuStyle | MinimizeBoxStyle | MaximizeBoxStyle;
                    parameters.ExStyle |= CompositedStyle;
                }
                return parameters;
            }
        }

        protected override void WndProc(ref Message message)
        {
            // Keep the native sizing and system commands while drawing the entire window ourselves.
            if (message.Msg == NcCalcSizeMessage)
            {
                message.Result = IntPtr.Zero;
                return;
            }
            if (message.Msg == NcActivateMessage && !IsIconic(message.HWnd))
            {
                // Let Windows change focus without repainting the frame drawn by Nocturne.
                message.LParam = new IntPtr(-1);
            }
            if (message.Msg == WindowPositionChangedMessage)
            {
                bool nonNormal = IsIconic(message.HWnd) || IsZoomed(message.HWnd);
                bool restoring = restorePending && !nonNormal;
                restorePending = nonNormal;
                NativeRect native;
                if (restoring && GetWindowRect(message.HWnd, out native))
                {
                    // WinForms can add frame insets to the restored size even when WM_NCCALCSIZE removed the frame.
                    Rectangle restored = Rectangle.FromLTRB(native.Left, native.Top, native.Right, native.Bottom);
                    base.WndProc(ref message);
                    if (Bounds != restored)
                        Bounds = restored;
                    return;
                }
            }
            base.WndProc(ref message);
            switch (message.Msg)
            {
                case SizeMessage:
                    UpdateWindowFrame();
                    break;
                case GetMinMaxInfoMessage:
                    var monitor = Screen.FromHandle(message.HWnd);
                    Rectangle workArea = monitor.WorkingArea;
                    var limits = (MinMaxInfo)Marshal.PtrToStructure(message.LParam, typeof(MinMaxInfo));
                    limits.MaxPosition = new Point(workArea.Left - monitor.Bounds.Left, workArea.Top - monitor.Bounds.Top);
                    limits.MaxSize = new Point(workArea.Width, workArea.Height);
                    if (IsHandleCreated)
                        limits.MinTrackSize = new Point(MinimumForWorkArea(workArea.Size));
                    Marshal.StructureToPtr(limits, message.LParam, false);
                    message.Result = IntPtr.Zero;
                    break;
                case NcHitTestMessage:
                    int raw = unchecked((int)message.LParam.ToInt64());
                    var point = PointToClient(new Point((short)(raw & 0xffff), (short)(raw >> 16)));
                    if (ClientRectangle.Contains(point))
                        message.Result = new IntPtr((int)HitTest(point));
                    break;
            }
        }

        private HitArea HitTest(Point point)
        {
            if (WindowState == FormWindowState.Normal)
            {
                int edge = ScaleLength(ResizeBorder);
                int corner = ScaleLength(ResizeCorner);
                int right = ClientSize.Width - point.X;
                int bottom = ClientSize.Height - point.Y;
                if (point.Y < corner || bottom <= corner)
                {
                    if (point.X < corner)
                        return point.Y < corner ? HitArea.TopLeft : HitArea.BottomLeft;
                    if (right <= corner)
                        return point.Y < corner ? HitArea.TopRight : HitArea.BottomRight;
                }
                if (point.X < edge) return HitArea.Left;
                if (right <= edge) return HitArea.Right;
                if (point.Y < edge) return HitArea.Top;
                if (bottom <= edge) return HitArea.Bottom;
            }
            return point.Y < ScaleLength(CaptionHeight) ? HitArea.Caption : HitArea.Client;
        }

        private void UpdateWindowFrame()
        {
            if (WindowState == FormWindowState.Minimized || ClientSize.Width <= 0 || ClientSize.Height <= 0)
                return;
            bool maximized = WindowState == FormWindowState.Maximized;
            if (frameSize == ClientSize && frameMaximized == maximized)
                return;
            frameSize = ClientSize;
            frameMaximized = maximized;
            if (maximize != null && maximize.Icon != (maximized ? NocturneIcon.Restore : NocturneIcon.Maximize))
            {
                maximize.Icon = maximized ? NocturneIcon.Restore : NocturneIcon.Maximize;
                maximize.AccessibleName = maximized ? "Восстановить размер" : "Развернуть настройки";
                maximize.Invalidate();
            }
            Region previous = Region;
            if (maximized)
                Region = null;
            else
                using (GraphicsPath path = NocturneTheme.Rounded(
                    new RectangleF(0, 0, ClientSize.Width, ClientSize.Height), ScaleLength(18)))
                    Region = new Region(path);
            if (previous != null)
                previous.Dispose();
            Invalidate();
        }

        private static Rectangle Rect(float x, float y, float width, float height, float scale)
        {
            return new Rectangle((int)(x * scale), (int)(y * scale), (int)(width * scale), (int)(height * scale));
        }
    }

    internal sealed class NocturneSettingsCheckBox : CheckBox
    {
        internal NocturneSettingsCheckBox()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                ControlStyles.OptimizedDoubleBuffer | ControlStyles.SupportsTransparentBackColor, true);
            BackColor = Color.Transparent;
            Cursor = Cursors.Hand;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaintBackground(e);
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            float scale = Height / 30f;
            var box = new RectangleF(4 * scale, 7 * scale, 16 * scale, 16 * scale);
            using (var fill = new SolidBrush(Checked ? NocturneTheme.Accent : Color.FromArgb(17, 21, 26)))
                NocturneTheme.FillRounded(e.Graphics, fill, box, 4 * scale);
            using (var border = new Pen(Focused || Checked ? NocturneTheme.Accent : NocturneTheme.Muted))
                NocturneTheme.DrawRounded(e.Graphics, border, box, 4 * scale);
            if (Checked)
                NocturneIcons.Draw(e.Graphics, NocturneIcon.Check,
                    new RectangleF(5 * scale, 8 * scale, 14 * scale, 14 * scale), Color.FromArgb(17, 21, 26));

            int left = (int)(28 * scale);
            NocturneSettingsText.DrawText(e.Graphics, Text, Font, new Rectangle(left, 0, Width - left, Height),
                Enabled ? NocturneTheme.Ink : NocturneTheme.Muted, TextFormatFlags.NoPrefix |
                TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
            if (Focused)
                ControlPaint.DrawFocusRectangle(e.Graphics, new Rectangle(left - 2, 1, Width - left + 1, Height - 2));
        }
    }

    internal sealed class NocturneTrayOption : RadioButton
    {
        private readonly TrayIconMode mode;

        public NocturneTrayOption(TrayIconMode mode)
        {
            this.mode = mode;
            AccessibleName = mode == TrayIconMode.Shared ? "Один общий без заряда" : "Два значка с зарядом";
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                ControlStyles.OptimizedDoubleBuffer | ControlStyles.Opaque, true);
            Cursor = Cursors.Hand;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics graphics = e.Graphics;
            graphics.Clear(BackColor);
            graphics.SmoothingMode = SmoothingMode.AntiAlias;
            var bounds = new RectangleF(.5f, .5f, Width - 1f, Height - 1f);
            using (var fill = new SolidBrush(Checked ? Color.FromArgb(29, 43, 25) : Color.FromArgb(27, 32, 38)))
                NocturneTheme.FillRounded(graphics, fill, bounds, 10);
            using (var border = new Pen(Focused ? NocturneTheme.Accent :
                Checked ? Color.FromArgb(73, 104, 51) : Color.FromArgb(48, 54, 62)))
                NocturneTheme.DrawRounded(graphics, border, bounds, 10);

            float center = Height / 2f;
            using (var outline = new Pen(Checked ? NocturneTheme.Accent : NocturneTheme.Muted, 1.15f))
                graphics.DrawEllipse(outline, 15, center - 7, 14, 14);
            if (Checked)
            {
                using (var dot = new SolidBrush(NocturneTheme.Accent))
                    graphics.FillEllipse(dot, 19, center - 3, 6, 6);
            }

            NocturneSettingsText.DrawText(graphics, Text, Font, new Rectangle(40, 0, Width - 112, Height),
                NocturneTheme.Ink, TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine |
                TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);

            if (mode == TrayIconMode.Shared)
                TrayIcons.DrawShared(graphics, new RectangleF(Width - 37, center - 10, 20, 20));
            else
            {
                TrayIcons.DrawNumber(graphics, new RectangleF(Width - 59, center - 8, 16, 16), 58,
                    TrayIcons.MouseNumberColor);
                TrayIcons.DrawNumber(graphics, new RectangleF(Width - 35, center - 8, 16, 16), 40,
                    TrayIcons.HeadsetNumberColor);
            }
        }
    }

    internal sealed class HotkeyBox : Control
    {
        private Keys hotkey;
        private Keys lastKey;
        private bool listening;

        internal event EventHandler HotkeyChanged;

        // A held first key can still become the prefix of a two-key shortcut.
        internal bool IsRecording
        {
            get { return listening || (lastKey>Keys.XButton2 && GetKeyState((int)lastKey)<0); }
        }

        public HotkeyBox()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                ControlStyles.OptimizedDoubleBuffer | ControlStyles.SupportsTransparentBackColor, true);
            BackColor = Color.Transparent;
            Font = new Font("Segoe UI Semibold", 14, FontStyle.Regular, GraphicsUnit.Pixel);
            AccessibleRole = AccessibleRole.Text;
            TabStop = true;
            Cursor = Cursors.Hand;
        }

        public Keys Hotkey
        {
            get { return hotkey; }
            set
            {
                if (hotkey == value)
                    return;
                hotkey = value;
                listening = false;
                Text = Format(value);
                AccessibleDescription = Text;
                Invalidate();
                EventHandler handler = HotkeyChanged;
                if (handler != null)
                    handler(this, EventArgs.Empty);
            }
        }

        public void Record(Keys keyData)
        {
            if (!IsRecording || !OverlaySettings.IsHotkey(keyData))
                return;
            Keys key = keyData & Keys.KeyCode;
            Keys savedPrefix = OverlaySettings.PrefixKey(Hotkey);
            if (key == lastKey && savedPrefix != Keys.None && GetKeyState((int)savedPrefix) < 0)
                return;
            Keys chord = keyData;
            if (lastKey > Keys.XButton2 && lastKey != key && GetKeyState((int)lastKey) < 0)
                chord = OverlaySettings.WithPrefix(keyData, lastKey);
            listening=false;
            Hotkey = chord;
            Invalidate();
            lastKey = key;
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button == MouseButtons.Left)
            {
                Focus();
                lastKey=Keys.None;
                listening=true;
                Invalidate();
            }
        }

        protected override void OnGotFocus(EventArgs e)
        {
            listening = true;
            Invalidate();
            base.OnGotFocus(e);
        }

        protected override void OnLostFocus(EventArgs e)
        {
            listening = false;
            lastKey = Keys.None;
            Invalidate();
            base.OnLostFocus(e);
        }

        protected override bool ProcessCmdKey(ref Message message, Keys keyData)
        {
            if (listening && (keyData==Keys.Escape || keyData==Keys.Enter))
            {
                lastKey=Keys.None;
                listening=false;
                Invalidate();
                return true;
            }
            if (!IsRecording && (keyData==Keys.Enter || keyData==Keys.Space))
            {
                lastKey=Keys.None;
                listening=true;
                Invalidate();
                return true;
            }
            if (!IsRecording || keyData == Keys.Tab || keyData == (Keys.Shift | Keys.Tab) || keyData == Keys.Enter || keyData == Keys.Escape)
                return base.ProcessCmdKey(ref message, keyData);
            if ((message.LParam.ToInt64() & 0x40000000) == 0)
                Record(keyData);
            return true;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            e.Graphics.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
            var bounds = new RectangleF(.5f, .5f, Width - 1f, Height - 1f);
            using (var brush = new SolidBrush(listening ? Color.FromArgb(27, 37, 25) : Color.FromArgb(20, 24, 29)))
                NocturneTheme.FillRounded(e.Graphics, brush, bounds, 9);
            using (var pen = new Pen(listening ? NocturneTheme.Accent : Color.FromArgb(55, 61, 69)))
                NocturneTheme.DrawRounded(e.Graphics, pen, bounds, 9);
            NocturneSettingsText.DrawText(e.Graphics, listening ? "Нажмите сочетание…" : Format(hotkey), Font,
                new Rectangle(8, 0, Width - 16, Height), listening ? NocturneTheme.Accent : NocturneTheme.Ink,
                TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter |
                TextFormatFlags.HorizontalCenter | TextFormatFlags.EndEllipsis);
        }

        private static string Format(Keys value)
        {
            if (value == Keys.None)
                return "Не назначена";
            var converter = new KeysConverter();
            Keys prefix = OverlaySettings.PrefixKey(value);
            Keys key = value & Keys.KeyCode;
            Keys modifiers = value & (Keys.Control | Keys.Alt | Keys.Shift);
            return prefix == Keys.None ? converter.ConvertToInvariantString(value) :
                converter.ConvertToInvariantString(modifiers | prefix) + "+" + converter.ConvertToInvariantString(key);
        }

        [DllImport("user32.dll")]
        private static extern short GetKeyState(int key);
    }

    internal abstract class NocturneSettingsClickable : Control
    {
        protected bool Hovered;
        protected bool Pressed;

        protected NocturneSettingsClickable()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                ControlStyles.OptimizedDoubleBuffer | ControlStyles.SupportsTransparentBackColor, true);
            SetStyle(ControlStyles.StandardClick, false);
            BackColor = Color.Transparent;
            ForeColor = NocturneTheme.Ink;
            AccessibleRole = AccessibleRole.PushButton;
            TabStop = true;
            Cursor = Cursors.Hand;
        }

        protected override void OnMouseEnter(EventArgs e)
        {
            Hovered = true;
            Invalidate();
            base.OnMouseEnter(e);
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            Hovered = false;
            Pressed = false;
            Invalidate();
            base.OnMouseLeave(e);
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left)
                return;
            Focus();
            Pressed = true;
            Invalidate();
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            bool click = Pressed && ClientRectangle.Contains(e.Location);
            Pressed = false;
            Invalidate();
            if (click)
                OnClick(EventArgs.Empty);
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (e.KeyCode != Keys.Enter && e.KeyCode != Keys.Space)
                return;
            OnClick(EventArgs.Empty);
            e.Handled = true;
        }

        protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
        protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }
        protected override void OnTextChanged(EventArgs e) { base.OnTextChanged(e); Invalidate(); }
    }

    internal sealed class NocturneSettingsNavButton : NocturneSettingsClickable
    {
        internal NocturneIcon Icon { get; set; }
        internal bool IsBeta { get; set; }
        private bool hasUpdate;
        internal bool HasUpdate
        {
            get { return hasUpdate; }
            set
            {
                if (hasUpdate == value)
                    return;
                hasUpdate = value;
                AccessibleName = value ? Text + (Child ? " · есть изменения" : " · доступна новая версия") : null;
                Invalidate();
                if (IsHandleCreated)
                    AccessibilityNotifyClients(AccessibleEvents.NameChange, -1);
            }
        }
        private bool selected;
        internal bool Selected
        {
            get { return selected; }
            set { selected = value; AccessibleDescription = value ? "Открытый раздел" : ""; Invalidate(); }
        }

        public NocturneSettingsNavButton()
        {
            Font = new Font("Segoe UI Semibold", 14, FontStyle.Regular, GraphicsUnit.Pixel);
            AccessibleRole = AccessibleRole.PageTab;
        }

        internal bool Child, Category, Expanded;
        internal string Model;
        internal BatteryStatus Reading;
        private bool branchAbove, branchBelow;

        internal void SetBranch(bool above, bool below)
        {
            if (branchAbove == above && branchBelow == below) return;
            branchAbove = above;
            branchBelow = below;
            Invalidate();
        }

        internal void InvokeNavigation()
        {
            if (Enabled && Visible) OnClick(EventArgs.Empty);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            float scale = g.DpiX / 96f;
            int w = (int)Math.Round(Width / scale), h = (int)Math.Round(Height / scale);
            var saved = g.Save();
            g.ScaleTransform(scale, scale);
            bool device = Model != null;
            bool narrow = w < 205;
            Color lime = Color.FromArgb(177,245,117);
            Color ink = Selected ? lime : (Hovered ? Color.White : Color.FromArgb(207,213,222));
            Color muted = Color.FromArgb(161,170,184);
            var box = new RectangleF(.75f,1.5f,w-1.5f,h-3);
            var flags = TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine |
                TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis;
            if(device || Selected || Hovered || Focused)
            {
                Color fill = Selected ? (device ? Color.FromArgb(31,37,33) : Color.FromArgb(42,56,39)) :
                    Hovered || Focused ? Color.FromArgb(42,47,54) : Color.FromArgb(27,30,36);
                using(var brush = new SolidBrush(fill))
                    NocturneTheme.FillRounded(g,brush,box,9);
                if (device || Focused)
                    using(var pen = new Pen(Focused ? lime : Selected ? Color.FromArgb(62,78,54) : Color.FromArgb(51,55,62)))
                        NocturneTheme.DrawRounded(g,pen,box,9);
            }
            if (device || Category)
            {
                int x=w-16,y=h/2;
                int dy=Expanded?-2:2;
                using(var pen=new Pen(muted,1.5f))
                    g.DrawLines(pen,new[]{new Point(x-4,y-dy),new Point(x,y+dy),new Point(x+4,y-dy)});
            }
            if (Category)
            {
                using(var f=new Font("Segoe UI Semibold",12,GraphicsUnit.Pixel))
                    NocturneSettingsText.DrawText(g,Text,f,new Rectangle(8,0,w-32,h),muted,flags);
            }
            else if(device)
            {
                bool compact=w<184;
                int side=compact?23:narrow?27:34, left=compact?4:7;
                int start=left+side+(compact?4:narrow?6:11);
                using(var b=new SolidBrush(Selected?Color.FromArgb(46,62,40):Color.FromArgb(45,50,59)))
                    NocturneTheme.FillRounded(g,b,new Rectangle(left,(h-side)/2,side,side),9);
                NocturneIcons.Draw(g,Icon,new RectangleF(left+(side-20)/2f,h/2f-10,20,20),Selected?lime:ink);
                bool has=Reading!=null && Reading.Percent.HasValue;
                int level=has?Math.Min(100,Math.Max(0,Reading.Percent.Value)):0;
                Color levelColor=!has || Reading.IsLastKnown?muted:level<15?NocturneTheme.Danger:lime;
                using(var brush=new SolidBrush(levelColor))g.FillEllipse(brush,left+side-6,(h+side)/2-6,7,7);
                using(var f=new Font("Segoe UI Semibold",narrow?13:14,GraphicsUnit.Pixel))
                    NocturneSettingsText.DrawText(g,Text,f,new Rectangle(start,h/2-20,w-start-(narrow?58:86),21),NocturneTheme.Ink,flags|TextFormatFlags.NoPadding);
                using(var f=new Font("Segoe UI",12,GraphicsUnit.Pixel))
                    NocturneSettingsText.DrawText(g,Model,f,new Rectangle(start,h/2,w-start-(narrow?8:20),18),muted,flags|TextFormatFlags.NoPadding);
                using(var f=new Font("Segoe UI",12,GraphicsUnit.Pixel))
                    NocturneSettingsText.DrawText(g,has ? (Reading.IsLastKnown?"~":"")+level+"%" : "—",
                        f,new Rectangle(w-68,h/2-18,44,19),levelColor,flags|TextFormatFlags.Right);
                if(!narrow)
                {
                    int x=w-83,y=h/2-13;
                    using(var pen=new Pen(levelColor,1.1f))
                    {
                        NocturneTheme.DrawRounded(g,pen,new Rectangle(x,y,15,9),2);
                        g.DrawLine(pen,x+17,y+3,x+17,y+6);
                    }
                    if(level>0)using(var b=new SolidBrush(levelColor))g.FillRectangle(b,x+2,y+2,11*level/100f,5);
                    if(has && Reading.Charging)
                        using(var pen=new Pen(NocturneTheme.Ink,1.5f))
                            g.DrawLines(pen,new[]{new Point(x-5,y-1),new Point(x-9,y+5),new Point(x-5,y+5),new Point(x-8,y+10)});
                }
            }
            else
            {
                if(Child && Selected)
                {
                    using(var pen=new Pen(lime,2))
                        g.DrawLine(pen,1,h/5,1,h*4/5);
                }
                else if(Child && (branchAbove || branchBelow))
                {
                    int mid=h/2;
                    using(var pen=new Pen(Color.FromArgb(60,66,74)))
                    {
                        if(branchAbove && branchBelow)
                        {
                            g.DrawLine(pen,1,0,1,h);
                            g.DrawLine(pen,1,mid,6,mid);
                        }
                        else if(branchBelow)
                        {
                            g.DrawArc(pen,1,mid,10,10,180,90);
                            g.DrawLine(pen,1,mid+5,1,h);
                        }
                        else
                        {
                            g.DrawLine(pen,1,0,1,mid-5);
                            g.DrawArc(pen,1,mid-10,10,10,90,90);
                        }
                    }
                }
                int left=Child && !narrow?13:9;
                NocturneIcons.Draw(g,Icon,new RectangleF(left,h/2f-8.5f,17,17),Selected?lime:muted);
                int extra=Selected||HasUpdate?(narrow?14:19):5;
                using(var f=new Font(Selected?"Segoe UI Semibold":"Segoe UI",narrow?13:14,GraphicsUnit.Pixel))
                    NocturneSettingsText.DrawText(g,Text,f,new Rectangle(left+23,0,w-left-23-extra,h),ink,flags|TextFormatFlags.NoPadding);
                if(Selected||HasUpdate)
                    using(var b=new SolidBrush(HasUpdate?Color.FromArgb(250,193,111):lime))
                        g.FillEllipse(b,w-14,h/2-2,5,5);
            }
            g.Restore(saved);
        }
    }

    internal sealed class NocturneSettingsOption : NocturneSettingsClickable
    {
        internal bool Segment { get; set; }
        internal OverlayCorner Corner { get; set; }
        private bool selected;
        internal bool Selected
        {
            get { return selected; }
            set { selected = value; AccessibleDescription = value ? "Выбрано" : ""; Invalidate(); }
        }

        public NocturneSettingsOption()
        {
            Font = new Font("Segoe UI Semibold", 14, FontStyle.Regular, GraphicsUnit.Pixel);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            e.Graphics.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
            bool hasCorner = !Segment;
            var bounds = new RectangleF(.5f, .5f, Width - 1f, Height - 1f);
            Color background = Selected ? hasCorner ? Color.FromArgb(29, 43, 25) : Color.FromArgb(51, 56, 64) :
                Hovered ? Color.FromArgb(39, 44, 52) : hasCorner ? Color.FromArgb(27, 32, 38) : Color.Transparent;
            if (background.A > 0)
            {
                using (var brush = new SolidBrush(background))
                    NocturneTheme.FillRounded(e.Graphics, brush, bounds, Segment ? 8 : 10);
            }
            if (!Segment || Selected || Focused)
            {
                Color border = Focused ? NocturneTheme.Accent : Selected && hasCorner ? Color.FromArgb(73, 104, 51) : Color.FromArgb(48, 54, 62);
                using (var pen = new Pen(border))
                    NocturneTheme.DrawRounded(e.Graphics, pen, bounds, Segment ? 8 : 10);
            }
            Color foreground = Selected && hasCorner ? Color.FromArgb(220, 247, 196) :
                Selected || Hovered ? NocturneTheme.Ink : NocturneTheme.Muted;
            if (hasCorner)
            {
                DrawMonitor(e.Graphics, new RectangleF(11, (Height - 14) / 2f, 18, 14), Corner,
                    Selected ? NocturneTheme.Accent : NocturneTheme.Muted);
                NocturneSettingsText.DrawText(e.Graphics, Text, Font, new Rectangle(39, 0, Width - 47, Height), foreground,
                    TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
            }
            else
            {
                NocturneSettingsText.DrawText(e.Graphics, Text, Font, ClientRectangle, foreground,
                    TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter | TextFormatFlags.HorizontalCenter);
            }
        }

        private static void DrawMonitor(Graphics graphics, RectangleF bounds, OverlayCorner corner, Color color)
        {
            using (var pen = new Pen(color, 1.1f))
                graphics.DrawRectangle(pen, bounds.X, bounds.Y, bounds.Width, bounds.Height);
            float x = corner == OverlayCorner.TopLeft || corner == OverlayCorner.BottomLeft ? bounds.X + 3 : bounds.Right - 8;
            float y = corner == OverlayCorner.TopLeft || corner == OverlayCorner.TopRight ? bounds.Y + 3 : bounds.Bottom - 6;
            using (var brush = new SolidBrush(color))
                graphics.FillRectangle(brush, x, y, 5, 3);
        }
    }

    internal sealed class NocturneSettingsIconButton : NocturneSettingsClickable
    {
        internal NocturneIcon Icon { get; set; }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            if (Hovered || Pressed || Focused || Icon == NocturneIcon.Pinned)
            {
                using (var brush = new SolidBrush(Pressed || Icon == NocturneIcon.Pinned ?
                    Color.FromArgb(54, 60, 69) : Color.FromArgb(43, 49, 57)))
                    NocturneTheme.FillRounded(e.Graphics, brush, new RectangleF(1, 1, Width - 2, Height - 2), 8);
                if (Focused)
                {
                    using (var pen = new Pen(NocturneTheme.Accent))
                        NocturneTheme.DrawRounded(e.Graphics, pen, new RectangleF(.5f, .5f, Width - 1, Height - 1), 8);
                }
            }
            float size = Math.Min(18, Math.Min(Width, Height) - 10);
            NocturneIcons.Draw(e.Graphics, Icon, new RectangleF((Width - size) / 2f, (Height - size) / 2f, size, size),
                Hovered || Focused || Icon == NocturneIcon.Pinned ? NocturneTheme.Ink : NocturneTheme.Muted);
        }
    }

    internal sealed class NocturneSettingsGlyph : Control
    {
        internal NocturneIcon Icon { get; set; }
        public NocturneSettingsGlyph()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                ControlStyles.OptimizedDoubleBuffer | ControlStyles.SupportsTransparentBackColor, true);
            BackColor = Color.Transparent;
            TabStop = false;
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            NocturneIcons.Draw(e.Graphics, Icon, ClientRectangle, ForeColor);
        }
    }

    internal sealed class NocturneSettingsStatusDot : Control
    {
        internal Color Color { get; set; }
        public NocturneSettingsStatusDot()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                ControlStyles.OptimizedDoubleBuffer | ControlStyles.SupportsTransparentBackColor, true);
            BackColor = Color.Transparent;
            TabStop = false;
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            using (var brush = new SolidBrush(Color.FromArgb(24, Color)))
                e.Graphics.FillEllipse(brush, -4, -4, Width + 8, Height + 8);
            using (var brush = new SolidBrush(Color))
                e.Graphics.FillEllipse(brush, 0, 0, Width, Height);
        }
    }

    internal sealed class NocturneSettingsDivider : Control
    {
        public NocturneSettingsDivider()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.SupportsTransparentBackColor, true);
            BackColor = Color.Transparent;
            TabStop = false;
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            using (var pen = new Pen(Color.FromArgb(48, 53, 61)))
                e.Graphics.DrawLine(pen, 0, 0, Width, 0);
        }
    }

    internal class NocturneSettingsCard : Panel
    {
        internal int Radius { get; set; }
        internal bool Dark { get; set; }
        public NocturneSettingsCard()
        {
            Radius = 12;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                ControlStyles.OptimizedDoubleBuffer | ControlStyles.SupportsTransparentBackColor, true);
            BackColor = Color.FromArgb(23, 27, 33);
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            var bounds = new RectangleF(.5f, .5f, Width - 1f, Height - 1f);
            using (var brush = new SolidBrush(Dark ? Color.FromArgb(17, 21, 26) : Color.FromArgb(28, 33, 39)))
                NocturneTheme.FillRounded(e.Graphics, brush, bounds, Radius);
            using (var pen = new Pen(Color.FromArgb(48, 53, 61)))
                NocturneTheme.DrawRounded(e.Graphics, pen, bounds, Radius);
        }
    }

    internal class NocturneResponsiveScrollPanel : NocturneScrollPanel
    {
        [DllImport("user32.dll")]
        private static extern bool ShowScrollBar(IntPtr window, int bar, bool show);

        internal void HideHorizontalScrollBar()
        {
            // A resize can leave AutoScroll using the previous two-column bounds.
            // Recompute the virtual area before touching the native scrollbars.
            PerformLayout();
            HorizontalScroll.Visible = false;
            if (IsHandleCreated)
                ShowScrollBar(Handle, 0, false);
        }
    }

    internal sealed class NocturneTrayPreview : Control
    {
        private Bitmap first, second;

        internal NocturneTrayPreview()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            BackColor = Color.FromArgb(17, 21, 26);
            AccessibleRole = AccessibleRole.Graphic;
            TabStop = false;
        }

        internal void UpdateIcons(bool shared, TrayDesign design)
        {
            if (first != null) first.Dispose();
            if (second != null) second.Dispose();
            using (var icon = shared ? TrayIcons.CreateShared(false, design) :
                TrayIcons.CreateNumber(57, Color.FromArgb(129, 203, 255), design: design, charging: true, frame: 9))
                first = icon.ToBitmap();
            second = null;
            if (!shared)
                using (var icon = TrayIcons.CreateNumber(76, Color.FromArgb(117, 230, 169), design: design, charging: true, frame: 9))
                    second = icon.ToBitmap();
            AccessibleName = shared ? "Общий значок трея" : "Значки трея: наушники 57%, мышь 76%";
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            if (first == null) return;
            int count = second == null ? 1 : 2;
            int size = Math.Max(1, Math.Min(Height / 2, Math.Min(Width / 3, 64 * DeviceDpi / 96)));
            int gap = Math.Max(4, size / 4);
            int x = (Width - count * size - (count - 1) * gap) / 2;
            int y = (Height - size) / 2;
            e.Graphics.InterpolationMode = InterpolationMode.NearestNeighbor;
            e.Graphics.PixelOffsetMode = PixelOffsetMode.Half;
            e.Graphics.DrawImage(first, x, y, size, size);
            if (second != null) e.Graphics.DrawImage(second, x + size + gap, y, size, size);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                if (first != null) first.Dispose();
                if (second != null) second.Dispose();
            }
            base.Dispose(disposing);
        }
    }

    internal sealed class NocturneSettingsPreview : Control
    {
        internal Func<bool> ReadRuntime;
        private static readonly Font PreviewFont = new Font("Segoe UI", 13, FontStyle.Regular, GraphicsUnit.Pixel);
        private static readonly Font DeviceFont = new Font("Segoe UI Semibold", 13, FontStyle.Regular, GraphicsUnit.Pixel);
        private static readonly Font PercentFont = new Font("Segoe UI Semibold", 17, FontStyle.Regular, GraphicsUnit.Pixel);
        private OverlayCorner corner;
        private int transparency;
        private bool showDpi;
        internal bool ShowDpi
        {
            set { showDpi = value; Invalidate(); }
        }
        internal OverlayCorner Corner
        {
            get { return corner; }
            set { corner = value; Invalidate(); }
        }
        internal int Transparency
        {
            set { if (transparency != value) { transparency = value; Invalidate(); } }
        }

        public NocturneSettingsPreview()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                ControlStyles.OptimizedDoubleBuffer | ControlStyles.SupportsTransparentBackColor | ControlStyles.ResizeRedraw, true);
            BackColor = Color.Transparent;
            TabStop = false;
            AccessibleRole = AccessibleRole.Graphic;
            AccessibleName = "Предпросмотр положения оверлея";
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            e.Graphics.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
            if(Width<4 || Height<4) return;
            float sy = Math.Min(DeviceDpi / 96f * 1.65f, Math.Min(Height / 158f, Width / 202f));
            float sx = sy;
            using (var brush = new LinearGradientBrush(ClientRectangle, Color.FromArgb(26,35,44), Color.FromArgb(12,16,22), 50f))
                NocturneTheme.FillRounded(e.Graphics, brush, new RectangleF(.5f, .5f, Width - 1, Height - 1), 14 * sx);
            using (var pen = new Pen(Color.FromArgb(45, 51, 59)))
                NocturneTheme.DrawRounded(e.Graphics, pen, new RectangleF(.5f, .5f, Width - 1, Height - 1), 14 * sx);
            using (var brush = new SolidBrush(Color.FromArgb(56, 121, 145, 165)))
                for (int dotY = (int)(34*sy); dotY < Height - 12; dotY += Math.Max(8, (int)(12 * sy)))
                    for (int dotX = 18; dotX < Width - 12; dotX += Math.Max(8, (int)(12 * sx)))
                        e.Graphics.FillEllipse(brush, dotX, dotY, sx, sy);
            NocturneSettingsText.DrawText(e.Graphics, "Предпросмотр", PreviewFont,
                new Rectangle((int)(24 * sx), (int)(7 * sy), (int)(150 * sx), (int)(22 * sy)), NocturneTheme.Muted,
                TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter);
            using (var brush = new SolidBrush(NocturneTheme.Accent))
                e.Graphics.FillEllipse(brush, 13 * sx, 15 * sy, 5 * sx, 5 * sy);
            bool runtime=ReadRuntime!=null && ReadRuntime();
            float overlayWidth = (runtime?158:105) * sx;
            float overlayHeight = (showDpi ? 84 : 68) * sy;
            bool left = corner == OverlayCorner.TopLeft || corner == OverlayCorner.BottomLeft;
            bool bottom = corner == OverlayCorner.BottomLeft || corner == OverlayCorner.BottomRight;
            int panelX = (int)(left ? 19 * sx : Width - 19 * sx - overlayWidth);
            int panelY = (int)(bottom ? Height - 23 * sy - overlayHeight : 31 * sy);
            using (var panel = new Bitmap((int)Math.Ceiling(overlayWidth) + 2, (int)Math.Ceiling(overlayHeight) + 2))
            using (var graphics = Graphics.FromImage(panel))
            using (var attributes = new ImageAttributes())
            {
                graphics.SmoothingMode = SmoothingMode.AntiAlias;
                graphics.ScaleTransform(sx, sy);
                DrawPanel(graphics,runtime);
                attributes.SetColorMatrix(new ColorMatrix { Matrix33 = 1 - transparency / 100f });
                e.Graphics.DrawImage(panel, new Rectangle(panelX, panelY, panel.Width, panel.Height),
                    0, 0, panel.Width, panel.Height, GraphicsUnit.Pixel, attributes);
            }
        }

        private void DrawPanel(Graphics graphics,bool runtime)
        {
            const float sx = 1, sy = 1;
            int overlayWidth=runtime?158:105;
            const float x = 1, y = 1;
            var overlay = new RectangleF(x, y, overlayWidth, showDpi ? 84 : 68);
            using (var brush = new SolidBrush(Color.FromArgb(15, 19, 26)))
                NocturneTheme.FillRounded(graphics, brush, overlay, 9 * sx);
            using (var pen = new Pen(Color.FromArgb(62, 72, 85)))
                NocturneTheme.DrawRounded(graphics, pen, overlay, 9 * sx);
            using (var pen = new Pen(Color.FromArgb(52, 60, 71)))
                graphics.DrawLine(pen, x + 1, y + 33 * sy, x + overlayWidth - 1, y + 33 * sy);
            NocturneIcons.Draw(graphics, NocturneIcon.Headset, new RectangleF(x + 10 * sx, y + 7 * sy, 19 * sx, 19 * sy), BatteryOverlay.HealthyCharge);
            NocturneIcons.Draw(graphics, NocturneIcon.Mouse, new RectangleF(x + 12 * sx, y + (showDpi ? 47 : 40) * sy, 17 * sx, 19 * sy), BatteryOverlay.HealthyCharge);
            var right=TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter | TextFormatFlags.Right;
            if(runtime)
            {
                NocturneSettingsText.DrawText(graphics,"↓ ≈ 19 ч",PreviewFont,new Rectangle(31,2,70,30),Color.FromArgb(168,218,250),right);
                NocturneSettingsText.DrawText(graphics,"↑ ≈ 25 мин",PreviewFont,new Rectangle(30,35,71,30),NocturneTheme.Accent,right);
            }
            NocturneSettingsText.DrawText(graphics,"57%",PercentFont,new Rectangle(overlayWidth-55,2,47,30),NocturneTheme.Ink,right);
            if (showDpi)
                NocturneSettingsText.DrawText(graphics, "1600 DPI", DeviceFont,
                    new Rectangle(overlayWidth-90, 60, 82, 18), TrayIcons.MouseNumberColor,
                    TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter | TextFormatFlags.Right);
            NocturneSettingsText.DrawText(graphics, "76%", PercentFont,
                new Rectangle(overlayWidth-55,35,47,30), NocturneTheme.Ink,
                TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter | TextFormatFlags.Right);
        }
    }

    internal sealed class NocturneSettingsAnimationPreview : Control
    {
        private const int OverlayWidth = 103;
        private const int OverlayHeight = 68;
        private static readonly Color Ink = Color.FromArgb(240, 244, 249);
        private static readonly Font Digits = new Font("Segoe UI Semibold", 18, FontStyle.Regular, GraphicsUnit.Pixel);
        private readonly bool restored;
        private readonly GraphicsPath headset = BatteryOverlay.CreateHeadsetGlyph();
        private readonly GraphicsPath mouse = BatteryOverlay.CreateMouseGlyph();
        private readonly System.Windows.Forms.Timer timer = new System.Windows.Forms.Timer { Interval = 16 };
        private readonly Stopwatch clock = new Stopwatch();
        private DisconnectAnimation disconnect;
        private RestoreAnimation restore;

        internal DisconnectAnimation Disconnect
        {
            get { return disconnect; }
            set { disconnect = value; Invalidate(); }
        }
        internal RestoreAnimation Restore
        {
            get { return restore; }
            set { restore = value; Invalidate(); }
        }

        public NocturneSettingsAnimationPreview(bool restored)
        {
            this.restored = restored;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                ControlStyles.OptimizedDoubleBuffer | ControlStyles.SupportsTransparentBackColor, true);
            BackColor = Color.Transparent;
            TabStop = false;
            AccessibleRole = AccessibleRole.Graphic;
            AccessibleName = restored ? "Оверлей: предпросмотр восстановления связи" : "Оверлей: предпросмотр потери связи";
            timer.Tick += delegate
            {
                if (clock.ElapsedMilliseconds >= DeviceLinkVisuals.AnimationMs)
                {
                    timer.Stop();
                    clock.Stop();
                }
                Invalidate();
            };
        }

        internal void Play()
        {
            clock.Restart();
            timer.Start();
            Invalidate();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                timer.Dispose();
                headset.Dispose();
                mouse.Dispose();
            }
            base.Dispose(disposing);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            e.Graphics.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
            var bounds = new RectangleF(.5f, .5f, Width - 1, Height - 1);
            using (var brush = new SolidBrush(Color.FromArgb(20, 24, 29)))
                NocturneTheme.FillRounded(e.Graphics, brush, bounds, 10);

            float progress = clock.IsRunning ? Math.Min(1f, clock.ElapsedMilliseconds / (float)DeviceLinkVisuals.AnimationMs) : 1f;
            GraphicsState state = e.Graphics.Save();
            float scale = Math.Min(DeviceDpi / 96f * 1.6f, Math.Min(Width / 125f, Height / 84f));
            e.Graphics.TranslateTransform((Width - OverlayWidth * scale) / 2f, (Height - OverlayHeight * scale) / 2f);
            e.Graphics.ScaleTransform(scale, scale);
            using (var brush = new SolidBrush(Color.FromArgb(21, 26, 34)))
                NocturneTheme.FillRounded(e.Graphics, brush, new RectangleF(0, 0, OverlayWidth, OverlayHeight), 8);
            using (GraphicsPath edge = NocturneTheme.Rounded(new RectangleF(1, 1, OverlayWidth - 2, OverlayHeight - 2), 8))
            using (var border = new Pen(Color.FromArgb(62, 72, 85)))
            {
                e.Graphics.DrawPath(border, edge);
                e.Graphics.DrawLine(border, 12, 34, OverlayWidth - 12, 34);
            }

            if (restored && !clock.IsRunning)
            {
                using (var fill = new SolidBrush(BatteryOverlay.HealthyCharge))
                {
                    e.Graphics.FillPath(fill, headset);
                    e.Graphics.TranslateTransform(0, 34);
                    e.Graphics.FillPath(fill, mouse);
                    e.Graphics.TranslateTransform(0, -34);
                }
                DrawPercent(e.Graphics, "57%", 0);
                DrawPercent(e.Graphics, "76%", 34);
            }
            else
            {
                DeviceLinkVisuals.Draw(e.Graphics, headset, new Rectangle(0, 0, OverlayWidth, 34), !restored, progress, disconnect, restore);
                DeviceLinkVisuals.Draw(e.Graphics, mouse, new Rectangle(0, 34, OverlayWidth, 34), !restored, progress, disconnect, restore);
            }
            e.Graphics.Restore(state);
        }

        private static void DrawPercent(Graphics graphics, string value, float y)
        {
            using (var brush = new SolidBrush(Ink))
            using (var align = new StringFormat())
            {
                align.Alignment = StringAlignment.Far;
                align.LineAlignment = StringAlignment.Center;
                graphics.DrawString(value, Digits, brush, new RectangleF(42, y, 53, 34), align);
            }
        }
    }

    internal class NocturneSettingsComboBox : Control
    {
        private const int CornerRadius = 8;
        private readonly List<object> items = new List<object>();
        private int selectedIndex = -1;
        private ToolStripDropDownMenu optionsMenu;

        public NocturneSettingsComboBox()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                ControlStyles.OptimizedDoubleBuffer | ControlStyles.Opaque | ControlStyles.ResizeRedraw, true);
            BackColor = Color.FromArgb(32, 37, 44);
            ForeColor = NocturneTheme.Ink;
            Font = new Font("Segoe UI Semibold", 15, FontStyle.Regular, GraphicsUnit.Pixel);
            AccessibleRole = AccessibleRole.ComboBox;
        }

        public List<object> Items { get { return items; } }
        public bool DroppedDown { get { return optionsMenu != null && optionsMenu.Visible; } }
        public event EventHandler SelectedIndexChanged;

        protected override bool IsInputKey(Keys key)
        {
            if(key==Keys.Up || key==Keys.Down || key==Keys.Home || key==Keys.End) return true;
            return base.IsInputKey(key);
        }

        protected override void OnVisibleChanged(EventArgs e)
        {
            if(!Visible) CloseOptions();
            base.OnVisibleChanged(e);
        }

        public int SelectedIndex
        {
            get { return selectedIndex; }
            set
            {
                if (value < -1 || value >= items.Count) throw new ArgumentOutOfRangeException("value");
                if (selectedIndex == value) return;
                selectedIndex = value;
                EventHandler handler = SelectedIndexChanged;
                if (handler != null) handler(this, EventArgs.Empty);
                Invalidate();
            }
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left || !Enabled) return;
            Focus();
            if (optionsMenu == null) ShowOptions();
            else CloseOptions();
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (e.KeyCode == Keys.F4 || e.KeyData==Keys.Space || (e.Alt && (e.KeyCode == Keys.Down || e.KeyCode == Keys.Up)))
            {
                e.Handled = e.SuppressKeyPress = true;
                if (optionsMenu == null) ShowOptions();
                else CloseOptions();
                return;
            }
            if (e.Modifiers!=Keys.None || Items.Count == 0) return;
            int next = SelectedIndex;
            if (e.KeyCode == Keys.Down) next = Math.Min(Items.Count - 1, SelectedIndex + 1);
            else if (e.KeyCode == Keys.Up) next = Math.Max(0, SelectedIndex - 1);
            else if (e.KeyCode == Keys.Home) next = 0;
            else if (e.KeyCode == Keys.End) next = Items.Count - 1;
            else return;
            SelectedIndex = next;
            e.Handled = e.SuppressKeyPress = true;
        }

        private void ShowOptions()
        {
            if (optionsMenu != null || !Enabled || Items.Count == 0 || !Visible) return;
            var popup = new ToolStripDropDownMenu { CanOverflow = Items.Count > 6, DropShadowEnabled = false };
            // Adding and styling each option can otherwise lay out the entire menu repeatedly.
            popup.SuspendLayout();
            try
            {
                for (int i = 0; i < Items.Count; i++)
                {
                    var item = new ToolStripMenuItem(Items[i].ToString()) { Checked = i == SelectedIndex, Tag = i };
                    item.Click += OptionSelected;
                    popup.Items.Add(item);
                }
                int menuWidth = Math.Max(Width, MinimumMenuWidth);
                NocturneMenuRenderer.StyleDropDown(popup, Math.Max(80, menuWidth - 12));
                ConfigureMenu(popup);
                foreach (ToolStripItem item in popup.Items) item.Size = new Size(item.Width, MenuRowHeight);
                popup.MinimumSize = new Size(menuWidth, 0);
                popup.MaximumSize = new Size(menuWidth, Items.Count > 6 ? 6 * MenuRowHeight + 12 : 0);
            }
            finally
            {
                popup.ResumeLayout(false);
            }
            optionsMenu = popup;
            popup.Closing += delegate(object sender, ToolStripDropDownClosingEventArgs e)
            {
                if (e.CloseReason == ToolStripDropDownCloseReason.AppClicked &&
                    RectangleToScreen(ClientRectangle).Contains(Cursor.Position))
                    e.Cancel = true;
            };
            popup.Closed += delegate
            {
                if (optionsMenu == popup) optionsMenu = null;
                if (!IsDisposed && IsHandleCreated)
                {
                    BeginInvoke(new Action(() =>
                    {
                        popup.Dispose();
                        Invalidate();
                        Form form = FindForm();
                        if (form != null) form.Invalidate(true);
                    }));
                }
                else popup.Dispose();
            };
            Rectangle workingArea = Screen.FromControl(this).WorkingArea;
            int below = workingArea.Bottom - PointToScreen(new Point(0, Height)).Y;
            int above = PointToScreen(Point.Empty).Y - workingArea.Top;
            var direction = below < Math.Min(Items.Count, 6) * MenuRowHeight + 12 && above > below ?
                ToolStripDropDownDirection.AboveRight : ToolStripDropDownDirection.BelowRight;
            popup.Show(this, new Point(0, direction == ToolStripDropDownDirection.BelowRight ? Height : 0), direction);
            if (SelectedIndex >= 0 && SelectedIndex < popup.Items.Count)
            {
                popup.Select();
                popup.Items[SelectedIndex].Select();
            }
            Invalidate();
        }

        protected virtual int MinimumMenuWidth { get { return Width; } }
        protected virtual int MenuRowHeight { get { return 34; } }
        protected virtual void ConfigureMenu(ToolStripDropDownMenu menu) { }

        private void OptionSelected(object sender, EventArgs e)
        {
            var item = (ToolStripMenuItem)sender;
            SelectedIndex = (int)item.Tag;
            CloseOptions();
            if (!IsDisposed) Focus();
        }

        private void CloseOptions()
        {
            if (optionsMenu != null) optionsMenu.Close();
        }

        protected override void OnEnabledChanged(EventArgs e)
        {
            base.OnEnabledChanged(e);
            if (!Enabled) CloseOptions();
            Invalidate();
        }

        protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
        protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }

        protected override void OnSizeChanged(EventArgs e)
        {
            base.OnSizeChanged(e);
            if (Width <= 0 || Height <= 0) return;
            Region previous = Region;
            using (GraphicsPath path = NocturneTheme.Rounded(new RectangleF(0, 0, Width, Height), CornerRadius))
                Region = new Region(path);
            if (previous != null) previous.Dispose();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            Graphics graphics = e.Graphics;
            graphics.SmoothingMode = SmoothingMode.AntiAlias;
            graphics.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
            var bounds = new RectangleF(.5f, .5f, Width - 1f, Height - 1f);
            using (var brush = new SolidBrush(BackColor))
                NocturneTheme.FillRounded(graphics, brush, bounds, CornerRadius);
            using (var pen = new Pen(Focused ? Color.FromArgb(113, 128, 145) : Color.FromArgb(55, 61, 69)))
                NocturneTheme.DrawRounded(graphics, pen, bounds, CornerRadius);
            string text = SelectedIndex >= 0 && SelectedIndex < Items.Count ? Items[SelectedIndex].ToString() : "";
            NocturneSettingsText.DrawText(graphics, text, Font, new Rectangle(10, 0, Width - 42, Height), ForeColor,
                TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
            using (var pen = new Pen(NocturneTheme.Muted, 1.4f) { StartCap = LineCap.Round, EndCap = LineCap.Round })
            {
                float x = Width - 20;
                float y = Height / 2f - 2;
                graphics.DrawLines(pen, new[] { new PointF(x - 3, y), new PointF(x, y + 3), new PointF(x + 3, y) });
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) CloseOptions();
            base.Dispose(disposing);
        }
    }
}
