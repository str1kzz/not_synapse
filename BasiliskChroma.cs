using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Runtime.Serialization;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace BarracudaOverlay
{
    internal sealed partial class BasiliskProfile
    {
        [DataMember(EmitDefaultValue=false)] internal BasiliskChromaOptions GameChroma;
    }

    internal sealed partial class BasiliskProfiles
    {
        [DataMember(EmitDefaultValue=false)] internal BasiliskChromaOptions Chroma;
        internal bool UsesChroma { get { return Chroma!=null && Chroma.Enabled; } }
        internal bool UsesDirectFrames { get { return UsesChroma && Chroma.DirectUsb; } }

        // A legacy SDK preference is not consent to start another program or write a slot.
        // Normalize only the live application copy, never imported files or undo snapshots.
        internal static BasiliskProfiles LoadForApp(string path,out string error)
        {
            var data=Load(path,out error);
            if (data.UsesChroma && !data.Chroma.ExternalSdk && !data.UsesDirectFrames)
            {
                data.Chroma.Enabled=false;
                data.PauseLightRules=data.AutoLighting;
            }
            return data;
        }

        internal void UseLightingPreset(BasiliskChromaOptions options,double time)
        {
            if (options==null || !options.Valid()) throw new ArgumentException("Проверьте эффект.");
            // Hardware spectrum runs on the receiver without a frame loop. For other effects,
            // take one unscaled sample. The hardware sets brightness separately.
            if (options.Effect!="spectrum")
            {
                var sample=options.Copy();
                sample.Brightness=100;
                double age=time%(225.0/sample.Speed);
                var frame=sample.Render(time,(float)(.52+.47*Math.Sin(time*4)),age,age,false);
                int rim=0;
                for(int shift=0;shift<=16;shift+=8)
                {
                    int sum=0;
                    for(int i=0;i<BasiliskChromaFrames.RimCount;i++)
                        sum+=(frame[BasiliskChromaFrames.LedCell(i)]>>shift)&255;
                    rim|=((sum+BasiliskChromaFrames.RimCount/2)/BasiliskChromaFrames.RimCount)<<shift;
                }
                Current.Colors=new[]{frame[BasiliskChromaFrames.LedCell(BasiliskChromaFrames.WheelLed)],
                    frame[BasiliskChromaFrames.LedCell(BasiliskChromaFrames.LogoLed)],rim};
            }
            Current.Brightness=Enumerable.Repeat(options.Brightness,3).ToArray();
        }
    }

    [DataContract]
    internal sealed class BasiliskChromaOptions
    {
        internal static readonly string[] Effects={"static","spectrum","breathing","wave","fire","starlight","reactive","audio","ripple","custom"};
        internal static readonly string[] Names={"Статичный цвет","Спектр","Дыхание","Волна","Огонь","Мерцание звёзд","Реакция на нажатие","Аудиометр","Прилив от колеса","Свои цвета"};
        [DataMember] internal string Effect="wave";
        [DataMember] internal int Color=0x5bddff,Speed=100,Direction=1;
        [DataMember] internal volatile int Brightness=35;
        [DataMember] internal bool Enabled;
        [DataMember(EmitDefaultValue=false)] internal bool ExternalSdk;
        [DataMember(EmitDefaultValue=false)] internal bool DirectUsb;
        [DataMember(EmitDefaultValue=false)] internal int? FlameColor;
        [DataMember(EmitDefaultValue=false)] internal int[] LedColors;
        internal bool Reacts { get { return Effect=="reactive" || Effect=="ripple"; } }
        internal bool IsStatic { get { return Effect=="static" || Effect=="custom"; } }
        internal bool Valid()
        {
            return !(DirectUsb && ExternalSdk) && (!FlameColor.HasValue || FlameColor>=0 && FlameColor<=0xffffff) &&
                Effects.Contains(Effect) && Color>=0 && Color<=0xffffff && Brightness>=1 && Brightness<=100 &&
                (LedColors==null ? Effect!="custom" :
                    LedColors.Length==BasiliskChromaFrames.LedCount && LedColors.All(c=>c>=0 && c<=0xffffff)) &&
                Speed>=25 && Speed<=200 && (Direction==1 || Direction==-1);
        }
        internal BasiliskChromaOptions Copy()
        {
            var copy=(BasiliskChromaOptions)MemberwiseClone();
            if (LedColors!=null) copy.LedColors=(int[])LedColors.Clone();
            return copy;
        }
        internal int[] Render(double seconds,float peak,double click,double wheel,bool dark)
        {
            if (Effect=="custom") return BasiliskChromaFrames.RenderLeds(LedColors,dark ? 0 : Brightness);
            double ratio=Speed/100.0;
            var grid=BasiliskChromaFrames.Render(Effect,Color,dark ? 0 : Brightness,seconds*ratio,peak,click*ratio,wheel*ratio,Direction,FlameColor);
            return BasiliskChromaFrames.MapEffect(grid);
        }
    }

    internal sealed class BasiliskChroma : IDisposable
    {
        // Both editors run on the overlay thread. A test borrows the active worker,
        // never opens a second connection and is detached on reload or shutdown.
        private static BasiliskChroma active;
        private static Task draining=Task.FromResult(0);
        private static LedTest standalone;
        internal static bool TestingReceiver { get { return standalone!=null && !standalone.Completion.IsCompleted; } }
        private volatile LedTest ledTest;

        internal sealed class LedTest : IDisposable
        {
            private readonly BasiliskChroma owner;
            private readonly CancellationTokenSource stop;
            internal readonly Task Completion=Task.FromResult(0);
            internal volatile string Error;
            internal bool Hardware { get { return owner!=null || stop!=null; } }
            private volatile int index=-1;
            internal volatile int Shown=-1;
            internal int Index { get { return index; } }
            internal bool Linked { get { return owner!=null ? owner.ledTest==this : stop!=null && !Completion.IsCompleted; } }

            internal bool Confirmed { get { return Linked && index>=0 && Shown==index; } }

            internal LedTest(BasiliskChroma owner,Func<IBasiliskFrames> open=null)
            {
                this.owner=owner;
                if (owner!=null) owner.ledTest=this;
                else if (open!=null)
                {
                    stop=new CancellationTokenSource();
                    var token=stop.Token;
                    var previous=draining;
                    Completion=Task.Run(async delegate {
                        try
                        {
                            await previous.ConfigureAwait(false);
                            if (token.IsCancellationRequested) return;
                            using(var output=open())
                            {
                                var clock=Stopwatch.StartNew();
                                while (!token.IsCancellationRequested)
                                {
                                    int next=index;
                                    if (next>=0 && next!=Shown)
                                    {
                                        output.Put(BasiliskChromaFrames.TestLed(next));
                                        Shown=next;
                                    }
                                    if (Shown>=0 && clock.ElapsedMilliseconds>=1000)
                                    {
                                        output.Heartbeat();
                                        clock.Restart();
                                    }
                                    if (token.WaitHandle.WaitOne(35)) break;
                                }
                            }
                        }
                        catch(Exception ex)
                        {
                            Shown=-1;
                            Error=ex is IOException ? ex.Message : "Нет связи с приёмником Basilisk.";
                        }
                    });
                }
            }

            internal void Show(int led)
            {
                if (led<0 || led>=BasiliskChromaFrames.LedCount) throw new ArgumentOutOfRangeException("led");
                index=led;
            }

            public void Dispose()
            {
                if (owner!=null && Linked) owner.ledTest=null;
                if (stop!=null && !stop.IsCancellationRequested)
                {
                    stop.Cancel();
                    Completion.ContinueWith(t=>stop.Dispose(),TaskScheduler.Default);
                }
            }
        }

        internal static LedTest BeginLedTest(Func<IBasiliskFrames> open=null)
        {
            if (TestingReceiver || (active!=null && active.ledTest!=null))
                return new LedTest(null) { Error="Уже запущен другой тест." };
            if (active!=null || open==null) return new LedTest(active);
            return standalone=new LedTest(null,open);
        }

        internal static Task StopLedTest()
        {
            if (!TestingReceiver) return Task.FromResult(0);
            standalone.Dispose();
            return standalone.Completion;
        }

        private readonly BasiliskChromaInput input;
        private readonly Action<string> warning;
        private readonly Action checkMouse;
        private readonly Func<BasiliskChromaSdk> connect;
        internal Func<IBasiliskFrames> DirectConnect=()=>new BasiliskCharge.DirectFrames();

        private volatile bool screenOff;
        private readonly BasiliskLocalRuntime.Platform system;
        private BasiliskChromaProfiles profiles;
        private volatile bool muted;
        private CancellationTokenSource stop;
        private Task task=Task.FromResult(0);
        private bool disposed;

        internal BasiliskChroma(IntPtr window,Action<string> warning)
            : this(window,warning,BasiliskChromaSdk.CheckMouse,()=>new BasiliskChromaSdk()) { }

        internal BasiliskChroma(IntPtr window,Action<string> warning,Action checkMouse,Func<BasiliskChromaSdk> connect,
            BasiliskLocalRuntime.Platform system=null)
        {
            this.system=system ?? new BasiliskLocalRuntime.Platform();
            this.warning=warning;
            this.checkMouse=checkMouse;
            this.connect=connect;
            input=new BasiliskChromaInput(window);
        }

        internal void DisplayChanged(bool off) { screenOff=off; }
        internal static bool IsCommand(string command)
        {
            return command=="chroma-up" || command=="chroma-down" || command=="chroma-toggle";
        }

        internal bool Adjust(string command)
        {
            if (disposed || stop==null || !IsCommand(command)) return false;
            if (command=="chroma-toggle") muted=!muted;
            else
            {
                profiles.Refresh();
                var options=profiles.Active;
                options.Brightness=Math.Min(100,Math.Max(1,options.Brightness+(command=="chroma-up" ? 5 : -5)));
                muted=false;
            }
            return true;
        }
        internal void Process(ref Message m) { if (!disposed) input.Process(ref m); }

        internal void Reload(BasiliskProfiles data)
        {
            if (disposed) return;
            if (active==this) active=null;
            ledTest=null;
            if (stop!=null) { stop.Cancel(); draining=task; }
            var previous=TestingReceiver ? Task.WhenAll(task,StopLedTest()) : task;
            var old=stop;
            stop=null;
            if (old!=null) previous.ContinueWith(t=>old.Dispose(),TaskScheduler.Default);
            if (profiles!=null) profiles.Dispose();
            profiles=null;
            if (data==null || !data.UsesChroma || !data.Valid()) return;
            bool direct=data.UsesDirectFrames;
            var selection=profiles=new BasiliskChromaProfiles(data,system,enabled=>{
                input.SetEnabled(enabled);
                if (input.Error!=null) warning(input.Error);
            });
            muted=false;
            bool onScreen=data.LightsOnDisplayOff;
            int minutes=data.LightsIdleMinutes;
            stop=new CancellationTokenSource();
            active=this;
            var token=stop.Token;
            // Finish releasing the previous output before opening either transport.
            task=Task.Run(async delegate {
                await previous.ConfigureAwait(false);
                bool reported=false;
                while (!token.IsCancellationRequested)
                {
                    try
                    {
                        if (!direct) checkMouse();
                        if (token.IsCancellationRequested) return;
                        using (IBasiliskFrames output=direct ? DirectConnect() : connect())
                        using (var meter=new OutputMeter())
                        {
                            var clock=Stopwatch.StartNew();
                            long nextCheck=1000;
                            int[] last=null;
                            bool testing=false;
                            BasiliskChromaOptions options=null;
                            double started=0;
                            float peak=0;
                            while (!token.IsCancellationRequested)
                            {
                                long frameStart=clock.ElapsedMilliseconds;
                                if (clock.ElapsedMilliseconds>=nextCheck)
                                {
                                    if (!direct) checkMouse();
                                    output.Heartbeat();
                                    nextCheck=clock.ElapsedMilliseconds+1000;
                                }
                                bool dark=muted || (onScreen && screenOff) || LightingSensors.IsIdle(minutes);
                                var chosen=selection.Active;
                                if (options!=chosen)
                                {
                                    meter.Reset();
                                    options=chosen;
                                    started=clock.Elapsed.TotalSeconds;
                                    peak=0;
                                    last=null;
                                }
                                var test=ledTest;
                                int led=test==null ? -1 : test.Index;
                                bool highlight=!dark && led>=0;
                                if (highlight!=testing)
                                {
                                    // Never blend the white point with a reactive effect in either direction.
                                    last=null;
                                    testing=highlight;
                                }
                                if (!testing && options.Effect=="audio" && !dark)
                                {
                                    float current=meter.Peak();
                                    peak+=(current-peak)*(current>peak ? .45f : .17f);
                                }
                                var colors=testing ? BasiliskChromaFrames.TestLed(led) :
                                    options.Render(clock.Elapsed.TotalSeconds-started,peak,input.ClickAge,input.WheelAge,dark);
                                if (!testing && !dark && options.Reacts && last!=null)
                                    for (int i=0;i<colors.Length;i++) colors[i]=Smooth(last[i],colors[i]);
                                if (last==null || !last.SequenceEqual(colors))
                                {
                                    if (token.IsCancellationRequested) return;
                                    if (selection.Active!=options || test!=ledTest || (test!=null && led!=test.Index)) continue;
                                    output.Put(colors);
                                    if(!testing) HeadsetSdk.MouseFrame(colors);
                                    last=colors;
                                }
                                if (test!=null) test.Shown=testing ? led : -1;
                                if (clock.ElapsedMilliseconds>=1000) reported=false;
                                int wait=dark || testing || options.IsStatic ? 250 : 60;
                                if (direct && wait==60)
                                    wait=(int)Math.Max(8,85-(clock.ElapsedMilliseconds-frameStart));
                                if (token.WaitHandle.WaitOne(wait)) break;
                            }
                        }
                    }
                    catch (BasiliskCharge.DirectFrames.SlotChange)
                    {
                        // The previous stream was restored deliberately. Reopen without
                        // reporting a disconnect or waiting for the reconnect timer.
                        continue;
                    }
                    catch (Exception ex)
                    {
                        if (token.IsCancellationRequested)
                        {
                            if (direct) warning("Проверьте подсветку после остановки. "+ex.Message);
                            return;
                        }
                        var test=ledTest;
                        if (test!=null)
                        {
                            test.Shown=-1;
                            test.Error=ex is IOException ? ex.Message : "Не удалось показать точку на мыши.";
                        }
                        if (!reported) warning(ex is IOException ? ex.Message : direct ?
                            "Эффект Basilisk приостановлен. Проверьте приёмник и аудиовыход Windows." :
                            "Эффект Basilisk приостановлен. Проверьте Razer Chroma, доступ Chroma Apps и выбранный аудиовыход.");
                        reported=true;
                        if (token.WaitHandle.WaitOne(6000)) return;
                    }
                    finally {HeadsetSdk.MouseFrame(null);}
                }
            });
        }

        private static int Smooth(int previous,int current)
        {
            int result=0;
            for (int shift=0;shift<=16;shift+=8)
            {
                int a=(previous>>shift)&255,b=(current>>shift)&255;
                result|=(Math.Abs(a-b)<3 ? b : (a+b)/2)<<shift;
            }
            return result;
        }

        internal Task PauseForSettings()
        {
            Reload(null);
            return task;
        }
        internal Task ShutdownAsync() { Dispose(); return task; }
        public void Dispose()
        {
            if (disposed) return;
            Reload(null);
            disposed=true;
            input.Dispose();
        }

        // Only a scalar peak from the default Windows playback device. No recording or microphone.
        private sealed class OutputMeter : IDisposable
        {
            private IAudioMeterInformation meter;
            private void Open()
            {
                var devices=(IMMDeviceEnumerator)new MMDeviceEnumerator();
                IMMDevice device=null;
                try
                {
                    Marshal.ThrowExceptionForHR(devices.GetDefaultAudioEndpoint(0,0,out device));
                    Guid iid=typeof(IAudioMeterInformation).GUID;
                    object obj;
                    Marshal.ThrowExceptionForHR(device.Activate(ref iid,23,IntPtr.Zero,out obj));
                    meter=(IAudioMeterInformation)obj;
                }
                finally
                {
                    if (device!=null) Marshal.ReleaseComObject(device);
                    Marshal.ReleaseComObject(devices);
                }
            }
            internal float Peak()
            {
                if (meter==null) Open();
                float value;
                Marshal.ThrowExceptionForHR(meter.GetPeakValue(out value));
                return value;
            }
            internal void Reset()
            {
                if (meter==null) return;
                Marshal.ReleaseComObject(meter);
                meter=null;
            }
            public void Dispose() { Reset(); }
        }
    }
}
