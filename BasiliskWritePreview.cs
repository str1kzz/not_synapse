using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;

namespace BarracudaOverlay
{
    internal static partial class BasiliskCharge
    {
        // Never keep a HID handle open while the user is deciding. Hold a snapshot of
        // every field in this operation, including unchanged ones, and compare raw bytes.
        internal sealed class WritePreview
        {
            internal sealed class Change
            {
                internal readonly string Label,Before,After;
                internal Change(string label,string before,string after)
                {
                    Label=label; Before=before; After=after;
                }
            }

            private readonly string receiver;
            private readonly int key;
            private readonly MousePart parts;
            private bool Includes(Setting f)
            {
                switch (f.Type*256+f.Command)
                {
                    case 0x0005: return (parts & MousePart.Rate)!=0;
                    case 0x0405: case 0x0406: return (parts & MousePart.Dpi)!=0;
                    case 0x020c: return (parts & MousePart.Button)!=0;
                    case 0x0214: case 0x0217: return (parts & MousePart.WheelMode)!=0;
                    case 0x0216: return (parts & MousePart.Acceleration)!=0;
                    case 0x0701: return (parts & MousePart.Low)!=0;
                    case 0x0703: return (parts & MousePart.Sleep)!=0;
                    case 0x0f02: case 0x0f04:
                        int zone=Array.IndexOf(LightingZones,f.Target[1]);
                        return zone>=0 && (parts & MouseOperation.Zone(f.Command==2 ? MousePart.Color1 : MousePart.Level1,zone))!=0;
                    default: throw new IOException("Неизвестный параметр. Запись отменена.");
                }
            }
            private readonly MouseLightAction action;
            private readonly List<Setting> fields;
            internal readonly MouseSection Section;
            internal readonly byte Slot;
            internal readonly string Title,Note;
            internal readonly ReadOnlyCollection<Change> Changes;

            internal static WritePreview Read(BasiliskProfiles draft,MouseSection section,int button,MouseLightAction light)
            {
                return WithReceiver((path,get,unused)=>new WritePreview(draft,section,button,light,path,get));
            }

            internal WritePreview(BasiliskProfiles draft,MouseSection section,int button,MouseLightAction light,
                string path,QuerySetting get,MousePart selected=MousePart.All)
            {
                if (String.IsNullOrEmpty(path)) throw new IOException("Не удалось определить приёмник мыши.");
                receiver=path;
                parts=selected;
                Section=section;
                key=button;
                action=light;
                if (section==MouseSection.Lighting)
                {
                    if (!draft.Valid() || draft.UsesChroma &&
                        !(draft.Current.LightOff && action==MouseLightAction.Off) &&
                        !(draft.UsesDirectFrames && action==MouseLightAction.On && parts==MousePart.Levels))
                        throw new IOException("Проверьте профиль и отключите живые эффекты на ПК.");
                    fields=PrepareLighting(draft.Current.Colors,draft.Current.Brightness,action,get,out Slot);
                }
                else fields=PrepareControls(draft,section,key,get,out Slot);

                var rows=new List<Change>();
                foreach (var field in fields)
                {
                    field.Before=(byte[])field.Before.Clone();
                    field.Target=(byte[])(Includes(field) ? field.Target : field.Before).Clone();
                    if (!field.Changed) continue;
                    int count=rows.Count;
                    Describe(rows,field);
                    if (rows.Count==count)
                        throw new IOException("Не удалось показать все изменения. Запись отменена.");
                }
                Changes=rows.AsReadOnly();
                switch (section)
                {
                    case MouseSection.Buttons:
                        Title="Кнопка №"+(key+1)+" · "+BasiliskProfile.Buttons[key];
                        Note=draft.Current.Local(key)!=null || draft.Current.ShiftKey==key ?
                            "В мышь запишется только клавиша или сочетание. Для действия на ПК сохраните настройки и оставьте " + AppBrand.Name + " запущенным." :
                            "Изменится только выбранная кнопка в обычном слое.";
                        break;
                    case MouseSection.Sensor:
                        Title="Сенсор";
                        Note="Ступени и DPI относятся к активному слоту. Частота опроса общая для всех профилей.";
                        break;
                    case MouseSection.Wheel:
                        Title="Колесо";
                        Note="Назначения нажатия, наклонов и прокрутки останутся прежними.";
                        break;
                    case MouseSection.Power:
                        Title="Питание";
                        Note="Настройки питания общие для всех профилей. При сокращении таймера мышь может сразу уснуть.";
                        break;
                    default:
                        Title="Подсветка";
                        Note=action==MouseLightAction.On && draft.Current.Brightness.All(v=>v==0) ?
                            "В профиле все зоны на нуле. Для включения будет использована яркость 33%. Эффект сохранится." :
                            action==MouseLightAction.On || action==MouseLightAction.Off ?
                            "Изменится только яркость. Эффект сохранится." :
                            "Цвета и яркость записываются только в активный слот.";
                        break;
                }
            }

