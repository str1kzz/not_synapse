using System;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text;

namespace BarracudaOverlay
{
    [DataContract]
    internal sealed partial class BasiliskProfile
    {
        [DataMember(EmitDefaultValue=false)] internal string Name;
        internal static readonly string[] Buttons = { "Левая кнопка", "Правая кнопка", "Нажатие колеса",
            "Наклон влево", "Наклон вправо", "Режим колеса", "Кнопка DPI", "Боковая передняя",
            "Боковая задняя", "Боковой рычаг", "Профиль на дне", "Прокрутка вверх", "Прокрутка вниз" };
        internal static readonly string[] Actions = { "Левый клик", "Правый клик", "Средний клик",
            "Прокрутка влево", "Прокрутка вправо", "Смена режима колеса", "DPI по кругу вверх", "Вперёд",
            "Назад", "Удержание 400 DPI", "Смена профиля", "Копировать", "Вставить", "Без действия",
            "Удержание 800 DPI", "Прокрутка вверх", "Прокрутка вниз", "Двойной клик",
            "DPI на шаг выше", "DPI на шаг ниже", "DPI по кругу вниз",
            "Громче", "Тише", "Вкл./выкл. звук", "Пуск / пауза", "Следующий трек", "Предыдущий трек", "Стоп" };
        internal static readonly string[] Zones = { "Колесо", "Логотип", "Контур" };

        [DataMember] internal int[] X = { 400, 800, 1600, 3200, 6400 };
        [DataMember] internal int[] Y = { 400, 800, 1600, 3200, 6400 };
        [DataMember] internal int Stage = 2;
        [DataMember] internal bool Split;
        internal static int[] DefaultBindings()
        {
            return new[] { 0,1,2,3,4,5,6,7,8,9,10,15,16 };
        }

        internal int[] Bindings = DefaultBindings();

        // Keep the original eleven entries on disk when the two rotation inputs are untouched.
        [DataMember(Name = "Bindings")]
        private int[] StoredBindings
        {
            get { return Bindings != null && Bindings.Length == 13 && Bindings[11] == 15 && Bindings[12] == 16
                ? Bindings.Take(11).ToArray() : Bindings; }
            set { Bindings = value != null && value.Length == 11 ? value.Concat(new[] {15,16}).ToArray() : value; }
        }
        [DataMember] internal bool FreeSpin;
        [DataMember] internal bool Smart = true;
        [DataMember] internal bool Acceleration;
        [DataMember] internal int[] Colors = { 0x9bfa42, 0x41efc3, 0x58b7ff };
        [DataMember(EmitDefaultValue=false)] internal bool LightOff;
        [DataMember(EmitDefaultValue=false)] internal bool Spectrum;
        [DataMember] internal int[] Brightness = { 75, 75, 75 };

        internal static bool ValidDpi(int n) { return n >= 100 && n <= 30000; }
        internal bool Valid()
        {
            return X != null && Y != null && X.Length == Y.Length && X.Length >= 1 && X.Length <= 5 &&
                Stage >= 0 && Stage < X.Length && X.All(ValidDpi) && Y.All(ValidDpi) && (Split || X.SequenceEqual(Y)) &&
                Bindings != null && Bindings.Length == Buttons.Length && Bindings[0] == 0 &&
                Bindings.All(BasiliskActions.Valid) && ValidLocal() && ValidStageOptions() &&
                (GameChroma==null || HasApplications && GameChroma.Enabled && GameChroma.Valid()) &&
                (GameSlot==0 || HasApplications && GameSlot>=1 && GameSlot<=5) &&
                Colors != null && Colors.Length == 3 && Colors.All(v => v >= 0 && v <= 0xffffff) &&
                Brightness != null && Brightness.Length == 3 && Brightness.All(v => v >= 0 && v <= 100);
        }

        internal void ResizeStages(int count)
        {
            if (count==X.Length) return;
            var colors=DefaultStageColors(count);
            for (int i=0;i<Math.Min(count,X.Length);i++) colors[i]=StageColor(i);
            ClearStageOptions();
            int old = X.Length;
            Array.Resize(ref X, count);
            Array.Resize(ref Y, count);
            for (int i = old; i < count; ++i)
            {
                X[i] = Math.Min(30000, X[i - 1] * 2);
                Y[i] = Math.Min(30000, Y[i - 1] * 2);
            }
            Stage = Math.Min(count - 1, Stage);
            SetStageOptions(X,Y,colors,Enumerable.Repeat(true,count).ToArray(),Stage);
        }
    }

