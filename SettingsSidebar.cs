using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Windows.Forms;

namespace BarracudaOverlay
{
    // One navigation tree. Each node has a stable target even while filtering.
    internal sealed class SettingsSidebar : Panel
    {
        private readonly Func<int,int> s;
        private readonly NocturneResponsiveScrollPanel tree = new NocturneResponsiveScrollPanel { AutoScroll=true };
        private readonly Panel searchBar = new Panel();
        internal readonly TextBox Search = new TextBox { BorderStyle=BorderStyle.None, AccessibleName="Поиск настроек",
            BackColor=Color.FromArgb(28,33,39), ForeColor=NocturneTheme.Ink, MaxLength=100 };
        private readonly Label hint = new NocturneSettingsLabel { Text="Поиск настроек", ForeColor=NocturneTheme.Muted,
            BackColor=Color.FromArgb(28,33,39), TextAlign=ContentAlignment.MiddleLeft };
        private readonly Label empty = new NocturneSettingsLabel { Text="Ничего не найдено", ForeColor=NocturneTheme.Muted };
        private readonly Label devices = new NocturneSettingsLabel { Text="УСТРОЙСТВА", ForeColor=NocturneTheme.Muted, TextAlign=ContentAlignment.MiddleLeft };
        private readonly NocturneSettingsNavButton app = new NocturneSettingsNavButton {Text="ПРИЛОЖЕНИЕ", Category=true};
        private readonly NocturneSettingsNavButton headset = new NocturneSettingsNavButton {Text="Гарнитура", Icon=NocturneIcon.Headset, Model="Barracuda X Chroma"};
        private readonly NocturneSettingsNavButton help = new NocturneSettingsNavButton {Text="Справка", Icon=NocturneIcon.Info};
        private readonly NocturneSettingsNavButton mouse, updates;
        private readonly NocturneSettingsNavButton[] general;
        private readonly List<NocturneSettingsNavButton> mouseItems=new List<NocturneSettingsNavButton>();
        private readonly List<NocturneSettingsNavButton> audioItems=new List<NocturneSettingsNavButton>();
        private readonly Label version;
        private readonly Control history;
        private readonly Timer timer=new Timer { Interval=1500 };
        internal Action<int> MouseSelected;
        internal Action<int,Control> HeadsetSelected;
        internal Func<BatteryStatus> HeadsetStatus;
        internal Action HelpSelected;
        private int expanded,selectedMouse;
        private bool customFold,showApp=true,layingOut;
        private string Filter { get { return Search.Text.Trim(); } }

