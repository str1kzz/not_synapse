using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.IO;
using System.Windows.Forms;

namespace BarracudaOverlay
{
    // One change per independently verifiable setting. Missing fields are never defaults.
    internal sealed class HeadsetTransfer
    {
        internal static readonly HeadsetGroups[] Order={HeadsetGroups.Timer,HeadsetGroups.Equalizer,
            HeadsetGroups.Voice,HeadsetGroups.Input,HeadsetGroups.Output,HeadsetGroups.Light};
        internal readonly HeadsetSnapshot Before, Target;
        internal readonly HeadsetGroups Available, Requested;
        internal HeadsetGroups Applied {get;private set;}
        internal LightingSettings Saved,Installed;
        internal bool Temporary;
        internal Func<Task<HeadsetSnapshot>> Read;
        internal Func<HeadsetGroups,HeadsetSnapshot,HeadsetSnapshot,Task<bool>> Write;

        internal HeadsetTransfer(HeadsetSnapshot baseline, HeadsetSnapshot requested, bool lightReady, bool testing)
        {
            HeadsetSnapshot.Validate(baseline);
            Before=baseline;
            Target=HeadsetProfile.Copy(requested);
            var active=Requested=HeadsetProfile.Available(Target);
            if(baseline.OutputId==null || !baseline.Output.HasValue || !baseline.OutputMuted.HasValue)
                active&=~HeadsetGroups.Output;
            if(baseline.InputId==null || !baseline.Input.HasValue || !baseline.InputMuted.HasValue)
                active&=~HeadsetGroups.Input;
            if(!baseline.Direct || baseline.Receiver==null || baseline.Connected!=true)
                active&=~(HeadsetGroups.Timer|HeadsetGroups.Equalizer|HeadsetGroups.Voice);
            if(!baseline.Timer.HasValue) active&=~HeadsetGroups.Timer;
            if(!baseline.Preset.HasValue || Target.Curve!=null && (baseline.Preset!=255 || baseline.Curve==null ||
                Target.Curve.Any(v=>v < -6 || v>6))) active&=~HeadsetGroups.Equalizer;
            if(testing || !baseline.Monitor.HasValue || !baseline.MonitorLevel.HasValue) active&=~HeadsetGroups.Voice;
            if(!lightReady) active&=~HeadsetGroups.Light;
            Target.Input=Target.Input??baseline.Input;
            Target.Output=Target.Output??baseline.Output;
            Target.InputMuted=Target.InputMuted??baseline.InputMuted;
            Target.OutputMuted=Target.OutputMuted??baseline.OutputMuted;
            Target.Monitor=Target.Monitor??baseline.Monitor;
            Target.MonitorLevel=Target.MonitorLevel??baseline.MonitorLevel;
            Target.InputId=baseline.InputId; Target.OutputId=baseline.OutputId;
            Target.Receiver=baseline.Receiver;
            foreach(var group in Order)
                if(group!=HeadsetGroups.Light && Equal(group,baseline,Target)) active&=~group;
            Available=active;
        }

        internal static string Name(HeadsetGroups group)
        {
            switch(group)
            {
                case HeadsetGroups.Input: return "Микрофон Windows";
                case HeadsetGroups.Output: return "Громкость Windows";
                case HeadsetGroups.Timer: return "Таймер сна";
                case HeadsetGroups.Voice: return "Свой голос";
                case HeadsetGroups.Equalizer: return "Эквалайзер";
                default: return "Подсветка на ПК";
            }
        }

        internal static string Describe(HeadsetGroups group,HeadsetSnapshot s)
        {
            if(group==HeadsetGroups.Timer)
                return s.Timer.HasValue?HeadsetAutoOff.Label((HeadsetAutoOffDelay)s.Timer.Value):"—";
            if(group==HeadsetGroups.Equalizer)
                return s.Preset.HasValue?((HeadsetEqPreset)s.Preset.Value).ToString()+
                    (s.Curve==null?"":"   "+String.Join(" ",s.Curve)):"—";
            if(group==HeadsetGroups.Voice)
                return s.Monitor.HasValue?(s.Monitor.Value?"Вкл.":"Выкл.")+" · "+s.MonitorLevel+"/15":"—";
            if(group==HeadsetGroups.Light) return HeadsetStudio.Describe(s);
            var level=group==HeadsetGroups.Input?s.Input:s.Output;
            var mute=group==HeadsetGroups.Input?s.InputMuted:s.OutputMuted;
            return level.HasValue?level+"%"+(mute==true?" · выкл.":""):"—";
        }

