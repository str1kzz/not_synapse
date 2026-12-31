using System;
using System.Drawing;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace BarracudaOverlay
{
    internal sealed partial class NocturneMousePage : NocturneResponsiveScrollPanel
    {
        private static readonly string[] Tabs = { "Сенсор и DPI", "Назначения кнопок", "Колесо", "Подсветка", "Питание",
            "Профили", "Макросы", "Память мыши", "Диагностика" };
        private readonly Func<int, int> scale;
        private readonly Action changed;
        private readonly Timer refresh = new Timer { Interval = 1000 };
        private readonly Panel content = new MousePanel(0, MouseUi.Page, Color.Empty);
        private BasiliskProfiles data;
        private readonly string loadError;
        private string saved;
        private bool savedChroma;
        private int tab, key = 7, zone;
        private bool pcLayer;
        internal event Action<int> SectionChanged;
        // The hardware command enum starts with Sensor. Navigation starts with Buttons.
        private static int SwapFirst(int section) { return section < 2 ? 1-section : section; }
        internal int CurrentSection { get { return SwapFirst(tab); } }
        internal void NavigateSection(int section)
        {
            if (section<0 || section>=Tabs.Length) throw new ArgumentOutOfRangeException("section");
            if (WriteTask!=null) return;
            ClearResult();
            if (tab==7 && section!=7) memorySnapshot=null;
            tab=SwapFirst(section);
            if (SectionChanged!=null) SectionChanged(section);
            Rebuild(true);
        }
        private int width, pad, inset, gap, rule, bottom;
        private bool small, compact, building;
        private MouseUi ui;
        private BatteryStatus status;
        private BasiliskPreview preview;
        internal Task WriteTask { get; private set; }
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
            data = BasiliskProfiles.LoadForApp(BasiliskProfiles.FileName, out loadError);
            saved = data.Serialize();
            savedChroma=data.UsesChroma;
            refresh.Tick += delegate { RefreshStatus(); ReadDeviceLighting(); };
            VisibleChanged += delegate
            {
                refresh.Enabled = Visible;
                if (Visible) { RefreshStatus(); ReadDeviceLighting(); }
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
                if (savedChroma!=data.UsesChroma) Rebuild();
                savedChroma=data.UsesChroma;
                HasChanges = false;
                ResetDraftHistory();
            }
            return error;
        }

        private void ClearResult()
        {
            if (SaveNotice!=null) SaveNotice=null;
        }

        private void Edit()
        {
            ClearResult();
            TrackDraft();
            HasChanges = saved != currentDraft || RequestedLightPower.HasValue;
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
                if (batteryGauge!=null && !batteryGauge.IsDisposed) batteryGauge.Invalidate();
                return;
            }
            if(WaitingForDevice && WriteTask==null) changed();
            memorySnapshot=null;
            DeviceLightOn=null;
            nextPowerRead=DateTime.MinValue;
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
            int windowHeight = (int)Math.Round(Height / factor) + 145;
            int usable=(int)Math.Floor((Width-SystemInformation.VerticalScrollBarWidth)/factor);
            int left=Math.Min(22,Math.Max(4,(usable-350)/2));
            int room=usable-2*left;
            int nextWidth=Math.Min(1200,Math.Max(330,room));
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
            content.SetBounds(ui.S(left + Math.Max(0,room-width)/2),ui.S(top),ui.S(width),
                Math.Max(ui.S(bottom),content.Controls.Cast<Control>().Select(c=>c.Bottom).DefaultIfEmpty().Max()));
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
                // NumericUpDown defers parsing until validation. Commit before losing focus
                // to a layout or link-status refresh while the old controls still exist.
                foreach (var number in editors) number.CommitText();
                editors.Clear();
                while (content.Controls.Count != 0) content.Controls[0].Dispose();
                small = width <= 480;
                inset = small ? 14 : 17;
                pad = compact ? 12 : inset;
                gap = compact ? 10 : small ? 12 : 13;
                rule = compact ? 10 : 13;
                status = BasiliskCharge.Latest;
                Device();
                if (loadError != null)
                {
                    var error = Card();
                    Finish(error,pad + ui.Note(error,loadError,inset,pad,Inner));
                }
                else
                {
                    if (tab==(int)MouseSection.Lighting || tab==8) ReadDeviceLighting();
                    switch (tab)
                    {
                        case 0: Columns(Sensor,SensorTools); break;
                        case 1: Buttons(); break;
                        case 2: Columns(Wheel,WheelActions); break;
                        case 3: Columns(LightingEffects,Lighting); break;
                        case 4: Columns(Power,Connection); break;
                        case 5: ProfilesPage(); break;
                        case 6: MacrosPage(); break;
                        case 7: MemoryPage(); break;
                        case 8: DiagnosticsPage(); break;
                    }
                }
            }
            finally { content.ResumeLayout(true); building = false; }
        }

        private MousePanel hero;
        private bool Connected { get { return status != null && status.Percent.HasValue; } }
        private bool Paused { get { return status != null && status.Detail.Contains("Synapse"); } }
        private string Link { get { return Connected ? status.Detail.Split('·')[0].Trim() : Paused ? "Synapse открыт" : "Нет связи"; } }

        private bool Receiver { get { return Connected && !Paused && Link=="2,4 ГГц" && WriteTask==null; } }
        private void Device()
        {
            int selectWidth=Math.Min(225,width/2-9);
            int selectX=width-selectWidth;
            int titleSize=width<438 ? 16 : small ? 19 : 23;
            ui.Label(content,Tabs[tab],1,0,selectX-4,32,titleSize,true);
            ui.Select(content,"Локальный профиль",data.Names,data.Selected,selectX,0,selectWidth,
                i=>{RequestedLightPower=null;data.Selected=i;Edit();Rebuild();},true).Enabled=loadError==null;
            hero=ui.Put(content,new MousePanel(0,MouseUi.Page,Color.Empty),0,36,width,23);
            NocturneHelp.Bind(hero,"Подключение");
            hero.Paint+=delegate(object sender,PaintEventArgs e)
            {
                if (width>=475)
                    MouseUi.TextAt(e.Graphics,"Basilisk V3 Pro",ui.Face(13,true),
                        new Rectangle(ui.S(2),0,ui.S(99),ui.S(19)),MouseUi.Muted);
                DrawStatus(e.Graphics,width>=475 ? 108 : 2,0);
                if (width>=620)
                    MouseUi.TextAt(e.Graphics,"Профиль на ПК",ui.Face(13),
                        new Rectangle(ui.S(selectX),0,ui.S(selectWidth),ui.S(19)),MouseUi.Muted,TextFormatFlags.Right);
            };
            bottom=compact ? 61 : 69;
            if (Link=="USB")
                bottom+=ui.Note(content,"По USB доступно только чтение. Для записи в мышь нужен приёмник 2,4 ГГц.",2,bottom,width-4,MouseUi.C(0xffcf80))+8;
            if (!Connected)
            {
                string message = Paused && data.UsesChroma && !data.UsesDirectFrames && tab==(int)MouseSection.Lighting ?
                    "Для Chroma оставьте Razer открытой и включите яркость Basilisk в Synapse." :
                    Paused ? "Закройте Synapse для чтения мыши." : "Подключите мышь по USB или через приёмник.";
                bottom+=ui.Note(content,message+" Сейчас доступен локальный профиль.",2,bottom,width-4,MouseUi.C(0xffcf80))+8;
            }
        }

        private void ManageProfiles()
        {
            if (loadError!=null || WriteTask!=null) return;
            using (var dialog=new BasiliskProfileDialog(data,ui.Scale))
            {
                if (dialog.ShowDialog(FindForm())!=DialogResult.OK) return;
                RequestedLightPower=null;
                data=dialog.Draft;
                Edit();
                Rebuild();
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
            var batteryColor = !Connected ? MouseUi.Muted : status.Charging ? MouseUi.C(0xffc167) :
                status.Percent<=15 ? MouseUi.C(0xff9688) : MouseUi.Green;
            MouseUi.Box(g,new Rectangle(bx,ui.S(y+4),ui.S(19),ui.S(12)),ui.S(3),Color.Transparent,batteryColor);
            using (var p = new Pen(batteryColor,ui.Scale))
            {
                g.DrawLine(p,bx+ui.S(21),ui.S(y+8),bx+ui.S(21),ui.S(y+11));
                if (Connected && status.Percent.Value>0)
                    using (var brush = new SolidBrush(batteryColor))
                        g.FillRectangle(brush,bx+ui.S(2),ui.S(y+6),Math.Max(1,ui.S(15*status.Percent.Value/100f)),ui.S(8));
            }
            string level = Connected ? status.Percent + "%" : "—";
            int levelX = bx+ui.S(25);
            MouseUi.TextAt(g,level,font,new Rectangle(levelX,ui.S(y),ui.S(72),ui.S(19)),text);
            if (Connected && status.Charging)
                MouseUi.TextAt(g,"⚡",font,new Rectangle(levelX+MouseUi.Measure(level,font),ui.S(y),ui.S(18),ui.S(19)),
                    MouseUi.C(0xff9d46));
        }

        private int Inner { get { return width-2*inset; } }
        private int RightEdge { get { return width-inset; } }
        private int CardGap { get { return compact ? 10 : 12; } }
        private MousePanel Card()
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
        private void Heading(Control parent,string text,int y,int reserve=85)
        {
            var title = ui.Label(parent,text,inset,y,Math.Min(Inner-reserve,210),20,14,true);
            if (text == "Smart-Reel") NocturneHelp.Bind(title,() => HelpTopics.Smart(Profile.FreeSpin));
            NocturneHelp.Mark(title);
        }
        private void Toggle(Control parent,string text,string name,int y,bool value,Action<bool> update,bool enabled = true)
        {
            int w = text.Length == 0 ? 31 : 150;
            var toggle = new MouseSwitch(ui) { Text=text,AccessibleName=name,Checked=value,
                Font=ui.Face(13),Enabled=enabled };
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

        private readonly System.Collections.Generic.List<MouseNumber> editors =
            new System.Collections.Generic.List<MouseNumber>();
        private void Range(Control parent,string name,int min,int max,int step,int value,int y,Action<int> change,string unit = null)
        {
            bool dpi = unit == null;
            int label = name == "DPI" ? 30 : 18;
            int track = inset + (dpi ? label + 6 : -2);
            int right = RightEdge - (dpi ? 117 : 55);
            var number = new MouseNumber { Minimum=min,Maximum=max,Increment=step,Value=value,
                AccessibleName=name,Font=ui.Face(),Visible=dpi,HideSpinner=true };
            editors.Add(number);
            ui.Put(parent,new BasiliskTrack(ui,number),track,y,right-13-track,dpi ? 35 : 22);
            if (dpi)
            {
                ui.Label(parent,name,inset,y,label,35,13,false,MouseUi.Muted);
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

        private void ToggleSingleStage()
        {
            Profile.ToggleSolo();
            Edit();
            Rebuild();
        }

        private void MoveStage(int delta)
        {
            var p=Profile;
            int next=p.Stage+delta;
            if (next<0 || next>=p.X.Length) return;
            foreach (var axis in new[]{p.X,p.Y})
            {
                int value=axis[p.Stage];
                axis[p.Stage]=axis[next];
                axis[next]=value;
            }
            p.SwapStageColors(p.Stage,next);
            p.SelectStage(next);
            Edit();
            Rebuild();
        }

        private void MouseProperties()
        {
            try
            {
                using (System.Diagnostics.Process.Start(System.IO.Path.Combine(Environment.SystemDirectory,"control.exe"),
                    "/name Microsoft.Mouse")) { }
            }
            catch (System.ComponentModel.Win32Exception error)
            {
                MessageBox.Show(FindForm(),error.Message,"Свойства мыши Windows",MessageBoxButtons.OK,MessageBoxIcon.Warning);
            }
        }

        private bool dual;
        private void Columns(Action first,Action second)
        {
            if (width<800) { first(); second(); return; }
            int full=width,top=bottom;
            dual=true;
            try
            {
                width=(full-CardGap)/2;
                first();
                int leftBottom=bottom;
                int right=width+CardGap;
                int count=content.Controls.Count;
                bottom=top;
                width=full-right;
                second();
                for (int i=count;i<content.Controls.Count;i++) content.Controls[i].Left+=ui.S(full)-ui.S(width);
                bottom=Math.Max(bottom,leftBottom);
            }
            finally { width=full; dual=false; }
        }

        private void Sensor()
        {
            var p = Profile;
            Panel card = Card();
            Heading(card,"Ступени DPI",pad,158);
            Toggle(card,"Раздельно X и Y","Раздельно X и Y",pad,p.Split,split =>
            {
                p.SetSplit(split);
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
                    delegate { p.SelectStage(index); Edit(); Rebuild(); },MouseStyle.Step,i==p.Stage,small ? 13 : 14);
                stage.Value = p.StageColor(i);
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
            var stageOptions=ui.Button(card,Inner<345 ? "Ступени…" : "Ступени DPI…",inset,y,Inner-232,36,delegate {
                if (BasiliskStageDialog.Edit(this,p,ui.Scale)) { Edit(); Rebuild(); }
            },MouseStyle.Secondary,false,13);
            NocturneHelp.Bind(stageOptions,()=>new HelpTopic("Ступени DPI","Цвета и видимость ступеней на компьютере.",
                "В мышь передаются только видимые значения DPI.",NocturneIcon.Mouse));
            for (int delta=-1;delta<=1;delta+=2)
            {
                int shift=delta;
                var move=ui.Button(card,shift<0 ? "←" : "→",RightEdge-(shift<0 ? 226 : 192),y,30,36,
                    ()=>MoveStage(shift),MouseStyle.Secondary,false,16);
                move.AccessibleName="Переместить ступень "+(shift<0 ? "влево" : "вправо");
                move.Enabled=p.Stage+shift>=0 && p.Stage+shift<p.X.Length;
                NocturneHelp.Bind(move,()=>new HelpTopic(move.AccessibleName,"Меняет порядок ступеней в профиле.",
                    "Значения X и Y перемещаются вместе. Выбранная ступень остаётся активной.",NocturneIcon.Mouse));
            }
            bool single=p.HasHiddenStages && p.X.Length==1;
            var toggle=ui.Button(card,single ? "Вернуть" : "Одна",RightEdge-156,y,68,36,ToggleSingleStage,MouseStyle.Secondary);
            toggle.Enabled=single || (!p.HasHiddenStages && p.X.Length>1);
            toggle.AccessibleName=single ? "Вернуть ступени DPI" : "Оставить текущую ступень DPI";
            NocturneHelp.Bind(toggle,()=>new HelpTopic(toggle.AccessibleName,
                "Скрытые ступени остаются в профиле на ПК.",
                "Чтобы изменить видимость отдельных ступеней, откройте «Ступени DPI…».",NocturneIcon.Mouse));
            var count=ui.Select(card,"Число ступеней",new[]{"1 из 5","2 из 5","3 из 5","4 из 5","5 из 5"},
                p.X.Length-1,RightEdge-82,y,82,i => { p.ShowStageCount(i+1); Edit(); Rebuild(); });
            NocturneHelp.Bind(count,()=>new HelpTopic("Число ступеней","Показывает первые ступени в выбранном количестве.",
                "Остальные ступени скрываются. Обе оси и цвета остаются в профиле."));
            Finish(card,y+36);
            bottom += CardGap;
            var poll = Card();
            Heading(poll,"Частота опроса",pad);
            ui.Label(poll,(1000/data.Rate)+" мс",RightEdge-70,pad,70,20,13,false,MouseUi.Muted,true);
            Segments(poll,BasiliskProfiles.Rates.Select(rate => rate+" Гц").ToArray(),
                Array.IndexOf(BasiliskProfiles.Rates,data.Rate),pad+20+gap,
                i => { data.Rate = BasiliskProfiles.Rates[i]; Edit(); Rebuild(); });
            Finish(poll,pad+20+gap+42+gap+ui.Note(poll,"Для всей мыши · частота одинакова во всех профилях.",inset,pad+20+gap+42+gap,Inner));
        }

        private void SensorTools()
        {
            if (dual)
            {
                ToolCard("Калибровка сенсора","Высота отслеживания, отрыв и приземление. Изменения подтверждаются отдельно.",
                    "Калибровка…",Calibrate,Receiver);
                ToolCard("Проверка DPI","Измерение необязательно. Настроить чувствительность можно без него.",
                    "К диагностике →",()=>NavigateSection(8));
                ToolCard("Параметры указателя","Настройки Windows влияют на все профили.",
                    "Свойства мыши Windows ↗",MouseProperties);
                return;
            }
            bottom+=CardGap;
            bool wrap=width<464;
            int half=(width-(wrap ? 8 : 234))/2;
            var measure=ui.Button(content,"Диагностика →",0,bottom,half,35,()=>NavigateSection(8),MouseStyle.Secondary);
            NocturneHelp.Bind(measure,()=>new HelpTopic("Измерить DPI",
                "Необязательная проверка по листу А4, карте или линейке. Настройки не изменятся.",
                "Если мышь не отвечает, укажите ориентиры вручную. Ноль отключает сравнение.",NocturneIcon.Mouse));
            int systemX=wrap ? 0 : half*2+16;
            var windows=ui.Button(content,"Свойства мыши Windows ↗",systemX,bottom+(wrap ? 43 : 0),
                width-systemX,35,MouseProperties,MouseStyle.Secondary);
            NocturneHelp.Bind(windows,()=>new HelpTopic("Свойства мыши Windows",
                "Открывает системные параметры указателя, кнопок и прокрутки.",
                "Эти параметры Windows действуют для всех профилей.",NocturneIcon.Mouse));
            var calibration=ui.Button(content,"Калибровка…",half+8,bottom,half,35,Calibrate,MouseStyle.Secondary);
            calibration.Enabled=Connected && !Paused && Link=="2,4 ГГц" && WriteTask==null;
            NocturneHelp.Bind(calibration,()=>calibration.Enabled
                ? new HelpTopic("Калибровка","Настраивает высоту отрыва и приземления Basilisk.",
                    "Запись в мышь подтверждается отдельно от профиля на ПК.",NocturneIcon.Mouse)
                : HelpTopics.Locked("Калибровка",WriteTask!=null ? "Идёт запись в мышь." :
                    Paused ? "Управление приостановлено, пока открыт Synapse." : "Нужен приёмник 2,4 ГГц.",
                    "Закройте Synapse, отключите кабель и дождитесь появления заряда мыши."));
            bottom+=wrap ? 78 : 35;
        }
        private void Calibrate()
        {
            if (!Receiver) return;
            BasiliskCalibrationDialog.Open(this,ui.Scale,task=>WriteTask=task);
            Rebuild();
        }
        private static string Format(int n) { return n.ToString("#,0",System.Globalization.CultureInfo.GetCultureInfo("ru-RU")); }

        private void Wheel()
        {
            var p = Profile;
            var card = Card();
            Heading(card,"Прокрутка HyperScroll",pad);
            int y = pad+20+gap;
            Segments(card,new[]{"С отсечками","Свободная"},p.FreeSpin ? 1 : 0,y,i =>
            {
                p.SetSpin(i==1);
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
        }
        private void WheelActions()
        {
            if (!dual) bottom+=CardGap;
            var card=Card();
            Heading(card,dual ? "Назначения колеса" : "Кнопки колеса",pad,dual ? 85 : 153);
            if (dual)
            {
                int y=pad+28;
                foreach (int i in new[]{2,3,4,5,11,12})
                {
                    int index=i;
                    var row=ui.Button(card,BasiliskProfile.Buttons[i],inset,y,Inner,38,delegate {
                        key=index; pcLayer=false; NavigateSection(0);
                    },MouseStyle.Mapping);
                    row.Value=i+1;
                    var local=Profile.Local(i);
                    row.MappingAction=local==null ? BasiliskActions.Name(Profile.Bindings[i]) : "ПК · "+local.Title;
                    NocturneHelp.Bind(row,"Назначить кнопки →");
                    y+=39;
                }
                Finish(card,y);
                return;
            }
            ui.Button(card,"Назначить кнопки →",RightEdge-145,pad,145,20,delegate { key=3; pcLayer=false; NavigateSection(0); });
            Finish(card,pad+20);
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

        private bool measuring;
        private async void MeasureDpi()
        {
            if (measuring) return;
            measuring=true;
            var owner=FindForm();
            try
            {
                int[] dpi=null;
                if (!Paused && WriteTask==null)
                {
                    try { dpi=await Task.Run(()=>BasiliskCharge.DpiReference()); }
                    catch (System.IO.IOException) { }
                    catch (System.ComponentModel.Win32Exception) { }
                }
                if (!IsDisposed && Visible && owner!=null && !owner.IsDisposed && owner.Enabled &&
                    (tab==(int)MouseSection.Sensor || tab==8))
                    BasiliskDpiMeter.Open(owner,ui.Scale,dpi==null ? 0 : dpi[0],dpi==null ? 0 : dpi[1]);
            }
            finally { measuring=false; }
        }

        private void BeginTransfer()
        {
            if (!Connected || Paused || WriteTask!=null) return;
            using (var dialog = new BasiliskImportDialog(data,FindForm(),ui.Scale))
            {
                if (dialog.ShowDialog(FindForm()) != DialogResult.OK) return;
                Edit();
                Rebuild(true);
            }
        }
    }
}
