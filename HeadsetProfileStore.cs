using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;

namespace BarracudaOverlay
{
    [Flags]
    internal enum HeadsetGroups { Output=1, Input=2, Voice=4, Timer=8, Equalizer=16, Light=32, All=63 }

    [DataContract]
    internal sealed class HeadsetProfile
    {
        [DataMember(IsRequired=true)] internal string Name;
        [DataMember(IsRequired=true)] internal HeadsetSnapshot Settings;
        [DataMember(EmitDefaultValue=false)] internal string Executable;
        [DataMember(EmitDefaultValue=false)] internal HeadsetGroups Automatic;

        internal static HeadsetSnapshot Copy(HeadsetSnapshot s,HeadsetGroups groups=HeadsetGroups.All)
        {
            // Whitelist settings. Link, battery, hardware mute and live ownership are not preferences.
            HeadsetSnapshot.Validate(s);
            var d=new HeadsetSnapshot();
            if ((groups & HeadsetGroups.Output)!=0) { d.Output=s.Output; d.OutputMuted=s.OutputMuted; }
            if ((groups & HeadsetGroups.Input)!=0) { d.Input=s.Input; d.InputMuted=s.InputMuted; }
            if ((groups & HeadsetGroups.Voice)!=0)
            {
                d.Monitor=s.Monitor;
                d.MonitorLevel=s.MonitorLevel;
                d.SideTonePercent=s.SideTonePercent;
            }
            if ((groups & HeadsetGroups.Timer)!=0) { d.Timer=s.Timer; d.SavedDelay=s.SavedDelay; }
            if ((groups & HeadsetGroups.Equalizer)!=0)
            {
                d.Preset=s.Preset;
                d.StoredCustom=s.StoredCustom==null?null:s.StoredCustom.ToArray();
                if (d.Preset==255) d.Curve=s.Curve==null?null:s.Curve.ToArray();
            }
            if ((groups & HeadsetGroups.Light)!=0)
            {
                d.Brightness=s.Brightness;
                d.SavedBrightness=s.SavedBrightness;
                d.LightEnabled=s.LightEnabled;
                d.EffectId=s.EffectId;
                d.Direction=s.Direction;
                d.ScreenOff=s.ScreenOff;
                d.IdleEnabled=s.IdleEnabled;
                d.IdleMinutes=s.IdleMinutes;
            }
            return d;
        }

        internal static HeadsetGroups Available(HeadsetSnapshot s)
        {
            HeadsetGroups g=0;
            if (s.Output.HasValue || s.OutputMuted.HasValue) g|=HeadsetGroups.Output;
            if (s.Input.HasValue || s.InputMuted.HasValue) g|=HeadsetGroups.Input;
            if (s.Monitor.HasValue || s.MonitorLevel.HasValue) g|=HeadsetGroups.Voice;
            if (s.Timer.HasValue) g|=HeadsetGroups.Timer;
            if (s.Preset.HasValue) g|=HeadsetGroups.Equalizer;
            if (s.Brightness.HasValue || s.LightEnabled.HasValue || s.SavedBrightness.HasValue || s.EffectId.HasValue ||
                s.ScreenOff.HasValue || s.IdleEnabled.HasValue) g|=HeadsetGroups.Light;
            return g;
        }
    }

    [DataContract]
    internal sealed class HeadsetProfileStore
    {
        internal const int NameLimit=40, Limit=64;
        private const string Schema="Barracuda-X-Chroma/1532-0574/profiles/1";
        internal static readonly string FileName=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "PeripheralBatteryOverlay","barracuda-profiles.json");
        [DataMember(IsRequired=true)] private string Format=Schema;
        [DataMember(IsRequired=true)] internal int Selected;
        [DataMember(IsRequired=true)] internal List<HeadsetProfile> Profiles=new List<HeadsetProfile>();
        private string path;
        internal HeadsetProfile Current { get {return Profiles.Count==0?null:Profiles[Selected];} }

        internal static HeadsetProfileStore Load(string location=null)
        {
            var name=Path.GetFullPath(location??FileName);
            HeadsetProfileStore store;
            try { store=Read(name); }
            catch(FileNotFoundException) {store=new HeadsetProfileStore();}
            catch(DirectoryNotFoundException) {store=new HeadsetProfileStore();}
            store.path=name;
            return store;
        }

