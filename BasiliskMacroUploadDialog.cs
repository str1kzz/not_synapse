using System;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace BarracudaOverlay
{
    internal sealed class BasiliskMacroUploadDialog : Form
    {
        internal sealed class Choice
        {
            internal readonly int Index,RemoveId;
            internal Choice(int index,int removeId) { Index=index; RemoveId=removeId; }
        }

        private readonly MouseUi ui;
        private readonly MouseButton upload,remove,apply;
        private readonly MouseSelect list;
        private readonly Label caption,limits,tip;
        private readonly TextBox details;
        private readonly BasiliskMemory memory;
        private readonly BasiliskProfiles draft;
        private readonly int[] ownIds;
        private readonly Func<BasiliskMemory,BasiliskProfiles,int,int,string> preview;
        private readonly Func<string,bool> confirm;
        private bool deleting;
        private Choice current;
        internal Choice Selection { get; private set; }

        internal BasiliskMacroUploadDialog(float scale,BasiliskMemory memory,BasiliskProfiles draft,int[] ownIds,
            Func<BasiliskMemory,BasiliskProfiles,int,int,string> preview,Func<string,bool> confirm=null)
        {
            this.memory=memory;
            this.draft=draft;
            this.ownIds=ownIds;
            this.preview=preview;
            this.confirm=confirm ?? Confirm;
            ui=new MouseUi(scale);
            AutoScaleMode=AutoScaleMode.None;
            StartPosition=FormStartPosition.CenterParent;
            FormBorderStyle=FormBorderStyle.None;
            ShowInTaskbar=false;
            BackColor=MouseUi.Page;
            Text=AccessibleName="Библиотека аппаратных макросов";
            ClientSize=new Size(ui.S(624),ui.S(416));
            using (var path=NocturneTheme.Rounded(ClientRectangle,ui.S(16))) Region=new Region(path);
            NocturneHelp.Install(this);
            ui.Label(this,Text,20,12,584,32,20,true);
            upload=ui.Button(this,"Загрузить с ПК",20,53,286,36,()=>SetMode(false),MouseStyle.Assignment);
            remove=ui.Button(this,"Удалить из мыши",318,53,286,36,()=>SetMode(true),MouseStyle.Assignment);
            caption=ui.Label(this,"",20,100,584,22,13,false,MouseUi.Muted);
            list=ui.Select(this,"Макрос",new string[0],-1,20,127,584,UpdatePreview);
            details=ui.Put(this,new TextBox { ReadOnly=true,Multiline=true,ScrollBars=ScrollBars.Vertical,
                BackColor=MouseUi.Inset,ForeColor=MouseUi.Ink,Font=ui.Face(),BorderStyle=BorderStyle.FixedSingle,
                AccessibleName="Предпросмотр операции" },20,177,584,118);
            limits=ui.Label(this,"",20,304,584,22,13,false,MouseUi.Muted);
            tip=ui.Label(this,"",20,326,584,22,13,false,MouseUi.Muted);
            CancelButton=ui.Button(this,"Назад",20,360,130,36,()=>DialogResult=DialogResult.Cancel,MouseStyle.Secondary);
            apply=ui.Button(this,"",394,360,210,36,Save,MouseStyle.Primary);
            SetMode(false);
        }

        private void SetMode(bool deleting)
        {
            this.deleting=deleting;
            upload.SetSelected(!deleting);
            remove.SetSelected(deleting);
            caption.Text=deleting ? "Собственные макросы в памяти мыши" : "Макрос из текущей библиотеки на ПК";
            limits.Text=deleting ? "Удалять можно только макросы, загруженные через " + AppBrand.Name + "." :
                "Клавиши, сочетания, удержания, паузы, клики, вертикальная прокрутка и CALL.";
            tip.Text=deleting ? "Сначала снимите все привязки макроса в обоих слоях всех слотов." :
                "До 2048 байт. Имя до 32 символов и 99 байт UTF-8. Без TEXT и запуска программ.";
            apply.Text=apply.AccessibleName=deleting ? "Удалить макрос…" : "Загрузить в мышь…";
            list.SelectedIndex=-1;
            list.Items.Clear();
            if (deleting) list.Items.AddRange(ownIds.Select(memory.MacroLabel));
            else if (draft!=null && draft.MacroLibrary!=null)
                list.Items.AddRange(draft.MacroLibrary.Select(m=>m.Name));
            list.Enabled=list.Items.Count!=0;
            if (!list.Enabled) list.Items.Add("Нет доступных макросов");
            list.SelectedIndex=0;
        }

        private void UpdatePreview(int index)
        {
            current=null;
            apply.Enabled=false;
            if (index<0) { details.Clear(); return; }
            if (!list.Enabled)
            {
                details.Text=deleting ? "В памяти мыши нет доступных для удаления макросов." :
                    draft==null ? "Черновик недоступен. Проверьте профиль на ПК." :
                    "Создайте макрос в библиотеке на ПК и снова откройте это окно.";
                return;
            }
            var item=deleting ? new Choice(-1,ownIds[index]) : new Choice(index,0);
            try
            {
                details.Text=preview(memory,draft,item.Index,item.RemoveId);
                if (String.IsNullOrWhiteSpace(details.Text)) return;
                current=item;
                apply.Enabled=true;
            }
            catch (IOException ex) { details.Text=ex.Message; }
        }

        private bool Confirm(string message)
        {
            return MessageBox.Show(this,message,Text,MessageBoxButtons.YesNo,
                MessageBoxIcon.Question,MessageBoxDefaultButton.Button2)==DialogResult.Yes;
        }

        private void Save()
        {
            if (!apply.Enabled || current==null) return;
            string question=deleting
                ? "Удалить этот макрос из памяти мыши? Библиотека на ПК останется без изменений."
                : "Загрузить макрос в память мыши без назначения на кнопку и без запуска?\r\n"+
                    "Привязать его можно отдельно через «Назначить…».";
            if (!confirm(details.Text+"\r\n\r\n"+question)) return;
            Selection=current;
            DialogResult=DialogResult.OK;
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing && !IsDisposed) ui.Dispose();
            base.Dispose(disposing);
        }
    }
}
