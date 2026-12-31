using System;
using System.IO;
using System.Linq;
using System.Text;

namespace BarracudaOverlay
{
    internal static class BasiliskSynapseExport
    {
        internal static void SaveNew(string path,Action<Stream> write)
        {
            string destination=Path.GetFullPath(path);
            if (File.Exists(destination)) throw new IOException("Такой файл уже есть. Выберите другое имя.");
            string temp=Path.Combine(Path.GetDirectoryName(destination),Guid.NewGuid().ToString("N")+".tmp");
            bool created=false;
            try
            {
                using (var file=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None))
                {
                    created=true;
                    write(file);
                }
                File.Move(temp,destination);
                created=false;
            }
            finally { if (created) File.Delete(temp); }
        }

        // A readable worksheet for edited drafts. The native import dialog
        // accepts original Synapse entries only. Never offer an unverified package.
        internal static string Worksheet(BasiliskProfiles draft)
        {
            if (draft==null || !draft.Valid()) throw new InvalidDataException("Проверьте настройки профиля Basilisk.");
            var stages=new BasiliskProfile.StageDraft(draft.Current);
            var data=draft.Current;
            var text=new StringBuilder();
            text.AppendLine("Basilisk V3 Pro 30K · "+draft.Names[draft.Selected]);
            text.AppendLine("В Synapse 4 создайте отдельный профиль. Перенесите значения вручную.");
            text.AppendLine().AppendLine("Производительность");
            for (int i=0;i<stages.X.Length;i++)
            {
                text.AppendLine("№"+(i+1)+"   "+stages.X[i]+" × "+stages.Y[i]+" DPI"+
                    (i==stages.Active ? "   ·   активна" : stages.Visible[i] ? "" : "   ·   скрыта"));
            }
            text.AppendLine("Частота приёмника · "+draft.Rate+" Гц");
            text.AppendLine().AppendLine("Колесо");
            text.AppendLine(data.FreeSpin ? "Свободный ход" : "С отсечками");
            text.AppendLine("Smart-Reel · "+(data.Smart ? "вкл." : "выкл."));
            text.AppendLine("Ускорение · "+(data.Acceleration ? "вкл." : "выкл."));
            text.AppendLine().AppendLine("Кнопки · обычный слой");
            for (int i=0;i<data.Bindings.Length;i++)
                text.AppendLine("№"+(i+1)+" "+BasiliskProfile.Buttons[i]+" → "+
                    (data.Local(i)!=null ? "действие на ПК, настройте отдельно" : BasiliskActions.Name(data.Bindings[i])));
            text.AppendLine().AppendLine("Подсветка");
            for (int i=0;i<data.Brightness.Length;i++)
                text.AppendLine(BasiliskProfile.Zones[i]+" · "+data.Brightness[i]+"% · #"+data.Colors[i].ToString("X6"));
            text.AppendLine("Если доступна одна яркость, среднее по зонам · "+((data.Brightness.Sum()+1)/3)+"%");
            text.AppendLine("Гашение при простое · "+(draft.LightsIdleMinutes==0 ? "выкл." : draft.LightsIdleMinutes+" мин"));
            text.AppendLine("Гашение при выключении экрана · "+(draft.LightsOnDisplayOff ? "вкл." : "выкл."));
            text.AppendLine().AppendLine("Эффекты, игровые привязки и макросы настраиваются отдельно.");
            return text.ToString();
        }
    }
}