        internal SettingsSidebar(Func<int,int> scale, NocturneSettingsNavButton[] general,
            NocturneSettingsNavButton mouse,NocturneSettingsNavButton lighting,
            NocturneSettingsNavButton updates,Label version,Control history)
        {
            s=scale; this.general=general; this.mouse=mouse;
            this.updates=updates; this.version=version; this.history=history;
            BackColor=tree.BackColor=Color.FromArgb(22,24,29);
            searchBar.BackColor=BackColor;
            Controls.Add(searchBar);
            searchBar.Controls.Add(Search);
            searchBar.Controls.Add(hint);
            hint.Click+=delegate { FocusSearch(); };
            searchBar.Click+=delegate { if(Search.TextLength>0)Search.Clear();FocusSearch(); };
            searchBar.Paint+=PaintSearch;
            Search.TextChanged+=delegate { LayoutItems(true); };
            Search.GotFocus+=delegate { RefreshHint(); };
            Search.LostFocus+=delegate { RefreshHint(); };
            Controls.Add(tree);
            Add(app);
            NocturneHelp.Bind(app,()=>new HelpTopic("Приложение","Оверлей, трей, анимации и сочетания клавиш.","Нажмите, чтобы свернуть или раскрыть список."));
            app.Click+=delegate {
                showApp=Filter.Length>0 || !app.Expanded;
                customFold=true;
                Search.Clear(); LayoutItems(true);
            };
            foreach(var item in general) Add(item);
            tree.Controls.Add(devices);
            mouse.Model="Basilisk V3 Pro";
            NocturneHelp.Bind(mouse,()=>new HelpTopic("Мышь","Кнопки, сенсор, колесо, подсветка, питание и управление профилями.","Нажмите для перехода к настройкам Basilisk."));
            Add(mouse);
            mouse.Click+=delegate {
                bool opening=expanded!=1 || Filter.Length>0;
                expanded=opening ? 1 : 0;
                Search.Clear();
                if(opening && MouseSelected!=null) MouseSelected(selectedMouse);
                LayoutItems(false);
                Reveal(mouse);
            };
            string[] sections={"Кнопки","Сенсор и DPI","Колесо","Подсветка","Питание","Профили","Макросы","Память мыши","Диагностика"};
            var icons=new[]{NocturneIcon.Mouse,NocturneIcon.Move,NocturneIcon.Replay,NocturneIcon.Star,NocturneIcon.Power,
                NocturneIcon.Copy,NocturneIcon.Keyboard,NocturneIcon.Tray,NocturneIcon.Settings};
            string[] tags={"назначения hypershift гипершифт на пк слой боковые","чувствительность дпи калибровка отрыв частота опроса ступени",
                "smart-reel вращение прокрутка ускорение","chroma яркость цвета эффекты зоны","экономия сон порог","приложения игры импорт экспорт synapse",
                "библиотека повторы","слоты резервная копия привязки","поддержка пробуждение проверка"};
            for(int i=0;i<sections.Length;i++)
            {
                int index=i;
                var item=new NocturneSettingsNavButton {Text=sections[i],Icon=icons[i],Tag=tags[i]};
                AddChild(item,mouse,mouseItems);
                item.Click+=delegate {
                    expanded=1; Search.Clear();
                    if(MouseSelected!=null) MouseSelected(index);
                    Reveal(item);
                };
            }
            Add(headset);
            NocturneHelp.Bind(headset,()=>new HelpTopic("Гарнитура","Настройки Barracuda X Chroma.","Нажмите, чтобы свернуть или раскрыть список."));
            headset.Click+=delegate {
                expanded=expanded==2 && Filter.Length==0 ? 0 : 2;
                Search.Clear(); LayoutItems(false);
                Reveal(headset);
                if(expanded==2 && audioItems.Count>0)Reveal(audioItems.Last());
            };
            string[] audio={"Громкость","Микрофон","Эквалайзер","Подсветка","Автовыключение","История заряда"};
            var aicons=new[]{NocturneIcon.Volume,NocturneIcon.Music,NocturneIcon.Equalizer,NocturneIcon.Star,NocturneIcon.Timer,NocturneIcon.Clock};
            for(int i=0;i<audio.Length;i++)
            {
                int index=i;
                var item=i==3 ? lighting : new NocturneSettingsNavButton {Text=audio[i],Icon=aicons[i]};
                if(item==null) continue;
                AddChild(item,headset,audioItems);
                if(index!=3) item.Click+=delegate {
                    expanded=2; Search.Clear(); LayoutItems(false); Reveal(item);
                    if(HeadsetSelected!=null) HeadsetSelected(index,item);
                };
            }
            tree.Controls.Add(empty);
            if(updates!=null) Controls.Add(updates);
            Controls.Add(help);
            NocturneHelp.Bind(help,()=>new HelpTopic("Справка","Поиск, навигация и работа с черновиком.","Откройте краткую инструкцию."));
            help.Click+=delegate { if(HelpSelected!=null) HelpSelected(); };
            Controls.Add(version); Controls.Add(history);
            version.Cursor=Cursors.Hand;
            version.Click+=delegate { using(var form=new NocturneChangelogDialog()) form.ShowDialog(FindForm()); };
            timer.Tick+=delegate { UpdateStatus(); };
            VisibleChanged+=delegate {timer.Enabled=Visible; if(Visible)UpdateStatus();};
            Resize+=delegate { LayoutItems(false); };
        }

        private void Add(NocturneSettingsNavButton item)
        {
            item.TabIndex=tree.Controls.Count;
            tree.Controls.Add(item);
        }

        private void AddChild(NocturneSettingsNavButton item,NocturneSettingsNavButton parent,
            List<NocturneSettingsNavButton> items)
        {
            item.Child=true;
            item.AccessibleName=parent.Text+" · "+item.Text+(item.IsBeta?" · бета":"");
            NocturneHelp.Bind(item,()=>new HelpTopic(parent.Text+" · "+item.Text,parent.Model,
                "Откройте раздел «"+item.Text+"»."));
            Add(item); items.Add(item);
        }

