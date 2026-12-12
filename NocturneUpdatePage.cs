using System;
using System.Drawing;
using System.Windows.Forms;

namespace BarracudaOverlay
{
    internal sealed class NocturneUpdatePage : Panel
    {
        private static readonly Color Blue = Color.FromArgb(141, 196, 244);
        private static readonly Color Amber = Color.FromArgb(255, 196, 122);
        private static readonly Font Heading = new Font("Segoe UI", 20, FontStyle.Regular, GraphicsUnit.Pixel);
        private static readonly Font Body = new Font("Segoe UI", 14, FontStyle.Regular, GraphicsUnit.Pixel);
        private static readonly Font Strong = new Font("Segoe UI", 15, FontStyle.Bold, GraphicsUnit.Pixel);
        private readonly AppUpdates updates;
        private readonly Label title = MakeLabel("", 17, 12, 434, 24, Strong, NocturneTheme.Ink);
        private readonly Label description = MakeLabel("", 17, 39, 434, 42, Body, NocturneTheme.Muted);
        private readonly Panel progress = new Panel { Bounds = new Rectangle(17, 88, 434, 6), BackColor = Color.FromArgb(52, 60, 70) };
        private readonly Panel progressFill = new Panel { Height = 6, BackColor = Blue };
        private readonly NocturneSettingsCard status = new NocturneSettingsCard { Bounds = new Rectangle(25, 174, 470, 104), Radius = 9 };
        private readonly NocturneSettingsCard details = new NocturneSettingsCard { Bounds = new Rectangle(25, 291, 470, 115), Radius = 9 };
        private readonly TextBox notes = new TextBox {
            Bounds = new Rectangle(17, 40, 434, 61), BorderStyle = BorderStyle.None, Multiline = true,
            ReadOnly = true, BackColor = Color.FromArgb(28, 33, 39),
            ForeColor = NocturneTheme.Muted, Font = Body, AccessibleName = "Что изменилось"
        };
        private readonly NocturneDialogButton action = new NocturneDialogButton { Font = Body, SoftAccent = true };
        private bool hasNotes;

        internal NocturneUpdatePage(AppUpdates updates)
        {
            this.updates = updates;
            BackColor = Color.FromArgb(23, 27, 33);
            Controls.Add(MakeLabel("Обновления", 25, 21, 470, 29, Heading, NocturneTheme.Ink));
            Controls.Add(MakeLabel("Проверка выполняется в фоне. Установка начинается по вашей команде.",
                25, 56, 470, 45, Body, NocturneTheme.Muted));
            var version = new NocturneSettingsCard { Bounds = new Rectangle(25, 112, 470, 49), Radius = 9 };
            version.Controls.Add(MakeLabel("Установленная версия", 17, 7, 300, 35, Body, NocturneTheme.Ink));
            var number = MakeLabel(AppChangelog.CurrentVersion, 352, 7, 100, 35, Body, NocturneTheme.Muted);
            number.TextAlign = ContentAlignment.MiddleRight;
            version.Controls.Add(number);
            Controls.Add(version);

            progress.Controls.Add(progressFill);
            status.Controls.Add(title);
            status.Controls.Add(description);
            status.Controls.Add(progress);
            Controls.Add(status);
            details.Controls.Add(MakeLabel("Что изменилось", 17, 10, 434, 24, Body, NocturneTheme.Ink));
            details.Controls.Add(notes);
            Controls.Add(details);
            action.Click += async delegate
            {
                if (updates.State == UpdateState.Available || updates.State == UpdateState.Blocked)
                    await updates.InstallAsync();
                else
                    await updates.CheckAsync();
            };
            Controls.Add(action);
            Layout += delegate { LayoutAction(); };
            progress.SizeChanged += delegate { UpdateProgressFill(); };
            notes.SizeChanged += delegate { UpdateNotesScroll(); };
            updates.Changed += Render;
            Render();
        }

