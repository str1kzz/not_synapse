using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;

namespace BarracudaOverlay
{
    internal static partial class BasiliskCharge
    {
        private const int UploadLimit=BasiliskMacroEncoder.Limit;
        private static readonly byte[] UploadPrefix=Encoding.ASCII.GetBytes("NSM1");
        private static readonly byte[] UploadTag=Encoding.ASCII.GetBytes("not_synapse.v1");
        internal static bool HasUploadPrefix(byte[] bytes)
        {
            return bytes!=null && bytes.Take(4).SequenceEqual(UploadPrefix);
        }

        // Restrict writes to the IDs our allocator uses. Never format or compact storage.
        internal static bool ValidMacroWrite(byte type,byte command,byte[] b)
        {
            if (type!=6 || b==null || b.Length<2 || b[0]<0x50 || b[0]>0x5f) return false;
            if (command==3) return b.Length==2;
            if (b.Length<6) return false;
            if (command==12)
                return b[2]==0 && b[3]%64==0 && Word(b,4)==250 &&
                    b.Length==6+Math.Min(64,250-b[3]) && (b[3]!=0 || HasUploadPrefix(b.Skip(6).ToArray()));
            if (b[2]!=0 || b[3]!=0) return false;
            int value=Word(b,4);
            if (command==8) return b.Length==6 && value>=2 && value<=UploadLimit;
            return command==9 && b.Length>=8 && b[6]==b.Length-7 && b[6]<=72 &&
                value%72==0 && value+b[6]<=UploadLimit;
        }

        private static byte[] MacroIdBytes(int id) { return new byte[]{(byte)(id>>8),(byte)id}; }

        private static byte[] MacroMetadata(int id,byte[] guid,string name,int count,byte[] data)
        {
            var bytes=new byte[250];
            guid.CopyTo(bytes,0);
            UploadPrefix.CopyTo(bytes,0);
            // The item count in the name structure is little endian, unlike HID headers.
            bytes[16]=(byte)count;
            bytes[17]=(byte)(count>>8);
            Encoding.UTF8.GetBytes(name).CopyTo(bytes,20);
            UploadTag.CopyTo(bytes,120);
            var fingerprint=Digest(MacroIdBytes(id).Concat(bytes).Concat(data).ToArray());
            Encoding.ASCII.GetBytes(fingerprint.Substring(0,32)).CopyTo(bytes,152);
            return bytes;
        }

        private static byte[] ReadMacroMetadata(QuerySetting get,int id)
        {
            var buf=new byte[250];
            for (int offset=0;offset<250;offset+=64)
            {
                int n=Math.Min(64,250-offset);
                byte[] header={(byte)(id>>8),(byte)id,0,(byte)offset,0,250};
                var page=get(6,0x8c,n+6,header.Take(4).ToArray());
                if (page==null || page.Length!=n+6 || !header.SequenceEqual(page.Take(6))) return null;
                Array.Copy(page,6,buf,offset,n);
            }
            return buf;
        }

        private static int MacroLength(QuerySetting get,int id)
        {
            var size=get(6,0x88,6,MacroIdBytes(id));
            if (size==null || size.Length!=6 || Word(size,0)!=id || Word(size,2)!=0) return -1;
            return Word(size,4);
        }

        // Only a tagged record can reach the event GET. Names, storage and directory
        // queries for other macros never fetch their keystrokes or mouse movements.
        internal static string VerifiedUpload(QuerySetting get,int id,byte[] first)
        {
            if (id<0x5000 || id>=0x6000 || !HasUploadPrefix(first)) return null;
            var meta=ReadMacroMetadata(get,id);
            if (meta==null || !meta.Take(first.Length).SequenceEqual(first) ||
                !meta.Skip(120).Take(UploadTag.Length).SequenceEqual(UploadTag)) return null;
            string name=BasiliskMacroCatalog.Label(meta);
            int size=MacroLength(get,id);
            if (name==null || size<2 || size>UploadLimit) return null;
            var data=new byte[size];
            for (int offset=0;offset<size;offset+=72)
            {
                int n=Math.Min(72,size-offset);
                byte[] header={(byte)(id>>8),(byte)id,0,0,(byte)(offset>>8),(byte)offset,(byte)n};
                var page=get(6,0x89,7+n,header);
                if (page==null || page.Length!=7+n || !header.SequenceEqual(page.Take(7))) return null;
                Array.Copy(page,7,data,offset,n);
            }
            int count=meta[16]+256*meta[17];
            return BasiliskMacroEncoder.Valid(data,count) &&
                meta.SequenceEqual(MacroMetadata(id,meta.Take(16).ToArray(),name,count,data)) ? Digest(meta) : null;
        }

