using System;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;

namespace BarracudaOverlay
{
    internal enum LightingOwner { Overlay, Windows, Chroma }
    internal enum LightingEffect { Static, Breathing, Spectrum, Wheel, Fire, Starlight, Audio, Ambient, Wave, AudioPulse }

    [DataContract]
    internal sealed class LightingLayer
    {
        [DataMember] public LightingEffect Effect;
        [DataMember] public int Zones = 63;
        [DataMember] public int Color = 0xA4E967;
        [DataMember] public int Second = 0xA38AFB;
        [DataMember] public int Colors = 1;
        [DataMember] public bool Reverse;
        [DataMember] public int Duration = 2;
        [DataMember] public int Boost = 42;
        [DataMember] public int Region = 4;
        [DataMember(EmitDefaultValue=false)] public bool Hidden;

        internal LightingLayer Copy() { return (LightingLayer)MemberwiseClone(); }

        internal void Normalize()
        {
            if (!Enum.IsDefined(typeof(LightingEffect), Effect)) Effect = LightingEffect.Static;
            Zones &= 63;
            Color &= 0xFFFFFF;
            Second &= 0xFFFFFF;
            Colors = LightingSettings.Clamp(Colors, 0, 2);
            Duration = LightingSettings.Clamp(Duration, 1, 3);
            Boost = LightingSettings.Clamp(Boost, 0, 100);
            Region = LightingSettings.Clamp(Region, 0, 8);
        }
    }

    [DataContract]
    internal sealed class LightingProfile
    {
        internal const int MaxLayers = 24;
        [DataMember] public string Name = "Мой профиль";
        [DataMember] public LightingLayer[] Layers = { new LightingLayer() };

        internal bool TrySetZoneColor(int zones, int color)
        {
            zones &= 63;
            color &= 0xFFFFFF;
            if (zones == 0) return false;

            var updated = new System.Collections.Generic.List<LightingLayer>();
            var paint = new LightingLayer { Zones = zones, Color = color };
            updated.Add(paint);
            bool staticPrefix = true;
            foreach (LightingLayer layer in Layers)
            {
                staticPrefix &= !layer.Hidden && layer.Effect == LightingEffect.Static;
                if (!staticPrefix)
                {
                    updated.Add(layer);
                    continue;
                }

                int remaining = layer.Zones & ~zones;
                if (remaining == 0 && layer.Zones != 0) continue;
                if (remaining == layer.Zones) updated.Add(layer);
                else
                {
                    LightingLayer copy = layer.Copy();
                    copy.Zones = remaining;
                    updated.Add(copy);
                }
            }

            // Merge with the next layer only: moving other masks up can change their priority.
            if (updated.Count > 1 && updated[1].Effect == LightingEffect.Static &&
                !updated[1].Hidden && updated[1].Color == color && updated[1].Zones != 0)
            {
                paint.Zones |= updated[1].Zones;
                updated.RemoveAt(1);
            }
            if (updated.Count > MaxLayers) return false;
            Layers = updated.ToArray();
            return true;
        }

        internal LightingProfile Copy()
        {
            return new LightingProfile { Name = Name, Layers = Layers.Select(layer => layer.Copy()).ToArray() };
        }
    }

    [DataContract]
    internal sealed class LightingSettings
    {
        internal const int MaxProfiles = 24;
        internal static readonly string PathOnDisk = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "PeripheralBatteryOverlay", "razer-lighting.json");

        [DataMember] public bool Enabled;
        [DataMember] public int Brightness = 65;
        [DataMember] public bool ScreenOff;
        [DataMember] public int IdleMinutes;
        [DataMember(EmitDefaultValue=false)] public int SavedIdleMinutes;
        [DataMember] public LightingOwner Owner;
        [DataMember] public LightingLayer Quick = new LightingLayer { Effect = LightingEffect.Wheel };
        [DataMember] public int Profile = -1;
        [DataMember(EmitDefaultValue = false)] public int LastProfile;
        [DataMember] public LightingProfile[] Profiles = {
            new LightingProfile { Name = "Полярное сияние", Layers = new[] {
                new LightingLayer { Effect = LightingEffect.Breathing, Zones = 21, Color = 0xBC8DFF },
                new LightingLayer { Color = 0x568DE4 }
            } },
            new LightingProfile { Name = "Тёплый вечер", Layers = new[] { new LightingLayer { Color = 0xE8A263 } } }
        };

        internal LightingLayer[] ActiveLayers
        {
            get { return Profile < 0 ? new[] { Quick } : Profiles[Profile].Layers; }
        }

        internal LightingSettings Copy()
        {
            var copy = (LightingSettings)MemberwiseClone();
            copy.Quick = Quick.Copy();
            copy.Profiles = Profiles.Select(profile => profile.Copy()).ToArray();
            return copy;
        }

        internal static int Clamp(int value, int lower, int upper)
        {
            return Math.Min(upper, Math.Max(lower, value));
        }

        internal static LightingSettings Load(string path)
        {
            try
            {
                using (var stream = File.OpenRead(path ?? PathOnDisk))
                {
                    var settings = (LightingSettings)new DataContractJsonSerializer(typeof(LightingSettings)).ReadObject(stream);
                    if (settings != null) settings.Normalize();
                    return settings;
                }
            }
            catch (IOException) { return null; }
            catch (UnauthorizedAccessException) { return null; }
            catch (SerializationException) { return null; }
        }