        private void UpdateStatus()
        {
            mouse.Reading=BasiliskCharge.Latest;
            headset.Reading=HeadsetStatus==null?null:HeadsetStatus();
            mouse.Invalidate();headset.Invalidate();
        }

        internal void MarkChanges(bool[] dirty)
        {
            for (int i=0;i<mouseItems.Count;i++)
                mouseItems[i].HasUpdate=dirty!=null && dirty[i];
        }

        internal void FocusSearch() { Search.Focus(); Search.SelectAll(); }
        private void RefreshHint()
        {
            hint.Visible=Search.TextLength==0 && !Search.Focused;
            if(hint.Visible)hint.BringToFront();
            searchBar.Invalidate();
        }

        private void PaintSearch(object sender,PaintEventArgs e)
        {
            var g=e.Graphics;
            g.SmoothingMode=SmoothingMode.AntiAlias;
            var bounds=new Rectangle(0,0,searchBar.Width-1,searchBar.Height-1);
            using(var background=new SolidBrush(Search.BackColor))
                NocturneTheme.FillRounded(g,background,bounds,s(10));
            using(var edge=new Pen(Search.Focused?NocturneTheme.Accent:Color.FromArgb(48,53,61)))
                NocturneTheme.DrawRounded(g,edge,bounds,s(10));
            int y=searchBar.Height/2;
            using(var pen=new Pen(NocturneTheme.Muted,Math.Max(1f,s(15)/10f)))
            {
                g.DrawEllipse(pen,s(11),y-s(7),s(11),s(11));
                g.DrawLine(pen,s(20),y+s(3),s(25),y+s(8));
            }
            using(var font=new Font("Segoe UI",s(11),GraphicsUnit.Pixel))
                TextRenderer.DrawText(g,Search.TextLength==0?"Ctrl K":"×",font,
                    new Rectangle(searchBar.Width-s(47),0,s(43),searchBar.Height),NocturneTheme.Muted,
                    TextFormatFlags.HorizontalCenter|TextFormatFlags.VerticalCenter);
        }

        internal void SelectPage(bool isMouse,bool isHeadset,int section)
        {
            if(isMouse){expanded=1;selectedMouse=section;}
            if(isHeadset)expanded=2;
            if(!isMouse && !isHeadset){expanded=0;customFold=false;}
            mouse.Selected=isMouse;
            headset.Selected=isHeadset;
            for(int i=0;i<mouseItems.Count;i++)mouseItems[i].Selected=isMouse && section==i;
            Search.Clear();
            LayoutItems(false);
        }

        internal void Reveal(Control target)
        {
            if(target!=null && target.Visible && target.Parent==tree)tree.ScrollControlIntoView(target);
        }

        private bool Matches(Control item,string prefix)
        {
            return (prefix+" "+item.Text+" "+item.Tag).IndexOf(Filter,StringComparison.OrdinalIgnoreCase)>=0;
        }

        private void Place(Control c,int x,int y,int width,int h,bool visible)
        {
            c.Visible=visible;
            if(visible)c.SetBounds(x,y,Math.Max(1,width),Math.Max(1,h));
        }

