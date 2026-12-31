using System;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using System.Windows.Forms;

namespace BarracudaOverlay
{
    [DataContract]
    internal sealed class BasiliskLocalBinding
    {
        [DataMember] internal int Key;
        [DataMember] internal string Kind;
        [DataMember] internal string Value;
        [DataMember] internal int Previous;
        [DataMember(EmitDefaultValue=false)] internal int Repeat;
        [DataMember(EmitDefaultValue=false)] internal bool Queue;
        [DataMember(EmitDefaultValue=false)] internal int Interval;
        [DataMember(EmitDefaultValue=false)] internal BasiliskLocalBinding Shifted;
        internal bool UsesSingleKey { get { return Repeat==-2 || Kind=="shift" || Kind==BasiliskDpiWheel.Kind; } }
        internal static Keys Trigger(int key) { return key==12 ? Keys.D0 : Keys.F1+(key-1); }
        internal static Keys Trigger(int key,bool hold) { return hold ? Keys.F13+(key-1) : Trigger(key); }
        internal static string Chord(int key) { return "Ctrl+Alt+Shift+"+(key==12 ? "0" : "F"+key); }
        internal static string Chord(int key,bool hold) { return hold ? "F"+(key+12) : Chord(key); }
        internal int ActionId { get { return BasiliskActions.Keyboard(UsesSingleKey ? 0 : 7,BasiliskActions.Usage(Trigger(Key,UsesSingleKey))); } }
        internal string Title
        {
            get
            {
                return Kind==BasiliskDpiWheel.Kind ? "DPI колесом" :
                    Kind=="profile" ? "Профиль" : Kind=="shift" ? "Модификатор" : Kind=="macro" ? "Макрос" : Kind=="text" ? "Текст" :
                    Kind=="app" || Kind==BasiliskLocalLaunch.WithArgs ? "Программа" :
                    Kind==BasiliskLocalLaunch.Website ? "Сайт" : Kind==BasiliskLocalLaunch.Folder ? "Папка" :
                    Kind==BasiliskLocalLaunch.Document ? "Документ" : "Утилита";
            }
        }

        internal static bool ProfileCommand(string value)
        {
            Guid id;
            return value=="next" || value=="previous" || (value!=null && value.Length==35 &&
                value.StartsWith("id:",StringComparison.Ordinal) && Guid.TryParseExact(value.Substring(3),"N",out id) &&
                id!=Guid.Empty);
        }

        internal BasiliskLocalBinding CopyAction()
        {
            var copy=(BasiliskLocalBinding)MemberwiseClone();
            copy.Shifted=null;
            return copy;
        }

        internal bool AcceptsShifted(BasiliskLocalBinding other)
        {
            // Test depth before Valid() so even a cyclic in-memory binding is rejected.
            return Kind!="shift" && other!=null && other.Shifted==null && other.Kind!="shift" &&
                other.Key==Key && other.UsesSingleKey==UsesSingleKey && other.Valid();
        }

        internal bool Valid()
        {
            // Validate availability when running. An uninstalled app must not break the library.
            return Key>0 && Key<BasiliskProfile.Buttons.Length && BasiliskActions.Valid(Previous) &&
                (Interval==0 || Kind=="macro" && Repeat!=0 && Interval>=50 && Interval<=2000) &&
                (Kind=="macro" ? Repeat>=-2 && Repeat<=100 && !(Repeat<0 && Queue) :
                    (Kind=="app" || Kind=="text" || Kind=="tool" || Kind=="shift" && Value=="hold" ||
                        Kind==BasiliskDpiWheel.Kind && Key<=10 && BasiliskDpiWheel.Valid(Value) ||
                        BasiliskLocalLaunch.Supports(Kind) && BasiliskLocalLaunch.ValidStored(Kind,Value) ||
                        Kind=="profile" && ProfileCommand(Value)) && Repeat==0 && !Queue) &&
                (Shifted==null || AcceptsShifted(Shifted)) &&
                !String.IsNullOrEmpty(Value) && Value.Length<=8192;
        }
    }

    internal sealed partial class BasiliskProfile
    {
        [DataMember(EmitDefaultValue=false)] internal string LocalId;
        [DataMember(EmitDefaultValue=false)] internal BasiliskLocalBinding[] LocalActions;
        // Keep the first path in its v2 field so existing single-application profiles round-trip unchanged.
        [DataMember(EmitDefaultValue=false)] internal string ApplicationPath;
        [DataMember(EmitDefaultValue=false)] private string[] AdditionalApplicationPaths;
        [DataMember(EmitDefaultValue=false)] internal int GameSlot;