        internal static HeadsetSnapshot ForApplication(string exePath)
        {
            if (String.IsNullOrEmpty(exePath)) return null;
            try {return Load().Find(exePath);}
            catch(IOException) {return null;}
            catch(InvalidDataException) {return null;}
            catch(UnauthorizedAccessException) {return null;}
            catch(SerializationException) {return null;}
            catch(ArgumentException) {return null;}
            catch(NotSupportedException) {return null;}
            catch(OverflowException) {return null;}
        }

        internal HeadsetSnapshot Find(string exePath)
        {
            if (String.IsNullOrEmpty(exePath)) return null;
            var found=Profiles.FirstOrDefault(p=>String.Equals(p.Executable,exePath,StringComparison.OrdinalIgnoreCase));
            return found==null || found.Automatic==0?null:HeadsetProfile.Copy(found.Settings,found.Automatic);
        }

        private static bool ValidName(string text)
        {
            return !String.IsNullOrWhiteSpace(text) && text.Length<=NameLimit && text.Trim()==text &&
                !text.Any(Char.IsControl);
        }

        private static bool ValidPath(string text)
        {
            return !String.IsNullOrWhiteSpace(text) && text.EndsWith(".exe",StringComparison.OrdinalIgnoreCase) &&
                Path.IsPathRooted(text) && text.Equals(Path.GetFullPath(text),StringComparison.OrdinalIgnoreCase);
        }

        private void Validate()
        {
            if (Format!=Schema || Profiles==null || Profiles.Count>Limit || Selected<0 || Selected>=Math.Max(1,Profiles.Count))
                throw new InvalidDataException("Проверьте версию и состав файла профилей Barracuda.");
            var names=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var links=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach(var p in Profiles)
            {
                if (p==null || !ValidName(p.Name) || !names.Add(p.Name))
                    throw new InvalidDataException("У каждого профиля должно быть своё имя.");
                HeadsetSnapshot.Validate(p.Settings);
                if (p.Executable!=null && (!ValidPath(p.Executable) || !links.Add(p.Executable)) ||
                    p.Automatic!=0 && (p.Executable==null || (p.Automatic & ~HeadsetProfile.Available(p.Settings))!=0))
                    throw new InvalidDataException("Проверьте путь игры и отмеченные группы настроек.");
            }
        }

        private static HeadsetProfileStore Read(string source)
        {
            using(var file=File.OpenRead(source))
            {
                if(file.Length>1024*1024) throw new InvalidDataException("Файл профилей больше 1 МБ.");
                var result=(HeadsetProfileStore)new DataContractJsonSerializer(typeof(HeadsetProfileStore)).ReadObject(file);
                if(result==null) throw new InvalidDataException("Пустой файл профилей.");
                result.Validate();
                return result;
            }
        }

        private void Write(string destination)
        {
            Validate();
            Directory.CreateDirectory(Path.GetDirectoryName(destination));
            string temp=destination+"."+Guid.NewGuid().ToString("N")+".tmp";
            try
            {
                using(var stream=new FileStream(temp,FileMode.CreateNew,FileAccess.Write))
                    new DataContractJsonSerializer(typeof(HeadsetProfileStore)).WriteObject(stream,this);
                Read(temp);
                if (File.Exists(destination)) File.Replace(temp,destination,null);
                else File.Move(temp,destination);
            }
            finally { if(File.Exists(temp)) File.Delete(temp); }
        }

        internal void Save() { Write(path); }

