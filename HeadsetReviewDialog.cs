using System;
using System.Diagnostics;
using System.Drawing;
using System.Linq;
using System.IO;
using System.Windows.Forms;

namespace BarracudaOverlay
{
    internal sealed class HeadsetReviewDialog : Form
    {
        private readonly HeadsetReviewContent content;
        internal HeadsetGroups Selected {get {return content.Selected;}}
        internal HeadsetReviewDialog(HeadsetTransfer plan)
        {
            content=new HeadsetReviewContent(plan,660,1f,g=>DialogResult=DialogResult.OK,Close);
            Mount();
        }

        internal HeadsetReviewDialog(HeadsetSnapshot data,HeadsetSdk sdk,HeadsetTransfer undo,string firmware=null)
        {
            content=new HeadsetReviewContent(data,sdk,undo,firmware,660,1f,()=>DialogResult=DialogResult.OK,Close);
            Mount();
        }

        private void Mount()
        {
            FormBorderStyle=FormBorderStyle.None;
            AutoScaleMode=AutoScaleMode.None;
            ClientSize=content.Size;
            Controls.Add(content);
        }
    }

    internal sealed class HeadsetReviewContent : Panel
    {
        private readonly MouseUi ui;
        private readonly Timer timer=new Timer {Interval=500};
        private readonly int w;
        internal HeadsetGroups Selected {get; private set;}

        private HeadsetReviewContent(string title,int width,float scale)
        {
            ui=new MouseUi(scale);
            BackColor=MouseUi.Page;
            Text=AccessibleName=title;
            w=width-32;
            ui.Label(this,title,16,14,w,36,title=="Сервис"?26:21,true);
        }

        private void Note(Control parent,string text,int x,int y,int width,int h,Color? color=null)
        {
            ui.Put(parent,new Label {Text=text,UseMnemonic=false,BackColor=Color.Transparent,ForeColor=color??MouseUi.Muted,
                Font=ui.Face(13),TextAlign=ContentAlignment.MiddleLeft,AutoEllipsis=true},x,y,width,h);
        }

        private NocturneSettingsCheckBox Check(Control parent,string label,int y,int width)
        {
            return ui.Put(parent,new NocturneSettingsCheckBox {Text=label,AccessibleName=label,Font=ui.Face(14,true)},12,y,width,30);
        }

        private MousePanel Card(int y,int height)
        {
            return ui.Put(this,new MousePanel(ui.S(11),MouseUi.Card,MouseUi.Line),16,y,w,height);
        }

        private static string Light(LightingSettings value)
        {
            if(value==null) return "Нет локальных настроек";
            return (value.Enabled?value.Brightness+"%":"Выкл. · "+value.Brightness+"%")+" · "+
                (value.Profile<0?LightingPatterns.Names[(int)value.Quick.Effect]+
                (value.Quick.Effect==LightingEffect.Wheel?(value.Quick.Reverse?" ↺":" ↻"):""):"Профиль "+(value.Profile+1))+
                (value.ScreenOff?" · экран":"")+(value.IdleMinutes>0?" · "+value.IdleMinutes+" мин":"");
        }

