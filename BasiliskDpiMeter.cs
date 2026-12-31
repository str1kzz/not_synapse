using System;
using System.Collections.Generic;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;

namespace BarracudaOverlay
{
    internal sealed class BasiliskDpiMeter : Form
    {
        private readonly MouseUi ui;
        private readonly Session measurement;
        private readonly NumericUpDown distance,referenceX,referenceY;
        private readonly MouseButton x,y,pair,toggle,retry;
        private readonly MouseButton[] presets;
        private static readonly decimal[] Lengths={100m,210m,105m,85.6m};
        private readonly Label result,length,counts,status,deviation;
        private readonly Timer refresh=new Timer { Interval=100 };
        private bool paired=true,vertical;
        private double? measuredX,measuredY;
        private IntPtr firstDevice;
        private int ticks;
        private const int WidthUnits=548,HeightUnits=530;
        private const string ReleaseError="Регистрация мыши в Windows изменилась или недоступна. Повторите попытку.";

        internal static void Open(Form owner,float scale,int referenceX=0,int referenceY=0)
        {
            var area=Screen.FromControl(owner).WorkingArea;
            scale=Math.Min(scale,Math.Min((area.Width-16)/(float)WidthUnits,(area.Height-16)/(float)HeightUnits));
            BasiliskChromaInput.DuringMeasurement(delegate {
                using (var dialog=new BasiliskDpiMeter(scale,new Platform(),referenceX,referenceY))
                    dialog.ShowDialog(owner);
            });
        }

        internal BasiliskDpiMeter(float scale,Platform system,int referenceX=0,int referenceY=0)
        {
            ui=new MouseUi(scale);
            measurement=new Session(system);
            NocturneHelp.Install(this);
            AutoScaleMode=AutoScaleMode.None;
            FormBorderStyle=FormBorderStyle.None;
            StartPosition=FormStartPosition.CenterParent;
            ShowInTaskbar=false;
            BackColor=MouseUi.Page;
            DoubleBuffered=true;
            Text=AccessibleName="Проверка DPI";
            ClientSize=new Size(ui.S(WidthUnits),ui.S(HeightUnits));
            using (var path=NocturneTheme.Rounded(ClientRectangle,ui.S(16))) Region=new Region(path);
            ui.Label(this,Text+"  ·  Basilisk",20,12,440,32,19,true);
            var close=ui.Button(this,"×",496,12,32,32,Close,MouseStyle.Close,false,21);
            close.AccessibleName="Закрыть";
            ui.Note(this,"Совместите центр колеса с началом отрезка. Нажмите пробел, доведите центр колеса до конца отрезка и снова нажмите пробел.",20,48,508);
            ui.Label(this,"Ось движения",20,91,320,24,14,true);
            ui.Label(this,"Расстояние, мм",375,91,153,24,14,true);
            pair=ui.Button(this,"X → Y",20,119,99,36,()=>Axis(false,true),MouseStyle.Segment,true);
            x=ui.Button(this,"X  ·  Вбок",127,119,105,36,()=>Axis(false,false),MouseStyle.Segment);
            y=ui.Button(this,"Y  ·  Вперёд",240,119,118,36,()=>Axis(true,false),MouseStyle.Segment);
            distance=ui.Put(this,new MouseStepper {
                Minimum=10,Maximum=1000,DecimalPlaces=1,Value=100,Increment=1,
                Font=ui.Face(17),TextAlign=HorizontalAlignment.Center,AccessibleName="Расстояние в миллиметрах",
                BackColor=MouseUi.Inset,ForeColor=MouseUi.Ink },375,121,153,34);
            presets=new[]{
                Preset(0,"100 мм",20,84,"Отмерьте 10 см по линейке."),
                Preset(1,"А4 · 210 мм",112,120,"Используйте короткую сторону листа А4."),
                Preset(2,"½ А4 · 105 мм",240,132,"Сложите лист А4 вдоль длинной стороны. Ширина станет 105 мм."),
                Preset(3,"Карта · 85,6 мм",380,148,"Используйте длинный край стандартной пластиковой карты.")
            };
            var card=ui.Put(this,new MousePanel(ui.S(12),MouseUi.Card,MouseUi.Line),20,212,508,159);
            ui.Label(card,"Ориентир",14,9,92,32,14,true);
            ui.Label(card,"X",115,9,22,32,14,true);
            ui.Label(card,"Y",310,9,22,32,14,true);
            this.referenceX=Reference(card,"X",140,referenceX);
            this.referenceY=Reference(card,"Y",335,referenceY);
            result=ui.Label(card,"",14,47,335,37,20,true,MouseUi.Green);
            length=ui.Label(card,"",352,47,142,37,14,true,MouseUi.Ink,true);
            counts=ui.Label(card,"",14,87,480,26,14,false,MouseUi.Muted);
            deviation=ui.Label(card,"",14,119,480,26,14,false,MouseUi.Ink);
            status=ui.Put(this,new Label { Font=ui.Face(14),ForeColor=MouseUi.Muted,
                AccessibleName="Состояние измерения",UseMnemonic=false,
                TextAlign=ContentAlignment.MiddleLeft },20,377,508,58);
            ui.Label(this,"Только в активном окне. Настройки мыши и Windows не меняются.",20,439,508,22,13,false,MouseUi.Muted);
            var cancel=ui.Button(this,"Закрыть",20,474,120,36,Close,MouseStyle.Secondary);
            retry=ui.Button(this,"Сначала",151,474,132,36,ResetResult,MouseStyle.Secondary);
            toggle=ui.Button(this,"",294,474,234,36,Toggle,MouseStyle.Primary);
            Hint("Два прохода","Сначала измерьте X, затем Y той же мышью. Между проходами верните её на старт.",pair);
            Hint("Ось движения","Для X ведите мышь вправо или влево. Для Y ведите её от себя или к себе.",x,y);
            Hint("Расстояние","Введите длину одного прохода в миллиметрах. Для точности используйте 100 мм или больше.",distance);
            Hint("Измерение","Пробел запускает или завершает замер. Клавиша Esc отменяет его. Обратное движение вычитается.",toggle);
            Hint("Закрыть","Прерывает замер и закрывает окно.",cancel,close);
            Hint("Сначала","Сбросить результаты обоих проходов. Расстояние и ориентиры сохранятся.",retry);
            distance.ValueChanged+=delegate { if (!measurement.Running) ResetResult(); };
            refresh.Tick+=delegate { RefreshMeasurement(); };
            ResetResult();
        }

