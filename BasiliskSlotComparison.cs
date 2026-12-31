using System;
using System.Collections.Generic;
using System.Linq;

namespace BarracudaOverlay
{
    // One row per value the import can change. A missing reply is never a difference.
    internal sealed class BasiliskSlotComparison
    {
        internal sealed class Row
        {
            internal int Group;
            internal string Parameter, Draft, Slot;
            internal bool Changed, Skipped;
        }

        internal readonly List<Row> Rows=new List<Row>();
        internal readonly int LocalReplacements;
        internal readonly bool ResetsStages;
        internal int Differences { get { return Rows.Count(r=>r.Changed); } }
        internal int Skipped { get { return Rows.Count(r=>r.Skipped); } }
        internal int Equal { get { return Rows.Count-Differences-Skipped; } }

        internal int Selected(bool[] selected)
        {
            return Rows.Count(r=>r.Changed && selected[r.Group]);
        }

        private void Add(int group,string name,string draft,string source,string reason=null,bool? changed=null)
        {
            Rows.Add(new Row {
                Group=group, Parameter=name, Draft=draft, Slot=source ?? reason ?? "Нет данных",
                Changed=source!=null && (changed ?? draft!=source), Skipped=source==null
            });
        }

        private static string Dpi(int[] x,int[] y)
        {
            return x==null ? null : String.Join(" / ",x.Select((n,i)=>n==y[i] ? n.ToString() : n+"×"+y[i]));
        }

        private static string Flag(bool? value)
        {
            return !value.HasValue ? null : value.Value ? "Вкл." : "Выкл.";
        }

        private static string Wheel(bool? value)
        {
            return !value.HasValue ? null : value.Value ? "Свободный ход" : "С отсечками";
        }

        internal BasiliskSlotComparison(BasiliskProfiles data,BasiliskSnapshot snapshot)
        {
            var p=data.Current;
            bool dpi=snapshot.X!=null;
            Add(0,"Ступени DPI",Dpi(p.X,p.Y),Dpi(snapshot.X,snapshot.Y));
            Add(0,"Активная ступень","№"+(p.Stage+1),dpi ? "№"+(snapshot.Stage+1) : null);
            Add(0,"Раздельные оси X/Y",Flag(p.Split),dpi ? Flag(!snapshot.X.SequenceEqual(snapshot.Y)) : null);
            if (dpi)
            {
                var full=new BasiliskProfile.StageDraft(p);
                bool colors=!full.Colors.SequenceEqual(BasiliskProfile.DefaultStageColors(p.StageCount));
                if (p.HasHiddenStages) Add(0,"Скрытые ступени на ПК",(p.StageCount-p.X.Length).ToString(),"Будут удалены");
                if (colors) Add(0,"Цвета ступеней на ПК","Свои","Сброс к стандартным");
                ResetsStages=colors || p.HasHiddenStages;
            }

            // The protected primary click isn't queried or imported. Show the hardware
            // shortcut for PC actions, never the text, application path or macro body.
            for (int i=1;i<snapshot.Actions.Length;i++)
            {
                int action=snapshot.Actions[i];
                var local=p.Local(i);
                string name="№"+(i+1)+" "+BasiliskProfile.Buttons[i];
                if (local!=null)
                {
                    name+=" · "+local.Title+" на ПК"+(local.Shifted==null ? "" : " + слой 2");
                    if (action>=0 && action!=p.Bindings[i]) LocalReplacements++;
                }
                // A fixed action and a shortcut can have equivalent captions but different IDs.
                Add(1,name,BasiliskActions.Name(p.Bindings[i]),action>=0 ? BasiliskActions.Name(action) : null,
                    snapshot.SkippedActions[i],action!=p.Bindings[i]);
            }

            Add(2,"Режим колеса",Wheel(p.FreeSpin),Wheel(snapshot.FreeSpin));
            Add(2,"Smart-Reel",Flag(p.Smart),Flag(snapshot.Smart));
            Add(2,"Ускорение прокрутки",Flag(p.Acceleration),Flag(snapshot.Acceleration));
            for (int i=0;i<3;i++)
            {
                string zone=BasiliskProfile.Zones[i];
                Add(3,zone+" · цвет","#"+p.Colors[i].ToString("X6"),
                    snapshot.Colors[i]>=0 ? "#"+snapshot.Colors[i].ToString("X6") : null,
                    snapshot.SpectrumZones==3 ? "Спектр" : "Статический цвет неизвестен");
                Add(3,zone+" · яркость",p.Brightness[i]+"%",snapshot.Brightness[i]>=0 ? snapshot.Brightness[i]+"%" : null);
            }
            Add(4,"Частота опроса",data.Rate+" Гц",snapshot.Rate>0 ? snapshot.Rate+" Гц" : null);
            Add(5,"Сон через",data.Minutes+" мин",snapshot.Minutes>0 ? snapshot.Minutes+" мин" : null);
            Add(5,"Порог заряда",data.Threshold+"%",snapshot.Threshold>0 ? snapshot.Threshold+"%" : null,
                snapshot.ThresholdSkipped ? "Вне диапазона" : null);
        }
    }
}
