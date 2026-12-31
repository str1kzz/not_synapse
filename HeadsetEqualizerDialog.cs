using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace BarracudaOverlay
{
    internal sealed class HeadsetEqualizerDialog : Form
    {
        private const int MinimumGain = -12;
        private const int MaximumGain = 12;
        private const int DesignWidth = 476;
        private const int DesignHeight = 570;
        internal static readonly Font DetailFace=new Font("Segoe UI",13,GraphicsUnit.Pixel);
        private static readonly Font HeaderFace=new Font("Segoe UI Semibold",17,GraphicsUnit.Pixel);
        private static readonly Font DeviceFace=new Font("Segoe UI Semibold",14,GraphicsUnit.Pixel);
        private const int NcHitTestMessage = 0x0084;
        private const int ClientArea = 1;
        private const int CaptionArea = 2;
        private static readonly string[] Frequencies = {
            "31 Гц", "62 Гц", "125 Гц", "250 Гц", "500 Гц",
            "1 кГц", "2 кГц", "4 кГц", "8 кГц", "16 кГц"
        };
        private readonly Func<sbyte[], Task<HeadsetEqualizer.Snapshot>> exchange;
        private readonly Func<string> unavailable;
        private readonly Func<BatteryStatus> reading;
        private readonly Func<Task<SynapseCloseResult>> closeSynapse;
        private readonly Func<int, string, sbyte[], int> savePreset;
        private readonly Action<int> deletePreset;
        private readonly Action<int> presetApplied;
        private readonly NocturneEqualizerBand[] bands = new NocturneEqualizerBand[HeadsetEqualizer.BandCount];
        private readonly Label status = new Label {
            AutoSize = false, BackColor = Color.Transparent, ForeColor = NocturneTheme.Muted,
            Font = DetailFace, TextAlign = ContentAlignment.MiddleLeft,
            Bounds = new Rectangle(22, 448, 432, 43)
        };
        private readonly TextBox profileNameBox = new TextBox {
            Bounds = new Rectangle(22, 143, 310, 29), MaxLength = HeadsetPresetStore.MaximumNameLength,
            BorderStyle = BorderStyle.FixedSingle, BackColor = Color.FromArgb(25, 28, 34), ForeColor = NocturneTheme.Ink,
            Font = NocturneAudioText.BodyFont
        };
        private readonly NocturneDialogButton apply = new NocturneDialogButton {
            Text = "Применить", Accent = true, Bounds = new Rectangle(302, 516, 152, 36)
        };
        private readonly NocturneDialogButton reset = new NocturneDialogButton {
            Text = "Сбросить", Bounds = new Rectangle(353, 174, 101, 27)
        };
        private readonly NocturneDialogButton close = new NocturneDialogButton {
            Text = "Сохранить", Bounds = new Rectangle(192, 516, 100, 36)
        };
        private readonly NocturneDialogButton delete = new NocturneDialogButton {
            Text = String.Empty, Quiet = true, Icon = NocturneIcon.Trash, Bounds = new Rectangle(22, 516, 36, 36),
            AccessibleName = "Удалить пресет"
        };
        private readonly NocturneDialogButton captionClose = new NocturneDialogButton {
            Text = "×", Quiet = true, Bounds = new Rectangle(426, 14, 32, 32),
            AccessibleName = "Закрыть эквалайзер", Font = new Font("Segoe UI", 19, FontStyle.Regular, GraphicsUnit.Pixel),
            DialogResult = DialogResult.Cancel
        };
        private readonly NocturneDialogButton closeSynapseButton = new NocturneDialogButton {
            Text = "Закрыть Synapse", Warning = true, Icon = NocturneIcon.Power,
            Bounds = new Rectangle(290, 448, 164, 43), Font = new Font("Segoe UI Variable Text", 12, FontStyle.Regular, GraphicsUnit.Pixel),
            Visible = false, AccessibleName = "Закрыть Razer Synapse"
        };
        private readonly System.Windows.Forms.Timer readingTimer = new System.Windows.Forms.Timer { Interval = 1000 };
        private bool applying;
        private bool closingSynapse;
        private bool curveReady;
        private bool synapseBlocked;
        private bool synapseStateInitialized;
        private string lastUnavailable;
        private bool readOnly;
        private int presetSlot;
        private string profileTitle = "Пользовательский профиль";

        public HeadsetEqualizerDialog(Func<sbyte[], Task<HeadsetEqualizer.Snapshot>> exchange,
            Func<string> unavailable, string presetName, sbyte[] presetCurve,
            Func<BatteryStatus> reading = null, Func<Task<SynapseCloseResult>> closeSynapse = null,
            bool readOnly = false, int presetSlot = -1, Func<int, string, sbyte[], int> savePreset = null,
            Action<int> deletePreset = null, Action<int> presetApplied = null)
        {
            this.exchange = exchange;
            this.unavailable = unavailable;
            this.reading = reading;
            this.closeSynapse = closeSynapse ?? (() => SynapseCloser.CloseAsync(System.Threading.CancellationToken.None));
            this.readOnly = readOnly;
            this.presetSlot = presetSlot;
            this.savePreset = savePreset;
            this.deletePreset = deletePreset;
            this.presetApplied = presetApplied;
            profileTitle = String.IsNullOrEmpty(presetName) ? "Новый пресет" : presetName;
            profileNameBox.Text = presetName;
            Text = "Эквалайзер Razer · " + profileTitle;
            AccessibleName = "Эквалайзер Razer";
            NocturneHelp.Install(this);
            AutoScaleMode = AutoScaleMode.Dpi;
            StartPosition = FormStartPosition.CenterScreen;
            FormBorderStyle = FormBorderStyle.None;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = false;
            TopMost = true;
            BackColor = Color.FromArgb(20, 23, 29);
            ClientSize = new Size(DesignWidth, DesignHeight);
            DoubleBuffered = true;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);

            var help = new HelpBadge { Bounds = new Rectangle(172, 177, 21, 21), AccessibleName = "Подсказка. Полосы эквалайзера" };
            NocturneHelp.Bind(help,"Полосы эквалайзера");
            Controls.Add(help);
            NocturneHelp.Bind(profileNameBox,"Создать пресет");
            for (int i = 0; i < bands.Length; i++)
            {
                var band = new NocturneEqualizerBand(Frequencies[i]) {
                    Minimum = MinimumGain, Maximum = MaximumGain,
                    Bounds = new Rectangle(58 + i * 39, 215, 39, 214)
                };
                bands[i] = band;
                Controls.Add(band);
            }

            status.Text = presetCurve == null ? "Чтение кривой с гарнитуры…" : readOnly ?
                "Встроенный пресет. Просмотр не меняет гарнитуру." : "Кривая готова.";
            Controls.Add(status);
            Controls.Add(profileNameBox);
            Controls.Add(reset);
            Controls.Add(close);
            Controls.Add(apply);
            NocturneHelp.Bind(close,() => HelpTopics.Get(readOnly ? "Закрыть" : "Сохранить пресет"));
            NocturneHelp.Bind(reset,"Сбросить полосы");
            NocturneHelp.Bind(apply,() => readOnly ? HelpTopics.Get("Создать копию") :
                lastUnavailable != null ? HelpTopics.Locked("Применить",lastUnavailable,
                    "Проверьте связь по 2,4 ГГц и закройте Synapse.") : HelpTopics.Get("Применить"));
            Controls.Add(delete);
            Controls.Add(captionClose);
            Controls.Add(closeSynapseButton);

            AcceptButton = apply;
            CancelButton = captionClose;
            reset.Click += delegate { foreach (NocturneEqualizerBand band in bands) band.Value = 0; };
            apply.Click += async delegate { if (readOnly) BeginNewCopy(); else await ApplyCurve(); };
            close.Click += delegate { if (readOnly) Close(); else SaveCurve(); };
            delete.Click += delegate { DeleteCurve(); };
            closeSynapseButton.Click += async delegate { await CloseSynapse(); };
            captionClose.Click += delegate { Close(); };
            readingTimer.Tick += delegate { Invalidate(); RefreshSynapseAction(); };
            Shown += delegate { readingTimer.Start(); };
            FormClosed += delegate { readingTimer.Stop(); };

            if (presetCurve == null)
                Shown += async delegate { await LoadCurve(); };
            else
                SetCurve(presetCurve);
            RefreshEditorLayout();
            RefreshSynapseAction();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
                readingTimer.Dispose();
            base.Dispose(disposing);
        }

        protected override void OnSizeChanged(EventArgs e)
        {
            base.OnSizeChanged(e);
            UpdateRegion();
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            UpdateRegion();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            e.Graphics.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
            using (var brush = new LinearGradientBrush(ClientRectangle,
                Color.FromArgb(37, 42, 49), Color.FromArgb(20, 23, 29), 125f))
                e.Graphics.FillRectangle(brush, ClientRectangle);

            float scale = ClientSize.Width / (float)DesignWidth;
            DrawCaption(e.Graphics, scale);
            DrawDevice(e.Graphics, scale);
            DrawProfile(e.Graphics, scale);
            DrawScale(e.Graphics, scale);
            using (var pen = new Pen(Color.FromArgb(48, 53, 61)))
                NocturneTheme.DrawRounded(e.Graphics, pen,
                    new RectangleF(.5f, .5f, ClientSize.Width - 1.5f, ClientSize.Height - 1.5f), 18 * scale);
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            base.OnFormClosing(e);
            if (applying && e.CloseReason == CloseReason.UserClosing)
                e.Cancel = true;
        }

        protected override void WndProc(ref Message message)
        {
            base.WndProc(ref message);
            if (message.Msg != NcHitTestMessage || message.Result.ToInt32() != ClientArea)
                return;
            int raw = message.LParam.ToInt32();
            var point = PointToClient(new Point((short)(raw & 0xffff), (short)(raw >> 16)));
            if (point.Y < 61 * ClientSize.Width / DesignWidth)
                message.Result = new IntPtr(CaptionArea);
        }

        private void UpdateRegion()
        {
            if (ClientSize.Width <= 0 || ClientSize.Height <= 0)
                return;
            Region previous = Region;
            float scale = ClientSize.Width / (float)DesignWidth;
            using (GraphicsPath path = NocturneTheme.Rounded(
                new RectangleF(0, 0, ClientSize.Width, ClientSize.Height), 18 * scale))
                Region = new Region(path);
            if (previous != null)
                previous.Dispose();
        }

        private void DrawCaption(Graphics graphics, float scale)
        {
            RectangleF mark = Box(18, 14, 34, 34, scale);
            using (var brush = new SolidBrush(Color.FromArgb(37, 55, 30)))
                NocturneTheme.FillRounded(graphics, brush, mark, 11 * scale);
            NocturneIcons.Draw(graphics, NocturneIcon.Equalizer, Box(26, 22, 18, 18, scale), NocturneTheme.Accent);
            TextRenderer.DrawText(graphics, "Эквалайзер Razer", HeaderFace,
                Rect(63, 12, 280, 25, scale), NocturneTheme.Ink,
                TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter);
            TextRenderer.DrawText(graphics, profileTitle, DetailFace,
                Rect(63, 34, 280, 20, scale), NocturneTheme.Muted,
                TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
            TextRenderer.DrawText(graphics, "Полосы эквалайзера", DetailFace,
                Rect(24, 174, 220, 27, scale), NocturneTheme.Muted,
                TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter);
            if (readOnly)
                TextRenderer.DrawText(graphics, "Гц · уровень в дБ", DetailFace,
                    Rect(22, 516, 205, 36, scale), Color.FromArgb(113, 124, 135),
                    TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter);
        }

        private void DrawDevice(Graphics graphics, float scale)
        {
            RectangleF card = Box(16, 64, 444, 56, scale);
            using (var brush = new SolidBrush(Color.FromArgb(29, 33, 40)))
                NocturneTheme.FillRounded(graphics, brush, card, 13 * scale);
            using (var pen = new Pen(Color.FromArgb(43, 48, 56)))
                NocturneTheme.DrawRounded(graphics, pen, card, 13 * scale);
            using (var brush = new SolidBrush(Color.FromArgb(43, 48, 56)))
                NocturneTheme.FillRounded(graphics, brush, Box(27, 76, 32, 32, scale), 10 * scale);
            NocturneIcons.Draw(graphics, NocturneIcon.Headset, Box(34, 83, 18, 18, scale), NocturneTheme.Icon);

            BatteryStatus current = reading == null ? null : reading();
            string detail = current == null ? "Профиль гарнитуры" :
                current.Link == HeadsetLink.Connected ? "Устройство на связи" :
                current.Link == HeadsetLink.Disconnected ? "Нет связи с гарнитурой" :
                current.Percent.HasValue && !String.IsNullOrEmpty(current.Detail) ? current.Detail : "Ожидание данных";
            Color dot = current != null && current.Link == HeadsetLink.Disconnected ?
                Color.FromArgb(255, 121, 127) : current != null && current.Link == HeadsetLink.Unknown ?
                NocturneTheme.Muted : NocturneTheme.Accent;
            TextRenderer.DrawText(graphics, "Barracuda X Chroma", DeviceFace,
                Rect(70, 70, 270, 24, scale), NocturneTheme.Ink,
                TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
            TextRenderer.DrawText(graphics, detail, DetailFace,
                Rect(82, 94, 270, 20, scale), NocturneTheme.Muted,
                TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
            using (var brush = new SolidBrush(dot))
                graphics.FillEllipse(brush, 72 * scale, 101 * scale, 6 * scale, 6 * scale);
            string percent = current != null && current.Percent.HasValue ? current.Percent.Value + "%" : "—";
            TextRenderer.DrawText(graphics, percent, NocturneTheme.PercentFont,
                Rect(372, 78, 70, 28, scale), NocturneTheme.Ink,
                TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter | TextFormatFlags.Right);
        }

        private void DrawProfile(Graphics graphics, float scale)
        {
            if (readOnly)
            {
                RectangleF note = Box(16, 126, 444, 48, scale);
                using (var brush = new SolidBrush(Color.FromArgb(27, 38, 46)))
                    NocturneTheme.FillRounded(graphics, brush, note, 11 * scale);
                using (var pen = new Pen(Color.FromArgb(45, 65, 77)))
                    NocturneTheme.DrawRounded(graphics, pen, note, 11 * scale);
                NocturneIcons.Draw(graphics, NocturneIcon.Lock, Box(28, 141, 17, 17, scale), Color.FromArgb(129, 203, 255));
                TextRenderer.DrawText(graphics, "Настройки доступны только для просмотра.\nМожно создать свою копию.",
                    DetailFace, Rect(54, 128, 390, 44, scale), Color.FromArgb(169, 197, 216),
                    TextFormatFlags.NoPrefix | TextFormatFlags.VerticalCenter);
                return;
            }
            TextRenderer.DrawText(graphics, "Название пресета", DetailFace,
                Rect(22, 123, 220, 18, scale), NocturneTheme.Muted,
                TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter);
            RectangleF slot = Box(342, 143, 112, 26, scale);
            using (var brush = new SolidBrush(Color.FromArgb(31, 42, 28)))
                NocturneTheme.FillRounded(graphics, brush, slot, 8 * scale);
            NocturneIcons.Draw(graphics, NocturneIcon.Star, Box(350, 149, 13, 13, scale), NocturneTheme.Accent);
            TextRenderer.DrawText(graphics, presetSlot >= 0 ? "Слот " + (presetSlot + 1) + " из 2" : "Новый слот",
                DetailFace, Rect(367, 143, 85, 26, scale), Color.FromArgb(169, 201, 149),
                TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
        }

        private void DrawScale(Graphics graphics, float scale)
        {
            RectangleF card = Box(16, 207, 444, 238, scale);
            using (var brush = new SolidBrush(Color.FromArgb(25, 28, 34)))
                NocturneTheme.FillRounded(graphics, brush, card, 15 * scale);
            using (var pen = new Pen(Color.FromArgb(42, 47, 55)))
                NocturneTheme.DrawRounded(graphics, pen, card, 15 * scale);
            DrawScaleLabel(graphics, "+12", 239, scale);
            DrawScaleLabel(graphics, "0", 309, scale);
            DrawScaleLabel(graphics, "−12", 379, scale);
        }

        private static void DrawScaleLabel(Graphics graphics, string text, int y, float scale)
        {
            TextRenderer.DrawText(graphics, text, DetailFace,
                Rect(19, y, 35, 18, scale), NocturneTheme.Muted,
                TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter | TextFormatFlags.Right);
        }

        private static RectangleF Box(float x, float y, float width, float height, float scale)
        {
            return new RectangleF(x * scale, y * scale, width * scale, height * scale);
        }

        private static Rectangle Rect(float x, float y, float width, float height, float scale)
        {
            return new Rectangle((int)(x * scale), (int)(y * scale),
                (int)(width * scale), (int)(height * scale));
        }

        private async Task LoadCurve()
        {
            HeadsetEqualizer.Snapshot snapshot = await exchange(null);
            if (IsDisposed || Disposing)
                return;
            if (snapshot == null || snapshot.Curve == null)
            {
                status.Text = "Не удалось прочитать кривую. Проверьте подключение и закройте Synapse, затем откройте окно снова.";
                SetEditingEnabled(false);
                return;
            }

            SetCurve(snapshot.Curve);
            status.Text = snapshot.Preset == HeadsetEqPreset.Custom ? "Активный пресет — Custom." :
                "Нажмите «Применить», чтобы сохранить кривую и включить Custom.";
            RefreshEditorLayout();
            RefreshSynapseAction();
        }

        private void SetCurve(sbyte[] curve)
        {
            curveReady = true;
            for (int i = 0; i < bands.Length; i++)
            {
                NocturneEqualizerBand band = bands[i];
                int gain = curve[i];
                band.Minimum = Math.Min(MinimumGain, gain);
                band.Maximum = Math.Max(MaximumGain, gain);
                band.Value = gain;
            }
        }

        private void RefreshEditorLayout()
        {
            profileNameBox.Visible = !readOnly;
            reset.Visible = !readOnly;
            delete.Visible = !readOnly && presetSlot >= 0 && deletePreset != null;
            close.Text = readOnly ? "Закрыть" : "Сохранить";
            close.DialogResult = readOnly ? DialogResult.Cancel : DialogResult.None;
            apply.Text = readOnly ? "Создать копию" : "Применить";
            apply.Icon = readOnly ? NocturneIcon.Copy : (NocturneIcon?)null;
            Text = "Эквалайзер Razer · " + profileTitle;
            SetEditingEnabled(curveReady && !applying && !closingSynapse);
            Invalidate();
        }

        private void BeginNewCopy()
        {
            string sourceName = profileTitle;
            readOnly = false;
            presetSlot = -1;
            profileTitle = "Новый пресет";
            string copyName = sourceName + " — копия";
            profileNameBox.Text = copyName.Substring(0, Math.Min(copyName.Length, HeadsetPresetStore.MaximumNameLength));
            status.ForeColor = NocturneTheme.Muted;
            status.Text = "Копия готова к редактированию. Сохраните её в одном из двух слотов.";
            RefreshEditorLayout();
            profileNameBox.Focus();
            profileNameBox.SelectAll();
        }

        private bool SaveCurrent()
        {
            if (savePreset == null)
                return true;
            string name = profileNameBox.Text.Trim();
            if (name.Length == 0)
            {
                status.Text = "Введите название пресета.";
                profileNameBox.Focus();
                return false;
            }
            try
            {
                presetSlot = savePreset(presetSlot, name, Array.ConvertAll(bands, band => (sbyte)band.Value));
                profileTitle = name;
                RefreshEditorLayout();
                return true;
            }
            catch (Exception error)
            {
                status.Text = "Не удалось сохранить пресет: " + error.Message;
                return false;
            }
        }

        private void SaveCurve()
        {
            if (!SaveCurrent())
                return;
            DialogResult = DialogResult.OK;
            Close();
        }

        private void DeleteCurve()
        {
            if (deletePreset == null || presetSlot < 0)
                return;
            if (MessageBox.Show(this, "Удалить пресет «" + profileTitle + "»?", "Эквалайзер Razer",
                MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
                return;
            try
            {
                deletePreset(presetSlot);
                DialogResult = DialogResult.OK;
                Close();
            }
            catch (Exception error)
            {
                status.Text = "Не удалось удалить пресет: " + error.Message;
            }
        }

        private async Task ApplyCurve()
        {
            string reason = unavailable();
            if (reason != null)
            {
                status.Text = reason;
                RefreshSynapseAction();
                return;
            }
            if (!SaveCurrent())
                return;

            applying = true;
            SetEditingEnabled(false);
            closeSynapseButton.Enabled = false;
            close.Enabled = captionClose.Enabled = false;
            status.Text = "Применение кривой…";
            var curve = Array.ConvertAll(bands, band => (sbyte)band.Value);
            HeadsetEqualizer.Snapshot snapshot = await exchange(curve);
            applying = false;
            if (IsDisposed || Disposing)
                return;

            bool confirmed = snapshot != null && snapshot.Preset == HeadsetEqPreset.Custom &&
                snapshot.Curve != null && snapshot.Curve.SequenceEqual(curve);
            close.Enabled = captionClose.Enabled = true;
            closeSynapseButton.Enabled = true;
            SetEditingEnabled(true);
            if (confirmed)
            {
                if (presetApplied != null)
                    presetApplied(presetSlot);
                status.Text = "Кривая применена. Активный пресет — Custom.";
                DialogResult = DialogResult.OK;
                Close();
            }
            else
                status.Text = "Гарнитура не подтвердила правки. Проверьте подключение и нажмите «Применить» ещё раз.";
        }

        private void RefreshSynapseAction()
        {
            if (closingSynapse)
                return;
            string reason = readOnly ? null : unavailable();
            bool blocked = reason == "Закройте Razer Synapse";
            if (synapseStateInitialized && blocked == synapseBlocked && reason == lastUnavailable)
                return;
            bool wasBlocked = synapseBlocked;
            bool wasUnavailable = lastUnavailable != null;
            synapseBlocked = blocked;
            synapseStateInitialized = true;
            lastUnavailable = reason;
            closeSynapseButton.Visible = blocked;
            status.Bounds = Rect(22,448,blocked?260:432,52,ClientSize.Width/(float)DesignWidth);
            if (blocked)
            {
                status.Text = "Razer Synapse запущен\nДля записи в гарнитуру закройте его.";
                status.ForeColor = Color.FromArgb(242, 189, 106);
            }
            else
            {
                status.ForeColor = NocturneTheme.Muted;
                if (reason != null)
                    status.Text = reason;
                else if (wasUnavailable)
                    status.Text = wasBlocked ? "Synapse закрыт. Теперь можно записать кривую." : "Гарнитура доступна. Можно применить кривую.";
            }
            SetEditingEnabled(curveReady);
        }

        private async Task CloseSynapse()
        {
            if (closingSynapse || applying)
                return;
            closingSynapse = true;
            closeSynapseButton.Enabled = false;
            SetEditingEnabled(false);
            status.Text = "Закрываем Razer Synapse…";
            SynapseCloseResult result;
            try { result = await closeSynapse(); }
            catch (Exception error)
            {
                result = new SynapseCloseResult(false, "Synapse ещё запущен", error.Message);
            }
            closingSynapse = false;
            if (IsDisposed || Disposing)
                return;
            if (result.Success)
            {
                synapseBlocked = false;
                closeSynapseButton.Visible = false;
                status.Bounds = new Rectangle(22, 448, 432, 43);
                status.ForeColor = NocturneTheme.Accent;
                status.Text = "Synapse закрыт. Теперь можно записать кривую.";
                SetEditingEnabled(curveReady);
                if (!curveReady)
                    await LoadCurve();
            }
            else
            {
                status.Text = result.Title + "\n" + result.Detail;
                closeSynapseButton.Enabled = true;
            }
        }

        private void SetEditingEnabled(bool enabled)
        {
            bool editable = enabled && !readOnly;
            foreach (NocturneEqualizerBand band in bands)
                band.Enabled = editable;
            profileNameBox.Enabled = editable;
            reset.Enabled = editable;
            close.Enabled = readOnly || enabled && savePreset != null;
            delete.Enabled = editable && deletePreset != null;
            apply.Enabled = readOnly || enabled && unavailable() == null;
        }

        internal static string FormatGain(int gain)
        {
            return gain.ToString("+0;-0;0", CultureInfo.InvariantCulture);
        }
    }

    internal sealed class NocturneEqualizerBand : Control
    {
        private const int DesignWidth = 39;
        private const int DesignHeight = 214;
        private const int TrackTop = 32;
        private const int TrackHeight = 140;
        private readonly string frequency;
        private int minimum = -12;
        private int maximum = 12;
        private int value;
        private bool dragging;
        internal event Action ValueChanged;
        internal bool Embedded { get; set; }


        internal NocturneEqualizerBand(string frequency)
        {
            this.frequency = frequency;
            AccessibleName = frequency + ", усиление в дБ";
            AccessibleRole = AccessibleRole.Slider;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                ControlStyles.OptimizedDoubleBuffer | ControlStyles.SupportsTransparentBackColor, true);
            BackColor = Color.Transparent;
            TabStop = true;
            Cursor = Cursors.Hand;
        }

        internal int Minimum
        {
            get { return minimum; }
            set { minimum = value; if (this.value < minimum) Value = minimum; else Invalidate(); }
        }

        internal int Maximum
        {
            get { return maximum; }
            set { maximum = value; if (this.value > maximum) Value = maximum; else Invalidate(); }
        }

        internal int Value
        {
            get { return value; }
            set
            {
                int next = Math.Max(minimum, Math.Min(maximum, value));
                if (next == this.value)
                    return;
                this.value = next;
                AccessibleDescription = HeadsetEqualizerDialog.FormatGain(value) + " дБ";
                Invalidate();
                if (ValueChanged!=null) ValueChanged();
            }
        }

        protected override bool IsInputKey(Keys keyData)
        {
            Keys key = keyData & Keys.KeyCode;
            return key == Keys.Up || key == Keys.Down || key == Keys.Left || key == Keys.Right || base.IsInputKey(keyData);
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            int step = 0;
            if (e.KeyCode == Keys.Up || e.KeyCode == Keys.Right) step = 1;
            else if (e.KeyCode == Keys.Down || e.KeyCode == Keys.Left) step = -1;
            else if (e.KeyCode == Keys.PageUp) step = 3;
            else if (e.KeyCode == Keys.PageDown) step = -3;
            else if (e.KeyCode == Keys.Home) Value = minimum;
            else if (e.KeyCode == Keys.End) Value = maximum;
            else return;
            if (step != 0) Value += step;
            e.Handled = true;
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left)
                return;
            Focus();
            dragging = true;
            Capture = true;
            SetFromY(e.Y);
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (dragging)
                SetFromY(e.Y);
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            dragging = false;
            Capture = false;
        }

        protected override void OnMouseDoubleClick(MouseEventArgs e)
        {
            base.OnMouseDoubleClick(e);
            if (e.Button == MouseButtons.Left)
                Value = 0;
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            base.OnMouseWheel(e);
            Value += e.Delta > 0 ? 1 : -1;
        }

        protected override void OnEnabledChanged(EventArgs e)
        {
            base.OnEnabledChanged(e);
            Invalidate();
        }

        protected override void OnGotFocus(EventArgs e)
        {
            base.OnGotFocus(e);
            Invalidate();
        }

        protected override void OnLostFocus(EventArgs e)
        {
            base.OnLostFocus(e);
            Invalidate();
        }

        private void SetFromY(int y)
        {
            float logicalY = y * DesignHeight / (float)Math.Max(1, Height);
            float position = Math.Max(0, Math.Min(TrackHeight, logicalY - TrackTop));
            Value = maximum - (int)Math.Round(position / TrackHeight * (maximum - minimum));
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            e.Graphics.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
            float sx = Width / (float)DesignWidth;
            float sy = Height / (float)DesignHeight;
            float center = 19.5f * sx;
            if (Embedded) sx = sy;
            float top = TrackTop * sy;
            float height = TrackHeight * sy;
            float zero = top + (maximum / (float)(maximum - minimum)) * height;
            float marker = top + ((maximum - value) / (float)(maximum - minimum)) * height;
            Color accent = Enabled ? NocturneTheme.Accent : Embedded ? MouseUi.C(0x87bad9) : Color.FromArgb(88, 98, 91);
            var face=Embedded?Font:HeadsetEqualizerDialog.DetailFace;
            var padding=Embedded?TextFormatFlags.NoPadding:TextFormatFlags.Default;

            TextRenderer.DrawText(e.Graphics, HeadsetEqualizerDialog.FormatGain(value), face,
                new Rectangle(0, 0, Width, (int)(22 * sy)), value > 0 && Enabled ? Color.FromArgb(198, 232, 170) : NocturneTheme.Muted,
                padding | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter | TextFormatFlags.HorizontalCenter);
            using (var brush = new SolidBrush(Color.FromArgb(55, 60, 68)))
                NocturneTheme.FillRounded(e.Graphics, brush, new RectangleF(center - 1.5f * sx, top, 3 * sx, height), 1.5f * sx);
            if (Math.Abs(marker - zero) > .5f)
            {
                using (var brush = new SolidBrush(accent))
                    NocturneTheme.FillRounded(e.Graphics, brush,
                        new RectangleF(center - 1.5f * sx, Math.Min(marker, zero), 3 * sx, Math.Abs(marker - zero)), 1.5f * sx);
            }
            float radius = 6.5f * sx;
            using (var brush = new SolidBrush(accent))
                e.Graphics.FillEllipse(brush, center - radius, marker - radius, radius * 2, radius * 2);
            using (var pen = new Pen(Enabled ? Color.FromArgb(217, 255, 192) : NocturneTheme.Muted, Math.Max(1, 2 * sx)))
                e.Graphics.DrawEllipse(pen, center - radius, marker - radius, radius * 2, radius * 2);
            if (Focused && Enabled)
            {
                using (var pen = new Pen(Color.FromArgb(80, NocturneTheme.Accent)))
                    NocturneTheme.DrawRounded(e.Graphics, pen,
                        new RectangleF(center - 11 * sx, top - 4 * sy, 22 * sx, height + 8 * sy), 6 * sx);
            }
            TextRenderer.DrawText(e.Graphics, frequency.Replace(" Гц", "").Replace(" кГц", "k"), face,
                new Rectangle(0, (int)(184 * sy), Width, (int)(23 * sy)), NocturneTheme.Muted,
                padding | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter | TextFormatFlags.HorizontalCenter);
        }
    }

    internal sealed class NocturneDialogButton : Control, IButtonControl
    {
        private bool hovered;
        private bool pressed;
        private bool defaultButton;

        internal bool Accent { get; set; }
        internal bool SoftAccent { get; set; }
        internal bool Quiet { get; set; }
        internal bool Warning { get; set; }
        internal NocturneIcon? Icon { get; set; }
        public DialogResult DialogResult { get; set; }

        public NocturneDialogButton()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                ControlStyles.OptimizedDoubleBuffer | ControlStyles.SupportsTransparentBackColor, true);
            SetStyle(ControlStyles.StandardClick, false);
            BackColor = Color.Transparent;
            ForeColor = NocturneTheme.Ink;
            Font = NocturneTheme.ActionFont;
            AccessibleRole = AccessibleRole.PushButton;
            TabStop = true;
            Cursor = Cursors.Hand;
        }

        public void NotifyDefault(bool value)
        {
            defaultButton = value;
            Invalidate();
        }

        public void PerformClick()
        {
            if (Enabled && Visible)
                OnClick(EventArgs.Empty);
        }

        protected override void OnTextChanged(EventArgs e)
        {
            base.OnTextChanged(e);
            if (String.IsNullOrEmpty(AccessibleName))
                AccessibleName = Text;
            Invalidate();
        }

        protected override void OnEnabledChanged(EventArgs e)
        {
            base.OnEnabledChanged(e);
            Invalidate();
        }

        protected override void OnMouseEnter(EventArgs e)
        {
            base.OnMouseEnter(e);
            hovered = true;
            Invalidate();
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            hovered = false;
            pressed = false;
            Invalidate();
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left)
                return;
            Focus();
            pressed = true;
            Invalidate();
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            bool click = pressed && ClientRectangle.Contains(e.Location);
            pressed = false;
            Invalidate();
            if (click)
                PerformClick();
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (e.KeyCode != Keys.Enter && e.KeyCode != Keys.Space)
                return;
            PerformClick();
            e.Handled = true;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            e.Graphics.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
            bool softAccent = Enabled && Accent && SoftAccent && !Warning;
            Color background = Warning ? Color.FromArgb(242, 189, 106) : Accent ? NocturneTheme.Accent : Quiet ? Color.Transparent : Color.FromArgb(39, 44, 52);
            Color foreground = Warning ? Color.FromArgb(38, 29, 16) : Accent ? Color.FromArgb(27, 43, 14) : NocturneTheme.Ink;
            if (!Enabled)
            {
                background = Accent ? Color.FromArgb(75, 98, 55) : Color.FromArgb(34, 38, 44);
                foreground = NocturneTheme.Muted;
            }
            else if (softAccent)
            {
                background = pressed ? Color.FromArgb(49, 70, 36) : hovered ? Color.FromArgb(66, 94, 48) : Color.FromArgb(58, 83, 42);
                foreground = Color.FromArgb(223, 244, 207);
            }
            else if (pressed)
                background = Warning ? Color.FromArgb(216, 163, 80) : Accent ? Color.FromArgb(137, 207, 74) : Color.FromArgb(54, 60, 69);
            else if (hovered || defaultButton && !Accent)
                background = Warning ? Color.FromArgb(255, 209, 138) : Accent ? Color.FromArgb(173, 244, 111) : Color.FromArgb(48, 53, 61);

            var bounds = new RectangleF(.5f, .5f, Width - 1f, Height - 1f);
            if (background.A > 0)
            {
                using (var brush = new SolidBrush(background))
                    NocturneTheme.FillRounded(e.Graphics, brush, bounds, Quiet ? 9 : 8);
            }
            if (softAccent || !Accent && !Quiet || Focused)
            {
                Color border = softAccent ? Color.FromArgb(75, 100, 56) : Color.FromArgb(54, 60, 68);
                using (var pen = new Pen(Focused ? NocturneTheme.Accent : border))
                    NocturneTheme.DrawRounded(e.Graphics, pen, bounds, Quiet ? 9 : 8);
            }
            Rectangle textBounds = ClientRectangle;
            if (Icon.HasValue)
            {
                NocturneIcons.Draw(e.Graphics, Icon.Value, new RectangleF(11, (Height - 16) / 2f, 16, 16), foreground);
                textBounds = new Rectangle(32, 0, Width - 36, Height);
            }
            NocturneSettingsText.DrawText(e.Graphics, Text, Font, textBounds, foreground,
                TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter | TextFormatFlags.HorizontalCenter);
        }
    }
}
