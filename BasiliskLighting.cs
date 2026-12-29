using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using Microsoft.Win32.SafeHandles;

namespace BarracudaOverlay
{
    internal static partial class BasiliskCharge
    {
        private static readonly byte[] LightingZones = { 1, 4, 10 };
        // Full factory spectrum payload observed and restored on 00AB rev. 0100.
        private static readonly byte[] Spectrum = { 3, 1, 40, 1, 0, 255, 0, 0, 255, 0 };

        private static bool ValidLightingWrite(byte command, byte[] args)
        {
            if (args.Length < 3 || args[0] < 1 || args[0] > 5 || !LightingZones.Contains(args[1])) return false;
            if (command == 4) return args.Length == 3;
            if (command != 2) return false;
            if (args.Length == 9) return args[2] == 1 && args[3] == 0 && args[4] == 0 && args[5] == 1;
            return args.Skip(2).SequenceEqual(Spectrum);
        }

        internal static byte ApplyLighting(int[] colors, int[] brightness, bool spectrum)
        {
            lock (Channel)
            {
                CheckAccess(CancellationToken.None);
                string[] paths = CandidatePaths(Battery.PresentHidPaths());
                if (paths.Any(p => p.IndexOf("pid_00aa", StringComparison.OrdinalIgnoreCase) >= 0))
                    throw new IOException("Отключите кабель мыши и выберите подключение 2,4 ГГц.");
                using (SafeFileHandle handle = OpenLightingDevice(paths))
                {
                    return SetLighting(colors, brightness, spectrum,
                        (type, cmd, size, args) => ReadSetting(handle, CancellationToken.None, type, cmd, size, args),
                        payload => {
                            byte cmd = payload.Length == 3 ? (byte)4 : (byte)2;
                            byte[] ack = ExchangeSetting(handle, CancellationToken.None, 15, cmd, payload.Length, payload);
                            if (ack == null || !ack.SequenceEqual(payload))
                                throw new IOException("Мышь не подтвердила команду подсветки.");
                        });
                }
            }
        }

        private static SafeFileHandle OpenLightingDevice(string[] paths)
        {
            SafeFileHandle found = null;
            try
            {
                foreach (string path in paths)
                {
                    SafeFileHandle handle = Battery.OpenHid(path);
                    try
                    {
                        Battery.HidAttributes a;
                        if (handle.IsInvalid || !Battery.ReadAttributes(handle, out a) ||
                            !Matches(a, Battery.ReadCaps(handle))) continue;
                        if (a.ProductId != Wireless || a.VersionNumber != 0x0100)
                            throw new IOException("Подсветка доступна для приёмника 1532:00AB ревизии 0100.");
                        if (found != null) throw new IOException("Оставьте один приёмник Basilisk.");
                        found = handle;
                    }
                    finally { if (handle != found) handle.Dispose(); }
                }
                if (found == null) throw new IOException("Подключите приёмник Basilisk V3 Pro и разбудите мышь.");
                return found;
            }
            catch
            {
                if (found != null) found.Dispose();
                throw;
            }
        }

        // Represent the state as six reversible commands, effect then brightness per zone.
        // Bank zero is only read to verify the effective state. Never write to it.
        private static List<byte[]> ReadLights(QuerySetting get, byte bank, byte slot)
        {
            var commands = new List<byte[]>();
            foreach (byte zone in LightingZones)
            {
                byte[] effect = get(15, 0x82, 12, bank, zone);
                byte[] level = get(15, 0x84, 3, bank, zone);
                if (effect == null || effect[0] != 0 || effect[1] != zone ||
                    level == null || level[0] != bank || level[1] != zone)
                    throw new IOException("Не удалось проверить все зоны подсветки.");
                var color = effect.Take(effect[2] == 1 ? 9 : 12).ToArray();
                color[0] = slot;
                if (!ValidLightingWrite(2, color))
                    throw new IOException("Сначала выберите статичный цвет или стандартный спектр в Synapse.");
                commands.Add(color);
                commands.Add(new byte[] { slot, zone, level[2] });
            }
            return commands;
        }

        private static void VerifyLights(QuerySetting get, byte slot, List<byte[]> expected)
        {
            foreach (byte bank in new byte[] { slot, 0 })
            {
                var actual = ReadLights(get, bank, slot);
                if (actual.Where((value, i) => !value.SequenceEqual(expected[i])).Any())
                    throw new IOException("Подсветка мыши отличается от ожидаемой.");
            }
            CheckSlot(get, slot);
        }

        private static void CheckSlot(QuerySetting get, byte slot)
        {
            var active = get(5, 0x84, 0);
            if (active == null || active[0] != slot)
                throw new IOException("Не удалось подтвердить активный слот мыши.");
        }

        internal static byte SetLighting(int[] colors, int[] brightness, bool spectrum,
            QuerySetting get, Action<byte[]> write)
        {
            if (colors.Length != 3 || brightness.Length != 3 || colors.Any(c => c < 0 || c > 0xffffff) ||
                brightness.Any(n => n < 0 || n > 100)) throw new ArgumentException("Проверьте цвет и яркость.");
            byte slot = ReadInventory(get).Active;
            if (slot == 0) throw new IOException("Не удалось определить активный слот мыши.");
            var before = ReadLights(get, slot, slot);
            var live = ReadLights(get, 0, slot);
            var target = new List<byte[]>();
            for (int i = 0; i < LightingZones.Length; i++)
            {
                byte zone = LightingZones[i];
                int rgb = colors[i];
                target.Add(spectrum ? new byte[] { slot, zone }.Concat(Spectrum).ToArray() :
                    new byte[] { slot, zone, 1, 0, 0, 1, (byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb });
                byte old = before[2*i+1][2];
                byte level = (old * 100 + 127) / 255 == brightness[i] ? old : (byte)((brightness[i] * 255 + 50) / 100);
                target.Add(new byte[] { slot, zone, level });
            }
            if (live.Where((v, i) => !v.SequenceEqual(before[i])).Any())
                throw new IOException("Текущая подсветка отличается от профиля. Отключите сторонние эффекты.");
            CheckSlot(get, slot);
            var undo = new Stack<byte[]>();
            try
            {
                for (int i = 0; i < target.Count; i++)
                {
                    if (target[i].SequenceEqual(before[i])) continue;
                    // A missing acknowledgement does not mean the command was ignored.
                    undo.Push(before[i]);
                    write(target[i]);
                }
                if (undo.Count > 0) VerifyLights(get, slot, target);
                return slot;
            }
            catch (IOException error)
            {
                foreach (var old in undo)
                {
                    try { write(old); }
                    catch (IOException) { /* Read back even if a reply was lost. */ }
                }
                try { VerifyLights(get, slot, before); }
                catch (IOException)
                {
                    throw new IOException(error.Message + " Проверьте подсветку слота " + slot +
                        ". Восстановление не подтверждено.", error);
                }
                throw new IOException(error.Message + " Исходная подсветка восстановлена.", error);
            }
        }
    }
}