        internal HeadsetReviewContent(HeadsetTransfer plan,int width,float scale,Action<HeadsetGroups> commit,
            Action cancel,HeadsetGroups selected=0) : this("Сверка перед применением",width,scale)
        {
            Note(this,"Отметьте изменения. Вернуть последний перенос можно в разделе «Сервис».",16,47,w,44);
            bool compact=w<600;
            int y=101;
            var apply=ui.Button(this,"Применить выбранное",width-219,0,203,38,()=>commit(Selected),MouseStyle.Primary);
            apply.Enabled=false;
            foreach(var group in HeadsetTransfer.Order)
            {
                var card=Card(y,74);
                var check=Check(card,HeadsetTransfer.Name(group),8,compact?181:206);
                check.Enabled=(plan.Available&group)!=0;
                check.CheckedChanged+=delegate {
                    if(check.Checked) Selected|=group;
                    else Selected&=~group;
                    apply.Enabled=Selected!=0;
                };
                bool light=group==HeadsetGroups.Light;
                var before=light?Light(plan.Saved):HeadsetTransfer.Describe(group,plan.Before);
                var after=light?Light(HeadsetStudio.FromSnapshot(plan.Target,plan.Saved)):HeadsetTransfer.Describe(group,plan.Target);
                string reason=check.Enabled?"Можно выбрать":(plan.Requested&group)==0?"Нет в профиле":
                    light?"Есть черновик":HeadsetTransfer.Equal(group,plan.Before,plan.Target)?"Без изменений":
                    group==HeadsetGroups.Input || group==HeadsetGroups.Output?"Нет точки Windows":
                    plan.Before.Synapse?"Закройте Synapse":group==HeadsetGroups.Equalizer && plan.Target.Curve!=null &&
                    plan.Target.Curve.Any(v=>v < -6 || v>6)?"Вне диапазона ±6 дБ":group==HeadsetGroups.Equalizer && plan.Target.Curve!=null?
                    "Сначала откройте Custom":"Нет прямого чтения";
                bool ownLine=compact && MouseUi.Measure(reason,ui.Face(13))>ui.S(w-212);
                bool beside=compact && !ownLine;
                var choice=ui.Label(card,reason,beside?196:15,beside?12:39,beside?w-208:204,22,13,false,MouseUi.Muted,beside);
                check.CheckedChanged+=delegate {
                    choice.Text=check.Checked?"Будет применено":reason;
                    choice.ForeColor=check.Checked?MouseUi.Green:MouseUi.Muted;
                };
                check.Checked=check.Enabled && (selected&group)!=0;
                int x=compact?15:224, row=compact?(ownLine?66:42):10, values=w-x-80;
                if((plan.Requested&group)==0) after="—";
                int first=RowHeight(before,values), second=RowHeight(after,values);
                ui.Label(card,"Сейчас",x,row,68,first,13,false,MouseUi.Muted);
                ui.Label(card,"После",x,row+first+4,68,second,13,false,MouseUi.Muted);
                Note(card,before,x+68,row,values,first,MouseUi.Ink);
                Note(card,after,x+68,row+first+4,values,second,check.Enabled?MouseUi.Green:MouseUi.Muted);
                int height=row+first+second+16;
                card.Height=ui.S(height);
                y+=height+7;
            }
            int footer=y+12;
            apply.Top=ui.S(footer);
            ui.Button(this,"Отмена",width-339,footer,110,38,cancel,MouseStyle.Secondary);
            Size=new Size(ui.S(width),ui.S(footer+54));
        }

        private int RowHeight(string value,int width)
        {
            var size=TextRenderer.MeasureText(value,ui.Face(13),new Size(ui.S(width-6),Int32.MaxValue),
                TextFormatFlags.WordBreak|TextFormatFlags.NoPrefix);
            return Math.Max(24,4+(int)Math.Ceiling(size.Height/ui.Scale));
        }

        private void OpenLink(string url)
        {
            try {Process.Start(new ProcessStartInfo(url){UseShellExecute=true});}
            catch(Exception) {MessageBox.Show(this,"Не удалось открыть ссылку. Проверьте браузер по умолчанию.",Text);}
        }