        internal byte[] Save(string path)
        {
            path = path ?? PathOnDisk;
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            byte[] written;
            using (var stream = new MemoryStream())
            {
                new DataContractJsonSerializer(typeof(LightingSettings)).WriteObject(stream, this);
                written = stream.ToArray();
            }
            string staged = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                File.WriteAllBytes(staged,written);
                if (File.Exists(path)) File.Replace(staged, path, null);
                else File.Move(staged, path);
                return written;
            }
            finally { if (File.Exists(staged)) File.Delete(staged); }
        }

        internal void Normalize()
        {
            Brightness = Clamp(Brightness, 1, 100);
            IdleMinutes = Clamp(IdleMinutes, 0, 60);
            SavedIdleMinutes = IdleMinutes>0 ? IdleMinutes : Clamp(SavedIdleMinutes,0,60);
            if (!Enum.IsDefined(typeof(LightingOwner), Owner)) Owner = LightingOwner.Overlay;
            Quick = Quick ?? new LightingLayer();
            Quick.Normalize();
            Quick.Zones = 63;
            Quick.Hidden = false;
            Profiles = (Profiles ?? new LightingProfile[0]).Where(profile => profile != null).Take(MaxProfiles).ToArray();
            foreach (LightingProfile profile in Profiles)
            {
                profile.Name = String.IsNullOrWhiteSpace(profile.Name) ? "Мой профиль" : profile.Name.Trim();
                if (profile.Name.Length > 24) profile.Name = profile.Name.Substring(0, 24);
                profile.Layers = (profile.Layers ?? new LightingLayer[0]).Where(layer => layer != null).Take(LightingProfile.MaxLayers).ToArray();
                if (profile.Layers.Length == 0) profile.Layers = new[] { new LightingLayer() };
                foreach (LightingLayer layer in profile.Layers) layer.Normalize();
            }
            if (Profile >= Profiles.Length || Profile < -1) Profile = -1;
            LastProfile = Profile >= 0 ? Profile : Clamp(LastProfile, 0, Math.Max(0, Profiles.Length - 1));
        }
    }

    internal static class LightingPatterns
    {
        internal static readonly string[] Names = {
            "Постоянный", "Дыхание", "Спектр", "Колесо", "Огонь", "Звёзды", "Аудиометр", "Цвет экрана", "Волна", "Пульс звука"
        };
        internal static readonly string[] Regions = {
            "Слева вверху", "Сверху", "Справа вверху", "Слева", "Центр", "Справа",
            "Слева внизу", "Снизу", "Справа внизу"
        };

        internal static void Render(LightingLayer[] layers, double seconds, float audio, Func<int, int> screen, int[] frame)
        {
            for (int zone = 0; zone < frame.Length; zone++)
            {
                frame[zone] = 0;
                foreach (LightingLayer layer in layers)
                {
                    if (layer.Hidden || (layer.Zones & (1 << zone)) == 0) continue;
                    frame[zone] = RenderLayer(layer, zone, seconds, audio, screen);
                    break;
                }
            }
        }

        private static int RenderLayer(LightingLayer layer, int zone, double time, float audio, Func<int, int> screen)
        {
            double direction = layer.Reverse ? -1 : 1;
            switch (layer.Effect)
            {
                case LightingEffect.Ambient: return screen(layer.Region);
                case LightingEffect.AudioPulse:
                    return Scale(layer.Color, Math.Min(1, Math.Max(0,audio) * (1 + layer.Boost / 20.0)));
                case LightingEffect.Audio:
                    return zone < Math.Ceiling(audio * (4 + layer.Boost / 30.0))
                        ? Hue(174 + zone * 30 + layer.Boost / 2.0) : 0;
                case LightingEffect.Spectrum: return Hue(time * 28);
                case LightingEffect.Wheel: return Hue(time * 43 * direction + zone * 60);
                case LightingEffect.Fire:
                    return Scale(Hue(23 + Math.Sin(time * 8 + zone * 2) * 13), .7 + Math.Sin(time * 11 + zone) * .28);
                case LightingEffect.Wave:
                    return Scale(layer.Color, .08 + .92 * Pulse(time * 3 * direction - zone * Math.PI / 3));
                case LightingEffect.Breathing:
                case LightingEffect.Starlight:
                    double period = layer.Effect == LightingEffect.Breathing ? 3.2 : 1.1 + layer.Duration * .8;
                    int cycle = (int)(time / period);
                    int color = layer.Colors == 0 ? Hue(137.5 * (cycle + zone)) :
                        layer.Colors == 2 && cycle % 2 == 1 ? layer.Second : layer.Color;
                    double phase = time / period * Math.PI * 2;
                    double intensity = layer.Effect == LightingEffect.Breathing ? 1 - Pulse(phase) :
                        Math.Pow(Pulse(phase * (1 + zone * .12) + zone * 2.1), 5);
                    return Scale(color, intensity);
                default: return layer.Color;
            }
        }

        private static double Pulse(double phase) { return (1 + Math.Cos(phase)) / 2; }

        internal static int Scale(int color, double scale)
        {
            return ((int)(((color >> 16) & 255) * scale) << 16) |
                ((int)(((color >> 8) & 255) * scale) << 8) | (int)((color & 255) * scale);
        }

        internal static int Hue(double degrees)
        {
            double angle = ((degrees % 360 + 360) % 360) / 60;
            int middle = (int)(255 * (1 - Math.Abs(angle % 2 - 1)));
            switch ((int)angle)
            {
                case 0: return 0xFF0000 | (middle << 8);
                case 1: return (middle << 16) | 0x00FF00;
                case 2: return 0x00FF00 | middle;
                case 3: return (middle << 8) | 255;
                case 4: return (middle << 16) | 255;
                default: return 0xFF0000 | middle;
            }
        }
    }
}
