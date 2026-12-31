using System;
using System.Drawing;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace BarracudaOverlay
{
    internal sealed class BasiliskSlotBackupDialog : Form
    {
        private readonly MouseUi ui;
        private readonly CancellationTokenSource stop=new CancellationTokenSource();
        private readonly TextBox details;
        private readonly MouseButton save,compare;
        private BasiliskSlotBackup backup;

        internal static void Open(Form owner,float scale)
        {
            using (var dialog=new BasiliskSlotBackupDialog(scale)) dialog.ShowDialog(owner);
        }

        internal BasiliskSlotBackupDialog(float scale,BasiliskSlotBackup source=null)
        {
            ui=new MouseUi(scale);
            AutoScaleMode=AutoScaleMode.None;
            StartPosition=FormStartPosition.CenterParent;
            FormBorderStyle=FormBorderStyle.None;
            BackColor=MouseUi.Page;
            ShowInTaskbar=false;
            Text=AccessibleName=source==null ? "Копия слотов Basilisk" : "Профили из копии";
            ClientSize=new Size(ui.S(548),ui.S(484));
            using (var path=NocturneTheme.Rounded(ClientRectangle,ui.S(16))) Region=new Region(path);
            ui.Label(this,Text,20,12,510,34,19,true);
            ui.Note(this,source==null ?
                "Дважды читаем настройки всех назначенных слотов и оба слоя кнопок активного слота. Hypershift сохраняется для сверки. Содержимое макросов не читается." :
                "На ПК добавятся профили обычного слоя. Нераспознанные кнопки и цвета получат стандартные значения. Hypershift, питание, частота и память мыши не изменятся.",20,53,508);
            details=ui.Put(this,new TextBox { ReadOnly=true,Multiline=true,ScrollBars=ScrollBars.Vertical,
                Font=ui.Face(),BackColor=MouseUi.Inset,ForeColor=MouseUi.Ink,BorderStyle=BorderStyle.FixedSingle,
                AccessibleName="Сведения о слотах" },20,133,508,226);
            if (source==null)
            {
                ui.Note(this,"Для переноса распознанных значений на ПК откройте «Профили» → «Импорт…» и выберите файл .bslots.",20,368,508);
                save=ui.Button(this,"Сохранить копию…",346,426,182,38,SaveBackup,MouseStyle.Primary);
                compare=ui.Button(this,"Сверить с файлом…",154,426,182,38,Compare,MouseStyle.Secondary);
                save.Enabled=compare.Enabled=false;
                details.Text="Читаем слоты и сверяем оба слоя кнопок…";
                Shown+=delegate { ReadAll(); };
            }
            else
            {
                details.Text=source.Summary();
                ui.Note(this,"Проверьте назначения и цвета перед записью в мышь. Для сохранения на ПК подтвердите черновик.",20,368,508);
                ui.Button(this,"Добавить в черновик",310,426,218,38,()=>DialogResult=DialogResult.OK,MouseStyle.Primary);
            }
            ui.Button(this,source==null ? "Закрыть" : "Отмена",20,426,124,38,Close,MouseStyle.Secondary);
        }

        private async void ReadAll()
        {
            var token=stop.Token;
            try
            {
                var result=await Task.Run(()=>BasiliskCharge.BackupSlots(token),token);
                if (token.IsCancellationRequested) return;
                backup=result;
                details.Text=backup.Summary();
                save.Enabled=compare.Enabled=true;
            }
            catch (Exception ex) { if (!token.IsCancellationRequested) details.Text=ex.Message; }
        }

        private void SaveBackup()
        {
            using (var file=new SaveFileDialog { Filter=BasiliskSlotBackup.Filter, DefaultExt="bslots",
                RestoreDirectory=true, FileName="Basilisk-"+DateTime.Now.ToString("yyyyMMdd-HHmmss")+".bslots" })
            {
                if (file.ShowDialog(this)!=DialogResult.OK) return;
                try
                {
                    if (File.Exists(file.FileName)) throw new IOException("Выберите новое имя. Копии сохраняются отдельно.");
                    backup.Save(file.FileName);
                    details.Text="Копия сохранена.\r\n\r\n"+backup.Summary();
                }
                catch (Exception ex) { details.Text=ex.Message; }
            }
        }

        private void Compare()
        {
            using (var file=new OpenFileDialog { Filter=BasiliskSlotBackup.Filter,RestoreDirectory=true })
            {
                if (file.ShowDialog(this)!=DialogResult.OK) return;
                try { details.Text=BasiliskSlotBackup.Load(file.FileName).Compare(backup); }
                catch (Exception ex) { details.Text=ex.Message; }
            }
        }

        protected override bool ProcessCmdKey(ref Message msg,Keys key)
        {
            if (key!=Keys.Escape) return base.ProcessCmdKey(ref msg,key);
            Close(); return true;
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing && !IsDisposed) { stop.Cancel(); stop.Dispose(); ui.Dispose(); }
            base.Dispose(disposing);
        }
    }
}
