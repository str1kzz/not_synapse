using System;
using System.Diagnostics;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace BarracudaOverlay
{
    // All state transitions run on the overlay thread. A single worker owns each
    // complete HID transaction, including adapter verification and rollback.
    internal sealed class BasiliskLightRuntime : IDisposable
    {
        private readonly Action<string> notify;
        private readonly Platform system;
        private readonly Timer timer=new Timer();
        private bool useDisplay,displayOff,attempted,offline,warned,stopping,disposed;
        private volatile bool sleeping;
        private int minutes;
        private long probeAfter;
        private volatile BasiliskLightBackup backup;
        private volatile Task<Transfer> worker;
        // A dimmed slot must stay selected until its original levels are restored.
        internal bool BlocksSlotSwitch { get { return sleeping || worker!=null || backup!=null; } }
        private Task shutdown;

        private sealed class Transfer
        {
            internal bool Blocked,Changed,Skipped;
            internal string Error;
            internal BasiliskLightBackup Saved;
        }

        internal BasiliskLightRuntime(Action<string> notify) : this(notify,new Platform()) { }

        internal BasiliskLightRuntime(Action<string> notify,Platform system)
        {
            this.notify=notify;
            this.system=system;
            timer.Tick+=delegate { Poll(); };
        }

        internal void Reload(bool screenOff,int idleMinutes)
        {
            if (stopping) return;
            if (idleMinutes<0 || idleMinutes>15) throw new ArgumentOutOfRangeException("idleMinutes");
            useDisplay=screenOff;
            minutes=idleMinutes;
            Poll();
        }

        internal void DisplayChanged(bool off)
        {
            if (stopping) return;
            displayOff=off;
            Poll();
        }

        internal void Poll()
        {
            if (stopping || BasiliskChroma.TestingReceiver) return;
            if (worker!=null && worker.IsCompleted) Finish(worker.Result);
            if (stopping) return;
            bool desired=(useDisplay && displayOff) || (minutes>0 && system.IsIdle(minutes));
            if (sleeping!=desired)
            {
                sleeping=desired;
                attempted=false;
                offline=false;
                probeAfter=0;
            }

            // After a failed restore, retry only on reconnect, a new wake event,
            // or explicit shutdown. A periodic tick must never reapply brightness.
            if (worker==null && !sleeping && backup!=null && attempted)
            {
                if (!system.Connected) offline=true;
                else if (offline) { offline=false; attempted=false; }
            }
            bool needed=sleeping ? backup==null && !attempted : backup!=null;
            if (worker==null && needed && !attempted && system.Milliseconds>=probeAfter)
            {
                attempted=true;
                worker=Start(backup);
            }
            timer.Interval=worker==null ? 1000 : 100;
            timer.Enabled=minutes>0 || worker!=null || needed;
        }

        private Task<Transfer> Start(BasiliskLightBackup saved)
        {
            return Task.Run(() => {
                var result=new Transfer();
                try
                {
                    if (system.SynapseRunning()) result.Blocked=true;
                    else if (sleeping!=(saved==null)) result.Skipped=true;
                    else if (saved==null) result.Saved=system.Dim();
                    else result.Changed=!system.Restore(saved);
                }
                catch (Exception ex) { result.Error=ex.Message; }
                return result;
            });
        }

        private void Finish(Transfer result)
        {
            worker=null;
            if (result.Blocked || result.Skipped)
            {
                attempted=false;
                probeAfter=result.Blocked ? system.Milliseconds+3000 : 0;
                if (result.Blocked && backup!=null && !stopping && !warned)
                {
                    warned=true;
                    Report("Яркость Basilisk пока не восстановлена. После закрытия Synapse программа проверит настройки мыши.");
                }
                return;
            }
            if (result.Error!=null)
            {
                if (backup==null)
                    Report("Не удалось погасить подсветку Basilisk. "+result.Error);
                else if (!stopping && !warned)
                {
                    warned=true;
                    Report("Не удалось вернуть яркость Basilisk. "+result.Error+
                        " После восстановления связи программа повторит попытку.");
                }
                return;
            }
            // The adapter returns false when another receiver, slot or a manual
            // brightness change supersedes our backup. Never overwrite this state.
            backup=result.Saved;
            warned=false;
            if (result.Changed)
                Report("Приёмник, слот или яркость Basilisk изменились. Прежняя яркость не применена.");
        }

        private void Report(string message)
        {
            if (!disposed) notify(message);
        }

        internal Task ShutdownAsync()
        {
            if (shutdown!=null) return shutdown;
            stopping=true;
            sleeping=false;
            timer.Stop();
            shutdown=RestoreOnExitAsync();
            return shutdown;
        }

        private async Task RestoreOnExitAsync()
        {
            bool triedRestore=false;
            if (worker!=null)
            {
                var previous=await worker;
                triedRestore=backup!=null && !previous.Skipped && !previous.Blocked;
                Finish(previous);
            }
            if (!triedRestore && backup!=null) Finish(await Start(backup));
            if (backup!=null)
                Report("Не удалось вернуть яркость Basilisk перед выходом. Закройте Synapse и подключите мышь. Включить подсветку можно переключателем в настройках. Затем сохраните изменения.");
        }

        public void Dispose()
        {
            if (disposed) return;
            disposed=true;
            ShutdownAsync();
            timer.Dispose();
        }

        internal class Platform
        {
            private readonly Stopwatch clock=Stopwatch.StartNew();
            internal virtual long Milliseconds { get { return clock.ElapsedMilliseconds; } }
            internal virtual bool IsIdle(int minutes) { return LightingSensors.IsIdle(minutes); }
            internal virtual bool SynapseRunning() { return Battery.SynapseRunning(); }
            internal virtual bool Connected
            {
                get
                {
                    var current=BasiliskCharge.Latest;
                    return current!=null && current.Percent.HasValue;
                }
            }
            internal virtual BasiliskLightBackup Dim() { return BasiliskCharge.DimForIdle(); }
            internal virtual bool Restore(BasiliskLightBackup snapshot) { return BasiliskCharge.RestoreAfterIdle(snapshot); }
        }
    }
}
