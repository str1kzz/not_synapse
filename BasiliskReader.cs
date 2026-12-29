using System;
using System.IO;
using System.Linq;
using System.Threading;
using Microsoft.Win32.SafeHandles;

namespace BarracudaOverlay
{
    // Null or -1 means "not recognised". Never substitute a local default for a missing field.
    internal sealed class BasiliskSnapshot
    {
        internal byte[] Slots;
        internal byte Slot, Active;
        internal string Link;
        internal int[] X, Y;
        internal int Stage;
        internal int[] Actions = Enumerable.Repeat(-1, BasiliskProfile.Buttons.Length).ToArray();
        internal int[] Colors = { -1, -1, -1 };
        internal int[] Brightness = { -1, -1, -1 };
        internal bool? FreeSpin, Acceleration, Smart;
        internal int Rate, Minutes, Threshold;
        internal bool ThresholdSkipped;
        internal int SpectrumZones;

        internal string[] Summary()
        {
            int keys = Actions.Skip(1).Count(v => v >= 0);
            int lights = Colors.Count(v => v >= 0), levels = Brightness.Count(v => v >= 0);
            return new[] {
                X == null ? null : "DPI  ·  " + String.Join(" / ", X.Select((x, i) => x == Y[i] ?
                    x.ToString() : x + "×" + Y[i])),
                keys == 0 ? null : "Кнопки  ·  " + keys + " из 10 назначений",
                FreeSpin == null && Smart == null && Acceleration == null ? null :
                    "Колесо  ·  " + (FreeSpin == null ? "режим неизвестен" : FreeSpin.Value ? "свободное" : "с отсечками")
                    + (Smart == true ? "  ·  Smart-Reel" : "") + (Acceleration == true ? "  ·  ускорение" : ""),
                lights + levels == 0 ? null : "Подсветка  ·  " + (SpectrumZones == 3 ? "спектр, только яркость " :
                    "цвет " + lights + "/3, яркость ") + levels + "/3",
                Rate == 0 ? null : "Частота опроса  ·  " + Rate + " Гц",
                Minutes == 0 && Threshold == 0 ? null : "Питание" + (Minutes > 0 ? "  ·  сон " + Minutes + " мин" : "")
                    + (Threshold > 0 ? "  ·  порог " + Threshold + "%" : ThresholdSkipped ? "  ·  порог пропущен" : "")
            };
        }

        internal void Merge(BasiliskProfiles data, bool[] selected)
        {
            BasiliskProfile p = data.Current;
            if (selected[0] && X != null)
            {
                p.X = (int[])X.Clone();
                p.Y = (int[])Y.Clone();
                p.Split = !X.SequenceEqual(Y);
                p.Stage = Stage;
            }
            if (selected[1])
                for (int i = 1; i < Actions.Length; i++)
                    if (Actions[i] >= 0) p.Bindings[i] = Actions[i];
            if (selected[2])
            {
                p.FreeSpin = FreeSpin ?? p.FreeSpin;
                p.Smart = Smart ?? p.Smart;
                p.Acceleration = Acceleration ?? p.Acceleration;
            }
            if (selected[3])
                for (int i = 0; i < 3; i++)
                {
                    if (Colors[i] >= 0) p.Colors[i] = Colors[i];
                    if (Brightness[i] >= 0) p.Brightness[i] = Brightness[i];
                }
            if (selected[4] && Rate != 0) data.Rate = Rate;
            if (selected[5])
            {
                if (Minutes != 0) data.Minutes = Minutes;
                if (Threshold != 0) data.Threshold = Threshold;
            }
        }
    }

    internal static partial class BasiliskCharge
    {
        internal static BasiliskSnapshot ReadProfile(byte slot, CancellationToken token)
        {
            lock (Channel)
            {
                CheckAccess(token);
                foreach (string path in CandidatePaths(Battery.PresentHidPaths()))
                using (SafeFileHandle handle = Battery.OpenHid(path))
                {
                    Battery.HidAttributes attributes;
                    if (handle.IsInvalid || !Battery.ReadAttributes(handle, out attributes) ||
                        !Matches(attributes, Battery.ReadCaps(handle))) continue;
                    var result = ReadSnapshot(slot, (type, command, size, args) =>
                        ReadSetting(handle, token, type, command, size, args));
                    result.Link = attributes.ProductId == Wired ? "USB" : "2,4 ГГц";
                    return result;
                }
                throw new IOException("Подключите Basilisk V3 Pro по USB или через комплектный приёмник.");
            }
        }

