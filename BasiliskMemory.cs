using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;

namespace BarracudaOverlay
{
    internal sealed class BasiliskMemory
    {
        internal readonly string Path;
        internal readonly byte Active;
        internal readonly byte[] Slots;
        internal readonly string[] Details;
        internal readonly List<string> Reports=new List<string>();
        internal readonly bool[] Removable=new bool[5];
        internal readonly bool[] FromPC=new bool[5];
        internal BasiliskMacroCatalog Catalog;

        internal string MacroLabel(int id)
        {
            string name;
            return "Макрос №"+id+(Catalog!=null && Catalog.Names.TryGetValue(id,out name) ? " · "+name : "");
        }
        internal string CopyBlock;
        internal readonly BasiliskCharge.SlotImage[] Images=new BasiliskCharge.SlotImage[5];

        internal BasiliskMemory(string path,byte active,byte[] slots,string[] details)
        {
            Path=path;
            Active=active;
            Slots=(byte[])slots.Clone();
            Details=details;
        }

        internal bool SameProfiles(BasiliskMemory other)
        {
            return other!=null && Path==other.Path && Slots.SequenceEqual(other.Slots) &&
                Reports.SequenceEqual(other.Reports);
        }
    }

    internal static partial class BasiliskCharge
    {
        internal static bool ValidSlotSwitch(byte type,byte command,byte[] b)
        {
            return type==5 && command==4 && b!=null && b.Length==1 && b[0]>=1 && b[0]<=5;
        }

        // A missing feature report can be transient. Never retry a SET, a conflicting
        // inventory or a malformed non-null reply. Used only for GETs.
        private static QuerySetting SlotReader(QuerySetting get,CancellationToken token)
        {
            return (type,cmd,size,args)=>{
                token.ThrowIfCancellationRequested();
                if (cmd<0x80) throw new ArgumentException("Ожидался запрос чтения.");
                for (int attempt=0;;attempt++)
                {
                    try
                    {
                        var result=get(type,cmd,size,args);
                        if (result!=null || attempt>=2) return result;
                    }
                    catch (IOException) { if (attempt>=2) throw; }
                    if (token.WaitHandle.WaitOne(150*(attempt+1))) token.ThrowIfCancellationRequested();
                }
            };
        }

        private static BasiliskSnapshot MemoryInventory(QuerySetting source,CancellationToken token=default(CancellationToken))
        {
            var get=SlotReader(source,token);
            var capacity=get(5,0x8a,1);
            var inventory=ReadInventory(get);
            if (capacity==null || capacity.Length!=1 || capacity[0]!=5 || inventory.Active==0)
                throw new IOException("Не удалось подтвердить память и активный слот Basilisk.");
            return inventory;
        }

        internal static BasiliskMemory ReadMemory(CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            return WithReceiver((path,get,unused)=>ReadMemory(path,get,token));
        }

        internal static BasiliskMemory ReadMemory(string path,QuerySetting get,CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            var inventory=MemoryInventory(get,token);
            var read=SlotReader(get,token);
            var state=new BasiliskMemory(path,inventory.Active,inventory.Slots,new string[5]);
            foreach (byte slot in state.Slots)
            {
                var marks=new byte[256];
                var image=state.Images[slot-1]=new SlotImage();
                int start=state.Reports.Count;
                var scalar=read(4,0x85,7,slot);
                image.Add(slot,4,0x85,new[]{slot},scalar);
                state.Reports.Add(scalar==null ? "" : BitConverter.ToString(scalar));
                var snapshot=ReadSnapshot(slot,(type,cmd,size,args)=>{
                    token.ThrowIfCancellationRequested();
                    var reply=read(type,cmd,size,args);
                    if (reply==null || (size!=0 && reply.Length!=size))
                        throw new IOException("Неполный ответ при чтении слота "+slot+".");
                    if (type==2 && cmd==0x8c)
                    {
                        if (reply[0]!=slot || reply[1]!=args[1] || reply[2]>1)
                            throw new IOException("Не удалось подтвердить назначение кнопки.");
                        marks[args[1]]=reply[2];
                    }
                    if (type!=5) state.Reports.Add(BitConverter.ToString(reply));
                    if (type==2 || type==4 || type==15) image.Add(slot,type,cmd,args,reply);
                    return reply;
                });
                if (snapshot.Active!=state.Active || !state.Slots.SequenceEqual(snapshot.Slots) ||
                    snapshot.X==null || !snapshot.FreeSpin.HasValue || !snapshot.Smart.HasValue ||
                    !snapshot.Acceleration.HasValue || snapshot.Brightness.Any(v=>v<0))
                    throw new IOException("Состояние слота "+slot+" изменилось или не распознано.");
                foreach (byte id in ButtonIds.Skip(1))
                {
                    token.ThrowIfCancellationRequested();
                    var shifted=read(2,0x8c,10,slot,id,1);
                    if (shifted==null || shifted.Length!=10 || shifted[0]!=slot || shifted[1]!=id || shifted[2]!=marks[id])
                        throw new IOException("Не удалось подтвердить Hypershift слота "+slot+".");
                    state.Reports.Add(BitConverter.ToString(shifted));
                    image.Add(slot,2,0x8c,new byte[]{slot,id,1},shifted);
                }
                if (slot>1) image.ReadMarker(slot,read,token);
                state.Reports.Add(image.MetadataHash);
                image.Reports=state.Reports.Skip(start).ToArray();
                int stage=snapshot.Stage;
                string dpi=snapshot.X[stage]+(snapshot.X[stage]==snapshot.Y[stage] ? "" : "×"+snapshot.Y[stage]);
                state.Details[slot-1]=dpi+" DPI   ·   Ступень "+(stage+1)+" из "+snapshot.X.Length+"\r\n"+
                    String.Join("\r\n",snapshot.Summary().Take(4).Where(x=>x!=null).Concat(
                    snapshot.SkippedActions.Select((v,i)=>v==null ? null : "№"+(i+1)+" · "+v).Where(x=>x!=null)));
                if (image.AccelerationNote!=null)
                    state.Details[slot-1]=image.AccelerationNote+"\r\n\r\n"+state.Details[slot-1];
            }
            token.ThrowIfCancellationRequested();
            IdentifyCopies(state);
            var last=MemoryInventory(get,token);
            if (last.Active!=state.Active || !last.Slots.SequenceEqual(state.Slots))
                throw new IOException("Список слотов изменился. Повторите чтение.");
            token.ThrowIfCancellationRequested();
            return state;
        }

