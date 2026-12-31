using System;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace BarracudaOverlay
{
    // One UI timer per overlay, at most one complete HID transaction at a time.
    // The timer does not touch the mouse while the same application stays active.
    internal sealed class BasiliskGameSlotRuntime : IDisposable
    {
        private readonly Timer timer=new Timer { Interval=200 };
        private readonly Platform system;
        private readonly Action<string> notify;
        private readonly Func<bool> lightingBusy;
        private BasiliskProfiles profiles;
        private BasiliskGameSlot previous;
        private Task<Result> worker;
        private Task pause;
        private volatile int generation;
        private int desired=-1,settled=-1;
        private long due;
        private bool paused,stopping,disposed,failed,offline,blocked;
        private int cachedPid;
        private IntPtr cachedWindow;
        private long expires;
        private string cachedPath;

        private sealed class Result
        {
            internal BasiliskGameSlot Selection;
            internal bool Blocked,Skipped,Manual;
            internal string Error;
            internal int Generation,Target;
        }

        internal BasiliskGameSlotRuntime(Action<string> notify,Func<bool> lightingBusy,Platform system=null)
        {
            this.notify=notify;
            this.system=system ?? new Platform();
            this.lightingBusy=lightingBusy;
            timer.Tick+=delegate { Poll(); };
        }

        internal void Reload(BasiliskProfiles saved)
        {
            if (stopping) return;
            profiles=saved!=null && saved.Profiles.Any(p=>p.GameSlot!=0) ? saved : null;
            Reset();
            Poll();
        }

        private void Reset()
        {
            generation++;
            desired=settled=-1;
            failed=offline=blocked=false;
            cachedPath=null;
        }

        private int Target(BasiliskProfiles rules,bool useCache)
        {
            if (rules==null) return 0;
            IntPtr window=system.Foreground();
            int pid=window==IntPtr.Zero ? 0 : system.Owner(window);
            if (pid<=0 || pid==system.Self) return 0;
            if (useCache && cachedPath!=null && cachedPid==pid && cachedWindow==window &&
                system.Milliseconds<expires) return rules.GameSlotForApplication(cachedPath);
            string path=system.ApplicationPath(pid);
            if (system.Foreground()!=window || system.Owner(window)!=pid) return 0;
            if (useCache)
            {
                cachedPid=pid;
                cachedWindow=window;
                cachedPath=path;
                expires=system.Milliseconds+2000;
            }
            return rules.GameSlotForApplication(path);
        }

        internal void Poll()
        {
            if (paused || stopping) return;
            if (worker!=null && worker.IsCompleted) Finish(worker.Result);
            if (paused || stopping) return;
            timer.Enabled=profiles!=null || worker!=null || previous!=null;
            if (!timer.Enabled) return;
            int request=Target(profiles,true);
            long now=system.Milliseconds;
            if (request!=desired)
            {
                generation++;
                desired=request;
                settled=-1;
                due=now+400;
                failed=offline=false;
            }
            if (worker!=null || lightingBusy() || now<due) return;
            if (failed)
            {
                if (!system.Connected) { offline=true; return; }
                if (!offline) return;
                failed=offline=false;
                settled=-1;
            }
            if (settled==desired)
            {
                // A sleep or reconnect can lose the selected bank while focus stays
                // on the game. Revalidate once, respecting a manual selection.
                if (previous==null) return;
                if (!system.Connected) { offline=true; return; }
                if (!offline) return;
                offline=false;
                settled=-1;
            }
            if (desired==0 && previous==null)
            {
                settled=0;
                blocked=false;
                return;
            }
            worker=Start(desired,false);
        }

        private Task<Result> Start(int target,bool restoring)
        {
            int version=generation;
            var saved=previous;
            var rules=profiles;
            return Task.Run(()=>{
                var result=new Result { Selection=saved, Generation=version, Target=target };
                Func<bool> wanted=()=>{
                    if (generation==version && !lightingBusy() && (restoring || Target(rules,false)==target))
                        return true;
                    result.Skipped=true;
                    return false;
                };
                try
                {
                    if (system.SynapseRunning()) result.Blocked=true;
                    else if (wanted())
                    {
                        try { result.Selection=system.Switch(saved,target,wanted); }
                        catch (BasiliskGameSlotEmptyException ex)
                        {
                            // Do not leave the previous game's profile active in an unconfigured game.
                            if (saved!=null && target!=0 && wanted())
                                result.Selection=system.Switch(saved,0,wanted);
                            result.Error=ex.Message;
                        }
                    }
                }
                catch (BasiliskGameSlotChangedException ex)
                {
                    result.Selection=null;
                    result.Manual=true;
                    result.Error=ex.Message;
                }
                catch (Exception ex) { result.Error=ex.Message; }
                return result;
            });
        }

        private void Finish(Result result)
        {
            worker=null;
            previous=result.Selection;
            if (result.Blocked || result.Skipped)
            {
                if (result.Blocked && !blocked && previous!=null && !paused)
                    Report("Слот Basilisk пока не восстановлен. После закрытия Synapse выбор будет проверен.");
                blocked=result.Blocked;
                if (result.Generation==generation) due=system.Milliseconds+(blocked ? 3000 : 400);
                return;
            }
            blocked=false;
            if (result.Generation==generation)
            {
                settled=result.Target;
                failed=result.Error!=null && !result.Manual;
                offline=failed && !system.Connected;
            }
            if (result.Error!=null) Report(result.Error);
        }

        private void Report(string message)
        {
            if (!disposed) notify(message);
        }

        // Settings must not race a slow slot selection, even if the foreground
        // changes after SET. Wait for verification before attempting a return.
        internal Task PauseAsync()
        {
            if (pause!=null) return pause;
            paused=true;
            generation++;
            timer.Stop();
            pause=RestoreAsync();
            return pause;
        }

        private async Task RestoreAsync()
        {
            if (worker!=null) Finish(await worker);
            if (previous!=null) Finish(await Start(0,true));
            if (previous!=null)
                Report("Не удалось вернуть слот "+previous.Original+" Basilisk. Проверьте раздел «Слоты».");
        }

        internal void Resume()
        {
            if (stopping) return;
            paused=false;
            pause=null;
            Reset();
            Poll();
        }

        internal Task ShutdownAsync()
        {
            if (!stopping && pause!=null && pause.IsCompleted && previous!=null) pause=null;
            stopping=true;
            return PauseAsync();
        }

        public void Dispose()
        {
            if (disposed) return;
            disposed=true;
            ShutdownAsync();
            timer.Dispose();
        }

        internal class Platform : BasiliskLocalRuntime.Platform
        {
            internal virtual bool Connected
            {
                get
                {
                    var current=BasiliskCharge.Latest;
                    return current!=null && current.Percent.HasValue;
                }
            }

            internal virtual BasiliskGameSlot Switch(BasiliskGameSlot saved,int target,Func<bool> wanted)
            {
                return BasiliskCharge.SwitchGameSlot(saved,target,wanted);
            }
        }
    }
}