        private static void CheckAccess(CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            if (Battery.SynapseRunning()) throw new IOException("Закройте Synapse для доступа к мыши.");
        }

        // The import path accepts GETs only. Lighting writes have a separate entry point.
        private static byte[] ReadSetting(SafeFileHandle device, CancellationToken token, byte type,
            byte command, int size, byte[] args)
        {
            if (command < 0x80 || size > 80 || args.Length > size) throw new ArgumentException();
            return ExchangeSetting(device, token, type, command, size, args);
        }

        private static byte[] ExchangeSetting(SafeFileHandle device, CancellationToken token, byte type,
            byte command, int size, byte[] args)
        {
            if (command < 0x80 && (type != 15 || size != args.Length || !ValidLightingWrite(command, args)))
                throw new ArgumentException("Недопустимая команда подсветки.");
            byte[] request = new byte[FeatureLength], response = new byte[FeatureLength];
            request[2] = Transaction;
            request[6] = (byte)size;
            request[7] = type;
            request[8] = command;
            args.CopyTo(request, 9);
            request[89] = Checksum(request);
            CheckAccess(token);
            if (!HidD_SetFeature(device, request, request.Length)) throw new IOException("Ошибка запроса HID.");
            token.WaitHandle.WaitOne(50);
            CheckAccess(token);
            if (!HidD_GetFeature(device, response, response.Length)) throw new IOException("Нет ответа от мыши.");
            return DecodeSetting(response, type, command, size);
        }

        internal static byte[] DecodeSetting(byte[] reply, byte type, byte command, int size)
        {
            if (reply.Length != FeatureLength || reply[0] != 0 || reply[1] != 2 || reply[2] != Transaction ||
                reply[3] != 0 || reply[4] != 0 || reply[5] != 0 || reply[7] != type || reply[8] != command ||
                reply[89] != Checksum(reply)) return null;
            // Inventory and selector may echo zero data_size while returning arguments.
            int length = size == 0 && type == 5 ? (command == 0x81 ? 6 : 1) : size;
            if (reply[6] != length && !(size == 0 && (reply[6] == 0 ||
                (command == 0x81 && reply[6] >= 2 && reply[6] < length)))) return null;
            return reply.Skip(9).Take(reply[6] == 0 ? length : reply[6]).ToArray();
        }

        internal delegate byte[] QuerySetting(byte type, byte command, int size, params byte[] args);

        // See docs/BASILISK_SETTINGS.md for the profile bank addressing and source traces.
        private static BasiliskSnapshot ReadInventory(QuerySetting get)
        {
            byte[] count = get(5, 0x80, 0), list = get(5, 0x81, 0), active = get(5, 0x84, 0);
            if (count == null || list == null || count[0] < 1 || count[0] > 5 || list.Length <= count[0])
                throw new IOException("Не удалось прочитать список профилей. Проверьте подключение мыши.");
            byte[] slots = list.Skip(1).Take(count[0]).ToArray();
            if (slots.Any(s => s < 1 || s > 5 || s > list[0]) || slots.Distinct().Count() != slots.Length)
                throw new IOException("Мышь вернула неверный список профилей.");
            var result = new BasiliskSnapshot { Slots = slots };
            if (active != null && slots.Contains(active[0])) result.Active = active[0];
            return result;
        }

