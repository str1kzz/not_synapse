using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Timer = System.Windows.Forms.Timer;

namespace BarracudaOverlay
{
    // Registration and dispatch run on the overlay window thread. Only Run executes off-thread.
    internal sealed class BasiliskLocalRuntime : IDisposable
    {
        private const int BaseId = 0x4B00;
        private const uint NoRepeat = 0x4000;
        private const int HoldFlag = 0x10; // F13..F24 coexist with Ctrl+Alt+Shift+F1..F11/0 in other profiles.
        private readonly IntPtr window;
        private readonly Action<string> notify;
        private readonly Platform system;
        private readonly Timer synapse = new Timer { Interval=2000 };
        private readonly Timer watch = new Timer { Interval=20 };
        private readonly HashSet<int> wanted = new HashSet<int>();
        private readonly HashSet<int> sdkKeys = new HashSet<int>();
        private readonly HashSet<int> registered = new HashSet<int>();
        private readonly HashSet<int> layerKeys = new HashSet<int>();
        private BasiliskProfiles profiles;
        private int temporaryProfile=-1;
        private bool paused, disposed;
        private bool sdkOnly;
        private IntPtr target;
        private int owner;
        private sealed class Request
        {
            internal readonly BasiliskLocalBinding Action;
            internal readonly int RequiredLayer;
            internal long? HeldSince;
            internal int Remaining;
            internal bool Deferred;

            internal Request(BasiliskLocalBinding action,long now,int layer)
            {
                Action=action;
                RequiredLayer=action.Repeat<0 || action.Kind==BasiliskDpiWheel.Kind ? layer : 0;
                if (action.Repeat!=-2) HeldSince=now;
                Remaining=action.Kind=="macro" && action.Repeat!=0 ? action.Repeat : 1;
            }
        }

        private Request current;
        private BasiliskDpiWheel wheel;
        private readonly Queue<Request> queue=new Queue<Request>();
        private long nextStart;
        private CancellationTokenSource cancellation;
        private Task<string> running;
        private Task shutdown;
        internal Func<string,bool> ChromaCommand;
        internal Action<string> ProfileChanged { get; set; }

        internal BasiliskLocalRuntime(IntPtr window,Action<string> notify)
            : this(window,notify,new Platform()) { }

        internal BasiliskLocalRuntime(IntPtr window,Action<string> notify,Platform system)
        {
            this.window=window;
            this.notify=notify;
            this.system=system;
            synapse.Tick+=delegate { CheckSynapse(); };
            watch.Tick+=delegate { Poll(); };
        }

        private static bool Matches(BasiliskProfile p,BasiliskLocalBinding binding)
        {
            return binding!=null && binding.Valid() &&
                p.Bindings!=null && binding.Key<p.Bindings.Length && p.Bindings[binding.Key]==binding.ActionId;
        }

        private static int Slot(BasiliskLocalBinding action)
        {
            return action.UsesSingleKey ? action.Key|HoldFlag : action.Key;
        }

        internal void Reload(BasiliskProfiles data)
        {
            if (disposed) return;
            Suspend();
            wanted.Clear();
            sdkKeys.Clear();
            layerKeys.Clear();
            profiles=data;
            temporaryProfile=-1;
            if (profiles!=null)
                foreach (var p in profiles.Profiles)
                    if (p.LocalActions!=null)
                        foreach (var binding in p.LocalActions)
                            if (Matches(p,binding))
                            {
                                wanted.Add(Slot(binding));
                                if (profiles.UsesChroma && !profiles.UsesDirectFrames && (IsLight(binding) || IsLight(binding.Shifted)))
                                {
                                    sdkKeys.Add(Slot(binding));
                                    if (binding.Shifted!=null && p.ShiftKey>0) sdkKeys.Add(p.ShiftKey|HoldFlag);
                                }
                                if (binding.Kind=="shift") layerKeys.Add(binding.Key);
                            }
            synapse.Enabled=wanted.Count>0;
            if (synapse.Enabled) CheckSynapse();
        }

