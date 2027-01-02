using System;
using System.Drawing;
using System.Runtime.Serialization;
using System.Windows.Forms;

namespace BarracudaOverlay
{
    internal sealed partial class BasiliskProfiles
    {
        [DataMember(EmitDefaultValue=false)] internal bool LightsOnDisplayOff;
        [DataMember(EmitDefaultValue=false)] internal int LightsIdleMinutes;
        [DataMember(EmitDefaultValue=false)] internal bool PauseLightRules;
        internal bool AutoLighting { get { return LightsOnDisplayOff || LightsIdleMinutes>0; } }
    }

    internal sealed class BasiliskLightOptions : Form
    {
        private readonly MouseUi ui;
        private readonly CheckBox screen,idle;
        private readonly NumericUpDown minutes;
        private readonly BasiliskProfiles draft;

        internal BasiliskLightOptions(BasiliskProfiles data,float scale)
        {
            draft=data;
            ui=new MouseUi(scale);
            AutoScaleMode=AutoScaleMode.None;
            StartPosition=FormStartPosition.CenterParent;
            FormBorderStyle=FormBorderStyle.None;
            BackColor=MouseUi.Page;
            ShowInTaskbar=false;
            Text=AccessibleName="Автовыключение подсветки";
            ClientSize=new Size(ui.S(476),ui.S(364));
            using (var path=NocturneTheme.Rounded(ClientRectangle,ui.S(16))) Region=new Region(path);
            ui.Label(this,Text,20,12,430,34,19,true);
            ui.Note(this,data.UsesChroma ? "Для всех профилей Basilisk. Во время живых эффектов оверлей гасит свет без записи в слот." :
                "Для всех профилей Basilisk, пока запущен " + AppBrand.Name + ". Нужен комплектный приёмник и закрытый Synapse.",20,53,436);
            screen=Option("Когда Windows выключает экран",103,data.LightsOnDisplayOff);
            idle=Option("После простоя компьютера",145,data.LightsIdleMinutes!=0);
            minutes=ui.Put(this,new MouseStepper {
                Minimum=1,Maximum=15,Value=Math.Max(data.LightsIdleMinutes,1),
                AccessibleName="Минуты простоя",Enabled=idle.Checked,
                Font=ui.Face(15),ForeColor=MouseUi.Ink,BackColor=MouseUi.Inset
            },334,149,72,30);
            ui.Label(this,"мин",414,145,42,30);
            idle.CheckedChanged+=delegate { minutes.Enabled=idle.Checked; };
            var note=ui.Put(this,new MousePanel(ui.S(8),MouseUi.Card,MouseUi.Line),20,190,436,98);
            ui.Note(note,data.UsesChroma ? "При пробуждении эффект продолжится. Если отключить эффект и оставить эти правила, программа будет менять яркость в памяти мыши через приёмник." :
                "После пробуждения программа вернёт яркость в памяти мыши. Если связь прервётся, включите подсветку переключателем и сохраните изменения. Эффект не меняется.",12,8,412);
            ui.Button(this,"Отмена",170,306,124,38,Close,MouseStyle.Secondary);
            ui.Button(this,"В черновик",304,306,152,38,AcceptDraft,MouseStyle.Primary);
        }

        private CheckBox Option(string text,int y,bool enabled)
        {
            return ui.Put(this,new CheckBox { Text=text,AccessibleName=text,Checked=enabled,Font=ui.Face(),
                BackColor=MouseUi.Page,ForeColor=MouseUi.Ink },20,y,308,32);
        }

        private void AcceptDraft()
        {
            draft.PauseLightRules=false;
            draft.LightsIdleMinutes=idle.Checked ? (int)minutes.Value : 0;
            draft.LightsOnDisplayOff=screen.Checked;
            DialogResult=DialogResult.OK;
        }

        protected override bool ProcessCmdKey(ref Message message,Keys keys)
        {
            if (keys!=Keys.Escape) return base.ProcessCmdKey(ref message,keys);
            Close(); return true;
        }

        protected override void Dispose(bool disposing)
        {
            base.Dispose(disposing);
            if (disposing) ui.Dispose();
        }
    }
}
