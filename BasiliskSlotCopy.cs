using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;

namespace BarracudaOverlay
{
    internal static partial class BasiliskCharge
    {
        private static string Digest(byte[] data)
        {
            using (var hash=SHA256.Create()) return BitConverter.ToString(hash.ComputeHash(data)).Replace("-","");
        }

        internal sealed class SlotImage
        {
            internal sealed class Field
            {
                internal byte Type,Command;
                internal byte[] Payload,Args;
                internal int Size;
            }
            internal readonly List<Field> Fields=new List<Field>();
            internal bool Valid=true;
            internal Guid Marker;
            internal byte Origin;
            internal string MetadataHash;
            internal string AccelerationNote;
            internal string[] Reports;

            // Normalize only the bank and the last-written layer marker. Preserve action bytes.
            internal void Add(byte slot,byte type,byte cmd,byte[] args,byte[] reply)
            {
                if (reply==null || reply.Length==0 || (reply[0]!=slot && !(type==15 && cmd==0x82 && reply[0]==0)) ||
                    (args.Length>1 && (reply.Length<2 || reply[1]!=args[1])))
                { Valid=false; return; }
                byte[] b=(byte[])reply.Clone();
                b[0]=2; // Canonical spare bank for comparisons, replaced before SET.
                if (type==2 && cmd==0x8c) b[2]=args[2];
                if (type==15 && cmd==0x82 && b.Length==12 && b[2]==1 && b.Skip(9).All(x=>x==0))
                    Array.Resize(ref b,9);
                byte command=(byte)(cmd&127);
                if (!ValidCopyWrite(type,command,b)) Valid=false;
                Fields.Add(new Field{Type=type,Command=command,Payload=b,Args=args,Size=reply.Length});
            }

            internal string Signature(Guid id,bool reverseAcceleration=false)
            {
                var bytes=new List<byte>(id.ToByteArray());
                foreach (var f in Fields)
                {
                    bytes.Add(f.Type);
                    bytes.Add(f.Command);
                    bytes.Add((byte)f.Payload.Length);
                    if (reverseAcceleration && f.Type==2 && f.Command==0x16)
                    {
                        bytes.Add(f.Payload[0]);
                        bytes.Add((byte)(1-f.Payload[1]));
                    }
                    else bytes.AddRange(f.Payload);
                }
                return Digest(bytes.ToArray());
            }

            internal byte[] Metadata(byte source,byte slot,Guid id,bool reverseAcceleration=false)
            {
                var data=new byte[250];
                id.ToByteArray().CopyTo(data,0);
                // Keep the entire label in page one. All other fields, including owner, are empty.
                string origin=source==0 ? "P" : source.ToString();
                Encoding.ASCII.GetBytes("not_synapse "+origin+"-"+slot+" "+Signature(id,reverseAcceleration).Substring(0,32)).CopyTo(data,16);
                return data;
            }

            internal void ReadMarker(byte slot,QuerySetting get,CancellationToken token)
            {
                var data=new byte[250];
                for (int offset=0;offset<data.Length;offset+=64)
                {
                    token.ThrowIfCancellationRequested();
                    byte[] header={slot,0,(byte)offset,0,250};
                    var page=get(5,0x88,80,header);
                    if (page==null || page.Length!=80 || !header.SequenceEqual(page.Take(5))) return;
                    Array.Copy(page,5,data,offset,Math.Min(64,data.Length-offset));
                }
                MetadataHash=Digest(data);
                var id=new Guid(data.Take(16).ToArray());
                byte source=data[28]=='P' ? (byte)0 : (byte)(data[28]-'0');
                if (!Valid || id==Guid.Empty || source>5 || source==slot) return;
                if (data.SequenceEqual(Metadata(source,slot,id)))
                { Marker=id; Origin=source; }
                // Synapse can rewrite wheel acceleration on startup. A near match is
                // diagnostic only and never qualifies the slot for removal.
                else if (data.SequenceEqual(Metadata(source,slot,id,true)))
                {
                    var flag=Fields.First(f=>f.Type==2 && f.Command==0x16);
                    AccelerationNote="После записи изменилось ускорение прокрутки. При создании профиля оно было "+
                        (flag.Payload[1]==0 ? "включено." : "выключено.")+" Удаление заблокировано.";
                }
            }

            internal bool Same(SlotImage other)
            {
                return other!=null && Valid && other.Valid && Signature(Guid.Empty)==other.Signature(Guid.Empty);
            }
        }

