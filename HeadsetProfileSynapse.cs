using System;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Xml;

namespace BarracudaOverlay
{
    // One-way import of known preferences from the 1396 AUDIO profile payload.
    // Synapse-level EQ, game links, external Studio data and commands are not part of this mapping.
    internal static class HeadsetProfileSynapse
    {
#pragma warning disable 0649
        [DataContract] private sealed class Package
        {
            [DataMember(IsRequired=true)] public string category;
            [DataMember(IsRequired=true)] public int productId;
            [DataMember(IsRequired=true)] public Entry[] profiles;
        }
        [DataContract] private sealed class Entry
        {
            [DataMember(IsRequired=true)] public string name, payload;
        }
        [DataContract] private sealed class Profile
        {
            [DataMember] public string name;
            [DataMember] public Level micVolume, micSideTone, brightness, powerSaving;
            [DataMember] public Sleep switchOffLighting;
            [DataMember] public Effects quickEffects;
        }
        [DataContract] private sealed class Level
        {
            [DataMember] public bool? isEnabled;
            [DataMember] public int? value;
        }
        [DataContract] private sealed class Sleep
        {
            [DataMember] public bool? isDisplayOn, isIdleEnabled;
            [DataMember] public int? idleMinutes;
        }
        [DataContract] private sealed class Effects
        {
            [DataMember] public int? selectedEffectId;
            [DataMember] public Effect selectedEffectSetting;
            [DataMember] public Effect[] effectSettings;
        }
        [DataContract] private sealed class Effect
        {
            [DataMember] public int? effectId, direction;
        }
#pragma warning restore 0649

        internal static HeadsetProfile[] Load(string source)
        {
            try
            {
                Package package;
                using(var file=File.OpenRead(source))
                {
                    if(file.Length>4194304) throw new InvalidDataException("Допустимый размер файла до 4 МБ.");
                    package=(Package)new DataContractJsonSerializer(typeof(Package)).ReadObject(file);
                }
                if(package==null || package.productId!=1396 || package.category!="AUDIO" ||
                    package.profiles==null || package.profiles.Length==0 || package.profiles.Length>HeadsetProfileStore.Limit)
                    throw new InvalidDataException("Выберите экспорт Barracuda X Chroma из Synapse 4.");
                return package.profiles.Select(Decode).ToArray();
            }
            catch(SerializationException e) { throw new InvalidDataException("Повреждён профиль Synapse 4.",e); }
            catch(XmlException e) { throw new InvalidDataException("Ошибка формата профиля Synapse 4.",e); }
            catch(FormatException e) { throw new InvalidDataException("Неверные данные профиля Synapse 4.",e); }
        }

        private static HeadsetProfile Decode(Entry entry)
        {
            if(entry==null || String.IsNullOrWhiteSpace(entry.name) || entry.name.Any(Char.IsControl) ||
                String.IsNullOrWhiteSpace(entry.payload))
                throw new InvalidDataException("В экспорте отсутствует имя или содержимое профиля.");
            Profile profile;
            using(var data=new MemoryStream(Convert.FromBase64String(entry.payload)))
                profile=(Profile)new DataContractJsonSerializer(typeof(Profile)).ReadObject(data);
            if(profile==null || profile.name!=null && profile.name!=entry.name)
                throw new InvalidDataException("В экспорте расходятся имена профиля.");
            var d=new HeadsetSnapshot();
            if(profile.micVolume!=null)
            {
                d.Input=profile.micVolume.value;
                d.InputMuted=!profile.micVolume.isEnabled;
            }
            if(profile.micSideTone!=null)
            {
                d.Monitor=profile.micSideTone.isEnabled;
                d.SideTonePercent=profile.micSideTone.value;
            }
            if(profile.powerSaving!=null)
            {
                d.SavedDelay=profile.powerSaving.value;
                if(profile.powerSaving.isEnabled.HasValue)
                    d.Timer=profile.powerSaving.isEnabled.Value?d.SavedDelay:0;
            }
            if(profile.brightness!=null)
            {
                d.LightEnabled=profile.brightness.isEnabled;
                d.SavedBrightness=profile.brightness.value;
            }
            if(profile.switchOffLighting!=null)
            {
                d.ScreenOff=profile.switchOffLighting.isDisplayOn;
                d.IdleEnabled=profile.switchOffLighting.isIdleEnabled;
                d.IdleMinutes=profile.switchOffLighting.idleMinutes;
            }
            if(profile.quickEffects!=null)
            {
                d.EffectId=profile.quickEffects.selectedEffectId;
                var chosen=profile.quickEffects.selectedEffectSetting;
                if(chosen==null || chosen.effectId!=d.EffectId)
                    chosen=(profile.quickEffects.effectSettings??new Effect[0])
                        .FirstOrDefault(e=>e!=null && e.effectId==d.EffectId);
                if(chosen!=null && d.EffectId==13) d.Direction=chosen.direction;
            }
            HeadsetSnapshot.Validate(d);
            if(HeadsetProfile.Available(d)==0) throw new InvalidDataException("Нет знакомых настроек Barracuda.");
            return new HeadsetProfile {Name=entry.name,Settings=d};
        }
    }
}
