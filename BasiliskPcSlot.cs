using System;
using System.IO;
using System.Linq;
using System.Text;

namespace BarracudaOverlay
{
    internal static partial class BasiliskCharge
    {
        internal static string PreviewPcSlot(BasiliskMemory memory,byte target,BasiliskProfiles draft)
        {
            string preview;
            PreparePcSlot(memory,target,draft,out preview);
            return preview;
        }

        internal static BasiliskMemory WritePcSlot(BasiliskMemory memory,byte target,BasiliskProfiles draft)
        {
            return WithReceiver((path,get,write)=>WritePcSlot(memory,target,draft,path,get,write),WriteScope.Copy);
        }

        internal static BasiliskMemory WritePcSlot(BasiliskMemory memory,byte target,BasiliskProfiles draft,
            string path,QuerySetting get,Action<byte,byte,byte[]> write)
        {
            string preview;
            var image=PreparePcSlot(memory,target,draft,out preview);
            return ChangeSpare(memory,target,false,path,get,write,image);
        }

        // Overlay only portable fields on a private copy of the active bank. The source bank
        // is read again by ChangeSpare before creation. PC triggers are not portable actions.
        private static SlotImage PreparePcSlot(BasiliskMemory memory,byte target,BasiliskProfiles draft,out string preview)
        {
            if (memory==null || target<2 || target>5 || target==memory.Active || memory.Slots.Contains(target) ||
                memory.Active<1 || memory.Active>5 || !memory.Slots.Contains(memory.Active))
                throw new IOException("Выберите свободный слот с номером от 2 до 5.");
            var source=memory.Images[memory.Active-1];
            // Scalar and table, three wheel flags, two layers per key and two fields per zone.
            int fieldCount=2+3+2*(ButtonIds.Length-1)+2*LightingZones.Length;
            if (memory.CopyBlock!=null || source==null || !source.Valid || source.Fields.Count!=fieldCount)
                throw new IOException(memory.CopyBlock ?? "Прочитайте настройки активного слота заново.");
            if (draft==null || !draft.Valid()) throw new IOException("Проверьте настройки профиля на ПК.");
            var p=draft.Current;
            if (p.FreeSpin && p.Smart) throw new IOException("Для Smart-Reel выберите режим с отсечками.");
            var output=new SlotImage();
            var text=new StringBuilder();
            text.AppendLine("С ПК · «"+draft.Names[draft.Selected]+"» → слот "+target);
            text.AppendLine("DPI · "+String.Join(" / ",p.X.Select((x,i)=>
                x+(x==p.Y[i] ? "" : "×"+p.Y[i])))+" · ступень "+(p.Stage+1));
            text.AppendLine("Колесо · "+(p.FreeSpin ? "свободное" : p.Smart ? "Smart-Reel" : "с отсечками")+
                (p.Acceleration ? " · с ускорением" : " · без ускорения"));
            text.AppendLine((p.Spectrum ? "Спектр · " : "Статичная подсветка · ")+String.Join(", ",p.Colors.Select((rgb,i)=>
                BasiliskProfile.Zones[i]+(p.Spectrum ? " " : " #"+rgb.ToString("X6")+" ")+(p.LightOff ? 0 : p.Brightness[i])+"%")));
            text.AppendLine("Из слота "+memory.Active+" сохранятся Hypershift, ссылки на макросы и действия кнопок с командами ПК.");
            text.AppendLine("Общие настройки мыши останутся прежними. Приложения и программные эффекты работают только на ПК.");
            text.AppendLine();
            foreach (var field in source.Fields)
            {
                var b=(byte[])field.Payload.Clone();
                switch ((field.Type<<8)|field.Command)
                {
                    case 0x0405:
                        PutWord(b,1,p.X[p.Stage]);
                        PutWord(b,3,p.Y[p.Stage]);
                        break;
                    case 0x0406:
                        if (b.Skip(3+7*b[2]).Any(x=>x!=0))
                            throw new IOException("За пределами ступеней DPI есть неизвестные данные.");
                        b=EncodeStages(b,p);
                        break;
                    case 0x0214: b[1]=(byte)(p.FreeSpin ? 1 : 0); break;
                    case 0x0216: b[1]=(byte)(p.Acceleration ? 1 : 0); break;
                    case 0x0217: b[1]=(byte)(p.Smart ? 1 : 0); break;
                    case 0x020c:
                        if (b[2]==0)
                        {
                            int key=Array.IndexOf(ButtonIds,b[1]);
                            int old=DecodeAction(b);
                            bool keep=old<0 || p.Local(key)!=null;
                            if (!keep && old!=p.Bindings[key]) EncodeAction(p.Bindings[key]).CopyTo(b,3);
                            string name=MacroLinkId(b)>0 ? "макрос №"+MacroLinkId(b)+" · "+MacroPlaybackLabel(b) :
                                IsShiftModifier(b) ? "модификатор Hypershift" : BasiliskActions.Name(DecodeAction(b));
                            text.AppendLine("№"+(key+1)+" "+BasiliskProfile.Buttons[key]+" · "+name+
                                (keep ? " (из мыши)" : ""));
                        }
                        break;
                    case 0x0f02:
                        int rgb=p.Colors[Array.IndexOf(LightingZones,b[1])];
                        b=p.Spectrum ? new byte[]{b[0],b[1]}.Concat(Spectrum).ToArray() :
                            new byte[]{b[0],b[1],1,0,0,1,(byte)(rgb>>16),(byte)(rgb>>8),(byte)rgb};
                        break;
                    case 0x0f04:
                        int level=p.LightOff ? 0 : p.Brightness[Array.IndexOf(LightingZones,b[1])];
                        b[2]=(byte)((level*255+50)/100);
                        break;
                    default: throw new IOException("Неподдерживаемое поле профиля.");
                }
                if (!ValidCopyWrite(field.Type,field.Command,b))
                    throw new IOException("Проверьте настройки записи профиля.");
                output.Fields.Add(new SlotImage.Field { Type=field.Type,Command=field.Command,Payload=b,
                    Args=field.Args,Size=field.Size });
            }
            preview=text.ToString().TrimEnd();
            return output;
        }
    }
}
