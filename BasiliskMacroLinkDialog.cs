using System;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace BarracudaOverlay
{
    internal sealed class BasiliskMacroLinkDialog : Form
    {
        internal sealed class Choice
        {
            internal readonly int Key,Id,Playback;
            internal readonly byte Layer;

            internal Choice(int key,byte layer,int id,int playback)
            {
                Key=key;
                Layer=layer;
                Id=id;
                Playback=id==0 ? 1 : playback;
            }
        }

        private readonly MouseUi ui;
        private readonly MouseSelect button,layer,action,mode;
        private readonly NumericUpDown count;
        private readonly Label countCaption,hint;
        private readonly MouseButton apply;
        private readonly TextBox details;
        private readonly BasiliskMemory memory;
        private readonly int[] ids;
        private readonly Func<BasiliskMemory,int,byte,int,int,string> preview;
        private readonly Func<string,bool> confirm;
        internal Choice Selection { get; private set; }

        internal BasiliskMacroLinkDialog(float scale,BasiliskMemory memory,int[] macros,
            Func<BasiliskMemory,int,byte,int,int,string> preview,Func<string,bool> confirm=null)
        {
            this.memory=memory;
            this.preview=preview;
            this.confirm=confirm ?? Confirm;
            ids=macros.Concat(new[]{0}).ToArray();
            ui=new MouseUi(scale);
            AutoScaleMode=AutoScaleMode.None;
            StartPosition=FormStartPosition.CenterParent;
            FormBorderStyle=FormBorderStyle.None;
            ShowInTaskbar=false;
            BackColor=MouseUi.Page;
            Text=AccessibleName="Привязка аппаратного макроса";
            ClientSize=new Size(ui.S(590),ui.S(410));
            using (var path=NocturneTheme.Rounded(ClientRectangle,ui.S(16))) Region=new Region(path);
            NocturneHelp.Install(this);
            ui.Label(this,Text,20,12,370,32,20,true);
            ui.Label(this,"Активный слот "+memory.Active,400,14,170,28,14,true,MouseUi.Green,true);
            ui.Label(this,"Боковая кнопка",20,45,270,20,13,false,MouseUi.Muted);
            ui.Label(this,"Слой",304,45,266,20,13,false,MouseUi.Muted);
            button=ui.Select(this,"Боковая кнопка",new[]{"№8 · "+BasiliskProfile.Buttons[7],
                "№9 · "+BasiliskProfile.Buttons[8]},0,20,67,270,i=>UpdatePreview());
            layer=ui.Select(this,"Слой",new[]{"Обычный","Hypershift"},0,304,67,266,i=>UpdatePreview());
            ui.Label(this,"Новое действие",20,108,550,20,13,false,MouseUi.Muted);
            action=ui.Select(this,"Новое действие",ids.Select(id=>id==0 ? "Вернуть заводское действие" :
                memory.MacroLabel(id)).ToArray(),0,20,130,550,i=>{
                    if (mode.SelectedIndex==0) UpdatePreview();
                    else mode.SelectedIndex=0;
                });
            ui.Label(this,"Запуск",20,175,70,36,13,false,MouseUi.Muted);
            mode=ui.Select(this,"Режим запуска",new[]{"Один раз","Заданное число раз","Пока кнопка нажата",
                "До повторного нажатия"},0,94,175,262,i=>UpdatePreview());
            NocturneHelp.Bind(mode,()=>new HelpTopic("Режим запуска","Повторять от 2 до 100 раз или непрерывно.",
                "Для уже назначенного макроса из " + AppBrand.Name + " можно изменить режим."));
            countCaption=ui.Label(this,"Запусков",372,175,90,36,13,false,MouseUi.Muted);
            count=ui.Put(this,new MouseStepper { Minimum=2,Maximum=BasiliskCharge.MacroRepeatLimit,Value=2,AccessibleName="Число запусков",
                Font=ui.Face(16),BackColor=MouseUi.Inset,ForeColor=MouseUi.Ink },468,180,102,28);
            count.ValueChanged+=delegate { UpdatePreview(); };
            details=ui.Put(this,new TextBox { ReadOnly=true,Multiline=true,ScrollBars=ScrollBars.Vertical,
                BackColor=MouseUi.Inset,ForeColor=MouseUi.Ink,Font=ui.Face(),BorderStyle=BorderStyle.FixedSingle,
                AccessibleName="Изменение назначения" },20,219,550,80);
            hint=ui.Label(this,"",20,301,550,22,13,false,MouseUi.Muted);
            ui.Label(this,"Последняя привязка защищена, кроме своих и отсутствующих макросов.",
                20,323,550,22,13,false,MouseUi.Muted);
            CancelButton=ui.Button(this,"Назад",20,354,130,36,()=>DialogResult=DialogResult.Cancel,MouseStyle.Secondary);
            apply=ui.Button(this,"Записать в мышь…",370,354,200,36,Save,MouseStyle.Primary);
            UpdatePreview();
        }

        private Choice Current
        {
            get
            {
                int playback=mode.SelectedIndex==1 ? (int)count.Value :
                    mode.SelectedIndex==2 ? BasiliskCharge.MacroHeld :
                    mode.SelectedIndex==3 ? BasiliskCharge.MacroToggle : 1;
                return new Choice(button.SelectedIndex+7,(byte)layer.SelectedIndex,ids[action.SelectedIndex],playback);
            }
        }

        private static string Warning(int playback)
        {
            if (playback==BasiliskCharge.MacroHeld)
                return "Непрерывный повтор, пока кнопка нажата. Для остановки отпустите её.";
            if (playback==BasiliskCharge.MacroToggle)
                return "Непрерывный повтор. Для остановки снова нажмите ту же кнопку в том же слое.";
            return null;
        }

        private void UpdatePreview()
        {
            apply.Enabled=false;
            mode.Enabled=action.SelectedIndex>=0 && ids[action.SelectedIndex]!=0;
            countCaption.Visible=count.Visible=count.Enabled=mode.Enabled && mode.SelectedIndex==1;
            if (button.SelectedIndex<0 || layer.SelectedIndex<0 || action.SelectedIndex<0 || mode.SelectedIndex<0)
            {
                details.Clear();
                return;
            }
            var item=Current;
            string warning=Warning(item.Playback);
            hint.ForeColor=warning==null ? MouseUi.Muted : MouseUi.Ink;
            hint.Text=warning ?? (item.Id==0 ? "Вернётся заводское действие выбранной кнопки." :
                "Можно заменить заводское действие или изменить режим своего макроса.");
            try
            {
                details.Text=preview(memory,item.Key,item.Layer,item.Id,item.Playback);
                apply.Enabled=!String.IsNullOrWhiteSpace(details.Text);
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
            if (!apply.Enabled) return;
            var item=Current;
            string warning=Warning(item.Playback);
            if (!confirm(details.Text+(warning==null ? "" : "\r\n\r\n"+warning)+
                "\r\n\r\nИзменится только назначение кнопки в выбранном слое. "+
                "Макросы и профиль на ПК останутся прежними.\r\n\r\n"+
                "После записи удаление проверенной копии может стать недоступным до возврата исходного назначения."+
                "\r\n\r\nЗаписать изменение в мышь?")) return;
            Selection=item;
            DialogResult=DialogResult.OK;
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing && !IsDisposed) ui.Dispose();
            base.Dispose(disposing);
        }
    }
}
