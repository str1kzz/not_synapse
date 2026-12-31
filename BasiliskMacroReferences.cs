using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;

namespace BarracudaOverlay
{
    internal static partial class BasiliskCharge
    {
        internal static string ReadMacroReferences(BasiliskMemory expected,CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            return WithReceiver((path,get,unused)=>{
                if (expected!=null && path!=expected.Path) throw new IOException("Сменился приёмник мыши.");
                var result=ReadMacroReferences(SlotReader(get,token),token,expected,true);
                var storage=BasiliskMacroStorage.Read(get,token);
                return storage==null ? result : result+"\r\n\r\n"+storage.Summary+"\r\n"+storage.AfterReuse;
            });
        }

        // Positive values are exact counts. Negative values are UI choices,
        // never sent as counts to the receiver.
        internal const int MacroHeld=-1,MacroToggle=-2,MacroRepeatLimit=100;

        private static bool MacroFunction(byte code)
        {
            // Sequence (0F) can also reference a macro. Preserve it as unknown.
            return code==3 || code==4 || code==5 || code==15;
        }

        private static int MacroPlayback(byte[] report)
        {
            if (report==null || report.Length!=10 || report[8]!=0 || report[9]!=0 || Word(report,5)==0) return 0;
            if (report[3]==3 && report[4]==3 && report[7]<=MacroRepeatLimit) return report[7];
            if (report[4]!=2 || report[7]!=0) return 0;
            return report[3]==4 ? MacroHeld : report[3]==5 ? MacroToggle : 0;
        }

        private static int MacroLinkId(byte[] report)
        {
            return MacroPlayback(report)==0 ? 0 : Word(report,5);
        }

        private static string MacroPlaybackLabel(byte[] report)
        {
            int mode=MacroPlayback(report);
            switch (mode)
            {
                case MacroHeld: return "пока кнопка нажата";
                case MacroToggle: return "до следующего нажатия";
                case 1: return "один запуск";
                case 0: return "неизвестный режим";
                default: return "запусков · "+mode;
            }
        }

        // Two passes detect changes between slots. The optional catalog reads
        // event data only for tagged uploads.
        internal static string ReadMacroReferences(QuerySetting get,CancellationToken token,BasiliskMemory expected=null,
            bool includeNames=false)
        {
            QuerySetting read=(type,cmd,size,args)=>{
                token.ThrowIfCancellationRequested();
                var reply=get(type,cmd,size,args);
                token.ThrowIfCancellationRequested();
                if (type==5 && (reply==null || (cmd==0x81 ? reply.Length<2 || reply.Length>6 : reply.Length!=1)))
                    throw new IOException("Не удалось прочитать список слотов Basilisk.");
                return reply;
            };
            var inventory=ReadInventory(read);
            if (inventory.Active==0) throw new IOException("Не удалось определить активный слот.");
            var reports=new byte[6,ButtonIds.Length,2][];
            for (int pass=0;pass<2;pass++)
            {
                foreach (byte slot in inventory.Slots)
                {
                    byte[] banks=slot==inventory.Active ? new byte[]{slot,0} : new byte[]{slot};
                    for (int key=1;key<ButtonIds.Length;key++)
                    foreach (byte bank in banks)
                    for (int index=0;index<2;index++)
                    {
                        byte layer=(byte)(index ^ pass);
                        byte[] reply=read(2,0x8c,10,bank,ButtonIds[key],layer);
                        if (reply==null || reply.Length!=10 || reply[0]!=bank || reply[1]!=ButtonIds[key] || reply[2]>1)
                            throw new IOException("Неполный ответ для кнопки №"+(key+1)+" в слоте "+slot+".");
                        // The marker is shared by both layers. The request selects the layer.
                        var normal=reports[slot,key,0];
                        var previous=reports[slot,key,layer];
                        if ((normal!=null && normal[2]!=reply[2]) ||
                            (previous!=null && !previous.Skip(1).SequenceEqual(reply.Skip(1))))
                            throw new IOException("Назначения в слоте "+slot+" не совпали при проверке. Прочитайте заново.");
                        if (previous==null) reports[slot,key,layer]=(byte[])reply.Clone();
                    }
                }
                var current=ReadInventory(read);
                if (current.Active!=inventory.Active || !inventory.Slots.SequenceEqual(current.Slots))
                    throw new IOException("Список слотов или активный слот изменился. Прочитайте заново.");
            }
            if (expected!=null)
            {
                if (expected.Active!=inventory.Active || !expected.Slots.SequenceEqual(inventory.Slots))
                    throw new IOException("Изменился активный слот или список профилей. Прочитайте память заново.");
                foreach (var b in MacroAssignments(expected))
                {
                    int key=Array.IndexOf(ButtonIds,b[1]);
                    if (!b.Skip(3).SequenceEqual(reports[inventory.Active,key,b[2]].Skip(3)))
                        throw new IOException("Назначения активного слота изменились. Прочитайте память заново.");
                }
            }
            BasiliskMacroCatalog catalog=null;
            if (includeNames)
            {
                var ids=reports.Cast<byte[]>().Select(MacroLinkId).Where(id=>id>0).Distinct().ToArray();
                catalog=BasiliskMacroCatalog.Read(get,ids,token,expected!=null);
                var end=ReadInventory(read);
                if (end.Active!=inventory.Active || !inventory.Slots.SequenceEqual(end.Slots))
                    throw new IOException("Слоты изменились при чтении имён. Обновите список.");
                if (expected!=null) expected.Catalog=catalog;
            }
            return FormatMacroReferences(inventory,reports,catalog);
        }