        internal static BasiliskMemory SwitchMemory(BasiliskMemory expected,byte target)
        {
            return WithReceiver((path,get,write)=>SwitchMemory(expected,target,path,get,write,
                DirectFrames.ReleaseForSwitch),WriteScope.Slot);
        }

        internal static BasiliskMemory SwitchMemory(BasiliskMemory expected,byte target,string path,
            QuerySetting get,Action<byte,byte,byte[]> write,Func<bool> release=null)
        {
            if (expected==null || String.IsNullOrEmpty(path) || path!=expected.Path ||
                !ValidSlotSwitch(5,4,new[]{target}) || !expected.Slots.Contains(target))
                throw new IOException("Проверьте приёмник и выберите назначенный слот.");
            var before=ReadMemory(path,get,CancellationToken.None);
            if (before.Active!=expected.Active || !before.SameProfiles(expected))
                throw new IOException("Состояние памяти изменилось. Повторите чтение.");
            if (target==before.Active) return before;
            if (release!=null && release()) return SwitchMemory(expected,target,path,get,write);
            try
            {
                write(5,4,new[]{target});
                return VerifySwitch(before,target,path,get);
            }
            catch (IOException error)
            {
                try
                {
                    var current=MemoryInventory(get);
                    if (!before.Slots.SequenceEqual(current.Slots) ||
                        (current.Active!=target && current.Active!=before.Active))
                        throw new IOException("Состав слотов изменился.");
                    if (current.Active==target)
                    {
                        try { write(5,4,new[]{before.Active}); }
                        catch (IOException) { } // A missing acknowledgement can still mean success.
                    }
                    VerifySwitch(before,before.Active,path,get);
                }
                catch (IOException)
                {
                    throw new IOException(error.Message+" Возврат не подтверждён. Проверьте слот "+before.Active+".",error);
                }
                throw new IOException(error.Message+" Исходный слот "+before.Active+" подтверждён.",error);
            }
        }

        private static BasiliskMemory VerifySwitch(BasiliskMemory before,byte target,string path,QuerySetting get)
        {
            CheckSlot(get,target);
            var after=ReadMemory(path,get,CancellationToken.None);
            if (after.Active!=target || !before.Slots.SequenceEqual(after.Slots))
                throw new IOException("Не удалось подтвердить активный слот или состав памяти.");
            foreach (byte slot in before.Slots)
            {
                var a=before.Images[slot-1];
                var b=after.Images[slot-1];
                if (a.MetadataHash!=b.MetadataHash)
                    throw new IOException("Слот "+slot+". "+(b.MetadataHash==null ?
                        "Нет ответа с меткой профиля." : "Не совпала метка профиля."));
                if (!a.Reports.SequenceEqual(b.Reports))
                    throw new IOException("Слот "+slot+". "+(b.Reports[0]=="" ?
                        "Нет ответа с текущим DPI." : "Настройки или назначения не совпали."));
            }
            VerifyLiveSlot(after,SlotReader(get,CancellationToken.None));
            CheckSlot(get,target);
            return after;
        }

        private static void VerifyLiveSlot(BasiliskMemory state,QuerySetting get)
        {
            // Read effective values independently from bank zero. A selector ACK alone
            // doesn't establish that the wheel, lighting and both button layers switched.
            foreach (var field in state.Images[state.Active-1].Fields)
            {
                var args=(byte[])field.Args.Clone();
                args[0]=0;
                byte command=(byte)(field.Command|128);
                var reply=get(field.Type,command,field.Size,args);
                if (reply==null || reply.Length!=field.Size || (args.Length==3 && reply[2]>1))
                    throw new IOException("Не удалось прочитать действующие настройки мыши.");
                var live=new SlotImage();
                live.Add(0,field.Type,command,args,reply);
                if (live.Fields.Count!=1 || !field.Payload.SequenceEqual(live.Fields[0].Payload))
                    throw new IOException(String.Format("Действующие настройки отличаются от слота {0} ({1:X2}/{2:X2}).",
                        state.Active,field.Type,command));
            }
        }
    }
}