        internal bool HasApplications { get { return ApplicationPath!=null || AdditionalApplicationPaths!=null; } }
        internal string[] ApplicationPaths
        {
            get
            {
                if (ApplicationPath==null) return new string[0];
                var first=new[]{ApplicationPath};
                return AdditionalApplicationPaths==null ? first : first.Concat(AdditionalApplicationPaths).ToArray();
            }
        }

        internal bool MatchesApplication(string path)
        {
            return !String.IsNullOrEmpty(path) && (String.Equals(ApplicationPath,path,StringComparison.OrdinalIgnoreCase) ||
                AdditionalApplicationPaths!=null && AdditionalApplicationPaths.Contains(path,StringComparer.OrdinalIgnoreCase));
        }

        internal void ReplaceApplications(string[] paths)
        {
            ApplicationPath=paths.FirstOrDefault();
            AdditionalApplicationPaths=paths.Length>1 ? paths.Skip(1).ToArray() : null;
            if (paths.Length==0)
            {
                GameChroma=null;
                GameSlot=0;
            }
        }

        internal BasiliskLocalBinding Local(int key)
        {
            return LocalActions==null ? null : LocalActions.FirstOrDefault(b=>b.Key==key);
        }

        internal int ShiftKey
        {
            get
            {
                var modifier=LocalActions==null ? null : LocalActions.FirstOrDefault(b=>b.Kind=="shift");
                return modifier==null ? 0 : modifier.Key;
            }
        }

        private bool ValidLocal()
        {
            return (LocalId==null || BasiliskLocalBinding.ProfileCommand("id:"+LocalId)) &&
                (!HasApplications || ValidApplication(ApplicationPath) &&
                (AdditionalApplicationPaths==null || AdditionalApplicationPaths.Length>0 &&
                 AdditionalApplicationPaths.All(ValidApplication) &&
                 ApplicationPaths.Distinct(StringComparer.OrdinalIgnoreCase).Count()==AdditionalApplicationPaths.Length+1)) &&
                (LocalActions==null || LocalActions.Length<=12 &&
                LocalActions.All(b=>b!=null && b.Valid() && Bindings[b.Key]==b.ActionId) &&
                LocalActions.Count(b=>b.Kind=="shift")<=1 &&
                LocalActions.Select(b=>b.Key).Distinct().Count()==LocalActions.Length);
        }

        internal static bool ValidApplication(string path)
        {
            return !String.IsNullOrWhiteSpace(path) && path.Length>6 && path.Length<=1024 &&
                (path[0]>='A' && path[0]<='Z' || path[0]>='a' && path[0]<='z') && path[1]==':' && path[2]=='\\' &&
                path.EndsWith(".exe",StringComparison.OrdinalIgnoreCase) &&
                path.Substring(3).Split('\\').All(s=>s.Length>0 && !s.EndsWith(".") && !s.EndsWith(" ") &&
                    s.IndexOfAny(Path.GetInvalidFileNameChars())<0);
        }

        internal void Assign(int key,int action)
        {
            Bindings[key]=action;
            if (Local(key)==null) return;
            LocalActions=LocalActions.Where(b=>b.Key!=key).ToArray();
            if (LocalActions.Length==0) LocalActions=null;
        }

        internal void ClearLocal()
        {
            if (LocalActions!=null)
                foreach (var b in LocalActions) Bindings[b.Key]=b.Previous;
            LocalActions=null;
            LocalId=null;
            ReplaceApplications(new string[0]);
        }
    }

    internal sealed partial class BasiliskProfiles
    {
        // Allocate an ID only on explicit selection. An index or name could
        // silently point to a different profile after deletion or renaming.
        internal string ProfileTarget(int index)
        {
            if (index<0 || index>=Profiles.Length || Profiles[index].HasApplications)
                throw new ArgumentException("Выберите профиль без привязки к программе.");
            NamedProfiles();
            var profile=Profiles[index];
            if (profile.LocalId==null) profile.LocalId=Guid.NewGuid().ToString("N");
            return "id:"+profile.LocalId;
        }

        internal int ResolveProfileCommand(int from,string command)
        {
            if (!BasiliskLocalBinding.ProfileCommand(command) || from<0 || from>=Profiles.Length ||
                Profiles[from].HasApplications) return -1;
            if (command=="next" || command=="previous")
            {
                int step=command=="next" ? 1 : -1;
                for (int i=1;i<Profiles.Length;i++)
                {
                    int index=(from+step*i+Profiles.Length)%Profiles.Length;
                    if (!Profiles[index].HasApplications) return index;
                }
                return -1;
            }
            string id=command.Substring(3);
            return Array.FindIndex(Profiles,p=>!p.HasApplications &&
                String.Equals(p.LocalId,id,StringComparison.OrdinalIgnoreCase));
        }