        private MouseButton Preset(int index,string title,int left,int width,string help)
        {
            var button=ui.Button(this,title,left,165,width,34,()=>distance.Value=Lengths[index],MouseStyle.Segment);
            Hint(title,help+" Двигайте мышь по коврику, не поворачивая корпус.",button);
            return button;
        }

        private NumericUpDown Reference(Control card,string axis,int left,int value)
        {
            var reference=ui.Put(card,new MouseStepper {
                Minimum=0,Maximum=30000,Increment=100,Value=BasiliskProfile.ValidDpi(value) ? value : 0,
                Font=ui.Face(16),TextAlign=HorizontalAlignment.Center,AccessibleName="Ориентир DPI "+axis,
                BackColor=MouseUi.Inset,ForeColor=MouseUi.Ink },left,11,159,30);
            Hint("Ориентир DPI","Укажите ожидаемое значение по оси "+axis+". Ноль отключает сравнение по этой оси.",reference);
            reference.ValueChanged+=delegate { if (!measurement.Running) ResetResult(); };
            return reference;
        }

        internal void RefreshMeasurement()
        {
            if (!measurement.Running) return;
            if (!measurement.Active) { Cancel("Замер отменён при смене окна."); return; }
            if (++ticks%5==0 && !measurement.Registered) { Cancel(ReleaseError); return; }
            UpdateResult();
        }

        private static void Hint(string title,string text,params Control[] targets)
        {
            foreach (var target in targets)
                NocturneHelp.Bind(target,()=>new HelpTopic(title,text,"Доступно для Basilisk V3 Pro 30K через USB или приёмник 2,4 ГГц."));
        }

        private bool Complete { get { return vertical ? measuredY.HasValue : measuredX.HasValue; } }
        private string CurrentAxis { get { return vertical ? "Y" : "X"; } }
        private long Primary { get { return vertical ? measurement.Y : measurement.X; } }
        private string Direction { get { return vertical ? "от себя или к себе" : "вправо или влево"; } }

        private void Axis(bool useY,bool both)
        {
            if (measurement.Running || paired==both && (both || vertical==useY)) return;
            paired=both;
            vertical=useY;
            pair.SetSelected(paired);
            x.SetSelected(!paired && !vertical);
            y.SetSelected(!paired && vertical);
            ResetResult();
        }

