using System;
using System.IO;
using System.Linq;
using System.Threading;

namespace BarracudaOverlay
{
    // Keep the first slot across successive games, and remember the last selection
    // we verified. A manual selection takes precedence over automatic restoration.
    internal sealed class BasiliskGameSlot
    {
        internal readonly string Path;
        internal readonly byte Original,Active;
        internal readonly byte[] Slots;

        internal BasiliskGameSlot(string path,byte original,byte active,byte[] slots)
        {
            Path=path;
            Original=original;
            Active=active;
            Slots=(byte[])slots.Clone();
        }
    }

    internal sealed class BasiliskGameSlotEmptyException : IOException
    {
        internal BasiliskGameSlotEmptyException(byte slot) : base(
            "Слот "+slot+" пуст. Проверьте раздел «Слоты».") { }
    }

    internal sealed class BasiliskGameSlotChangedException : IOException
    {
        internal BasiliskGameSlotChangedException() : base(
            "Приёмник, набор слотов или активный слот изменился. Текущий выбор сохранён.") { }
    }

    internal static partial class BasiliskCharge
    {
        internal static BasiliskGameSlot SwitchGameSlot(BasiliskGameSlot previous,int target,Func<bool> wanted)
        {
            if (previous==null && target==0) return null;
            return WithReceiver((path,get,write)=>SwitchGameSlot(previous,target,wanted,path,get,write,
                DirectFrames.ReleaseForSwitch),WriteScope.Slot);
        }

        private static byte[] GameDpi(QuerySetting read,byte slot)
        {
            var b=read(4,0x85,7,slot);
            if (b==null || b.Length!=7 || b[0]!=slot || Word(b,5)!=0 ||
                !BasiliskProfile.ValidDpi(Word(b,1)) || !BasiliskProfile.ValidDpi(Word(b,3)))
                throw new IOException("Не удалось подтвердить DPI слота "+slot+".");
            return b.Skip(1).ToArray();
        }

        private static void VerifyGameSlot(QuerySetting get,byte[] slots,byte slot,byte[] dpi)
        {
            var current=MemoryInventory(get);
            var read=SlotReader(get,CancellationToken.None);
            if (current.Active!=slot || !current.Slots.SequenceEqual(slots) ||
                !GameDpi(read,slot).SequenceEqual(dpi) || !GameDpi(read,0).SequenceEqual(dpi))
                throw new IOException("Слот или действующий DPI не совпал после переключения.");
            CheckSlot(read,slot);
        }

        // Focus changes select a bank only. Do not copy a PC profile, edit a
        // button, or read macro contents on the foreground-window path.
        internal static BasiliskGameSlot SwitchGameSlot(BasiliskGameSlot previous,int target,Func<bool> wanted,
            string path,QuerySetting get,Action<byte,byte,byte[]> write,Func<bool> release=null)
        {
            if (target<0 || target>5 || String.IsNullOrEmpty(path))
                throw new IOException("Проверьте приёмник и номер слота.");
            if (previous==null && target==0) return null;
            if (previous!=null && !String.Equals(path,previous.Path,StringComparison.OrdinalIgnoreCase))
                throw new BasiliskGameSlotChangedException();
            var before=MemoryInventory(get);
            if (previous!=null && (previous.Active!=before.Active || !previous.Slots.SequenceEqual(before.Slots) ||
                !before.Slots.Contains(previous.Original))) throw new BasiliskGameSlotChangedException();
            byte original=previous==null ? before.Active : previous.Original;
            byte next=target==0 ? original : (byte)target;
            if (!before.Slots.Contains(next)) throw new BasiliskGameSlotEmptyException(next);
            if (before.Active==next) return previous;

            if (release!=null)
            {
                if (!wanted()) return previous;
                if (release() && !wanted()) return previous;
            }
            var read=SlotReader(get,CancellationToken.None);
            var priorDpi=GameDpi(read,before.Active);
            if (!priorDpi.SequenceEqual(GameDpi(read,0)))
                throw new IOException("Действующий DPI отличается от настроек слота. Переключение пропущено.");
            var nextDpi=GameDpi(read,next);
            var confirm=MemoryInventory(get);
            if (confirm.Active!=before.Active || !confirm.Slots.SequenceEqual(before.Slots))
                throw new BasiliskGameSlotChangedException();
            // The foreground may have changed while waiting for the HID channel.
            if (!wanted()) return previous;
            try
            {
                write(5,4,new[]{next});
                VerifyGameSlot(get,before.Slots,next,nextDpi);
            }
            catch (IOException error)
            {
                try
                {
                    var current=MemoryInventory(get);
                    if (!before.Slots.SequenceEqual(current.Slots) ||
                        (current.Active!=next && current.Active!=before.Active)) throw new IOException();
                    if (current.Active==next)
                    {
                        try { write(5,4,new[]{before.Active}); }
                        catch (IOException) { } // Read back even after a lost acknowledgement.
                    }
                    VerifyGameSlot(get,before.Slots,before.Active,priorDpi);
                }
                catch (IOException)
                {
                    throw new IOException(error.Message+" Возврат не подтверждён. Проверьте слот "+before.Active+".",error);
                }
                throw new IOException(error.Message+" Подтверждён возврат к слоту "+before.Active+".",error);
            }
            return next==original ? null : new BasiliskGameSlot(path,original,next,before.Slots);
        }
    }
}