        internal void Export(string destination)
        {
            destination=Path.GetFullPath(destination);
            if (destination.Equals(path,StringComparison.OrdinalIgnoreCase) || destination.Equals(FileName,StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("Выберите отдельный файл профиля.");
            var portable=new HeadsetProfileStore();
            portable.Add(Current.Settings,Current.Name);
            portable.Write(destination);
        }

        internal void Add(HeadsetSnapshot data,string name)
        {
            if(Profiles.Count>=Limit) throw new InvalidOperationException("Сохранено 64 профиля. Удалите ненужный профиль.");
            name=(name??"").Trim();
            if(!ValidName(name)) throw new InvalidDataException("Введите имя от 1 до 40 символов.");
            string candidate=name;
            for(int i=2;Profiles.Any(p=>p.Name.Equals(candidate,StringComparison.OrdinalIgnoreCase));i++)
            {
                string suffix=" · "+i;
                candidate=name.Substring(0,Math.Min(NameLimit-suffix.Length,name.Length)).TrimEnd()+suffix;
            }
            Profiles.Add(new HeadsetProfile { Settings=HeadsetProfile.Copy(data), Name=candidate });
            Selected=Profiles.Count-1;
        }

        private static byte[] Key(HeadsetSnapshot data)
        {
            var copy=HeadsetProfile.Copy(data);
            copy.UtcTicks=1;
            using(var stream=new MemoryStream())
            {
                new DataContractJsonSerializer(typeof(HeadsetSnapshot)).WriteObject(stream,copy);
                return stream.ToArray();
            }
        }

        internal void Import(string source,string name=null)
        {
            HeadsetSnapshot settings;
            string extension=Path.GetExtension(source);
            if(extension.Equals(".synapse4",StringComparison.OrdinalIgnoreCase))
            {
                var incoming=HeadsetProfileSynapse.Load(source);
                var staged=new HeadsetProfileStore {Profiles=Profiles.ToList(),Selected=Selected};
                foreach(var item in incoming)
                {
                    var target=incoming.Length==1 && !String.IsNullOrWhiteSpace(name)?name:item.Name;
                    staged.AddDistinct(item.Settings,target,true);
                }
                Profiles=staged.Profiles;
                Selected=staged.Selected;
                return;
            }
            if(extension.Equals(".bhead",StringComparison.OrdinalIgnoreCase))
            {
                settings=HeadsetSnapshot.Load(source);
                if(String.IsNullOrWhiteSpace(name)) name=settings.FromLog?"Из Synapse":"Из снимка";
            }
            else if(extension.Equals(".bprofile",StringComparison.OrdinalIgnoreCase))
            {
                var store=Read(source);
                if(store.Profiles.Count!=1 || store.Current.Executable!=null || store.Current.Automatic!=0)
                    throw new InvalidDataException("Нужен один переносимый профиль без привязок к играм.");
                settings=store.Current.Settings;
                if(String.IsNullOrWhiteSpace(name)) name=store.Current.Name;
            }
            else throw new InvalidDataException("Выберите .synapse4, .bhead или .bprofile для Barracuda X Chroma.");
            AddDistinct(settings,name,extension.Equals(".bprofile",StringComparison.OrdinalIgnoreCase));
        }

        internal void AddDistinct(HeadsetSnapshot settings,string name,bool matchName=false)
        {
            var key=Key(settings);
            int match=Profiles.FindIndex(p=>(!matchName || String.Equals(name,p.Name,StringComparison.OrdinalIgnoreCase)) &&
                key.SequenceEqual(Key(p.Settings)));
            if(match>=0){Selected=match;return;}
            Add(settings,name);
        }

        internal void Rename(string text)
        {
            text=(text??"").Trim();
            if (!ValidName(text)) throw new InvalidDataException("Введите имя от 1 до 40 символов.");
            if (Profiles.Any(p=>p!=Current && p.Name.Equals(text,StringComparison.OrdinalIgnoreCase)))
                throw new InvalidDataException("Такое имя уже занято.");
            Current.Name=text;
        }

        internal void Bind(string executable)
        {
            if(executable!=null)
            {
                if(!ValidPath(executable)) throw new InvalidDataException("Выберите полный путь к файлу EXE.");
                if(Profiles.Any(p=>p!=Current && String.Equals(p.Executable,executable,StringComparison.OrdinalIgnoreCase)))
                    throw new InvalidDataException("Игра уже привязана к другому профилю.");
            }
            if(!String.Equals(Current.Executable,executable,StringComparison.OrdinalIgnoreCase)) Current.Automatic=0;
            Current.Executable=executable;
        }

        internal void Remove()
        {
            Profiles.RemoveAt(Selected);
            Selected=Math.Min(Selected,Math.Max(0,Profiles.Count-1));
        }
    }
}
