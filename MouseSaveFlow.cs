using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace BarracudaOverlay
{
    internal sealed partial class NocturneMousePage
    {
        internal Func<bool> LightingAvailable;
        internal Func<Task> PauseLighting;
        internal Action ResumeProfiles;
        internal Func<bool> CommitSettings;
        internal Action<bool> ReviewRequested;
        internal string SaveNotice;
        internal bool NoticeWarning;
        private bool? DeviceLightOn;
        private bool readingPower;
        private DateTime nextPowerRead;
        private readonly Dictionary<string,List<MouseOperation>> pending = new Dictionary<string,List<MouseOperation>>();
        private string ProfileName { get { return data.Names[data.Selected]; } }
        internal bool WaitingForDevice { get { return pending.ContainsKey(ProfileName); } }
        internal bool CanSync
        {
            get
            {
                var current=BasiliskCharge.Latest;
                return current!=null && current.Percent.HasValue && current.Detail.Split('·')[0].Trim()=="2,4 ГГц";
            }
        }

        private async void ReadDeviceLighting()
        {
            if (!Visible || (tab!=3 && tab!=8) || readingPower || !Receiver || loadError!=null ||
                LightingAvailable==null || !LightingAvailable() || savedChroma || DateTime.UtcNow<nextPowerRead) return;
            readingPower=true;
            nextPowerRead=DateTime.UtcNow.AddSeconds(12);
            bool? actual=null;
            try { actual=await Task.Run(()=>BasiliskCharge.ReadLightPower()); }
            catch (Exception) { /* Unavailable is distinct from a confirmed zero. */ }
            finally { readingPower=false; }
            if (IsDisposed || Disposing || !Receiver || !LightingAvailable() || actual==DeviceLightOn) return;
            DeviceLightOn=actual;
            if (Visible && (tab==3 || tab==8)) Rebuild();
        }

        internal void DiscardMouse()
        {
            if(WriteTask!=null) return;
            data=Snapshot(saved);
            ResetDraftHistory();
            HasChanges=false;
            SaveNotice=null;
            Rebuild();
            changed();
        }

        internal void CommitEditors()
        {
            foreach(var editor in editors.ToArray()) if(!editor.IsDisposed) editor.CommitText();
        }

        private void CompareSavedProfile()
        {
            if(Receiver && !HasChanges && ReviewRequested!=null) ReviewRequested(!WaitingForDevice);
        }

        private void Notice(string text,bool warning=false)
        {
            SaveNotice=text;
            NoticeWarning=warning;
        }

        internal async Task ReviewSave(bool compareAll)
        {
            if(WriteTask!=null || loadError!=null || CommitSettings==null) return;
            CommitEditors();
            if(compareAll && HasChanges) return;
            if(!compareAll && !HasChanges && !WaitingForDevice) return;
            content.Enabled=false;
            Notice("Сверяем настройки…");
            WriteTask=ReviewAsync(compareAll);
            changed();
            try { await WriteTask; }
            catch(Exception e)
            {
                if(!IsDisposed)
                {
                    Notice("Проверка прервана",true);
                    MessageBox.Show(FindForm(),e.Message,"Настройки мыши",MessageBoxButtons.OK,MessageBoxIcon.Warning);
                }
            }
            finally
            {
                WriteTask=null;
                if(!IsDisposed && !Disposing)
                {
                    content.Enabled=true;
                    nextPowerRead=DateTime.MinValue;
                    Rebuild();
                    changed();
                }
            }
        }

        private async Task ReviewAsync(bool compareAll)
        {
            await Task.Yield();
            bool resume=false;
            try
            {
                if(IsDisposed || Disposing) return;
                var owner=FindForm();
                var draft=data.Copy();
                string snapshot=draft.Serialize(),name=ProfileName;
                var baseline=Snapshot(saved);
                var undo=new List<Action>();
                var local=DraftChanges(null,undo);
                var tasks=MouseOperation.Create(baseline,draft,RequestedLightPower,compareAll,
                    WaitingForDevice ? pending[name] : new List<MouseOperation>());
                if(compareAll && !MouseDraftDialog.SelectOperations(owner,scale(100)/100f,tasks))
                {
                    SaveNotice=null;
                    return;
                }
                var ready=new List<MouseOperation>();
                bool lights=tasks.Any(o=>o.Section==MouseSection.Lighting);
                string blocked=null;
                if(tasks.Count>0)
                {
                    if(!CanSync)
                        blocked=Paused ? "Закройте Synapse для записи в мышь." : "Для записи в мышь подключите приёмник 2,4 ГГц.";
                    else if(lights && LightingAvailable!=null && !LightingAvailable())
                        blocked="Дождитесь выхода из режима автогашения и повторите сверку.";
                    else
                    {
                        try
                        {
                            if(lights && savedChroma && PauseLighting!=null)
                            {
                                resume=true;
                                await PauseLighting();
                            }
                            await Task.Run(()=>MouseOperation.ReadAll(tasks,draft));
                            ready.AddRange(tasks.Where(o=>o.Preview.Changes.Count!=0));
                        }
                        catch(Exception e) { blocked=e.Message; }
                    }
                }
                if(IsDisposed || Disposing || owner==null || owner.IsDisposed) return;
                if(!HasChanges && ready.Count==0)
                {
                    if(blocked==null) pending.Remove(name);
                    Notice(blocked==null ? "✓  Отличий нет" : "Сверка недоступна",blocked!=null);
                    MessageBox.Show(owner,blocked ?? "Проверенные параметры совпадают. Запись не требуется.",
                        "Сверка с мышью",MessageBoxButtons.OK,blocked==null ? MessageBoxIcon.Information : MessageBoxIcon.Warning);
                    return;
                }
                var rows=new List<string[]>();
                foreach(var row in local)
                    rows.Add(new[]{row[0]=="Мышь" ? "Мышь" : "ПК · "+row[0],row[1],row[2],row[3]});
                foreach(var op in ready)
                {
                    foreach(var change in op.Preview.Changes)
                    {
                        string where=op.Section==MouseSection.Power || change.Label=="Частота опроса"
                            ? "Вся мышь" : "Слот "+op.Preview.Slot;
                        string label=op.Section==MouseSection.Buttons ? op.Title : change.Label;
                        rows.Add(new[]{where,label,change.Before,change.After});
                    }
                }
                if(blocked!=null) rows.Add(new[]{"Мышь","Запись недоступна",blocked,"Повторите сверку позже"});
                bool write=ready.Count>0;
                string detail=write ? "Профиль «"+name+"» · слот "+ready[0].Preview.Slot+
                    ". Сверьте каждую строку перед записью. Общие параметры действуют во всех слотах." :
                    blocked!=null ? "Доступно сохранение на ПК. После подключения потребуется ручное подтверждение." :
                    "Изменения профиля «"+name+"» на ПК. Запись в память мыши не требуется.";
                string message=HasChanges ? "Сохранятся и другие правки приложения. " : "";
                if(draft.UsesChroma && !draft.Current.LightOff) message+="Живой эффект требует открытого приложения и ненулевой яркости зон. ";
                if(ready.Any(o=>o.Section==MouseSection.Buttons && draft.Current.Local(o.Key)!=null))
                    message+="В мыши сохраняется сочетание. Команду выполняет " + AppBrand.Name + ". ";
                if(write && ready.Any(o=>o.Section==MouseSection.Buttons && o.Key==10))
                    message+="№11 меняет профиль на дне мыши. ";
                if(write && ready.Any(o=>o.Section==MouseSection.Lighting && o.Light==MouseLightAction.Off))
                    message+="Зоны погаснут. Эффект слота сохранится.";
                DialogResult result;
                using(var dialog=new MouseDraftDialog(rows,scale(100)/100f,undo,HasChanges,write,detail,message))
                {
                    result=dialog.ShowDialog(owner);
                    if(result==DialogResult.Retry)
                    {
                        undo[dialog.RestoreIndex]();
                        Edit();
                        return;
                    }
                }
                if(result!=DialogResult.OK && result!=DialogResult.Ignore) { SaveNotice=null; return; }
                if(IsDisposed || Disposing || owner.IsDisposed || snapshot!=data.Serialize())
                    throw new IOException("Черновик изменился. Повторите сверку.");
                bool localSaved=HasChanges;
                if(localSaved)
                {
                    if(!CommitSettings()) { SaveNotice=null; return; }
                    resume=true;
                }
                if(!compareAll && (blocked!=null || result==DialogResult.Ignore))
                {
                    pending[name]=blocked!=null ? tasks : ready;
                    Notice("Профиль сохранён · запись отложена");
                    return;
                }
                pending.Remove(name);
                if(!write) { Notice("✓  Сохранено на ПК"); return; }
                int count=ready.Count;
                pending[name]=ready;
                Notice("Проверяем запись…");
                changed();
                try
                {
                    if(!CanSync || lights && LightingAvailable!=null && !LightingAvailable())
                        throw new IOException("Изменилось подключение или состояние подсветки.");
                    await Task.Run(()=>MouseOperation.ApplySelected(ready,draft,(op,p)=>op.Preview.Apply(p)));
                    pending.Remove(name);
                    Notice(localSaved ? "✓  Сохранено · мышь проверена" : "✓  Изменения в мыши проверены");
                }
                catch(Exception e)
                {
                    Notice("Мышь · нужна сверка",true);
                    if(!IsDisposed && !owner.IsDisposed)
                        MessageBox.Show(owner,(localSaved ? "Профиль на ПК сохранён. " : "")+
                            "Проверено операций "+(count-ready.Count)+" из "+count+".\n"+
                            "Осталось сверить · "+String.Join(", ",ready.Select(o=>o.Title))+".\n\n"+e.Message+
                            "\n\nНажмите «Сверить…», чтобы повторить проверку оставшихся параметров.",
                            "Запись не завершена",MessageBoxButtons.OK,MessageBoxIcon.Warning);
                }
                finally
                {
                    memorySnapshot=null;
                    if(lights) DeviceLightOn=null;
                }
            }
            finally { if(resume && ResumeProfiles!=null) ResumeProfiles(); }
        }
    }
}
