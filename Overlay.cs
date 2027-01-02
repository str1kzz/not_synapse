using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace BarracudaOverlay
{
    internal static class Program
    {
        [STAThread]
        private static void Main(string[] args)
        {
            if (UpdateInstaller.TryRunWorker(args))
                return;
            UpdateInstaller startup = UpdateInstaller.ReadStartup(args);
            bool firstInstance;
            Mutex instance;
            using (var updateGate = new Mutex(false, UpdateInstaller.GateName))
            {
                if (startup == null && !UpdateInstaller.TryEnter(updateGate))
                    return;
                try { instance = new Mutex(true, @"Local\PeripheralBatteryOverlay", out firstInstance); }
                finally { if (startup == null) updateGate.ReleaseMutex(); }
            }
            using (instance)
            {
                if (!firstInstance)
                    return;

                SetProcessDPIAware();
                Application.EnableVisualStyles();
                using (var overlay = new BatteryOverlay(startup == null ? UpdateState.Idle : startup.State))
                {
                    if (startup != null)
                        overlay.Shown += delegate { overlay.BeginInvoke((Action)startup.ConfirmStartup); };
                    Application.Run(overlay);
                }
            }
        }

        [DllImport("user32.dll")]
        private static extern bool SetProcessDPIAware();
    }

    internal static class BatteryTime
    {
        internal static string Text(int minutes)
        {
            if (minutes < 60) return minutes + " мин";
            return minutes / 60 + " ч" + (minutes % 60 == 0 ? "" : " " + minutes % 60 + " мин");
        }

        internal static bool Full(BatteryStatus reading)
        {
            return reading.Percent == 100 && !reading.IsLastKnown && !reading.AmbiguousSource && reading.Link == HeadsetLink.Connected &&
                reading.ChargingKnown && (reading.Charging || reading.ExternalPower);
        }

        internal static string Detail(BatteryStatus reading)
        {
            if (Full(reading)) return "Заряжено";
            if (!reading.CanEstimate || !reading.RemainingMinutes.HasValue) return reading.Detail;
            return (reading.ForecastIsFallback ? "По истории ≈ " : "≈ ") + Text(reading.RemainingMinutes.Value) +
                (reading.Charging ? " до 100%" : " до разряда");
        }

        internal static string Compact(BatteryStatus reading)
        {
            if (Full(reading)) return "Полный";
            if (!reading.CanEstimate) return null;
            if (!reading.RemainingMinutes.HasValue) return reading.HasOtherForecastHistory ? null : "Замер";
            return (reading.Charging ? "↑ ≈ " : "↓ ≈ ") + Text(reading.RemainingMinutes.Value);
        }

        private static string TooltipPart(BatteryStatus reading)
        {
            if (!reading.Percent.HasValue || reading.Link == HeadsetLink.Disconnected) return "—";
            string value = reading.Percent.Value + "%";
            if (reading.IsLastKnown) return value + " ранее";
            if (Full(reading)) return value;
            if (reading.CanEstimate && reading.RemainingMinutes.HasValue)
                return value + (reading.Charging ? " ↑" : " ↓") + Text(reading.RemainingMinutes.Value);
            return value + (reading.ChargingKnown && reading.Charging ? " ↑" : "");
        }

        internal static string SharedTooltip(BatteryStatus headset, BatteryStatus mouse, bool update)
        {
            string first = TooltipPart(headset), second = TooltipPart(mouse);
            string text = "Гарнитура " + first + " · Мышь " + second;
            if (update)
            {
                text = "Обновление · " + text;
                if (text.Length > 63) text = "Обновление · Гарн. " + first + " · Мышь " + second;
            }
            return text.Length <= 63 ? text : text.Substring(0, 63);
        }
    }

    internal sealed partial class BatteryOverlay : Form
    {
        private const int CompactWidth = 103;
        private const int RuntimeMinWidth = 132;
        private int OverlayHeight { get { return settings.ShowDpi ? 84 : 68; } }
        private volatile bool pollDpi;
        private string mouseDpi;
        private const float ReadingRightInset = 8.5f;
        private const float RuntimeGap = 5f;
        private const int ChargingAnimationMs = 2400;
        private const int HotkeyMessage = 0x0312;
        private const int ChordMessage = 0x8001;
        private const int NcHitTestMessage = 0x0084;
        private const int SettingChangeMessage = 0x001A;
        private const int ExitSizeMoveMessage = 0x0232;
        private const int ExtendedStyle = -20;
        private const int Transparent = 0x20;
        private const int Layered = 0x80000;
        private const uint UseLayeredAlpha = 0x02;
        private static readonly Color Ink = Color.FromArgb(240, 244, 249);
        internal static readonly Color HealthyCharge = Color.FromArgb(117, 230, 169);
        private static readonly Color Muted = Color.FromArgb(164, 176, 191);
        private static readonly Color RuntimeInk = Color.FromArgb(168, 218, 250);
        private static readonly Color MicrophoneMutedInk = Color.FromArgb(255, 158, 149);
        private static readonly Color PanelBorder = Color.FromArgb(62, 72, 85);
        private static readonly int[] ChargingGlowOpacity = { 25, 22, 18, 13, 8, 5 };
        private const string SynMusicName = "Музыка Syn";
        private readonly CancellationTokenSource cancellation = new CancellationTokenSource();
        private readonly System.Windows.Forms.Timer linkTimer = new System.Windows.Forms.Timer { Interval = 16 };
        private readonly System.Windows.Forms.Timer chargingTimer = new System.Windows.Forms.Timer { Interval = 33 };
        private readonly Stopwatch chargingClock = new Stopwatch();
        private bool chargingMotionEnabled = ReadClientAreaAnimation();
        private readonly GraphicsPath headsetGlyph = CreateHeadsetGlyph();
        private readonly GraphicsPath mouseGlyph = CreateMouseGlyph();
        private readonly GraphicsPath chargingBolt = CreateChargingBolt();
        private readonly ContextMenuStrip menu = new ContextMenuStrip();
        private readonly ToolStripMenuItem visibilityItem;
        private readonly ToolStripMenuItem moveItem;
        private readonly NocturneActionItem runtimeItem;
        private readonly BatteryForecast headsetForecast, mouseForecast;
        private readonly ToolStripMenuItem equalizerItem;
        private readonly ToolStripMenuItem equalizerStatus = new ToolStripMenuItem { Enabled = false };
        private readonly NocturneSynapseActionItem synapseAction = new NocturneSynapseActionItem();
        private readonly ToolStripSeparator synapseSeparator = new ToolStripSeparator();
        private readonly HeadsetEqualizer equalizer = new HeadsetEqualizer();
        private readonly HeadsetSnapshotQueue snapshots = new HeadsetSnapshotQueue();
        private readonly HeadsetPresetStore presets = HeadsetPresetStore.Load();
        private readonly List<NocturnePresetItem> equalizerPresets = new List<NocturnePresetItem>();
        private readonly NocturnePresetItem[] customPresetItems = new NocturnePresetItem[HeadsetPresetStore.MaximumCustomPresets];
        private NocturneMenuSectionItem customPresetSection;
        private NocturneActionItem createPresetItem;
        private readonly HeadsetAutoOff autoOff = new HeadsetAutoOff();
        private readonly LightingControl lighting = new LightingControl();
        private IntPtr displayNotification;
        private readonly HeadsetMicrophone microphone = new HeadsetMicrophone();
        private readonly HeadsetAutoOffMenu autoOffMenu;
        private readonly Font digits = new Font("Segoe UI Semibold", 18, FontStyle.Regular, GraphicsUnit.Pixel);
        private readonly Font runtimeDigits = new Font("Segoe UI Semibold", 11, FontStyle.Regular, GraphicsUnit.Pixel);
        private readonly float runtimeHintOffset;
        private readonly DeviceIndicator headset;
        private readonly DeviceIndicator mouse;
        private readonly NotifyIcon sharedTray;
        private readonly Icon sharedTrayIcon;
        private Icon sharedChargingIcon;
        private readonly System.Windows.Forms.Timer trayChargingTimer = new System.Windows.Forms.Timer { Interval = 125 };
        private readonly Stopwatch trayChargingClock = new Stopwatch();
        private readonly Icon sharedUpdateTrayIcon;
        private readonly NocturneActionItem updateTrayItem;
        private readonly UpdateNotificationPreference updateNotificationPreference;
        private readonly System.Windows.Forms.Timer updateReminderTimer;
        private NocturneUpdateNotification updateNotification;
        private Version availableUpdate;
        private readonly string settingsPath;
        private OverlaySettings settings;
        private Dictionary<Keys, int> registeredShortcuts = new Dictionary<Keys, int>();
        private IntPtr hotkeyWindow;
        private IntPtr keyboardHook;
        private KeyboardHookProc keyboardHookProc;
        private readonly HashSet<Keys> consumedKeys = new HashSet<Keys>();
        private SettingsDialog settingsDialog;
        private BasiliskLocalRuntime localActions;
        private BasiliskGameSlotRuntime gameSlots;
        private bool openingSettings;
        private BasiliskLightRuntime automaticLights;
        private BasiliskChroma chroma;
        private bool displaySleeping;
        private bool SettingsWindowOpen
        {
            get { return settingsDialog != null && settingsDialog.WindowState != FormWindowState.Minimized; }
        }
        private HeadsetEqualizerDialog equalizerDialog;
        private NocturneAudioDialog audioDialog;
        private Task headsetWatch;
        private Task mouseWatch;
        private bool canClose;
        private bool closing;
        private bool moveMode;
        private bool equalizerBusy;
        private bool synapseClosing;
        private Task<SynapseCloseResult> synapseCloseRequest;
        private readonly float overlayScale;
        private int overlayWidth = CompactWidth;
        private readonly AppUpdates updates;

        public BatteryOverlay() : this(UpdateState.Idle) { }

        internal BatteryOverlay(UpdateState updateState) : this(updateState, null) { }

        internal BatteryOverlay(UpdateState updateState, string settingsPath)
        {
            this.settingsPath = settingsPath;
            string folder = settingsPath == null ? null : Path.GetFullPath(settingsPath) + ".batteries";
            headsetForecast = new BatteryForecast(false, folder);
            mouseForecast = new BatteryForecast(true, folder);
            settings = OverlaySettings.Load(settingsPath);
#if EXPERIMENTAL_HEADSET_LIGHTING
            updates = null;
#else
            updates = new AppUpdates(updateState, UpdateRestartBlocker, CloseForUpdate);
#endif
            runtimeHintOffset = CenteredBaseline(digits) - CenteredBaseline(runtimeDigits);
            Text = "Peripheral Battery Overlay";
            AccessibleName = "Заряд наушников и мыши";
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.Manual;
            ShowInTaskbar = false;
            TopMost = settings.OverlayTopMost;
            BackColor = Color.FromArgb(21, 26, 34);
            DoubleBuffered = true;

            using (Graphics display = CreateGraphics())
                overlayScale = display.DpiX / 96f;

            NocturneMenuRenderer.Apply(menu);
            menu.Items.Add(new NocturneCaptionItem());
            headset = new DeviceIndicator("Barracuda X Chroma", NocturneIcon.Headset, TrayIcons.HeadsetNumberColor, menu, Toggle);
            VisibleChanged += delegate { UpdateDpiPolling(); };
            mouse = new DeviceIndicator("Razer Basilisk V3 Pro", NocturneIcon.Mouse, TrayIcons.MouseNumberColor, menu, Toggle);
            UpdateOverlaySize();
            PlaceOverlay();
            sharedTrayIcon = TrayIcons.CreateShared();
            sharedTray = CreateTray(menu, Toggle);
            sharedTray.Icon = sharedTrayIcon;
            RefreshSharedTooltip();
            visibilityItem = new NocturneActionItem(VisibilityAction(settings.OverlayHidden), NocturneIcon.EyeOff,
                delegate { Toggle(); });
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add(visibilityItem);
            runtimeItem = new NocturneActionItem("Показывать прогноз заряда", NocturneIcon.Clock, delegate { ToggleRuntime(); });
            runtimeItem.ShowCheck = true;
            runtimeItem.Checked = settings.ShowRuntime;
            UpdateRuntimeShortcut();
            menu.Items.Add(runtimeItem);
            menu.Items.Add(new NocturneActionItem("Статистика батарей…", NocturneIcon.Power,
                delegate { OpenSettings(showBatteries: true); }));
            equalizerItem = new NocturneActionItem("Эквалайзер Razer", NocturneIcon.Equalizer);
            equalizerItem.DropDownItems.Add(equalizerStatus);
            synapseAction.Visible = synapseSeparator.Visible = false;
            equalizerItem.DropDownItems.Add(synapseAction);
            equalizerItem.DropDownItems.Add(synapseSeparator);
            synapseAction.MouseDown += delegate { menu.AutoClose = equalizerItem.DropDown.AutoClose = false; };
            synapseAction.Click += async delegate { await CloseSynapseFromMenu(); };
            BuildEqualizerMenu();
            equalizerItem.DropDownOpening += async delegate { await UpdateEqualizer(null); };
            NocturneMenuRenderer.StyleDropDown(equalizerItem.DropDown, 220);
            NocturneHelp.Menu(menu);
            NocturneHelp.Menu(equalizerItem.DropDown);
            menu.Closed += delegate { RestoreMenuAutoClose(); ResetSynapseMenu(); };
            equalizerItem.DropDownClosed += delegate { RestoreMenuAutoClose(); };
            menu.Items.Add(equalizerItem);
            autoOffMenu = new HeadsetAutoOffMenu(menu, autoOff, () => headset.Status.Link, CloseSynapseAsync, cancellation.Token);
            menu.Items.Add(autoOffMenu);
            menu.Items.Add(new NocturneActionItem("Микрофон и громкость…", NocturneIcon.Volume, delegate { OpenAudio(); }));
#if EXPERIMENTAL_HEADSET_LIGHTING
            var headsetLightingItem = new NocturneActionItem("Подсветка Razer", NocturneIcon.Overlay);
            headsetLightingItem.DropDownItems.Add("Включить", null, delegate { SetHeadsetLighting(true); });
            headsetLightingItem.DropDownItems.Add("Выключить", null, delegate { SetHeadsetLighting(false); });
            NocturneMenuRenderer.StyleDropDown(headsetLightingItem.DropDown, 160);
            NocturneHelp.Menu(headsetLightingItem.DropDown);
            menu.Items.Add(headsetLightingItem);
#endif
            moveItem = new NocturneActionItem("Переместить оверлей", NocturneIcon.Move, delegate { SetMoveMode(!moveMode); });
            menu.Items.Add(moveItem);
            menu.Items.Add(new NocturneActionItem("Настройки…", NocturneIcon.Settings, delegate { OpenSettings(); }));
            if (updates != null)
            {
                sharedUpdateTrayIcon = TrayIcons.CreateShared(true);
                updateTrayItem = new NocturneActionItem("Доступно обновление", NocturneIcon.Info,
                    delegate { OpenUpdateSettings(); }) { Available = false };
                menu.Items.Add(updateTrayItem);
                updateNotificationPreference = new UpdateNotificationPreference(settingsPath);
                updateReminderTimer = new System.Windows.Forms.Timer { Interval = 60000 };
                updateReminderTimer.Tick += delegate { ShowUpdateNotification(); };
                updates.Changed += OnUpdatesChanged;
            }
            menu.Items.Add(new NocturneActionItem("Скопировать диагностику мыши", NocturneIcon.Copy, CopyMouseDiagnostics));
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add(new NocturneActionItem("Выход", NocturneIcon.Exit, delegate { Close(); }) { Danger = true });
            trayChargingTimer.Tick += delegate { RefreshTrayIcons(true); };
            ApplyTrayMode();
            if (IsHandleCreated) ReloadLocalActions();

            linkTimer.Tick += delegate
            {
                if (!headset.AnimatingLink && !mouse.AnimatingLink)
                    linkTimer.Stop();
                Invalidate();
            };
            chargingTimer.Tick += delegate { Invalidate(); };
            Shown += delegate
            {
                if (settings.OverlayHidden)
                    Hide();
                ApplyOverlayAlpha(settings.OverlayAlpha);
            };
            Shown += StartReading;
            if (updates != null)
                Shown += delegate { updates.Start(); };
            FormClosing += StopReading;
        }

        protected override bool ShowWithoutActivation { get { return true; } }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            ApplyOverlayAlpha(settings.OverlayHidden ? (byte)0 : settings.OverlayAlpha);
            hotkeyWindow = Handle;
            TryStageShortcut(settings.Hotkey, registeredShortcuts);
            TryStageShortcut(settings.MoveHotkey, registeredShortcuts);
            TryStageShortcut(settings.ModeHotkey, registeredShortcuts);
            TryStageShortcut(settings.MicrophoneHotkey, registeredShortcuts);
            if (HasChord(settings))
                StartKeyboardHook();
            if (sharedTray!=null) ReloadLocalActions();
        }

        private void ReloadLocalActions()
        {
            // A custom settings path belongs to an isolated test instance.
            if (settingsPath!=null || !IsHandleCreated || closing) return;
            string error;
            var profiles=BasiliskProfiles.LoadForApp(BasiliskProfiles.FileName,out error);
            bool liveLighting=error==null && !profiles.Current.LightOff && profiles.UsesChroma;
            if (liveLighting && chroma==null) chroma=new BasiliskChroma(Handle,LocalActionWarning);
            if (chroma!=null)
            {
                chroma.DisplayChanged(displaySleeping);
                chroma.Reload(liveLighting ? profiles : null);
            }
            bool directRules=error==null && !profiles.Current.LightOff && !liveLighting && !profiles.PauseLightRules;
            if (automaticLights==null && directRules && profiles.AutoLighting)
            {
                automaticLights=new BasiliskLightRuntime(AutomaticLightWarning);
                automaticLights.DisplayChanged(displaySleeping);
            }
            if (automaticLights!=null)
                automaticLights.Reload(directRules && profiles.LightsOnDisplayOff,
                    directRules ? profiles.LightsIdleMinutes : 0);
            if (gameSlots==null && error==null && profiles.Profiles.Any(p=>p.GameSlot!=0))
            {
                gameSlots=new BasiliskGameSlotRuntime(AutomaticLightWarning,
                    ()=>automaticLights!=null && automaticLights.BlocksSlotSwitch);
                if (settingsDialog!=null || openingSettings) gameSlots.PauseAsync();
            }
            if (gameSlots!=null) gameSlots.Reload(error==null ? profiles : null);
            if (error!=null || !profiles.Profiles.Any(p=>p.LocalActions!=null && p.LocalActions.Length>0))
            {
                if (localActions!=null) localActions.Dispose();
                localActions=null;
                return;
            }
            if (localActions==null) localActions=new BasiliskLocalRuntime(Handle,LocalActionWarning);
            localActions.ProfileChanged=name=>{
                if (closing || !IsHandleCreated || IsDisposed || Disposing) return;
                string text="Профиль действий на ПК · "+name;
                if (sharedTray.Visible) sharedTray.ShowBalloonTip(3000,"Basilisk",text,ToolTipIcon.Info);
                else mouse.LocalProfile(text);
            };
            localActions.ChromaCommand=command=>chroma!=null && chroma.Adjust(command);
            localActions.Reload(profiles);
        }

        private void AutomaticLightWarning(string warning)
        {
            if (cancellation.IsCancellationRequested || IsDisposed || Disposing) return;
            if (closing)
                MessageBox.Show(warning,"Basilisk",MessageBoxButtons.OK,MessageBoxIcon.Warning);
            else LocalActionWarning(warning);
        }

        private void LocalActionWarning(string warning)
        {
            if (closing || !IsHandleCreated || IsDisposed || Disposing) return;
            if (InvokeRequired) { BeginInvoke(new Action<string>(LocalActionWarning),warning); return; }
            if (sharedTray.Visible) sharedTray.ShowBalloonTip(4500,"Basilisk",warning,ToolTipIcon.Warning);
            else mouse.LocalWarning(warning);
        }

        protected override void OnHandleDestroyed(EventArgs e)
        {
            if (chroma!=null) chroma.Dispose();
            chroma=null;
            if (localActions!=null) localActions.Dispose();
            localActions=null;
            StopKeyboardHook();
            foreach (int id in registeredShortcuts.Values)
                UnregisterHotKey(hotkeyWindow, id);
            registeredShortcuts.Clear();
            hotkeyWindow = IntPtr.Zero;
            base.OnHandleDestroyed(e);
        }

        protected override void WndProc(ref Message message)
        {
            if (chroma!=null && message.Msg==0xff) chroma.Process(ref message);
            if (localActions!=null && message.Msg==0xff) localActions.ProcessDpiInput(ref message);
            bool? displayOff = LightingSensors.ReadDisplay(message.Msg, message.WParam, message.LParam);
            if (displayOff.HasValue && lighting != null)
            {
                lighting.DisplayChanged(displayOff.Value);
                displaySleeping=displayOff.Value;
                if (chroma!=null) chroma.DisplayChanged(displaySleeping);
                if (automaticLights!=null) automaticLights.DisplayChanged(displaySleeping);
            }
            if (message.Msg == ChordMessage)
            {
                if (!SettingsWindowOpen && !cancellation.IsCancellationRequested)
                    RunShortcut((Keys)message.LParam.ToInt32());
                return;
            }
            if (message.Msg == HotkeyMessage)
            {
                if (!cancellation.IsCancellationRequested)
                {
                    int id = message.WParam.ToInt32();
                    if (localActions!=null && localActions.HandleHotkey(id)) return;
                    foreach (var binding in registeredShortcuts)
                    {
                        if (binding.Value != id)
                            continue;
                        if (SettingsWindowOpen)
                            settingsDialog.CaptureRegisteredShortcut(binding.Key);
                        else
                            RunShortcut(binding.Key);
                        break;
                    }
                }
                return;
            }
            if (moveMode && message.Msg == NcHitTestMessage)
            {
                message.Result = new IntPtr(2);
                return;
            }
            base.WndProc(ref message);
            if (message.Msg == SettingChangeMessage && headset != null && mouse != null)
            {
                bool enabled = ReadClientAreaAnimation();
                if (enabled != chargingMotionEnabled)
                {
                    chargingMotionEnabled = enabled;
                    UpdateTrayAnimation();
                    UpdateChargingAnimation();
                    Invalidate();
                }
            }
            if (moveMode && message.Msg == ExitSizeMoveMessage)
                SaveCurrentPosition();
        }

        private void RunShortcut(Keys shortcut)
        {
            if (shortcut == Keys.None)
                return;
            if (shortcut == settings.Hotkey)
                Toggle();
            else if (shortcut == settings.MoveHotkey)
                SetMoveMode(!moveMode);
            else if (shortcut == settings.ModeHotkey)
                ToggleRuntime();
            else if (shortcut == settings.MicrophoneHotkey)
                ToggleMicrophoneMute();
        }

        private static void ToggleMicrophoneMute()
        {
            try
            {
                using (var audio = new BarracudaAudio())
                    audio.ToggleMicrophoneMute();
            }
            catch (COMException) { }
        }

        protected override CreateParams CreateParams
        {
            get
            {
                const int toolWindow = 0x80;
                const int noActivate = 0x08000000;
                CreateParams parameters = base.CreateParams;
                // Click-through needs a layered window even when the panel is fully opaque.
                parameters.ExStyle |= toolWindow | noActivate | Layered;
                if (!moveMode)
                    parameters.ExStyle |= Transparent;
                return parameters;
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            Graphics g = e.Graphics;
            g.ScaleTransform(ClientSize.Width / (float)overlayWidth, ClientSize.Height / (float)OverlayHeight);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;

            using (GraphicsPath edge = RoundedRect(overlayWidth - 2, OverlayHeight - 2, 8))
            using (var border = new Pen(moveMode ? Color.FromArgb(255, 200, 125) : PanelBorder, moveMode ? 2 : 1))
            {
                g.TranslateTransform(1, 1);
                g.DrawPath(border, edge);
                g.TranslateTransform(-1, -1);
                g.DrawLine(border, 12, 34, overlayWidth - 12, 34);
            }

            float? chargingProgress = chargingTimer.Enabled
                ? (float?)((chargingClock.ElapsedMilliseconds % ChargingAnimationMs) / (double)ChargingAnimationMs) : null;
            DrawReading(g, headset, DeviceGlyph.Headset, 0, chargingProgress);
            DrawReading(g, mouse, DeviceGlyph.Mouse, 34, chargingProgress);
        }

        private void DrawReading(Graphics g, DeviceIndicator device, DeviceGlyph glyph, int y, float? chargingProgress)
        {
            BatteryStatus reading = device.Status;
            GraphicsPath icon = glyph == DeviceGlyph.Headset ? headsetGlyph : mouseGlyph;
            bool withDpi = glyph == DeviceGlyph.Mouse && settings.ShowDpi;
            bool disconnected = reading.Link == HeadsetLink.Disconnected;
            if (device.AnimatingLink || (glyph == DeviceGlyph.Headset && disconnected))
            {
                var row = new Rectangle(0, y, overlayWidth, withDpi ? OverlayHeight - y : 34);
                DeviceLinkVisuals.Draw(g, icon, row, disconnected, device.LinkProgress,
                    settings.HeadsetDisconnectAnimation, settings.HeadsetRestoreAnimation);
                return;
            }

            Color accent = device.DisplayColor;
            bool split = withDpi && mouseDpi != null && mouseDpi.Contains("×");
            int iconOffset = !withDpi ? 0 : split ? 1 : 7;
            g.TranslateTransform(0, y + iconOffset);
            if (reading.Charging && chargingProgress.HasValue)
                DrawChargingGlyph(g, icon, glyph == DeviceGlyph.Headset ? 6f : 4f, accent, chargingProgress.Value);
            else
            {
                using (var fill = new SolidBrush(accent))
                {
                    g.FillPath(fill, icon);
                    if (reading.Charging)
                        g.FillPath(fill, chargingBolt);
                }
                if (!reading.Charging && reading.IsLastKnown)
                {
                    using (var history = new Pen(Muted, 1.15f) { StartCap = LineCap.Round, EndCap = LineCap.Round })
                    {
                        g.DrawEllipse(history, 36, 12, 10, 10);
                        g.DrawLine(history, 41, 14.5f, 41, 17);
                        g.DrawLine(history, 41, 17, 43, 18);
                    }
                }
            }

            if (glyph == DeviceGlyph.Headset && microphone.Muted == true)
                DrawMutedMicrophoneBadge(g);

            if (withDpi) g.TranslateTransform(0, -iconOffset - 2);
            string value = PercentText(reading);
            using (var brush = new SolidBrush(reading.Percent.HasValue && !reading.IsLastKnown ? Ink : Muted))
            using (var align = settings.ShowRuntime ? StringFormat.GenericTypographic : new StringFormat())
            {
                align.Alignment = StringAlignment.Far;
                align.LineAlignment = StringAlignment.Center;
                if (!settings.ShowRuntime)
                    g.DrawString(value, digits, brush, new RectangleF(42, 0, 53, 34), align);
                else
                {
                    float right = overlayWidth - ReadingRightInset;
                    g.DrawString(value, digits, brush, new RectangleF(0, 0, right, 34), align);
                    string runtime = BatteryTime.Compact(reading);
                    if (runtime != null)
                    {
                        float timeRight = right - MeasureReading(g, value, digits) - RuntimeGap;
                        bool hasEstimate = reading.CanEstimate && reading.RemainingMinutes.HasValue;
                        float yOffset = hasEstimate ? 0f : runtimeHintOffset;
                        using (var timeBrush = new SolidBrush(hasEstimate && !reading.ForecastIsFallback
                            ? (reading.Charging ? HealthyCharge : RuntimeInk) : Muted))
                            g.DrawString(runtime, runtimeDigits, timeBrush, new RectangleF(0, yOffset, timeRight, 34), align);
                    }
                }
            }
            if (withDpi)
            {
                g.TranslateTransform(0, 2);
                string label = mouseDpi ?? "— DPI";
                float right = overlayWidth - 10;
                float width = MeasureReading(g, label, runtimeDigits);
                // Keep both axes legible in the original compact width.
                GraphicsState state = g.Save();
                g.TranslateTransform(right, split ? 38 : 35);
                if (width > right - 8) g.ScaleTransform((right - 8) / width, 1);
                using (var brush = new SolidBrush(mouseDpi == null ? Muted : TrayIcons.MouseNumberColor))
                using (var format = StringFormat.GenericTypographic)
                {
                    format.Alignment = StringAlignment.Far;
                    format.LineAlignment = StringAlignment.Center;
                    g.DrawString(label, runtimeDigits, brush, PointF.Empty, format);
                }
                g.Restore(state);
            }
            g.TranslateTransform(0, -y);
        }

        private void DrawChargingGlyph(Graphics graphics, GraphicsPath icon, float iconTop, Color accent, float progress)
        {
            float breath = EaseInOut(Math.Min(progress, 1f - progress) * 2f);
            float boltBreath = progress < 0.48f ? EaseInOut((progress - 0.12f) / 0.36f)
                : EaseInOut((0.90f - progress) / 0.42f);
            float iconOpacity = 0.76f + 0.24f * breath;
            DrawChargingGlow(graphics, icon, accent, breath);

            using (var ink = new SolidBrush(Color.FromArgb((int)Math.Round(255 * iconOpacity), accent)))
                graphics.FillPath(ink, icon);

            DrawChargingWave(graphics, icon, iconTop, progress, iconOpacity);

            using (var bolt = new SolidBrush(Color.FromArgb((int)Math.Round(255 * (0.65f + 0.35f * boltBreath)), accent)))
                graphics.FillPath(bolt, chargingBolt);
        }

        private static void DrawChargingWave(Graphics graphics, GraphicsPath icon, float iconTop, float progress, float iconOpacity)
        {
            float opacity = EaseInOut(Math.Min(progress / 0.18f, (0.88f - progress) / 0.20f)) * 0.9f * iconOpacity;
            if (opacity <= 0f)
                return;

            float displacement = 27f - 36f * EaseInOut(progress / 0.88f);
            const float gradientHeight = 32f;
            Color clear = Color.FromArgb(0, Color.White);
            Color peak = Color.FromArgb((int)Math.Round(255 * 0.95f * opacity), Color.White);
            using (var wave = new LinearGradientBrush(new RectangleF(0, iconTop - 4f, 48, gradientHeight),
                clear, clear, LinearGradientMode.Vertical))
            {
                wave.InterpolationColors = new ColorBlend
                {
                    Positions = new[] { 0f, 4.4f / gradientHeight, 8f / gradientHeight, 1f },
                    Colors = new[] { clear, peak, clear, clear }
                };

                // In the mockup the top of the icon forms the crest and travels with the gradient.
                GraphicsState state = graphics.Save();
                graphics.TranslateTransform(0, displacement);
                graphics.FillPath(wave, icon);
                graphics.Restore(state);
            }
        }

        private static float EaseInOut(float progress)
        {
            if (progress <= 0f || progress >= 1f)
                return Math.Max(0f, Math.Min(1f, progress));

            // CSS ease-in-out is cubic-bezier(.42, 0, .58, 1). Invert its time coordinate.
            float lower = 0f;
            float upper = 1f;
            for (int step = 0; step < 12; step++)
            {
                float t = (lower + upper) * 0.5f;
                float x = t * (1.26f + t * (-0.78f + 0.52f * t));
                if (x < progress)
                    lower = t;
                else
                    upper = t;
            }
            float phase = (lower + upper) * 0.5f;
            return phase * phase * (3f - 2f * phase);
        }

        private static void DrawChargingGlow(Graphics graphics, GraphicsPath path, Color accent, float breath)
        {
            if (breath <= 0f)
                return;
            using (var halo = new Pen(accent) { LineJoin = LineJoin.Round })
            {
                for (int layer = ChargingGlowOpacity.Length - 1; layer >= 0; layer--)
                {
                    halo.Width = (layer + 1) * breath;
                    halo.Color = Color.FromArgb((int)Math.Round(ChargingGlowOpacity[layer] * breath), accent);
                    graphics.DrawPath(halo, path);
                }
            }
        }

        internal static GraphicsPath CreateHeadsetGlyph()
        {
            var path = new GraphicsPath(FillMode.Winding);
            path.AddLine(14.5f, 18, 14.5f, 16);
            path.AddArc(14.5f, 6.5f, 19, 19, 180, 180);
            path.AddLine(33.5f, 16, 33.5f, 18);
            using (var pen = new Pen(Color.Black, 1.55f) { StartCap = LineCap.Round, EndCap = LineCap.Round })
                path.Widen(pen, null, 0.04f);
            using (var cups = RoundedRect(5, 11, 1.5f))
            using (var offset = new Matrix())
            {
                offset.Translate(13, 16);
                cups.Transform(offset);
                path.AddPath(cups, false);
                offset.Reset();
                offset.Translate(17, 0);
                cups.Transform(offset);
                path.AddPath(cups, false);
            }
            return path;
        }

        internal static GraphicsPath CreateMouseGlyph()
        {
            GraphicsPath path = RoundedRect(16, 24, 8);
            using (var offset = new Matrix(1, 0, 0, 1, 16.5f, 5))
                path.Transform(offset);
            path.StartFigure();
            path.AddLine(24.5f, 8, 24.5f, 13);
            using (var pen = new Pen(Color.Black, 1.55f) { StartCap = LineCap.Round, EndCap = LineCap.Round })
                path.Widen(pen, null, 0.04f);
            return path;
        }

        private static GraphicsPath CreateChargingBolt()
        {
            var path = new GraphicsPath();
            path.AddPolygon(new[] {
                new PointF(42, 9), new PointF(38, 16.56f), new PointF(41, 16.56f),
                new PointF(40, 23), new PointF(45, 14.32f), new PointF(42, 14.32f)
            });
            return path;
        }

        private static bool ReadClientAreaAnimation()
        {
            const uint getClientAreaAnimation = 0x1042;
            int enabled;
            return !SystemParametersInfo(getClientAreaAnimation, 0, out enabled, 0) || enabled != 0;
        }

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool SystemParametersInfo(uint action, uint parameter, out int value, uint flags);

        private void UpdateChargingAnimation()
        {
            bool active = chargingMotionEnabled && Visible && (headset.Status.Charging || mouse.Status.Charging) &&
                !cancellation.IsCancellationRequested;
            if (active && !chargingTimer.Enabled)
            {
                chargingClock.Restart();
                chargingTimer.Start();
            }
            else if (!active && chargingTimer.Enabled)
            {
                chargingTimer.Stop();
                chargingClock.Stop();
            }
        }

        private void DrawMutedMicrophoneBadge(Graphics graphics)
        {
            GraphicsState state = graphics.Save();
            graphics.TranslateTransform(24.5f, 20f);
            using (GraphicsPath badge = RoundedRect(13, 13, 5))
            using (var background = new SolidBrush(BackColor))
            using (var edge = new Pen(PanelBorder, 0.85f))
            using (var icon = new Pen(MicrophoneMutedInk, 1.15f) { StartCap = LineCap.Round, EndCap = LineCap.Round })
            using (var slashOutline = new Pen(BackColor, 2.4f) { StartCap = LineCap.Round, EndCap = LineCap.Round })
            using (var capsule = new GraphicsPath())
            {
                graphics.FillPath(background, badge);
                graphics.DrawPath(edge, badge);

                capsule.AddArc(5, 2.1f, 3, 3, 180, 180);
                capsule.AddArc(5, 4.7f, 3, 3, 0, 180);
                capsule.CloseFigure();
                graphics.DrawPath(icon, capsule);
                graphics.DrawBezier(icon, 3.5f, 6.1f, 3.5f, 9.8f, 9.5f, 9.8f, 9.5f, 6.1f);
                graphics.DrawLine(icon, 6.5f, 8.9f, 6.5f, 10.9f);
                graphics.DrawLine(icon, 5, 10.9f, 8, 10.9f);

                graphics.DrawLine(slashOutline, 2.5f, 2.5f, 10.5f, 10.5f);
                graphics.DrawLine(icon, 2.5f, 2.5f, 10.5f, 10.5f);
            }
            graphics.Restore(state);
        }

        private static string PercentText(BatteryStatus reading)
        {
            return reading.Percent.HasValue ? reading.Percent.Value.ToString(CultureInfo.InvariantCulture) + "%" : "—";
        }

        private void UpdateRuntimeShortcut()
        {
            Keys key = settings.ModeHotkey;
            string text = key == Keys.None || OverlaySettings.PrefixKey(key) != Keys.None
                ? null : new KeysConverter().ConvertToInvariantString(key);
            runtimeItem.TrailingText = text != null && TextRenderer.MeasureText(text, NocturneTheme.SecondaryFont).Width <= 64
                ? text : null;
            runtimeItem.Invalidate();
        }

        private static float CenteredBaseline(Font font)
        {
            FontFamily family = font.FontFamily;
            float baseline = family.GetCellAscent(font.Style) - family.GetLineSpacing(font.Style) / 2f;
            return font.Size * baseline / family.GetEmHeight(font.Style);
        }

        private static float MeasureReading(Graphics graphics, string text, Font font)
        {
            using (var format = StringFormat.GenericTypographic)
                return graphics.MeasureString(text, font, PointF.Empty, format).Width;
        }

        private void ResizeOverlay(int width)
        {
            var size = new Size((int)Math.Round(width * overlayScale), (int)Math.Round(OverlayHeight * overlayScale));
            if (overlayWidth == width && ClientSize == size)
                return;
            overlayWidth = width;
            ClientSize = size;
            using (GraphicsPath path = RoundedRect(size.Width, size.Height, 8 * overlayScale))
                Region = new Region(path);
        }

        private void UpdateOverlaySize()
        {
            if (!settings.ShowRuntime)
            {
                ResizeOverlay(CompactWidth);
                return;
            }

            using (Graphics graphics = CreateGraphics())
                ResizeOverlay(Math.Max(RuntimeWidth(graphics, headset.Status, digits, runtimeDigits),
                    RuntimeWidth(graphics, mouse.Status, digits, runtimeDigits)));
        }

        internal static int RuntimeWidth(Graphics graphics, BatteryStatus reading, Font percentFont, Font timeFont)
        {
            string runtime = BatteryTime.Compact(reading);
            if (runtime == null) return RuntimeMinWidth;
            float contentWidth = MeasureReading(graphics, runtime, timeFont) +
                MeasureReading(graphics, PercentText(reading), percentFont);
            // Reserve the space occupied by the charging bolt and its glow.
            return Math.Max(RuntimeMinWidth, (int)Math.Ceiling(49 + contentWidth + RuntimeGap + ReadingRightInset));
        }

        private void ToggleRuntime()
        {
            string problem = SaveOverlayPreference(settings.WithPreferences(showRuntime: !settings.ShowRuntime));
            if(settingsDialog!=null && !settingsDialog.IsDisposed) settingsDialog.RefreshRuntimePreview();
            runtimeItem.Checked = settings.ShowRuntime;
            UpdateOverlaySize();
            if (!moveMode)
                PlaceOverlay();
            Invalidate();
            ShowPreferenceSaveProblem(problem);
        }

        // Consume this choice on the first receiver result only. Reopening Synapse later
        // in the same session must always give control back to the user.
        internal static bool TakeStartupRequest(ref bool pending, BatteryStatus reading)
        {
            bool requested=pending;
            pending=false;
            return requested && reading!=null && reading.PassiveHeadset &&
                !reading.AmbiguousSource && !reading.ReceiverMissing;
        }

        private async void ReleaseReceiverAtStartup()
        {
            var result=await CloseSynapseAsync();
            if(!result.Success && !cancellation.IsCancellationRequested)
                NotifyHeadset(result.Title+" · "+result.Detail);
        }

        private void StartReading(object sender, EventArgs e)
        {
            bool pending=settingsPath==null && settings.CloseSynapseAtStartup;
            var headsetProgress = new Progress<BatteryStatus>(reading => {
                SetReading(headset, headsetForecast.ForDisplay(reading));
                if(TakeStartupRequest(ref pending,reading) && !closing && !IsDisposed && !Disposing &&
                    !cancellation.IsCancellationRequested && settings.CloseSynapseAtStartup)
                    ReleaseReceiverAtStartup();
            });
            var mouseProgress = new Progress<BatteryStatus>(reading => SetMouseReading(mouseForecast.ForDisplay(reading)));
            IProgress<bool?> microphoneProgress = new Progress<bool?>(reading =>
            {
                if (!IsDisposed && !Disposing && !cancellation.IsCancellationRequested)
                {
                    headset.UpdateMicrophone(microphone.Muted);
                    UpdateAccessibleDescription();
                    Invalidate();
                    if (audioDialog != null)
                        audioDialog.RefreshHeadset();
                }
            });
            microphone.HardwareMuteChanged += delegate { microphoneProgress.Report(microphone.Muted); };
            CancellationToken token = cancellation.Token;
            displayNotification = LightingSensors.RegisterDisplay(Handle);
            headsetWatch = Task.Run(() => Battery.Watch(headsetProgress, equalizer, autoOff, microphone, token, lighting, snapshots, headsetForecast));
            if(settingsPath==null)
            {
                headsetSdk=new HeadsetSdk(lighting, text=>{
                    if(!closing && IsHandleCreated) BeginInvoke(new Action(()=>NotifyHeadset(text)));
                });
                headsetGames.Tick+=PollHeadsetGame;
                ReloadHeadsetBindings();
            }
            var dpiProgress = new Progress<string>(SetMouseDpi);
            mouseWatch = Task.Run(() => BasiliskCharge.Watch(mouseProgress, token, () => pollDpi, dpiProgress, mouseForecast));
        }

        private void UpdateDpiPolling()
        {
            pollDpi = Visible && settings.ShowDpi;
            if (!pollDpi) SetMouseDpi(null);
        }

        private void SetMouseDpi(string value)
        {
            if (IsDisposed || Disposing || cancellation.IsCancellationRequested) return;
            if (!pollDpi || !mouse.Status.Percent.HasValue) value = null;
            if (mouseDpi == value) return;
            mouseDpi = value;
            UpdateAccessibleDescription();
            Invalidate();
        }

        private void SetMouseReading(BatteryStatus reading)
        {
            if (reading == null || !reading.Percent.HasValue) SetMouseDpi(null);
            SetReading(mouse, reading ?? new BatteryStatus(null, false, "Нет связи", HeadsetLink.Disconnected));
        }

        private void RefreshForecast(bool mouseDevice)
        {
            DeviceIndicator device = mouseDevice ? mouse : headset;
            BatteryForecast forecast = mouseDevice ? mouseForecast : headsetForecast;
            SetReading(device, forecast.ForDisplay(device.Status));
        }

        private void RefreshSharedTooltip()
        {
            sharedTray.Text = BatteryTime.SharedTooltip(headset.Status, mouse.Status, availableUpdate != null);
        }

        private void SetReading(DeviceIndicator device, BatteryStatus reading)
        {
            if (IsDisposed || Disposing || cancellation.IsCancellationRequested)
                return;
            BatteryStatus previous = device.Status;
            if (!device.Update(reading))
                return;

            if (device.AnimatingLink)
                linkTimer.Start();
            if (device == headset)
            {
                headsetSession.Observe(reading, DateTime.Now);
                if (settingsDialog != null && !settingsDialog.IsDisposed)
                    settingsDialog.ObserveHeadset(reading);
                if (audioDialog != null && previous.Link != reading.Link)
                    audioDialog.RefreshHeadset();
                autoOffMenu.ObserveLink(previous.Link, reading.Link);
            }

            if (settings.ShowRuntime)
                UpdateOverlaySize();
            RefreshSharedTooltip();
            UpdateAccessibleDescription();
            UpdateTrayAnimation();
            UpdateChargingAnimation();
            if (!moveMode)
                PlaceOverlay();
            Invalidate();
        }

        private void UpdateAccessibleDescription()
        {
            string muted = headset.Status.Link != HeadsetLink.Disconnected && microphone.Muted == true
                ? ". Микрофон на гарнитуре отключён" : "";
            AccessibleDescription = headset.Description + muted + ". " + mouse.Description +
                (mouseDpi == null ? "" : ", " + mouseDpi);
        }

        private void BuildEqualizerMenu()
        {
            equalizerItem.DropDownItems.Add(new NocturneMenuSectionItem("Эквалайзер Razer", "10 полос", NocturneIcon.Equalizer));
            equalizerItem.DropDownItems.Add(new ToolStripSeparator());
            equalizerItem.DropDownItems.Add(new NocturneMenuSectionItem("Встроенные"));
            AddBuiltInEqualizerPreset("game", "Game", NocturneIcon.Game, HeadsetEqPreset.Game);
            AddBuiltInEqualizerPreset("music", "Music", NocturneIcon.Music, HeadsetEqPreset.Music);
            AddBuiltInEqualizerPreset("movie", "Movie", NocturneIcon.Movie, HeadsetEqPreset.Movie);
            AddBuiltInEqualizerPreset("syn", SynMusicName, NocturneIcon.Music, HeadsetEqPreset.Custom);
            equalizerItem.DropDownItems.Add(new ToolStripSeparator());
            customPresetSection = new NocturneMenuSectionItem("Мои пресеты", "0 / 2");
            equalizerItem.DropDownItems.Add(customPresetSection);
            for (int i = 0; i < customPresetItems.Length; i++)
            {
                int slot = i;
                var item = new NocturnePresetItem(String.Empty, NocturneIcon.Star, NocturneIcon.Pencil) {
                    Tag = "custom:" + i.ToString(CultureInfo.InvariantCulture), Visible = false
                };
                item.Click += async delegate { await ApplyCustomPreset(slot); };
                item.SecondaryClick += delegate { OpenCustomPresetEditor(slot); };
                customPresetItems[i] = item;
                equalizerPresets.Add(item);
                equalizerItem.DropDownItems.Add(item);
            }
            createPresetItem = new NocturneActionItem("Создать пресет", NocturneIcon.Plus,
                delegate { OpenEqualizerEditor(String.Empty, new sbyte[HeadsetEqualizer.BandCount], false, -1); });
            equalizerItem.DropDownItems.Add(createPresetItem);
            RefreshCustomPresetMenu();
        }

        private void AddBuiltInEqualizerPreset(string key, string name, NocturneIcon icon, HeadsetEqPreset preset)
        {
            sbyte[] curve = preset == HeadsetEqPreset.Custom ?
                HeadsetPresetStore.BuiltInCurve(HeadsetEqPreset.Music) : HeadsetPresetStore.BuiltInCurve(preset);
            var item = new NocturnePresetItem(name, icon, NocturneIcon.Eye) { Tag = key };
            item.Click += async delegate
            {
                if (key == "syn")
                    await UpdateEqualizer(HeadsetEqPreset.Custom, curve, "syn");
                else
                    await UpdateEqualizer(preset);
            };
            item.SecondaryClick += delegate { OpenEqualizerEditor(name, curve, true, -1); };
            equalizerPresets.Add(item);
            equalizerItem.DropDownItems.Add(item);
        }

        private void RefreshCustomPresetMenu()
        {
            customPresetSection.TrailingText = presets.Count + " / " + HeadsetPresetStore.MaximumCustomPresets;
            for (int i = 0; i < customPresetItems.Length; i++)
            {
                customPresetItems[i].Visible = i < presets.Count;
                if (i < presets.Count)
                    customPresetItems[i].Text = presets.Get(i).Name;
            }
            createPresetItem.Enabled = presets.Count < HeadsetPresetStore.MaximumCustomPresets;
            createPresetItem.Text = createPresetItem.Enabled ? "Создать пресет" : "Оба слота заняты";
        }

        private async Task ApplyCustomPreset(int slot)
        {
            if (slot < 0 || slot >= presets.Count)
                return;
            await UpdateEqualizer(HeadsetEqPreset.Custom, presets.Get(slot).Curve,
                "custom:" + slot.ToString(CultureInfo.InvariantCulture));
        }

        private void OpenCustomPresetEditor(int slot)
        {
            if (slot < 0 || slot >= presets.Count)
                return;
            HeadsetCustomPreset preset = presets.Get(slot);
            OpenEqualizerEditor(preset.Name, preset.Curve, false, slot);
        }

        private async Task UpdateEqualizer(HeadsetEqPreset? desired, sbyte[] curve = null, string localProfile = null)
        {
            if (equalizerBusy || equalizerDialog != null || cancellation.IsCancellationRequested)
                return;

            string unavailable = EqualizerUnavailable();
            if (unavailable != null)
            {
                SetEqualizerMenu(null, unavailable, false);
                if (desired.HasValue)
                    MessageBox.Show(unavailable, Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            equalizerBusy = true;
            SetEqualizerMenu(null, desired.HasValue ? "Применение пресета…" : "Чтение пресета…", false);
            HeadsetEqualizer.Snapshot snapshot = await equalizer.RequestAsync(desired, cancellation.Token,
                includeCurve: curve != null, curve: curve);
            HeadsetEqPreset? confirmed = snapshot == null ? null : snapshot.Preset;
            equalizerBusy = false;
            if (IsDisposed || Disposing || cancellation.IsCancellationRequested)
                return;

            bool curveConfirmed = curve == null || snapshot != null && snapshot.Curve != null && snapshot.Curve.SequenceEqual(curve);
            bool requestConfirmed = !desired.HasValue || confirmed == desired && curveConfirmed;
            unavailable = EqualizerUnavailable();
            string status = unavailable ?? (!confirmed.HasValue ? "Гарнитура не подтвердила пресет" :
                !curveConfirmed ? "Гарнитура не подтвердила кривую" : null);
            if (desired.HasValue && requestConfirmed && unavailable == null)
            {
                try
                {
                    presets.SetActiveProfile(desired.Value == HeadsetEqPreset.Custom ? localProfile : null);
                }
                catch (Exception error)
                {
                    MessageBox.Show("Пресет применён, но выбор не сохранён: " + error.Message, Text,
                        MessageBoxButtons.OK, MessageBoxIcon.Warning);
                }
            }
            SetEqualizerMenu(unavailable == null && requestConfirmed ? confirmed : null, status, unavailable == null);
            if (desired.HasValue && (unavailable != null || !requestConfirmed))
                MessageBox.Show(status ?? "Гарнитура не подтвердила изменение.", Text,
                    MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }

        private int SaveEqualizerPreset(int slot, string name, sbyte[] curve)
        {
            int savedSlot = presets.Save(slot, name, curve);
            RefreshCustomPresetMenu();
            return savedSlot;
        }

        private void DeleteEqualizerPreset(int slot)
        {
            presets.Remove(slot);
            RefreshCustomPresetMenu();
        }

        private void EqualizerPresetApplied(int slot)
        {
            try { presets.SetActiveProfile("custom:" + slot.ToString(CultureInfo.InvariantCulture)); }
            catch (Exception error)
            {
                MessageBox.Show("Пресет применён, но выбор не сохранён: " + error.Message, Text,
                    MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
            RefreshCustomPresetMenu();
            SetEqualizerMenu(HeadsetEqPreset.Custom, null, EqualizerUnavailable() == null);
        }

        private void OpenEqualizerEditor(string presetName, sbyte[] presetCurve, bool readOnly, int presetSlot)
        {
            if ((equalizerBusy && !readOnly) || equalizerDialog != null || cancellation.IsCancellationRequested)
                return;

            using (var dialog = new HeadsetEqualizerDialog(curve =>
                equalizer.RequestAsync(curve == null ? (HeadsetEqPreset?)null : HeadsetEqPreset.Custom,
                    cancellation.Token, includeCurve: true, curve: curve),
                () => equalizerBusy ? "Дождитесь ответа гарнитуры" : EqualizerUnavailable(), presetName, presetCurve,
                () => headset.Status, CloseSynapseAsync, readOnly, presetSlot,
                SaveEqualizerPreset, DeleteEqualizerPreset, EqualizerPresetApplied))
            {
                equalizerDialog = dialog;
                try { dialog.ShowDialog(this); }
                finally { equalizerDialog = null; }
            }
        }

        private string EqualizerUnavailable()
        {
            if (Battery.SynapseRunning())
                return "Закройте Razer Synapse";
            if (headset.Status.Link != HeadsetLink.Connected)
                return "Подключите наушники через USB-приёмник 2,4 ГГц";
            return null;
        }

        private void SetEqualizerMenu(HeadsetEqPreset? active, string status, bool choicesEnabled)
        {
            bool blocked = status == "Закройте Razer Synapse";
            if (blocked)
            {
                if (!synapseClosing && synapseAction.State != NocturneSynapseState.Error)
                    ShowSynapseAction(NocturneSynapseState.Action, "Закрыть Synapse", "Пресеты станут доступны", true);
                synapseAction.Visible = synapseSeparator.Visible = true;
            }
            else if (synapseAction.State != NocturneSynapseState.Success && !synapseClosing)
                synapseAction.Visible = synapseSeparator.Visible = false;

            if (synapseAction.Available)
            {
                if (equalizerItem.DropDownItems.Contains(equalizerStatus))
                    equalizerItem.DropDownItems.Remove(equalizerStatus);
            }
            else if (status != null && !equalizerItem.DropDownItems.Contains(equalizerStatus))
                equalizerItem.DropDownItems.Insert(0, equalizerStatus);
            equalizerStatus.Text = status ?? String.Empty;
            equalizerStatus.Available = status != null && !synapseAction.Available;
            foreach (NocturnePresetItem item in equalizerPresets)
            {
                string key = (string)item.Tag;
                if (key == "game" || key == "music" || key == "movie")
                {
                    HeadsetEqPreset preset = key == "game" ? HeadsetEqPreset.Game : key == "music" ? HeadsetEqPreset.Music : HeadsetEqPreset.Movie;
                    item.Checked = active == preset;
                }
                else
                    item.Checked = active == HeadsetEqPreset.Custom && presets.ActiveProfile == key;
                item.ApplyEnabled = choicesEnabled;
                item.Invalidate();
            }
        }

        private void ShowSynapseAction(NocturneSynapseState state, string title, string detail, bool enabled)
        {
            synapseAction.State = state;
            synapseAction.Text = title;
            synapseAction.Detail = detail;
            synapseAction.Enabled = enabled;
            synapseAction.Visible = synapseSeparator.Visible = true;
            equalizerStatus.Available = false;
        }

        private async Task CloseSynapseFromMenu()
        {
            if (synapseClosing || equalizerBusy || cancellation.IsCancellationRequested)
                return;
            synapseClosing = equalizerBusy = true;
            menu.AutoClose = equalizerItem.DropDown.AutoClose = false;
            ShowSynapseAction(NocturneSynapseState.Closing, "Закрываем Synapse…", "Ждём завершения процесса", false);
            SetEqualizerMenu(null, "Закройте Razer Synapse", false);

            SynapseCloseResult result = await CloseSynapseAsync();
            synapseClosing = equalizerBusy = false;
            if (!IsDisposed && !Disposing)
                BeginInvoke((Action)RestoreMenuAutoClose);
            if (IsDisposed || Disposing || cancellation.IsCancellationRequested)
                return;

            if (result.Success)
            {
                ShowSynapseAction(NocturneSynapseState.Success, result.Title, result.Detail, false);
                await UpdateEqualizer(null);
            }
            else
            {
                ShowSynapseAction(NocturneSynapseState.Error, result.Title, result.Detail, true);
                SetEqualizerMenu(null, "Закройте Razer Synapse", false);
            }
        }

        private async Task<SynapseCloseResult> CloseSynapseAsync()
        {
            if (synapseCloseRequest != null)
                return await synapseCloseRequest;
            try
            {
                synapseCloseRequest = CloseSynapseCore();
                return await synapseCloseRequest;
            }
            finally { synapseCloseRequest = null; }
        }

        private async Task<SynapseCloseResult> CloseSynapseCore()
        {
            try { return await SynapseCloser.CloseAsync(cancellation.Token); }
            catch (Exception error)
            {
                return new SynapseCloseResult(false, "Synapse ещё запущен",
                    "Не удалось закрыть автоматически: " + error.Message);
            }
        }

        private void RestoreMenuAutoClose()
        {
            menu.AutoClose = equalizerItem.DropDown.AutoClose = true;
        }

        private void ResetSynapseMenu()
        {
            if (synapseClosing)
                return;
            synapseAction.State = NocturneSynapseState.Action;
            synapseAction.Visible = synapseSeparator.Visible = false;
        }

#if EXPERIMENTAL_HEADSET_LIGHTING
        private void SetHeadsetLighting(bool enabled)
        {
            if (settingsDialog != null || cancellation.IsCancellationRequested)
                return;
            if (headset.Status.Link != HeadsetLink.Connected)
            {
                MessageBox.Show("Дождитесь подключения наушников Barracuda X Chroma к USB-приёмнику 2,4 ГГц.", Text,
                    MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            if (Battery.SynapseRunning())
            {
                MessageBox.Show("Закройте Synapse перед изменением подсветки.", Text,
                    MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            LightingSettings next = lighting.Current == null ? new LightingSettings() : lighting.Current.Copy();
            next.Owner = LightingOwner.Overlay;
            next.Enabled = enabled;
            try { lighting.Save(next); }
            catch (Exception error)
            {
                if (!(error is IOException) && !(error is UnauthorizedAccessException)) throw;
                MessageBox.Show("Не удалось сохранить подсветку.", Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }
#endif

        private void CopyMouseDiagnostics(object sender, EventArgs e)
        {
            try
            {
                if (IsDisposed || Disposing || cancellation.IsCancellationRequested)
                    return;

                Clipboard.SetText(mouse.Description + Environment.NewLine + BasiliskCharge.Diagnostics);
                MessageBox.Show("Диагностика мыши скопирована в буфер обмена.", Text,
                    MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            catch (ExternalException)
            {
                if (!IsDisposed && !Disposing && !cancellation.IsCancellationRequested)
                    MessageBox.Show("Не удалось скопировать диагностику мыши.", Text,
                        MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        private async void StopReading(object sender, FormClosingEventArgs e)
        {
            // Let the user keep editing before stopping timers and device services.
            if (e.CloseReason == CloseReason.UserClosing && !canClose && !closing &&
                settingsDialog != null && settingsDialog.HasUnsavedChanges)
            {
                closing = true;
                try
                {
                    settingsDialog.ActivateFromTray();
                    settingsDialog.Close();
                    if (settingsDialog != null) { e.Cancel = true; return; }
                }
                finally { closing = false; }
            }
            chargingTimer.Stop();
            trayChargingTimer.Stop();
            if (canClose || mouseWatch == null)
                return;

            if (e.CloseReason == CloseReason.WindowsShutDown)
            {
                headsetGames.Stop();
                if(headsetSdk!=null) headsetSdk.Dispose();
                cancellation.Cancel();
                var inputStop=localActions==null ? Task.FromResult(0) : localActions.ShutdownAsync();
                if (chroma!=null) chroma.Dispose();
                await BasiliskChroma.StopLedTest();
                if (automaticLights!=null) await automaticLights.ShutdownAsync();
                if (gameSlots!=null) await gameSlots.ShutdownAsync();
                await inputStop;
                return;
            }

            e.Cancel = true;
            if (closing || cancellation.IsCancellationRequested)
                return;
            closing = true;
            headsetGames.Stop();
            if(headsetSdk!=null) {headsetSdk.Dispose();await headsetSdk.Completion;}
            await StopGameProfile();
            await BasiliskChroma.StopLedTest();
            var chromaStop=chroma==null ? Task.FromResult(0) : chroma.ShutdownAsync();
            if (localActions!=null) await localActions.ShutdownAsync();
            await chromaStop;
            if (settingsDialog != null && settingsDialog.MouseWriteTask != null)
                await settingsDialog.MouseWriteTask;
            if (automaticLights!=null) await automaticLights.ShutdownAsync();
            if (gameSlots!=null) await gameSlots.ShutdownAsync();
            if (settingsDialog != null)
                settingsDialog.Close();
            if (audioDialog != null)
                audioDialog.Close();
            microphone.SetTestLevel(null);
            await microphone.WaitForRestoreAsync();
            cancellation.Cancel();
            await Task.Yield();
            await Task.WhenAll(headsetWatch, mouseWatch);
            canClose = true;
            if (!IsDisposed)
                Close();
        }

        private void PlaceOverlay()
        {
            Point location = settings.Locate(Screen.PrimaryScreen.WorkingArea, Size);
            if (Location != location)
                Location = location;
        }

        private void SetMoveMode(bool enabled)
        {
            if (moveMode == enabled || cancellation.IsCancellationRequested)
                return;
            if (enabled && !Visible)
                Toggle();

            moveMode = enabled;
            TopMost = enabled || settings.OverlayTopMost;
            int style = GetWindowLong(Handle, ExtendedStyle);
            SetWindowLong(Handle, ExtendedStyle, enabled ? style & ~Transparent : style | Transparent);
            moveItem.Checked = enabled;
            moveItem.Text = enabled ? "Завершить перемещение" : "Переместить оверлей";
            Cursor = enabled ? Cursors.SizeAll : Cursors.Default;
            if (!enabled)
                PlaceOverlay();
            Invalidate();
        }

        private void SaveCurrentPosition()
        {
            OverlaySettings desired = settings.WithPosition(Location);
            Point location = desired.Locate(Screen.PrimaryScreen.WorkingArea, Size);
            Location = location;
            ShowPreferenceSaveProblem(SaveOverlayPreference(settings.WithPosition(location)));
        }

        private string SaveOverlayPreference(OverlaySettings updated)
        {
            settings = updated;
            try { settings.Save(settingsPath); }
            catch (IOException)
            {
                return "Не удалось записать изменение в файл настроек.";
            }
            catch (UnauthorizedAccessException)
            {
                return "Нет доступа к файлу настроек.";
            }
            return null;
        }

        private void ShowPreferenceSaveProblem(string problem)
        {
            if (problem != null)
                MessageBox.Show(problem, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }

        private void OnUpdatesChanged()
        {
            switch (updates.State)
            {
                case UpdateState.Available:
                    SetAvailableUpdate(updates.Release.Version);
                    ShowUpdateNotification();
                    break;
                case UpdateState.Current:
                case UpdateState.Missing:
                case UpdateState.InvalidRelease:
                case UpdateState.Restarting:
                    SetAvailableUpdate(null);
                    break;
                case UpdateState.Downloading:
                    if (updateNotification != null)
                        updateNotification.Close();
                    break;
            }
        }

        private void SetAvailableUpdate(Version version)
        {
            if (version == availableUpdate)
                return;
            if (updateNotification != null)
                updateNotification.Close();
            bool hadUpdate = availableUpdate != null;
            availableUpdate = version;
            bool hasUpdate = version != null;
            updateTrayItem.Available = hasUpdate;
            if (hasUpdate)
            {
                updateTrayItem.Text = "Доступно обновление " + version + "…";
                updateReminderTimer.Start();
            }
            else
                updateReminderTimer.Stop();

            if (hadUpdate == hasUpdate)
                return;
            RefreshSharedTooltip();
            headset.SetUpdateBadge(hasUpdate);
            mouse.SetUpdateBadge(hasUpdate);
            RefreshTrayIcons(false);
        }

        private void ShowUpdateNotification()
        {
            Version version = availableUpdate;
            if (closing || version == null || updates.State != UpdateState.Available ||
                updateNotification != null || !updateNotificationPreference.ShouldShow(version))
                return;

            var notification = new NocturneUpdateNotification(version, OpenUpdateSettings,
                delegate { updateNotificationPreference.Save(version, DateTime.UtcNow.AddHours(24)); });
            notification.FormClosed += delegate { updateNotification = null; };
            updateNotification = notification;
            notification.Show();
            updateNotificationPreference.Save(version, DateTime.MaxValue);
        }

        private void OpenUpdateSettings()
        {
            if (updateNotification != null)
                updateNotification.Close();
            if (availableUpdate != null)
                updateNotificationPreference.Save(availableUpdate, DateTime.MaxValue);
            OpenSettings(true);
        }

        private async void OpenSettings(bool showUpdates = false, bool showBatteries = false)
        {
            if (openingSettings || closing || cancellation.IsCancellationRequested)
                return;
            if (settingsDialog != null)
            {
                if (showUpdates)
                    settingsDialog.SelectUpdatesPage();
                if (showBatteries)
                    settingsDialog.SelectBatteriesPage();
                settingsDialog.ActivateFromTray();
                return;
            }
            if (gameSlots!=null || headsetBusy || gameReturn!=null)
            {
                openingSettings=true;
                try {
                    if(gameSlots!=null) await gameSlots.PauseAsync();
                    await StopGameProfile();
                }
                finally { openingSettings=false; }
                if (closing || cancellation.IsCancellationRequested || IsDisposed) return;
            }
            string warning = null;
            if (!ShortcutAvailable(settings.Hotkey))
                warning = "Сочетание для показа и скрытия сейчас недоступно.";
            if (!ShortcutAvailable(settings.MoveHotkey))
                warning = (warning == null ? "" : warning + Environment.NewLine) +
                    "Сочетание для перемещения сейчас недоступно.";
            if (!ShortcutAvailable(settings.ModeHotkey))
                warning = (warning == null ? "" : warning + Environment.NewLine) +
                    "Сочетание для переключения режима сейчас недоступно.";
            if (!ShortcutAvailable(settings.MicrophoneHotkey))
                warning = (warning == null ? "" : warning + Environment.NewLine) +
                    "Сочетание для микрофона сейчас недоступно.";

            var dialog = new SettingsDialog(settings, Location, warning, ApplySettings,
                delegate { SetMoveMode(true); }, updates, lighting) { GetOverlayLocation = delegate { return Location; } };
            dialog.MouseProfilesSaved=ReloadLocalActions;
            dialog.BindBatteries(headsetForecast, mouseForecast, () => headset.Status, () => mouse.Status,
                () => settings.ShowRuntime, ToggleRuntime, RefreshForecast);
            if (settingsPath==null)
            {
                dialog.MouseLightingAvailable=()=>!closing && !displaySleeping &&
                    (automaticLights==null || !automaticLights.BlocksSlotSwitch);
                dialog.PauseLiveLighting=()=>chroma==null ? Task.FromResult(0) : chroma.PauseForSettings();
            }
            dialog.CreateHeadsetPanel = CreateHeadsetPanel;
            dialog.SessionHistory = headsetSession;
            dialog.ReadHeadsetStatus = () => headset.Status;
            dialog.HeadsetCapture = () => snapshots.Capture(headset.Status,microphone.Muted,cancellation.Token);
            dialog.HeadsetClose = () => snapshots.AfterExit(CloseSynapseAsync,
                ()=>snapshots.Capture(headset.Status,microphone.Muted,cancellation.Token));
            dialog.FormClosed += delegate {
                settingsDialog=null;
                if(!closing && !cancellation.IsCancellationRequested) ReloadHeadsetBindings();
                if (gameSlots!=null && !closing && !cancellation.IsCancellationRequested) gameSlots.Resume();
            };
            settingsDialog = dialog;
            dialog.Show();
            if (showUpdates)
                dialog.SelectUpdatesPage();
            if (showBatteries)
                dialog.SelectBatteriesPage();
        }

        private string UpdateRestartBlocker()
        {
            if (settingsDialog != null && settingsDialog.MouseWriteTask != null)
                return "Дождитесь проверки настроек мыши.";
            if (settingsDialog != null && settingsDialog.HasUnsavedChanges)
                return "Сохраните изменения перед обновлением.";
            if (audioDialog != null || equalizerDialog != null)
                return "Закройте окно звука или эквалайзера и повторите установку.";
            if (microphone.HasChanges)
                return "Дождитесь восстановления настроек прослушивания и повторите установку.";
            if (closing || cancellation.IsCancellationRequested)
                return "Оверлей завершает работу. Повторите установку после запуска.";
            return null;
        }

        private void CloseForUpdate()
        {
            if (settingsDialog != null)
                settingsDialog.Close();
            BeginInvoke((Action)Close);
        }

        private void OpenAudio(bool? volume = null)
        {
            if (closing || cancellation.IsCancellationRequested)
                return;
            if (audioDialog == null)
            {
                audioDialog = new NocturneAudioDialog(microphone, () => headset.Status.Link, settings.MonitorLevel,
                    level => SaveOverlayPreference(settings.WithPreferences(monitorLevel: level)));
                audioDialog.FormClosed += delegate { audioDialog = null; };
                if (volume.HasValue)
                {
                    audioDialog.ShowPage(volume.Value);
                    audioDialog.Show(settingsDialog);
                }
                else audioDialog.Show();
            }
            else if (volume.HasValue) audioDialog.ShowPage(volume.Value);
            audioDialog.Activate();
        }

        private string ApplySettings(OverlaySettings updated)
        {
            if (updated.Hotkey != Keys.None && updated.Hotkey == updated.MoveHotkey)
                return "Для показа и перемещения нужны разные сочетания.";
            if (updated.ModeHotkey != Keys.None &&
                (updated.ModeHotkey == updated.Hotkey || updated.ModeHotkey == updated.MoveHotkey))
                return "Для переключения режима нужно отдельное сочетание.";
            if (updated.MicrophoneHotkey != Keys.None &&
                (updated.MicrophoneHotkey == updated.Hotkey || updated.MicrophoneHotkey == updated.MoveHotkey ||
                 updated.MicrophoneHotkey == updated.ModeHotkey))
                return "Для микрофона нужно отдельное сочетание.";

            var nextShortcuts = new Dictionary<Keys, int>();
            bool hadKeyboardHook = keyboardHook != IntPtr.Zero;
            try
            {
                if (!TryStageShortcut(updated.Hotkey, nextShortcuts))
                    return "Сочетание для показа и скрытия занято или недоступно.";
                if (!TryStageShortcut(updated.MoveHotkey, nextShortcuts))
                    return "Сочетание для перемещения занято или недоступно.";
                if (!TryStageShortcut(updated.ModeHotkey, nextShortcuts))
                    return "Сочетание для переключения режима занято или недоступно.";
                if (!TryStageShortcut(updated.MicrophoneHotkey, nextShortcuts))
                    return "Сочетание для микрофона занято или недоступно.";
                if (HasChord(updated) && !StartKeyboardHook())
                    return "Windows не приняла сочетание с двумя обычными клавишами.";
                updated = updated.WithPreferences(settings.ShowRuntime, settings.OverlayHidden, settings.MonitorLevel);
                updated.Save(settingsPath);
                ReleaseUnusedShortcuts(registeredShortcuts, nextShortcuts);
                registeredShortcuts = nextShortcuts;
            }
            catch (IOException)
            {
                return "Не удалось сохранить настройки.";
            }
            catch (UnauthorizedAccessException)
            {
                return "Нет доступа к файлу настроек.";
            }
            finally
            {
                if (nextShortcuts != registeredShortcuts)
                {
                    ReleaseUnusedShortcuts(nextShortcuts, registeredShortcuts);
                    if (!hadKeyboardHook)
                        StopKeyboardHook();
                }
            }

            settings = updated;
            UpdateRuntimeShortcut();
            UpdateDpiPolling();
            UpdateOverlaySize();
            UpdateAccessibleDescription();
            Invalidate();
            ApplyTrayMode();
            TopMost = moveMode || settings.OverlayTopMost;
            ApplyOverlayAlpha(settings.OverlayAlpha);
            if (!HasChord(settings))
                StopKeyboardHook();
            PlaceOverlay();
            return null;
        }

        private void ApplyTrayMode()
        {
            bool useShared = settings.TrayMode == TrayIconMode.Shared;
            headset.TrayVisible = !useShared;
            mouse.TrayVisible = !useShared;
            sharedTray.Visible = useShared;
            UpdateTrayAnimation();
        }

        private void UpdateTrayAnimation()
        {
            bool animate = chargingMotionEnabled && settings.TrayAppearance != TrayDesign.Classic &&
                (headset.Status.Charging || mouse.Status.Charging);
            if (animate && !trayChargingTimer.Enabled)
            {
                trayChargingClock.Restart();
                trayChargingTimer.Start();
            }
            else if (!animate && trayChargingTimer.Enabled)
            {
                trayChargingTimer.Stop();
                trayChargingClock.Reset();
            }
            RefreshTrayIcons(false);
        }

        private void RefreshTrayIcons(bool animationTick)
        {
            TrayDesign design = settings.TrayAppearance;
            int frame = chargingMotionEnabled
                ? (int)(trayChargingClock.ElapsedMilliseconds / trayChargingTimer.Interval % TrayIcons.ChargingFrames)
                : TrayIcons.ChargingFrames / 2;
            if (settings.TrayMode == TrayIconMode.Separate)
            {
                if (!animationTick || headset.Status.Charging)
                    headset.RefreshIcon(design, frame);
                if (!animationTick || mouse.Status.Charging)
                    mouse.RefreshIcon(design, frame);
            }

            Icon next = availableUpdate != null ? sharedUpdateTrayIcon : sharedTrayIcon;
            Icon animated = null;
            if (settings.TrayMode == TrayIconMode.Shared && design != TrayDesign.Classic &&
                (headset.Status.Charging || mouse.Status.Charging))
            {
                animated = TrayIcons.CreateShared(availableUpdate != null, design, headset.Status, mouse.Status, frame);
                next = animated;
            }
            if (sharedTray.Icon != next)
                sharedTray.Icon = next;
            if (sharedChargingIcon != null)
                sharedChargingIcon.Dispose();
            sharedChargingIcon = animated;
        }

        private static NotifyIcon CreateTray(ContextMenuStrip menu, Action toggle)
        {
            var tray = new NotifyIcon { ContextMenuStrip = menu };
            tray.MouseClick += delegate(object sender, MouseEventArgs e)
            {
                if (e.Button == MouseButtons.Left)
                    toggle();
            };
            return tray;
        }

        private bool TryStageShortcut(Keys shortcut, Dictionary<Keys, int> nextShortcuts)
        {
            if (shortcut == Keys.None || OverlaySettings.PrefixKey(shortcut) != Keys.None || nextShortcuts.ContainsKey(shortcut))
                return true;

            int id;
            if (!registeredShortcuts.TryGetValue(shortcut, out id))
            {
                // Keep the current bindings active until the new settings have been saved.
                id = 1;
                while (registeredShortcuts.ContainsValue(id) || nextShortcuts.ContainsValue(id))
                    id++;
                if (!RegisterShortcut(hotkeyWindow, id, shortcut))
                    return false;
            }
            nextShortcuts.Add(shortcut, id);
            return true;
        }

        private bool ShortcutAvailable(Keys shortcut)
        {
            return shortcut == Keys.None || (OverlaySettings.PrefixKey(shortcut) != Keys.None
                ? keyboardHook != IntPtr.Zero : registeredShortcuts.ContainsKey(shortcut));
        }

        private static bool HasChord(OverlaySettings configuration)
        {
            return OverlaySettings.PrefixKey(configuration.Hotkey) != Keys.None ||
                OverlaySettings.PrefixKey(configuration.MoveHotkey) != Keys.None ||
                OverlaySettings.PrefixKey(configuration.ModeHotkey) != Keys.None ||
                OverlaySettings.PrefixKey(configuration.MicrophoneHotkey) != Keys.None;
        }

        private bool StartKeyboardHook()
        {
            if (keyboardHook == IntPtr.Zero)
            {
                const int lowLevelKeyboard = 13;
                keyboardHookProc = HandleKeyboard;
                keyboardHook = SetWindowsHookEx(lowLevelKeyboard, keyboardHookProc, GetModuleHandle(null), 0);
            }
            return keyboardHook != IntPtr.Zero;
        }

        private void StopKeyboardHook()
        {
            if (keyboardHook != IntPtr.Zero)
                UnhookWindowsHookEx(keyboardHook);
            keyboardHook = IntPtr.Zero;
            consumedKeys.Clear();
        }

        private IntPtr HandleKeyboard(int code, IntPtr message, IntPtr data)
        {
            if (code == 0)
            {
                Keys key = (Keys)Marshal.ReadInt32(data);
                bool released = (Marshal.ReadInt32(data, 8) & 0x80) != 0;
                if (consumedKeys.Contains(key))
                {
                    if (released)
                        consumedKeys.Remove(key);
                    return new IntPtr(1);
                }
                if (!released && !SettingsWindowOpen && !cancellation.IsCancellationRequested)
                {
                    Keys shortcut = MatchesChord(settings.MoveHotkey, key) ? settings.MoveHotkey
                        : MatchesChord(settings.Hotkey, key) ? settings.Hotkey
                        : MatchesChord(settings.ModeHotkey, key) ? settings.ModeHotkey
                        : MatchesChord(settings.MicrophoneHotkey, key) ? settings.MicrophoneHotkey : Keys.None;
                    if (shortcut != Keys.None && !IsKeyPressed(key) &&
                        PostMessage(hotkeyWindow, ChordMessage, IntPtr.Zero, new IntPtr((int)shortcut)))
                    {
                        consumedKeys.Add(key);
                        return new IntPtr(1);
                    }
                }
            }
            return CallNextHookEx(keyboardHook, code, message, data);
        }

        private static bool MatchesChord(Keys shortcut, Keys key)
        {
            Keys prefix = OverlaySettings.PrefixKey(shortcut);
            return prefix != Keys.None && (shortcut & Keys.KeyCode) == key && IsKeyPressed(prefix) &&
                IsKeyPressed(Keys.ControlKey) == ((shortcut & Keys.Control) != 0) &&
                IsKeyPressed(Keys.ShiftKey) == ((shortcut & Keys.Shift) != 0) &&
                IsKeyPressed(Keys.Menu) == ((shortcut & Keys.Alt) != 0) &&
                !IsKeyPressed(Keys.LWin) && !IsKeyPressed(Keys.RWin);
        }

        private static bool IsKeyPressed(Keys key) { return GetAsyncKeyState((int)key) < 0; }

        private delegate IntPtr KeyboardHookProc(int code, IntPtr message, IntPtr data);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr SetWindowsHookEx(int type, KeyboardHookProc callback, IntPtr module, uint thread);

        [DllImport("user32.dll")]
        private static extern bool UnhookWindowsHookEx(IntPtr hook);

        [DllImport("user32.dll")]
        private static extern IntPtr CallNextHookEx(IntPtr hook, int code, IntPtr message, IntPtr data);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr GetModuleHandle(string name);

        [DllImport("user32.dll")]
        private static extern bool PostMessage(IntPtr window, int message, IntPtr wParam, IntPtr lParam);

        [DllImport("user32.dll")]
        private static extern short GetAsyncKeyState(int key);

        private void ReleaseUnusedShortcuts(Dictionary<Keys, int> shortcuts, Dictionary<Keys, int> keep)
        {
            foreach (var binding in shortcuts)
                if (!keep.ContainsKey(binding.Key))
                    UnregisterHotKey(hotkeyWindow, binding.Value);
        }

        private static bool RegisterShortcut(IntPtr window, int id, Keys hotkey)
        {
            uint modifiers = 0x4000; // MOD_NOREPEAT
            if ((hotkey & Keys.Alt) != 0)
                modifiers |= 0x0001;
            if ((hotkey & Keys.Control) != 0)
                modifiers |= 0x0002;
            if ((hotkey & Keys.Shift) != 0)
                modifiers |= 0x0004;
            return RegisterHotKey(window, id, modifiers, (uint)(hotkey & Keys.KeyCode));
        }

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool RegisterHotKey(IntPtr window, int id, uint modifiers, uint key);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool UnregisterHotKey(IntPtr window, int id);

        [DllImport("user32.dll")]
        private static extern int GetWindowLong(IntPtr window, int index);

        [DllImport("user32.dll")]
        private static extern int SetWindowLong(IntPtr window, int index, int value);

        private void Toggle()
        {
            if (Visible)
                Hide();
            else
            {
                PlaceOverlay();
                Show();
                ApplyOverlayAlpha(settings.OverlayAlpha);
            }
            visibilityItem.Text = VisibilityAction(!Visible);
            ShowPreferenceSaveProblem(SaveOverlayPreference(settings.WithPreferences(overlayHidden: !Visible)));
            UpdateChargingAnimation();
        }

        private void ApplyOverlayAlpha(byte alpha)
        {
            SetLayeredWindowAttributes(Handle, 0, alpha, UseLayeredAlpha);
        }

        [DllImport("user32.dll")]
        private static extern bool SetLayeredWindowAttributes(IntPtr window, uint colorKey, byte alpha, uint flags);

        private static string VisibilityAction(bool hidden)
        {
            return hidden ? "Показать оверлей" : "Скрыть оверлей";
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing && !IsDisposed)
            {
                LightingSensors.UnregisterDisplay(displayNotification);
                if (gameSlots!=null) gameSlots.Dispose();
                headsetGames.Dispose();
                if(headsetSdk!=null) headsetSdk.Dispose();
                gameSlots=null;
                if (automaticLights!=null) automaticLights.Dispose();
                automaticLights=null;
                displayNotification = IntPtr.Zero;
                if (updates != null)
                {
                    updates.Changed -= OnUpdatesChanged;
                    updateReminderTimer.Dispose();
                    if (updateNotification != null)
                        updateNotification.Dispose();
                    updates.Dispose();
                }
                if (audioDialog != null)
                    audioDialog.Dispose();
                linkTimer.Dispose();
                chargingTimer.Dispose();
                trayChargingTimer.Dispose();
                headsetGlyph.Dispose();
                mouseGlyph.Dispose();
                chargingBolt.Dispose();
                headset.Dispose();
                mouse.Dispose();
                sharedTray.Dispose();
                if (sharedChargingIcon != null)
                    sharedChargingIcon.Dispose();
                sharedTrayIcon.Dispose();
                if (sharedUpdateTrayIcon != null)
                    sharedUpdateTrayIcon.Dispose();
                menu.Dispose();
                digits.Dispose();
                runtimeDigits.Dispose();
                if (mouseWatch == null || (mouseWatch.IsCompleted && headsetWatch.IsCompleted))
                    cancellation.Dispose();
            }
            base.Dispose(disposing);
        }

        private static GraphicsPath RoundedRect(float width, float height, float radius)
        {
            float diameter = radius * 2;
            var path = new GraphicsPath();
            path.AddArc(0, 0, diameter, diameter, 180, 90);
            path.AddArc(width - diameter, 0, diameter, diameter, 270, 90);
            path.AddArc(width - diameter, height - diameter, diameter, diameter, 0, 90);
            path.AddArc(0, height - diameter, diameter, diameter, 90, 90);
            path.CloseFigure();
            return path;
        }

        private enum DeviceGlyph { Headset, Mouse }

        private sealed class DeviceIndicator : IDisposable
        {
            private readonly Color accent;
            private readonly Stopwatch linkClock = new Stopwatch();
            private HeadsetLink lastKnownLink;
            private readonly NotifyIcon tray;
            private readonly NocturneDeviceItem menuItem;
            private Icon icon;
            private bool updateBadge;
            private TrayDesign iconDesign;
            private int? iconPercent;
            private bool iconCharging;
            private int iconFrame;
            private bool iconBadge;

            public BatteryStatus Status { get; private set; }
            public string Description { get; private set; }
            public bool TrayVisible { set { tray.Visible = value; } }
            public void LocalWarning(string warning) { tray.ShowBalloonTip(4500,"Basilisk",warning,ToolTipIcon.Warning); }
            public void LocalProfile(string text,string title="Basilisk") { tray.ShowBalloonTip(3000,title,text,ToolTipIcon.Info); }
            public bool AnimatingLink
            {
                get { return linkClock.IsRunning && linkClock.ElapsedMilliseconds < DeviceLinkVisuals.AnimationMs; }
            }
            public float LinkProgress
            {
                get { return AnimatingLink ? linkClock.ElapsedMilliseconds / (float)DeviceLinkVisuals.AnimationMs : 1f; }
            }

            public Color DisplayColor { get { return ChargeColor(HealthyCharge); } }

            private Color ChargeColor(Color normal)
            {
                if (!Status.Percent.HasValue)
                    return Muted;
                if (Status.Percent.Value > 30)
                    return normal;
                return Status.Percent.Value <= 15 ? Color.FromArgb(255, 121, 127) : Color.FromArgb(255, 200, 125);
            }

            public DeviceIndicator(string name, NocturneIcon glyph, Color accent, ContextMenuStrip menu, Action toggle)
            {
                this.accent = accent;
                menuItem = new NocturneDeviceItem(name, glyph);
                menu.Items.Add(menuItem);
                tray = CreateTray(menu, toggle);
                Update(new BatteryStatus(null, false, "Чтение заряда"));
                RefreshIcon(TrayDesign.Classic, 0);
            }

            public bool Update(BatteryStatus reading)
            {
                if (Status != null && Status.Percent == reading.Percent && Status.Charging == reading.Charging &&
                    Status.ChargingKnown == reading.ChargingKnown && Status.ExternalPower == reading.ExternalPower &&
                    Status.AmbiguousSource == reading.AmbiguousSource &&
                    Status.PassiveHeadset == reading.PassiveHeadset && Status.ReceiverMissing == reading.ReceiverMissing &&
                    Status.Detail == reading.Detail && Status.Link == reading.Link && Status.LastContactUtc == reading.LastContactUtc &&
                    Status.RemainingMinutes == reading.RemainingMinutes && Status.IsLastKnown == reading.IsLastKnown &&
                    Status.HasOtherForecastHistory == reading.HasOtherForecastHistory && Status.ForecastIsFallback == reading.ForecastIsFallback)
                    return false;

                if (reading.Link == HeadsetLink.Unknown)
                    linkClock.Reset();
                else if (reading.Link != lastKnownLink)
                {
                    if (lastKnownLink != HeadsetLink.Unknown ||
                        (reading.Link == HeadsetLink.Disconnected && Status != null && Status.Percent.HasValue))
                        linkClock.Restart();
                    lastKnownLink = reading.Link;
                }

                Status = reading;
                string detail = reading.Percent.HasValue ? reading.Percent + "% · " + BatteryTime.Detail(reading) : reading.Detail;
                Description = menuItem.DeviceName + " · " + detail;
                menuItem.UpdateReading(reading, Description, reading.Charging ? accent : ChargeColor(accent));
                RefreshTrayText();
                return true;
            }

            public void SetUpdateBadge(bool visible)
            {
                updateBadge = visible;
                RefreshTrayText();
            }

            public void RefreshIcon(TrayDesign design, int frame)
            {
                bool charging = design != TrayDesign.Classic && Status.Charging;
                int effectiveFrame = charging ? frame : 0;
                if (icon != null && iconDesign == design && iconPercent == Status.Percent &&
                    iconCharging == charging && iconFrame == effectiveFrame && iconBadge == updateBadge)
                    return;
                Icon replacement = TrayIcons.CreateNumber(Status.Percent, accent, updateBadge, design, charging, effectiveFrame);
                iconDesign = design;
                iconPercent = Status.Percent;
                iconCharging = charging;
                iconFrame = effectiveFrame;
                iconBadge = updateBadge;
                tray.Icon = replacement;
                if (icon != null)
                    icon.Dispose();
                icon = replacement;
            }

            private void RefreshTrayText()
            {
                string text = updateBadge ? "Доступно обновление · " + Description : Description;
                if (text.Length > 63 && updateBadge)
                    text = "Обновление · " + (menuItem.Glyph == NocturneIcon.Headset ? "Гарнитура" : "Мышь") +
                        " · " + (Status.Percent.HasValue ? Status.Percent + "% · " : "") + BatteryTime.Detail(Status);
                tray.Text = text.Length <= 63 ? text : text.Substring(0, 63);
            }

            public void Dispose()
            {
                tray.Dispose();
                icon.Dispose();
            }

            public void UpdateMicrophone(bool? muted)
            {
                menuItem.UpdateMicrophone(muted);
            }
        }
    }

    internal static class TrayIcons
    {
        internal static readonly Color HeadsetNumberColor = Color.FromArgb(129, 203, 255);
        internal static readonly Color MouseNumberColor = Color.FromArgb(117, 230, 169);

        // A 3 by 5 grid keeps the figures legible at the native 16 pixel tray size.
        private static readonly string[] Pixels = {
            "111101101101111", "010110010010111", "111001111100111", "111001111001111", "101101111001001",
            "111100111001111", "111100111101111", "111001010010010", "111101111101111", "111101111001111"
        };

        internal const int ChargingFrames = 20;

        internal static Icon CreateNumber(int? percent, Color accent, bool updateBadge = false,
            TrayDesign design = TrayDesign.Classic, bool charging = false, int frame = 0)
        {
            Size size = SystemInformation.SmallIconSize;
            using (var bitmap = new Bitmap(size.Width, size.Height))
            using (Graphics g = Graphics.FromImage(bitmap))
            {
                DrawNumber(g, new RectangleF(0, 0, size.Width, size.Height), percent, accent, design, charging, frame);
                if (updateBadge)
                    DrawUpdateBadge(g, size);
                return CopyIcon(bitmap);
            }
        }

        internal static void DrawNumber(Graphics g, RectangleF bounds, int? percent, Color accent,
            TrayDesign design = TrayDesign.Classic, bool charging = false, int frame = 0)
        {
            if (design != TrayDesign.Classic)
            {
                DrawModernNumber(g, bounds, percent, accent, design, charging, frame);
                return;
            }

            GraphicsState state = g.Save();
            try
            {
                using (var background = new SolidBrush(Color.FromArgb(21, 26, 34)))
                using (var edge = new Pen(Color.FromArgb(127, accent)))
                using (var pigment = new SolidBrush(accent))
                {
                    g.TranslateTransform(bounds.X, bounds.Y);
                    g.ScaleTransform(bounds.Width / 16f, bounds.Height / 16f);
                    g.SmoothingMode = SmoothingMode.Default;
                    g.FillRectangle(background, 0, 0, 16, 16);
                    g.DrawRectangle(edge, 0, 0, 15, 15);

                    if (!percent.HasValue)
                    {
                        g.FillRectangle(pigment, 5, 7, 6, 2);
                        return;
                    }

                    string number = percent.Value.ToString(CultureInfo.InvariantCulture);
                    int digitWidth = number.Length == 3 ? 4 : 6;
                    int gap = number.Length == 3 ? 1 : 2;
                    int left = (16 - (digitWidth * number.Length + gap * (number.Length - 1))) / 2;
                    foreach (char character in number)
                    {
                        string glyph = Pixels[character - '0'];
                        for (int row = 0; row < 5; row++)
                        {
                            for (int col = 0; col < 3; col++)
                            {
                                if (glyph[row * 3 + col] != '1')
                                    continue;
                                int x = col * digitWidth / 3;
                                int right = (col + 1) * digitWidth / 3;
                                g.FillRectangle(pigment, left + x, 3 + 2 * row, right - x, 2);
                            }
                        }
                        left += digitWidth + gap;
                    }
                }
            }
            finally { g.Restore(state); }
        }

        internal static Icon CreateShared(bool updateBadge = false, TrayDesign design = TrayDesign.Classic,
            BatteryStatus headset = null, BatteryStatus mouse = null, int frame = 0)
        {
            Size size = SystemInformation.SmallIconSize;
            using (var bitmap = new Bitmap(size.Width, size.Height))
            using (Graphics graphics = Graphics.FromImage(bitmap))
            {
                DrawShared(graphics, new RectangleF(0, 0, size.Width, size.Height));
                if (design != TrayDesign.Classic)
                    DrawSharedCharging(graphics, size, design, headset, mouse, frame);
                if (updateBadge)
                    DrawUpdateBadge(graphics, size);
                return CopyIcon(bitmap);
            }
        }

        private static void DrawModernNumber(Graphics graphics, RectangleF bounds, int? percent, Color accent,
            TrayDesign design, bool charging, int frame)
        {
            GraphicsState state = graphics.Save();
            try
            {
                graphics.TranslateTransform(bounds.X, bounds.Y);
                graphics.ScaleTransform(bounds.Width / 16f, bounds.Height / 16f);
                graphics.SmoothingMode = SmoothingMode.AntiAlias;
                graphics.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
                bool battery = design == TrayDesign.Battery;
                if (battery)
                {
                    DrawBattery(graphics, new RectangleF(.6f, 3f, 13.6f, 10f), percent, accent, charging, frame);
                }
                else
                {
                    using (var plate = new SolidBrush(Color.FromArgb(38, 51, 69)))
                    using (var border = new Pen(Color.FromArgb(102, 124, 156), .7f))
                    {
                        var plateBounds = new RectangleF(.55f, .55f, 14.9f, 14.9f);
                        NocturneTheme.FillRounded(graphics, plate, plateBounds, 3f);
                        NocturneTheme.DrawRounded(graphics, border, plateBounds, 3f);
                    }
                    DrawFluentTrack(graphics, new RectangleF(3f, 12.15f, 10f, 1.65f), accent, charging, frame);
                }

                using (var font = new Font("Segoe UI Semibold", percent == 100 ? 7f : 8.5f, GraphicsUnit.Pixel))
                using (var ink = new SolidBrush(Color.FromArgb(246, 249, 255)))
                using (var format = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
                    graphics.DrawString(percent.HasValue ? percent.Value.ToString(CultureInfo.InvariantCulture) : "—",
                        font, ink, new RectangleF(0, battery ? 3f : 1f, battery ? 14.8f : 16f, 10f), format);
            }
            finally { graphics.Restore(state); }
        }

        private static void DrawSharedCharging(Graphics graphics, Size size, TrayDesign design,
            BatteryStatus headset, BatteryStatus mouse, int frame)
        {
            GraphicsState state = graphics.Save();
            try
            {
                graphics.ScaleTransform(size.Width / 16f, size.Height / 16f);
                graphics.SmoothingMode = SmoothingMode.AntiAlias;
                if (headset != null && headset.Charging)
                    DrawSharedTrack(graphics, design, 1.25f, headset.Percent, HeadsetNumberColor, frame);
                if (mouse != null && mouse.Charging)
                    DrawSharedTrack(graphics, design, 6.1f, mouse.Percent, MouseNumberColor, frame);
            }
            finally { graphics.Restore(state); }
        }

        private static void DrawSharedTrack(Graphics graphics, TrayDesign design, float left, int? percent,
            Color accent, int frame)
        {
            if (design == TrayDesign.Battery)
                DrawBattery(graphics, new RectangleF(left, 1.15f, 3.4f, 3.2f), percent, accent, true, frame);
            else
                DrawFluentTrack(graphics, new RectangleF(left, 1.45f, 4.4f, 1.55f), accent, true, frame);
        }

        private static void DrawFluentTrack(Graphics graphics, RectangleF bounds, Color accent, bool charging, int frame)
        {
            using (var track = new SolidBrush(Color.FromArgb(102, 120, 146)))
                NocturneTheme.FillRounded(graphics, track, bounds, bounds.Height / 2f);
            if (charging)
                DrawSweep(graphics, bounds, accent, frame, 240);
        }

        private static void DrawBattery(Graphics graphics, RectangleF bounds, int? percent, Color accent,
            bool charging, int frame)
        {
            using (var body = new SolidBrush(Color.FromArgb(20, 33, 39)))
            using (var edge = new Pen(Color.FromArgb(207, 228, 236), .7f))
            using (var cap = new SolidBrush(edge.Color))
            using (var fill = new SolidBrush(Color.FromArgb(125, accent)))
            {
                NocturneTheme.FillRounded(graphics, body, bounds, 1.1f);
                RectangleF interior = RectangleF.Inflate(bounds, -.65f, -.65f);
                if (percent.GetValueOrDefault() > 0)
                    graphics.FillRectangle(fill, interior.X, interior.Y, interior.Width * percent.Value / 100f, interior.Height);
                if (charging)
                    DrawSweep(graphics, interior, accent, frame, 110);
                NocturneTheme.DrawRounded(graphics, edge, bounds, 1.1f);
                graphics.FillRectangle(cap, bounds.Right + .35f, bounds.Y + bounds.Height * .32f, 1f, bounds.Height * .36f);
            }
        }

        private static void DrawSweep(Graphics graphics, RectangleF bounds, Color accent, int frame, int opacity)
        {
            float width = bounds.Width * .7f;
            float left = bounds.Left - width + (bounds.Width + width) * frame / (ChargingFrames - 1f);
            var beam = new RectangleF(left, bounds.Top, width, bounds.Height);
            RectangleF visible = RectangleF.Intersect(beam, bounds);
            if (visible.Width <= 0f)
                return;
            Color clear = Color.FromArgb(0, accent);
            using (var sweep = new LinearGradientBrush(beam, clear, clear, LinearGradientMode.Horizontal))
            {
                sweep.InterpolationColors = new ColorBlend {
                    Colors = new[] { clear, Color.FromArgb(opacity, accent), clear },
                    Positions = new[] { 0f, .5f, 1f }
                };
                graphics.FillRectangle(sweep, visible);
            }
        }

        private static void DrawUpdateBadge(Graphics graphics, Size size)
        {
            graphics.ScaleTransform(size.Width / 16f, size.Height / 16f);
            graphics.SmoothingMode = SmoothingMode.AntiAlias;
            using (var outline = new SolidBrush(Color.FromArgb(21, 26, 34)))
            using (var fill = new SolidBrush(NocturneTheme.Accent))
            {
                graphics.FillEllipse(outline, 11, 0, 5, 5);
                graphics.FillEllipse(fill, 12, 0, 4, 4);
            }
        }

        internal static void DrawShared(Graphics graphics, RectangleF bounds)
        {
            GraphicsState state = graphics.Save();
            try
            {
                graphics.TranslateTransform(bounds.X, bounds.Y);
                graphics.ScaleTransform(bounds.Width / 16f, bounds.Height / 16f);
                graphics.SmoothingMode = SmoothingMode.AntiAlias;
                var plate = new RectangleF(.55f, .55f, 14.9f, 14.9f);
                using (var fill = new LinearGradientBrush(new PointF(1, 1), new PointF(13, 16),
                    Color.FromArgb(40, 78, 34), Color.FromArgb(8, 12, 9)))
                using (var border = new Pen(Color.FromArgb(85, 168, 237, 109), .55f))
                using (GraphicsPath path = NocturneTheme.Rounded(plate, 3.8f))
                {
                    graphics.FillPath(fill, path);
                    graphics.DrawPath(border, path);
                }

                graphics.TranslateTransform(1, 1);
                graphics.ScaleTransform(.875f, .875f);
                using (var green = new LinearGradientBrush(new PointF(2, 2), new PointF(8, 12),
                    Color.FromArgb(217, 255, 169), Color.FromArgb(147, 237, 84)))
                using (var pen = new Pen(green, 1.48f) { LineJoin = LineJoin.Round, StartCap = LineCap.Round, EndCap = LineCap.Round })
                using (var band = new GraphicsPath())
                {
                    band.AddLine(1.9f, 8.65f, 1.9f, 7.15f);
                    band.AddBezier(1.9f, 7.15f, 1.9f, 2.45f, 9.35f, 2.45f, 9.35f, 7.15f);
                    band.AddLine(9.35f, 7.15f, 9.35f, 8.65f);
                    graphics.DrawPath(pen, band);
                    NocturneTheme.FillRounded(graphics, green, new RectangleF(1.15f, 7.65f, 2.72f, 4.55f), 1.15f);
                    NocturneTheme.FillRounded(graphics, green, new RectangleF(7.4f, 7.65f, 2.7f, 4.55f), 1.15f);
                }

                using (var green = new LinearGradientBrush(new PointF(11, 6), new PointF(14.5f, 14.2f),
                    Color.FromArgb(194, 255, 143), Color.FromArgb(98, 217, 108)))
                using (var pen = new Pen(green, 1.23f))
                    NocturneTheme.DrawRounded(graphics, pen, new RectangleF(11.25f, 6.35f, 3.95f, 7.4f), 1.975f);
                using (var wheel = new Pen(Color.FromArgb(225, 255, 191), 1.05f) { StartCap = LineCap.Round, EndCap = LineCap.Round })
                    graphics.DrawLine(wheel, 13.225f, 7.95f, 13.225f, 9.45f);
            }
            finally { graphics.Restore(state); }
        }

        private static Icon CopyIcon(Bitmap bitmap)
        {
            IntPtr handle = bitmap.GetHicon();
            using (Icon borrowed = Icon.FromHandle(handle))
            {
                try { return (Icon)borrowed.Clone(); }
                finally { DestroyIcon(handle); }
            }
        }

        [DllImport("user32.dll")]
        private static extern bool DestroyIcon(IntPtr handle);
    }
}
