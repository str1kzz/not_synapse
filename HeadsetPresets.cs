using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;

namespace BarracudaOverlay
{
    internal sealed class HeadsetCustomPreset
    {
        internal readonly string Name;
        internal readonly sbyte[] Curve;

        internal HeadsetCustomPreset(string name, sbyte[] curve)
        {
            Name = name;
            Curve = curve;
        }
    }

    internal sealed class HeadsetPresetStore
    {
        internal const int MaximumCustomPresets = 2;
        internal const int MaximumNameLength = 24;
        private const int MinimumGain = -12;
        private const int MaximumGain = 12;
        private static readonly string DefaultPath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "PeripheralBatteryOverlay", "razer-equalizer-presets.ini");
        private readonly string path;
        private List<HeadsetCustomPreset> items = new List<HeadsetCustomPreset>();

        private HeadsetPresetStore(string storagePath)
        {
            path = storagePath;
        }

        internal string ActiveProfile { get; private set; }
        internal int Count { get { return items.Count; } }

        internal static HeadsetPresetStore Load(string storagePath = null)
        {
            var store = new HeadsetPresetStore(storagePath ?? DefaultPath);
            store.Read();
            return store;
        }

        internal HeadsetCustomPreset Get(int slot)
        {
            return items[slot];
        }

        internal int Save(int slot, string name, sbyte[] curve)
        {
            Validate(name, curve);
            var preset = new HeadsetCustomPreset(name.Trim(), (sbyte[])curve.Clone());
            var next = new List<HeadsetCustomPreset>(items);
            if (slot < 0)
            {
                if (items.Count >= MaximumCustomPresets)
                    throw new InvalidOperationException("Можно сохранить не больше двух своих пресетов");
                slot = next.Count;
                next.Add(preset);
            }
            else
            {
                if (slot >= items.Count)
                    throw new ArgumentOutOfRangeException("slot");
                next[slot] = preset;
            }
            Write(next, ActiveProfile);
            items = next;
            return slot;
        }

        internal void Remove(int slot)
        {
            if (slot < 0 || slot >= items.Count)
                throw new ArgumentOutOfRangeException("slot");
            var next = new List<HeadsetCustomPreset>(items);
            next.RemoveAt(slot);
            string active = ActiveProfile;
            if (active == "custom:" + slot.ToString(CultureInfo.InvariantCulture))
                active = null;
            else if (active != null && active.StartsWith("custom:", StringComparison.Ordinal))
            {
                int activeSlot;
                if (int.TryParse(active.Substring(7), NumberStyles.None, CultureInfo.InvariantCulture, out activeSlot) && activeSlot > slot)
                    active = "custom:" + (activeSlot - 1).ToString(CultureInfo.InvariantCulture);
            }
            Write(next, active);
            items = next;
            ActiveProfile = active;
        }

        internal void SetActiveProfile(string profile)
        {
            if (profile != null && profile != "syn")
            {
                int slot;
                if (!profile.StartsWith("custom:", StringComparison.Ordinal) ||
                    !int.TryParse(profile.Substring(7), NumberStyles.None, CultureInfo.InvariantCulture, out slot) ||
                    slot < 0 || slot >= items.Count)
                    throw new ArgumentException("Неизвестный пользовательский пресет", "profile");
            }
            if (ActiveProfile == profile)
                return;
            Write(items, profile);
            ActiveProfile = profile;
        }

        internal static sbyte[] BuiltInCurve(HeadsetEqPreset preset)
        {
            switch (preset)
            {
                case HeadsetEqPreset.Game:
                    return new sbyte[] { -4, -3, -2, -1, 0, 1, 2, 2, 2, 1 };
                case HeadsetEqPreset.Music:
                    return new sbyte[] { 2, 2, 1, 0, -1, 1, 2, 3, 2, 2 };
                case HeadsetEqPreset.Movie:
                    return new sbyte[] { 5, 4, 3, 1, -2, 1, 2, 3, 3, 2 };
                default:
                    return null;
            }
        }

