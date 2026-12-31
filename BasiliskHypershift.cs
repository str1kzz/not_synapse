using System;
using System.IO;
using System.Linq;
using System.Threading;

namespace BarracudaOverlay
{
    internal static partial class BasiliskCharge
    {
        internal const int SetModifier=-2, RemoveModifier=-3;
        private static readonly byte[] ModifierBlock={12,1,1,0,0,0,0};

        private static bool IsShiftModifier(byte[] data)
        {
            return data!=null && data.Length==10 && data.Skip(3).SequenceEqual(ModifierBlock);
        }

        // Zero-based button indices. Each of these has a distinct, exact factory
        // report in both layers. Do not infer modifier support from DecodeAction.
        internal static bool SupportsHypershiftModifier(int key)
        {
            return key==2 || key==5 || key==6 || key==7 || key==8;
        }

        internal static int HypershiftNormalAction(LayerRow row)
        {
            return row==null ? -1 : DecodeAction(row.NormalReport);
        }

        // Separate from the normal profile writer. Only a modifier change may touch selector 0.
        internal static bool ValidHypershiftWrite(byte type,byte cmd,byte[] b)
        {
            if (type!=2 || cmd!=12 || b==null || b.Length!=10 || b[0]<1 || b[0]>5 || b[2]>1) return false;
            int key=Array.IndexOf(ButtonIds,b[1]);
            if (key<1 || key==4) return false;
            if (SupportsHypershiftModifier(key) &&
                (IsShiftModifier(b) || b.Skip(3).SequenceEqual(ActionBlocks[key]))) return true;
            return b[2]==1 && DecodeAction(b)>=0;
        }

        private static void DescribeHypershift(LayerRow[] rows)
        {
            // Even a partial or unrecognised 0C block prevents adding another modifier.
            int modifiers=rows.Count(r=>r.NormalReport[3]==12 || r.ShiftedReport[3]==12);
            foreach (var row in rows)
            {
                bool side=row.Key==7 || row.Key==8;
                row.IsModifier=IsShiftModifier(row.NormalReport) && IsShiftModifier(row.ShiftedReport);
                row.ShiftAction=DecodeAction(row.ShiftedReport);
                row.CanToggleModifier=SupportsHypershiftModifier(row.Key) && (row.IsModifier ? modifiers==1 :
                    modifiers==0 && row.NormalReport.Skip(3).SequenceEqual(ActionBlocks[row.Key]) &&
                    row.ShiftedReport.Skip(3).SequenceEqual(ActionBlocks[row.Key]));
                row.Reason=row.Key==4 ? "Правый наклон защищён от записи." :
                    row.IsModifier && !row.CanToggleModifier ? "Модификатор защищён. Проверьте кнопки обоих слоёв." :
                    row.IsModifier ? "Кнопка включает Hypershift в обоих слоях." :
                    side && (MacroLinkId(row.NormalReport)>0 || MacroLinkId(row.ShiftedReport)>0) ?
                    "Для настройки макроса откройте «Слоты → Привязки макросов → Назначить…»." :
                    row.ShiftAction<0 || DecodeAction(row.NormalReport)<0 ?
                    "Назначение защищено. Запись заблокирована." : "";
                row.CanEdit=row.Reason.Length==0;
            }
        }

        internal static LayerRow[] ReadHypershift()
        {
            return WithReceiver((path,get,unused)=>ReadHypershift(path,get));
        }

        internal static LayerRow[] ReadHypershift(string path,QuerySetting get)
        {
            var rows=CompareLayers(ReadInventory(get).Active,get,CancellationToken.None);
            foreach (var row in rows) row.Receiver=path;
            return rows;
        }

        private static bool SameLayers(LayerRow[] before,LayerRow[] after,int key,byte[] normal,byte[] shifted)
        {
            if (before==null || after.Length!=before.Length) return false;
            for (int i=0;i<after.Length;i++)
            {
                var a=before[i];
                var b=after[i];
                if (a==null || a.Key!=b.Key || a.Slot!=b.Slot || a.Receiver!=b.Receiver ||
                    !SameLayerHeader(a.NormalReport,b.NormalReport) || !SameLayerHeader(a.ShiftedReport,b.ShiftedReport) ||
                    !b.NormalReport.Skip(3).SequenceEqual(b.Key==key ? normal : a.NormalReport.Skip(3)) ||
                    !b.ShiftedReport.Skip(3).SequenceEqual(b.Key==key ? shifted : a.ShiftedReport.Skip(3))) return false;
            }
            return true;
        }

        // ReadLayerPair retains the last bank (live bank 0). Compare the headers
        // to the fresh read, never infer a destination slot from that bank byte.
        private static bool SameLayerHeader(byte[] expected,byte[] current)
        {
            return expected!=null && expected.Length==10 && expected[0]==current[0] &&
                expected[1]==current[1] && expected[2]<=1;
        }