        private static bool IsLight(BasiliskLocalBinding action)
        {
            return action!=null && action.Kind=="tool" && BasiliskChroma.IsCommand(action.Value);
        }

        private void Suspend()
        {
            paused=true;
            Cancel();
            foreach (int slot in registered) system.Unregister(window,BaseId+slot);
            registered.Clear();
        }

        internal void CheckSynapse()
        {
            if (disposed || wanted.Count==0) return;
            bool busy=system.SynapseRunning();
            if (!paused && sdkOnly==busy) return;
            if (!paused) Suspend();
            sdkOnly=busy;
            if (sdkOnly && sdkKeys.Count==0) return;
            paused=false;
            var conflicts=new List<string>();
            foreach (int slot in sdkOnly ? sdkKeys : wanted)
            {
                bool hold=(slot&HoldFlag)!=0;
                int key=slot&~HoldFlag;
                if (system.Register(window,BaseId+slot,hold ? NoRepeat : NoRepeat|7,
                    (uint)BasiliskLocalBinding.Trigger(key,hold))) registered.Add(slot);
                else conflicts.Add(BasiliskLocalBinding.Chord(key,hold));
            }
            if (conflicts.Count!=0)
                notify("Заняты или недоступны сочетания "+String.Join(", ",conflicts)+
                    ". Освободите их и перезапустите " + AppBrand.Name + ".");
        }

        internal bool HandleHotkey(int id)
        {
            int slot=id-BaseId;
            if (disposed || !registered.Contains(slot)) return false;
            int key=slot&~HoldFlag;
            bool hold=(slot&HoldFlag)!=0;
            long pressed=system.Milliseconds;
            if (current==null && running!=null) return true; // Cancellation still draining.
            if (current!=null && (system.Escape() || !SameWindow() ||
                (current.Remaining==-1 && Slot(current.Action)==slot)))
            {
                Cancel();
                return true;
            }
            if (wheel!=null || queue.Count>=8 || (current!=null && current.Remaining<0)) return true;
            // Snapshot the layer before resolving the foreground process. The user
            // can release it while Windows still holds Ctrl+Alt+Shift for this chord.
            int layers=0;
            foreach (int candidate in layerKeys)
                if (system.LayerHeld(candidate)) layers|=1<<candidate;
            if (current==null)
            {
                target=system.Foreground();
                if (target==IntPtr.Zero || system.Escape()) return true;
                owner=system.Owner(target);
                if (owner<=0 || owner==system.Self) return true;
            }
            if (hold && !system.TriggerHeld(key)) return true;
            if (system.SynapseRunning()!=sdkOnly) { Suspend(); return true; }
            string path=system.ApplicationPath(owner);
            if (!SameWindow()) { Cancel(); return true; }
            if (String.IsNullOrEmpty(path)) return true;
            var profile=profiles.Profiles[profiles.SelectForApplication(path)];
            if (profile.HasApplications && !profile.MatchesApplication(path)) return true;
            if (temporaryProfile>=0 && !profile.HasApplications)
            {
                var saved=profiles.Current;
                var original=saved.Local(key);
                bool reserved=false;
                if (!saved.HasApplications && Matches(saved,original) && Slot(original)==slot)
                {
                    // Keep the switching chord (and its optional layer modifier)
                    // usable even when the new profile is empty or reuses the key.
                    if (original.Kind=="shift" && Array.Exists(saved.LocalActions,
                        b=>b.Shifted!=null && b.Shifted.Kind=="profile")) return true;
                    bool shifted=original.Shifted!=null && saved.ShiftKey>0 && (layers&(1<<saved.ShiftKey))!=0;
                    reserved=(shifted ? original.Shifted : original).Kind=="profile";
                }
                if (!reserved)
                {
                    profile=profiles.Profiles[temporaryProfile];
                    if (profile.HasApplications) return true;
                }
            }
            var action=profile.Local(key);
            if (!Matches(profile,action) || Slot(action)!=slot || action.Kind=="shift") return true;
            int layer=0;
            int shift=profile.ShiftKey;
            if (action.Shifted!=null && shift>0 && (layers&(1<<shift))!=0)
            {
                var modifier=profile.Local(shift);
                // A conflicting F-key belongs to another program. Do not silently
                // substitute the primary action for an unavailable alternative.
                if (!Matches(profile,modifier) || modifier.Kind!="shift" || !registered.Contains(Slot(modifier))) return true;
                action=action.Shifted;
                if (!Matches(profile,action) || Slot(action)!=slot || action.Kind=="shift") return true;
                layer=shift;
            }
            // The same chord can mean text or a macro in a different linked application.
            // Check the resolved action as well as the registered shortcut.
            if (sdkOnly && !IsLight(action)) return true;
            if (current!=null)
            {
                if (action.Kind=="macro" && action.Queue)
                    queue.Enqueue(new Request(action,pressed,layer));
                return true;
            }
            current=new Request(action,pressed,layer);
            nextStart=0;
            watch.Start();
            if (action.Kind==BasiliskDpiWheel.Kind)
            {
                wheel=new BasiliskDpiWheel(window,system.DpiPlatform(),Int32.Parse(action.Value),pressed);
                cancellation=new CancellationTokenSource();
                var token=cancellation.Token;
                running=wheel.Start(key,token,delegate {
                    token.ThrowIfCancellationRequested();
                    if (!SameWindow() || system.Escape() || system.SynapseRunning()) throw new OperationCanceledException();
                });
            }
            if (hold) Poll(); // Do not add a timer tick to short presses.
            return true;
        }