        internal static BasiliskSnapshot ReadSnapshot(byte selected, QuerySetting get)
        {
            var result = ReadInventory(get);
            byte[] slots = result.Slots;
            byte id = selected != 0 ? selected : result.Active != 0 ? result.Active : slots[0];
            if (!slots.Contains(id)) throw new IOException("Слот больше не назначен. Обновите список.");
            result.Slot = id;
            ReadStages(result, get(4, 0x86, 38, id));
            // No confirmed scroll-toggle slot for 00AB. Left click stays fixed.
            byte[] buttons = { 0, 2, 3, 0x34, 0x35, 0, 0x60, 5, 4, 0x0f, 0x6a };
            for (int i = 0; i < buttons.Length; i++)
            {
                if (buttons[i] == 0) continue;
                byte[] b = get(2, 0x8c, 10, id, buttons[i], 0);
                if (b != null && b[0] == id && b[1] == buttons[i] && b[2] == 0)
                    result.Actions[i] = DecodeAction(b);
            }
            result.FreeSpin = Flag(id, get(2, 0x94, 2, id));
            result.Acceleration = Flag(id, get(2, 0x96, 2, id));
            result.Smart = Flag(id, get(2, 0x97, 2, id));
            byte[] leds = LightingZones;
            for (int i = 0; i < leds.Length; i++)
            {
                byte[] b = get(15, 0x84, 3, id, leds[i]);
                if (b != null && b[0] == id && b[1] == leds[i])
                    result.Brightness[i] = (b[2] * 100 + 127) / 255;
                byte[] c = get(15, 0x82, 12, id, leds[i]);
                if (c != null && (c[0] == 0 || c[0] == id) && c[1] == leds[i] && c[2] == 3)
                    result.SpectrumZones++;
                // Static effects echo zero even for stored banks on 00AB.
                if (c != null && (c[0] == 0 || c[0] == id) && c[1] == leds[i] &&
                    c[2] == 1 && c[3] == 0 && c[4] == 0 && c[5] == 1)
                    result.Colors[i] = (c[6] << 16) | (c[7] << 8) | c[8];
            }
            byte[] rate = get(0, 0x85, 1), sleep = get(7, 0x83, 2), low = get(7, 0x81, 1);
            if (rate != null && (rate[0] == 1 || rate[0] == 2 || rate[0] == 8))
                result.Rate = 1000 / rate[0];
            int seconds = sleep == null ? 0 : Word(sleep, 0);
            if (seconds >= 60 && seconds <= 900 && seconds % 60 == 0) result.Minutes = seconds / 60;
            if (low != null && low[0] >= 12 && low[0] <= 63) result.Threshold = (low[0] * 100 + 127) / 255;
            result.ThresholdSkipped = low != null && result.Threshold == 0;
            return result;
        }

        private static bool? Flag(byte slot, byte[] b)
        {
            if (b == null || b[0] != slot || b[1] > 1) return null;
            return b[1] == 1;
        }

        private static int Word(byte[] b, int i) { return b[i] * 256 + b[i + 1]; }

        private static void ReadStages(BasiliskSnapshot result, byte[] b)
        {
            if (b == null || b[0] != result.Slot || b[2] < 1 || b[2] > 5) return;
            int[] x = new int[b[2]], y = new int[b[2]];
            var ids = new byte[b[2]];
            for (int i = 0; i < x.Length; ++i)
            {
                int offset = 3 + i * 7;
                ids[i] = b[offset];
                x[i] = Word(b, offset + 1);
                y[i] = Word(b, offset + 3);
            }
            int stage = Array.IndexOf(ids, b[1]);
            if (stage < 0 || ids.Distinct().Count() != ids.Length ||
                !x.All(BasiliskProfile.ValidDpi) || !y.All(BasiliskProfile.ValidDpi)) return;
            result.Stage = stage;
            result.X = x;
            result.Y = y;
        }

        private static int DecodeAction(byte[] b)
        {
            switch (BitConverter.ToString(b, 3, 7))
            {
                case "01-01-01-00-00-00-00": return 0;
                case "01-01-02-00-00-00-00": return 1;
                case "01-01-03-00-00-00-00": return 2;
                case "0E-01-68-00-14-00-00":
                case "0E-03-68-00-14-00-00": return 3;
                case "0E-01-69-00-14-00-00":
                case "0E-03-69-00-14-00-00": return 4;
                case "06-01-06-00-00-00-00": return 6;
                case "01-01-05-00-00-00-00": return 7;
                case "01-01-04-00-00-00-00": return 8;
                case "06-01-05-01-90-01-90":
                case "06-05-05-01-90-01-90": return 9;
                case "12-01-01-00-00-00-00": return 10;
                case "02-02-01-06-00-00-00": return 11;
                case "02-02-01-19-00-00-00": return 12;
                case "00-00-00-00-00-00-00": return 13;
                case "06-05-05-03-20-03-20": return 14;
                default: return -1;
            }
        }
    }
}