        private void Read()
        {
            var pending = new SortedDictionary<int, HeadsetCustomPreset>();
            var names = new Dictionary<int, string>();
            var curves = new Dictionary<int, sbyte[]>();
            try
            {
                foreach (string line in File.ReadAllLines(path))
                {
                    string[] entry = line.Split(new[] { '=' }, 2);
                    if (entry.Length != 2)
                        continue;
                    if (entry[0] == "Active")
                    {
                        ActiveProfile = entry[1];
                        continue;
                    }
                    int slot;
                    if (entry[0].StartsWith("Name", StringComparison.Ordinal) &&
                        int.TryParse(entry[0].Substring(4), NumberStyles.None, CultureInfo.InvariantCulture, out slot))
                        names[slot] = entry[1];
                    else if (entry[0].StartsWith("Curve", StringComparison.Ordinal) &&
                        int.TryParse(entry[0].Substring(5), NumberStyles.None, CultureInfo.InvariantCulture, out slot))
                    {
                        sbyte[] curve;
                        if (TryParseCurve(entry[1], out curve))
                            curves[slot] = curve;
                    }
                }
                foreach (KeyValuePair<int, string> entry in names)
                {
                    sbyte[] curve;
                    if (entry.Key >= 0 && entry.Key < MaximumCustomPresets && curves.TryGetValue(entry.Key, out curve) &&
                        IsValidName(entry.Value) && pending.Count < MaximumCustomPresets)
                        pending.Add(entry.Key, new HeadsetCustomPreset(entry.Value.Trim(), curve));
                }
                items.AddRange(pending.Values);
                if (ActiveProfile != null && ActiveProfile != "syn")
                {
                    int slot;
                    if (!ActiveProfile.StartsWith("custom:", StringComparison.Ordinal) ||
                        !int.TryParse(ActiveProfile.Substring(7), NumberStyles.None, CultureInfo.InvariantCulture, out slot) ||
                        slot < 0 || slot >= items.Count)
                        ActiveProfile = null;
                }
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        private void Write(List<HeadsetCustomPreset> presets, string active)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            var lines = new List<string> { "Active=" + (active ?? String.Empty) };
            for (int i = 0; i < presets.Count; i++)
            {
                lines.Add("Name" + i.ToString(CultureInfo.InvariantCulture) + "=" + presets[i].Name);
                lines.Add("Curve" + i.ToString(CultureInfo.InvariantCulture) + "=" +
                    String.Join(",", Array.ConvertAll(presets[i].Curve, gain => gain.ToString(CultureInfo.InvariantCulture))));
            }
            string staged = path + ".tmp";
            File.WriteAllLines(staged, lines.ToArray());
            if (File.Exists(path))
                File.Replace(staged, path, null);
            else
                File.Move(staged, path);
        }

        private static bool TryParseCurve(string text, out sbyte[] curve)
        {
            curve = null;
            string[] parts = text.Split(',');
            if (parts.Length != HeadsetEqualizer.BandCount)
                return false;
            var parsed = new sbyte[parts.Length];
            for (int i = 0; i < parts.Length; i++)
            {
                int gain;
                if (!int.TryParse(parts[i], NumberStyles.Integer, CultureInfo.InvariantCulture, out gain) ||
                    gain < MinimumGain || gain > MaximumGain)
                    return false;
                parsed[i] = (sbyte)gain;
            }
            curve = parsed;
            return true;
        }

        private static void Validate(string name, sbyte[] curve)
        {
            if (!IsValidName(name))
                throw new ArgumentException("Введите название длиной до 24 символов", "name");
            if (curve == null || curve.Length != HeadsetEqualizer.BandCount)
                throw new ArgumentException("Кривая должна содержать десять полос", "curve");
            foreach (sbyte gain in curve)
                if (gain < MinimumGain || gain > MaximumGain)
                    throw new ArgumentOutOfRangeException("curve");
        }

        private static bool IsValidName(string name)
        {
            return !String.IsNullOrWhiteSpace(name) && name.Trim().Length <= MaximumNameLength &&
                name.IndexOf('\r') < 0 && name.IndexOf('\n') < 0;
        }
    }
}
