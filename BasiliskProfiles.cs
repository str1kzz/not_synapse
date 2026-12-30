using System;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text;

namespace BarracudaOverlay
{
    [DataContract]
    internal sealed class BasiliskProfile
    {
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
        [DataMember] internal int[] Brightness = { 75, 75, 75 };

        internal static bool ValidDpi(int n) { return n >= 100 && n <= 30000; }
        internal bool Valid()
        {
            return X != null && Y != null && X.Length == Y.Length && X.Length >= 1 && X.Length <= 5 &&
                Stage >= 0 && Stage < X.Length && X.All(ValidDpi) && Y.All(ValidDpi) && (Split || X.SequenceEqual(Y)) &&
                Bindings != null && Bindings.Length == Buttons.Length && Bindings[0] == 0 &&
                Bindings.All(BasiliskActions.Valid) &&
                Colors != null && Colors.Length == 3 && Colors.All(v => v >= 0 && v <= 0xffffff) &&
                Brightness != null && Brightness.Length == 3 && Brightness.All(v => v >= 0 && v <= 100);
        }

        internal void ResizeStages(int count)
        {
            int old = X.Length;
            Array.Resize(ref X, count);
            Array.Resize(ref Y, count);
            for (int i = old; i < count; ++i)
            {
                X[i] = Math.Min(30000, X[i - 1] * 2);
                Y[i] = Math.Min(30000, Y[i - 1] * 2);
            }
            Stage = Math.Min(count - 1, Stage);
        }
    }

    [DataContract]
    internal sealed class BasiliskProfiles
    {
        internal static readonly string[] Names = { "Основной", "Игры", "Работа" };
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
            return Version == 1 && Profiles != null && Profiles.Length == Names.Length &&
                Selected >= 0 && Selected < Profiles.Length && Rates.Contains(Rate) &&
                Minutes >= 1 && Minutes <= 15 && Threshold >= 5 && Threshold <= 30 &&
                Profiles.All(p => p != null && p.Valid());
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
                    if (stream.Length > 65536) throw new InvalidDataException();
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
            string temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                File.WriteAllText(temp, Serialize(), new UTF8Encoding(false));
                if (File.Exists(path)) File.Replace(temp, path, null);
                else File.Move(temp, path);
                return null;
            }
            catch (Exception ex)
            {
                return "Профили мыши не сохранены. " + ex.Message;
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