        private static void IdentifyCopies(BasiliskMemory memory)
        {
            if (!memory.Images[memory.Active-1].Valid)
                memory.CopyBlock="Не все настройки активного слота распознаны. Копирование недоступно.";
            foreach (byte slot in memory.Slots)
            {
                var image=memory.Images[slot-1];
                memory.FromPC[slot-1]=image.Marker!=Guid.Empty && image.Origin==0;
                memory.Removable[slot-1]=slot>1 && slot!=memory.Active && (memory.FromPC[slot-1] ||
                    (image.Origin!=0 && image.Same(memory.Images[image.Origin-1])));
            }
        }

        internal static bool ValidCopyWrite(byte type,byte cmd,byte[] b)
        {
            if (b==null || b.Length==0 || b[0]<2 || b[0]>5) return false;
            if (type==5)
            {
                if (cmd==2 || cmd==3) return b.Length==1;
                if (cmd!=8 || b.Length<5 || b[1]!=0 || b[2]%64!=0 || b[3]!=0 || b[4]!=250 ||
                    b.Length!=5+Math.Min(64,250-b[2])) return false;
                if (b[2]!=0) return b.Skip(5).All(x=>x==0);
                return b.Skip(5).Take(16).Any(x=>x!=0) &&
                    (b[33]=='P' || (b[33]>='1' && b[33]<='5' && b[33]!='0'+b[0])) &&
                    Encoding.ASCII.GetString(b,21,16)=="not_synapse "+(char)b[33]+"-"+b[0]+" " &&
                    b.Skip(37).All(x=>(x>='0' && x<='9') || (x>='A' && x<='F'));
            }
            if (type==15) return ValidLightingWrite(cmd,b);
            if (type==2 && cmd==12) return b.Length==10 && Array.IndexOf(ButtonIds,b[1])>0 &&
                b[2]<=1 && (DecodeAction(b)>=0 || IsShiftModifier(b) || MacroLinkId(b)>0);
            return (type==4 || type==2) && ValidControlWrite(type,cmd,b);
        }

        internal static BasiliskMemory CopyMemory(BasiliskMemory expected,byte target)
        {
            return WithReceiver((path,get,write)=>ChangeCopy(expected,target,false,path,get,write),WriteScope.Copy);
        }

        internal static BasiliskMemory RemoveMemoryCopy(BasiliskMemory expected,byte target)
        {
            return WithReceiver((path,get,write)=>ChangeCopy(expected,target,true,path,get,write),WriteScope.Copy);
        }

        private static void VerifyOtherSlots(BasiliskMemory before,BasiliskMemory after,byte target,bool present)
        {
            if (before.Active!=after.Active || after.Slots.Contains(target)!=present ||
                !before.Slots.Where(x=>x!=target).SequenceEqual(after.Slots.Where(x=>x!=target)) ||
                before.Slots.Where(x=>x!=target).Any(x=>!before.Images[x-1].Reports.SequenceEqual(after.Images[x-1].Reports)))
                throw new IOException("Изменились другие слоты или настройки мыши. Обновите список.");
        }

        private static void RequireSpare(BasiliskMemory before,byte target,QuerySetting get,string metadataHash=null)
        {
            var inventory=MemoryInventory(get);
            if (inventory.Active!=before.Active || target==inventory.Active || !inventory.Slots.Contains(target) ||
                !before.Slots.Where(x=>x!=target).SequenceEqual(inventory.Slots.Where(x=>x!=target)))
                throw new IOException("Состав слотов изменился. Обновите список.");
            if (metadataHash!=null)
            {
                var check=new SlotImage();
                check.ReadMarker(target,get,CancellationToken.None);
                if (metadataHash!=check.MetadataHash)
                    throw new IOException("Не удалось подтвердить метку копии в слоте "+target+".");
                CheckSlot(get,before.Active);
            }
        }

        private static BasiliskMemory FreeSpare(BasiliskMemory before,byte target,string path,QuerySetting get,
            Action<byte,byte,byte[]> write,string metadataHash)
        {
            RequireSpare(before,target,get,metadataHash);
            IOException lostAck=null;
            try { write(5,3,new[]{target}); }
            catch (IOException error) { lostAck=error; }
            // After a delete ACK the receiver can briefly fail the inventory GETs.
            // Only retry the read, never the delete or an unexpected valid inventory.
            BasiliskSnapshot inventory;
            try { inventory=MemoryInventory(get); }
            catch (IOException error)
            {
                throw new IOException("Не удалось проверить результат удаления. Прочитайте слоты заново.",error);
            }
            if (inventory.Slots.Contains(target))
                throw new IOException("Слот "+target+" по-прежнему занят. Прочитайте слоты заново.",lostAck);
            if (inventory.Active!=before.Active ||
                !before.Slots.Where(x=>x!=target).SequenceEqual(inventory.Slots))
                throw new IOException("Состав слотов изменился. Обновите список.");
            var restored=ReadMemory(path,get,CancellationToken.None);
            VerifyOtherSlots(before,restored,target,false);
            return restored;
        }

