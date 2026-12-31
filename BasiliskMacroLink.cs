using System;
using System.IO;
using System.Linq;
using System.Threading;

namespace BarracudaOverlay
{
    internal static partial class BasiliskCharge
    {
        private static byte[][] MacroAssignments(BasiliskMemory memory)
        {
            if (memory==null || memory.Active<1 || memory.Active>5 || !memory.Slots.Contains(memory.Active))
                return new byte[0][];
            var image=memory.Images[memory.Active-1];
            if (image==null) return new byte[0][];
            return image.Fields.Where(f=>f.Type==2 && f.Command==12).Select(f=>f.Payload).ToArray();
        }

        private static bool MissingSideLink(BasiliskMemory memory,byte[] report)
        {
            int id=MacroLinkId(report);
            return id>0 && memory.Catalog!=null && memory.Catalog.Complete &&
                (report[1]==ButtonIds[7] || report[1]==ButtonIds[8]) && !memory.Catalog.Ids.Contains(id);
        }

        internal static bool HasMissingSideLink(BasiliskMemory memory)
        {
            return MacroAssignments(memory).Any(b=>MissingSideLink(memory,b));
        }

        internal static int[] MacroIds(BasiliskMemory memory)
        {
            if (memory!=null && memory.Catalog!=null && !memory.Catalog.Complete) return new int[0];
            return MacroAssignments(memory).Select(MacroLinkId).Where(id=>id>0)
                .Where(id=>memory.Catalog==null || !memory.Catalog.Complete || memory.Catalog.Ids.Contains(id))
                .Concat(OwnMacroIds(memory)).Distinct().OrderBy(id=>id).ToArray();
        }

        internal static bool ValidMacroLinkWrite(byte type,byte cmd,byte[] b)
        {
            if (type!=2 || cmd!=12 || b==null || b.Length!=10 || b[0]<1 || b[0]>5 || b[2]>1)
                return false;
            int key=Array.IndexOf(ButtonIds,b[1]);
            return (key==7 || key==8) && (MacroLinkId(b)>0 || b.Skip(3).SequenceEqual(ActionBlocks[key]));
        }

        private static byte[] PlanMacroLink(BasiliskMemory state,int key,byte layer,int id,int playback,out byte[] previous)
        {
            if (id<0 || id>65535 || (id==0 && playback!=1) ||
                (playback!=MacroHeld && playback!=MacroToggle && (playback<1 || playback>MacroRepeatLimit)))
                throw new IOException("Проверьте номер макроса и режим повторения.");
            var buttons=MacroAssignments(state);
            if ((key!=7 && key!=8) || layer>1 || buttons.Length!=2*(ButtonIds.Length-1))
                throw new IOException("Выберите боковую кнопку и слой активного слота.");
            var pair=buttons.Where(b=>b[1]==ButtonIds[key]).ToArray();
            if (pair.Length!=2 || pair.Count(b=>b[2]==0)!=1 || pair.Count(b=>b[2]==1)!=1)
                throw new IOException("Не удалось подтвердить оба слоя кнопки.");
            if (pair.Any(IsShiftModifier)) throw new IOException("Кнопка используется для Hypershift.");
            var current=pair.Single(b=>b[2]==layer);
            previous=(byte[])current.Clone();
            previous[0]=state.Active;
            var target=(byte[])previous.Clone();
            int selected=id==0 ? MacroLinkId(current) : id;
            if (state.Catalog!=null && !state.Catalog.Complete)
                throw new IOException("Список макросов неполный. Прочитайте привязки заново.");
            bool orphan=id==0 && MissingSideLink(state,current);
            if (!orphan && selected!=0 && state.Catalog!=null && !state.Catalog.Ids.Contains(selected))
                throw new IOException("Макрос №"+selected+" отсутствует в памяти. Проверьте привязки в Synapse.");
            if (id==0)
            {
                int old=MacroLinkId(current);
                if (old==0) throw new IOException("На этой кнопке нет поддерживаемого макроса.");
                if (!orphan && buttons.Count(b=>MacroLinkId(b)==old)<2 && !OwnMacroIds(state).Contains(old))
                    throw new IOException("Нельзя снять последнюю привязку макроса в активном слоте.");
                ActionBlocks[key].CopyTo(target,3);
            }
            else
            {
                bool own=OwnMacroIds(state).Contains(id);
                if (!current.Skip(3).SequenceEqual(ActionBlocks[key]) && !(own && MacroLinkId(current)==id))
                    throw new IOException("Для назначения макроса выберите кнопку со штатным действием.");
                if (!own && !buttons.Any(b=>MacroLinkId(b)==id))
                    throw new IOException("Макрос не найден в активном слоте.");
                if (MacroLinkId(current)==id && MacroPlayback(current)==playback)
                    throw new IOException("Этот макрос уже назначен в выбранном режиме.");
                byte function=(byte)(playback==MacroHeld ? 4 : playback==MacroToggle ? 5 : 3);
                new byte[]{function,(byte)(function==3 ? 3 : 2),(byte)(id>>8),(byte)id,
                    (byte)Math.Max(0,playback),0,0}.CopyTo(target,3);
            }
            if (!ValidMacroLinkWrite(2,12,target) || !ValidMacroLinkWrite(2,12,previous))
                throw new IOException("Неподдерживаемое назначение.");
            return target;
        }

