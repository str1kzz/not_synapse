using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.Serialization.Json;

namespace BarracudaOverlay
{
    internal static class MouseDraftComparison
    {
        private static string Toggle(bool value) { return value ? "Вкл." : "Выкл."; }

        internal static bool Same<T>(T a,T b)
        {
            if (ReferenceEquals(a,b)) return true;
            if (a == null || b == null) return false;
            using (var left = new MemoryStream())
            using (var right = new MemoryStream())
            {
                var serializer = new DataContractJsonSerializer(typeof(T));
                serializer.WriteObject(left,a);
                serializer.WriteObject(right,b);
                return left.ToArray().SequenceEqual(right.ToArray());
            }
        }

        private static string Assignment(BasiliskProfile p,int i)
        {
            var local = p.Local(i);
            return local == null ? BasiliskActions.Name(p.Bindings[i]) :
                "ПК · " + local.Title + (local.Shifted == null ? "" : " + " + local.Shifted.Title);
        }

        private static string Stage(BasiliskProfile.StageDraft p,int i,bool split)
        {
            return i >= p.X.Length ? "—" : (p.Visible[i] ? "" : "Скрыта · ") +
                p.X[i] + (split ? " × " + p.Y[i] : "") + " DPI";
        }

        private static string Effect(BasiliskChromaOptions value)
        {
            if (value == null || !value.Enabled) return "Выкл.";
            int index=Array.IndexOf(BasiliskChromaOptions.Effects,value.Effect);
            return (value.DirectUsb ? "USB · " : value.ExternalSdk ? "SDK · " : "") + (index<0 ? "Эффект" : BasiliskChromaOptions.Names[index]) + " · " + value.Brightness + "%";
        }

        internal static List<string[]> Compare(BasiliskProfiles a,BasiliskProfiles b,bool[] dirty=null,List<Action> restore=null)
        {
            var list = new List<string[]>();
            string group = "Все профили";
            int page=5;
            Action undo=null;
            Action<string,string,string> add = (name,before,after) => {
                if (before == after) return;
                list.Add(new[]{group,name,before,after});
                if (dirty!=null) dirty[page]=true;
                if (restore!=null) restore.Add(undo);
            };
            add("Профиль на ПК",a.Names[a.Selected],b.Names[b.Selected]);
            page=1; undo=()=>b.Rate=a.Rate;
            add("Частота опроса",a.Rate+" Гц",b.Rate+" Гц");
            page=4; undo=()=>b.Minutes=a.Minutes;
            add("Сон",a.Minutes+" мин",b.Minutes+" мин");
            undo=()=>b.Threshold=a.Threshold;
            add("Энергосбережение",a.Threshold+"%",b.Threshold+"%");
            page=3; undo=()=>b.LightsOnDisplayOff=a.LightsOnDisplayOff;
            add("Гашение с экраном",Toggle(a.LightsOnDisplayOff),Toggle(b.LightsOnDisplayOff));
            undo=()=>b.LightsIdleMinutes=a.LightsIdleMinutes;
            add("Гашение при простое",a.LightsIdleMinutes+" мин",b.LightsIdleMinutes+" мин");
            undo=null;
            add("Пауза автогашения в мыши",Toggle(a.PauseLightRules),Toggle(b.PauseLightRules));
            if (!Same(a.Chroma,b.Chroma))
                add("Живой эффект",Effect(a.Chroma),Effect(b.Chroma)+(Effect(a.Chroma)==Effect(b.Chroma)?" · изменено":""));
            page=6;
            if (!Same(a.MacroLibrary,b.MacroLibrary))
                add("Библиотека макросов","Записей · "+(a.MacroLibrary==null?0:a.MacroLibrary.Length),
                    "Изменено · "+(b.MacroLibrary==null?0:b.MacroLibrary.Length));
            page=5;
            var an = a.Names;
            var bn = b.Names;
            foreach (string removed in an.Except(bn)) add("Профиль",removed,"Удалён");
            for (int j=0; j<bn.Length; j++)
            {
                group=bn[j];
                int index=Array.IndexOf(an,group);
                if (index < 0) { add("Профиль","—","Новый"); continue; }
                var x=a.Profiles[index]; var y=b.Profiles[j];
                if (Same(x,y)) continue;
                int count=list.Count;
                page=1;
                var first=new BasiliskProfile.StageDraft(x);
                var second=new BasiliskProfile.StageDraft(y);
                add("Активная ступень","№"+(first.Active+1),"№"+(second.Active+1));
                add("Раздельные оси",Toggle(x.Split),Toggle(y.Split));
                for (int i=0;i<Math.Max(first.X.Length,second.X.Length);i++)
                {
                    add("Ступень "+(i+1),Stage(first,i,x.Split),Stage(second,i,y.Split));
                    if (i<first.X.Length && i<second.X.Length)
                        add("Цвет ступени "+(i+1),"#"+first.Colors[i].ToString("X6"),"#"+second.Colors[i].ToString("X6"));
                }
                page=0;
                for (int i=0;i<x.Bindings.Length;i++)
                {
                    int indexKey=i;
                    undo=null;
                    if(x.Local(i)==null && y.Local(i)==null && x.ShiftKey!=i && y.ShiftKey!=i)
                        undo=()=>y.Bindings[indexKey]=x.Bindings[indexKey];
                    string before=Assignment(x,i), after=Assignment(y,i);
                    if (before==after && !Same(x.Local(i),y.Local(i))) after+=" · изменено";
                    add("№"+(i+1)+" "+BasiliskProfile.Buttons[i],before,after);
                }
                page=3; undo=null;
                add("Подсветка",Toggle(!x.LightOff),Toggle(!y.LightOff));
                add("Режим зон",x.Spectrum?"Спектр":"Статика",y.Spectrum?"Спектр":"Статика");
                page=2; undo=()=>{y.FreeSpin=x.FreeSpin;y.Smart=x.Smart;};
                add("Свободный ход",Toggle(x.FreeSpin),Toggle(y.FreeSpin));
                add("Smart-Reel",Toggle(x.Smart),Toggle(y.Smart));
                undo=()=>y.Acceleration=x.Acceleration;
                add("Ускорение",Toggle(x.Acceleration),Toggle(y.Acceleration));
                page=3;
                for(int i=0;i<3;i++)
                {
                    int zone=i;
                    undo=()=>y.Colors[zone]=x.Colors[zone];
                    add("Цвет · "+BasiliskProfile.Zones[i],"#"+x.Colors[i].ToString("X6"),"#"+y.Colors[i].ToString("X6"));
                    undo=()=>y.Brightness[zone]=x.Brightness[zone];
                    add("Яркость · "+BasiliskProfile.Zones[i],x.Brightness[i]+"%",y.Brightness[i]+"%");
                }
                page=5; undo=null;
                add("Слот игры",x.GameSlot==0?"—":"№"+x.GameSlot,y.GameSlot==0?"—":"№"+y.GameSlot);
                if(!Same(x.GameChroma,y.GameChroma)) add("Подсветка игры",Effect(x.GameChroma),Effect(y.GameChroma)+" · изменено");
                if(!x.ApplicationPaths.SequenceEqual(y.ApplicationPaths))
                    add("Приложения","Привязок · "+x.ApplicationPaths.Length,"Изменено · "+y.ApplicationPaths.Length);
                if(list.Count==count) add("Данные профиля","Сохранено","Изменено");
            }
            if (list.Count==0 && a.Serialize()!=b.Serialize()) add("Данные на ПК","Сохранено","Изменено");
            return list;
        }
    }
}