        internal static BasiliskMemory ChangeCopy(BasiliskMemory expected,byte target,bool remove,string path,
            QuerySetting get,Action<byte,byte,byte[]> write)
        {
            return ChangeSpare(expected,target,remove,path,get,write,null);
        }

        private static BasiliskMemory ChangeSpare(BasiliskMemory expected,byte target,bool remove,string path,
            QuerySetting get,Action<byte,byte,byte[]> write,SlotImage fromPC)
        {
            if (expected==null || String.IsNullOrEmpty(path) || path!=expected.Path || target<2 || target>5 ||
                target==expected.Active || (remove ? !expected.Removable[target-1] : expected.Slots.Contains(target)))
                throw new IOException("Проверьте приёмник и выбранный слот.");
            var before=ReadMemory(path,get,CancellationToken.None);
            if (before.Active!=expected.Active || !before.SameProfiles(expected))
                throw new IOException("Состояние памяти изменилось. Повторите чтение.");
            if (remove)
            {
                if (!before.Removable[target-1]) throw new IOException("Слот защищён от удаления.");
                return FreeSpare(before,target,path,get,write,before.Images[target-1].MetadataHash);
            }
            if (before.CopyBlock!=null) throw new IOException(before.CopyBlock);
            var source=fromPC ?? before.Images[before.Active-1];
            var id=Guid.NewGuid();
            var data=source.Metadata(fromPC==null ? before.Active : (byte)0,target,id);
            string metadataHash=null;
            // Without a creation ACK, a new bank could belong to another application.
            try { write(5,2,new[]{target}); }
            catch (IOException error)
            {
                throw new IOException("Создание не подтверждено. Проверьте слот "+target+".",error);
            }
            try
            {
                RequireSpare(before,target,get);
                for (int offset=0;offset<data.Length;offset+=64)
                {
                    CheckSlot(get,before.Active);
                    byte[] header={target,0,(byte)offset,0,250};
                    write(5,8,header.Concat(data.Skip(offset).Take(64)).ToArray());
                    // The complete marker fits on the first page. Remaining pages must be zero.
                    if (offset==0) metadataHash=Digest(data);
                }
                RequireSpare(before,target,get,metadataHash);
                // Disable Smart-Reel before free spin. Keep the original field order for signatures.
                foreach (var field in source.Fields.OrderBy(f=>f.Type==2 && f.Command==23 && f.Payload[1]==0 ? 0 : 1))
                {
                    var args=(byte[])field.Args.Clone();
                    args[0]=target;
                    byte cmd=(byte)(field.Command|128);
                    var reply=get(field.Type,cmd,field.Size,args);
                    if (reply==null || reply.Length!=field.Size)
                        throw new IOException("Нет ответа при чтении нового слота.");
                    var current=new SlotImage();
                    current.Add(target,field.Type,cmd,args,reply);
                    if (current.Fields.Count==0 || (args.Length==3 && reply[2]>1))
                        throw new IOException("Неверный ответ при чтении нового слота.");
                    if (field.Payload.SequenceEqual(current.Fields[0].Payload)) continue;
                    var payload=(byte[])field.Payload.Clone();
                    payload[0]=target;
                    RequireSpare(before,target,get,metadataHash);
                    write(field.Type,field.Command,payload);
                }
                var after=ReadMemory(path,get,CancellationToken.None);
                VerifyOtherSlots(before,after,target,true);
                if (!after.Removable[target-1] || after.Images[target-1].Marker!=id ||
                    after.FromPC[target-1]!=(fromPC!=null) || !source.Same(after.Images[target-1]))
                    throw new IOException("Настройки копии не подтверждены.");
                return after;
            }
            catch (IOException error)
            {
                try { FreeSpare(before,target,path,get,write,metadataHash); }
                catch (IOException)
                {
                    throw new IOException(error.Message+" Возврат не подтверждён. Проверьте слот "+target+".",error);
                }
                throw new IOException(error.Message+" Исходное состояние подтверждено.",error);
            }
        }
    }
}