        internal static bool Equal(HeadsetGroups group,HeadsetSnapshot a,HeadsetSnapshot b)
        {
            switch(group)
            {
                case HeadsetGroups.Output: return a.OutputId==b.OutputId && a.Output==b.Output && a.OutputMuted==b.OutputMuted;
                case HeadsetGroups.Input: return a.InputId==b.InputId && a.Input==b.Input && a.InputMuted==b.InputMuted;
                case HeadsetGroups.Timer: return a.Receiver==b.Receiver && a.Timer==b.Timer;
                case HeadsetGroups.Voice: return a.Receiver==b.Receiver && a.Monitor==b.Monitor && a.MonitorLevel==b.MonitorLevel;
                case HeadsetGroups.Equalizer: return a.Receiver==b.Receiver && a.Preset==b.Preset &&
                    (b.Curve==null || a.Curve!=null && a.Curve.SequenceEqual(b.Curve));
                default: return false;
            }
        }

        internal async Task Apply(HeadsetGroups selection, Func<bool> current)
        {
            if(Applied!=0 || selection==0 || (selection & ~Available)!=0)
                throw new InvalidOperationException("Выберите доступные изменения.");
            var fresh=await Read();
            foreach(var group in Order)
                if((selection&group)!=0 && group!=HeadsetGroups.Light && !Equal(group,fresh,Before))
                    throw new InvalidOperationException("Показания изменились. Повторите сверку.");
            Exception failure=null;
            try
            {
                foreach(var group in Order)
                {
                    if((selection&group)==0) continue;
                    if(!current()) throw new InvalidOperationException("Сменилось активное приложение.");
                    Applied|=group;
                    if(!await Write(group,Before,Target)) throw new IOException("Нет подтверждения для «"+Name(group)+"».");
                }
            }
            catch(Exception e) {failure=e;}
            if(failure!=null)
            {
                var result=await Restore();
                throw new IOException(failure.Message+" "+(result??"Прежние значения восстановлены."),failure);
            }
        }

        internal async Task<string> Restore()
        {
            var skipped=new List<string>();
            foreach(var group in Order.Reverse())
            {
                if((Applied&group)==0) continue;
                try
                {
                    if(group!=HeadsetGroups.Light)
                    {
                        var fresh=await Read();
                        if(Equal(group,fresh,Before)) {Applied&=~group;continue;}
                        if(!Equal(group,fresh,Target))
                        {
                            skipped.Add(Name(group));
                            // Don't overwrite an intervening manual change on a later retry.
                            bool observed=group==HeadsetGroups.Output ?
                                fresh.OutputId==Before.OutputId && fresh.Output.HasValue && fresh.OutputMuted.HasValue :
                                group==HeadsetGroups.Input ?
                                fresh.InputId==Before.InputId && fresh.Input.HasValue && fresh.InputMuted.HasValue :
                                fresh.Direct && fresh.Receiver==Before.Receiver && (group==HeadsetGroups.Timer ?
                                fresh.Timer.HasValue : group==HeadsetGroups.Voice ?
                                fresh.Monitor.HasValue && fresh.MonitorLevel.HasValue :
                                fresh.Preset.HasValue && (fresh.Preset!=255 || fresh.Curve!=null));
                            if(observed) Applied&=~group;
                            continue;
                        }
                    }
                    if(await Write(group,Target,Before)) Applied&=~group;
                    else skipped.Add(Name(group));
                }
                catch(Exception) {skipped.Add(Name(group));}
            }
            return skipped.Count==0?null:"Не удалось подтвердить возврат · "+String.Join(", ",skipped);
        }
    }

    internal sealed partial class BatteryOverlay
    {
        private HeadsetTransfer manualReturn,gameReturn;
        private bool headsetBusy;
        private readonly System.Windows.Forms.Timer headsetGames=new System.Windows.Forms.Timer {Interval=750};
        private readonly BasiliskLocalRuntime.Platform headsetSystem=new BasiliskLocalRuntime.Platform();
        private string lastGame,candidate;
        private DateTime retryAfter;
        private bool headsetBindings;
        private TaskCompletionSource<bool> transferDone;

