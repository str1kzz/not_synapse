using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace BarracudaOverlay
{
    internal enum MouseLightAction { Colors, Spectrum, On, Off }

    internal static partial class BasiliskCharge
    {
        private static readonly byte[] LightingZones = { 1, 4, 10 };
        // Full factory spectrum payload observed and restored on 00AB rev. 0100.
        private static readonly byte[] Spectrum = { 3, 1, 40, 1, 0, 255, 0, 0, 255, 0 };
        // Also observed in both banks on 00AB rev. 0100 with all three zones at 0%.
        private static readonly byte[] ZeroParameterSpectrum = { 3, 0, 0, 0, 0, 0, 0, 0, 0, 0 };

        private static bool ValidLightingWrite(byte command, byte[] args)
        {
            if (args.Length < 3 || args[0] < 1 || args[0] > 5 || !LightingZones.Contains(args[1])) return false;
            if (command == 4) return args.Length == 3;
            if (command != 2) return false;
            if (args.Length == 9) return args[2] == 1 && args[3] == 0 && args[4] == 0 && args[5] == 1;
            return args.Skip(2).SequenceEqual(Spectrum) || args.Skip(2).SequenceEqual(ZeroParameterSpectrum);
        }

        internal static byte ApplyLighting(int[] colors, int[] brightness, MouseLightAction action)
        {
            return WithReceiver((get, write) => SetLighting(colors, brightness, action, get,
                payload => write(15, payload.Length == 3 ? (byte)4 : (byte)2, payload)));
        }

        // Only snapshot commands that can change. Power buttons never touch the effect.
        // Bank zero is only read to verify the effective state. Never write to it.
        private static List<byte[]> ReadLights(QuerySetting get, byte bank, byte slot, bool includeEffect)
        {
            var commands = new List<byte[]>();
            foreach (byte zone in LightingZones)
            {
                if (includeEffect)
                {
                    byte[] effect = get(15, 0x82, 12, bank, zone);
                    if (effect == null || effect[0] != 0 || effect[1] != zone)
                        throw new IOException("Не удалось проверить эффект подсветки.");
                    var color = effect.Take(effect[2] == 1 ? 9 : 12).ToArray();
                    color[0] = slot;
                    if (!ValidLightingWrite(2, color))
                        throw new IOException("Текущий эффект не распознан. Можно включить или выключить подсветку без смены эффекта.");
                    commands.Add(color);
                }
                byte[] level = get(15, 0x84, 3, bank, zone);
                if (level == null || level[0] != bank || level[1] != zone)
                    throw new IOException("Не удалось проверить все зоны подсветки.");
                commands.Add(new byte[] { slot, zone, level[2] });
            }
            return commands;
        }

        private static void VerifyLights(QuerySetting get, byte slot, List<byte[]> expected, bool includeEffect)
        {
            foreach (byte bank in new byte[] { slot, 0 })
            {
                var actual = ReadLights(get, bank, slot, includeEffect);
                if (actual.Where((value, i) => !value.SequenceEqual(expected[i])).Any())
                    throw new IOException("Подсветка мыши отличается от ожидаемой.");
            }
            CheckSlot(get, slot);
        }

        internal static byte SetLighting(int[] colors, int[] brightness, MouseLightAction action,
            QuerySetting get, Action<byte[]> write)
        {
            if (colors.Length != 3 || brightness.Length != 3 || colors.Any(c => c < 0 || c > 0xffffff) ||
                brightness.Any(n => n < 0 || n > 100)) throw new ArgumentException("Проверьте цвет и яркость.");
            bool includeEffect = action == MouseLightAction.Colors || action == MouseLightAction.Spectrum;
            if (action == MouseLightAction.Off) brightness = new int[3];
            if (action == MouseLightAction.On && brightness.All(n => n == 0)) brightness = new[] { 33, 33, 33 };
            byte slot = ReadInventory(get).Active;
            if (slot == 0) throw new IOException("Не удалось определить активный слот мыши.");
            var before = ReadLights(get, slot, slot, includeEffect);
            var live = ReadLights(get, 0, slot, includeEffect);
            var target = new List<byte[]>();
            for (int i = 0; i < LightingZones.Length; i++)
            {
                byte zone = LightingZones[i];
                if (includeEffect)
                {
                    int rgb = colors[i];
                    target.Add(action == MouseLightAction.Spectrum ? new byte[] { slot, zone }.Concat(Spectrum).ToArray() :
                        new byte[] { slot, zone, 1, 0, 0, 1, (byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb });
                }
                byte old = before[target.Count][2];
                byte level = brightness[i] == 0 ? (byte)0 :
                    (old * 100 + 127) / 255 == brightness[i] ? old : (byte)((brightness[i] * 255 + 50) / 100);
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
                if (undo.Count > 0) VerifyLights(get, slot, target, includeEffect);
                return slot;
            }
            catch (IOException error)
            {
                foreach (var old in undo)
                {
                    try { write(old); }
                    catch (IOException) { /* Read back even if a reply was lost. */ }
                }
                try { VerifyLights(get, slot, before, includeEffect); }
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
