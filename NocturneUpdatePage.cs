using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace BarracudaOverlay
{
    internal sealed class NocturneUpdatePage : NocturneResponsiveScrollPanel
    {
        private static readonly Color PageBack = Color.FromArgb(23, 27, 33);
        private static readonly Color Blue = Color.FromArgb(145, 201, 245);
        private static readonly Color Amber = Color.FromArgb(255, 196, 122);
        private static readonly Font Heading = new Font("Segoe UI Semibold", 22, FontStyle.Regular, GraphicsUnit.Pixel);
        private static readonly Font Body = new Font("Segoe UI", 14, FontStyle.Regular, GraphicsUnit.Pixel);
        private static readonly Font BodyStrong = new Font("Segoe UI Semibold", 14, FontStyle.Regular, GraphicsUnit.Pixel);
        private static readonly Font Strong = new Font("Segoe UI Semibold", 15, FontStyle.Regular, GraphicsUnit.Pixel);
        private static readonly Font VersionFont = new Font("Segoe UI Semibold", 29, FontStyle.Regular, GraphicsUnit.Pixel);
        private static readonly Font Small = new Font("Segoe UI", 13, FontStyle.Regular, GraphicsUnit.Pixel);
        private static readonly Font SmallStrong = new Font("Segoe UI Semibold", 13, FontStyle.Regular, GraphicsUnit.Pixel);
        private readonly AppUpdates updates;
        private readonly Label heading = MakeLabel("Обновления", 25, 21, 250, 30, Heading, NocturneTheme.Ink);
        private readonly Label introduction = MakeLabel("Стабильные выпуски. Проверка перед установкой.",
            25, 54, 350, 24, Body, NocturneTheme.Muted);
        private readonly NocturneUpdateHero hero = new NocturneUpdateHero { Bounds = new Rectangle(25, 96, 470, 170) };
        private readonly NocturneUpdateHeroIcon heroIcon = new NocturneUpdateHeroIcon {
            Bounds = new Rectangle(18, 18, 42, 42), Icon = NocturneIcon.Replay
        };
        private readonly Label heroKicker = MakeLabel("", 74, 16, 260, 21, SmallStrong, Blue);
        private readonly Label heroTitle = MakeLabel("", 74, 38, 260, 42, Strong, NocturneTheme.Ink);
        private readonly Label heroVersion = MakeLabel("", 350, 22, 100, 36, VersionFont, Blue);
        private readonly Panel route = new Panel { Bounds = new Rectangle(19, 82, 432, 70), BackColor = Color.Transparent };
        private readonly Label sourceCaption = MakeLabel("Установлена", 0, 12, 150, 20, Small, NocturneTheme.Muted);
        private readonly Label sourceVersion = MakeLabel("", 0, 33, 150, 24, BodyStrong, NocturneTheme.Ink);
        private readonly Label targetCaption = MakeLabel("После обновления", 282, 12, 150, 20, Small, NocturneTheme.Muted);
        private readonly Label targetVersion = MakeLabel("", 282, 33, 150, 24, BodyStrong, Blue);
        private readonly Label arrow = MakeLabel("→", 197, 26, 38, 26, Strong, NocturneTheme.Muted);
        private readonly NocturneSettingsDivider routeDivider = new NocturneSettingsDivider { Bounds = new Rectangle(0, 0, 432, 1) };
        private readonly NocturneSettingsCard channel = new NocturneSettingsCard {
            Bounds = new Rectangle(366, 23, 129, 29), Radius = 7, TabStop = false
        };
        private readonly Panel download = new Panel { Bounds = new Rectangle(19, 82, 432, 70), BackColor = Color.Transparent };
        private readonly Label downloadCaption = MakeLabel("Загрузка стабильного выпуска", 0, 12, 330, 20, Small, NocturneTheme.Muted);
        private readonly Label progressValue = MakeLabel("", 370, 12, 62, 20, SmallStrong, Blue);
        private readonly Panel progress = new Panel { Bounds = new Rectangle(0, 44, 432, 6), BackColor = Color.FromArgb(52, 60, 70) };
        private readonly Panel progressFill = new Panel { Height = 6, BackColor = Blue };
        private readonly NocturneSettingsCard notesCard = new NocturneSettingsCard { Radius = 10 };
        private readonly Label notesTitle = MakeLabel("Что в этой версии", 25, 286, 250, 26, BodyStrong, NocturneTheme.Ink);
        private readonly Label notesMeta = MakeLabel("GitHub · стабильный выпуск", 275, 286, 220, 26, Small, NocturneTheme.Muted);
        private readonly NocturneScrollPanel notesViewport = new NocturneScrollPanel {
            Bounds = new Rectangle(25, 318, 470, 50), BackColor = PageBack, AutoScroll = true, TabStop = false
        };
        private readonly Label notes = MakeLabel("", 0, 0, 470, 24, Body, NocturneTheme.Muted);
        private readonly NocturneDialogButton action = new NocturneDialogButton {
            Bounds = new Rectangle(25, 388, 470, 43), Font = Strong
        };
        private readonly Label assurance = MakeLabel("", 25, 440, 470, 24, Small, NocturneTheme.Muted);
        private bool arranging;

        internal NocturneUpdatePage(AppUpdates updates)
        {
            this.updates = updates;
            BackColor = PageBack;
            AutoScroll = true;
            Controls.Add(heading);
            NocturneHelp.Mark(heading);
            Controls.Add(introduction);
            channel.Controls.Add(MakeLabel("GitHub Releases", 8, 1, 113, 26, Small, NocturneTheme.Muted));
            Controls.Add(channel);

            heroTitle.TextAlign = ContentAlignment.TopLeft;
            heroVersion.TextAlign = ContentAlignment.MiddleRight;
            sourceCaption.TextAlign = ContentAlignment.TopLeft;
            sourceVersion.TextAlign = ContentAlignment.TopLeft;
            targetCaption.TextAlign = ContentAlignment.TopRight;
            targetVersion.TextAlign = ContentAlignment.MiddleRight;
            heroVersion.AccessibleName = "Версия выпуска";
            hero.Controls.Add(heroIcon);
            hero.Controls.Add(heroKicker);
            hero.Controls.Add(heroTitle);
            hero.Controls.Add(heroVersion);

            route.Controls.Add(routeDivider);
            route.Controls.Add(sourceCaption);
            route.Controls.Add(sourceVersion);
            arrow.TextAlign = ContentAlignment.MiddleCenter;
            route.Controls.Add(arrow);
            route.Controls.Add(targetCaption);
            route.Controls.Add(targetVersion);
            hero.Controls.Add(route);

            progressValue.TextAlign = ContentAlignment.MiddleRight;
            download.Controls.Add(downloadCaption);
            download.Controls.Add(progressValue);
            progress.Controls.Add(progressFill);
            download.Controls.Add(progress);
            hero.Controls.Add(download);
            Controls.Add(hero);

            notesMeta.TextAlign = ContentAlignment.MiddleRight;
            notes.TextAlign = ContentAlignment.TopLeft;
            notesViewport.Controls.Add(notes);
            notesViewport.BackColor = Color.FromArgb(28, 33, 39);
            notesCard.Controls.Add(notesTitle);
            notesCard.Controls.Add(notesMeta);
            notesCard.Controls.Add(notesViewport);
            Controls.Add(notesCard);
            assurance.TextAlign = ContentAlignment.TopLeft;
            Controls.Add(assurance);

            action.Click += async delegate
            {
                if (updates.State == UpdateState.Available || updates.State == UpdateState.Blocked)
                    await updates.InstallAsync();
                else
                    await updates.CheckAsync();
            };
            Controls.Add(action);
            SizeChanged += delegate { Arrange(); };
            VisibleChanged += delegate { if (Visible) Arrange(); };
            progress.SizeChanged += delegate { UpdateProgressFill(); };
            updates.Changed += Render;
            Render();
        }

        private void Render()
        {
            string kicker;
            string text;
            string button;
            string explanation;
            string version = AppChangelog.CurrentVersion;
            bool offer = updates.State == UpdateState.Available || updates.State == UpdateState.Blocked;
            bool hasRelease = updates.Release != null;
            if (hasRelease)
                version = updates.Release.Version.ToString(3);
            int tone = 0;
            Color accent = Blue;
            switch (updates.State)
            {
                case UpdateState.Checking:
                    kicker = "ПРОВЕРКА ОБНОВЛЕНИЙ";
                    text = "Ожидаем ответ от GitHub Releases";
                    button = "Проверяем…";
                    explanation = "Установка начинается только по вашей команде";
                    break;
                case UpdateState.Current:
                    kicker = "СТАБИЛЬНЫЙ КАНАЛ";
                    text = "У вас последняя версия";
                    button = "Проверить снова";
                    explanation = "Более свежего стабильного выпуска пока нет";
                    tone = 1;
                    accent = NocturneTheme.Accent;
                    break;
                case UpdateState.Available:
                    kicker = "ДОСТУПНО ОБНОВЛЕНИЕ";
                    text = "Новая стабильная версия";
                    button = "Обновить до " + version;
                    explanation = "Подпись и SHA-256 будут проверены до перезапуска";
                    break;
                case UpdateState.Downloading:
                    kicker = "СКАЧИВАНИЕ";
                    text = "Загружаем версию " + version;
                    button = "Скачиваем… " + updates.Progress + "%";
                    explanation = "Оверлей продолжает работать";
                    break;
                case UpdateState.Verifying:
                    kicker = "ПРОВЕРКА ФАЙЛА";
                    text = "Сверяем SHA-256 по подписанному манифесту";
                    button = "Проверяем файл…";
                    explanation = "Проверяем файл перед установкой";
                    break;
                case UpdateState.Restarting:
                    kicker = "ПЕРЕЗАПУСК";
                    text = "Устанавливаем новую версию";
                    button = "Перезапускаем…";
                    explanation = "Предыдущий EXE будет сохранён для восстановления";
                    break;
                case UpdateState.Installed:
                    kicker = "ОБНОВЛЕНИЕ ЗАВЕРШЕНО";
                    text = "У вас последняя версия";
                    button = "Проверить снова";
                    explanation = "Обновление установлено, приложение перезапущено";
                    tone = 1;
                    accent = NocturneTheme.Accent;
                    break;
                case UpdateState.Missing:
                    kicker = "ВЫПУСК НЕДОСТУПЕН";
                    text = "Стабильный выпуск пока недоступен";
                    button = "Проверить снова";
                    explanation = "Повторите проверку позже";
                    tone = 2;
                    accent = Amber;
                    break;
                case UpdateState.NetworkError:
                    kicker = "НЕТ СОЕДИНЕНИЯ";
                    text = "Проверьте интернет и повторите попытку";
                    button = "Повторить проверку";
                    explanation = "Текущая версия остаётся установленной";
                    tone = 3;
                    accent = NocturneTheme.Danger;
                    break;
                case UpdateState.InvalidRelease:
                    kicker = "ПРОВЕРКА НЕ ПРОЙДЕНА";
                    text = "Подпись или контрольная сумма не совпала";
                    button = "Повторить проверку";
                    explanation = "Текущая версия остаётся установленной";
                    tone = 3;
                    accent = NocturneTheme.Danger;
                    break;
                case UpdateState.InstallError:
                    kicker = "ОШИБКА УСТАНОВКИ";
                    text = "Проверьте доступ к папке приложения";
                    button = "Повторить проверку";
                    explanation = "Текущая версия остаётся установленной";
                    tone = 3;
                    accent = NocturneTheme.Danger;
                    break;
                case UpdateState.Blocked:
                    kicker = "ОБНОВЛЕНИЕ ОТЛОЖЕНО";
                    text = updates.Blocker;
                    button = "Обновить до " + version;
                    explanation = "После этого снова нажмите кнопку обновления";
                    tone = 2;
                    accent = Amber;
                    break;
                case UpdateState.Restored:
                    kicker = "ОТКАТ ЗАВЕРШЕН";
                    text = "Предыдущая версия восстановлена";
                    button = "Проверить снова";
                    explanation = "Новая версия не подтвердила запуск";
                    tone = 2;
                    accent = Amber;
                    break;
                default:
                    kicker = "СТАБИЛЬНЫЙ КАНАЛ";
                    text = "Проверка по вашей команде";
                    button = "Проверить обновления";
                    explanation = "Установка начинается только по вашей команде";
                    break;
            }

            hero.Tone = tone;
            heroIcon.Tone = tone;
            heroIcon.Icon = tone == 1 ? NocturneIcon.Check : NocturneIcon.Replay;
            heroKicker.Text = kicker;
            heroKicker.ForeColor = accent;
            heroTitle.Text = text;
            heroVersion.Text = version;
            heroVersion.ForeColor = accent;
            sourceVersion.Text = AppChangelog.CurrentVersion;
            targetCaption.Text = offer ? "После обновления" : "Канал";
            targetVersion.Text = offer ? version : "Стабильный";
            targetVersion.ForeColor = accent;
            route.Visible = updates.State != UpdateState.Downloading;
            download.Visible = updates.State == UpdateState.Downloading;
            progressValue.Text = updates.Progress + "%";
            UpdateProgressFill();
            hero.AccessibleName = kicker + ". " + text + ". Версия " + version;

            bool showOfferNotes = offer && hasRelease && !String.IsNullOrWhiteSpace(updates.Release.Notes);
            var installed = AppChangelog.Releases[0];
            string summary = showOfferNotes ? updates.Release.Notes : installed.Summary;
            if (!showOfferNotes)
            {
                foreach (string item in installed.Features)
                    summary += Environment.NewLine + Environment.NewLine + "• " + item;
                foreach (string item in installed.Fixes)
                    summary += Environment.NewLine + Environment.NewLine + "• " + item;
            }
            notesMeta.Text = showOfferNotes ? version : AppChangelog.CurrentVersion;
            if (notes.Text != summary)
            {
                notes.Text = summary;
                notesViewport.AutoScrollPosition = Point.Empty;
            }
            action.Accent = offer || updates.State == UpdateState.Downloading ||
                updates.State == UpdateState.Verifying || updates.State == UpdateState.Restarting;
            action.Text = button;
            action.AccessibleName = button;
            NocturneHelp.Bind(action,() => HelpTopics.Get(action.Text) ??
                HelpTopics.Get(action.Text.StartsWith("Обновить до ") ? "Установить обновление" : "Обновления"));
            action.Enabled = !updates.Busy;
            assurance.Text = explanation;
            Arrange();
        }

        private void Arrange()
        {
            if (arranging || Width <= 0)
                return;
            arranging = true;
            Point previous = AutoScrollPosition;
            SuspendLayout();
            try
            {
                AutoScrollPosition = Point.Empty;
                int left = ScaleY(24), gap = ScaleY(12), top = ScaleY(87);
                int available = Math.Max(ScaleY(240), Width - 2 * left - SystemInformation.VerticalScrollBarWidth);
                bool wide = available >= ScaleY(660);
                int width = wide ? (available - gap) * 55 / 100 : available;
                channel.SetBounds(left + available - ScaleY(129), ScaleY(20), ScaleY(129), ScaleY(29));
                heading.SetBounds(left, ScaleY(17), Math.Max(1, channel.Left - left - gap), ScaleY(33));
                introduction.SetBounds(left, ScaleY(53), available, ScaleY(25));

                // Use the label's rendering flags for both the status and the release number.
                int inset = ScaleY(19);
                Size number = NocturneSettingsLabel.Measure(heroVersion.Text, heroVersion.Font, 4096, false);
                int versionWidth = Math.Min(width - 2 * inset, number.Width + ScaleY(4));
                int titleWidth = width - inset - versionWidth - heroTitle.Left - gap;
                bool stacked = titleWidth < ScaleY(185);
                if (stacked)
                {
                    titleWidth = Math.Max(1, width - inset - heroTitle.Left);
                    versionWidth = Math.Min(titleWidth,versionWidth);
                    number = NocturneSettingsLabel.Measure(heroVersion.Text,heroVersion.Font,versionWidth,true);
                }
                heroKicker.Width = heroTitle.Width = Math.Max(1, titleWidth);
                heroKicker.Height = Math.Max(ScaleY(21), WrappedHeight(heroKicker));
                heroTitle.Top = heroKicker.Bottom + ScaleY(1);
                heroTitle.Height = WrappedHeight(heroTitle) + ScaleY(2);
                heroVersion.SetBounds(stacked ? heroTitle.Left : width - inset - versionWidth,
                    stacked ? heroTitle.Bottom : ScaleY(17), versionWidth, number.Height + ScaleY(2));
                route.Top = download.Top = Math.Max(heroIcon.Bottom, Math.Max(heroTitle.Bottom, heroVersion.Bottom)) + gap;
                hero.SetBounds(left, top, width, route.Bottom + ScaleY(12));
                int insetWidth = Math.Max(1, width - ScaleY(38));
                route.Width = download.Width = routeDivider.Width = progress.Width = insetWidth;
                arrow.Left = (insetWidth - arrow.Width) / 2;
                int columnWidth = Math.Max(1, Math.Min(ScaleY(150), arrow.Left - ScaleY(6)));
                sourceCaption.Width = sourceVersion.Width = targetCaption.Width = targetVersion.Width = columnWidth;
                targetCaption.Left = insetWidth - targetCaption.Width;
                targetVersion.Left = insetWidth - targetVersion.Width;
                progressValue.Left = insetWidth - progressValue.Width;
                downloadCaption.Width = Math.Max(1, Math.Min(ScaleY(330), progressValue.Left - ScaleY(8)));

                action.SetBounds(left, hero.Bottom + gap, width, ScaleY(43));
                int assuranceHeight = NocturneSettingsLabel.Measure(assurance.Text, assurance.Font, width, true).Height + ScaleY(5);
                assurance.SetBounds(left, action.Bottom + ScaleY(8), width, assuranceHeight);

                int notesWidth = wide ? available - width - gap : available;
                int notesInner = notesWidth - 2 * gap;
                int notesTop = wide ? top : assurance.Bottom + gap;
                int metaWidth = Math.Min(ScaleY(95), notesInner / 3);
                notesTitle.SetBounds(gap, ScaleY(8), notesInner - metaWidth, ScaleY(26));
                notesMeta.SetBounds(gap + notesInner - metaWidth, notesTitle.Top, metaWidth, notesTitle.Height);
                int viewportTop = notesTitle.Bottom + ScaleY(5);
                int heightLimit = Math.Max(ScaleY(78), Height - notesTop - viewportTop - gap - ScaleY(16));
                int textWidth = notesInner;
                int textHeight = MeasureNotes(textWidth);
                if (textHeight > heightLimit)
                {
                    textWidth = Math.Max(1, textWidth - SystemInformation.VerticalScrollBarWidth);
                    textHeight = MeasureNotes(textWidth);
                }
                Point notesScroll = notesViewport.AutoScrollPosition;
                notesViewport.SetBounds(gap, viewportTop, notesInner, Math.Min(heightLimit, textHeight));
                notes.Size = new Size(textWidth, textHeight);
                notesViewport.AutoScrollMinSize = new Size(0, textHeight);
                notesViewport.AutoScrollPosition = new Point(0, -notesScroll.Y);
                notesCard.SetBounds(wide ? hero.Right + gap : left, notesTop, notesWidth, notesViewport.Bottom + gap);
                AutoScrollMinSize = new Size(0, Math.Max(assurance.Bottom, notesCard.Bottom) + ScaleY(16));
            }
            finally
            {
                ResumeLayout(true);
                AutoScrollPosition = new Point(0, -previous.Y);
                HideHorizontalScrollBar();
                arranging = false;
            }
        }

        private static int WrappedHeight(Label label)
        {
            return NocturneSettingsLabel.Measure(label.Text, label.Font, label.Width, true).Height;
        }

        private int MeasureNotes(int width)
        {
            int height = NocturneSettingsLabel.Measure(notes.Text, notes.Font, width, true).Height;
            return Math.Max(ScaleY(24), height + ScaleY(4));
        }

        private int ScaleY(int value) { return (int)Math.Round(value * DeviceDpi / 96f); }

        private void UpdateProgressFill()
        {
            progressFill.SetBounds(0, 0, progress.Width * updates.Progress / 100, progress.Height);
        }

        private static Label MakeLabel(string text, int x, int y, int width, int height, Font font, Color ink)
        {
            return new NocturneSettingsLabel { Text = text, Bounds = new Rectangle(x, y, width, height), Font = font,
                ForeColor = ink, BackColor = Color.Transparent, UseMnemonic = false, TextAlign = ContentAlignment.MiddleLeft,
                AutoSize = false, AutoEllipsis = false };
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
                updates.Changed -= Render;
            base.Dispose(disposing);
        }
    }

    internal sealed class NocturneUpdateHero : Panel
    {
        private int tone;
        internal int Tone
        {
            get { return tone; }
            set { tone = value; Invalidate(); }
        }

        internal NocturneUpdateHero()
        {
            BackColor = Color.FromArgb(23, 27, 33);
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                ControlStyles.OptimizedDoubleBuffer | ControlStyles.Opaque, true);
        }

        internal static Color ToneColor(int value)
        {
            return value == 1 ? NocturneTheme.Accent : value == 2 ? Color.FromArgb(255, 196, 122) :
                value == 3 ? NocturneTheme.Danger : Color.FromArgb(145, 201, 245);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            e.Graphics.Clear(BackColor);
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            Color left = tone == 1 ? Color.FromArgb(33, 50, 30) : tone == 2 ? Color.FromArgb(52, 43, 29) :
                tone == 3 ? Color.FromArgb(55, 35, 39) : Color.FromArgb(29, 45, 59);
            Color right = tone == 1 ? Color.FromArgb(28, 36, 32) : tone == 2 ? Color.FromArgb(39, 34, 28) :
                tone == 3 ? Color.FromArgb(41, 31, 35) : Color.FromArgb(28, 36, 46);
            Color border = tone == 1 ? Color.FromArgb(60, 87, 49) : tone == 2 ? Color.FromArgb(105, 82, 46) :
                tone == 3 ? Color.FromArgb(110, 60, 66) : Color.FromArgb(57, 80, 102);
            var bounds = new RectangleF(.5f, .5f, Width - 1f, Height - 1f);
            using (var brush = new LinearGradientBrush(ClientRectangle, left, right, 125f))
                NocturneTheme.FillRounded(e.Graphics, brush, bounds, 13);
            using (var pen = new Pen(border))
                NocturneTheme.DrawRounded(e.Graphics, pen, bounds, 13);
        }
    }

    internal sealed class NocturneUpdateHeroIcon : Control
    {
        private int tone;
        internal int Tone
        {
            get { return tone; }
            set { tone = value; Invalidate(); }
        }
        internal NocturneIcon Icon { get; set; }

        internal NocturneUpdateHeroIcon()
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
            Color accent = NocturneUpdateHero.ToneColor(tone);
            var bounds = new RectangleF(.5f, .5f, Width - 1f, Height - 1f);
            using (var brush = new SolidBrush(Color.FromArgb(18, accent)))
                NocturneTheme.FillRounded(e.Graphics, brush, bounds, 12);
            using (var pen = new Pen(Color.FromArgb(65, accent)))
                NocturneTheme.DrawRounded(e.Graphics, pen, bounds, 12);
            NocturneIcons.Draw(e.Graphics, Icon, new RectangleF(10, 10, Width - 20, Height - 20), accent);
        }
    }
}
