using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace BarracudaOverlay
{
    // One operation is the smallest unit the existing writer can verify and roll back.
    // The mask keeps independent settings in that operation at their actual device values.
    [Flags]
    internal enum MousePart
    {
        None=0, Dpi=1, Rate=2, WheelMode=4, Acceleration=8, Sleep=16, Low=32,
        Button=64, Color1=128, Color2=256, Color3=512, Level1=1024, Level2=2048, Level3=4096,
        Colors=Color1|Color2|Color3, Levels=Level1|Level2|Level3, All=8191
    }

    internal sealed class MouseOperation
    {
        internal readonly MouseSection Section;
        internal readonly int Key;
        internal MousePart Parts;
        internal MouseLightAction Light;
        internal BasiliskCharge.WritePreview Preview;
        internal string Id { get { return Section.ToString()+Key; } }
        internal string Title
        {
            get
            {
                if (Section==MouseSection.Buttons) return "№"+(Key+1)+" · "+BasiliskProfile.Buttons[Key];
                return Section==MouseSection.Sensor ? "Сенсор и DPI" : Section==MouseSection.Power ? "Питание" :
                    Section==MouseSection.Wheel ? "Колесо" : "Подсветка";
            }
        }

        internal MouseOperation(MouseSection section,MousePart parts,int key=0,MouseLightAction light=MouseLightAction.Colors)
        {
            Section=section; Parts=parts; Key=key; Light=light;
        }

        internal static MousePart Zone(MousePart first,int zone) { return (MousePart)((int)first<<zone); }

        internal static List<MouseOperation> Create(BasiliskProfiles saved,BasiliskProfiles draft,
            bool? power,bool compareAll,IEnumerable<MouseOperation> pending)
        {
            var result=new List<MouseOperation>();
            var p=draft.Current;
            int match=Array.IndexOf(saved.Names,draft.Names[draft.Selected]);
            // Selecting, importing or renaming a profile is never consent to overwrite a slot.
            var old=match<0 ? p : saved.Profiles[match];
            Action<MouseOperation> add=op=>{
                var previous=pending.FirstOrDefault(x=>x.Id==op.Id);
                if (previous!=null) op.Parts|=previous.Parts;
                if (op.Parts!=MousePart.None) result.Add(op);
            };
            for(int i=1;i<p.Bindings.Length;i++)
                add(new MouseOperation(MouseSection.Buttons,compareAll || old.Bindings[i]!=p.Bindings[i] ?
                    MousePart.Button : MousePart.None,i));
            var sensor=MousePart.None;
            if(compareAll || old.Stage!=p.Stage || !old.X.SequenceEqual(p.X) || !old.Y.SequenceEqual(p.Y)) sensor|=MousePart.Dpi;
            if(compareAll || draft.Rate!=saved.Rate) sensor|=MousePart.Rate;
            add(new MouseOperation(MouseSection.Sensor,sensor));
            var wheel=MousePart.None;
            if(compareAll || old.Smart!=p.Smart || old.FreeSpin!=p.FreeSpin) wheel|=MousePart.WheelMode;
            if(compareAll || old.Acceleration!=p.Acceleration) wheel|=MousePart.Acceleration;
            add(new MouseOperation(MouseSection.Wheel,wheel));
            if(draft.UsesDirectFrames && !p.LightOff && (power==true || old.LightOff || pending.Any(o=>o.Section==MouseSection.Lighting)))
                result.Add(new MouseOperation(MouseSection.Lighting,MousePart.Levels,0,MouseLightAction.On));
            if(!draft.UsesChroma || p.LightOff)
            {
                bool full=compareAll || old.Spectrum!=p.Spectrum || saved.UsesChroma && !draft.UsesChroma;
                var parts=MousePart.None;
                if(full || power.HasValue || old.LightOff!=p.LightOff) parts|=MousePart.Levels;
                if(full) parts|=MousePart.Colors;
                for(int i=0;i<3;i++)
                {
                    if(!p.Spectrum && old.Colors[i]!=p.Colors[i]) parts|=Zone(MousePart.Color1,i);
                    if(old.Brightness[i]!=p.Brightness[i]) parts|=Zone(MousePart.Level1,i);
                }
                var light=new MouseOperation(MouseSection.Lighting,parts);
                add(light);
                light.Light=p.LightOff || p.Brightness.All(v=>v==0) && (light.Parts & MousePart.Colors)==0 ? MouseLightAction.Off :
                    (light.Parts & MousePart.Colors)==0 ? MouseLightAction.On :
                    p.Spectrum ? MouseLightAction.Spectrum : MouseLightAction.Colors;
            }
            // Sleep goes last, since shortening its timeout may put the receiver to sleep.
            var energy=MousePart.None;
            if(compareAll || saved.Minutes!=draft.Minutes) energy|=MousePart.Sleep;
            if(compareAll || saved.Threshold!=draft.Threshold) energy|=MousePart.Low;
            add(new MouseOperation(MouseSection.Power,energy));
            return result;
        }

        internal static void ReadAll(List<MouseOperation> operations,BasiliskProfiles draft)
        {
            BasiliskCharge.ReadBatch((path,get)=>{
                foreach(var op in operations)
                    op.Preview=new BasiliskCharge.WritePreview(draft,op.Section,op.Key,op.Light,path,get,op.Parts);
                if(operations.Select(x=>x.Preview.Slot).Distinct().Count()!=1)
                    throw new IOException("Активный слот изменился. Повторите сверку.");
            });
        }

        internal static void ApplySelected(List<MouseOperation> remaining,BasiliskProfiles draft,
            Action<MouseOperation,BasiliskProfiles> apply)
        {
            while(remaining.Count>0)
            {
                var op=remaining[0];
                if(op.Preview==null) throw new IOException("Сначала сверьте значения в мыши.");
                apply(op,draft);
                remaining.RemoveAt(0);
            }
        }
    }

    internal static partial class BasiliskCharge
    {
        internal static void ReadBatch(Action<string,QuerySetting> read)
        {
            WithReceiver((path,get,unused)=>{read(path,get);return 0;});
        }

        internal static bool ReadLightPower()
        {
            return WithReceiver((path,get,unused)=>{
                byte slot=ReadInventory(get).Active;
                if(slot==0) throw new IOException("Неизвестен активный слот.");
                var levels=ReadLights(get,slot,slot,false);
                CheckSlot(get,slot);
                return levels.Any(x=>x[2]!=0);
            });
        }
    }
}