        private void ResetResult()
        {
            if (paired) vertical=false;
            firstDevice=IntPtr.Zero;
            measuredX=measuredY=null;
            SetRunning(false);
            ShowValues(null);
            counts.Text="Смещение    X   —        Y   —";
            status.Text=(paired ? "Первый проход по X. " : "")+"Ведите мышь "+Direction+
                (distance.Value==210 ? " вдоль короткой стороны А4." : " на "+distance.Value.ToString("0.#")+" мм.")+
                " Не поворачивайте корпус.";
        }

        private static string Difference(double? measured,decimal reference)
        {
            if (!measured.HasValue || reference==0) return "—";
            return (100*(measured.Value/(double)reference-1)).ToString("+0.0;-0.0;0.0")+" %";
        }

        private void ShowValues(double? live)
        {
            double? dx=vertical ? measuredX : live ?? measuredX;
            double? dy=vertical ? live ?? measuredY : measuredY;
            string vx=dx.HasValue ? dx.Value.ToString("N0") : "—";
            string vy=dy.HasValue ? dy.Value.ToString("N0") : "—";
            result.Text=(paired ? "X  "+vx+"      Y  "+vy : CurrentAxis+"  "+(vertical ? vy : vx))+"  DPI";
            deviation.Text=referenceX.Value==0 && referenceY.Value==0 ?
                "Для оценки отклонения укажите ориентиры вместо 0." :
                "Отклонение от ориентира    X  "+Difference(dx,referenceX.Value)+"      Y  "+Difference(dy,referenceY.Value);
        }

        private double Drift()
        {
            // Count maximum sideways excursion even when the path returns to the ruler.
            // Split X/Y sensitivity requires comparing distances, not raw counts.
            double cross=vertical ? measurement.PeakX : measurement.PeakY;
            if (referenceX.Value>0 && referenceY.Value>0)
                cross*=vertical ? (double)(referenceY.Value/referenceX.Value) : (double)(referenceX.Value/referenceY.Value);
            return Primary==0 ? 0 : 100*cross/Math.Abs((double)Primary);
        }

        private string Problem()
        {
            if (measurement.Device==IntPtr.Zero)
                return measurement.OtherMouse ? "Двигалась другая мышь. Используйте Basilisk по USB или через приёмник 2,4 ГГц." :
                    "Нет движения Basilisk. Проверьте подключение и повторите замер.";
            if (firstDevice!=IntPtr.Zero && firstDevice!=measurement.Device)
                return "Для Y нужна та же Basilisk, что и для X. Если сменили подключение, нажмите «Сначала».";
            if (Primary==0) return "Нет смещения по "+CurrentAxis+". Ведите мышь "+Direction+".";
            if (Drift()>10) return "Уход вбок больше 10 %. Повторите проход по "+CurrentAxis+" по прямой.";
            return null;
        }

        private bool Starting()
        {
            if (!measurement.Running || measurement.Device==IntPtr.Zero) return false;
            // A few uneven counts at rest produce misleading drift percentages.
            decimal reference=vertical ? referenceY.Value : referenceX.Value;
            double threshold=reference>0 ? (double)reference*Math.Min(10,(double)distance.Value*.1)/25.4 : 30;
            return Math.Max(measurement.PeakX,measurement.PeakY)<threshold;
        }

        private string CheckLength()
        {
            string message="";
            if (measuredX.HasValue && referenceX.Value>0 && Math.Abs(measuredX.Value/(double)referenceX.Value-1)>.15)
                message+=" X ≈ "+(measuredX.Value*(double)distance.Value/(double)referenceX.Value).ToString("0.#")+" мм.";
            if (measuredY.HasValue && referenceY.Value>0 && Math.Abs(measuredY.Value/(double)referenceY.Value-1)>.15)
                message+=" Y ≈ "+(measuredY.Value*(double)distance.Value/(double)referenceY.Value).ToString("0.#")+" мм.";
            return message=="" ? null : "Проверьте длину прохода. По ориентирам"+message+" Пробел повторит замер.";
        }