    [DataContract]
    internal sealed partial class BasiliskProfiles
    {
        private static readonly string[] DefaultNames = { "Основной", "Игры", "Работа" };
        internal const int Limit = 32, NameLimit = 32;
        internal string[] Names { get { return Version == 1 ? DefaultNames.ToArray() : Profiles.Select(p=>p.Name).ToArray(); } }
        internal static readonly int[] Rates = { 125, 500, 1000 };
        internal static readonly string FileName = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "PeripheralBatteryOverlay", "basilisk-v3-pro.json");

        [DataMember] internal int Version = 1;
        [DataMember] internal int Selected;
        [DataMember] internal int Rate = 1000;
        [DataMember] internal int Minutes = 5;
        [DataMember] internal int Threshold = 15;
        [DataMember] internal BasiliskProfile[] Profiles = {
            new BasiliskProfile(),
            new BasiliskProfile { Stage = 1, Smart = false },
            new BasiliskProfile { FreeSpin = true, Smart = false }
        };

        internal BasiliskProfile Current { get { return Profiles[Selected]; } }

        internal bool Valid()
        {
            return (Chroma==null || Chroma.Valid()) && LightsIdleMinutes>=0 && LightsIdleMinutes<=15 &&
                ValidLibrary() && Profiles != null && Profiles.Length > 0 && Profiles.Length <= Limit &&
                Selected >= 0 && Selected < Profiles.Length && Rates.Contains(Rate) &&
                Minutes >= 1 && Minutes <= 15 && Threshold >= 5 && Threshold <= 100 &&
                Profiles.All(p => p != null && p.Valid()) &&
                Profiles.Where(p=>p.LocalId!=null).GroupBy(p=>p.LocalId,StringComparer.OrdinalIgnoreCase)
                    .All(group=>group.Count()==1) &&
                Profiles.SelectMany(p=>p.ApplicationPaths).GroupBy(path=>path,
                    StringComparer.OrdinalIgnoreCase).All(g=>g.Count()==1) &&
                (Version == 1 ? Profiles.Length == DefaultNames.Length &&
                    Profiles.All(p=>p.Name==null && p.LocalId==null && p.LocalActions==null && !p.HasApplications) :
                    Version == 2 && Profiles.All(p=>ValidName(p.Name)) &&
                    Names.Distinct(StringComparer.OrdinalIgnoreCase).Count()==Profiles.Length);
        }

        private static bool ValidName(string name)
        {
            return !String.IsNullOrWhiteSpace(name) && name.Length <= NameLimit &&
                name == name.Trim() && !name.Any(Char.IsControl);
        }

        private void NamedProfiles()
        {
            if (Version == 2) return;
            for (int i=0;i<Profiles.Length;i++) Profiles[i].Name=DefaultNames[i];
            Version=2;
        }

        internal void Rename(string name)
        {
            name=(name ?? "").Trim();
            if (!ValidName(name)) throw new ArgumentException("Введите название от 1 до 32 символов.");
            var names=Names;
            if (names[Selected]==name) return;
            if (names.Where((n,i)=>i!=Selected).Contains(name,StringComparer.OrdinalIgnoreCase))
                throw new ArgumentException("Такое название уже есть.");
            NamedProfiles();
            Current.Name=name;
        }

        private void Append(BasiliskProfile item, string title)
        {
            if (Profiles.Length>=Limit) throw new InvalidOperationException("В наборе уже 32 профиля.");
            string name=title;
            var names=Names;
            for (int i=2;names.Contains(name,StringComparer.OrdinalIgnoreCase);i++)
            {
                string suffix=" ("+i+")";
                int length=Math.Min(title.Length,NameLimit-suffix.Length);
                if (Char.IsHighSurrogate(title[length-1])) length--;
                name=title.Substring(0,length).TrimEnd()+suffix;
            }
            NamedProfiles();
            item.Name=name;
            item.LocalId=null;
            // Removing the application filter alone would turn scoped commands into global ones.
            if (item.HasApplications) item.ClearLocal();
            Profiles=Profiles.Concat(new[]{item}).ToArray();
            Selected=Profiles.Length-1;
        }

        internal void Add(bool duplicate)
        {
            if (duplicate) Append(Copy().Current,Names[Selected]);
            else Append(new BasiliskProfile(),"Новый профиль");
        }

        internal void RemoveCurrent()
        {
            if (Profiles.Length<=1) throw new InvalidOperationException("Нужен хотя бы один профиль.");
            NamedProfiles();
            Profiles=Profiles.Where((p,i)=>i!=Selected).ToArray();
            Selected=Math.Min(Selected,Profiles.Length-1);
        }

        internal void ResetCurrent()
        {
            Profiles[Selected]=new BasiliskProfile {Name=Current.Name,LocalId=Current.LocalId};
        }

