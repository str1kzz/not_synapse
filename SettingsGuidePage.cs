using System;
using System.Drawing;
using System.Windows.Forms;

namespace BarracudaOverlay
{
    internal sealed class SettingsGuidePage : NocturneResponsiveScrollPanel
    {
        private readonly Func<int,int> scale;
        private readonly Action search, batteries, mouse, headset;
        private readonly MousePanel body=new MousePanel(0,MouseUi.Page,Color.Empty);
        private MouseUi ui;
        private int width;

        internal SettingsGuidePage(Func<int,int> scale, Action search, Action batteries, Action mouse, Action headset)
        {
            this.scale=scale;
            this.search=search;this.batteries=batteries;this.mouse=mouse;this.headset=headset;
            AccessibleName="Справка";
            BackColor=MouseUi.Page;
            AutoScroll=true;
            Controls.Add(body);
        }

        internal int Arrange(int available,bool wide)
        {
            float factor=scale(100)/100f;
            int w=Math.Min(1100,(int)(available/factor));
            if(ui==null || ui.Scale!=factor || width!=w)
            {
                body.SuspendLayout();
                try
                {
                    while(body.Controls.Count>0) body.Controls[0].Dispose();
                    if(ui!=null) ui.Dispose();
                    ui=new MouseUi(factor);
                    width=w;
                    ui.Label(body,"Справка",0,0,w-160,37,26,true);
                    ui.Button(body,"Поиск   Ctrl+K",w-148,1,148,35,search,MouseStyle.Secondary);
                    int y=53;
                    var keys=ui.Put(body,new MousePanel(ui.S(14),MouseUi.Card,MouseUi.Line),0,y,w,1);
                    ui.Label(keys,"Навигация",17,12,w-34,28,17,true);
                    int line=54;
                    line=Key(keys,line,"↑  ↓  Enter","Выбор раздела в результатах поиска");
                    line=Key(keys,line,"Esc","Очистить строку поиска");
                    line=Key(keys,line,"PgUp  PgDn","Прокрутить страницу вверх или вниз");
                    line=Key(keys,line,"Ctrl+S","Сохранить настройки или открыть сверку");
                    line=Key(keys,line,"Ctrl+Z","Отменить последнее изменение мыши");
                    keys.Height=ui.S(line+6);
                    y+=line+22;
                    int col=wide?(w-14)/2:w;
                    int first=Topic(0,y,col,"Мышь","Жёлтая точка отмечает правки. Чтобы отложить запись в мышь, выберите «Только на ПК». Для переноса профиля откройте «Память мыши».","Память мыши",mouse);
                    int second=Topic(wide?w-col:0,wide?y:first+14,col,"Гарнитура","Проверьте связь в обзоре. Громкость Windows меняется сразу. В эквалайзере и таймере подтвердите выбор кнопкой «Применить».","Обзор гарнитуры",headset);
                    y=Math.Max(first,second)+14;
                    y=Topic(0,y,w,"Заряд и время работы","Для первого прогноза нужны пять полных процентных пунктов. Статистика зарядки и разряда ведётся отдельно для каждого устройства.","Открыть батареи",batteries);
                    y+=16;
                    y+=ui.Note(body,"Наведите указатель на значок подсказки рядом с настройкой, чтобы узнать подробности.",0,y,w);
                    body.Size=new Size(ui.S(w),ui.S(y+6));
                }
                finally {body.ResumeLayout(false);}
            }
            body.Location=new Point(scale(24)+(available-body.Width)/2,scale(15));
            return body.Bottom;
        }

        private int Key(Control card,int y,string text,string description)
        {
            var key=ui.Put(card,new MousePanel(ui.S(7),MouseUi.Inset,MouseUi.Line),16,y,94,29);
            ui.Label(key,text,10,1,82,26,14,true,MouseUi.Green);
            int h=ui.Note(card,description,124,y+4,width-140);
            return y+Math.Max(39,h+13);
        }

        private int Topic(int x,int y,int w,string name,string text,string action,Action open)
        {
            var card=ui.Put(body,new MousePanel(ui.S(14),MouseUi.Card,MouseUi.Line),x,y,w,1);
            ui.Label(card,name,17,11,w-34,28,17,true);
            int button=54+ui.Note(card,text,17,42,w-34);
            ui.Button(card,action,17,button,177,34,open,MouseStyle.Secondary);
            card.Height=ui.S(button+50);
            return y+button+50;
        }

        protected override void Dispose(bool disposing)
        {
            base.Dispose(disposing);
            if(disposing && ui!=null) ui.Dispose();
        }
    }
}
