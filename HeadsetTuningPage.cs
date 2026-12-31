using System;
using System.Drawing;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace BarracudaOverlay
{
    internal sealed partial class BatteryOverlay
    {
        private Panel CreateTuningPage(int route, Func<int,int> scale)
        {
            var port=new HeadsetTuningPage.Port {
                Store=presets,
                Availability=delegate {
                    if(closing || cancellation.IsCancellationRequested) return "Оверлей завершает работу.";
                    if(headset.Status.AmbiguousSource) return "Оставьте один USB-приёмник Barracuda.";
                    return EqualizerUnavailable();
                },
                CloseSynapse=CloseSynapseAsync,
                Source=delegate {
                    bool single;
                    string path=Battery.FindReceiver(out single);
                    return single?path:null;
                },
                Timer=delay=>autoOff.RequestAsync(delay,cancellation.Token),
                Equalizer=async (mode,curve)=>{
                    if(equalizerBusy || equalizerDialog!=null) return null;
                    equalizerBusy=true;
                    try
                    {
                        return await equalizer.RequestAsync(mode,cancellation.Token,
                            !mode.HasValue || mode==HeadsetEqPreset.Custom,curve);
                    }
                    finally {equalizerBusy=false;}
                },
                Changed=RefreshCustomPresetMenu
            };
            return new HeadsetTuningPage(route,scale,port);
        }
    }

    internal sealed class HeadsetTuningPage : NocturneResponsiveScrollPanel, IHeadsetPageGuard
    {
        internal sealed class Port
        {
            internal HeadsetPresetStore Store;
            internal Func<string> Availability,Source;
            internal Func<Task<SynapseCloseResult>> CloseSynapse;
            internal Func<HeadsetAutoOffDelay?,Task<HeadsetAutoOffDelay?>> Timer;
            internal Func<HeadsetEqPreset?,sbyte[],Task<HeadsetEqualizer.Snapshot>> Equalizer;
            internal Action Changed;
        }

        internal static HeadsetTuningPage Preview(int route,Func<int,int> scale,string tempPresetPath)
        {
            if(String.IsNullOrWhiteSpace(tempPresetPath)) throw new ArgumentException("tempPresetPath");
            var live=new HeadsetEqualizer.Snapshot(HeadsetEqPreset.Music,null);
            HeadsetAutoOffDelay? sleep=HeadsetAutoOffDelay.Minutes30;
            return new HeadsetTuningPage(route,scale,new Port {
                Store=HeadsetPresetStore.Load(tempPresetPath), Availability=()=>null, Source=()=>"test",
                Timer=value=>Task.FromResult(sleep=value??sleep),
                Equalizer=(mode,curve)=>{
                    if(mode.HasValue) live=new HeadsetEqualizer.Snapshot(mode,
                        mode==HeadsetEqPreset.Custom?curve??new sbyte[10]:null);
                    return Task.FromResult(live);
                },
                Changed=delegate {}
            });
        }

        private static readonly string[] Names={"Game","Music","Movie","Музыка Syn","Custom"};
        private static readonly string[] Hz={"31 Гц","63 Гц","125 Гц","250 Гц","500 Гц","1 кГц","2 кГц","4 кГц","8 кГц","16 кГц"};
        private readonly Port io;
        private readonly bool eq;
        private readonly MouseUi ui;
        private readonly MousePanel body=new MousePanel(0,MouseUi.Page,Color.Empty);
        private readonly Timer timer=new Timer {Interval=1200};
        private HeadsetEqualizer.Snapshot live;
        private HeadsetAutoOffDelay? sleep,delay;
        private string unavailable,receiver,notice="",name="";
        private bool dirty,busy,building,deletePending,overwritePending;
        private int w,selected=1;
        private sbyte[] curve=HeadsetPresetStore.BuiltInCurve(HeadsetEqPreset.Music);
        private HeadsetCustomPreset original;
        private Label status;
        private MouseButton save,apply,remove;
        internal bool HasChanges {get {return dirty;}}
        internal bool Busy {get {return busy;}}

        internal HeadsetTuningPage(int route,Func<int,int> scale,Port port)
        {
            eq=route==2;
            io=port;
            ui=new MouseUi(scale(100)/100f);
            BackColor=MouseUi.Page;
            AccessibleName=eq?"Эквалайзер":"Таймер сна";
            DoubleBuffered=true;
            AutoScroll=true;
            Controls.Add(body);
            timer.Tick+=delegate {
                if(!busy && Visible && unavailable!=io.Availability()) RefreshReading(false);
            };
        }

        protected override void OnCreateControl()
        {
            base.OnCreateControl();
            timer.Start();
            RefreshReading(false);
        }

        protected override void Dispose(bool disposing)
        {
            if(disposing) timer.Dispose();
            base.Dispose(disposing);
            if(disposing) ui.Dispose();
        }

        public bool CanLeave()
        {
            if(busy) return false;
            return !dirty || MessageBox.Show(this,"Отменить несохранённые изменения?",AccessibleName,
                MessageBoxButtons.YesNo,MessageBoxIcon.Question,MessageBoxDefaultButton.Button2)==DialogResult.Yes;
        }

        private static HeadsetEqPreset Mode(int index)
        {
            return index==0?HeadsetEqPreset.Game:index==1?HeadsetEqPreset.Music:index==2?HeadsetEqPreset.Movie:HeadsetEqPreset.Custom;
        }

        private static string Current(HeadsetEqPreset? mode)
        {
            return mode.HasValue?mode.Value.ToString():"—";
        }

        private static bool Same(HeadsetEqualizer.Snapshot before,HeadsetEqualizer.Snapshot after)
        {
            return before!=null && after!=null && before.Preset.HasValue && before.Preset==after.Preset &&
                (before.Preset!=HeadsetEqPreset.Custom || before.Curve!=null && after.Curve!=null && before.Curve.SequenceEqual(after.Curve));
        }

        private void LoadView(int index)
        {
            selected=index;
            deletePending=overwritePending=dirty=false;
            original=index>=5?io.Store.Get(index-5):null;
            name=original==null?"":original.Name;
            if(index<0) curve=new sbyte[10];
            else if(index<4) curve=HeadsetPresetStore.BuiltInCurve(index==3?HeadsetEqPreset.Music:Mode(index));
            else
            {
                var values=original!=null?original.Curve:live!=null && live.Preset==HeadsetEqPreset.Custom?live.Curve:null;
                curve=values!=null && values.Length==10 && values.All(v=>v>=-12 && v<=12)?values.ToArray():null;
            }
        }

        private void SelectView(int index)
        {
            if(!CanLeave()) return;
            LoadView(index);
            notice="";
            Render();
        }

        private void Copy()
        {
            var data=curve.ToArray();
            string title=selected<0?"":selected<5?Names[selected]:name;
            LoadView(-1);
            curve=data;
            string copy=title+" · копия";
            name=copy.Substring(0,Math.Min(copy.Length,HeadsetPresetStore.MaximumNameLength));
            dirty=true;
            notice="Копия готова. Укажите название и сохраните её на ПК.";
            Render();
        }

        private void Edited()
        {
            dirty=true;
            overwritePending=deletePending=false;
            notice="Изменения пока в черновике.";
            if(status!=null) status.Text=notice;
            if(save!=null) save.Enabled=true;
            if(apply!=null) apply.Text="Применить";
            if(remove!=null) remove.Text="Удалить";
        }

        private bool Save()
        {
            if(selected>=5 && (selected-5>=io.Store.Count || original!=io.Store.Get(selected-5)))
            {
                notice="Пресет изменился в трее. Выберите его заново.";
                return false;
            }
            try
            {
                int slot=io.Store.Save(selected>=5?selected-5:-1,name,curve);
                io.Changed();
                LoadView(slot+5);
                notice="Пресет сохранён на ПК.";
                return true;
            }
            catch(Exception e) {notice=e.Message;return false;}
        }

        private void Delete()
        {
            if(!deletePending)
            {
                deletePending=true;
                overwritePending=false;
                notice="Повторное нажатие удалит пресет с ПК.";
            }
            else
            {
                try
                {
                    if(selected-5>=io.Store.Count || original!=io.Store.Get(selected-5))
                        throw new InvalidOperationException("Пресет уже изменился. Обновите список.");
                    io.Store.Remove(selected-5);
                    io.Changed();
                    LoadView(1);
                    notice="Локальный пресет удалён.";
                }
                catch(Exception e) {notice=e.Message;}
                deletePending=false;
            }
            Render();
        }

        private async void RefreshReading(bool close)
        {
            if(busy || IsDisposed) return;
            busy=true;
            overwritePending=deletePending=false;
            notice=close?"Закрываем Synapse и Chroma…":"Читаем настройки…";
            Render();
            try
            {
                if(close)
                {
                    var result=await io.CloseSynapse();
                    if(!result.Success) {notice=result.Title;return;}
                }
                if(IsDisposed) return;
                live=null; sleep=null;
                unavailable=io.Availability();
                notice="";
                if(unavailable!=null) return;
                receiver=io.Source();
                if(receiver==null) {notice="Для чтения нужен один приёмник.";return;}
                if(eq) live=await io.Equalizer(null,null);
                else sleep=await io.Timer(null);
                if(IsDisposed) return;
                unavailable=io.Availability();
                if(unavailable!=null || receiver!=io.Source())
                {
                    live=null;sleep=null;
                    notice="Связь изменилась. Обновите показания.";
                    return;
                }
                if(eq?(live==null || !live.Preset.HasValue):!sleep.HasValue)
                    notice="Нет ответа. Попробуйте обновить показания.";
                else if(eq && !dirty)
                {
                    int index=live.Preset==HeadsetEqPreset.Game?0:live.Preset==HeadsetEqPreset.Music?1:live.Preset==HeadsetEqPreset.Movie?2:4;
                    LoadView(index);
                }
                else if(!eq && !dirty) delay=sleep;
            }
            catch(Exception e) {notice=e.Message;live=null;sleep=null;}
            finally {busy=false;if(!IsDisposed) Render();}
        }

        private void VerifySource()
        {
            if(IsDisposed || io.Availability()!=null || receiver==null || receiver!=io.Source())
                throw new InvalidOperationException("Связь изменилась. Обновите показания.");
        }

        private async void Apply()
        {
            if(busy) return;
            var target=Mode(selected);
            bool writesCurve=eq && target==HeadsetEqPreset.Custom && curve!=null;
            if(writesCurve && !overwritePending)
            {
                overwritePending=true;
                deletePending=false;
                notice="Нажмите ещё раз, чтобы заменить 10 полос Custom на гарнитуре.";
                Render();
                return;
            }
            if(eq && (selected<0 || selected>=5) && !Save()) {Render();return;}
            busy=true;
            overwritePending=deletePending=false;
            notice="Сверяем настройки с гарнитурой…";
            Render();
            try
            {
                VerifySource();
                if(eq)
                {
                    var before=await io.Equalizer(null,null);
                    VerifySource();
                    if(!Same(live,before)) throw new InvalidOperationException("Режим изменился. Нажмите «Обновить».");
                    var result=await io.Equalizer(target,writesCurve?curve.ToArray():null);
                    VerifySource();
                    if(result==null || result.Preset!=target || writesCurve && (result.Curve==null || !result.Curve.SequenceEqual(curve)))
                        throw new InvalidOperationException("Гарнитура не подтвердила настройку.");
                    live=result;
                    if(selected==4) LoadView(4);
                    dirty=false;
                    try {io.Store.SetActiveProfile(selected==3?"syn":selected>=5?"custom:"+(selected-5):null);}
                    catch(Exception) {notice="Режим применён, но выбор не сохранён на ПК.";return;}
                    io.Changed();
                }
                else
                {
                    var before=await io.Timer(null);
                    VerifySource();
                    if(!before.HasValue || before!=sleep) throw new InvalidOperationException("Таймер изменился. Нажмите «Обновить».");
                    var result=await io.Timer(delay);
                    VerifySource();
                    if(!result.HasValue || result!=delay) throw new InvalidOperationException("Гарнитура не подтвердила таймер.");
                    sleep=result;
                    dirty=false;
                }
                notice=eq?"Эквалайзер применён.":"Таймер сохранён на гарнитуре.";
            }
            catch(Exception e) {notice=e.Message;live=null;sleep=null;}
            finally {busy=false;if(!IsDisposed) Render();}
        }

        protected override void OnSizeChanged(EventArgs e)
        {
            base.OnSizeChanged(e);
            if(ui!=null && !building && Width>ui.S(250)) Render();
        }

        private MousePanel Card(int y,int h)
        {
            return ui.Put(body,new MousePanel(ui.S(12),MouseUi.Card,MouseUi.Line),0,y,w,h);
        }

        private MouseButton Choice(Control panel,string text,int index,int count,int top,int line,bool active,Action action)
        {
            int left=16+(w-24)*index/count;
            int width=16+(w-24)*(index+1)/count-left-8;
            var button=ui.Button(panel,text,left,top+line*42,width,35,action,MouseStyle.Step,active);
            button.Value=0xa2e954;
            button.Enabled=!busy;
            while(button.Text.Length>2 && MouseUi.Measure(button.Text,button.Font)>button.Width-ui.S(10))
                button.Text=button.Text.Substring(0,button.Text.Length-2)+"…";
            return button;
        }

        private void Render()
        {
            if(building || IsDisposed || Disposing || Width<ui.S(250)) return;
            building=true;
            int scroll=-AutoScrollPosition.Y;
            SuspendLayout();
            body.SuspendLayout();
            try
            {
                AutoScrollPosition=Point.Empty;
                while(body.Controls.Count>0) body.Controls[0].Dispose();
                save=apply=remove=null;status=null;
                w=Math.Min(1150,Math.Max(330,(int)Math.Floor((Width-SystemInformation.VerticalScrollBarWidth)/ui.Scale)-48));
                ui.Label(body,AccessibleName,0,0,w-128,36,26,true);
                ui.Button(body,"Обновить",w-117,1,117,34,()=>RefreshReading(false),MouseStyle.Secondary).Enabled=!busy;
                string state=eq?Current(live==null?null:live.Preset):sleep.HasValue?HeadsetAutoOff.Label(sleep.Value):"—";
                ui.Label(body,"На гарнитуре   ·   "+state,1,40,w-2,24,14,true,MouseUi.Green);
                int y=76;
                if(unavailable!=null)
                {
                    bool synapse=unavailable.Contains("Synapse") && io.CloseSynapse!=null;
                    var warning=Card(y,synapse?115:67);
                    ui.Note(warning,synapse?"Для записи закройте Synapse. Завершится и Razer Chroma.":unavailable,16,12,w-32,MouseUi.C(0xe9bf70));
                    if(synapse) ui.Button(warning,"Закрыть Synapse",16,62,162,36,()=>RefreshReading(true),MouseStyle.Secondary).Enabled=!busy;
                    y+=synapse?127:79;
                }
                y=eq?Equalizer(y):Sleep(y);
                status=ui.Put(body,new Label {Text=String.IsNullOrEmpty(notice)?(eq?
                    "Выбор режима меняет предпросмотр. Нажмите «Применить» для записи на гарнитуру.":
                    "Выберите время простоя и нажмите «Применить»."):notice,AutoEllipsis=true,ForeColor=MouseUi.Muted,
                    Font=ui.Face(14),UseMnemonic=false,BackColor=MouseUi.Page},0,y,w,42);
                y+=46;
                string label=overwritePending?"Заменить Custom":eq && selected==4 && curve==null?"Включить Custom":"Применить";
                apply=ui.Button(body,label,w-168,y,168,38,Apply,MouseStyle.Primary);
                apply.Enabled=!busy && unavailable==null && (eq ?
                    live!=null && live.Preset.HasValue && (selected!=4 || curve!=null || live.Preset!=HeadsetEqPreset.Custom) :
                    sleep.HasValue && delay.HasValue && sleep!=delay);
                if(eq && (selected>=5 || selected<0))
                    save=ui.Button(body,"Сохранить на ПК",0,y,151,38,delegate {Save();Render();},MouseStyle.Secondary);
                else if(eq && selected==4 && curve!=null && io.Store.Count<2)
                    ui.Button(body,"Создать копию",0,y,151,38,Copy,MouseStyle.Secondary).Enabled=!busy;
                if(save!=null) save.Enabled=!busy && (dirty || selected<0);
                if(!eq && dirty)
                    ui.Button(body,"Отменить",0,y,136,38,delegate {delay=sleep;dirty=false;notice="";Render();},MouseStyle.Secondary).Enabled=!busy;
                body.Bounds=new Rectangle(Math.Max(0,(Width-SystemInformation.VerticalScrollBarWidth-ui.S(w))/2),ui.S(15),ui.S(w),ui.S(y+57));
                AutoScrollMinSize=new Size(0,body.Bottom);
            }
            finally
            {
                body.ResumeLayout();
                ResumeLayout();
                AutoScrollPosition=new Point(0,scroll);
                building=false;
            }
        }

        private int Sleep(int y)
        {
            var times=(HeadsetAutoOffDelay[])Enum.GetValues(typeof(HeadsetAutoOffDelay));
            int cols=w<590?3:6;
            int h=cols==3?151:109;
            var options=Card(y,h);
            ui.Label(options,"После простоя от батареи",16,12,w-32,28,17,true);
            for(int i=0;i<times.Length;i++)
            {
                var value=times[i];
                Choice(options,HeadsetAutoOff.Label(value),i%cols,cols,54,i/cols,delay==value,delegate {
                    delay=value;dirty=delay!=sleep;
                    notice=dirty?"После применения   ·   "+HeadsetAutoOff.Label(value):"";
                    Render();
                });
            }
            y+=h+12;
            int infoHeight=w<440?144:w<720?112:96;
            var info=Card(y,infoHeight);
            ui.Label(info,"Как работает таймер",16,11,w-32,30,17,true);
            ui.Note(info,"Гарнитура выключится после выбранного времени без звука. «Выкл.» отключает таймер. Для выключения только колец откройте «Подсветка».",16,48,w-32);
            return y+infoHeight+15;
        }

        private int Equalizer(int y)
        {
            int columns=w>=560?5:3;
            int h=columns==5?150:192;
            var buttons=Card(y,h);
            ui.Label(buttons,"Режимы",16,9,147,28,17,true);
            ui.Label(buttons,"Пресеты на ПК   "+io.Store.Count+" / 2",w-190,10,174,26,13,false,MouseUi.Muted,true);
            for(int i=0;i<Names.Length;i++)
            {
                int index=i;
                Choice(buttons,Names[i],i%columns,columns,45,i/columns,index==selected,()=>SelectView(index));
            }
            for(int i=0;i<io.Store.Count;i++)
            {
                int index=i+5;
                Choice(buttons,io.Store.Get(i).Name,i,3,h-55,0,index==selected,()=>SelectView(index));
            }
            if(io.Store.Count<2)
                Choice(buttons,"+ Новый",io.Store.Count,3,h-55,0,selected<0,()=>SelectView(-1));
            y+=h+12;
            bool editable=selected>=4 || selected<0;
            bool local=selected>=5 || selected<0;
            int top=local?93:52;
            int height=curve==null?124:top+214+63;
            var chart=Card(y,height);
            ui.Label(chart,curve==null?"Custom":"10 полос · дБ",16,10,w-172,30,17,true);
            if(curve==null)
            {
                ui.Note(chart,live!=null && live.Preset==HeadsetEqPreset.Custom?
                    "Гарнитура не вернула допустимые значения полос. Нажмите «Обновить», чтобы прочитать их заново.":
                    "Для чтения полос выберите «Включить Custom». Это переключит режим без записи значений.",16,48,w-32);
                return y+height+14;
            }
            if(!editable)
                ui.Button(chart,"Создать копию",w-153,10,137,32,Copy,MouseStyle.Secondary).Enabled=!busy && io.Store.Count<2;
            else
                ui.Button(chart,"Обнулить",w-124,10,108,32,delegate {
                    curve=new sbyte[10];Edited();notice="Полосы обнулены в черновике.";Render();
                },MouseStyle.Secondary).Enabled=!busy;
            if(local)
            {
                ui.Label(chart,"Имя",16,54,42,27,14,true);
                var edit=ui.Put(chart,new TextBox {
                    Text=name,AccessibleName="Название пресета",MaxLength=HeadsetPresetStore.MaximumNameLength,
                    Font=ui.Face(15),ForeColor=MouseUi.Ink,BackColor=MouseUi.Inset,Enabled=!busy,BorderStyle=BorderStyle.FixedSingle
                },58,55,w-(selected<0?74:211),29);
                edit.TextChanged+=delegate {name=edit.Text;Edited();};
                if(selected>=5)
                {
                    remove=ui.Button(chart,deletePending?"Точно удалить?":"Удалить",w-144,52,128,31,Delete,MouseStyle.Secondary);
                    remove.Enabled=!busy;
                }
            }
            int left=42,span=w-left-12;
            var surface=ui.Put(chart,new MousePanel(ui.S(9),MouseUi.Inset,Color.Empty),8,top,w-16,214);
            for(int i=0;i<3;i++)
                ui.Label(surface,new[]{"+12","0","−12"}[i],1,21+i*70,30,22,13,false,MouseUi.Muted,true);
            for(int i=0;i<10;i++)
            {
                int index=i;
                int x=left-8+span*i/10;
                var band=ui.Put(surface,new NocturneEqualizerBand(Hz[i]){
                    Value=curve[i],Enabled=editable && !busy,Embedded=true,Font=ui.Face(13)
                },x,0,span*(i+1)/10-span*i/10,214);
                band.Height=surface.ClientSize.Height;
                band.ValueChanged+=delegate {curve[index]=(sbyte)band.Value;Edited();};
            }
            string hint=selected==3?"Музыка Syn записывает кривую Music в Custom.":!editable?
                io.Store.Count==2?"Оба слота заняты. Для новой копии освободите слот.":"Создайте копию, чтобы отредактировать полосы.":
                "Частоты в Гц. Двойной щелчок по полосе вернёт 0 дБ.";
            ui.Note(chart,hint,16,top+222,w-32);
            return y+height+14;
        }
    }
}
