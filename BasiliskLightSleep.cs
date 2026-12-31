using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace BarracudaOverlay
{
    // Keep exact firmware levels. Converting to the profile's percentages would lose precision.
    internal sealed class BasiliskLightBackup
    {
        internal readonly string Receiver;
        internal readonly byte Slot;
        private readonly byte[] levels;

        internal BasiliskLightBackup(string receiver,byte slot,byte[] levels)
        {
            if (String.IsNullOrWhiteSpace(receiver) || slot<1 || slot>5 || levels==null || levels.Length!=3)
                throw new ArgumentException("Неверные данные для восстановления подсветки.");
            Receiver=receiver;
            Slot=slot;
            this.levels=(byte[])levels.Clone();
        }

        internal byte Level(int index) { return levels[index]; }
    }

    internal static partial class BasiliskCharge
    {
        internal static BasiliskLightBackup DimForIdle()
        {
            return WithReceiver<BasiliskLightBackup>(DimForIdle);
        }

        internal static bool RestoreAfterIdle(BasiliskLightBackup backup)
        {
            if (backup==null) return false;
            return WithReceiver((path,get,write)=>RestoreAfterIdle(backup,path,get,write));
        }

        private static byte IdleSlot(QuerySetting get)
        {
            byte slot=ReadInventory(get).Active;
            if (slot==0) throw new IOException("Не удалось определить активный слот мыши.");
            return slot;
        }

        internal static BasiliskLightBackup DimForIdle(string path,QuerySetting get,Action<byte,byte,byte[]> write)
        {
            byte slot=IdleSlot(get);
            var before=ReadLights(get,slot,slot,false);
            var live=ReadLights(get,0,slot,false);
            if (before.Where((row,i)=>!row.SequenceEqual(live[i])).Any())
                throw new IOException("Яркость подсветки отличается от профиля. Автоотключение пропущено.");
            CheckSlot(get,slot);
            if (before.All(row=>row[2]==0)) return null;
            var backup=new BasiliskLightBackup(path,slot,before.Select(row=>row[2]).ToArray());
            WriteIdleLights(slot,before,null,get,write);
            return backup;
        }

        internal static bool RestoreAfterIdle(BasiliskLightBackup backup,string path,QuerySetting get,
            Action<byte,byte,byte[]> write)
        {
            if (backup==null || !String.Equals(path,backup.Receiver,StringComparison.OrdinalIgnoreCase)) return false;
            byte slot=IdleSlot(get);
            if (slot!=backup.Slot) return false;
            var before=ReadLights(get,slot,slot,false);
            var live=ReadLights(get,0,slot,false);
            // Either bank can reflect a user change or a new lighting controller.
            if (before.Any(row=>row[2]!=0) || live.Any(row=>row[2]!=0)) return false;
            CheckSlot(get,slot);
            WriteIdleLights(slot,before,backup,get,write);
            return true;
        }

        // Only write 0F:04 for the selected slot. Bank zero is a read-only witness.
        private static void WriteIdleLights(byte slot,List<byte[]> before,BasiliskLightBackup restore,
            QuerySetting get,Action<byte,byte,byte[]> write)
        {
            var target=LightingZones.Select((zone,i)=>new byte[] {slot,zone,
                restore==null ? (byte)0 : restore.Level(i)}).ToList();
            var undo=new Stack<byte[]>();
            try
            {
                for (int i=0;i<target.Count;i++)
                {
                    if (target[i][2]==before[i][2]) continue;
                    if (undo.Count>0) CheckSlot(get,slot);
                    // A missing acknowledgement can follow an applied command.
                    undo.Push(before[i]);
                    write(15,4,target[i]);
                }
                VerifyLights(get,slot,target,false);
            }
            catch (IOException error)
            {
                foreach (var old in undo)
                {
                    try
                    {
                        CheckSlot(get,slot);
                        write(15,4,old);
                    }
                    catch (IOException) { /* Verify both banks even if an acknowledgement was lost. */ }
                }
                try { VerifyLights(get,slot,before,false); }
                catch (IOException)
                {
                    throw new IOException(error.Message+" Восстановление подсветки слота "+slot+" не подтверждено.",error);
                }
                throw new IOException(error.Message+" Исходная яркость восстановлена.",error);
            }
        }
    }
}