            internal byte Apply(BasiliskProfiles draft)
            {
                return WithReceiver((path,get,write)=>Apply(draft,path,get,write));
            }

            internal byte Apply(BasiliskProfiles draft,string path,QuerySetting get,Action<byte,byte,byte[]> write)
            {
                const string stale="Приёмник, активный слот или параметры изменились. Проверьте отличия заново.";
                if (!String.Equals(path,receiver,StringComparison.OrdinalIgnoreCase)) throw new IOException(stale);
                var current=new WritePreview(draft,Section,key,action,path,get,parts);
                if (current.Slot!=Slot || fields.Count!=current.fields.Count) throw new IOException(stale);
                for (int i=0;i<fields.Count;i++)
                {
                    var old=fields[i];
                    var next=current.fields[i];
                    if (old.Type!=next.Type || old.Command!=next.Command ||
                        !old.Before.SequenceEqual(next.Before) || !old.Target.SequenceEqual(next.Target))
                        throw new IOException(stale);
                }
                if (Changes.Count==0) return Slot;
                if (Section==MouseSection.Lighting)
                    return CommitLighting(Slot,current.fields,get,
                        payload=>write(15,payload.Length==3 ? (byte)4 : (byte)2,payload));
                return CommitControls(Section,Slot,current.fields,get,write);
            }

            private static string Dpi(byte[] value,int offset)
            {
                int x=Word(value,offset),y=Word(value,offset+2);
                return (x==y ? x.ToString() : x+" × "+y)+" DPI";
            }

            private static string Level(byte value)
            {
                return (value*100+127)/255+"% ("+value+"/255)";
            }

            private static string Effect(byte[] block)
            {
                if (block[2]==1) return "Цвет #"+BitConverter.ToString(block,6,3).Replace("-","");
                return block[3]==0 ? "Спектр · без параметров" : "Спектр · стандартный";
            }

            private static void Describe(List<Change> rows,Setting field)
            {
                var a=field.Before;
                var b=field.Target;
                if (field.Type==4 && field.Command==6)
                {
                    var before=new BasiliskSnapshot { Slot=a[0] };
                    var after=new BasiliskSnapshot { Slot=b[0] };
                    ReadStages(before,a);
                    ReadStages(after,b);
                    for (int i=0;i<Math.Max(a[2],b[2]);i++)
                    {
                        string old=i<a[2] ? Dpi(a,4+i*7) : "Нет";
                        string next=i<b[2] ? Dpi(b,4+i*7) : "Нет";
                        if (old!=next) rows.Add(new Change("Ступень №"+(i+1),old,next));
                    }
                    if (before.Stage!=after.Stage) rows.Add(new Change("Активная ступень",
                        "№"+(before.Stage+1),"№"+(after.Stage+1)));
                    return;
                }
                string label;
                Func<byte[],string> text;
                switch (field.Type*256+field.Command)
                {
                    case 0x0005: label="Частота опроса"; text=v=>1000/v[0]+" Гц"; break;
                    case 0x0405: label="Текущий DPI"; text=v=>Dpi(v,1); break;
                    case 0x020c: label="Назначение"; text=v=>BasiliskActions.Name(DecodeAction(v)); break;
                    case 0x0214: label="Прокрутка"; text=v=>v[1]==1 ? "Свободная" : "С отсечками"; break;
                    case 0x0216:
                    case 0x0217:
                        label=field.Command==22 ? "Ускорение" : "Smart-Reel";
                        text=v=>v[1]==1 ? "Вкл." : "Выкл.";
                        break;
                    case 0x0701: label="Порог заряда"; text=v=>Level(v[0]); break;
                    case 0x0703: label="Таймер сна"; text=v=>Word(v,0)/60+" мин"; break;
                    case 0x0f02:
                        label=BasiliskProfile.Zones[Array.IndexOf(LightingZones,b[1])]+" · эффект";
                        text=Effect;
                        break;
                    case 0x0f04:
                        label=BasiliskProfile.Zones[Array.IndexOf(LightingZones,b[1])]+" · яркость";
                        text=v=>Level(v[2]);
                        break;
                    default: throw new IOException("Неизвестный параметр. Запись отменена.");
                }
                rows.Add(new Change(label,text(a),text(b)));
            }
        }
    }
}
