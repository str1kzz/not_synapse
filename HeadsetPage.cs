using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace BarracudaOverlay
{
    internal sealed class HeadsetPage : NocturneResponsiveScrollPanel
    {
        private readonly Func<int,int> scale;
        private readonly Action<int> open;
        private readonly bool hasLight;
        private readonly MousePanel body=new MousePanel(0,MouseUi.Page,Color.Empty);
        private MouseUi ui;
        private int w,bottom;
        private bool busy,pinned;
        private string message;
        private HeadsetSnapshot sample,baseline,overview;
        // Live radio events update the overview only. Saved and compared snapshots stay immutable.
        private BatteryStatus latest;
        private int revision;
        private Label liveLink;
        private HeadsetRow liveCharge;
        internal Action ArrangeContent;
        internal Action OpenBatteryStats;
        internal bool CloseSynapseAtStartup;
        internal Action StartupChanged;
        internal Func<Task<HeadsetSnapshot>> ReadSample;
        internal Func<Task<HeadsetSnapshot>> CloseAndRead;
        internal int Section {get; private set;}

        internal HeadsetPage(Func<int,int> scale,Action<int> open,bool hasLight)
        {
            this.scale=scale; this.open=open; this.hasLight=hasLight;
            BackColor=MouseUi.Page;
            AutoScroll=true;
            Controls.Add(body);
            Section=6;
        }

        internal void Navigate(int route)
        {
            Section=route;
            AccessibleName=route==6?"Обзор гарнитуры":"Снимки гарнитуры";
            AutoScrollPosition=Point.Empty;
            Rebuild();
            if(sample==null && ReadSample!=null && !busy) RefreshSample();
        }

        private void Rebuild()
        {
            w=0;
            if(ArrangeContent!=null) ArrangeContent();
        }

        internal void RefreshSample() { BeginReading(false); }

        internal void Accept(HeadsetSnapshot data)
        {
            if(data==null || IsDisposed || Disposing || busy || (overview!=null && data.UtcTicks<overview.UtcTicks)) return;
            // A background read for profiles/service must not replace a comparison in progress.
            overview=data;
            if(sample==null) sample=data;
            if(Section==6)
            {
                if(Visible) Rebuild();
                else w=0;
            }
        }

        internal void Observe(BatteryStatus reading)
        {
            if(IsDisposed || Disposing || reading==null) return;
            var previous=latest;
            latest=reading;
            revision++;
            if(sample!=null && Section==6 && !busy)
            {
                if(!Visible) {w=0;return;}
                // A battery tick should not steal focus or reset the user's scroll position.
                if(previous!=null && previous.Link==reading.Link && previous.PassiveHeadset==reading.PassiveHeadset &&
                    previous.LastContactUtc==reading.LastContactUtc && previous.IsLastKnown==reading.IsLastKnown &&
                    previous.AmbiguousSource==reading.AmbiguousSource && previous.ReceiverMissing==reading.ReceiverMissing &&
                    liveLink!=null && !liveLink.IsDisposed && liveCharge!=null && !liveCharge.IsDisposed)
                {
                    var view=(overview??sample).OverviewWith(reading);
                    liveLink.Text=Link(view);
                    liveCharge.SetValue(Charge(view));
                }
                else Rebuild();
            }
        }

        private async void BeginReading(bool close)
        {
            if(busy || ReadSample==null) return;
            busy=true;
            int started=revision;
            message=null;
            Rebuild();
            try
            {
                var next=await (close?CloseAndRead():ReadSample());
                if(next==null) throw new InvalidOperationException();
                if(!pinned) baseline=sample;
                overview=sample=next;
                if(started==revision && (next.Direct || next.Receivers!=1 || next.Synapse))
                    latest=null;
            }
            catch(InvalidOperationException error) { message=error.Message; }
            catch(Exception) { message="Не удалось обновить снимок. Проверьте подключение и повторите чтение."; }
            finally
            {
                busy=false;
                if(!IsDisposed && !Disposing) Rebuild();
            }
        }

        private void FileAction(bool save)
        {
            using(FileDialog dialog=save?(FileDialog)new SaveFileDialog {FileName="Barracuda-"+DateTime.Now.ToString("yyyyMMdd-HHmmss")} :
                new OpenFileDialog { CheckFileExists=true })
            {
                dialog.Title=save?"Сохранить текущий снимок":"Выберите снимок для сравнения";
                dialog.Filter="Снимок Barracuda (*.bhead)|*.bhead";
                dialog.DefaultExt="bhead";
                if(dialog.ShowDialog(FindForm())!=DialogResult.OK) return;
                try
                {
                    if(save) { sample.Save(dialog.FileName); message="Снимок сохранён на ПК."; }
                    else {baseline=HeadsetSnapshot.Load(dialog.FileName); pinned=true; message=null;}
                }
                catch(Exception) {message=save?"Не удалось сохранить снимок. Проверьте доступ к папке.":"Не удалось прочитать файл. Выберите снимок Barracuda X Chroma версии 1.";}
            }
            Rebuild();
        }

        internal int Arrange(int available,bool wide)
        {
            float factor=scale(100)/100f;
            int width=Math.Min(1150,(int)Math.Floor(available/factor));
            if(ui==null || ui.Scale!=factor || width!=w)
            {
                body.SuspendLayout();
                try
                {
                    while(body.Controls.Count>0) body.Controls[0].Dispose();
                    if(ui!=null) ui.Dispose();
                    ui=new MouseUi(factor);
                    w=width;
                    bottom=0;
                    if(Section==6) Overview(); else Comparison();
                }
                finally {body.ResumeLayout(false);}
            }
            body.SetBounds(scale(24)+(available-ui.S(w))/2,scale(15),ui.S(w),ui.S(bottom));
            return body.Bottom;
        }

        protected override void Dispose(bool disposing)
        {
            base.Dispose(disposing);
            if(disposing && ui!=null) ui.Dispose();
        }

        private static string Percent(int? n) {return n.HasValue?n+"%":"—";}
        private static string State(bool? value) {return value.HasValue?(value.Value?"Вкл.":"Выкл."):"—";}
        private static string Mute(bool? value) {return value.HasValue?(value.Value?"Отключён":"Включён"):"—";}
        private static string Preset(int? n) {return n.HasValue?((HeadsetEqPreset)n.Value).ToString():"—";}
        private static string Delay(int? n) {return n.HasValue?HeadsetAutoOff.Label((HeadsetAutoOffDelay)n.Value):"—";}
        private static string Link(HeadsetSnapshot v)
        {
            if(v.Receivers==0) return "Нет приёмника";
            if(v.Receivers>1) return "Несколько приёмников";
            if(v.Connected==false) return "Гарнитура отключена";
            string level=v.Charge.HasValue?"  ·  "+(v.LastKnown?"~":"")+Percent(v.Charge):"";
            if(v.Connected==true) return "Подключено  ·  2,4 ГГц"+level;
            if(!v.Synapse) return "Ожидание ответа гарнитуры";
            if(v.LastContactUtc.HasValue)
            {
                var local=v.LastContactUtc.Value.ToLocalTime();
                return "Последняя связь  ·  "+local.ToString(local.Date==DateTime.Today?"HH:mm":"dd.MM.yy")+level;
            }
            return v.LastKnown && v.Charge.HasValue ? "Приёмник найден"+level : "Приёмник найден  ·  Ждём данные";
        }
        private static string Charge(HeadsetSnapshot v)
        {
            return Percent(v.Charge)+(v.LastKnown?" · ранее":"");
        }

        private void Notice(HeadsetSnapshot current)
        {
            string note=busy?"Чтение параметров…":current==null?"Снимок пока не получен.":current.Notice;
            if(message!=null) bottom+=ui.Note(body,message,0,bottom,w,MouseUi.C(0xe9bf70))+4;
            bottom+=ui.Note(body,note,0,bottom,w)+16;
            if(!busy && current!=null && current.Synapse && current.Receivers==1 && CloseAndRead!=null)
            {
                ui.Button(body,"Закрыть Synapse и прочитать",0,bottom,238,34,()=>BeginReading(true),MouseStyle.Secondary);
                bottom+=40;
                bottom+=ui.Note(body,"Завершится и Chroma. После чтения оверлей возобновит работу с сохранёнными настройками.",0,bottom,w)+12;
            }
        }

        private void RefreshButton(Control parent,int x,int y)
        {
            ui.Button(parent,busy?"Чтение…":"Обновить",x,y,115,35,RefreshSample,MouseStyle.Primary).Enabled=!busy && ReadSample!=null;
        }

        private void Overview()
        {
            var v=sample==null?new HeadsetSnapshot():(overview??sample).OverviewWith(latest);
            bool narrow=w<605;
            var hero=ui.Put(body,new MousePanel(ui.S(15),MouseUi.Card,MouseUi.Line){Hero=true},0,0,w,narrow?156:152);
            int x=w<460?96:narrow?120:156;
            hero.Paint+=DrawHeadset;
            ui.Label(hero,"BARRACUDA X CHROMA",x,16,w-x-12,20,13,true,MouseUi.Green);
            ui.Label(hero,"Обзор гарнитуры",x,39,w-x-12,35,narrow?22:26,true);
            liveLink=ui.Label(hero,sample==null?"Ожидание данных":Link(v),x,77,w-x-16,23,14,true,
                v.Connected==true?MouseUi.Green:v.Connected==false?MouseUi.C(0xe9bf70):MouseUi.Muted);
            int stampX=narrow?16:x;
            ui.Label(hero,sample==null?"—":"Снимок  ·  "+v.Time,stampX,112,w-stampX-139,22,13,false,MouseUi.Muted);
            RefreshButton(hero,w-132,104);
            bottom=narrow?168:164;
            Notice(sample==null?null:v);
            if(StartupChanged!=null)
            {
                var card=ui.Put(body,new MousePanel(ui.S(12),MouseUi.Card,MouseUi.Line),0,bottom,w,1);
                const string title="Закрывать Synapse и Chroma при запуске";
                var direct=ui.Put(card,new NocturneSettingsCheckBox {
                    AccessibleName=title,Text=title,Font=ui.Face(14,true),Checked=CloseSynapseAtStartup
                },12,7,w-24,30);
                direct.CheckedChanged+=delegate {CloseSynapseAtStartup=direct.Checked;StartupChanged();};
                int note=ui.Note(card,"Если подключён один приёмник Barracuda, оверлей сможет сразу проверить связь и заряд.",16,40,w-32);
                card.Height=ui.S(52+note);
                bottom+=64+note;
            }
            int gap=14, column=w>=700?(w-gap)/2:w;
            string[] audio={Percent(v.Output),Preset(v.Preset),Percent(v.Input),State(v.Monitor)};
            if(v.OutputMuted==true) audio[0]+=" · выкл.";
            if(v.InputMuted==true) audio[2]+=" · выкл.";
            int top=bottom;
            bottom=Group(0,top,column,"Звук и голос",new[]{"Звук и микшер","Эквалайзер","Микрофон","Свой голос"},
                audio,new[]{0,2,1,10});
            int right=column==w?0:column+gap;
            bottom=Group(right,right==0?bottom+gap:top,w-right,"Устройство",new[]{"Подсветка","Таймер сна","История заряда","Прогноз заряда"},
                new[]{Percent(v.Brightness),Delay(v.Timer),Charge(v),"Батареи"},new[]{3,4,5,-1});
            bottom+=gap;
            var files=ui.Put(body,new MousePanel(ui.S(12),MouseUi.Card,MouseUi.Line),0,bottom,w,118);
            ui.Label(files,"Профили и перенос",16,9,w-32,26,17,true);
            ui.Label(files,"Сравните настройки или верните прежние в «Сервисе».",16,36,w-32,24,13,false,MouseUi.Muted);
            int bw=Math.Min(160,(w-48)/3);
            ui.Button(files,"Профили",16,68,bw,34,()=>open(8),MouseStyle.Secondary);
            ui.Button(files,"Снимки",24+bw,68,bw,34,()=>open(7),MouseStyle.Secondary);
            ui.Button(files,"Сервис",32+2*bw,68,bw,34,()=>open(9),MouseStyle.Secondary);
            bottom+=118;
        }

        private int Group(int x,int y,int width,string title,string[] names,string[] values,int[] routes)
        {
            int height=56+54*routes.Length;
            var card=ui.Put(body,new MousePanel(ui.S(12),MouseUi.Card,MouseUi.Line),x,y,width,height);
            ui.Label(card,title,16,10,width-32,32,18,true);
            for(int i=0;i<routes.Length;i++)
            {
                int route=routes[i];
                var row=ui.Put(card,new HeadsetRow(ui,values[i],route) {
                    Text=names[i],AccessibleName=names[i]+" · "+values[i],Enabled=route!=3 || hasLight
                },9,48+54*i,width-18,50);
                row.Click+=delegate {if(route>=0) open(route);else if(OpenBatteryStats!=null) OpenBatteryStats();};
                if(route==5) liveCharge=row;
            }
            return y+height;
        }

        private void DrawHeadset(object sender, PaintEventArgs e)
        {
            using (var glyph = BatteryOverlay.CreateHeadsetGlyph())
            using (var transform = new Matrix())
            using (var brush = new SolidBrush(MouseUi.Green))
            {
                int size = ui.S(w < 460 ? 60 : w < 605 ? 78 : 104);
                var bounds = glyph.GetBounds();
                float scale = Math.Min(size / bounds.Width, size / bounds.Height);
                float x = ui.S(w < 460 ? 48 : w < 605 ? 60 : 78);
                float y = ui.S(w < 605 ? 54 : 76);
                transform.Translate(x, y);
                transform.Scale(scale, scale);
                transform.Translate(-bounds.X - bounds.Width / 2, -bounds.Y - bounds.Height / 2);
                glyph.Transform(transform);
                var previous = e.Graphics.Save();
                e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                e.Graphics.FillPath(brush, glyph);
                e.Graphics.Restore(previous);
            }
        }


        private bool compact;
        private int changed,matched;
        private void Comparison()
        {
            compact=w<620;
            ui.Label(body,"Снимки",0,0,w-125,38,26,true);
            RefreshButton(body,w-115,2);
            bottom=48;
            Notice(sample);
            int bw=Math.Min(162,(w-10)/2);
            ui.Button(body,"Сохранить файл",0,bottom,bw,35,()=>FileAction(true),MouseStyle.Secondary).Enabled=sample!=null && !busy;
            ui.Button(body,"Сравнить с файлом",bw+10,bottom,bw,35,()=>FileAction(false),MouseStyle.Secondary).Enabled=sample!=null && !busy;
            bottom+=48;
            if(sample==null) return;
            if(baseline==null) bottom+=ui.Note(body,"Обновите ещё раз для сравнения двух чтений или выберите сохранённый снимок.",0,bottom,w)+8;
            else if(pinned)
            {
                ui.Button(body,"Убрать файл",0,bottom,130,31,delegate {pinned=false;baseline=null;message=null;Rebuild();},MouseStyle.Link);
                bottom+=37;
            }
            int summary=bottom;
            if(baseline!=null) bottom+=32;
            ui.Label(body,"Сейчас   ·   "+sample.Time,0,bottom,w,24,14,true,MouseUi.Green);
            bottom+=26;
            if(baseline!=null)
            {
                ui.Label(body,(baseline.FromLog?"Журнал Synapse":pinned?"Из файла":"Ранее")+"   ·   "+baseline.Time,0,bottom,w,24,14,true,MouseUi.Muted);
                bottom+=26;
                if(baseline.FromLog)
                    bottom+=ui.Note(body,"Последние записи сеанса Synapse. Они могут относиться к другой гарнитуре той же модели.",0,bottom,w);
            }
            changed=matched=0;
            Heading("Звук Windows");
            Row("Громкость",v=>Percent(v.Output));
            Row("Выход",v=>Mute(v.OutputMuted));
            Row("Уровень микрофона",v=>Percent(v.Input));
            Row("Микрофон",v=>Mute(v.InputMuted));
            Heading("Связь и питание");
            Row("Приёмники USB",v=>v.FromLog?"—":v.Receivers>1?"Несколько":v.Receivers.ToString());
            Row("Радиосвязь",v=>v.Connected.HasValue?(v.Connected.Value?"Есть связь":"Нет связи"):"—");
            Row("Заряд",Charge,!sample.LastKnown && (baseline==null || !baseline.LastKnown));
            Row("Зарядка",v=>State(v.Charging));
            Row("Автовыключение",v=>Delay(v.Timer));
            Heading("Гарнитура");
            Row("Эквалайзер",v=>Preset(v.Preset));
            if(sample.Curve!=null || baseline!=null && (baseline.Curve!=null || baseline.StoredCustom!=null))
            {
                Heading("Custom");
                string[] hz={"31 Гц","63 Гц","125 Гц","250 Гц","500 Гц","1 кГц","2 кГц","4 кГц","8 кГц","16 кГц"};
                for(int i=0;i<10;i++) Row(hz[i],v=>(v.Curve??v.StoredCustom)==null?"—":(v.Curve??v.StoredCustom)[i]+" дБ");
            }
            Heading("Микрофон гарнитуры");
            Row("Физический микрофон",v=>Mute(v.ButtonMuted));
            Row("Свой голос",v=>State(v.Monitor));
            Row("Уровень своего голоса",v=>v.MonitorLevel.HasValue?v.MonitorLevel+" из 15":"—");
            Heading("Подсветка");
            Row("Chroma на гарнитуре",v=>v.Chroma.HasValue?State(v.Chroma!=0):"—");
            Row("Яркость",v=>Percent(v.Brightness));
            Row("Маршрут",v=>v.Route==0?"LampArray":v.Route==1?"Chroma":"—");
            if(baseline!=null && baseline.FromLog)
            {
                Heading("Параметры Synapse");
                Row("Свой голос, %",v=>Percent(v.SideTonePercent));
                Row("Таймер в профиле",v=>Delay(v.SavedDelay));
                Row("Кольца",v=>State(v.LightEnabled));
                Row("Ползунок яркости",v=>Percent(v.SavedBrightness));
                Row("Быстрый эффект",v=>v.EffectId==13?"Колесо":v.EffectId.HasValue?"ID "+v.EffectId:"—");
                Row("Направление",v=>v.Direction==1?"По часовой":v.Direction==2?"Против часовой":"—");
                Row("Гасить с экраном",v=>State(v.ScreenOff));
                Row("Гасить при простое",v=>State(v.IdleEnabled));
                Row("Простой",v=>v.IdleMinutes.HasValue?v.IdleMinutes+" мин":"—");
            }
            if(baseline!=null)
            {
                string total=matched+changed==0?"Общих показаний нет":"Совпало "+matched+"   ·   Различий "+changed;
                ui.Label(body,total,0,summary,w,26,15,true,changed>0?MouseUi.C(0xe9bf70):MouseUi.Ink);
            }
            bottom+=12;
            bottom+=ui.Note(body,"Файл .bhead содержит только доступные показания. Сравнение ничего не применяет. Значения с прочерком и прошлый заряд не учитываются.",0,bottom,w);
        }

        private void Heading(string text)
        {
            bottom+=14;
            ui.Label(body,text,0,bottom,w,28,17,true);
            bottom+=32;
            var header=ui.Put(body,new MousePanel(0,MouseUi.Inset,Color.Empty),0,bottom,w,28);
            Columns(header,"Параметр",pinned?"Из файла":"Ранее","Сейчас",true,false);
            bottom+=28;
        }

        private void Row(string name,Func<HeadsetSnapshot,string> format,bool comparable=true)
        {
            string left=baseline==null?"—":format(baseline),right=format(sample);
            bool known=comparable && left!="—" && right!="—";
            bool diff=known && left!=right;
            if(diff) changed++; else if(known) matched++;
            int height=compact?38:33;
            var row=ui.Put(body,new MousePanel(0,diff?MouseUi.C(0x342e25):MouseUi.Card,Color.Empty),0,bottom,w,height);
            Columns(row,name,left,right,false,diff);
            bottom+=height+1;
        }

        private void Columns(Panel row,string title,string left,string right,bool heading,bool diff)
        {
            int pad=compact?7:13;
            int first=baseline==null?w/2:Math.Min(345,Math.Max(155,w*4/10));
            int col=(w-first)/(baseline==null?1:2);
            int h=heading?28:compact?38:33;
            int size=compact?13:14;
            ui.Label(row,title,pad,0,first-pad,h,size,heading,heading?MouseUi.Muted:MouseUi.Ink);
            if(baseline!=null) ui.Label(row,left,first,0,col-pad,h,size,heading,MouseUi.Muted,true);
            ui.Label(row,right,w-col,0,col-pad,h,size,heading || diff,diff?MouseUi.C(0xffcc79):heading?MouseUi.Muted:MouseUi.Ink,true);
        }
    }

    internal sealed class HeadsetRow : Button
    {
        private readonly MouseUi ui;
        private string value;
        private readonly int route;
        private bool hot;
        internal HeadsetRow(MouseUi ui,string value,int route)
        {
            this.ui=ui; this.value=value; this.route=route;
            Font=ui.Face(14,true);
            Cursor=Cursors.Hand;
            FlatStyle=FlatStyle.Flat;
            FlatAppearance.BorderSize=0;
            DoubleBuffered=true;
        }
        internal void SetValue(string next)
        {
            if(value==next) return;
            value=next;
            AccessibleName=Text+" · "+value;
            Invalidate();
        }
        protected override void OnMouseEnter(EventArgs e) {hot=true;Invalidate();base.OnMouseEnter(e);}
        protected override void OnMouseLeave(EventArgs e) {hot=false;Invalidate();base.OnMouseLeave(e);}
        protected override void OnPaint(PaintEventArgs e)
        {
            var g=e.Graphics;
            var ink=Enabled?MouseUi.Ink:MouseUi.Muted;
            g.Clear(Parent.BackColor);
            MouseUi.Box(g,ClientRectangle,ui.S(8),hot?MouseUi.C(0x303a42):MouseUi.C(0x242a32),Focused?MouseUi.Green:Color.Empty);
            var icon=route==10?NocturneIcon.Headset:route<0?NocturneIcon.Power:
                new[]{NocturneIcon.Volume,NocturneIcon.Microphone,NocturneIcon.Equalizer,NocturneIcon.Star,NocturneIcon.Timer,NocturneIcon.Clock}[route];
            NocturneIcons.Draw(g,icon,new RectangleF(ui.S(12),ui.S(15),ui.S(20),ui.S(20)),MouseUi.Green);
            int half=Width/2;
            MouseUi.TextAt(g,Text,ui.Face(14,true),new Rectangle(ui.S(43),0,half+ui.S(18)-ui.S(43),Height),ink);
            MouseUi.TextAt(g,value,ui.Face(13),new Rectangle(half+ui.S(18),0,Width-half-ui.S(51),Height),MouseUi.Muted,TextFormatFlags.Right);
            NocturneIcons.Draw(g,NocturneIcon.Chevron,new RectangleF(Width-ui.S(24),ui.S(18),ui.S(13),ui.S(13)),MouseUi.Muted);
        }
    }
}