        private void UpdateResult()
        {
            if (Starting())
            {
                ShowValues(null);
                counts.Text="Смещение   X  "+measurement.X+"     Y  "+measurement.Y;
                status.Text="Начало прохода по "+CurrentAxis+". Ведите мышь "+Direction+".";
                return;
            }
            string error=Problem();
            ShowValues(error==null ? (double?)Dpi(Primary,distance.Value) : null);
            counts.Text="Смещение   X  "+measurement.X+"     Y  "+measurement.Y+
                (Primary==0 ? "" : "     ·     Уход вбок  "+Drift().ToString("0.#")+" %");
            if (measurement.Running)
                status.Text=measurement.Device!=IntPtr.Zero || measurement.OtherMouse ?
                    error ?? "Замер по "+CurrentAxis+". Пробел завершает проход, Esc отменяет его." :
                    "Ведите Basilisk "+Direction+" на "+distance.Value.ToString("0.#")+" мм. Завершите пробелом.";
        }

        private void SetRunning(bool running)
        {
            refresh.Enabled=running;
            pair.Enabled=x.Enabled=y.Enabled=distance.Enabled=referenceX.Enabled=referenceY.Enabled=!running;
            for(int i=0;i<presets.Length;i++)
            {
                presets[i].Enabled=!running;
                presets[i].SetSelected(distance.Value==Lengths[i]);
            }
            retry.Enabled=!running && (measuredX.HasValue || measuredY.HasValue);
            length.Text=(paired ? (vertical ? "2/2" : "1/2") : CurrentAxis)+"   ·   "+distance.Value.ToString("0.#")+" мм";
            toggle.Text=toggle.AccessibleName=(running ? "Завершить "+CurrentAxis :
                Complete ? "Повторить "+(paired ? "X → Y" : CurrentAxis) : "Начать "+CurrentAxis)+"  ·  Пробел";
        }

        private void Toggle()
        {
            if (measurement.Running)
            {
                if (!measurement.Active) { Cancel("Замер отменён при смене окна."); return; }
                bool valid=measurement.Stop();
                UpdateResult();
                string problem=valid ? Problem() : ReleaseError;
                if (problem!=null)
                {
                    status.Text=problem;
                }
                else
                {
                    double dpi=Dpi(Primary,distance.Value);
                    if (vertical) measuredY=dpi;
                    else measuredX=dpi;
                    if (paired && !vertical)
                    {
                        firstDevice=measurement.Device;
                        vertical=true;
                        status.Text="Верните мышь на старт. "+(distance.Value==210 || distance.Value==105 ? "Поверните лист на 90°, мышь оставьте прямо. " : "")+
                            "Пробел → "+distance.Value.ToString("0.#")+" мм от себя или к себе → пробел.";
                    }
                    else status.Text=CheckLength() ?? "Замер завершён. Пробел повторит проверку на том же расстоянии.";
                }
                SetRunning(false);
                ShowValues(null);
                return;
            }
            if (referenceX.Value>0 && referenceX.Value<100 || referenceY.Value>0 && referenceY.Value<100)
            {
                status.Text="Укажите ориентир от 100 до 30 000 DPI или 0, чтобы отключить сравнение.";
                return;
            }
            if (Complete) ResetResult();
            string issue=measurement.Start(Handle);
            if (issue!=null) { status.Text=issue; return; }
            ticks=0;
            SetRunning(true);
            UpdateResult();
        }

        private void Cancel(string reason)
        {
            bool removed=measurement.Stop();
            SetRunning(false);
            ShowValues(null);
            counts.Text="Смещение    X   —        Y   —";
            status.Text=removed ? reason : ReleaseError;
        }

        protected override bool ProcessCmdKey(ref Message msg,Keys keys)
        {
            if (keys!=Keys.Space && keys!=Keys.Escape) return base.ProcessCmdKey(ref msg,keys);
            if ((msg.LParam.ToInt64()&0x40000000)!=0) return true;
            if (keys==Keys.Space) Toggle();
            else if (measurement.Running) Cancel("Замер отменён.");
            else Close();
            return true;
        }

        protected override void WndProc(ref Message message)
        {
            if (message.Msg==0x00ff && measurement!=null && measurement.Running)
            {
                string error=measurement.Input(message.WParam,message.LParam);
                if (error!=null) Cancel(error);
            }
            // Foreground WM_INPUT requires normal DefWindowProc cleanup.
            base.WndProc(ref message);
        }

        protected override void OnDeactivate(EventArgs e)
        {
            if (measurement.Running) Cancel("Замер отменён при смене окна.");
            base.OnDeactivate(e);
        }

