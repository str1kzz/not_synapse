using System;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace BarracudaOverlay
{
    internal sealed class HeadsetProfileDialog : Form
    {
        private readonly HeadsetProfileEditor editor;
        internal HeadsetProfileDialog(HeadsetSnapshot current,Action<HeadsetSnapshot> apply,HeadsetProfileStore store,float scale)
        {
            AutoScaleMode=AutoScaleMode.None;
            FormBorderStyle=FormBorderStyle.None;
            editor=new HeadsetProfileEditor(current,value=>{Close();apply(value);},store,scale,826,Close);
            ClientSize=editor.Size;
            Controls.Add(editor);
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if(e.CloseReason==CloseReason.UserClosing && !editor.CanLeave()) e.Cancel=true;
            base.OnFormClosing(e);
        }

        internal static void SetMode(HeadsetSnapshot data,int? mode) {HeadsetProfileEditor.SetMode(data,mode);}
    }

    // Shared controls are hosted directly by the settings panel. The separate form is a harness
    // for the original profile checks and is never constructed by the settings page.
    internal sealed class HeadsetProfileEditor : Panel
    {
        private readonly bool embedded;
        private readonly bool preview;
        private readonly int content;
        internal bool HasChanges {get {return dirty;}}
        internal int Tab {get {return tab;}}
        internal void BeforeResize() {CommitNumbers();}
        private readonly HeadsetProfileStore store;
        private readonly HeadsetSnapshot initial;
        private readonly Action<HeadsetSnapshot> apply;
        private readonly MouseUi ui;
        private readonly ListBox list;
        private readonly TextBox name;
        private readonly Label status;
        private readonly MousePanel page;
        private readonly MouseButton[] tabs=new MouseButton[4];
        private readonly MouseButton duplicate,remove,export,review;
        private bool updating,dirty;
        private int tab;
        private HeadsetProfile Profile { get {return store.Current;} }
        private HeadsetSnapshot Draft {get {return Profile.Settings;}}

        internal HeadsetProfileEditor(HeadsetSnapshot current,Action<HeadsetSnapshot> apply,HeadsetProfileStore source,
            float scale,int width,Action close=null,int selectedTab=0,bool modified=false,string editedName=null,bool preview=false)
        {
            initial=current;
            this.apply=apply;
            this.preview=preview;
            store=source;
            tab=selectedTab;
            dirty=modified;
            embedded=close==null;
            ui=new MouseUi(scale);
            BackColor=MouseUi.Page;
            DoubleBuffered=true;
            Text=AccessibleName="Профили Barracuda X Chroma";
            bool columns=width>=804;
            int x=columns?260:16;
            int y=columns?64:244;
            int w=width-x-(columns?20:16);
            content=w-36;
            int itemWidth=columns?218:(width-42)/2;
            int right=columns?20:26+itemWidth;
            int top=columns?324:62;
            int inset=columns?20:16;
            ui.Label(this,embedded?"Профили":"Профили гарнитуры",inset,14,244,36,embedded?26:21,true);
            if(!embedded && width>=630) ui.Label(this,"Barracuda X Chroma",266,16,width-340,29,14,true,MouseUi.Green);
            if(!embedded) ui.Button(this,"×",772,12,34,34,close,MouseStyle.Close,false,21).AccessibleName="Закрыть";
            list=ui.Put(this,new HeadsetListBox {
                IntegralHeight=false, AccessibleName="Профили на ПК", Font=ui.Face(),
                BorderStyle=BorderStyle.None, BackColor=MouseUi.Inset, ForeColor=MouseUi.Ink,
                DrawMode=DrawMode.OwnerDrawFixed, ItemHeight=ui.S(36)
            },inset,62,itemWidth,columns?251:160);
            list.DrawItem+=DrawRow;
            int half=(itemWidth-8)/2;
            Side("Новый",right,top,half,()=>Change(()=>store.Add(new HeadsetSnapshot(),"Новый профиль")));
            duplicate=Side("Копия",right+half+8,top,half,()=>Change(()=>store.Add(Draft,Profile.Name)));
            Side("Импорт…",right,top+42,half,Import);
            export=Side("Экспорт…",right+half+8,top+42,half,Export);
            ui.Button(this,"Из текущего снимка",right,top+84,itemWidth,34,()=>Change(()=>store.Add(initial,"Текущие параметры")),
                MouseStyle.Secondary).Enabled=current!=null;
            remove=ui.Button(this,"Удалить профиль",right,top+126,itemWidth,34,DeleteProfile,MouseStyle.Secondary);
            ui.Label(this,"Имя",x,y,55,26,14,true);
            name=ui.Put(this,new TextBox {
                Font=ui.Face(15), ForeColor=MouseUi.Ink, BackColor=MouseUi.Inset,
                MaxLength=HeadsetProfileStore.NameLimit, BorderStyle=BorderStyle.FixedSingle, AccessibleName="Имя профиля"
            },x+56,y,w-56,28);
            name.TextChanged+=delegate { if (!updating) Edited(); };
            name.Leave+=delegate {if (!updating && CommitName()) list.Invalidate();};
            var titles=new[]{"Звук и голос","Эквалайзер","Свет и сон","Игра"};
            int count=w<466?2:4;
            int step=(w+6)/count;
            for(int i=0;i<tabs.Length;i++)
            {
                int index=i;
                tabs[i]=ui.Button(this,titles[i],x+i%count*step,y+42+i/count*37,step-6,34,delegate {
                    CommitNumbers();
                    tab=index;
                    BuildPage();
                },MouseStyle.Tab);
            }
            int pageY=y+89+(count==2?37:0);
            int cardHeight=content<510?388:331;
            page=ui.Put(this,new MousePanel(ui.S(12),MouseUi.Card,MouseUi.Line),x,pageY,w,cardHeight);
            int footer=pageY+cardHeight+5;
            status=ui.Put(this,new Label {Font=ui.Face(13),TextAlign=ContentAlignment.MiddleLeft,
                UseMnemonic=false,BackColor=MouseUi.Page},inset,footer,width-inset*2,embedded?61:32);
            footer+=embedded?63:41;
            if(!embedded) ui.Button(this,"Закрыть",368,footer,112,37,close,MouseStyle.Secondary);
            ui.Button(this,"Сохранить на ПК",width-inset-316,footer,157,37,delegate {SaveDraft();},MouseStyle.Secondary);
            review=ui.Button(this,"Сверить…",width-inset-149,footer,149,37,Apply,MouseStyle.Primary);
            Size=new Size(ui.S(width),ui.S(footer+56));
            list.SelectedIndexChanged+=delegate {
                if(updating || list.SelectedIndex<0) return;
                CommitNumbers();
                if(!CommitName())
                {
                    updating=true;
                    list.SelectedIndex=store.Selected;
                    updating=false;
                    return;
                }
                store.Selected=list.SelectedIndex;
                RefreshSelection();
            };
            if(Profile==null && !modified) store.Add(current??new HeadsetSnapshot(),current==null?"Новый профиль":"Текущие параметры");
            RefreshSelection();
            if(editedName!=null) name.Text=editedName;
            if(dirty) Edited();
            else Tell("Сохранение меняет профили на ПК. Для выбора параметров перед применением нажмите «Сверить…».");
        }

        internal string EditedName { get {return name.Text;} }
        private MouseButton Side(string text,int x,int y,int width,Action action)
        {
            return ui.Button(this,text,x,y,width,34,action,MouseStyle.Secondary);
        }

        private void DrawRow(object sender,DrawItemEventArgs e)
        {
            if(e.Index<0 || e.Index>=store.Profiles.Count) return;
            var p=store.Profiles[e.Index];
            bool active=(e.State & DrawItemState.Selected)!=0;
            using(var bg=new SolidBrush(active?MouseUi.C(0x26361e):MouseUi.Inset)) e.Graphics.FillRectangle(bg,e.Bounds);
            var area=Rectangle.Inflate(e.Bounds,-ui.S(10),0);
            if(p.Automatic!=0)
            {
                NocturneIcons.Draw(e.Graphics,NocturneIcon.Game,new RectangleF(area.Right-ui.S(18),area.Top+ui.S(9),ui.S(18),ui.S(18)),MouseUi.Green);
                area.Width-=ui.S(26);
            }
            MouseUi.TextAt(e.Graphics,p.Name,ui.Face(14,active),area,active?MouseUi.Green:MouseUi.Ink,TextFormatFlags.EndEllipsis);
        }

        private void RefreshSelection()
        {
            updating=true;
            list.BeginUpdate();
            list.Items.Clear();
            list.Items.AddRange(store.Profiles.Select(p=>p.Name).ToArray());
            list.SelectedIndex=Profile==null?-1:store.Selected;
            list.EndUpdate();
            name.Text=Profile==null?"":Profile.Name;
            name.Enabled=duplicate.Enabled=remove.Enabled=export.Enabled=Profile!=null;
            updating=false;
            BuildPage();
        }

        private void BuildPage()
        {
            page.SuspendLayout();
            try
            {
                while(page.Controls.Count>0) page.Controls[0].Dispose();
                for(int i=0;i<tabs.Length;i++) {tabs[i].Enabled=Profile!=null;tabs[i].SetSelected(i==tab);}
                review.Enabled=Profile!=null && apply!=null;
                if(Profile==null) {ui.Note(page,"Добавьте новый профиль или импортируйте .synapse4, .bhead либо .bprofile.",18,22,content);return;}
                switch(tab)
                {
                    case 0: Sound();break;
                    case 1: Equalizer();break;
                    case 2: Power();break;
                    case 3: Game();break;
                }
            }
            finally {page.ResumeLayout(false);}
        }

        private void Tell(string text,bool error=false)
        {
            status.ForeColor=error?MouseUi.C(0xfbc379):MouseUi.Muted;
            status.Text=text;
            status.AccessibleDescription=text;
        }

        private void Edited()
        {
            dirty=true;
            if(Profile!=null) Profile.Automatic &= HeadsetProfile.Available(Draft);
            list.Invalidate();
            Tell("Есть изменения. Сохраните их на ПК или нажмите «Сверить…» для выбора параметров.");
        }

        private void CommitNumbers()
        {
            foreach(var input in page.Controls.OfType<MouseNumber>()) input.CommitText();
        }

        private bool CommitName()
        {
            if(Profile==null || name.Text==Profile.Name) return true;
            try
            {
                store.Rename(name.Text);
                updating=true;
                list.Items[store.Selected]=Profile.Name;
                name.Text=Profile.Name;
                return true;
            }
            catch(Exception e) {Tell(e.Message,true);return false;}
            finally {updating=false;}
        }

        private void Change(Action change)
        {
            CommitNumbers();
            if(!CommitName()) return;
            try {change();RefreshSelection();Edited();}
            catch(Exception e) {Tell(e.Message,true);}
        }

        private bool SaveDraft()
        {
            CommitNumbers();
            if(!CommitName()) return false;
            try {if(!preview) store.Save();dirty=false;Tell(preview?"Черновик сохранён в памяти.":"Профили сохранены на ПК.");return true;}
            catch(Exception e) {Tell("Не удалось сохранить. "+e.Message,true);return false;}
        }

        private void Apply()
        {
            if(Profile==null || apply==null || !SaveDraft()) return;
            var selected=HeadsetProfile.Copy(Draft);
            apply(selected);
        }

        private void Import()
        {
            using(var dialog=new OpenFileDialog { Filter="Профиль или снимок Barracuda|*.bprofile;*.bhead;*.synapse4",
                Title="Добавить профиль Barracuda", CheckFileExists=true })
            {
                if(dialog.ShowDialog(this)!=DialogResult.OK) return;
                bool ok=false;
                Change(delegate {store.Import(dialog.FileName);ok=true;});
                if(ok && dialog.FileName.EndsWith(".synapse4",StringComparison.OrdinalIgnoreCase))
                    Tell("Из Synapse взяты знакомые поля. Проверьте их перед сохранением. EQ и слои Studio переносятся отдельно.");
            }
        }

        private void Export()
        {
            CommitNumbers();
            if(!CommitName()) return;
            using(var dialog=new SaveFileDialog { Filter="Профиль Barracuda|*.bprofile",DefaultExt="bprofile",
                FileName="Barracuda",Title="Сохранить профиль без привязки к игре" })
            {
                if(dialog.ShowDialog(this)!=DialogResult.OK) return;
                try {store.Export(dialog.FileName);Tell("Файл профиля сохранён без пути к игре.");}
                catch(Exception e) {Tell("Не удалось экспортировать. "+e.Message,true);}
            }
        }

        private void DeleteProfile()
        {
            if(MessageBox.Show(this,"Удалить «"+Profile.Name+"» и привязку к игре? Изменение вступит в силу после сохранения.",
                Text,MessageBoxButtons.YesNo,MessageBoxIcon.Question,MessageBoxDefaultButton.Button2)!=DialogResult.Yes) return;
            store.Remove();RefreshSelection();Edited();
        }

        internal bool CanLeave()
        {
            CommitNumbers();
            if(!dirty) return true;
            var choice=MessageBox.Show(this,"Сохранить изменения профилей на ПК?",Text,MessageBoxButtons.YesNoCancel,
                MessageBoxIcon.Question,MessageBoxDefaultButton.Button1);
            return choice==DialogResult.No || choice==DialogResult.Yes && SaveDraft();
        }

        protected override bool ProcessCmdKey(ref Message msg,Keys key)
        {
            if(key==(Keys.Control|Keys.S)) {SaveDraft();return true;}
            return base.ProcessCmdKey(ref msg,key);
        }

        protected override void Dispose(bool disposing)
        {
            base.Dispose(disposing);
            if(disposing && ui!=null) ui.Dispose();
        }

        private void Caption(string text,int y)
        {
            ui.Label(page,text,18,y,content,25,15,true);
        }

        private void Choice(string label,int x,int y,int width,bool? value,Action<bool?> setter)
        {
            ui.Select(page,label,new[]{"Не менять","Вкл.","Выкл."},value==null?0:value.Value?1:2,x,y,width,i=>{
                setter(i==0?(bool?)null:i==1);
                Edited();
            });
        }

        private void Slider(string title,int x,int y,int w,int? value,int maximum,Action<int?> setter,int minimum=0)
        {
            var include=ui.Put(page,new NocturneSettingsCheckBox {Text=title,AccessibleName=title,Font=ui.Face(13),
                Checked=value.HasValue},x,y,w,30);
            var number=ui.Put(page,new MouseNumber {Font=ui.Face(15),AccessibleName=title,HideSpinner=true,
                Minimum=minimum,Maximum=maximum,Value=value??minimum,Enabled=value.HasValue},x+w-52,y+36,52,24);
            var slide=ui.Put(page,new BasiliskTrack(ui,number) { Enabled=value.HasValue },x,y+30,w-60,32);
            number.ValueChanged+=delegate {if(include.Checked){setter((int)number.Value);Edited();}};
            include.CheckedChanged+=delegate {
                slide.Enabled=number.Enabled=include.Checked;
                setter(include.Checked?(int?)number.Value:null);
                Edited();
            };
        }

        private void Sound()
        {
            int half=(content-12)/2;
            Caption("Уровни Windows",12);
            Slider("Наушники, %",18,42,half,Draft.Output,100,n=>Draft.Output=n);
            Slider("Микрофон, %",30+half,42,half,Draft.Input,100,n=>Draft.Input=n);
            Choice("Состояние выхода",18,112,half,Invert(Draft.OutputMuted),v=>Draft.OutputMuted=Invert(v));
            Choice("Состояние микрофона",30+half,112,half,Invert(Draft.InputMuted),v=>Draft.InputMuted=Invert(v));
            ui.Note(page,"Включение звука задаётся отдельно от уровня.",18,150,content);
            Caption("Свой голос в наушниках",183);
            Choice("Прослушивание голоса",18,224,half,Draft.Monitor,v=>Draft.Monitor=v);
            Slider("Уровень 0–15",30+half,200,half,Draft.MonitorLevel,15,n=>Draft.MonitorLevel=n);
            ui.Note(page,Draft.SideTonePercent.HasValue?
                "В Synapse сохранено "+Draft.SideTonePercent+"%. Уровень гарнитуры от 0 до 15 задаётся независимо.":
                "Снимите отметку у уровня, чтобы оставить прежнее значение. Диапазон гарнитуры от 0 до 15.",18,275,content);
        }

        private static bool? Invert(bool? b) {return b.HasValue?!b.Value:(bool?)null;}

        private static readonly int?[] modes={null,7,8,9,255};
        private static readonly int?[] times={null,0,5,15,30,45,60};

        private void Equalizer()
        {
            Caption("Профиль звучания",12);
            var eq=Draft;
            ui.Select(page,"Режим эквалайзера",new[]{"Не менять","Game","Music","Movie","Custom"},
                Array.IndexOf(modes,eq.Preset),18,46,181,i=>{
                    SetMode(eq,modes[i]);
                    Edited(); BuildPage();
                });
            bool custom=eq.Preset==255;
            int[] values=eq.Curve;
            if(eq.Preset.HasValue && !custom)
                values=HeadsetPresetStore.BuiltInCurve((HeadsetEqPreset)eq.Preset.Value).Select(n=>(int)n).ToArray();
            bool compact=content<510;
            int extra=compact?43:0;
            ui.Button(page,custom?"Обнулить":"В Custom",209,47,131,34,delegate {
                SetCustom(eq,custom?new int[10]:values); Edited(); BuildPage();
            },MouseStyle.Secondary).Enabled=eq.Preset.HasValue;
            ui.Button(page,"Из снимка Custom",compact?18:350,47+extra,178,34,delegate {
                SetCustom(eq,initial.Curve); Edited(); BuildPage();
            },MouseStyle.Secondary).Enabled=initial!=null && initial.Preset==255 && initial.Curve!=null;
            if(values==null)
            {
                ui.Note(page,custom?"В снимке нет полос Custom. Оставьте существующую кривую или нажмите «Обнулить», чтобы задать свою в черновике.":
                    "Чтобы изменить звучание, выберите режим. Встроенный режим можно скопировать в Custom.",18,156,content);
                return;
            }
            var bars=ui.Put(page,new CurveChart(ui,values,custom),18,94+extra,content,108);
            var note=ui.Label(page,"",18,269+extra,content,23,13,false,MouseUi.Muted);
            Action describe=delegate {
                bool extended=values.Any(v=>Math.Abs(v)>6);
                note.ForeColor=extended?MouseUi.C(0xe9bf70):MouseUi.Muted;
                note.Text=extended?"Значения вне шкалы Synapse ±6 дБ.":"Шкала Synapse ±6 дБ. Локально до ±12 дБ.";
            };
            string[] labels={"31","63","125","250","500","1к","2к","4к","8к","16к"};
            for(int i=0;i<10;i++)
            {
                int band=i, x=18+content*i/10, step=content*(i+1)/10-content*i/10;
                ui.Label(page,labels[i],x+1,200+extra,step-1,23,13,false,MouseUi.Muted);
                var number=ui.Put(page,new MouseNumber { Font=ui.Face(15),AccessibleName=labels[i]+" Гц",
                    HideSpinner=true,Minimum=-12,Maximum=12,Value=values[i],Enabled=custom },x+1,232+extra,step-2,26);
                number.ValueChanged+=delegate {
                    values[band]=(int)number.Value;
                    eq.StoredCustom=values.ToArray();
                    describe(); bars.Invalidate(); Edited();
                };
            }
            describe();
            ui.Note(page,custom?"Введите уровни в дБ или измените их стрелками.":"Для редактирования скопируйте режим в Custom.",18,295+extra,content);
        }

        internal static void SetMode(HeadsetSnapshot data,int? mode)
        {
            if(data.Curve!=null) data.StoredCustom=data.Curve.ToArray();
            data.Preset=mode;
            data.Curve=mode==255 && data.StoredCustom!=null?data.StoredCustom.ToArray():null;
            if(mode==255 && data.Curve==null) data.Curve=new int[10];
        }

        private static void SetCustom(HeadsetSnapshot data,int[] curve)
        {
            data.Preset=255;
            data.Curve=curve.ToArray();
            data.StoredCustom=data.Curve.ToArray();
        }

        private sealed class CurveChart : Control
        {
            private readonly MouseUi ui;
            private readonly int[] values;
            private readonly bool custom;
            internal CurveChart(MouseUi ui,int[] data,bool custom)
            {
                this.ui=ui; values=data; this.custom=custom; DoubleBuffered=true;
            }
            protected override void OnPaint(PaintEventArgs e)
            {
                var g=e.Graphics;
                g.Clear(MouseUi.Inset);
                using(var grid=new Pen(MouseUi.Line))
                using(var accent=new SolidBrush(custom?MouseUi.Green:MouseUi.Muted))
                {
                    for(int i=-1;i<=1;i++) g.DrawLine(grid,0,ui.S(54+i*24),Width,ui.S(54+i*24));
                    for(int i=0;i<values.Length;i++)
                    {
                        int height=ui.S(values[i]*4);
                        g.FillRectangle(accent,Width*(i*10+3)/100,ui.S(54)-Math.Max(0,height),Width/23,
                            Math.Max(ui.S(2),Math.Abs(height)));
                    }
                }
            }
        }

        private void Power()
        {
            var data=Draft;
            int half=(content-12)/2;
            Caption("Таймер сна гарнитуры",8);
            var delay=ui.Label(page,"",30+half,44,half,29,13,false,MouseUi.Muted);
            Action showDelay=delegate {
                delay.Text=data.SavedDelay>0?"Сохранено · "+data.SavedDelay+" мин":"От батареи";
            };
            showDelay();
            ui.Select(page,"Выключение при простое",new[]{"Не менять","Выкл.","5 мин","15 мин","30 мин","45 мин","60 мин"},
                Array.IndexOf(times,data.Timer),18,38,half,i=>{
                    data.Timer=times[i];
                    if(data.Timer>0) data.SavedDelay=data.Timer;
                    showDelay();
                    Edited();
                });
            ui.Label(page,"Подсветка колец",18,82,half,24,14,true);
            bool? enabled=data.LightEnabled??(data.Brightness.HasValue?(bool?)(data.Brightness>0):null);
            int? brightness=data.SavedBrightness??data.Brightness;
            Choice("Состояние колец",18,110,half,enabled,v=>{
                data.SavedBrightness=data.SavedBrightness??data.Brightness;
                data.Brightness=null;
                enabled=data.LightEnabled=v;
            });
            Slider("Яркость, %",30+half,84,half,brightness>0?brightness:null,100,n=>{
                data.SavedBrightness=n;
                data.LightEnabled=enabled;
                data.Brightness=null;
            },1);
            ui.Label(page,"Гасить с экраном",18,156,half,24,14,true);
            Choice("Гасить с экраном",18,184,half,data.ScreenOff,v=>data.ScreenOff=v);
            ui.Label(page,"Гасить при простое",30+half,156,half,24,14,true);
            var delays=new[]{"Не менять","Выкл."}.Concat(Enumerable.Range(1,60).Select(t=>t+" мин")).ToArray();
            int idle=data.IdleEnabled==true && data.IdleMinutes>=1 && data.IdleMinutes<=60?data.IdleMinutes.Value+1:
                data.IdleEnabled==false?1:0;
            ui.Select(page,"Гасить при простое",delays,idle,30+half,184,half,i=>{
                data.IdleEnabled=i==0?(bool?)null:i>1;
                if(i>1) data.IdleMinutes=i-1;
                Edited();
            });
            ui.Label(page,"Быстрый эффект",18,228,half,24,14,true);
            ui.Label(page,"Направление",30+half,228,half,24,14,true);
            var ids=new int?[]{null,1,2,3,13,8,7,12,11};
            var effects=new[]{"Не менять","Постоянный","Дыхание","Спектр","Колесо","Огонь","Звёзды","Аудиометр","Цвет экрана"};
            ui.Select(page,"Эффект колец",effects,Math.Max(0,Array.IndexOf(ids,data.EffectId)),18,254,half,i=>{
                data.EffectId=ids[i];
                data.Direction=null;
                Edited(); BuildPage();
            });
            int direction=data.Direction==1 || data.Direction==2?data.Direction.Value:0;
            ui.Select(page,"Направление колеса",new[]{"Не менять","По часовой","Против часовой"},direction,30+half,254,half,i=>{
                data.Direction=i==0?(int?)null:i;
                Edited();
            }).Enabled=data.EffectId==13;
            ui.Note(page,"Цвета и зоны задаются в меню «Гарнитура → Подсветка».",18,295,content);
        }

        private void Game()
        {
            var p=Profile;
            Caption("Привязка к приложению",12);
            ui.Label(page,p.Executable==null?"Игра не выбрана":Path.GetFileName(p.Executable),18,43,content,25,14,true,MouseUi.Green);
            var path=ui.Put(page,new TextBox {Font=ui.Face(13),BorderStyle=BorderStyle.None,ReadOnly=true,
                ForeColor=MouseUi.Muted,BackColor=MouseUi.Card,Text=p.Executable??"",AccessibleName="Путь приложения"},
                18,72,content,26);
            path.Select(0,0);
            ui.Button(page,"Выбрать EXE…",18,103,158,35,delegate {
                using(var dialog=new OpenFileDialog{Filter="Приложение Windows|*.exe",CheckFileExists=true})
                {
                    if(dialog.ShowDialog(this)==DialogResult.OK) Change(()=>store.Bind(dialog.FileName));
                }
            },MouseStyle.Secondary);
            ui.Button(page,"Отвязать",187,103,124,35,()=>Change(()=>store.Bind(null)),MouseStyle.Secondary).Enabled=p.Executable!=null;
            string[] names={"Наушники","Микрофон","Свой голос","Таймер сна","Эквалайзер","Подсветка"};
            var allowed=HeadsetProfile.Available(Draft);
            for(int i=0;i<names.Length;i++)
            {
                HeadsetGroups flag=(HeadsetGroups)(1<<i);
                bool available=(allowed & flag)!=0;
                var box=ui.Put(page,new NocturneSettingsCheckBox {
                    Text=names[i]+(available || content<400?"":" · нет данных"), AccessibleName=names[i],
                    AccessibleDescription=available?"":"В профиле нет данных",
                    Checked=(p.Automatic & flag)!=0,Font=ui.Face(13),Enabled=available && p.Executable!=null
                },18+(content+8)/2*(i%2),149+34*(i/2),(content-8)/2,30);
                box.CheckedChanged+=delegate {
                    if(box.Checked) p.Automatic|=flag; else p.Automatic&=~flag;
                    Edited();
                };
            }
            ui.Note(page,(content<400 && allowed!=HeadsetGroups.All?"Доступны группы с данными в профиле. ":"")+
                "Пока окно игры активно, действуют выбранные группы. При смене окна программа вернёт прежние значения, сохраняя ручные правки.",18,268,content);
        }
    }
}