        private bool SameWindow()
        {
            return system.Foreground()==target && system.Owner(target)==owner;
        }

        private void SwitchProfile(string command)
        {
            // End the trigger before changing dispatch. Never replay it, carry
            // over the queue, or update the saved selection or hardware slot.
            Cancel();
            if (sdkOnly || system.SynapseRunning()) { Suspend(); return; }
            string path=system.ApplicationPath(owner);
            if (String.IsNullOrEmpty(path) || !SameWindow() || system.Escape()) return;
            if (profiles.Current.HasApplications || profiles.Profiles[profiles.SelectForApplication(path)].HasApplications)
            {
                notify("Для программы закреплён профиль. Переключение доступно только между профилями без привязки.");
                return;
            }
            int from=temporaryProfile>=0 ? temporaryProfile : profiles.Selected;
            int next=profiles.ResolveProfileCommand(from,command);
            if (next<0)
            {
                notify(command=="next" || command=="previous" ?
                    "Добавьте ещё один профиль без привязки к программе." :
                    "Профиль удалён или привязан к программе. Выберите другую цель для этой кнопки.");
                return;
            }
            if (next==from) next=profiles.Selected;
            temporaryProfile=next==profiles.Selected ? -1 : next;
            string name=profiles.Names[next];
            if (ProfileChanged!=null) ProfileChanged(name);
            else notify("Профиль действий на ПК — «"+name+"».");
        }

        private void Cancel()
        {
            current=null;
            queue.Clear();
            if (cancellation!=null) cancellation.Cancel();
            if (wheel!=null) { wheel.Dispose(); wheel=null; }
            // Keep the busy guard until a cancelled worker actually returns.
            if (running==null) watch.Stop();
        }

        private bool StillHeld(Request request)
        {
            return (request.RequiredLayer==0 || system.LayerHeld(request.RequiredLayer)) &&
                (request.Action.Repeat!=-2 || system.TriggerHeld(request.Action.Key));
        }

        // Only time spent holding a trigger counts against the timeout. A queued
        // macro can legitimately spend longer than five seconds waiting its turn.
        private bool UpdateRelease(Request request,long now)
        {
            if (!StillHeld(request)) return false;
            if (request.Action.Repeat==-2) return true;
            if (request.HeldSince.HasValue && now-request.HeldSince.Value>5000) return false;
            if (system.Released(request.Action.Key)) request.HeldSince=null;
            else if (!request.HeldSince.HasValue) request.HeldSince=now;
            return true;
        }

        private bool SafeToContinue()
        {
            if (!SameWindow() || system.Escape()) return false;
            long now=system.Milliseconds;
            if (!UpdateRelease(current,now)) return false;
            foreach (var request in queue)
                if (!UpdateRelease(request,now)) return false;
            return true;
        }