        internal HeadsetReviewContent(HeadsetSnapshot data, HeadsetSdk sdk,HeadsetTransfer undo,string firmware,
            int width,float scale,Action restore,Action done,bool embedded=false)
            : this(embedded?"Сервис":"Сервис Barracuda X Chroma",width,scale)
        {
            Note(this,"USB 1532:0574   ·   "+(data.Direct?"Прямое чтение":data.Synapse?"Synapse работает":"Нет прямого чтения")+
                "   ·   Приёмников "+data.Receivers+"   ·   "+data.Time,16,47,w,44);
            bool compact=w<600;
            int sdkHeight=compact?208:174;
            var card=Card(99,sdkHeight);
            var enabled=Check(card,compact?"Chroma SDK до выхода":"Передавать подсветку через Chroma SDK до выхода",10,w-24);
            var mirror=Check(card,"Повторять цвет мыши Basilisk",45,w-24);
            Note(card,"Нужны Razer Chroma, доступ в Chroma Apps и один приёмник. Через SDK шесть зон гарнитуры передаются как пять позиций.",16,77,w-32,compact?74:48);
            var status=ui.Put(card,new Label {Font=ui.Face(13,true),UseMnemonic=false,BackColor=Color.Transparent,
                ForeColor=MouseUi.Green,TextAlign=ContentAlignment.MiddleLeft,AutoEllipsis=true},16,sdkHeight-50,w-32,44);
            if(sdk==null) {enabled.Enabled=mirror.Enabled=false;status.ForeColor=MouseUi.Muted;status.Text="Недоступно в тестовом сеансе.";}
            else
            {
                enabled.Checked=sdk.Enabled;
                mirror.Checked=sdk.Mirror;
                mirror.Enabled=enabled.Checked;
                enabled.CheckedChanged+=delegate {sdk.Enabled=enabled.Checked;mirror.Enabled=enabled.Checked;};
                mirror.CheckedChanged+=delegate {sdk.Mirror=mirror.Checked;};
                status.Text=sdk.Status;
                timer.Tick+=delegate {status.Text=sdk.Status;};
                timer.Start();
            }
            int y=111+sdkHeight;
            var back=Card(y,compact?141:90);
            ui.Label(back,"Отмена переноса",16,8,w-32,30,17,true);
            Note(back,undo==null?"За этот сеанс нет изменений для возврата.":"Вернём прежние значения. Ручные изменения останутся.",16,38,compact?w-32:w-222,43);
            ui.Button(back,"Вернуть настройки",compact?16:w-194,compact?88:25,178,38,restore,MouseStyle.Secondary).Enabled=undo!=null;
            y+=compact?153:102;
            var help=Card(y,compact?247:155);
            ui.Label(help,"Справка Razer",16,7,172,30,17,true);
            ui.Label(help,"Прошивка по журналу Synapse · "+(firmware??"нет данных"),compact?16:192,compact?36:8,
                compact?w-32:w-208,28,13,false,MouseUi.Muted,!compact);
            Note(help,"Серийный номер, регистрация и сброс доступны в Synapse на вкладке HELP. Сброс удаляет профили устройства. 7.1 Surround Sound устанавливается отдельно.",
                16,compact?63:36,w-32,compact?80:60);
            int half=(w-40)/2, pos=compact?150:102;
            ui.Button(help,"Руководство",16,pos,compact?half:124,36,()=>OpenLink("https://dl.razerzone.com/master-guides/RazerSynapse4/BARRACUDAXCHROMA-00001396-en.pdf"),MouseStyle.Secondary);
            ui.Button(help,"Поддержка",compact?24+half:149,pos,compact?half:117,36,()=>OpenLink("https://mysupport.razer.com/app/answers/detail/a_id/14760/"),MouseStyle.Secondary);
            ui.Button(help,"7.1 Surround Sound",compact?16:275,compact?194:pos,compact?half:166,36,()=>OpenLink("https://www.razer.com/71-surround-sound"),MouseStyle.Secondary);
            ui.Button(help,"Synapse",compact?24+half:450,compact?194:pos,compact?half:w-466,36,delegate {
                var link=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonStartMenu),"Programs","Razer","Razer Synapse.lnk");
                if(!File.Exists(link)) {MessageBox.Show(this,"Ярлык Synapse не найден.",Text);return;}
                try {Process.Start(link);}
                catch(System.ComponentModel.Win32Exception e) {MessageBox.Show(this,e.Message,Text);}
            },MouseStyle.Secondary);
            int footer=y+(compact?261:169);
            ui.Button(this,embedded?"Обновить":"Готово",width-174,footer,158,38,done,MouseStyle.Primary);
            Size=new Size(ui.S(width),ui.S(footer+54));
        }

        protected override void Dispose(bool disposing)
        {
            if(disposing) timer.Dispose();
            base.Dispose(disposing);
            if(disposing && ui!=null) ui.Dispose();
        }
    }
}
