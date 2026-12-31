using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace BarracudaOverlay
{
    internal sealed class NocturneAudioDialog : Form
    {
        private static readonly Color Surface = Color.FromArgb(23, 27, 33);
        private static readonly Color CardSurface = Color.FromArgb(28, 33, 39);
        private static readonly Color DarkSurface = Color.FromArgb(17, 21, 26);
        private static readonly Color HeadsetBlue = Color.FromArgb(129, 203, 255);
        private static readonly Color Warning = Color.FromArgb(242, 189, 106);
        private static readonly Font TitleFont = new Font("Segoe UI", 20, FontStyle.Bold, GraphicsUnit.Pixel);
        private static readonly Font HeadingFont = new Font("Segoe UI", 14, FontStyle.Bold, GraphicsUnit.Pixel);
        private static readonly Font NoteFont = new Font("Segoe UI", 13, FontStyle.Regular, GraphicsUnit.Pixel);
        private readonly HeadsetMicrophone microphone;
        private readonly Func<HeadsetLink> link;
        private readonly Func<int, string> saveMonitorLevel;
        private readonly Timer refreshTimer = new Timer { Interval = 600 };
        private readonly Timer meterTimer = new Timer { Interval = 45 };
        private readonly Dictionary<string, NocturneAudioSlider> sessionRows = new Dictionary<string, NocturneAudioSlider>();
        private readonly NocturneAudioButton microphoneTab = new NocturneAudioButton("Микрофон");
        private readonly NocturneAudioButton volumeTab = new NocturneAudioButton("Громкость");
        private readonly NocturneSettingsCard inputCard = new NocturneSettingsCard();
        private readonly NocturneSettingsCard outputCard = new NocturneSettingsCard();
        private readonly Label physicalLabel = MakeLabel("Физическая кнопка", NocturneAudioText.BodyFont, NocturneTheme.Muted);
        private readonly Label physicalStatus = MakeLabel("—", HeadingFont, NocturneTheme.Muted);
        private readonly NocturneMuteSwitch mute = new NocturneMuteSwitch { Text = "Отключить микрофон в Windows" };
        private readonly NocturneAudioSlider micLevel = new NocturneAudioSlider("Уровень микрофона", 100, HeadsetBlue);
        private readonly NocturneAudioSlider headsetLevel = new NocturneAudioSlider("Громкость наушников", 100, HeadsetBlue);
        private readonly NocturneAudioSlider voiceLevel = new NocturneAudioSlider("Громкость своего голоса в наушниках",
            HeadsetMicrophone.MaximumMonitorLevel, HeadsetBlue);
        private readonly NocturneAudioButton testButton = new NocturneAudioButton("Начать проверку");
        private readonly NocturneAudioMeter meter = new NocturneAudioMeter();
        private readonly Label testNote = MakeLabel("", NoteFont, NocturneTheme.Muted, true);
        private readonly Label outputNote = MakeLabel("", NoteFont, Warning, true);
        private readonly Label appsNote = MakeLabel("", NocturneAudioText.BodyFont, NocturneTheme.Muted, true);
        private readonly Label message = MakeLabel("", NoteFont, Warning, true);
        private readonly Panel sessionList = new Panel { AutoScroll = true };
        private BarracudaAudio audio;
        private AudioSnapshot snapshot;
        private string captureId;
        private bool showVolume;
        private bool synapse;

        internal NocturneAudioDialog(HeadsetMicrophone microphone, Func<HeadsetLink> link, int monitorLevel,
            Func<int, string> saveMonitorLevel)
        {
            this.microphone = microphone;
            this.link = link;
            this.saveMonitorLevel = saveMonitorLevel;
            Text = "Микрофон и громкость";
            BackColor = Surface;
            StartPosition = FormStartPosition.CenterScreen;
            ShowInTaskbar = false;
            FormBorderStyle = FormBorderStyle.None;
            DoubleBuffered = true;
            KeyPreview = true;
            AutoScaleDimensions = new SizeF(96, 96);
            NocturneHelp.Install(this);
            AutoScaleMode = AutoScaleMode.Dpi;
            ClientSize = new Size(444, 471);
            CancelButton = null;
            BuildHeader();
            BuildMicrophone();
            voiceLevel.SetReading(monitorLevel);
            BuildVolume();
            Place(this, message, 22, 428, 400, 34);
            ShowPage(false);
            refreshTimer.Tick += delegate { RefreshAudio(); };
            meterTimer.Tick += delegate { RefreshMeter(); };
        }

        private void BuildHeader()
        {
            var title = MakeLabel(Text, TitleFont, NocturneTheme.Ink);
            var device = MakeLabel("Barracuda X Chroma · USB 2,4 ГГц", NoteFont, NocturneTheme.Muted);
            var glyph = new NocturneSettingsGlyph { Icon = NocturneIcon.Volume, ForeColor = NocturneTheme.Accent };
            var close = new NocturneSettingsIconButton { Icon = NocturneIcon.Close, AccessibleName = "Закрыть окно" };
            close.Click += delegate { Close(); };
            Place(this, glyph, 16, 16, 30, 30);
            Place(this, title, 53, 12, 326, 26);
            Place(this, device, 53, 37, 326, 19);
            Place(this, close, 400, 13, 30, 30);
            foreach (Control part in new Control[] { title, device, glyph })
                part.MouseDown += DragWindow;

            var tabs = new NocturneSettingsCard { Dark = true, Radius = 9 };
            Place(this, tabs, 12, 67, 420, 43);
            Place(tabs, microphoneTab, 4, 4, 204, 35);
            Place(tabs, volumeTab, 211, 4, 204, 35);
            microphoneTab.Click += delegate { ShowPage(false); };
            volumeTab.Click += delegate { ShowPage(true); };
        }

        private void BuildMicrophone()
        {
            Place(this, inputCard, 12, 121, 420, 305);
            Place(inputCard, physicalLabel, 12, 10, 248, 25);
            Func<HelpTopic> physicalHelp = () => String.IsNullOrEmpty(physicalStatus.AccessibleDescription)
                ? HelpTopics.Get("Физическая кнопка")
                : HelpTopics.Locked("Физическая кнопка",physicalStatus.AccessibleDescription,
                    "Проверьте подключение и состояние кнопки на гарнитуре.");
            NocturneHelp.Bind(physicalLabel,physicalHelp);
            NocturneHelp.Bind(physicalStatus,physicalHelp);
            physicalStatus.TextAlign = ContentAlignment.MiddleRight;
            Place(inputCard, physicalStatus, 264, 10, 144, 25);
            Place(inputCard, mute, 12, 37, 396, 32);
            Place(inputCard, micLevel, 12, 76, 396, 47);
            mute.Click += delegate { ChangeEndpoint(true, null, !mute.Checked); };
            micLevel.UserChanged += delegate(int value) { ChangeEndpoint(true, value, null); };

            var test = new NocturneSettingsCard { Radius = 9 };
            Place(inputCard, test, 12, 132, 396, 161);
            Place(test, MakeLabel("Проверка микрофона", HeadingFont, NocturneTheme.Ink), 10, 9, 204, 34);
            Place(test, testButton, 223, 9, 162, 34);
            NocturneHelp.Bind(testButton,() => testButton.Enabled ? HelpTopics.Get("Проверка микрофона") :
                HelpTopics.Locked("Проверка микрофона","Вход гарнитуры недоступен.",
                    "Проверьте подключение гарнитуры и устройство ввода в Windows."));
            NocturneHelp.Bind(voiceLevel,() => voiceLevel.Enabled ? HelpTopics.Get("Громкость своего голоса в наушниках") :
                HelpTopics.Locked("Громкость своего голоса",synapse ? "Razer Synapse управляет гарнитурой." :
                    "Для прослушивания нужна связь с гарнитурой.",
                    synapse ? "Закройте Synapse и повторите проверку." : "Подключите гарнитуру по 2,4 ГГц."));
            Place(test, MakeLabel("Входной сигнал", NoteFont, NocturneTheme.Muted), 10, 48, 375, 17);
            Place(test, meter, 11, 69, 373, 7);
            Place(test, testNote, 10, 80, 376, 30);
            Place(test, voiceLevel, 10, 111, 376, 43);
            voiceLevel.UserChanged += delegate(int level)
            {
                message.Text = saveMonitorLevel(level) ?? "";
                UpdateTest();
            };
            testButton.Click += delegate { ToggleTest(); };
        }

        private void BuildVolume()
        {
            Place(this, outputCard, 12, 121, 420, 305);
            Place(outputCard, headsetLevel, 12, 12, 396, 47);
            Place(outputCard, outputNote, 12, 58, 396, 30);
            Place(outputCard, new NocturneSettingsDivider { Tag = 66 }, 12, 66, 396, 1);
            var appsGlyph = new NocturneSettingsGlyph { Icon = NocturneIcon.Equalizer, ForeColor = NocturneTheme.Accent };
            Label appsHeader = MakeLabel("Приложения на Barracuda", HeadingFont, NocturneTheme.Ink);
            appsGlyph.Tag = appsHeader.Tag = 73;
            Place(outputCard, appsGlyph, 12, 73, 19, 25);
            Place(outputCard, appsHeader, 38, 73, 370, 25);
            sessionList.Tag = appsNote.Tag = 103;
            Place(outputCard, sessionList, 12, 103, 395, 188);
            Place(outputCard, appsNote, 12, 103, 395, 37);
            sessionList.BackColor = CardSurface;
            headsetLevel.UserChanged += delegate(int value) { ChangeEndpoint(false, value, null); };
        }

        protected override void OnLoad(EventArgs e)
        {
            base.OnLoad(e);
            RefreshAudio();
            refreshTimer.Start();
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            StopTest();
            base.OnFormClosing(e);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                StopTest();
                refreshTimer.Dispose();
                meterTimer.Dispose();
                if (audio != null)
                    audio.Dispose();
            }
            base.Dispose(disposing);
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys key)
        {
            if (key == Keys.Escape)
            {
                Close();
                return true;
            }
            return base.ProcessCmdKey(ref msg, key);
        }

        protected override void OnSizeChanged(EventArgs e)
        {
            base.OnSizeChanged(e);
            if (Width < 20 || Height < 20)
                return;
            Region old = Region;
            using (GraphicsPath path = NocturneTheme.Rounded(new RectangleF(0, 0, Width, Height), 16))
                Region = new Region(path);
            if (old != null)
                old.Dispose();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            using (var border = new Pen(Color.FromArgb(55, 60, 68)))
                NocturneTheme.DrawRounded(e.Graphics, border, new RectangleF(.5f, .5f, Width - 1f, Height - 1f), 16);
        }

        internal void ShowPage(bool volume)
        {
            if (volume)
                StopTest();
            showVolume = volume;
            inputCard.Visible = !volume;
            outputCard.Visible = volume;
            microphoneTab.Selected = !volume;
            volumeTab.Selected = volume;
            message.Text = "";
            if (IsHandleCreated)
                RefreshAudio();
        }

        private void RefreshAudio()
        {
            synapse = Battery.SynapseRunning();
            try
            {
                if (audio == null)
                    audio = new BarracudaAudio();
                AudioSnapshot next = audio.Read(showVolume);
                if (snapshot != null && snapshot.Input.Id != next.Input.Id)
                    micLevel.CancelDrag();
                if (snapshot != null && snapshot.Output.Id != next.Output.Id)
                    headsetLevel.CancelDrag();
                snapshot = next;
            }
            catch (COMException)
            {
                const string unavailable = "Служба звука Windows временно недоступна.";
                snapshot = new AudioSnapshot { Input = new EndpointReading(unavailable), Output = new EndpointReading(unavailable) };
            }
            mute.Enabled = snapshot.Input.Id != null;
            mute.Checked = mute.Enabled && snapshot.Input.Muted;
            SetEndpointSlider(micLevel, snapshot.Input);
            SetEndpointSlider(headsetLevel, snapshot.Output);
            RefreshHeadset();
            if (showVolume)
                UpdateSessions();
        }

        private static void SetEndpointSlider(NocturneAudioSlider slider, EndpointReading reading)
        {
            slider.Enabled = reading.Id != null;
            slider.SetReading(reading.Level);
        }

        private void UpdateSessions()
        {
            outputNote.Text = snapshot.Output.Error ?? "";
            outputNote.Visible = snapshot.Output.Id == null;
            int offset = outputNote.Visible ? 36 : 0;
            foreach (Control child in outputCard.Controls)
            {
                if (child.Tag is int)
                    child.Top = (int)Math.Round(((int)child.Tag + offset) * outputCard.Width / 420f);
            }

            var current = new HashSet<string>();
            foreach (AudioSessionReading reading in snapshot.Sessions)
            {
                if (!current.Add(reading.Id))
                    continue;
                NocturneAudioSlider row;
                if (!sessionRows.TryGetValue(reading.Id, out row))
                {
                    string sessionId = reading.Id;
                    row = new NocturneAudioSlider(reading.Name, 100, NocturneTheme.Accent, true) {
                        Dock = DockStyle.Top, Height = 50, BackColor = CardSurface
                    };
                    row.UserChanged += delegate(int value) { ChangeSession(sessionId, value); };
                    sessionRows.Add(reading.Id, row);
                    sessionList.Controls.Add(row);
                    row.BringToFront();
                }
                row.SetApplicationIcon(reading);
                row.SetReading(reading.Level);
            }
            foreach (string id in new List<string>(sessionRows.Keys))
            {
                if (current.Contains(id))
                    continue;
                sessionRows[id].Dispose();
                sessionRows.Remove(id);
            }
            appsNote.Text = snapshot.Output.Id == null ? "Микшер недоступен." :
                snapshot.SessionError ?? "Через Barracuda сейчас ничего не воспроизводится.";
            appsNote.Visible = sessionRows.Count == 0;
            sessionList.Visible = !appsNote.Visible;
        }

        private void ChangeEndpoint(bool input, int? level, bool? muted)
        {
            if (snapshot == null || audio == null)
                return;
            WriteAudio(delegate { return audio.SetEndpoint(input ? snapshot.Input.Id : snapshot.Output.Id, input, level, muted); });
        }

        internal void RefreshHeadset()
        {
            bool? physical = microphone.Muted;
            physicalStatus.Text = !physical.HasValue ? "—" : physical.Value ? "Отключён" : "Включён";
            physicalStatus.ForeColor = physical.HasValue ? NocturneTheme.Ink : NocturneTheme.Muted;
            string hint = physical.HasValue ? "" : link() == HeadsetLink.Disconnected ?
                "Нет связи с гарнитурой." : "Ожидаем сообщение гарнитуры о состоянии кнопки.";
            if (physicalStatus.AccessibleDescription != hint)
            {
                physicalStatus.AccessibleDescription = hint;
            }
            UpdateTest();
        }

        private void ChangeSession(string id, int value)
        {
            if (snapshot != null && audio != null)
                WriteAudio(delegate { return audio.SetSession(snapshot.Output.Id, id, value); });
        }

        private void WriteAudio(Func<bool> change)
        {
            try { message.Text = change() ? "" : "Устройство или аудиосессия уже недоступны."; }
            catch (COMException) { message.Text = "Windows не приняла изменение громкости."; }
            RefreshAudio();
        }

        private void ToggleTest()
        {
            message.Text = "";
            if (captureId != null)
                StopTest();
            else if (snapshot != null && snapshot.Input.Id != null && audio != null)
            {
                try
                {
                    if (audio.StartTest(snapshot.Input.Id))
                    {
                        captureId = snapshot.Input.Id;
                        meterTimer.Start();
                    }
                    else
                        message.Text = "Вход Barracuda изменился. Повторите проверку.";
                }
                catch (COMException)
                {
                    message.Text = "Не удалось открыть вход Barracuda. Проверьте доступ к микрофону в Windows.";
                }
                catch (UnauthorizedAccessException)
                {
                    message.Text = "Разрешите настольным приложениям доступ к микрофону в Windows.";
                }
            }
            UpdateTest();
        }

        private void RefreshMeter()
        {
            try
            {
                float peak = audio.TestPeak();
                meter.Level = microphone.Muted == true || snapshot.Input.Muted ? 0f : Math.Min(1, Math.Max(0, peak));
            }
            catch (COMException)
            {
                StopTest();
                message.Text = "Проверка остановлена. Вход Barracuda больше недоступен.";
                RefreshAudio();
            }
        }

        private void StopTest()
        {
            if (captureId == null)
                return;
            meterTimer.Stop();
            microphone.SetTestLevel(null);
            audio.StopTest();
            captureId = null;
            meter.Level = 0;
        }

        private void UpdateTest()
        {
            if (snapshot == null)
                return;
            HeadsetLink currentLink = link();
            bool canTest = snapshot.Input.Id != null && currentLink != HeadsetLink.Disconnected;
            if (captureId != null && (!canTest || captureId != snapshot.Input.Id))
                StopTest();
            bool running = captureId != null;
            bool canMonitor = canTest && !synapse && currentLink == HeadsetLink.Connected;
            bool muted = microphone.Muted == true || snapshot.Input.Muted;
            microphone.SetTestLevel(running && canMonitor && !muted ? voiceLevel.Value : (int?)null);
            testButton.Text = running ? "Завершить проверку" : "Начать проверку";
            testButton.AccessibleName = testButton.Text;
            testButton.Selected = running;
            testButton.Enabled = canTest;
            voiceLevel.Enabled = canMonitor;
            string monitor = microphone.TestStatus;
            string warning = snapshot.Input.Error;
            if (warning == null && currentLink == HeadsetLink.Disconnected)
                warning = "Нет связи с гарнитурой.";
            if (warning == null && running && muted)
                warning = microphone.Muted == true ? "Микрофон отключён на гарнитуре." : "Микрофон отключён в Windows.";
            if (warning == null && synapse)
                warning = "Закройте Synapse, чтобы услышать себя при проверке.";
            testNote.ForeColor = warning != null ? Warning : NocturneTheme.Muted;
            testNote.Text = warning ?? monitor ?? (running ? "Говорите обычным голосом." :
                canMonitor ? "Во время проверки вы услышите себя в наушниках." : "Ожидаем связь с гарнитурой.");
        }

        private static Label MakeLabel(string text, Font font, Color ink, bool wrap = false)
        {
            return new NocturneAudioLabel { Text = text, Font = font, ForeColor = ink,
                TextAlign = ContentAlignment.MiddleLeft, Wrap = wrap };
        }

        private static void Place(Control parent, Control child, int x, int y, int width, int height)
        {
            var card = parent as NocturneSettingsCard;
            child.BackColor = card == null ? parent.BackColor : card.Dark ? DarkSurface : CardSurface;
            child.Bounds = new Rectangle(x, y, width, height);
            if (child is Label && child.Height >= 22) NocturneHelp.Mark(child);
            parent.Controls.Add(child);
        }

        private void DragWindow(object sender, MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Left)
                return;
            ReleaseCapture();
            SendMessage(Handle, 0xa1, new IntPtr(2), IntPtr.Zero);
        }

        [DllImport("user32.dll")] private static extern bool ReleaseCapture();
        [DllImport("user32.dll")] private static extern IntPtr SendMessage(IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam);
    }

    internal static class NocturneAudioText
    {
        internal static readonly Font BodyFont = new Font("Segoe UI", 14, FontStyle.Regular, GraphicsUnit.Pixel);

        internal static void Draw(Graphics graphics, string text, Font font, Color ink, Rectangle bounds,
            StringAlignment alignment = StringAlignment.Near, bool wrap = false)
        {
            graphics.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
            using (var format = new StringFormat {
                Alignment = alignment, LineAlignment = StringAlignment.Center, Trimming = StringTrimming.EllipsisCharacter,
                FormatFlags = wrap ? StringFormatFlags.LineLimit : StringFormatFlags.NoWrap
            })
            using (var brush = new SolidBrush(ink))
                graphics.DrawString(text, font, brush, bounds, format);
        }
    }

    internal sealed class NocturneAudioLabel : Label
    {
        internal bool Wrap { get; set; }

        internal NocturneAudioLabel()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                ControlStyles.Opaque, true);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.Clear(BackColor);
            NocturneAudioText.Draw(e.Graphics, Text, Font, ForeColor, ClientRectangle,
                TextAlign == ContentAlignment.MiddleRight ? StringAlignment.Far : StringAlignment.Near, Wrap);
        }
    }

    internal sealed class NocturneAudioButton : NocturneSettingsClickable
    {
        private bool selected;

        internal bool Selected
        {
            get { return selected; }
            set
            {
                if (selected == value)
                    return;
                selected = value;
                Invalidate();
            }
        }

        internal NocturneAudioButton(string text)
        {
            SetStyle(ControlStyles.Opaque, true);
            SetStyle(ControlStyles.StandardClick | ControlStyles.StandardDoubleClick, false);
            Text = AccessibleName = text;
            Font = NocturneAudioText.BodyFont;
        }

        protected override void OnEnabledChanged(EventArgs e)
        {
            base.OnEnabledChanged(e);
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.Clear(BackColor);
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            Color fill = Color.FromArgb(39, 44, 52);
            if (Enabled && Selected)
                fill = Color.FromArgb(37, 54, 29);
            else if (Enabled && Hovered)
                fill = Color.FromArgb(47, 54, 63);
            Color ink = !Enabled ? NocturneTheme.Muted :
                Selected ? Color.FromArgb(220, 247, 196) : NocturneTheme.Ink;
            Color border = Focused ? NocturneTheme.Accent : Selected ?
                Color.FromArgb(69, 92, 54) : Color.FromArgb(52, 60, 69);
            var box = new RectangleF(.5f, .5f, Width - 1f, Height - 1f);
            using (var brush = new SolidBrush(fill))
                NocturneTheme.FillRounded(e.Graphics, brush, box, 8);
            using (var pen = new Pen(border))
                NocturneTheme.DrawRounded(e.Graphics, pen, box, 8);
            NocturneAudioText.Draw(e.Graphics, Text, Font, ink, ClientRectangle, StringAlignment.Center);
        }
    }

    internal static class AudioApplicationIcon
    {
        internal static Icon Load(uint processId, string sessionPath)
        {
            Icon icon = Extract(sessionPath);
            if (icon != null)
                return icon;
            try
            {
                using (Process process = Process.GetProcessById((int)processId))
                    return Extract(process.MainModule.FileName);
            }
            catch (ArgumentException) { return null; }
            catch (InvalidOperationException) { return null; }
            catch (Win32Exception) { return null; }
        }

        private static Icon Extract(string resource)
        {
            if (String.IsNullOrWhiteSpace(resource))
                return null;
            string path = Environment.ExpandEnvironmentVariables(resource.Trim().TrimStart('@'));
            int index = 0;
            int comma = path.LastIndexOf(',');
            if (comma >= 0 && Int32.TryParse(path.Substring(comma + 1), NumberStyles.Integer,
                CultureInfo.InvariantCulture, out index))
                path = path.Substring(0, comma);
            path = path.Trim().Trim('"');
            // Resolve local resources only. A session can publish an arbitrary icon path.
            if (path.Length < 4 || path[1] != ':' || path[2] != '\\' || !File.Exists(path))
                return null;

            IntPtr handle;
            int result = SHDefExtractIcon(path, index, 0, out handle, IntPtr.Zero, 24);
            if (handle == IntPtr.Zero)
                return null;
            try
            {
                if (result != 0)
                    return null;
                using (Icon borrowed = Icon.FromHandle(handle))
                    return (Icon)borrowed.Clone();
            }
            finally { DestroyIcon(handle); }
        }

        [DllImport("shell32.dll", EntryPoint = "SHDefExtractIconW", CharSet = CharSet.Unicode)]
        private static extern int SHDefExtractIcon(string file, int index, uint flags, out IntPtr largeIcon,
            IntPtr smallIcon, uint sizes);
        [DllImport("user32.dll")] private static extern bool DestroyIcon(IntPtr icon);
    }

    internal sealed class NocturneMuteSwitch : CheckBox
    {
        internal bool AccentWhenOn { get; set; }

        internal NocturneMuteSwitch()
        {
            FlatStyle = FlatStyle.Flat;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                ControlStyles.Opaque, true);
            Font = NocturneAudioText.BodyFont;
            AutoCheck = false;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.Clear(BackColor);
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            var track = new RectangleF(Width - 35, (Height - 19) / 2f, 34, 19);
            bool accent = Enabled && Checked && AccentWhenOn;
            Color fill = accent ? NocturneTheme.Accent : Checked ? Color.FromArgb(65, 74, 86) : Color.FromArgb(51, 58, 68);
            Color ink = Enabled ? NocturneTheme.Ink : NocturneTheme.Muted;
            using (var brush = new SolidBrush(fill))
                NocturneTheme.FillRounded(e.Graphics, brush, track, 9);
            using (var border = new Pen(Focused ? NocturneTheme.Accent : Color.FromArgb(91, 101, 114)))
                NocturneTheme.DrawRounded(e.Graphics, border, track, 9);
            using (var thumb = new SolidBrush(accent ? Color.FromArgb(27, 43, 14) : ink))
                e.Graphics.FillEllipse(thumb, track.X + (Checked ? 19 : 4), track.Y + 4, 11, 11);
            NocturneAudioText.Draw(e.Graphics, Text, Font, ink, new Rectangle(0, 0, Width - 45, Height));
        }
    }

    internal sealed class NocturneAudioSlider : Control
    {
        private readonly int maximum;
        private readonly Color accent;
        private readonly bool application;
        private readonly bool rawPercent;
        private Icon applicationIcon;
        private uint iconProcessId;
        private string audioIconPath;
        private bool dragging;
        internal int Value { get; private set; }
        internal event Action<int> UserChanged;
        internal event Action<int> ThumbMoved;

        internal NocturneAudioSlider(string title, int maximum, Color accent, bool application = false, bool rawPercent = false)
        {
            this.maximum = maximum;
            this.accent = accent;
            this.application = application;
            this.rawPercent = rawPercent;
            Text = AccessibleName = title;
            AccessibleRole = AccessibleRole.Slider;
            if (rawPercent)
                AccessibleDescription = FormatPercent();
            SetStyle(ControlStyles.UserPaint | ControlStyles.Selectable | ControlStyles.OptimizedDoubleBuffer |
                ControlStyles.AllPaintingInWmPaint | ControlStyles.Opaque, true);
            Font = NocturneAudioText.BodyFont;
            TabStop = true;
        }

        internal void SetApplicationIcon(AudioSessionReading reading)
        {
            if (iconProcessId == reading.ProcessId && audioIconPath == reading.IconPath)
                return;
            iconProcessId = reading.ProcessId;
            audioIconPath = reading.IconPath;
            if (applicationIcon != null)
                applicationIcon.Dispose();
            applicationIcon = AudioApplicationIcon.Load(iconProcessId, audioIconPath);
            Invalidate();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing && applicationIcon != null)
            {
                applicationIcon.Dispose();
                applicationIcon = null;
            }
            base.Dispose(disposing);
        }

        internal void SetReading(int value)
        {
            if (dragging || Value == value)
                return;
            Value = value;
            AccessibleDescription = FormatPercent();
            Invalidate();
        }

        internal void CancelDrag()
        {
            dragging = false;
            Capture = false;
        }

        protected override void OnEnabledChanged(EventArgs e)
        {
            base.OnEnabledChanged(e);
            if (!Enabled)
                CancelDrag();
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            e.Graphics.Clear(BackColor);
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            Color ink = Enabled ? NocturneTheme.Ink : NocturneTheme.Muted;
            int trackWidth = Math.Max(1, Width - 53);
            int trackY = Height - 13;
            float thumbX = 7 + trackWidth * (Enabled ? Value / (float)maximum : 0f);
            var track = new RectangleF(7, trackY - 2, trackWidth, 4);
            using (var brush = new SolidBrush(Color.FromArgb(59, 66, 77)))
                NocturneTheme.FillRounded(e.Graphics, brush, track, 2);
            using (var brush = new SolidBrush(Enabled ? accent : NocturneTheme.Muted))
            {
                if (Enabled && thumbX - 7 >= 2)
                    NocturneTheme.FillRounded(e.Graphics, brush, new RectangleF(7, trackY - 2, thumbX - 7, 4), 2);
                e.Graphics.FillEllipse(brush, thumbX - 6, trackY - 6, 12, 12);
            }
            int textInset = 0;
            if (application)
            {
                var iconBounds = new Rectangle(1, 3, 18, 18);
                if (applicationIcon == null)
                    NocturneIcons.Draw(e.Graphics, NocturneIcon.Overlay, iconBounds, NocturneTheme.Muted);
                else
                    e.Graphics.DrawIcon(applicationIcon, iconBounds);
                textInset = 26;
            }
            NocturneAudioText.Draw(e.Graphics, Text, Font, ink, new Rectangle(textInset, 0, Width - textInset, 24));
            NocturneAudioText.Draw(e.Graphics, Enabled ? FormatPercent() : "—",
                Font, ink, new Rectangle(Width - 44, trackY - 11, 44, 22), StringAlignment.Far);
            if (Focused)
                using (var pen = new Pen(accent))
                    NocturneTheme.DrawRounded(e.Graphics, pen, new RectangleF(.5f, .5f, Width - 1, Height - 1), 5);
        }

        protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
        protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left || e.Y < 20)
                return;
            Focus();
            dragging = true;
            Capture = true;
            MoveThumb(e.X);
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (dragging)
                MoveThumb(e.X);
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (!dragging || e.Button != MouseButtons.Left)
                return;
            MoveThumb(e.X);
            CancelDrag();
            Publish();
        }

        protected override void OnMouseCaptureChanged(EventArgs e)
        {
            base.OnMouseCaptureChanged(e);
            if (!Capture)
                dragging = false;
        }

        protected override bool IsInputKey(Keys key)
        {
            return KeyValue(key & Keys.KeyCode).HasValue || base.IsInputKey(key);
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            int? target = KeyValue(e.KeyCode);
            if (target.HasValue)
            {
                SetReading(Math.Min(maximum, Math.Max(0, target.Value)));
                Publish();
                e.Handled = true;
            }
        }

        private int? KeyValue(Keys key)
        {
            switch (key)
            {
                case Keys.Left:
                case Keys.Down: return Value - 1;
                case Keys.Right:
                case Keys.Up: return Value + 1;
                case Keys.PageDown: return Value - Math.Max(1, maximum / 10);
                case Keys.PageUp: return Value + Math.Max(1, maximum / 10);
                case Keys.Home: return 0;
                case Keys.End: return maximum;
                default: return null;
            }
        }

        private void MoveThumb(int x)
        {
            int value = (int)Math.Round((x - 7) * maximum / (double)Math.Max(1, Width - 53));
            value = Math.Min(maximum, Math.Max(0, value));
            if (Value == value)
                return;
            Value = value;
            AccessibleDescription = FormatPercent();
            Invalidate();
            Action<int> moved = ThumbMoved;
            if (moved != null)
                moved(Value);
        }

        private string FormatPercent() { return (rawPercent ? Value : Math.Round(Value * 100.0 / maximum)) + "%"; }

        private void Publish()
        {
            AccessibleDescription = FormatPercent();
            Action<int> changed = UserChanged;
            if (changed != null)
                changed(Value);
        }
    }

    internal sealed class NocturneAudioMeter : Control
    {
        private float level;
        internal float Level
        {
            set { if (level != value) { level = value; Invalidate(); } }
        }

        internal NocturneAudioMeter()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                ControlStyles.Opaque, true);
            AccessibleName = "Входной сигнал";
            AccessibleRole = AccessibleRole.Indicator;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.Clear(BackColor);
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            using (var track = new SolidBrush(Color.FromArgb(59, 66, 77)))
                NocturneTheme.FillRounded(e.Graphics, track, new RectangleF(0, 0, Width, Height), 3);
            if (level * Width >= 2)
                using (var progress = new SolidBrush(NocturneTheme.Accent))
                    NocturneTheme.FillRounded(e.Graphics, progress, new RectangleF(0, 0, Width * level, Height), 3);
        }
    }
}