        internal void LayoutItems(bool reset)
        {
            if(layingOut || Width<40 || Height<90 || IsDisposed)return;
            layingOut=true;
            int scroll=reset?0:-tree.AutoScrollPosition.Y;
            tree.SuspendLayout();
            try
            {
                bool shortView=Height<s(820), narrow=Width<s(222), searching=Filter.Length>0;
                int margin=s(narrow?5:10),w=Width-margin*2;
                searchBar.SetBounds(margin,s(7),w,s(36));
                Search.SetBounds(s(32),(s(36)-Search.PreferredHeight)/2,w-s(78),Search.PreferredHeight);
                hint.SetBounds(s(32),0,w-s(73),s(36));
                RefreshHint();
                int row=s(shortView?31:35), header=s(shortView?51:58);
                int extra=Height-s(37);
                version.SetBounds(margin+s(8),extra,Math.Min(s(128),w-s(36)),s(30));
                history.SetBounds(Width-margin-s(33),extra,s(30),s(30));
                int end=extra;
                if(Matches(help,"")) {end-=row;Place(help,margin,end,w,row,true);}else help.Visible=false;
                if(updates!=null)
                {
                    bool show=Matches(updates,"новая версия");
                    if(show)end-=row;
                    Place(updates,margin,end,w,row,show);
                }
                tree.SetBounds(0,s(48),Width,Math.Max(1,end-s(54)));
                tree.AutoScrollPosition=Point.Empty;
                bool appOpen=searching || (customFold?showApp:Height>=s(730) || expanded==0);
                int indent=s(narrow?13:24);
                int y=0;
                var generalVisible=general.Where(c=>Matches(c,"Приложение")).ToArray();
                var mouseVisible=mouseItems.Where(c=>Matches(c,"Мышь Basilisk V3 Pro")).ToArray();
                var audioVisible=audioItems.Where(c=>Matches(c,"Гарнитура Barracuda X Chroma наушники звук")).ToArray();
                int needed=(generalVisible.Length>0?s(28)+(appOpen?generalVisible.Length*row:0):0)+
                    (mouseVisible.Length+audioVisible.Length>0?s(32):0)+
                    (mouseVisible.Length>0?header+s(5)+(expanded==1||searching?mouseVisible.Length*row:0):0)+
                    (audioVisible.Length>0?header+s(5)+(expanded==2||searching?audioVisible.Length*row:0):0);
                int avail=w-(needed>tree.Height?SystemInformation.VerticalScrollBarWidth:0);
                app.Expanded=appOpen;
                Place(app,margin,y,avail,s(28),generalVisible.Length>0);
                if(generalVisible.Length>0)y+=s(28);
                foreach(var item in general)
                {
                    bool show=appOpen && generalVisible.Contains(item);
                    Place(item,margin,y,avail,row,show);
                    if(show)y+=row;
                }
                bool hasDevices=mouseVisible.Length+audioVisible.Length>0;
                Place(devices,margin+s(9),y,avail-s(10),s(32),hasDevices);
                if(hasDevices)y+=s(32);
                for(int group=1;group<=2;group++)
                {
                    var parent=group==1?mouse:headset;
                    var visible=group==1?mouseVisible:audioVisible;
                    parent.Expanded=searching || expanded==group;
                    Place(parent,margin,y,avail,header,visible.Length>0);
                    if(visible.Length>0)y+=header+s(5);
                    foreach(var item in group==1?mouseItems:audioItems)
                    {
                        bool show=parent.Expanded && visible.Contains(item);
                        if(show)item.SetBranch(item!=visible[0],item!=visible[visible.Length-1]);
                        Place(item,margin+indent,y,avail-indent,row,show);
                        if(show)y+=row;
                    }
                }
                Place(empty,margin+s(8),0,avail-s(12),s(30),y==0&&!help.Visible&&(updates==null||!updates.Visible));
                tree.AutoScrollMinSize=new Size(0,y);
            }
            finally
            {
                tree.ResumeLayout(true);
                tree.AutoScrollPosition=new Point(0,scroll);
                tree.HideHorizontalScrollBar();
                layingOut=false;
            }
        }

        protected override bool ProcessCmdKey(ref Message msg,Keys key)
        {
            if(key==Keys.Escape && (Search.Focused||Search.TextLength>0))
            {
                Search.Clear(); SelectNextControl(Search,true,true,true,true);return true;
            }
            if(key==Keys.Up || key==Keys.Down || key==Keys.Enter)
            {
                var nodes=tree.Controls.OfType<NocturneSettingsNavButton>().Concat(new[]{updates,help})
                    .Where(c=>c!=null && c.Visible && c.Enabled).ToArray();
                var current=nodes.FirstOrDefault(c=>c.Focused);
                if(key==Keys.Enter)
                {
                    if(Search.Focused)current=nodes.FirstOrDefault(c=>c.Model==null && !c.Category);
                    if(current!=null)current.InvokeNavigation();
                    return true;
                }
                if(nodes.Length>0)
                {
                    int i=Array.IndexOf(nodes,current);
                    nodes[i<0?0:(i+(key==Keys.Up?-1:1)+nodes.Length)%nodes.Length].Focus();
                }
                return true;
            }
            return base.ProcessCmdKey(ref msg,key);
        }

        protected override void Dispose(bool disposing)
        {
            if(disposing)timer.Dispose();
            base.Dispose(disposing);
        }
    }
}