        internal static string PreviewMacroLink(BasiliskMemory memory,int key,byte layer,int id)
        {
            return PreviewMacroLink(memory,key,layer,id,1);
        }

        internal static string PreviewMacroLink(BasiliskMemory memory,int key,byte layer,int id,int playback)
        {
            byte[] previous;
            var target=PlanMacroLink(memory,key,layer,id,playback,out previous);
            Func<byte[],string> label=b=>MacroLinkId(b)>0 ? memory.MacroLabel(MacroLinkId(b))+" ("+MacroPlaybackLabel(b)+")" :
                BasiliskActions.Name(key);
            return "Слот "+memory.Active+" · №"+(key+1)+" "+BasiliskProfile.Buttons[key]+" · "+
                (layer==0 ? "Обычный" : "Hypershift")+"\r\nСейчас · "+label(previous)+"\r\nПосле записи · "+label(target)+
                (MissingSideLink(memory,previous) ? "\r\nМакрос отсутствует в памяти. Ссылка будет снята без замены номера." : "");
        }

        internal static BasiliskMemory ApplyMacroLink(BasiliskMemory memory,int key,byte layer,int id,int playback)
        {
            return WithReceiver((path,get,write)=>ApplyMacroLink(memory,key,layer,id,playback,path,get,write),WriteScope.MacroLink);
        }

        private static void VerifyLiveButtons(BasiliskMemory state,QuerySetting get)
        {
            CheckSlot(get,state.Active);
            foreach (var b in MacroAssignments(state))
            {
                var reply=get(2,0x8c,10,0,b[1],b[2]);
                if (reply==null || reply.Length!=10 || reply[0]!=0 || reply[1]!=b[1] || reply[2]>1 ||
                    !reply.Skip(3).SequenceEqual(b.Skip(3)))
                    throw new IOException("Действующие назначения отличаются от активного слота.");
            }
            CheckSlot(get,state.Active);
        }