        private static void RequireHypershiftPair(LayerRow row,QuerySetting get,byte[] normal,byte[] shifted)
        {
            CheckSlot(get,row.Slot);
            var pair=ReadLayerPair(row.Slot,row.Key,get,CancellationToken.None);
            if (!pair.NormalReport.Skip(3).SequenceEqual(normal) ||
                !pair.ShiftedReport.Skip(3).SequenceEqual(shifted))
                throw new IOException("Назначения кнопки №"+(row.Key+1)+" изменились. Прочитайте оба слоя заново.");
        }

        internal static LayerRow[] ApplyHypershift(LayerRow[] expected,int key,int action)
        {
            return WithReceiver((path,get,write)=>ApplyHypershift(expected,key,action,path,get,write),WriteScope.Hypershift);
        }

        internal static LayerRow[] ApplyHypershift(LayerRow[] expected,int key,int action,
            string path,QuerySetting get,Action<byte,byte,byte[]> write)
        {
            if (key<=0 || key>=ButtonIds.Length || key==4 || String.IsNullOrEmpty(path))
                throw new IOException("Эта кнопка защищена от записи.");
            var before=ReadHypershift(path,get);
            if (!SameLayers(expected,before,0,null,null))
                throw new IOException("Приёмник, слот или назначения изменились. Прочитайте оба слоя заново.");
            var row=before[key-1];
            var oldNormal=row.NormalReport.Skip(3).ToArray();
            var oldShifted=row.ShiftedReport.Skip(3).ToArray();
            var normal=oldNormal;
            byte[] shifted;
            bool toggle=action==SetModifier || action==RemoveModifier;
            if (toggle)
            {
                if (!row.CanToggleModifier || row.IsModifier!=(action==RemoveModifier))
                    throw new IOException("Для модификатора нужна поддерживаемая кнопка со штатными действиями в обоих слоях.");
                normal=shifted=action==SetModifier ? ModifierBlock : ActionBlocks[key];
            }
            else
            {
                if (!row.CanEdit || !BasiliskActions.Valid(action))
                    throw new IOException("Выбранное назначение недоступно для записи.");
                if (row.ShiftAction==action) return before;
                // Preserve the exact short factory form if copying the normal layer.
                shifted=action==HypershiftNormalAction(row) ? oldNormal : EncodeAction(action);
            }

            // GET returns a shared last-write marker. SET needs the requested layer.
            bool attemptedNormal=false,attemptedShift=false;
            Action<byte,byte[]> send=(selector,block)=>{
                byte[] data=new byte[]{row.Slot,ButtonIds[key],selector}.Concat(block).ToArray();
                if (!ValidHypershiftWrite(2,12,data)) throw new IOException("Недопустимое назначение Hypershift.");
                CheckSlot(get,row.Slot);
                if (selector==0) attemptedNormal=true;
                else attemptedShift=true;
                write(2,12,data);
            };
            // A missing ACK may mean either an ignored or an accepted SET. Never
            // restore over a third assignment, or retry a SET that had no effect.
            Action<byte,byte[],byte[]> restore=(selector,original,sent)=>{
                try
                {
                    CheckSlot(get,row.Slot);
                    var state=ReadLayerPair(row.Slot,key,get,CancellationToken.None);
                    var current=selector==0 ? state.NormalReport : state.ShiftedReport;
                    if (current.Skip(3).SequenceEqual(sent)) send(selector,original);
                }
                catch (IOException) { } // Final read verifies both layers independently.
            };
            // The target may have changed while the remaining buttons were being read.
            RequireHypershiftPair(row,get,oldNormal,oldShifted);
            try
            {
                if (toggle)
                {
                    send(0,normal);
                    // Confirm the first SET and check that the other layer is still
                    // the one the user approved before replacing its assignment.
                    RequireHypershiftPair(row,get,normal,oldShifted);
                }
                send(1,shifted);
                var after=ReadHypershift(path,get);
                if (!SameLayers(before,after,key,normal,shifted))
                    throw new IOException("После записи назначения не совпали с ожидаемыми.");
                return after;
            }
            catch (IOException error)
            {
                if (!attemptedNormal && !attemptedShift) throw;
                if (attemptedShift) restore(1,oldShifted,shifted);
                if (attemptedNormal) restore(0,oldNormal,normal);
                try
                {
                    if (!SameLayers(before,ReadHypershift(path,get),0,null,null))
                        throw new IOException("Назначения различаются.");
                }
                catch (IOException)
                {
                    throw new IOException(error.Message+" Возврат не подтверждён. Проверьте оба слоя кнопки №"+(key+1)+".",error);
                }
                throw new IOException(error.Message+" Исходные назначения восстановлены.",error);
            }
        }
    }
}