        private Task<HeadsetSnapshot> CaptureHeadset()
        {
            return snapshots.Capture(headset.Status,microphone.Muted,cancellation.Token);
        }

        private HeadsetTransfer Prepare(HeadsetSnapshot before, HeadsetSnapshot desired, bool temporary)
        {
            var plan=new HeadsetTransfer(before,desired,settingsDialog==null || !settingsDialog.HeadsetLightDirty,microphone.Testing)
                {Read=CaptureHeadset,Saved=lighting.Saved,Temporary=temporary};
            plan.Write=(group,from,to)=>WriteGroup(plan,group,from,to);
            return plan;
        }

        private async Task<bool> WriteGroup(HeadsetTransfer plan,HeadsetGroups group,HeadsetSnapshot from,HeadsetSnapshot to)
        {
            bool undo=to==plan.Before;
            if(group==HeadsetGroups.Light)
            {
                if(undo)
                {
                    if(plan.Temporary) {lighting.SetTemporary(null);return true;}
                    if(plan.Installed==null) return lighting.Saved==plan.Saved;
                    if(!lighting.RestoreSaved(plan.Saved,plan.Installed)) return false;
                }
                else
                {
                    if(lighting.Saved!=plan.Saved || (settingsDialog!=null && settingsDialog.HeadsetLightDirty)) return false;
                    var next=HeadsetStudio.FromSnapshot(to,plan.Saved);
                    if(plan.Temporary) {lighting.SetTemporary(next);return true;}
                    lighting.Save(next);
                    plan.Installed=lighting.Saved;
                }
                if(settingsDialog!=null) settingsDialog.ReloadHeadsetLight();
                return true;
            }
            if(group==HeadsetGroups.Input || group==HeadsetGroups.Output)
            {
                bool input=group==HeadsetGroups.Input;
                using(var device=new BarracudaAudio())
                {
                    var pair=device.Read(false);
                    var original=input?pair.Input:pair.Output;
                    string id=input?from.InputId:from.OutputId;
                    int? level=input?to.Input:to.Output;
                    bool? mute=input?to.InputMuted:to.OutputMuted;
                    if(id==null || original.Id!=id || original.Level!=(input?from.Input:from.Output) ||
                        original.Muted!=(input?from.InputMuted:from.OutputMuted)) return false;
                    bool both=level!=original.Level && mute!=original.Muted;
                    // Mute before raising the volume. When unmuting, set the requested level first.
                    bool firstMute=both && mute==true;
                    int? stepLevel=firstMute?original.Level:level;
                    bool? stepMute=firstMute?mute:original.Muted;
                    bool verified=false;
                    try
                    {
                        if(both)
                        {
                            if(!device.SetEndpoint(id,input,firstMute?null:level,firstMute?mute:null)) return false;
                            var sample=device.Read(false);
                            var step=input?sample.Input:sample.Output;
                            if(step.Id!=id || step.Level!=stepLevel || step.Muted!=stepMute) return false;
                        }
                        if(!device.SetEndpoint(id,input,level==original.Level || both && !firstMute?null:level,
                            mute==original.Muted || firstMute?null:mute)) return false;
                        var check=device.Read(false);
                        var actual=input?check.Input:check.Output;
                        verified=actual.Id==id && actual.Level==level && actual.Muted==mute;
                        return verified;
                    }
                    finally
                    {
                        if(both && !verified)
                        {
                            var sample=device.Read(false);
                            var step=input?sample.Input:sample.Output;
                            if(step.Id==id && step.Level==stepLevel && step.Muted==stepMute)
                                device.SetEndpoint(id,input,firstMute?(int?)null:original.Level,firstMute?original.Muted:(bool?)null);
                        }
                    }
                }
            }
            bool one;
            if(Battery.SynapseRunning() || Battery.FindReceiver(out one)!=from.Receiver || !one) return false;
            if(group==HeadsetGroups.Timer)
            {
                var wanted=HeadsetAutoOff.Decode(to.Timer);
                var previous=await autoOff.RequestAsync(null,cancellation.Token);
                return wanted.HasValue && previous.HasValue && previous==HeadsetAutoOff.Decode(from.Timer) &&
                    await autoOff.RequestAsync(wanted,cancellation.Token)==wanted;
            }
            if(group==HeadsetGroups.Voice)
            {
                if(microphone.Testing) return false;
                var voice=await microphone.ReadPermanent(cancellation.Token);
                if(voice==null || voice.Enabled!=from.Monitor || voice.Level!=from.MonitorLevel) return false;
                return await microphone.CommitPermanent(to.Monitor.Value,to.MonitorLevel.Value,cancellation.Token,voice)!=null;
            }
            var curve=to.Curve==null?null:to.Curve.Select(v=>(sbyte)v).ToArray();
            var old=await equalizer.RequestAsync(null,cancellation.Token,from.Curve!=null);
            if(old==null || (int?)old.Preset!=from.Preset ||
                from.Curve!=null && (old.Curve==null || !old.Curve.Select(v=>(int)v).SequenceEqual(from.Curve))) return false;
            // A preset switch leaves the saved Custom curve intact.
            var eq=await equalizer.RequestAsync((HeadsetEqPreset)to.Preset.Value,cancellation.Token,curve!=null,
                undo && from.Curve==null ? null : curve);
            return eq!=null && (int?)eq.Preset==to.Preset && (curve==null || eq.Curve!=null && eq.Curve.SequenceEqual(curve));
        }

