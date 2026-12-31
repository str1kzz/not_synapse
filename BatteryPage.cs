using System;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace BarracudaOverlay
{
    internal sealed class BatteryPage : NocturneResponsiveScrollPanel
    {
        private readonly Func<int,int> scale;
        private readonly Timer timer=new Timer {Interval=1500};
        private readonly MousePanel body=new MousePanel(0,MouseUi.Page,Color.Empty);
        private readonly BatteryForecast[] models=new BatteryForecast[2];
        private readonly Func<BatteryStatus>[] readings=new Func<BatteryStatus>[2];
        private readonly BatteryStatus[] states=new BatteryStatus[2];
        private readonly string[] names={"Barracuda X Chroma","Basilisk V3 Pro"};
        private static readonly Color Blue=MouseUi.C(0x86cbff);
        private Func<bool> show;
        private Action toggle;
        private Action<bool> forecastReset;
        private MouseUi ui;
        private int device,w,bottom;
        private bool charging,manual,details;
        private string previous;
        private BatteryStatistics stats;
        internal Action ArrangeContent;

        internal BatteryPage(Func<int,int> scale)
        {
            this.scale=scale;
            AccessibleName="Батареи";
            AutoScroll=true;
            BackColor=MouseUi.Page;
            Controls.Add(body);
            timer.Tick+=delegate {RefreshValues();};
            VisibleChanged+=delegate {
                timer.Enabled=Visible;
                if(Visible) RefreshValues();
            };
        }

        internal void Bind(BatteryForecast headset, BatteryForecast mouse,
            Func<BatteryStatus> headsetStatus,Func<BatteryStatus> mouseStatus,Func<bool> show,Action toggle,Action<bool> forecastReset)
        {
            models[0]=headset; models[1]=mouse;
            readings[0]=headsetStatus; readings[1]=mouseStatus;
            this.show=show; this.toggle=toggle; this.forecastReset=forecastReset;
            RefreshValues();
        }

        private string StateKey(BatteryStatus s)
        {
            return s==null?"-":String.Join("/",s.Percent,s.Charging,s.ChargingKnown,s.Link,s.IsLastKnown,
                s.CanEstimate,s.ExternalPower,s.RemainingMinutes,s.ForecastCharging,s.ForecastIsFallback,s.Detail);
        }

        private BatteryForecast Model {get{return models[device];}}
        private BatteryStatus Reading {get{return states[device];}}
        private string Device {get{return device==0?"Гарнитура":"Мышь";}}
        private Color Accent {get{return charging?MouseUi.Green:Blue;}}
        private bool ShowTime {get{return show!=null && show();}}

        internal void RefreshValues()
        {
            for(int i=0;i<2;i++) states[i]=readings[i]==null?null:readings[i]();
            if(!manual && Reading!=null && Reading.ChargingKnown && !Reading.IsLastKnown && Reading.Percent.HasValue)
                charging=Reading.Charging || Reading.ExternalPower;
            stats=Model==null?new BatteryStatistics {Charging=charging}:Model.Get(charging);
            var key=String.Join("|",device,charging,details,ShowTime,StateKey(states[0]),StateKey(states[1]),
                stats.LastUtc.HasValue?stats.LastUtc.Value.Ticks:0,stats.Points,stats.Count,stats.UsesOlderIntervals,
                Model==null?"":Model.ErrorFor(charging));
            if(previous==key) return;
            previous=key;
            w=0;
            if(ArrangeContent!=null && Visible) ArrangeContent();
        }

        internal void SelectHeadset()
        {
            charging=false;
            SelectDevice(0);
            AutoScrollPosition=Point.Empty;
        }

        private void SelectDevice(int index)
        {
            device=index;
            manual=false;
            RefreshValues();
        }

        private void Direction(bool value)
        {
            manual=true;
            charging=value;
            RefreshValues();
        }

        internal int Arrange(int available,bool wide)
        {
            if(stats==null) RefreshValues();
            float factor=scale(100)/100f;
            int width=Math.Min(1150,(int)Math.Floor(available/factor));
            if(ui==null || ui.Scale!=factor || width!=w)
            {
                string focus=body.Controls.OfType<Button>().Where(b=>b.Focused).Select(b=>b.Name).FirstOrDefault();
                body.SuspendLayout();
                try
                {
                    while(body.Controls.Count>0) body.Controls[0].Dispose();
                    if(ui!=null) ui.Dispose();
                    ui=new MouseUi(factor);
                    w=width;
                    Build();
                    if(!String.IsNullOrEmpty(focus) && body.Controls[focus]!=null)
                        body.Controls[focus].Focus();
                }
                finally {body.ResumeLayout(false);}
            }
            body.SetBounds(scale(24)+(available-ui.S(w))/2,scale(15),ui.S(w),ui.S(bottom));
            return body.Bottom;
        }

        private MouseButton Button(string id,string label,int x,int y,int width,Action run,string help,bool selected=false)
        {
            var b=ui.Button(body,label,x,y,width,36,run,selected?MouseStyle.Assignment:MouseStyle.Secondary,selected,14);
            b.Name=id;
            NocturneHelp.Bind(b,()=>new HelpTopic(label,help,""));
            return b;
        }

        private void Build()
        {
            bool narrow=w<665;
            ui.Label(body,"Батареи",0,0,w<345?w:w-215,38,26,true);
            int toggleY=w<345?42:2;
            Button("runtime","Время в оверлее   ·   "+(ShowTime?"Вкл.":"Выкл."),w-209,toggleY,209,delegate {
                if(toggle!=null) {toggle();RefreshValues();}
            },"Показывает прогноз у обоих устройств. Сбор статистики продолжится и при скрытом времени.",ShowTime).Enabled=toggle!=null;
            bottom=toggleY+42;
            bottom+=ui.Note(body,"Выберите устройство, чтобы посмотреть расчёт и историю.",0,bottom,w)+14;
            bool stacked=w<730;
            int column=stacked?w:(w-14)/2;
            for(int i=0;i<2;i++)
            {
                int index=i;
                int x=stacked?0:i*(column+14);
                var tile=ui.Put(body,new BatteryTile(ui,names[i],states[i],i==device){Name="device"+i},
                    x,bottom+(stacked?i*142:0),i==0?column:w-x,130);
                tile.Click+=delegate {SelectDevice(index);};
                NocturneHelp.Bind(tile,()=>new HelpTopic(names[index],"Время рассчитывается только по подтверждённым показаниям.",
                    "Выберите карточку, затем переключитесь между разрядом и зарядкой."));
            }
            bottom+=stacked?290:148;
            ui.Label(body,Device+"   /   За 30 дней",0,bottom,narrow?w:w-300,34,19,true);
            if(narrow) bottom+=40;
            int pair=narrow?(w-8)/2:132, start=narrow?0:w-2*pair-8;
            Button("discharge","Разряд",start,bottom,pair,()=>Direction(false),"Остаток времени до разряда.",!charging);
            Button("charge","Зарядка",start+pair+8,bottom,pair,()=>Direction(true),"Оставшееся время до 100%.",charging);
            bottom+=50;
            DrawCalculation();
            DrawHistory();
            string error=Model==null?null:Model.ErrorFor(charging);
            if(error!=null) bottom+=ui.Note(body,error,0,bottom,w,MouseUi.C(0xffaf99))+10;
            bool stackActions=w<380;
            int buttonWidth=Math.Min(208,(w-10)/2);
            Button("details",details?"Скрыть методику":"Как обучается прогноз",0,bottom,
                stackActions?w:buttonWidth,delegate {details=!details;RefreshValues();},"Порог, фильтры, вес замеров и срок хранения.",details);
            if(stackActions) bottom+=44;
            Button("reset","Сбросить расчёт…",stackActions?0:w-buttonWidth,bottom,stackActions?w:buttonWidth,ResetSelected,
                "Удаляет измерения только выбранного устройства и направления после подтверждения.").Enabled=
                Model!=null && (stats.Count>0 || error!=null);
            bottom+=48;
            if(details)
            {
                bottom+=ui.Note(body,"Полный интервал начинается с первого изменения процента. Учитываем изменения на 1–3 процентных пункта. Сон ПК, потеря связи, смена режима или источника прерывают замер.",0,bottom,w)+8;
                bottom+=ui.Note(body,"Храним до 120 интервалов для каждого направления. Используем историю за 30 дней, если в ней хватает данных, иначе учитываем более ранние замеры. Вес интервала равен числу пунктов, умноженному на 0,96 за каждый более новый интервал. Начиная с пяти интервалов ограничиваем влияние крайних скоростей диапазоном от половины до двух медиан.",0,bottom,w)+8;
                bottom+=ui.Note(body,charging?
                    "Зарядка принимается при 0,25–20 мин на пункт. Когда до и после 80% набрано хотя бы по 3 пункта, считаем эти части отдельно. До этого используем общую скорость.":
                    "Разряд принимается при 1–240 мин на пункт. Подсветка, режим использования и беспроводная связь могут изменить фактическое время работы.",0,bottom,w)+8;
                bottom+=ui.Note(body,"Оценка обновляется по показаниям устройства. До 10 минут округляем вверх до минуты, дальше — до ближайших 5 минут. Сброс очищает статистику приложения и не влияет на аккумулятор.",0,bottom,w)+10;
            }
        }

        private static string Number(double n) {return n.ToString("0.##",System.Globalization.CultureInfo.GetCultureInfo("ru-RU"));}
        private void DrawCalculation()
        {
            var card=ui.Put(body,new MousePanel(ui.S(12),MouseUi.Card,MouseUi.Line),0,bottom,w,170);
            int width=w-36;
            ui.Label(card,"Как считаем время",18,11,width,26,17,true);
            string formula, explanation;
            bool split=stats.EarlyRate>0 && stats.LateRate>0;
            if(stats.Points<5)
            {
                formula=stats.Points+" из 5 процентных пунктов";
                explanation="Для первой оценки нужно 5 измеренных пунктов "+(charging?"роста":"снижения")+" заряда. Первый неполный интервал пропускаем.";
            }
            else
            {
                var s=Reading;
                bool active=s!=null && s.CanEstimate && s.Charging==charging && s.Percent.HasValue;
                int p=active?s.Percent.Value:0;
                string rate=Number(stats.Rate)+" мин на 1 п. п.";
                if(split) rate=Number(stats.EarlyRate)+" мин до 80%   ·   "+Number(stats.LateRate)+" мин после";
                formula=rate;
                if(active)
                {
                    string math=split?(p<80?(80-p)+" × "+Number(stats.EarlyRate)+" + ":"")+
                        Math.Min(20,100-p)+" × "+Number(stats.LateRate):
                        (charging?100-p:p)+" × "+Number(stats.Rate);
                    int? minutes=stats.Estimate(p);
                    if(minutes.HasValue) formula=math+" мин  ≈  "+BatteryTime.Text(minutes.Value);
                }
                explanation=split?"Считаем минуты на пункт до и после 80% отдельно и складываем оставшееся время.":
                    charging?"Умножаем число пунктов до 100% на среднее время зарядки одного пункта.":
                    "Умножаем оставшийся заряд на среднее время расхода одного процентного пункта.";
                if(!active) explanation="Среднее время на процентный пункт. Текущий режим устройства отличается или нет свежих данных.";
            }
            int size=MouseUi.Measure(formula,ui.Face(21,true))<=ui.S(width)?21:16;
            int y=43;
            if(MouseUi.Measure(formula,ui.Face(size,true))>ui.S(width)) y+=ui.Note(card,formula,18,y,width,Accent)+7;
            else {ui.Label(card,formula,18,y,width,34,size,true,Accent);y+=42;}
            y+=ui.Note(card,explanation,18,y,width)+5;
            y+=ui.Note(card,stats.UsesOlderIntervals && stats.HasEstimate
                ? "В расчёте есть интервалы старше 30 дней. Свежие замеры влияют сильнее."
                : "Свежие интервалы влияют сильнее. Сон и скачки уровня прерывают замер.",18,y,width);
            card.Height=ui.S(y+16);
            bottom+=y+30;
        }

        private void DrawHistory()
        {
            bool narrow=w<620;
            int h=narrow?202:152;
            var card=ui.Put(body,new MousePanel(ui.S(12),MouseUi.Card,MouseUi.Line),0,bottom,w,h);
            ui.Label(card,"Последние интервалы",18,11,narrow?w-36:w-288,26,17,true);
            ui.Label(card,"Замеров "+stats.Count+"   ·   "+stats.Points+" п. п.",narrow?18:w-270,narrow?39:11,narrow?w-36:252,26,14,false,MouseUi.Muted,!narrow);
            int top=narrow?71:46;
            var rates=stats.Rates.Skip(Math.Max(0,stats.Count-24)).ToArray();
            string legend=rates.Length==0?"Минут на 1 п. п.":Number(rates.Min())+"–"+Number(rates.Max())+" мин на 1 п. п.   ·   старые → новые";
            var caption=ui.Label(card,legend,18,top+63,narrow?w-36:w-283,21,13,false,MouseUi.Muted);
            if(rates.Length==0)
            {
                ui.Label(card,"Пока нет полных интервалов",18,top,w-36,52,15,false,MouseUi.Muted);
            }
            else
            {
                double high=rates.Max();
                var bars=ui.Put(card,new MousePanel(0,MouseUi.Card,Color.Empty),18,top,w-36,55);
                bars.AccessibleName="Минут на пункт от "+Number(rates.Min())+" до "+Number(high);
                bars.MouseMove+=delegate(object sender,MouseEventArgs e) {
                    int index=e.X*Math.Max(12,rates.Length)/Math.Max(1,bars.Width);
                    caption.Text=index>=0 && index<rates.Length?
                        "Замер "+(stats.Count-rates.Length+index+1)+"   ·   "+Number(rates[index])+" мин на 1 п. п.":legend;
                };
                bars.MouseLeave+=delegate {caption.Text=legend;};
                var accent=Accent;
                bars.Paint+=delegate(object sender,PaintEventArgs e) {
                    float step=(float)bars.Width/Math.Max(12,rates.Length);
                    for(int i=0;i<rates.Length;i++)
                    {
                        float height=(float)Math.Max(3,rates[i]*(bars.Height-2)/high);
                        MouseUi.Box(e.Graphics,Rectangle.Round(new RectangleF(i*step,bars.Height-height,step*.76f,height)),
                            Math.Min(ui.S(4),height/2),accent,Color.Empty);
                    }
                };
            }
            string date=stats.LastUtc.HasValue?stats.LastUtc.Value.ToLocalTime().ToString("dd.MM   HH:mm"):"—";
            ui.Label(card,"Последний замер   "+date,narrow?18:w-260,top+(narrow?86:63),narrow?w-36:242,21,13,false,MouseUi.Muted,!narrow);
            bottom+=h+13;
        }

        private void ResetSelected()
        {
            if(Model==null) return;
            using(var confirm=new BatteryResetDialog(ui,names[device],charging,stats.Count))
            {
                timer.Stop();
                try
                {
                    if(confirm.ShowDialog(FindForm())!=DialogResult.OK) return;
                    ResetConfirmed();
                }
                catch(System.IO.IOException e) {MessageBox.Show(FindForm(),e.Message,"Не удалось сбросить расчёт");}
                finally {if(!IsDisposed && Visible)timer.Start();}
            }
        }

        internal void ResetConfirmed()
        {
            Model.Reset(charging);
            if(forecastReset!=null) forecastReset(device==1);
            RefreshValues();
        }

        protected override void Dispose(bool disposing)
        {
            if(disposing)timer.Dispose();
            base.Dispose(disposing);
            if(disposing && ui!=null)ui.Dispose();
        }

        private sealed class BatteryTile : Button
        {
            private readonly MouseUi ui;
            private readonly bool selected;
            private readonly Color accent;
            private readonly string percent,forecast,hint;
            private readonly int value;

            internal BatteryTile(MouseUi ui,string name,BatteryStatus s,bool selected)
            {
                this.ui=ui;
                this.selected=selected;
                Text=name;
                Cursor=Cursors.Hand;
                SetStyle(ControlStyles.UserPaint|ControlStyles.OptimizedDoubleBuffer|ControlStyles.ResizeRedraw,true);
                FlatStyle=FlatStyle.Flat;
                FlatAppearance.BorderSize=0;
                Font=ui.Face(16,true);
                bool present=s!=null && s.Percent.HasValue && s.Link!=HeadsetLink.Disconnected;
                bool actual=present && s.CanEstimate;
                value=present?s.Percent.Value:0;
                percent=present?value+"%":"—";
                accent=present && BatteryTime.Full(s)?MouseUi.Green:
                    !actual?MouseUi.Muted:s.Charging?MouseUi.Green:Blue;
                if(!present)
                {
                    forecast="Нет данных";
                    hint=s==null || String.IsNullOrWhiteSpace(s.Detail)?"Ждём подключения":s.Detail;
                }
                else if(s.IsLastKnown) {forecast="Последний заряд";hint="Ждём свежих показаний";}
                else if(s.AmbiguousSource) {forecast="На паузе";hint="Подключено несколько устройств";}
                else if(BatteryTime.Full(s)) {forecast="Заряжено";hint="Заряд достиг 100%";}
                else if(!actual)
                {
                    forecast="На паузе";
                    hint=!s.ChargingKnown?"Неизвестен статус зарядки":s.ExternalPower?
                        "Питание USB без зарядки":"Ждём подтверждения связи";
                }
                else
                {
                    forecast=s.RemainingMinutes.HasValue?"≈ "+BatteryTime.Text(s.RemainingMinutes.Value):"Собираем данные";
                    bool direction=s.RemainingMinutes.HasValue?s.ForecastCharging:s.Charging;
                    hint=direction?"до 100%":"до разряда";
                    if(s.ForecastIsFallback) hint+=" по истории";
                }
                AccessibleName=name+" · "+percent+" · "+forecast+" · "+hint;
            }

            protected override void OnPaint(PaintEventArgs e)
            {
                var g=e.Graphics;
                g.Clear(MouseUi.Page);
                var edge=selected?accent:Focused || ClientRectangle.Contains(PointToClient(Cursor.Position))?MouseUi.Muted:MouseUi.Line;
                MouseUi.Box(g,ClientRectangle,ui.S(13),selected?MouseUi.C(0x1e252c):MouseUi.Card,edge);
                var clip=TextFormatFlags.EndEllipsis;
                int left=ui.S(18), inset=ui.S(117);
                int inner=Width-left*2;
                MouseUi.TextAt(g,Text,ui.Face(16,true),new Rectangle(left,ui.S(9),inner,ui.S(27)),MouseUi.Ink,clip);
                MouseUi.TextAt(g,percent,ui.Face(30,true),new Rectangle(left,ui.S(40),inset-left,ui.S(40)),MouseUi.Ink,clip);
                int room=Width-inset-left;
                int size=MouseUi.Measure(forecast,ui.Face(21,true))<=room?21:15;
                MouseUi.TextAt(g,forecast,ui.Face(size,true),new Rectangle(inset,ui.S(40),room,ui.S(36)),accent,clip);
                MouseUi.TextAt(g,hint,ui.Face(13),new Rectangle(inset,ui.S(75),room,ui.S(21)),MouseUi.Muted,clip);
                var track=new Rectangle(left,ui.S(108),inner,ui.S(6));
                MouseUi.Box(g,track,ui.S(3),MouseUi.Line,Color.Empty);
                if(value>0)
                {
                    track.Width=Math.Max(ui.S(6),track.Width*value/100);
                    MouseUi.Box(g,track,ui.S(3),accent,Color.Empty);
                }
                if(Focused && ShowFocusCues)
                    ControlPaint.DrawFocusRectangle(g,Rectangle.Inflate(ClientRectangle,-ui.S(7),-ui.S(7)),MouseUi.Ink,MouseUi.Card);
            }
        }
    }

    internal sealed class BatteryResetDialog : Form
    {
        internal BatteryResetDialog(MouseUi ui,string device,bool charging,int count)
        {
            AutoScaleMode=AutoScaleMode.None;
            FormBorderStyle=FormBorderStyle.None;
            StartPosition=FormStartPosition.CenterParent;
            ShowInTaskbar=false;
            BackColor=MouseUi.Card;
            Text=AccessibleName=charging?"Сбросить расчёт зарядки?":"Сбросить расчёт разряда?";
            DoubleBuffered=true;
            ui.Label(this,Text,22,12,440,40,22,true);
            ui.Label(this,device+"    ·    Замеров "+count,22,54,440,26,16,true,MouseUi.Ink);
            int y=90;
            y+=ui.Note(this,"Прогноз начнёт обучаться заново. Остальные три истории и настройки устройств сохранятся.",22,y,440);
            y+=ui.Note(this,"Отменить удаление нельзя.",22,y+6,440,MouseUi.C(0xffbf93))+26;
            ClientSize=new Size(ui.S(484),ui.S(y+60));
            using(var shape=NocturneTheme.Rounded(ClientRectangle,ui.S(14))) Region=new Region(shape);
            Paint+=delegate(object sender,PaintEventArgs e) {
                e.Graphics.SmoothingMode=System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                using(var pen=new Pen(MouseUi.C(0x48515a),ui.Scale))
                    NocturneTheme.DrawRounded(e.Graphics,pen,new RectangleF(.5f,.5f,Width-1,Height-1),ui.S(14));
            };
            var cancel=ui.Button(this,"Отмена",164,y,134,38,()=>DialogResult=DialogResult.Cancel,MouseStyle.Secondary,false,14);
            ui.Button(this,"Сбросить",310,y,152,38,()=>DialogResult=DialogResult.OK,MouseStyle.Secondary,false,14);
            CancelButton=cancel;
            ActiveControl=cancel;
        }
    }
}