        // Compare both layers by selector, ignoring the shared last-written marker.
        private static void VerifyLink(BasiliskMemory before,BasiliskMemory after,byte[] target,QuerySetting get)
        {
            VerifyOtherSlots(before,after,before.Active,true);
            var original=before.Images[before.Active-1];
            var current=after.Images[before.Active-1];
            if (original.MetadataHash!=current.MetadataHash || original.Fields.Count!=current.Fields.Count)
                throw new IOException("Изменился профиль в мыши.");
            for (int i=0;i<original.Fields.Count;i++)
            {
                var a=original.Fields[i];
                var b=current.Fields[i];
                bool selected=a.Type==2 && a.Command==12 && a.Payload[1]==target[1] && a.Payload[2]==target[2];
                if (a.Type!=b.Type || a.Command!=b.Command ||
                    !(selected ? target : a.Payload).Skip(1).SequenceEqual(b.Payload.Skip(1)))
                    throw new IOException("После записи не совпали настройки слота.");
            }
            VerifyLiveButtons(after,get);
        }

        internal static BasiliskMemory ApplyMacroLink(BasiliskMemory expected,int key,byte layer,int id,
            string path,QuerySetting get,Action<byte,byte,byte[]> write)
        {
            return ApplyMacroLink(expected,key,layer,id,1,path,get,write);
        }

        internal static BasiliskMemory ApplyMacroLink(BasiliskMemory expected,int key,byte layer,int id,int playback,
            string path,QuerySetting get,Action<byte,byte,byte[]> write)
        {
            if (expected==null || String.IsNullOrEmpty(path) || path!=expected.Path)
                throw new IOException("Проверьте приёмник и активный слот.");
            var before=ReadMemory(path,get,CancellationToken.None);
            if (expected.Active!=before.Active || !expected.SameProfiles(before))
                throw new IOException("Состояние памяти изменилось. Повторите чтение.");
            before.Catalog=expected.Catalog;
            byte[] previous;
            var target=PlanMacroLink(before,key,layer,id,playback,out previous);
            // When the preview included a directory entry, verify its identity again.
            if (before.Catalog!=null)
            {
                int selected=id==0 ? MacroLinkId(previous) : id;
                bool own=expected.Catalog.Owned.ContainsKey(selected);
                var catalog=BasiliskMacroCatalog.Read(SlotReader(get,CancellationToken.None),
                    new[]{selected},CancellationToken.None,own);
                string oldName,newName;
                bool orphan=id==0 && MissingSideLink(expected,previous);
                if (!catalog.Complete || (!orphan && (!expected.Catalog.Ids.Contains(selected) || !catalog.Ids.Contains(selected))) ||
                    !expected.Catalog.Ids.SequenceEqual(catalog.Ids) ||
                    (own && (!catalog.Owned.ContainsKey(selected) ||
                        catalog.Owned[selected]!=expected.Catalog.Owned[selected])) ||
                    (expected.Catalog.Names.TryGetValue(selected,out oldName) &&
                     (!catalog.Names.TryGetValue(selected,out newName) || oldName!=newName)))
                    throw new IOException("Список макросов или имя изменились. Прочитайте привязки заново.");
            }
            VerifyLiveButtons(before,get);
            try
            {
                write(2,12,target);
                var after=ReadMemory(path,get,CancellationToken.None);
                VerifyLink(before,after,target,get);
                after.Catalog=before.Catalog;
                return after;
            }
            catch (IOException error)
            {
                try
                {
                    var current=ReadMemory(path,get,CancellationToken.None);
                    if (current.Active!=before.Active) throw new IOException("Слот изменился.");
                    var button=MacroAssignments(current).Single(b=>b[1]==target[1] && b[2]==layer);
                    if (button.Skip(3).SequenceEqual(target.Skip(3)))
                    {
                        VerifyLink(before,current,target,get);
                        try { write(2,12,previous); }
                        catch (IOException) { } // Read back even after a missing acknowledgement.
                        current=ReadMemory(path,get,CancellationToken.None);
                    }
                    VerifyLink(before,current,previous,get);
                }
                catch (IOException)
                {
                    throw new IOException(error.Message+" Возврат не подтверждён. Проверьте кнопку №"+(key+1)+".",error);
                }
                throw new IOException(error.Message+" Исходное назначение подтверждено.",error);
            }
        }
    }
}