        internal static int[] OwnMacroIds(BasiliskMemory state)
        {
            return state==null || state.Catalog==null ? new int[0] : state.Catalog.Owned.Keys.OrderBy(id=>id).ToArray();
        }

        private static bool Referenced(BasiliskMemory state,int id)
        {
            foreach (byte slot in state.Slots)
            {
                var image=state.Images[slot-1];
                if (image==null) return true;
                var buttons=image.Fields.Where(f=>f.Type==2 && f.Command==12).ToArray();
                if (buttons.Length!=2*(ButtonIds.Length-1) ||
                    buttons.Any(f=>MacroFunction(f.Payload[3]) &&
                        (MacroLinkId(f.Payload)==0 || MacroLinkId(f.Payload)==id))) return true;
            }
            return false;
        }

        private static int SpaceNeeded(int size) { return 256+((size+255)/256)*256; }

        internal static string PreviewMacroUpload(BasiliskMemory state,BasiliskProfiles draft,int index,int removeId)
        {
            if (state==null || state.Catalog==null || state.Catalog.Count!=state.Catalog.Ids.Length)
                throw new IOException("Сначала прочитайте полный список макросов.");
            if (removeId!=0)
            {
                if (index!=-1 || !OwnMacroIds(state).Contains(removeId))
                    throw new IOException("Удалять можно только проверенные записи этой программы.");
                if (Referenced(state,removeId))
                    throw new IOException("Сначала снимите привязки во всех слотах. Неизвестный режим макроса тоже блокирует удаление.");
                return state.MacroLabel(removeId)+"\r\nПривязок в слотах нет.\r\nВ библиотеке на ПК запись сохранится.";
            }
            if (draft==null || draft.MacroLibrary==null || index<0 || index>=draft.MacroLibrary.Length)
                throw new IOException("Выберите макрос в библиотеке на ПК.");
            if (state.Catalog.Count>=100) throw new IOException("В памяти нет свободных номеров.");
            int count;
            var data=BasiliskMacroEncoder.Encode(draft,index,out count);
            string name=draft.MacroLibrary[index].Name;
            if (String.IsNullOrWhiteSpace(name) || name.Length>32 || Encoding.UTF8.GetByteCount(name)>99 ||
                name.Any(c=>Char.IsControl(c) || Char.GetUnicodeCategory(c)==System.Globalization.UnicodeCategory.Format ||
                    c=='\u2028' || c=='\u2029') || Encoding.UTF8.GetString(Encoding.UTF8.GetBytes(name))!=name)
                throw new IOException("Проверьте имя макроса.");
            if (state.Catalog.Owned.Keys.Any(x=>String.Equals(state.Catalog.Names[x],name,StringComparison.OrdinalIgnoreCase)))
                throw new IOException("Макрос этой программы с таким именем уже есть в мыши.");
            return "«"+name+"» · событий "+count+"\r\nДанные "+data.Length+" Б · потребуется "+SpaceNeeded(data.Length)+
                " Б\r\nЗагрузка без запуска и назначения кнопки.";
        }


        private static BasiliskMemory MacroState(string path,QuerySetting get)
        {
            var state=ReadMemory(path,get,CancellationToken.None);
            state.Catalog=BasiliskMacroCatalog.Read(SlotReader(get,CancellationToken.None),MacroIds(state),
                CancellationToken.None,true);
            if (state.Catalog.Count!=state.Catalog.Ids.Length)
                throw new IOException("Не удалось подтвердить каталог макросов.");
            return state;
        }

        private static void CheckMacroState(BasiliskMemory original,BasiliskMemory current,int added,int removed)
        {
            var ids=original.Catalog.Ids.Where(id=>id!=removed).Concat(added==0 ? new int[0] : new[]{added});
            if (original.Active!=current.Active || !original.SameProfiles(current) ||
                !ids.OrderBy(x=>x).SequenceEqual(current.Catalog.Ids) ||
                original.Catalog.Owned.Any(item=>item.Key!=removed &&
                    (!current.Catalog.Owned.ContainsKey(item.Key) || current.Catalog.Owned[item.Key]!=item.Value)))
                throw new IOException("Слоты или каталог макросов изменились. Повторите чтение.");
        }

        internal static BasiliskMemory ChangeMacro(BasiliskMemory state,BasiliskProfiles draft,int index,int removeId)
        {
            return WithReceiver((path,get,write)=>ChangeMacro(state,draft,index,removeId,path,get,write),WriteScope.MacroUpload);
        }