        protected override void OnHandleDestroyed(EventArgs e)
        {
            refresh.Stop();
            measurement.Stop();
            base.OnHandleDestroyed(e);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            MouseUi.Box(e.Graphics,ClientRectangle,ui.S(16),Color.Transparent,MouseUi.C(0x454e59));
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) { measurement.Stop(); refresh.Dispose(); }
            base.Dispose(disposing);
            if (disposing) ui.Dispose();
        }

        internal static double Dpi(long delta,decimal millimeters)
        {
            if (millimeters<10 || millimeters>1000) throw new ArgumentOutOfRangeException("millimeters");
            return Math.Abs((double)delta)*25.4/(double)millimeters;
        }

        internal static bool Matches(string path)
        {
            if (String.IsNullOrEmpty(path)) return false;
            string[] parts=path.Split('#');
            if (parts.Length<3 || !(parts[0].Equals(@"\\?\HID",StringComparison.OrdinalIgnoreCase) ||
                parts[0].Equals(@"\??\HID",StringComparison.OrdinalIgnoreCase))) return false;
            var ids=parts[1].Split('&');
            return ids.Length>=2 && ids[0].Equals("VID_1532",StringComparison.OrdinalIgnoreCase) &&
                (ids[1].Equals("PID_00AA",StringComparison.OrdinalIgnoreCase) ||
                ids[1].Equals("PID_00AB",StringComparison.OrdinalIgnoreCase));
        }

        internal sealed class Session
        {
            private readonly Platform system;
            private readonly Dictionary<IntPtr,bool> sources=new Dictionary<IntPtr,bool>();
            private readonly MouseRegistration registration;
            internal bool Running { get; private set; }
            internal long X,Y;
            internal double PeakX,PeakY;
            internal bool OtherMouse { get; private set; }
            internal IntPtr Device { get; private set; }
            internal bool Active { get { return Running && system.Foreground()==registration.Target; } }
            internal bool Registered { get { return registration.Registered; } }

            internal Session(Platform system)
            {
                this.system=system;
                registration=new MouseRegistration(system,0);
            }

            internal string Start(IntPtr window)
            {
                if (Running) return "Замер уже идёт.";
                if (window==IntPtr.Zero || system.Foreground()!=window) return "Активируйте окно измерения.";
                string error=registration.Start(window);
                if (error!=null) return error;
                if (system.Foreground()!=window) { Stop(); return "Замер отменён при смене окна."; }
                sources.Clear();
                Device=IntPtr.Zero;
                X=Y=0;
                PeakX=PeakY=0;
                OtherMouse=false;
                Running=true;
                return null;
            }

            internal string Input(IntPtr code,IntPtr raw)
            {
                if (!Running || code!=IntPtr.Zero) return null;
                if (!Active) return "Замер отменён при смене окна.";
                Packet packet;
                if (!system.Read(raw,out packet)) return "Не удалось прочитать перемещение мыши. Повторите замер.";
                var header=packet.Header;
                if (header.Type!=0 || header.Param!=IntPtr.Zero || header.Device==IntPtr.Zero ||
                    (packet.Flags&1)!=0 || (packet.X==0 && packet.Y==0)) return null;
                bool accepted;
                if (!sources.TryGetValue(header.Device,out accepted))
                    sources[header.Device]=accepted=Matches(system.Path(header.Device));
                if (!accepted) { OtherMouse=true; return null; }
                if (Device!=IntPtr.Zero && Device!=header.Device)
                    return "Обнаружено движение двух мышей Basilisk. Повторите замер с одной мышью.";
                Device=header.Device;
                X+=packet.X;
                Y+=packet.Y;
                PeakX=Math.Max(PeakX,Math.Abs((double)X));
                PeakY=Math.Max(PeakY,Math.Abs((double)Y));
                return null;
            }

            internal bool Stop()
            {
                Running=false;
                sources.Clear();
                return registration.Stop();
            }
        }

        // Raw Input permits one mouse target per process. Cooperate with the
        // opt-in lighting listener without replacing registrations from other code.
        internal sealed class MouseRegistration
        {
            private readonly Platform system;
            private readonly uint flags;
            internal IntPtr Target { get; private set; }
            internal MouseRegistration(Platform system,uint flags)
            {
                this.system=system;
                this.flags=flags;
            }

            private bool Ours(Registration e)
            {
                return e.Page==1 && e.Usage==2 && e.Target==Target && e.Flags==flags;
            }

            internal bool Registered
            {
                get
                {
                    if (Target==IntPtr.Zero) return false;
                    var entries=system.Registrations();
                    return entries!=null && Array.Exists(entries,Ours);
                }
            }