        internal void ProcessDpiInput(ref Message message)
        {
            if (wheel!=null && system.TriggerHeld(current.Action.Key)) wheel.Process(ref message);
        }

        internal void Poll()
        {
            if (disposed) return;
            if (wheel!=null)
            {
                int key=current.Action.Key;
                bool down=system.LayerHeld(key);
                if (running.IsCompleted) { wheel.Dispose(); wheel=null; }
                else if (system.Escape() || !SameWindow() || !StillHeld(current) ||
                    (down && !system.TriggerHeld(key)) || !wheel.Tick(system.Milliseconds,down)) Cancel();
                else return;
            }
            else if (current!=null && !SafeToContinue()) Cancel();
            if (running!=null)
            {
                if (!running.IsCompleted) return;
                string error=running.Result;
                bool cancelled=cancellation.IsCancellationRequested;
                running=null;
                cancellation.Dispose();
                cancellation=null;
                if (cancelled || error!=null)
                {
                    Cancel();
                    if (error!=null) notify(error);
                    return;
                }
                if (current.Deferred) return;
                int interval=Math.Max(50,current.Action.Interval);
                if (current.Remaining>0 && --current.Remaining==0)
                {
                    current=queue.Count>0 ? queue.Dequeue() : null;
                    interval=50;
                }
                if (current==null) watch.Stop();
                else nextStart=system.Milliseconds+interval;
                return;
            }
            if (current==null || current.HeldSince.HasValue || system.Milliseconds<nextStart) return;
            var request=current;
            request.Deferred=false;
            var item=request.Action;
            if (item.Kind=="profile")
            {
                SwitchProfile(item.Value);
                return;
            }
            if (IsLight(item))
            {
                if (!SameWindow() || system.Escape()) { Cancel(); return; }
                cancellation=new CancellationTokenSource();
                running=Task.FromResult(ChromaCommand==null || !ChromaCommand(item.Value) ?
                    "Включите живой эффект в подсветке Basilisk и сохраните настройки." : null);
                return;
            }
            if (sdkOnly) { Cancel(); return; }
            cancellation=new CancellationTokenSource();
            var source=cancellation;
            var token=source.Token;
            running=Task.Run<string>(()=>
            {
                try
                {
                    token.ThrowIfCancellationRequested();
                    if (system.SynapseRunning()) throw new OperationCanceledException();
                    Action checkTrigger=delegate {
                        token.ThrowIfCancellationRequested();
                        if (!SameWindow() || system.Escape() || !StillHeld(request))
                            throw new OperationCanceledException();
                    };
                    checkTrigger();
                    // A second trigger could arrive while scheduling this worker.
                    // Retry after release without consuming a repeat or dropping the queue.
                    if (item.Repeat!=-2 && !system.Released(item.Key)) request.Deferred=true;
                    else system.Run(item.Kind,item.Value,token,checkTrigger);
                }
                catch (OperationCanceledException) { source.Cancel(); }
                catch (Exception error) { return "Ошибка действия Basilisk. "+error.Message; }
                return null;
            });
        }

        internal Task ShutdownAsync()
        {
            if (shutdown==null) shutdown=StopAsync();
            return shutdown;
        }

        private async Task StopAsync()
        {
            Dispose();
            // Cancellation unblocks HOLD. Keep the process alive through its final key-up.
            if (running==null) return;
            string error=await running;
            if (error!=null) notify(error);
        }

        public void Dispose()
        {
            if (disposed) return;
            disposed=true;
            Suspend();
            synapse.Dispose();
            watch.Dispose();
            if (running!=null)
            {
                var old=cancellation;
                running.ContinueWith(t=>old.Dispose(),TaskScheduler.Default);
            }
        }