        private void ReloadHeadsetBindings()
        {
            if(settingsPath!=null) return;
            try {headsetBindings=HeadsetProfileStore.Load().Profiles.Any(p=>p.Automatic!=0);}
            catch(Exception) {headsetBindings=false;}
            lastGame=candidate=null;
            headsetGames.Enabled=headsetBindings || gameReturn!=null;
        }

        private string ForegroundGame()
        {
            var window=headsetSystem.Foreground();
            int pid=window==IntPtr.Zero?0:headsetSystem.Owner(window);
            if(pid<=0 || pid==headsetSystem.Self) return null;
            var path=headsetSystem.ApplicationPath(pid);
            return window==headsetSystem.Foreground() && headsetSystem.Owner(window)==pid?path:null;
        }

        private async Task StopGameProfile()
        {
            if(transferDone!=null) await transferDone.Task;
            if(gameReturn==null) return;
            var plan=gameReturn;
            var error=await plan.Restore();
            if(plan.Applied==0) gameReturn=null;
            if(error!=null) NotifyHeadset(error);
        }

        private void NotifyHeadset(string text)
        {
            if(!closing && !IsDisposed && !Disposing && IsHandleCreated)
            {
                if(sharedTray.Visible) sharedTray.ShowBalloonTip(4000,"Barracuda",text,ToolTipIcon.Info);
                else headset.LocalProfile(text,"Barracuda");
            }
        }

        private async void PollHeadsetGame(object sender,EventArgs e)
        {
            if(closing || openingSettings || settingsDialog!=null || headsetBusy || audioDialog!=null ||
                equalizerDialog!=null || cancellation.IsCancellationRequested) return;
            string path=ForegroundGame()??"";
            if(candidate!=path) {candidate=path;return;}
            if(path==lastGame || DateTime.UtcNow<retryAfter) return;
            lastGame=path;
            headsetBusy=true;
            transferDone=new TaskCompletionSource<bool>();
            try
            {
                if(gameReturn!=null)
                {
                    var error=await gameReturn.Restore();
                    if(gameReturn.Applied==0) gameReturn=null;
                    if(error!=null)
                    {
                        if(gameReturn!=null)
                        {
                            lastGame=null;
                            if(retryAfter==default(DateTime)) NotifyHeadset(error);
                            retryAfter=DateTime.UtcNow.AddSeconds(15);
                        }
                        else NotifyHeadset(error);
                        return;
                    }
                    retryAfter=default(DateTime);
                }
                var goal=HeadsetProfileStore.ForApplication(path);
                if(goal==null || !headsetBindings) return;
                var plan=Prepare(await CaptureHeadset(),goal,true);
                if(plan.Available==0) return;
                gameReturn=plan;
                await plan.Apply(plan.Available,()=>!closing && !openingSettings && settingsDialog==null && ForegroundGame()==path);
            }
            catch(Exception error)
            {
                if(gameReturn!=null && gameReturn.Applied!=0)
                {
                    lastGame=null;
                    retryAfter=DateTime.UtcNow.AddSeconds(15);
                }
                else gameReturn=null;
                NotifyHeadset(error.Message);
            }
            finally {CompleteTransfer();}
        }

        private void CompleteTransfer()
        {
            headsetBusy=false;
            var done=transferDone;
            transferDone=null;
            if(done!=null) done.TrySetResult(true);
        }
    }
}