        internal void SetShift(int key)
        {
            SetLocal(key,new BasiliskLocalBinding { Key=key, Kind="shift", Value="hold" });
        }

        internal void SetShifted(int key,BasiliskLocalBinding binding)
        {
            var primary=Current.Local(key);
            if (primary==null || primary.Kind=="shift")
                throw new ArgumentException("Сначала выберите основное действие на ПК для этой кнопки.");
            if (binding==null) { primary.Shifted=null; return; }
            if (primary.UsesSingleKey!=binding.UsesSingleKey)
                throw new ArgumentException("Режим удержания должен совпадать у обоих действий кнопки.");
            if (!primary.AcceptsShifted(binding)) throw new ArgumentException("Проверьте действие второго слоя.");
            BasiliskLocalActions.Validate(binding.Kind,binding.Value);
            primary.Shifted=binding.CopyAction();
            primary.Shifted.Previous=primary.Previous;
        }

        internal void SetLocal(int key,BasiliskLocalBinding binding)
        {
            if (key<=0 || key>=BasiliskProfile.Buttons.Length) throw new ArgumentOutOfRangeException("key");
            var old=Current.Local(key);
            int previous=old==null ? Current.Bindings[key] : old.Previous;
            var alternate=old==null ? null : old.Shifted;
            if (alternate!=null && (binding==null || binding.Kind=="shift" || binding.UsesSingleKey!=old.UsesSingleKey))
                throw new ArgumentException("Сначала удалите действие второго слоя для этой кнопки.");
            if (binding==null) { Current.Assign(key,previous); return; }
            if (binding.Key!=key || !binding.Valid()) throw new ArgumentException("Проверьте действие на ПК.");
            if (binding.Kind=="shift")
            {
                if (old!=null && old.Kind=="shift") return;
                if (old!=null) throw new ArgumentException("На этой кнопке уже есть действие на ПК.");
                if (Current.ShiftKey!=0) throw new ArgumentException("Сначала снимите текущий модификатор второго слоя.");
            }
            else
            {
                BasiliskLocalActions.Validate(binding.Kind,binding.Value);
                if (alternate==null && binding.Shifted!=null)
                {
                    alternate=binding.Shifted;
                    BasiliskLocalActions.Validate(alternate.Kind,alternate.Value);
                }
            }
            NamedProfiles();
            binding=binding.CopyAction();
            if (alternate!=null)
            {
                binding.Shifted=alternate.CopyAction();
                binding.Shifted.Previous=previous;
            }
            binding.Previous=previous;
            Current.Assign(key,binding.ActionId);
            Current.LocalActions=(Current.LocalActions ?? new BasiliskLocalBinding[0]).Concat(new[]{binding}).ToArray();
        }

        private int FindApplication(string path)
        {
            if (!String.IsNullOrEmpty(path))
                for (int i=0;i<Profiles.Length;i++)
                    if (Profiles[i].MatchesApplication(path)) return i;
            return -1;
        }

        internal int SelectForApplication(string path)
        {
            int index=FindApplication(path);
            return index<0 ? Selected : index;
        }

        internal int GameSlotForApplication(string path)
        {
            // The editor selection is never consent to switch the physical mouse.
            int index=FindApplication(path);
            return index<0 ? 0 : Profiles[index].GameSlot;
        }

        internal void LinkApplication(string path)
        {
            SetApplications(path==null ? new string[0] : Current.ApplicationPaths.Concat(new[]{path}).ToArray());
        }

        internal void UnlinkApplication(string path)
        {
            SetApplications(Current.ApplicationPaths.Where(p=>!String.Equals(p,path,StringComparison.OrdinalIgnoreCase)).ToArray());
        }

        internal void SetApplications(string[] paths)
        {
            if (paths==null) throw new ArgumentNullException("paths");
            if (paths.SequenceEqual(Current.ApplicationPaths,StringComparer.OrdinalIgnoreCase)) return;
            if (paths.Distinct(StringComparer.OrdinalIgnoreCase).Count()!=paths.Length)
                throw new ArgumentException("Программа уже есть в списке этого профиля.");
            foreach (string path in paths)
            {
                if (!BasiliskProfile.ValidApplication(path)) throw new ArgumentException("Выберите локальный EXE.");
                int existing=SelectForApplication(path);
                if (existing!=Selected) throw new ArgumentException("Программа уже связана с профилем «"+Names[existing]+"».");
            }
            NamedProfiles();
            Current.ReplaceApplications(paths);
        }
    }
}