        // Test doubles override these entry points to avoid registering global shortcuts or sending input.
        internal class Platform
        {
            internal virtual BasiliskDpiWheel.Platform DpiPlatform() { return new BasiliskDpiWheel.Platform(); }
            private readonly Stopwatch clock=Stopwatch.StartNew();
            internal virtual long Milliseconds { get { return clock.ElapsedMilliseconds; } }
            internal virtual bool Escape() { return GetAsyncKeyState((int)Keys.Escape)<0; }
            internal virtual bool Register(IntPtr handle,int id,uint modifiers,uint key)
            {
                return RegisterHotKey(handle,id,modifiers,key);
            }
            internal virtual void Unregister(IntPtr handle,int id) { UnregisterHotKey(handle,id); }
            internal virtual IntPtr Foreground() { return GetForegroundWindow(); }
            internal virtual int Self { get { return GetCurrentProcessId(); } }
            internal virtual int Owner(IntPtr handle)
            {
                int pid;
                return GetWindowThreadProcessId(handle,out pid)==0 ? 0 : pid;
            }
            internal virtual string ApplicationPath(int pid)
            {
                try
                {
                    using (var process=Process.GetProcessById(pid))
                    {
                        var module=process.MainModule;
                        return module==null ? null : module.FileName;
                    }
                }
                catch (ArgumentException) { return null; }
                catch (InvalidOperationException) { return null; }
                catch (System.ComponentModel.Win32Exception) { return null; }
            }
            internal virtual bool Released(int key)
            {
                return GetAsyncKeyState((int)BasiliskLocalBinding.Trigger(key))>=0 && NoModifiers();
            }
            internal virtual bool TriggerHeld(int key)
            {
                return LayerHeld(key) && NoModifiers();
            }
            internal virtual bool LayerHeld(int key)
            {
                return GetAsyncKeyState((int)BasiliskLocalBinding.Trigger(key,true))<0;
            }
            private volatile int heldModifiers;
            internal void HoldChanged(BasiliskLocalActions.Input[] pressed)
            {
                int mask=0;
                if (pressed!=null)
                    foreach (var e in pressed)
                        if (!e.IsMouse)
                            switch ((Keys)e.Key.Virtual)
                            {
                                case Keys.LControlKey: mask|=1; break;
                                case Keys.LShiftKey: mask|=2; break;
                                case Keys.LMenu: mask|=4; break;
                                case Keys.LWin: mask|=8; break;
                            }
                heldModifiers=mask;
            }
            internal virtual bool KeyDown(Keys key) { return GetAsyncKeyState((int)key)<0; }
            private bool NoModifiers()
            {
                // HOLD can synthesize only left modifiers. A physical modifier
                // on the other side must still interrupt a hold-to-repeat macro.
                int mask=heldModifiers;
                return ((mask&1)!=0 || !KeyDown(Keys.LControlKey)) && !KeyDown(Keys.RControlKey) &&
                    ((mask&2)!=0 || !KeyDown(Keys.LShiftKey)) && !KeyDown(Keys.RShiftKey) &&
                    ((mask&4)!=0 || !KeyDown(Keys.LMenu)) && !KeyDown(Keys.RMenu) &&
                    ((mask&8)!=0 || !KeyDown(Keys.LWin)) && !KeyDown(Keys.RWin);
            }
            internal virtual bool SynapseRunning()
            {
                // A failed process check cannot establish that the receiver is free.
                try { return Battery.SynapseRunning(); }
                catch (InvalidOperationException) { return true; }
                catch (System.ComponentModel.Win32Exception) { return true; }
            }
            internal virtual void Run(string kind,string value,CancellationToken token,Action checkTrigger)
            {
                BasiliskLocalActions.Run(kind,value,token,OpenVolume,checkTrigger,HoldChanged);
            }
            internal virtual BasiliskMicrophone.IVolume OpenVolume(int flow)
            {
                return BasiliskMicrophone.OpenDefault(flow);
            }

            [DllImport("user32.dll")] private static extern bool RegisterHotKey(IntPtr hwnd,int id,uint modifiers,uint key);
            [DllImport("user32.dll")] private static extern bool UnregisterHotKey(IntPtr hwnd,int id);
            [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
            [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hwnd,out int pid);
            [DllImport("kernel32.dll")] private static extern int GetCurrentProcessId();
            [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int key);
        }
    }
}
