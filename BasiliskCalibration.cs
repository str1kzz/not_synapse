using System;
using System.IO;
using System.Linq;

namespace BarracudaOverlay
{
    // Smart Tracking on 00AB/0100. Selector 00 04 is independent of the slot ID.
    internal sealed class BasiliskCalibration
    {
        internal const int MaxLift = 26;
        internal readonly string Receiver;
        internal readonly byte Slot;
        internal readonly bool Active;
        internal readonly int Distance, Lift, Landing, StoredDistance;
        internal bool Asymmetric { get { return Distance == 0; } }

        internal BasiliskCalibration(string receiver, byte slot, int distance, int lift, int landing, int storedDistance = 2, bool active = true)
        {
            if (String.IsNullOrEmpty(receiver) || slot < 1 || slot > 5 || distance < 0 || distance > 3 ||
                lift > MaxLift || landing < 1 || landing >= lift || storedDistance < 1 || storedDistance > 3)
                throw new ArgumentException("Проверьте режим, расстояние отрыва и приземления.");
            Receiver = receiver;
            Slot = slot;
            Active = active;
            Distance = distance;
            StoredDistance = Asymmetric ? storedDistance : distance;
            Lift = lift;
            Landing = landing;
        }

        internal static bool ValidWrite(byte command, byte[] b)
        {
            if (b == null || b.Length < 3 || b[0] != 0 || b[1] != 4) return false;
            if (command == 3) return b.Length == 3 && b[2] == 1;
            if (command == 11) return b.Length == 4 &&
                ((b[2] == 1 && b[3] <= 2) || (b[2] == 4 && b[3] == 0));
            return command == 5 && b.Length == 10 && b[2] < MaxLift && b[3] < b[2] &&
                b.Skip(4).All(v => v == 0);
        }

        internal bool Matches(BasiliskCalibration other)
        {
            return other != null && Receiver == other.Receiver && Slot == other.Slot && Active == other.Active &&
                Distance == other.Distance && StoredDistance == other.StoredDistance &&
                Lift == other.Lift && Landing == other.Landing;
        }

        internal static BasiliskCalibration Read(string path, BasiliskCharge.QuerySetting get)
        {
            var slot = get(5,0x84,0);
            var active = get(11,0x83,3,0,4);
            var mode = get(11,0x8B,4,0,4);
            var pair = get(11,0x85,10,0,4);
            // GET includes the tracking level before the zero-based pair. SET omits it.
            if (slot == null || slot.Length != 1 || slot[0] < 1 || slot[0] > 5 ||
                active==null || active.Length!=3 || active[0]!=0 || active[1]!=4 || active[2]>1 ||
                !ValidWrite(11,mode) || pair == null || pair.Length != 10 ||
                pair[0] != 0 || pair[1] != 4 || pair[2] > 2 || (mode[2] == 1 && pair[2] != mode[3]) ||
                pair[3] >= MaxLift ||
                pair[4] >= pair[3] || pair.Skip(5).Any(v => v != 0))
                throw new IOException("Не удалось распознать калибровку Basilisk. Проверьте подключение и режим мыши.");
            var end = get(5,0x84,0);
            if (end == null || !slot.SequenceEqual(end)) throw new IOException("При чтении изменился активный слот.");
            return new BasiliskCalibration(path,slot[0],mode[2] == 4 ? 0 : mode[3]+1,pair[3]+1,pair[4]+1,pair[2]+1,active[2]==1);
        }

        internal void Send(BasiliskCharge.QuerySetting get, Action<byte,byte,byte[]> write,
            bool restorePair, bool rollback)
        {
            // On rollback, a missing ACK need not mean the device rejected the command.
            // Recheck the slot before each step and always verify the resulting state.
            Action<byte,byte[]> send = (cmd,bytes) => {
                byte[] current = get(5,0x84,0);
                if (current == null || current.Length != 1 || current[0] != Slot)
                    throw new IOException("Не удалось подтвердить слот калибровки.");
                try { write(11,cmd,bytes); }
                catch (IOException) { if (!rollback) throw; }
            };
            send(3,new byte[]{0,4,1});
            if (rollback && Asymmetric) send(11,new byte[]{0,4,1,(byte)(StoredDistance-1)});
            if (Asymmetric || restorePair)
            {
                send(11,new byte[]{0,4,4,0});
                send(5,new byte[]{0,4,(byte)(Lift-1),(byte)(Landing-1),0,0,0,0,0,0});
            }
            if (!Asymmetric) send(11,new byte[]{0,4,1,(byte)(Distance-1)});
        }
    }

    internal static partial class BasiliskCharge
    {
        internal static BasiliskCalibration ReadCalibration()
        {
            return WithReceiver((path,get,unused) => BasiliskCalibration.Read(path,get));
        }

        internal static BasiliskCalibration ApplyCalibration(BasiliskCalibration expected, int distance, int lift, int landing)
        {
            return WithReceiver((path,get,write) => ApplyCalibration(expected,distance,lift,landing,path,get,write));
        }

        internal static BasiliskCalibration ApplyCalibration(BasiliskCalibration expected, int distance, int lift, int landing,
            string path, QuerySetting get, Action<byte,byte,byte[]> write)
        {
            if (expected == null || expected.Receiver != path)
                throw new IOException("Приёмник изменился. Откройте калибровку заново.");
            var target = new BasiliskCalibration(path,expected.Slot,distance,lift,landing,expected.StoredDistance);
            bool levelsChanged = lift != expected.Lift || landing != expected.Landing;
            if (!target.Asymmetric && levelsChanged)
                throw new ArgumentException("Отрыв и приземление меняются только в раздельном режиме.");
            var before = BasiliskCalibration.Read(path,get);
            if (!expected.Matches(before))
                throw new IOException("Калибровка или слот изменились. Прочитайте настройки заново.");
            if (target.Matches(before)) return before;
            // After a power cycle GET 0B:83 can return 00 04 00 while the other
            // reports retain their values. Only 00 04 01 is confirmed for SET.
            if (!before.Active)
            {
                if (levelsChanged || distance!=before.Distance)
                    throw new IOException("Сначала включите сохранённую калибровку.");
                CheckSlot(get,before.Slot);
                try { write(11,3,new byte[]{0,4,1}); }
                catch (IOException) { } // Confirm the result even if the acknowledgement was lost.
                var confirmed=BasiliskCalibration.Read(path,get);
                if (!target.Matches(confirmed))
                    throw new IOException("Включение не подтверждено. Прочитайте калибровку заново.");
                return confirmed;
            }
            try
            {
                target.Send(get,write,false,false);
                var after = BasiliskCalibration.Read(path,get);
                if (!target.Matches(after)) throw new IOException("Мышь вернула другую калибровку.");
                return after;
            }
            catch (IOException error)
            {
                try
                {
                    before.Send(get,write,levelsChanged,true);
                    if (!before.Matches(BasiliskCalibration.Read(path,get)))
                        throw new IOException("Не совпадают значения калибровки.");
                }
                catch (IOException)
                {
                    throw new IOException(error.Message+" Возврат не подтверждён. Проверьте калибровку вручную.",error);
                }
                throw new IOException(error.Message+" Исходная калибровка восстановлена.",error);
            }
        }
    }
}
