using System;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace BarracudaOverlay
{
    internal static partial class BasiliskCharge
    {
        internal sealed class WheelDpi
        {
            internal readonly string Path;
            internal readonly byte[] Value;
            internal readonly int Key;
            internal WheelDpi(string path,int key,byte[] value)
            {
                Path=path;
                Key=key;
                Value=(byte[])value.Clone();
            }
            internal byte[] Target(int delta)
            {
                var result=(byte[])Value.Clone();
                // Preserve the difference between the axes at the limits too.
                int x=Word(Value,1),y=Word(Value,3);
                delta=Math.Max(100-Math.Min(x,y),Math.Min(30000-Math.Max(x,y),delta));
                PutWord(result,1,x+delta);
                PutWord(result,3,y+delta);
                return result;
            }
            internal string Label(int delta)
            {
                var result=Target(delta);
                result[0]=0;
                return FormatDpi(result);
            }
        }

        internal static WheelDpi ReadWheelDpi(string path,int key,QuerySetting get)
        {
            var active=get(5,0x84,0);
            if (key<1 || key>10 || active==null || active.Length!=1 || active[0]<1 || active[0]>5)
                throw new IOException("Не удалось определить активный слот Basilisk.");
            byte slot=active[0];
            int trigger=BasiliskActions.Keyboard(0,BasiliskActions.Usage(BasiliskLocalBinding.Trigger(key,true)));
            foreach (byte bank in new byte[]{slot,0})
            {
                var binding=get(2,0x8c,10,bank,ButtonIds[key],0);
                if (binding==null || binding.Length!=10 || binding[0]!=bank || binding[1]!=ButtonIds[key] ||
                    binding[2]>1 || DecodeAction(binding)!=trigger)
                    throw new IOException("Сначала примените назначение кнопки №"+(key+1)+" к мыши.");
            }
            var scalar=new Setting{Type=4,Command=5,Target=new byte[]{slot,0,0,0,0,0,0}};
            var value=scalar.Read(get);
            CheckSlot(get,slot);
            return new WheelDpi(path,key,value);
        }

        internal static void ApplyWheelDpi(WheelDpi before,int delta,string path,QuerySetting get,
            Action<byte,byte,byte[]> write,Action check)
        {
            if (before==null || path!=before.Path || delta < -8000 || delta>8000 || delta%50!=0)
                throw new IOException("Изменился приёмник или шаг DPI.");
            var target=before.Target(delta);
            if (target.SequenceEqual(before.Value)) return;
            check();
            var now=ReadWheelDpi(path,before.Key,get);
            if (!now.Value.SequenceEqual(before.Value)) throw new IOException("Слот или DPI изменился. Повторите настройку.");
            check();
            try
            {
                write(4,5,target);
                var actual=ReadWheelDpi(path,before.Key,get);
                if (!actual.Value.SequenceEqual(target)) throw new IOException("Мышь не подтвердила новый DPI.");
                check();
            }
            catch (Exception error)
            {
                if (!(error is IOException || error is OperationCanceledException)) throw;
                try
                {
                    var current=ReadWheelDpi(path,before.Key,get);
                    if (current.Value.SequenceEqual(target))
                    {
                        try { write(4,5,before.Value); }
                        catch (IOException) { }
                        current=ReadWheelDpi(path,before.Key,get);
                    }
                    if (!current.Value.SequenceEqual(before.Value)) throw new IOException();
                }
                catch (IOException) { throw new IOException("Возврат DPI не подтверждён. Проверьте активный слот.",error); }
                if (error is OperationCanceledException) throw;
                throw new IOException(error.Message+" Исходный DPI подтверждён.",error);
            }
        }

        internal static WheelDpi ReadWheelDpi(int key)
        {
            return WithReceiver((path,get,write)=>ReadWheelDpi(path,key,get));
        }
        internal static void ApplyWheelDpi(WheelDpi before,int delta,Action check)
        {
            WithReceiver((path,get,write)=>{ ApplyWheelDpi(before,delta,path,get,write,check); return true; });
        }
    }

    // One edit per press. Raw Input never suppresses normal mouse messages or writes per tick.
    internal sealed class BasiliskDpiWheel : IDisposable
    {
        internal const string Kind="dpiWheel";
        internal static readonly string[] Steps={"50","100","200","400"};
        internal static bool Valid(string value) { return Array.IndexOf(Steps,value)>=0; }

        private readonly Platform system;
        private readonly IntPtr window;
        private readonly int step;
        private readonly long start;
        private readonly BasiliskDpiMeter.MouseRegistration registration;
        private readonly TaskCompletionSource<int> released=new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        private bool listening,borrowed;
        private string inputPath,lastLabel;
        private IntPtr device;
        private int units;
        private volatile string result;
        private bool disposed;
        private volatile BasiliskCharge.WheelDpi initial;

        internal BasiliskDpiWheel(IntPtr owner,Platform platform,int step,long now)
        {
            this.step=step;
            start=now;
            window=owner;
            system=platform;
            registration=new BasiliskDpiMeter.MouseRegistration(system,0x100);
        }

        internal Task<string> Start(int key,CancellationToken token,Action check)
        {
            borrowed=HasMouseListener();
            if (!borrowed)
            {
                string error=registration.Start(window);
                if (error!=null) return Task.FromResult(error);
            }
            listening=true;
            return Task.Run(async delegate {
                try
                {
                    token.ThrowIfCancellationRequested();
                    check();
                    initial=system.ReadDpi(key);
                    int delta;
                    using (token.Register(()=>released.TrySetCanceled()))
                        delta=await released.Task.ConfigureAwait(false);
                    token.ThrowIfCancellationRequested();
                    check();
                    if (delta==0)
                    {
                        result="Нет полного шага";
                        return null;
                    }
                    if (!system.SameReceiver(initial.Path,inputPath))
                        return "Колесо не относится к активному приёмнику Basilisk.";
                    system.Apply(initial,delta,check);
                    result=initial.Target(delta).SequenceEqual(initial.Value) ? "Предел диапазона" : "Мышь подтвердила DPI";
                    return null;
                }
                catch (OperationCanceledException) { return null; }
                catch (Exception error) { return "Регулировка DPI. "+error.Message; }
            });
        }

        private bool HasMouseListener()
        {
            var entries=system.Registrations();
            return window!=IntPtr.Zero && entries!=null &&
                entries.Any(e=>e.Page==1 && e.Usage==2 && e.Target==window && e.Flags==0x100);
        }

        internal void Process(ref Message message)
        {
            if (!listening || message.Msg!=0xff || message.HWnd!=window ||
                (message.WParam!=IntPtr.Zero && message.WParam!=new IntPtr(1))) return;
            BasiliskDpiMeter.Packet packet;
            if (!system.Read(message.LParam,out packet) || packet.Header.Type!=0 ||
                packet.Header.Param!=message.WParam || packet.Header.Device==IntPtr.Zero ||
                (packet.Buttons&0xc00)!=0x400 || (device!=IntPtr.Zero && device!=packet.Header.Device)) return;
            int delta=unchecked((short)(packet.Buttons>>16));
            if (delta==0) return;
            string path=system.Path(packet.Header.Device);
            if (!Wireless(path) || (inputPath!=null && !String.Equals(path,inputPath,StringComparison.OrdinalIgnoreCase))) return;
            device=packet.Header.Device;
            inputPath=path;
            units=Math.Max(-2400,Math.Min(2400,units+delta));
        }

        internal bool Tick(long now,bool down)
        {
            if (now-start>=10000) return false;
            if (!listening) return true;
            int delta=(units/120)*step;
            var state=initial;
            if (!down)
            {
                listening=false;
                if (borrowed ? !HasMouseListener() : !registration.Stop()) return false;
                released.TrySetResult(delta);
            }
            string text=!down ? "Проверка DPI…" : state==null ? "Чтение DPI…" : state.Label(delta);
            if (text!=lastLabel) { system.Display(text); lastLabel=text; }
            return true;
        }

        public void Dispose()
        {
            if (disposed) return;
            disposed=true;
            listening=false;
            registration.Stop();
            released.TrySetCanceled();
            if (result!=null) system.Finish(initial.Label((units/120)*step),result);
            system.Hide();
        }

        private static bool Wireless(string path)
        {
            return BasiliskDpiMeter.Matches(path) && path.Split('#')[1].Split('&')[1].Equals("PID_00AB",StringComparison.OrdinalIgnoreCase);
        }

        internal class Platform : BasiliskDpiMeter.Platform
        {
            private Indicator indicator;
            [ThreadStatic] private static Indicator last;
            internal virtual BasiliskCharge.WheelDpi ReadDpi(int key) { return BasiliskCharge.ReadWheelDpi(key); }
            internal virtual void Apply(BasiliskCharge.WheelDpi before,int delta,Action check)
            { BasiliskCharge.ApplyWheelDpi(before,delta,check); }

            internal virtual void Display(string text)
            {
                if (last!=null) { last.Dispose(); last=null; }
                if (indicator==null) indicator=new Indicator();
                indicator.UpdateValue(text);
            }

            internal virtual void Finish(string value,string message)
            {
                if (indicator==null) return;
                var shown=indicator;
                indicator=null;
                last=shown;
                shown.Disposed+=delegate { if (last==shown) last=null; };
                shown.Finish(value,message);
            }

            internal virtual void Hide() { if (indicator!=null) indicator.Dispose(); indicator=null; }

            internal virtual bool SameReceiver(string feature,string raw)
            {
                if (!Wireless(feature) || !Wireless(raw)) return false;
                if (String.Equals(feature.Substring(4),raw.Substring(4),StringComparison.OrdinalIgnoreCase)) return true;
                string receiver=Receiver(feature);
                return receiver!=null && String.Equals(receiver,Receiver(raw),StringComparison.OrdinalIgnoreCase);
            }

            // Feature and wheel collections can have different MI and Col suffixes.
            internal virtual string Receiver(string path)
            {
                var parts=path.Split('#');
                uint node;
                if (CM_Locate_DevNode(out node,@"HID\"+parts[1]+@"\"+parts[2],0)!=0) return null;
                var id=new StringBuilder(256);
                for (int i=0;i<6;i++)
                {
                    if (CM_Get_Parent(out node,node,0)!=0 || CM_Get_Device_ID(node,id,(uint)id.Capacity,0)!=0) break;
                    string value=id.ToString();
                    if (value.StartsWith(@"USB\VID_1532&PID_00AB\",StringComparison.OrdinalIgnoreCase)) return value;
                }
                return null;
            }
            [DllImport("cfgmgr32.dll",EntryPoint="CM_Locate_DevNodeW",CharSet=CharSet.Unicode)]
            private static extern uint CM_Locate_DevNode(out uint node,string instanceId,uint flags);
            [DllImport("cfgmgr32.dll")]
            private static extern uint CM_Get_Parent(out uint parent,uint node,uint flags);
            [DllImport("cfgmgr32.dll",EntryPoint="CM_Get_Device_IDW",CharSet=CharSet.Unicode)]
            private static extern uint CM_Get_Device_ID(uint node,StringBuilder id,uint length,uint flags);
        }

        private sealed class Indicator : Form
        {
            private readonly System.Windows.Forms.Timer dismiss=new System.Windows.Forms.Timer { Interval=2200 };
            private readonly Label value=new Label();
            private readonly Label hint=new Label();
            internal Indicator()
            {
                dismiss.Tick+=delegate { Dispose(); };
                FormBorderStyle=FormBorderStyle.None;
                ShowInTaskbar=false;
                Opacity=.96;
                StartPosition=FormStartPosition.Manual;
                BackColor=MouseUi.Card;
                ClientSize=new Size(292,74);
                value.SetBounds(0,4,292,40);
                value.TextAlign=ContentAlignment.MiddleCenter;
                value.ForeColor=MouseUi.Green;
                value.Font=new Font("Segoe UI",15,FontStyle.Bold);
                Controls.Add(value);
                hint.ForeColor=MouseUi.Ink;
                hint.TextAlign=ContentAlignment.MiddleCenter;
                hint.Bounds=new Rectangle(0,44,292,24);
                Controls.Add(hint);
            }
            [DllImport("user32.dll")]
            private static extern bool SetWindowPos(IntPtr window,IntPtr after,int x,int y,int width,int height,uint flags);
            protected override bool ShowWithoutActivation { get { return true; } }
            protected override CreateParams CreateParams
            {
                get { var p=base.CreateParams; p.ExStyle|=0x080800a0; return p; }
            }
            internal void UpdateValue(string text)
            {
                value.Text=text;
                hint.Text=text=="Проверка DPI…" ? "Esc — отмена" : "Отпустить — применить   ·   Esc — отмена";
                if (Visible) return;
                var area=Screen.FromPoint(Cursor.Position).WorkingArea;
                Location=new Point(area.Left+(area.Width-Width)/2,area.Top+32);
                Show();
                // Setting TopMost before Show can activate the indicator on Windows
                // and cancel the adjustment on the next foreground check.
                const uint NoMove=2,NoSize=1,NoActivate=16;
                SetWindowPos(Handle,new IntPtr(-1),0,0,0,0,NoMove|NoSize|NoActivate);
            }
            internal void Finish(string text,string message)
            {
                UpdateValue(text);
                hint.Text=message;
                dismiss.Start();
            }
            protected override void Dispose(bool disposing)
            {
                if (disposing && !IsDisposed) { dismiss.Dispose(); value.Font.Dispose(); }
                base.Dispose(disposing);
            }
        }
    }
}