        internal static BasiliskMemory ChangeMacro(BasiliskMemory expected,BasiliskProfiles draft,int index,int removeId,
            string path,QuerySetting get,Action<byte,byte,byte[]> write)
        {
            if (expected==null || String.IsNullOrEmpty(path) || path!=expected.Path)
                throw new IOException("Проверьте приёмник и активный слот.");
            PreviewMacroUpload(expected,draft,index,removeId);
            var before=MacroState(path,get);
            CheckMacroState(expected,before,0,0);
            PreviewMacroUpload(before,draft,index,removeId);
            var read=SlotReader(get,CancellationToken.None);
            VerifyLiveButtons(before,read);
            int id=removeId;
            Action<byte,byte[]> send=(command,bytes)=>{
                if (!ValidMacroWrite(6,command,bytes) || Word(bytes,0)!=id)
                    throw new IOException("Неверная команда записи макроса.");
                CheckSlot(read,before.Active);
                write(6,command,bytes);
            };

            if (removeId!=0)
            {
                string signature=VerifiedUpload(read,id,UploadPrefix);
                if (signature==null || signature!=before.Catalog.Owned[id])
                    throw new IOException("Содержимое макроса изменилось. Повторите чтение.");
                // Do not resend a delete if the receiver lost the acknowledgement.
                try { send(3,MacroIdBytes(id)); } catch (IOException) { }
                var after=MacroState(path,get);
                CheckMacroState(before,after,0,id);
                return after;
            }

            int count;
            byte[] data=BasiliskMacroEncoder.Encode(draft,index,out count);
            var storage=BasiliskMacroStorage.Read(read,CancellationToken.None);
            if (storage==null || storage.MaxId<=before.Catalog.Count || storage.Available<SpaceNeeded(data.Length))
                throw new IOException("Не удалось подтвердить свободное место в памяти мыши.");
            int seed=Word(Guid.NewGuid().ToByteArray(),0);
            id=Enumerable.Range(0,4096).Select(i=>0x5000+((seed+i)&4095)).First(x=>!before.Catalog.Ids.Contains(x));
            if (Referenced(before,id)) throw new IOException("Не удалось исключить привязку к кнопке.");
            var meta=MacroMetadata(id,Guid.NewGuid().ToByteArray(),draft.MacroLibrary[index].Name,count,data);
            byte hi=(byte)(id>>8),lo=(byte)id;
            int confirmed=0;
            bool allocated=false;
            try
            {
                send(8,new byte[]{hi,lo,0,0,(byte)(data.Length>>8),(byte)data.Length});
                allocated=true;
                for (int offset=0;offset<meta.Length;offset+=64)
                {
                    var header=new byte[]{hi,lo,0,(byte)offset,0,250};
                    var page=meta.Skip(offset).Take(64).ToArray();
                    send(12,header.Concat(page).ToArray());
                    confirmed+=page.Length;
                }
                var echo=ReadMacroMetadata(read,id);
                if (echo==null || !meta.SequenceEqual(echo)) throw new IOException("Не удалось проверить имя макроса.");
                for (int offset=0;offset<data.Length;offset+=72)
                {
                    var page=data.Skip(offset).Take(72).ToArray();
                    var header=new byte[]{hi,lo,0,0,(byte)(offset>>8),(byte)offset,(byte)page.Length};
                    send(9,header.Concat(page).ToArray());
                }
                var after=MacroState(path,get);
                CheckMacroState(before,after,id,0);
                if (!after.Catalog.Owned.ContainsKey(id) || after.Catalog.Owned[id]!=Digest(meta))
                    throw new IOException("Не удалось подтвердить все события макроса.");
                return after;
            }
            catch (IOException error)
            {
                // Only undo this allocation if its unique marker survived. Never
                // infer ownership from a name, an ID or free-space changes alone.
                try
                {
                    var current=MacroState(path,get);
                    if (current.Catalog.Ids.Contains(id))
                    {
                        CheckMacroState(before,current,id,0);
                        var echo=ReadMacroMetadata(read,id);
                        int matched=Math.Max(64,confirmed);
                        if (!allocated || Referenced(current,id) || echo==null ||
                            !meta.Take(matched).SequenceEqual(echo.Take(matched)) || MacroLength(read,id)!=data.Length)
                            throw new IOException();
                        VerifyLiveButtons(current,read);
                        try { send(3,MacroIdBytes(id)); } catch (IOException) { }
                        current=MacroState(path,get);
                    }
                    CheckMacroState(before,current,0,0);
                }
                catch (IOException)
                {
                    throw new IOException(error.Message+" Возврат не подтверждён. Проверьте макрос №"+id+".",error);
                }
                throw new IOException(error.Message+" Исходный каталог подтверждён.",error);
            }
        }
    }
}