        [DataContract]
        private sealed class Portable
        {
            [DataMember(IsRequired=true)] internal string Format;
            [DataMember(IsRequired=true)] internal BasiliskProfile Profile;
        }
        private const string FormatId="not_synapse/basilisk-30k/1";

        internal void ExportProfile(string path)
        {
            if (String.Equals(Path.GetFullPath(path),FileName,StringComparison.OrdinalIgnoreCase))
                throw new IOException("Выберите другой файл. Здесь хранится весь набор профилей.");
            if (!Valid()) throw new InvalidDataException("Проверьте значения в профиле мыши.");
            if (Current.FreeSpin && Current.Smart) throw new InvalidDataException("Для Smart-Reel выберите режим с отсечками.");
            var profile=Copy().Current;
            profile.Name=Names[Selected];
            profile.ClearLocal();
            using (var buffer=new MemoryStream())
            {
                new DataContractJsonSerializer(typeof(Portable)).WriteObject(buffer,
                    new Portable {Format=FormatId,Profile=profile});
                WriteFile(path,Encoding.UTF8.GetString(buffer.ToArray()),false);
            }
        }

        internal void ImportProfile(string path)
        {
            using (var file=File.OpenRead(path))
            {
                if (file.Length>65536) throw new InvalidDataException("Файл больше 64 КБ.");
                var item=(Portable)new DataContractJsonSerializer(typeof(Portable)).ReadObject(file);
                if (item==null || item.Format!=FormatId || item.Profile==null ||
                    item.Profile.LocalActions!=null || item.Profile.LocalId!=null || item.Profile.HasApplications ||
                    item.Profile.GameSlot!=0 ||
                    !ValidName(item.Profile.Name) || !item.Profile.Valid() || item.Profile.Smart && item.Profile.FreeSpin)
                    throw new InvalidDataException("Нужен профиль Basilisk 30K из " + AppBrand.Name + ".");
                Append(item.Profile,item.Profile.Name);
            }
        }

        internal BasiliskProfiles Copy()
        {
            using (var stream = new MemoryStream(Encoding.UTF8.GetBytes(Serialize())))
                return (BasiliskProfiles)new DataContractJsonSerializer(typeof(BasiliskProfiles)).ReadObject(stream);
        }

        internal string Serialize()
        {
            using (var stream = new MemoryStream())
            {
                new DataContractJsonSerializer(typeof(BasiliskProfiles)).WriteObject(stream, this);
                return Encoding.UTF8.GetString(stream.ToArray());
            }
        }

        internal static BasiliskProfiles Load(string path, out string error)
        {
            error = null;
            try
            {
                using (var stream = File.OpenRead(path))
                {
                    if (stream.Length > 8388608) throw new InvalidDataException();
                    var serializer = new DataContractJsonSerializer(typeof(BasiliskProfiles));
                    var result = serializer.ReadObject(stream) as BasiliskProfiles;
                    if (result == null || !result.Valid()) throw new InvalidDataException();
                    return result;
                }
            }
            catch (FileNotFoundException) { }
            catch (DirectoryNotFoundException) { }
            catch (Exception ex)
            {
                error = "Не удалось открыть basilisk-v3-pro.json. Файл сохранён без изменений. " + ex.Message;
            }
            return new BasiliskProfiles();
        }

        internal string Save(string path)
        {
            if (!Valid()) return "Проверьте значения в профиле мыши.";
            try
            {
                if (Threshold>30 || MacroLibrary!=null || AutoLighting || Chroma!=null || Profiles.Any(p=>p.Bindings.Any(id=>
                    (BasiliskActions.IsKeyboard(id) && (id & 255)>=104) ||
                    (BasiliskActions.IsClutch(id) && BasiliskActions.ClutchX(id)!=BasiliskActions.ClutchY(id)))))
                    NamedProfiles();
                bool migrate=false;
                if (Version==2 && File.Exists(path))
                {
                    string error;
                    migrate=Load(path,out error).Version==1;
                    if (error!=null) return error;
                }
                string json=Serialize();
                if (Encoding.UTF8.GetByteCount(json)>8388608) return "Набор профилей больше 8 МБ.";
                WriteFile(path,json,migrate);
                return null;
            }
            catch (Exception ex) { return "Профили мыши не сохранены. " + ex.Message; }
        }

        private static void WriteFile(string path,string json,bool backup)
        {
            path=Path.GetFullPath(path);
            string temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                File.WriteAllText(temp, json, new UTF8Encoding(false,true));
                if (File.Exists(path)) File.Replace(temp, path, backup ?
                    path+".v1-"+DateTime.Now.ToString("yyyyMMdd-HHmmss-fffffff")+".bak" : null);
                else File.Move(temp, path);
            }
            finally
            {
                try { File.Delete(temp); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        }
    }
}