        private static string FormatMacroReferences(BasiliskSnapshot inventory,byte[,,][] reports,BasiliskMacroCatalog catalog)
        {
            var known=new SortedDictionary<int,List<string>>();
            var unknown=new List<string>();
            foreach (byte slot in inventory.Slots)
            for (int key=1;key<ButtonIds.Length;key++)
            for (int layer=0;layer<2;layer++)
            {
                var report=reports[slot,key,layer];
                if (!MacroFunction(report[3])) continue;
                string location="Слот "+slot+" · "+(layer==0 ? "Обычный" : "Hypershift")+" · №"+(key+1)+
                    " "+BasiliskProfile.Buttons[key];
                int id=MacroLinkId(report);
                if (id==0)
                {
                    unknown.Add(location+" · "+report[3].ToString("X2"));
                    continue;
                }
                if (!known.ContainsKey(id)) known.Add(id,new List<string>());
                known[id].Add(location+" · "+MacroPlaybackLabel(report));
            }
            var lines=new List<string>{
                "Проверено слотов · "+inventory.Slots.Length+"     Активный слот · "+inventory.Active,
                "Уникальных макросов · "+known.Count+"     Назначений · "+known.Values.Sum(items=>items.Count)
            };
            if (catalog!=null)
            {
                lines.Add(catalog.Count<0 ? "Не удалось подтвердить число макросов в памяти." :
                    "Всего в памяти мыши · "+catalog.Count);
                if (catalog.Complete)
                {
                    var missing=known.Keys.Except(catalog.Ids).ToArray();
                    if (missing.Length>0) lines.Add("В назначениях есть номера, которых нет в памяти · "+
                        String.Join(", ",missing.Select(id=>"№"+id))+
                        ". Проверьте привязки в Synapse и прочитайте слоты заново.");
                    var other=catalog.Ids.Except(known.Keys).ToArray();
                    if (other.Length>0) lines.Add("Без распознанной привязки · "+
                        String.Join(", ",other.Select(id=>"№"+id+(catalog.Owned.ContainsKey(id) ? " · "+catalog.Names[id] : ""))));
                }
            }
            if (known.Count==0 && unknown.Count==0) lines.Add("Назначений аппаратных макросов не найдено.");
            foreach (var macro in known)
            {
                lines.Add("");
                string name;
                string title=catalog!=null && catalog.Names.TryGetValue(macro.Key,out name) ? " · "+name : "";
                lines.Add("Макрос №"+macro.Key+title);
                lines.AddRange(macro.Value);
            }
            if (unknown.Count!=0)
            {
                lines.Add("");
                lines.Add("Неизвестный формат макроса · "+unknown.Count+" · вне подсчёта");
                lines.AddRange(unknown);
            }
            lines.Add("");
            lines.Add("Проверены 12 кнопок и направлений в обоих слоях.");
            lines.Add(catalog==null ? "Имена и содержимое макросов не читаются." :
                "Содержимое проверяется только у макросов, загруженных этой программой.");
            return String.Join("\r\n",lines);
        }
    }
}
