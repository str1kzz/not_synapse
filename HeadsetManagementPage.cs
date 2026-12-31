using System;
using System.Drawing;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace BarracudaOverlay
{
    internal sealed partial class BatteryOverlay
    {
        private HeadsetSdk headsetSdk;

        private Panel CreateManagementPage(int route, Func<int,int> scale)
        {
            var owner=settingsDialog;
            return new HeadsetManagementPage(route,scale,async ()=>{
                var data=await CaptureHeadset();
                if(!closing && settingsDialog==owner && owner!=null) owner.AcceptHeadset(data);
                return data;
            },headsetSdk,()=>gameReturn??manualReturn,
                (before,desired)=>{
                    if(gameReturn!=null) throw new InvalidOperationException("Сначала верните настройки игры в разделе «Сервис».");
                    return Prepare(before,desired,false);
                },async (plan,groups)=>{
                    if(headsetBusy || closing || settingsDialog!=owner)
                        throw new InvalidOperationException("Дождитесь завершения операции.");
                    headsetBusy=true;
                    transferDone=new TaskCompletionSource<bool>();
                    try
                    {
                        if(groups==0)
                        {
                            var error=await plan.Restore();
                            if(plan.Applied==0)
                            {
                                if(plan==gameReturn) gameReturn=null;
                                else if(plan==manualReturn) manualReturn=null;
                            }
                            return error??"Прежние значения восстановлены.";
                        }
                        try {await plan.Apply(groups,()=>!closing && settingsDialog==owner);}
                        finally {if(plan.Applied!=0) manualReturn=plan;}
                        return "Выбранные изменения применены и проверены.";
                    }
                    finally
                    {
                        CompleteTransfer();
                    }
                });
        }
    }

    // One scroll owner for the editor, comparison and service. No secondary window owns the draft.
    internal sealed class HeadsetManagementPage : NocturneResponsiveScrollPanel,IHeadsetPageGuard
    {
        private readonly bool service, preview;
        private readonly MouseUi ui;
        private readonly Func<Task<HeadsetSnapshot>> read;
        private readonly Func<HeadsetTransfer> undo;
        private readonly Func<HeadsetSnapshot,HeadsetSnapshot,HeadsetTransfer> prepare;
        private readonly Func<HeadsetTransfer,HeadsetGroups,Task<string>> write;
        private readonly HeadsetSdk sdk;
        private HeadsetProfileStore store;
        private HeadsetSnapshot sample;
        private HeadsetTransfer plan;
        private HeadsetProfileEditor editor;
        private HeadsetReviewContent review;
        private string firmware, notice;
        private int arranged;
        private bool building, started, loading, warning;
        private int lastTab;
        internal bool Busy {get; private set;}
        internal bool HasChanges {get {return editor!=null && editor.HasChanges;}}
        public bool CanLeave() {return !Busy && (editor==null || editor.CanLeave());}

        internal HeadsetManagementPage(int route,Func<int,int> scale)
            : this(route,scale,null,null,()=>null,(a,b)=>new HeadsetTransfer(a,b,true,false),
                (p,g)=>Task.FromResult("Предпросмотр без записи.")) {}

        internal HeadsetManagementPage(int route,Func<int,int> scale,Func<Task<HeadsetSnapshot>> capture,HeadsetSdk sdk,
            Func<HeadsetTransfer> undo,Func<HeadsetSnapshot,HeadsetSnapshot,HeadsetTransfer> prepare,
            Func<HeadsetTransfer,HeadsetGroups,Task<string>> write)
        {
            ui=new MouseUi(scale(100)/100f);
            this.sdk=sdk;
            this.undo=undo;
            this.prepare=prepare;
            this.write=write;
            read=capture;
            service=route==9;
            preview=capture==null;
            AccessibleName=service?"Сервис гарнитуры":"Профили гарнитуры";
            AutoScroll=true;
            DoubleBuffered=true;
            BackColor=MouseUi.Page;
            if(preview)
            {
                started=true;
                sample=new HeadsetSnapshot {Direct=true,Connected=true,Receivers=1,Receiver="test",
                    Input=83,Output=66,InputMuted=false,OutputMuted=false,InputId="mic",OutputId="out",
                    Timer=0,Monitor=false,MonitorLevel=7,Preset=8,Brightness=0};
                store=new HeadsetProfileStore();
                store.Add(sample,"Моя Barracuda");
                store.Add(new HeadsetSnapshot {Output=49,Input=73,Timer=15,Monitor=true,MonitorLevel=6,
                    Preset=7,SavedBrightness=70,LightEnabled=true,EffectId=13},"Игры");
            }
        }

        protected override void OnVisibleChanged(EventArgs e)
        {
            base.OnVisibleChanged(e);
            if(!Visible || ui==null || Disposing || IsDisposed) return;
            if(!started) {started=true;LoadPage();}
            else Arrange();
        }

        private async void LoadPage()
        {
            if(loading || Busy) return;
            loading=true;
            notice="Читаем параметры гарнитуры…";
            Rebuild();
            try
            {
                if(!preview)
                {
                    if(!service && store==null) store=HeadsetProfileStore.Load();
                    sample=await read();
                    if(service && !IsDisposed) firmware=await Task.Run(()=>HeadsetChargeHistory.LastFirmware());
                }
                notice=null;
            }
            catch(Exception e) {notice=e.Message;warning=true;}
            finally {loading=false;if(!IsDisposed) Rebuild();}
        }

        private void Compare(HeadsetSnapshot desired)
        {
            try {plan=prepare(sample,desired);notice=null;}
            catch(Exception error) {notice=error.Message;warning=true;}
            Rebuild();
        }

        private async void Commit(HeadsetTransfer action,HeadsetGroups groups)
        {
            if(Busy || action==null) return;
            Busy=true;
            warning=false;
            Enabled=false;
            UseWaitCursor=true;
            try
            {
                notice=await write(action,groups);
                plan=null;
                if(!preview && !IsDisposed) sample=await read();
            }
            catch(Exception error) {notice=error.Message;warning=true;plan=null;}
            finally
            {
                Busy=false;
                if(!IsDisposed)
                {
                    Enabled=true;
                    UseWaitCursor=false;
                    Rebuild();
                }
            }
        }

        protected override void OnSizeChanged(EventArgs e)
        {
            base.OnSizeChanged(e);
            if(ui!=null && started && !Disposing && !IsDisposed) Arrange();
        }

        private void Rebuild()
        {
            arranged=0;
            AutoScrollPosition=Point.Empty;
            Arrange();
        }

        private void Arrange()
        {
            if(building || ClientSize.Width<ui.S(340)) return;
            int available=(int)((Width-SystemInformation.VerticalScrollBarWidth)/ui.Scale);
            int width=Math.Min(1150,available-Math.Min(16,Math.Max(2,available-390)));
            int left=Math.Max(0,(Width-SystemInformation.VerticalScrollBarWidth-ui.S(width))/2);
            if(arranged==width) return;
            building=true;
            SuspendLayout();
            try
            {
                int scroll=arranged==0?0:-AutoScrollPosition.Y;
                AutoScrollPosition=Point.Empty;
                arranged=width;
                if(editor!=null) lastTab=editor.Tab;
                if(editor!=null) editor.BeforeResize();
                var dirty=HasChanges;
                string name=dirty?editor.EditedName:null;
                HeadsetGroups selected=review==null?0:review.Selected;
                while(Controls.Count>0) Controls[0].Dispose();
                editor=null;
                review=null;
                int top=0;
                if(!String.IsNullOrEmpty(notice)) top=10+ui.Note(this,notice,24,10,width-32,
                    loading?MouseUi.Muted:warning?MouseUi.C(0xfbc379):MouseUi.Green);
                if(loading || sample==null)
                {
                    if(!loading) ui.Button(this,"Повторить чтение",16,top+18,172,36,LoadPage,MouseStyle.Secondary);
                    return;
                }
                if(service)
                {
                    var previous=undo();
                    review=new HeadsetReviewContent(sample,sdk,previous,firmware,width,ui.Scale,()=>Commit(previous,0),LoadPage,true);
                }
                else if(plan!=null)
                {
                    review=new HeadsetReviewContent(plan,width,ui.Scale,groups=>Commit(plan,groups),delegate {
                        plan=null;
                        Rebuild();
                    },selected);
                }
                else editor=new HeadsetProfileEditor(sample,Compare,store,ui.Scale,width,null,lastTab,dirty,name,preview);
                Panel view=editor==null?(Panel)review:editor;
                view.Location=new Point(left,ui.S(top));
                Controls.Add(view);
                AutoScrollMinSize=new Size(0,view.Bottom+ui.S(8));
                if(scroll>0) AutoScrollPosition=new Point(0,scroll);
            }
            finally
            {
                ResumeLayout(true);
                building=false;
            }
        }

        protected override void Dispose(bool disposing)
        {
            base.Dispose(disposing);
            if(disposing && ui!=null) ui.Dispose();
        }
    }
}
