using System;
using System.Drawing;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace BarracudaOverlay
{
    internal sealed class NocturneMousePage : NocturneResponsiveScrollPanel
    {
        private static readonly string[] Tabs = { "Сенсор", "Кнопки", "Колесо", "Подсветка", "Питание" };
        private readonly Func<int, int> scale;
        private readonly Action changed;
        private readonly Timer refresh = new Timer { Interval = 1000 };
        private readonly Panel content = new MousePanel(0, MouseUi.Page, Color.Empty);
        private readonly BasiliskProfiles data;
        private readonly string loadError;
        private string saved;
        private int tab, key = 9, zone;
        private int width, pad, inset, gap, rule, bottom;
        private bool small, compact, building;
        private MouseUi ui;
        private BatteryStatus status;
        private BasiliskPreview preview;
        private Panel writeNote, writeHint;
        internal Task WriteTask { get; private set; }
        private string writeResult;
        private bool writeFailed;
        private BasiliskProfile Profile { get { return data.Current; } }
        internal Action ArrangeContent;
        internal bool HasChanges { get; private set; }

        internal NocturneMousePage(Func<int, int> scale, Action changed)
        {
            this.scale = scale;
            this.changed = changed;
            AutoScroll = true;
            AccessibleName = "Мышь";
            BackColor = MouseUi.Page;
            Controls.Add(content);
            data = BasiliskProfiles.Load(BasiliskProfiles.FileName, out loadError);
            saved = data.Serialize();
            refresh.Tick += delegate { RefreshStatus(); };
            VisibleChanged += delegate
            {
                refresh.Enabled = Visible;
                if (Visible) RefreshStatus();
            };
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) refresh.Dispose();
            base.Dispose(disposing);
            if (disposing && ui != null) ui.Dispose();
        }

        internal string ApplyDraft()
        {
            if (loadError != null) return loadError;
            string error = data.Save(BasiliskProfiles.FileName);
            if (error == null)
            {
                saved = data.Serialize();
                HasChanges = false;
            }
            return error;
        }

        private void ClearResult()
        {
            if (writeResult != null)
            {
                writeResult = null;
                if (writeNote != null && !writeNote.IsDisposed) writeNote.Visible = false;
                if (writeHint != null && !writeHint.IsDisposed) writeHint.Visible = true;
            }
        }

        private void Edit()
        {
            ClearResult();
            HasChanges = saved != data.Serialize();
            changed();
        }

        private void RefreshStatus()
        {
            BatteryStatus next = BasiliskCharge.Latest;
            if (next == status || next != null && status != null && next.Detail == status.Detail &&
                next.Percent == status.Percent && next.Charging == status.Charging) return;
            if (status != null && next != null && status.Percent.HasValue && next.Percent.HasValue &&
                status.Detail == next.Detail)
            {
                status = next;
                if (hero != null) hero.Invalidate();
                return;
            }
            Rebuild();
        }

        private void Rebuild(bool resetScroll = false)
        {
            // Complete the current click or drop-down before disposing its sender.
            if (!IsHandleCreated || IsDisposed) return;
            BeginInvoke(new Action(delegate
            {
                if (IsDisposed || Disposing) return;
                if (resetScroll) AutoScrollPosition = Point.Empty;
                Build();
            }));
        }

        internal int Arrange(int available, bool wide)
        {
            if (building) return content.Bottom;
            float factor = scale(100) / 100f;
            // The common settings layout reserves the sidebar and resize border (200+7)
            // and the caption and footer (75+70), independently of the visible scrollbar.
            int windowWidth = (int)Math.Round(Width / factor) + 207;
            int windowHeight = (int)Math.Round(Height / factor) + 145;
            bool narrow = windowWidth <= 750;
            int left = narrow ? 22 : 24;
            int room = windowWidth - 200 - left - (narrow ? 27 : 33);
            int nextWidth = Math.Min(870,Math.Max(360,room));
            bool nextCompact = windowHeight <= 755;
            if (ui == null || ui.Scale != factor || width != nextWidth || compact != nextCompact)
            {
                if (ui == null || ui.Scale != factor)
                {
                    if (ui != null) ui.Dispose();
                    ui = new MouseUi(factor);
                }
                width = nextWidth;
                compact = nextCompact;
                LayoutPage();
            }
            // The common window caption is 75px. Align the heading to the mockup's content origin.
            int top = windowHeight <= 705 ? 8 : compact ? 13 : 18;
            content.SetBounds(ui.S(left + Math.Max(0,room-width)/2),ui.S(top),ui.S(width),ui.S(bottom));
            // BindResponsiveLayout adds its own 16px scroll margin.
            int margin = compact ? 4 : 22;
            if (content.Bottom <= Height) margin = Math.Min(margin, (int)((Height-content.Bottom)/factor));
            return content.Bottom + ui.S(margin) - scale(16);
        }

        private void Build()
        {
            width = 0;
            if (ArrangeContent != null) ArrangeContent();
            else Arrange(Width,false);
        }

        private void LayoutPage()
        {
            building = true;
            content.SuspendLayout();
            try
            {
                while (content.Controls.Count != 0) content.Controls[0].Dispose();
                small = width <= 480;
                inset = small ? 14 : 17;
                pad = compact ? 12 : inset;
                gap = compact ? 10 : small ? 12 : 13;
                rule = compact ? 10 : 13;
                status = BasiliskCharge.Latest;
                ui.Label(content,"Мышь",2,0,120,31,22,true);
                int linkWidth = 142;
                ui.Button(content,"Из памяти мыши",width-linkWidth-2,2,linkWidth,27,BeginTransfer,MouseStyle.Import).Enabled = loadError == null;
                Device();
                TabRow();
                if (loadError != null)
                {
                    var error = Card();
                    Finish(error,pad + ui.Note(error,loadError,inset,pad,Inner));
                }
                else
                {
                    if (tab != (int)MouseSection.Lighting) ApplyBar();
                    switch (tab)
                    {
                        case 0: Sensor(); break;
                        case 1: Buttons(); break;
                        case 2: Wheel(); break;
                        case 3: Lighting(); break;
                        case 4: Power(); break;
                    }
                }
            }
            finally { content.ResumeLayout(true); building = false; }
        }

        private MousePanel hero;
        private bool Connected { get { return status != null && status.Percent.HasValue; } }
        private bool Paused { get { return status != null && status.Detail.Contains("Synapse"); } }
        private string Link { get { return Connected ? status.Detail.Split('·')[0].Trim() : Paused ? "Synapse открыт" : "Нет связи"; } }

        private void Device()
        {
            int top = compact ? 41 : 46;
            int margin = small ? 15 : 19;
            int y = compact ? 13 : small ? 15 : 18;
            int space = compact ? 6 : small ? 7 : 9;
            int title = small ? 24 : 25;
            int line = y + title + space;
            int profile = line + 19 + space + 3;
            int h = profile + 34 + y - (small ? 1 : 0);
            hero = ui.Put(content,new MousePanel(ui.S(13),MouseUi.C(0x1c2229),MouseUi.C(0x303740)) { Hero = true },0,top,width,h);
            NocturneHelp.Bind(hero,"Подключение");
            hero.Paint += delegate(object sender, PaintEventArgs e)
            {
                MouseUi.TextAt(e.Graphics,"Razer Basilisk V3 Pro",ui.Face(small ? 17 : 18,true),
                    new Rectangle(ui.S(margin),ui.S(y),ui.S(220),ui.S(title)),MouseUi.Ink);
                DrawStatus(e.Graphics,margin,line);
            };
            ui.Select(hero,"Локальный профиль",BasiliskProfiles.Names.Select(n => "Профиль · " + n).ToArray(),
                data.Selected,margin,profile,211,i => { data.Selected = i; Edit(); Rebuild(); },true);
            int art = Math.Min(width-margin-213,(int)Math.Round((width-2)*(small ? .48 : .46)));
            int right = small ? 1 : 1 + width/100;
            preview = ui.Put(hero,new BasiliskPreview(Profile),width-art-right,1,art,h-2);
            bottom = top+h;
            if (!Connected)
            {
                string message = Paused ? "Закройте Synapse для чтения мыши." : "Подключите мышь по USB или через приёмник.";
                bottom += 10 + ui.Note(content,message+" Сейчас доступен локальный профиль.",2,bottom+10,width-4,MouseUi.C(0xffcf80));
            }
        }

        private void DrawStatus(Graphics g, int x, int y)
        {
            var font = ui.Face(13);
            var text = MouseUi.C(0xc1cedc);
            var dot = Connected ? MouseUi.Green : MouseUi.C(Paused ? 0xffcd72 : 0x8c99a9);
            using (var b = new SolidBrush(dot)) g.FillEllipse(b,ui.S(x),ui.S(y+6),ui.S(7),ui.S(7));
            MouseUi.TextAt(g,Link,font,new Rectangle(ui.S(x+13),ui.S(y),ui.S(135),ui.S(19)),text);
            int sep = ui.S(x+37) + MouseUi.Measure(Link,font);
            using (var p = new Pen(MouseUi.C(0x414751),ui.Scale))
                g.DrawLine(p,sep,ui.S(y+2),sep,ui.S(y+16));
            int bx = sep + ui.S(14);
            MouseUi.Box(g,new Rectangle(bx,ui.S(y+5),ui.S(15),ui.S(10)),ui.S(2),Color.Transparent,MouseUi.Green);
            using (var p = new Pen(MouseUi.Green,ui.Scale))
            {
                g.DrawLine(p,bx+ui.S(17),ui.S(y+8),bx+ui.S(17),ui.S(y+11));
                if (Connected)
                    for (int i=0;i<4;i++) g.DrawLine(p,bx+ui.S(3+2.5f*i),ui.S(y+8),bx+ui.S(3+2.5f*i),ui.S(y+11));
            }
            string level = Connected ? status.Percent + "%" : "—";
            int levelX = bx+ui.S(25);
            MouseUi.TextAt(g,level,font,new Rectangle(levelX,ui.S(y),ui.S(72),ui.S(19)),text);
            if (Connected && status.Charging)
                MouseUi.TextAt(g,"⚡",font,new Rectangle(levelX+MouseUi.Measure(level,font),ui.S(y),ui.S(18),ui.S(19)),
                    MouseUi.C(0xff9d46));
        }

        private void TabRow()
        {
            int h = compact ? 40 : 44;
            int y = bottom + (compact ? 4 : 7);
            int[] sizes = small ? new[]{44,46,44,64,52} : new[]{48,49,47,69,56};
            double space = small ? (width-4-sizes.Sum())/4.0 : Math.Min(33,width*.047);
            double x = 2;
            for (int i=0;i<Tabs.Length;i++)
            {
                int index = i;
                var button = ui.Button(content,Tabs[i],(int)Math.Round(x),y,sizes[i],h,
                    delegate { ClearResult(); tab = index; Rebuild(true); },MouseStyle.Tab,i==tab,small ? 13 : 14);
                if (i == (int)MouseSection.Lighting) NocturneHelp.Bind(button,"Статичный цвет");
                x += sizes[i]+space;
            }
            Divider(content,0,y+h,width);
            bottom = y+h+1+(compact ? 11 : 14);
        }

        private int Inner { get { return width-2*inset; } }
        private int RightEdge { get { return width-inset; } }
        private int CardGap { get { return compact ? 10 : 12; } }
        private Panel Card()
        {
            return ui.Put(content,new MousePanel(ui.S(12),MouseUi.Card,MouseUi.Line),0,bottom,width,1);
        }
        private void Finish(Panel card,int end)
        {
            card.Height = ui.S(end+pad);
            bottom += end+pad;
        }
        private void Divider(Control parent,int x,int y,int w)
        {
            ui.Put(parent,new Panel { BackColor = MouseUi.Line },x,y,w,1);
        }
        private int Rule(Control parent,int y)
        {
            Divider(parent,inset,y,Inner);
            return y+rule;
        }
        private void Heading(Control parent,string text,int y)
        {
            var title = ui.Label(parent,text,inset,y,Math.Min(Inner-85,210),20,14,true);
            if (text == "Smart-Reel") NocturneHelp.Bind(title,() => HelpTopics.Smart(Profile.FreeSpin));
            NocturneHelp.Mark(title);
        }
        private void Toggle(Control parent,string text,string name,int y,bool value,Action<bool> update,bool enabled = true)
        {
            int w = text.Length == 0 ? 31 : 150;
            var toggle = new MouseSwitch(ui) { Text=text,AccessibleName=name,Checked=value,
                Font=ui.Face(small ? 12 : 13),Enabled=enabled };
            if (name == "Smart-Reel") NocturneHelp.Bind(toggle,() => HelpTopics.Smart(Profile.FreeSpin));
            toggle.CheckedChanged += delegate { update(toggle.Checked); Edit(); };
            ui.Put(parent,toggle,RightEdge-w,y,w,20);
        }
        private void Segments(Control parent,string[] items,int selected,int y,Action<int> change)
        {
            var row = ui.Put(parent,new MousePanel(ui.S(10),MouseUi.Inset,MouseUi.Line),inset,y,Inner,42);
            for (int i=0;i<items.Length;i++)
            {
                int index = i;
                int left = (Inner-5)*i/items.Length, right = (Inner-5)*(i+1)/items.Length;
                var item = ui.Button(row,items[i],4+left,4,right-left-3,34,() => change(index),MouseStyle.Segment,selected==i,14);
                if (items == BasiliskProfile.Zones) NocturneHelp.Bind(item,"Статичный цвет");
            }
        }

        private void Range(Control parent,string name,int min,int max,int step,int value,int y,Action<int> change,string unit = null)
        {
            bool dpi = unit == null;
            int label = name == "DPI" ? 20 : 8;
            int track = inset + (dpi ? label + 13 : -2);
            int right = RightEdge - (dpi ? 117 : 55);
            var number = new MouseNumber { Minimum=min,Maximum=max,Increment=step,Value=value,
                AccessibleName=name,Font=ui.Face(),Visible=dpi };
            ui.Put(parent,new BasiliskTrack(ui,number),track,y,right-13-track,dpi ? 35 : 22);
            if (dpi)
            {
                ui.Label(parent,name,inset,y,label+4,35,13,false,MouseUi.Muted);
                var frame = ui.Put(parent,new MousePanel(ui.S(8),number.BackColor,MouseUi.C(0x333943)),right,y+1,117,33);
                ui.Button(frame,"−",2,3,27,27,number.DownButton,MouseStyle.Nudge,false,17).AccessibleName = "Уменьшить "+name;
                ui.Button(frame,"+",88,3,27,27,number.UpButton,MouseStyle.Nudge,false,17).AccessibleName = "Увеличить "+name;
                ui.Put(frame,number,30,6,57,22).BringToFront();
            }
            else
            {
                var output = ui.Label(parent,value+unit,right,y,55,22,14,false,MouseUi.Ink,true);
                ui.Put(parent,number,right,y,55,22);
                NocturneHelp.Bind(output,name);
                output.Cursor = Cursors.IBeam;
                output.Click += delegate { number.Show(); number.BringToFront(); number.Focus(); number.Select(0,number.Text.Length); };
                number.Leave += delegate { number.Hide(); };
                number.ValueChanged += delegate { output.Text = number.Value+unit; };
            }
            number.ValueChanged += delegate { change((int)number.Value); Edit(); };
        }

        private void Sensor()
        {
            var p = Profile;
            Panel card = Card();
            Heading(card,"Чувствительность DPI",pad);
            Toggle(card,"Раздельно X и Y","Раздельно X и Y",pad,p.Split,split =>
            {
                p.Split = split;
                if (!split) p.Y = (int[])p.X.Clone();
                Rebuild();
            });
            int y = pad+20+gap;
            int h = (small ? 36 : 38) + (compact ? 0 : 4);
            int spacing = small ? 5 : 7;
            MouseButton active = null;
            for (int i=0;i<p.X.Length;i++)
            {
                int index = i;
                int left = (Inner+spacing)*i/p.X.Length, right = (Inner+spacing)*(i+1)/p.X.Length;
                var stage = ui.Button(card,Format(p.X[i]),inset+left,y,right-left-spacing,h,
                    delegate { p.Stage = index; Edit(); Rebuild(); },MouseStyle.Step,i==p.Stage,small ? 13 : 14);
                stage.AccessibleName = "Ступень "+(i+1);
                if (i==p.Stage) active = stage;
            }
            y += h+gap;
            Range(card,p.Split ? "X" : "DPI",100,30000,50,p.X[p.Stage],y,v =>
            {
                p.X[p.Stage] = v;
                if (!p.Split) p.Y[p.Stage] = v;
                active.Text = Format(v);
            });
            if (p.Split)
            {
                y += 35+gap;
                Range(card,"Y",100,30000,50,p.Y[p.Stage],y,v => p.Y[p.Stage]=v);
            }
            y = Rule(card,y+35+gap);
            NocturneHelp.Mark(ui.Label(card,"Ступени DPI",inset,y,150,36));
            ui.Select(card,"Число ступеней",new[]{"1 из 5","2 из 5","3 из 5","4 из 5","5 из 5"},
                p.X.Length-1,RightEdge-82,y,82,i => { p.ResizeStages(i+1); Edit(); Rebuild(); });
            Finish(card,y+36);
            bottom += CardGap;
            var poll = Card();
            Heading(poll,"Частота опроса",pad);
            ui.Label(poll,(1000/data.Rate)+" мс",RightEdge-70,pad,70,20,13,false,MouseUi.Muted,true);
            Segments(poll,BasiliskProfiles.Rates.Select(rate => rate+" Гц").ToArray(),
                Array.IndexOf(BasiliskProfiles.Rates,data.Rate),pad+20+gap,
                i => { data.Rate = BasiliskProfiles.Rates[i]; Edit(); Rebuild(); });
            Finish(poll,pad+20+gap+42);
        }
        private static string Format(int n) { return n.ToString("#,0",System.Globalization.CultureInfo.GetCultureInfo("ru-RU")); }

        private void Pick(int i) { ClearResult(); key = i; Rebuild(); }

        private void Buttons()
        {
            var p = Profile;
            var card = Card();
            Heading(card,"Назначения кнопок",pad);
            var reset = ui.Button(card,"Сбросить",RightEdge-90,pad,90,20,delegate
            {
                p.Bindings = BasiliskProfile.DefaultBindings();
                Edit(); Rebuild();
            });
            NocturneHelp.Bind(reset,"Сбросить назначения");
            int y = pad+20+gap;
            int actionWidth = Math.Min(240,Inner-151);
            string title = (key+1)+". "+BasiliskProfile.Buttons[key];
            ui.Label(card,title,inset,y,Inner-actionWidth-6,36,small ? 13 : 14);
            string name = BasiliskActions.Name(p.Bindings[key]);
            var edit = ui.Button(card,name+(key==0 ? "" : "…"),RightEdge-actionWidth,y,actionWidth,36,delegate
            {
                using (var dialog = new BasiliskActionDialog(key,p.Bindings[key],ui.Scale))
                {
                    if (dialog.ShowDialog(FindForm()) != DialogResult.OK) return;
                    p.Bindings[key] = dialog.Selection;
                    Edit();
                    Rebuild();
                }
            },MouseStyle.Secondary,false,MouseUi.Measure(name+"…",ui.Face(13,true)) > ui.S(actionWidth-10) ? 11 : 13);
            edit.AccessibleName = "Действие кнопки " + title + ". " + name;
            edit.Enabled = key != 0;
            if (key == 0) NocturneHelp.Bind(edit,LockedClick);
            y = Rule(card,y+36+12);
            int art = (int)Math.Round(Inner*.39);
            ui.Put(card,new BasiliskPreview(p,key,Pick),inset,y+14,art,282);
            for (int i=0;i<p.Bindings.Length;i++)
            {
                int index = i;
                int top = i*24;
                var row = ui.Button(card,BasiliskProfile.Buttons[i],inset+art+12,y+top,Inner-art-12,24,
                    () => Pick(index),MouseStyle.Mapping,key==i);
                row.Value = i+1;
                NocturneHelp.Bind(row,() => index == 0 ? LockedClick() :
                    new HelpTopic(BasiliskProfile.Buttons[index],"В черновике назначено действие «" +
                        BasiliskActions.Name(p.Bindings[index]) + "».","Выберите эту кнопку и нажмите на её действие вверху.",NocturneIcon.Mouse));
            }
            y += 312+gap;
            Finish(card,y+ui.Note(card,"Нажмите на действие, чтобы изменить его. Левый клик закреплён. Неизвестные назначения пропускаются.",inset,y,Inner));
        }

        private void Wheel()
        {
            var p = Profile;
            var card = Card();
            Heading(card,"Прокрутка HyperScroll",pad);
            int y = pad+20+gap;
            Segments(card,new[]{"С отсечками","Свободная"},p.FreeSpin ? 1 : 0,y,i =>
            {
                p.FreeSpin = i == 1;
                if (p.FreeSpin) p.Smart = false;
                Edit(); Rebuild();
            });
            y += 42+gap;
            y += ui.Note(card,p.FreeSpin ? "Колесо продолжает вращаться по инерции." :
                "Каждый шаг колеса ощущается отдельно.",inset,y,Inner);
            y = Rule(card,y+gap);
            Heading(card,"Smart-Reel",y);
            int lines = ui.Note(card,p.FreeSpin ? "Доступно в режиме с отсечками." :
                "При быстрой прокрутке колесо переходит на свободный ход.",inset,y+20,Inner-41);
            Toggle(card,"","Smart-Reel",y+lines/2,p.Smart,v => p.Smart=v,!p.FreeSpin);
            y = Rule(card,y+20+lines+gap);
            Heading(card,"Ускорение прокрутки",y);
            lines = ui.Note(card,"Быстрый поворот прокручивает больше строк.",inset,y+20,Inner-41);
            Toggle(card,"","Ускорение прокрутки",y+lines/2,p.Acceleration,v => p.Acceleration=v);
            Finish(card,y+20+lines);
            bottom += CardGap;
            card = Card();
            Heading(card,"Наклоны колеса",pad);
            ui.Button(card,"Назначить кнопки →",RightEdge-145,pad,145,20,delegate { ClearResult(); tab=1; key=3; Rebuild(true); });
            Finish(card,pad+20);
        }

        private void Lighting()
        {
            var p = Profile;
            var card = Card();
            bool busy = WriteTask != null;
            bool enabled = Connected && Link == "2,4 ГГц" && !busy;
            int powerWidth = Math.Min(130,(Inner-110)/2);
            var title = ui.Label(card,"Подсветка",inset,pad,105,34,14,true);
            NocturneHelp.Bind(title,"Статичный цвет");
            NocturneHelp.Mark(title);
            ui.Button(card,"Включить",RightEdge-2*powerWidth-8,pad,powerWidth,34,
                () => SendSection(MouseLightAction.On),MouseStyle.Secondary).Enabled = enabled;
            ui.Button(card,"Выключить",RightEdge-powerWidth,pad,powerWidth,34,
                () => SendSection(MouseLightAction.Off),MouseStyle.Secondary).Enabled = enabled;
            int y = Rule(card,pad+34+gap);
            Heading(card,"Статичный цвет",y);
            ui.Button(card,"Для всех зон",RightEdge-112,y,112,20,delegate
            {
                for (int i=0;i<3;i++)
                {
                    p.Colors[i]=p.Colors[zone];
                    p.Brightness[i]=p.Brightness[zone];
                }
                Edit(); Rebuild();
            });
            y += 20+gap;
            Segments(card,BasiliskProfile.Zones,zone,y,i => { zone=i; Rebuild(); });
            y += 42+gap;
            int[] palette = NocturneColorDialog.Palette;
            int stride = Math.Min(36,(Inner-102)/8);
            for (int i=0;i<palette.Length;i++)
            {
                int rgb = palette[i];
                var swatch = ui.Button(card,"",inset+i*stride-1,y+1,28,28,delegate
                {
                    p.Colors[zone]=rgb; Edit(); Rebuild();
                },MouseStyle.Swatch,p.Colors[zone]==rgb);
                swatch.Value = rgb;
                swatch.AccessibleName = "#"+rgb.ToString("X6");
            }
            var picker = ui.Button(card,"",inset+stride*8,y,36,30,delegate
            {
                int? color = NocturneColorDialog.Pick(this,p.Colors[zone]);
                if (!color.HasValue) return;
                p.Colors[zone]=color.Value;
                Edit(); Rebuild();
            },MouseStyle.Picker);
            picker.Value = p.Colors[zone];
            picker.AccessibleName = "Свой цвет";
            ui.Label(card,"#"+picker.Value.ToString("X6"),inset+stride*8+46,y,Inner-stride*8-46,30,13,false,MouseUi.Muted);
            y = Rule(card,y+30+gap);
            Heading(card,"Яркость зоны",y);
            y += 20+gap;
            Range(card,"Яркость",0,100,1,p.Brightness[zone],y,v => { p.Brightness[zone]=v; preview.Relight(); },"%");
            y = Rule(card,y+22+gap);
            string hint = Link == "USB" ? "Для записи подсветки отключите кабель и используйте приёмник 2,4 ГГц." :
                busy ? "Проверяем подсветку трёх зон…" :
                "«Включить» применит яркость из профиля, «Выключить» погасит все зоны. Эффект на мыши сохранится.";
            int noteHeight = MessageArea(card,hint,y,Inner);
            y += noteHeight+gap;
            int button = Math.Min(190,(Inner-10)/2);
            ui.Button(card,"Применить цвета",inset,y,button,36,
                () => SendSection(MouseLightAction.Colors),MouseStyle.Primary).Enabled = enabled;
            ui.Button(card,"Включить спектр",inset+button+10,y,button,36,
                () => SendSection(MouseLightAction.Spectrum),MouseStyle.Secondary).Enabled = enabled;
            foreach (var action in card.Controls.OfType<MouseButton>())
                if (!action.Enabled) NocturneHelp.Bind(action,() => WriteHelp(action.Text,false));
            Finish(card,y+36);
        }

        private int MessageArea(Panel card,string hint,int y,int w)
        {
            writeHint = ui.Put(card,new Panel { BackColor=MouseUi.Card },inset,y,w,1);
            int noteHeight = ui.Note(writeHint,hint,0,0,w);
            writeHint.Height = ui.S(noteHeight);
            if (writeResult != null)
            {
                writeHint.Visible = false;
                writeNote = ui.Put(card,new Panel { BackColor=MouseUi.Card },inset,y,w,1);
                int lines = ui.Note(writeNote,writeResult,0,0,w,writeFailed ? MouseUi.C(0xffcf80) : MouseUi.Green);
                noteHeight = Math.Max(noteHeight,lines);
                writeNote.Height = ui.S(noteHeight);
            }
            return noteHeight;
        }

        private static HelpTopic LockedClick()
        {
            return HelpTopics.Locked("Левый клик","Основная кнопка закреплена, чтобы мышью всегда можно было управлять.",
                "Для переназначения выберите другую кнопку.");
        }

        private HelpTopic WriteHelp(string action, bool locked)
        {
            if (locked) return LockedClick();
            if (WriteTask != null) return new HelpTopic("Проверка записи","Программа сверяет параметры с ответом мыши.",
                "Дождитесь окончания проверки.",NocturneIcon.Clock);
            if (Paused) return HelpTopics.Locked(action,"Пока запущен Razer Synapse, управление мышью приостановлено.",
                "Закройте Synapse и дождитесь появления заряда мыши.");
            if (!Connected) return HelpTopics.Locked(action,"Нет связи с мышью. Изменения можно сохранить в локальном профиле.",
                "Включите мышь и подключите её через приёмник 2,4 ГГц.");
            if (Link != "2,4 ГГц") return HelpTopics.Locked(action,"По кабелю USB доступно только чтение настроек.",
                "Отключите кабель и подключите мышь через приёмник 2,4 ГГц.");
            return HelpTopics.Get(action);
        }

        private void ApplyBar()
        {
            var section = (MouseSection)tab;
            bool busy = WriteTask != null;
            bool locked = section == MouseSection.Buttons && key == 0;
            string detail = section == MouseSection.Sensor ? "Ступени DPI, оси и частота опроса" :
                section == MouseSection.Wheel ? "Прокрутка, Smart-Reel и ускорение" :
                section == MouseSection.Power ? "Таймер сна и порог энергосбережения" :
                locked ? "Левый клик закреплён" : "Только кнопка №" + (key+1) + " · " + BasiliskProfile.Buttons[key];
            if (section == MouseSection.Buttons && key == 10)
                detail = "№11 · Профиль на дне. Избегайте частых переназначений.";
            if (Link == "USB") detail = "Для записи отключите кабель и используйте приёмник 2,4 ГГц.";
            var card = Card();
            int button = 149;
            int lines = MessageArea(card,detail,10,Inner-button-10);
            int h = Math.Max(36,lines);
            if (lines < h)
            {
                writeHint.Top = ui.S(10+(h-lines)/2);
                if (writeResult != null) writeNote.Top = writeHint.Top;
            }
            var apply = ui.Button(card,busy ? "Проверка…" : "Применить к мыши",RightEdge-button,10+(h-36)/2,button,36,
                () => SendSection(),MouseStyle.Primary);
            NocturneHelp.Bind(apply,() => WriteHelp("Применить к мыши",locked));
            apply.Enabled = Connected && Link=="2,4 ГГц" && !locked && !busy;
            card.Height = ui.S(h+20);
            bottom += h+20+CardGap;
        }

        private async void SendSection(MouseLightAction action = MouseLightAction.Colors)
        {
            if (WriteTask != null || !Connected || Link != "2,4 ГГц" || loadError != null) return;
            var section = (MouseSection)tab;
            var draft = data.Copy();
            ClearResult();
            content.Enabled = false;
            WriteTask = WriteToMouse(draft,section,key,action);
            Rebuild();
            await WriteTask;
            WriteTask = null;
            if (IsDisposed || Disposing) return;
            content.Enabled = true;
            Rebuild();
        }

        private async Task WriteToMouse(BasiliskProfiles draft,MouseSection section,int button,MouseLightAction action)
        {
            try
            {
                bool light = section == MouseSection.Lighting;
                byte slot = await Task.Run(() => light ?
                    BasiliskCharge.ApplyLighting(draft.Current.Colors,draft.Current.Brightness,action) :
                    BasiliskCharge.ApplyControls(draft,section,button));
                writeFailed = false;
                string detail = light ? LightingResult(action,draft.Current.Brightness) :
                    section == MouseSection.Buttons ? "Кнопка №" + (button+1) + " проверена" :
                    section == MouseSection.Sensor ? "DPI и частота проверены" :
                    section == MouseSection.Power ? "Питание проверено" : "Колесо проверено";
                writeResult = "Слот " + slot + " · " + detail;
            }
            catch (Exception error)
            {
                writeFailed = true;
                writeResult = error.Message;
            }
        }

        private static string LightingResult(MouseLightAction action, int[] brightness)
        {
            if (action == MouseLightAction.Off) return "Подсветка выключена во всех зонах.";
            bool dark = brightness.All(n => n == 0);
            if (action == MouseLightAction.On)
                return dark ? "Подсветка включена на 33%. В профиле все зоны на нуле." :
                    "Яркость зон установлена на " + String.Join(" / ",brightness.Select(n => n+"%")) + ". Эффект сохранён.";
            string effect = action == MouseLightAction.Spectrum ? "Спектр" : "Статичный цвет";
            return effect + (dark ? ". Яркость всех зон 0%. Нажмите «Включить»." : ". Все три зоны проверены.");
        }

        private void Power()
        {
            var card = Card();
            Heading(card,"Спящий режим",pad);
            ui.Label(card,"Без движения",RightEdge-105,pad,105,20,13,false,MouseUi.Muted,true);
            int y = pad+20+gap;
            Range(card,"Таймер сна",1,15,1,data.Minutes,y,v => data.Minutes=v," мин");
            y = Rule(card,y+22+gap);
            Heading(card,"Порог энергосбережения",y);
            y += 20+gap;
            Range(card,"Порог",5,30,1,data.Threshold,y,v => data.Threshold=v,"%");
            y += 22+gap;
            Finish(card,y+ui.Note(card,"Параметры питания общие для всех профилей. Перед применением разбудите мышь движением.",inset,y,Inner));
            bottom += CardGap;
            card = Card();
            Heading(card,"Подключение",pad);
            ui.Label(card,Link,RightEdge-130,pad,130,20,13,false,MouseUi.Muted,true);
            y = pad+20+gap;
            string detail = Connected ? (Link=="USB" ? "USB-кабель · 1532:00AA" : "Комплектный приёмник · 1532:00AB")
                : Paused ? "Опрос приостановлен." : status == null || status.Detail == Link ? "Показаний нет." : status.Detail;
            Finish(card,y+ui.Note(card,detail,inset,y,Inner));
        }

        private void BeginTransfer()
        {
            using (var dialog = new BasiliskImportDialog(data,FindForm(),ui.Scale))
            {
                if (dialog.ShowDialog(FindForm()) != DialogResult.OK) return;
                Edit();
                Rebuild(true);
            }
        }
    }
}