        private void Render()
        {
            string text;
            string explanation;
            string button = "Проверить обновления";
            Color color = NocturneTheme.Ink;
            bool offer = false;
            switch (updates.State)
            {
                case UpdateState.Checking:
                    text = "Проверяем обновления…";
                    explanation = "Ожидаем ответ от GitHub Releases.";
                    color = Blue;
                    break;
                case UpdateState.Current:
                    text = "У вас последняя версия";
                    explanation = "Более свежего стабильного выпуска пока нет.";
                    button = "Проверить снова";
                    color = NocturneTheme.Accent;
                    break;
                case UpdateState.Available:
                    text = "Доступна версия " + updates.Release.Version;
                    explanation = "Приложение скачает выпуск, проверит его и перезапустится.";
                    offer = true;
                    color = Blue;
                    break;
                case UpdateState.Downloading:
                    text = "Скачиваем версию " + updates.Release.Version;
                    explanation = "Загружено " + updates.Progress + "%. Оверлей продолжает работу.";
                    color = Blue;
                    break;
                case UpdateState.Verifying:
                    text = "Проверяем скачанный файл…";
                    explanation = "Сверяем SHA-256 по подписанному манифесту.";
                    color = Blue;
                    break;
                case UpdateState.Restarting:
                    text = "Перезапускаем приложение…";
                    explanation = "Завершаем чтение устройств и устанавливаем новую версию.";
                    color = Blue;
                    break;
                case UpdateState.Installed:
                    text = "Версия " + AppChangelog.CurrentVersion + " установлена";
                    explanation = "Обновление завершено.";
                    button = "Проверить снова";
                    color = NocturneTheme.Accent;
                    break;
                case UpdateState.Missing:
                    text = "Выпуск пока недоступен";
                    explanation = "В GitHub Releases пока нет опубликованного выпуска для обновления.";
                    button = "Проверить снова";
                    color = Amber;
                    break;
                case UpdateState.NetworkError:
                    text = "Не удалось подключиться к GitHub";
                    explanation = "Проверьте интернет и повторите попытку.";
                    button = "Повторить проверку";
                    color = NocturneTheme.Danger;
                    break;
                case UpdateState.InvalidRelease:
                    text = "Проверка выпуска не пройдена";
                    explanation = "Подпись или контрольная сумма не совпала. Установлена версия " + AppChangelog.CurrentVersion + ".";
                    button = "Повторить проверку";
                    color = NocturneTheme.Danger;
                    break;
                case UpdateState.InstallError:
                    text = "Не удалось установить обновление";
                    explanation = "Проверьте доступ к папке приложения и повторите попытку.";
                    button = "Повторить проверку";
                    color = NocturneTheme.Danger;
                    break;
                case UpdateState.Blocked:
                    text = "Обновление отложено";
                    explanation = updates.Blocker;
                    offer = true;
                    color = Amber;
                    break;
                case UpdateState.Restored:
                    text = "Восстановлена версия " + AppChangelog.CurrentVersion;
                    explanation = "Новая версия не подтвердила запуск. Восстановлена предыдущая копия.";
                    button = "Проверить снова";
                    color = Amber;
                    break;
                default:
                    text = "Проверить обновления";
                    explanation = "Приложение проверяет наличие новых версий в GitHub Releases.";
                    break;
            }
            title.Text = text;
            title.ForeColor = color;
            description.Text = explanation;
            progress.Visible = updates.State == UpdateState.Downloading;
            UpdateProgressFill();
            string summary = offer ? updates.Release.Notes : "";
            hasNotes = !String.IsNullOrWhiteSpace(summary);
            details.Visible = hasNotes;
            if (notes.Text != summary)
            {
                notes.Text = summary;
                UpdateNotesScroll();
            }
            action.Accent = offer;
            action.Text = offer ? "Обновить и перезапустить" : button;
            action.AccessibleName = action.Text;
            LayoutAction();
            action.Visible = !updates.Busy;
            action.Invalidate();
        }

        private void LayoutAction()
        {
            // Use the scaled card geometry when changing state after WinForms autoscaling.
            double scaleX = status.Width / 470.0;
            double scaleY = status.Height / 104.0;
            Control above = hasNotes ? details : status;
            int gap = hasNotes ? 29 : 19;
            int width = action.Accent ? 218 : 185;
            action.SetBounds(above.Left, above.Bottom + (int)Math.Round(gap * scaleY),
                (int)Math.Round(width * scaleX), (int)Math.Round(36 * scaleY));
        }

        private void UpdateProgressFill()
        {
            progressFill.SetBounds(0, 0, progress.Width * updates.Progress / 100, progress.Height);
        }

        private void UpdateNotesScroll()
        {
            var available = new Size(Math.Max(1, notes.Width - 4), Int32.MaxValue);
            var measured = TextRenderer.MeasureText(notes.Text, notes.Font, available,
                TextFormatFlags.WordBreak | TextFormatFlags.TextBoxControl | TextFormatFlags.NoPrefix);
            notes.ScrollBars = measured.Height > notes.ClientSize.Height ? ScrollBars.Vertical : ScrollBars.None;
        }

        private static Label MakeLabel(string text, int x, int y, int width, int height, Font font, Color ink)
        {
            return new NocturneSettingsLabel { Text = text, Bounds = new Rectangle(x, y, width, height), Font = font,
                ForeColor = ink, BackColor = Color.Transparent, UseMnemonic = false, TextAlign = ContentAlignment.MiddleLeft };
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
                updates.Changed -= Render;
            base.Dispose(disposing);
        }
    }
}