            internal string Start(IntPtr window)
            {
                if (window==IntPtr.Zero) return "Окно для регистрации мыши недоступно.";
                if (Target!=IntPtr.Zero && !Stop()) return ReleaseError;
                var entries=system.Registrations();
                if (entries==null) return "Не удалось проверить регистрацию мыши в Windows.";
                if (Array.Exists(entries,e=>e.Page==1 && (e.Usage==2 || e.Usage==0)))
                    return "В этой программе мышь уже используется для Raw Input.";
                if (!system.Register(new Registration { Page=1,Usage=2,Target=window,Flags=flags }))
                    return "Windows не разрешила получение событий мыши.";
                Target=window;
                if (!Registered) { Stop(); return ReleaseError; }
                return null;
            }

            internal bool Stop()
            {
                if (Target==IntPtr.Zero) return true;
                var entries=system.Registrations();
                if (entries==null) return false;
                if (!Array.Exists(entries,Ours))
                {
                    Target=IntPtr.Zero;
                    return false;
                }
                // RIDEV_REMOVE requires a null target. Never remove another window's registration.
                if (!system.Register(new Registration { Page=1,Usage=2,Flags=1 })) return false;
                entries=system.Registrations();
                if (entries==null || Array.Exists(entries,Ours)) return false;
                Target=IntPtr.Zero;
                return true;
            }
        }

        [StructLayout(LayoutKind.Sequential)]
        internal struct Registration
        {
            internal ushort Page,Usage;
            internal uint Flags;
            internal IntPtr Target;
        }

        [StructLayout(LayoutKind.Sequential)]
        internal struct Header
        {
            internal uint Type,Size;
            internal IntPtr Device,Param;
        }

        [StructLayout(LayoutKind.Sequential)]
        internal struct Packet
        {
            internal Header Header;
            internal ushort Flags;
            internal uint Buttons,RawButtons;
            internal int X,Y;
            internal uint Extra;
        }

        internal class Platform
        {
            private static readonly uint RegistrationSize=(uint)Marshal.SizeOf(typeof(Registration));
            private static readonly uint HeaderSize=(uint)Marshal.SizeOf(typeof(Header));
            private static readonly uint PacketSize=(uint)Marshal.SizeOf(typeof(Packet));
            internal virtual IntPtr Foreground() { return GetForegroundWindow(); }

            internal virtual Registration[] Registrations()
            {
                uint count=0;
                if (GetRegisteredRawInputDevices(null,ref count,RegistrationSize)==uint.MaxValue || count>1024) return null;
                if (count==0) return new Registration[0];
                var devices=new Registration[count];
                uint read=GetRegisteredRawInputDevices(devices,ref count,RegistrationSize);
                return read==devices.Length ? devices : null;
            }

            internal virtual bool Register(Registration device)
            {
                return RegisterRawInputDevices(new[]{device},1,RegistrationSize);
            }

            internal virtual bool Read(IntPtr raw,out Packet packet)
            {
                uint size=PacketSize;
                uint read=GetRawInputData(raw,0x10000003,out packet,ref size,HeaderSize);
                return read!=uint.MaxValue && read>=HeaderSize &&
                    (packet.Header.Type!=0 || (read==PacketSize && packet.Header.Size==read));
            }

            internal virtual string Path(IntPtr device)
            {
                uint chars=0;
                if (GetRawInputDeviceInfo(device,0x20000007,null,ref chars)==uint.MaxValue ||
                    chars==0 || chars>32768) return null;
                var path=new StringBuilder((int)chars);
                return GetRawInputDeviceInfo(device,0x20000007,path,ref chars)==uint.MaxValue ? null : path.ToString();
            }

            [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
            [DllImport("user32.dll")] private static extern uint GetRegisteredRawInputDevices(
                [Out] Registration[] devices,ref uint count,uint size);
            [DllImport("user32.dll")] private static extern bool RegisterRawInputDevices(
                [In] Registration[] devices,uint count,uint size);
            [DllImport("user32.dll")] private static extern uint GetRawInputData(
                IntPtr handle,uint command,out Packet packet,ref uint size,uint headerSize);
            [DllImport("user32.dll",CharSet=CharSet.Unicode)] private static extern uint GetRawInputDeviceInfo(
                IntPtr handle,uint command,StringBuilder path,ref uint size);
        }
    }
}
