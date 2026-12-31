using System;
using System.Collections.Generic;
using System.Runtime.Serialization;

namespace BarracudaOverlay
{
    // Product 170 mappings. The indices are BasiliskProfile.Buttons and .Actions,
    // not HID button IDs. An unknown code never falls back to a click.
    internal static class BasiliskSynapseAssignments
    {
        private static readonly string[] Inputs={
            "LeftClick","RightClick","ScrollButton","ScrollLeft","ScrollRight",
            "DKM_M_106","DKM_SB_03","Button5","Button4","DKM_SB_02","DKM_SB_01","ScrollUp","ScrollDown"
        };
        private static readonly string[] MouseActions={
            "Click","Menu","ScrollButton","ScrollLeft","ScrollRight","ScrollModeSwitch",null,"Next","Previous",
            null,null,null,null,null,null,"ScrollUp","ScrollDown"
        };

#pragma warning disable 0649
        [DataContract] internal sealed class Mapping
        {
            [DataMember] public string inputType,inputID,outputType;
            [DataMember] public bool? isHyperShift;
            [DataMember(EmitDefaultValue=false)] public string mouseInput,dkmInput;
            [DataMember(EmitDefaultValue=false)] public int? uiThresholdH,uiThresholdL;
            [DataMember(EmitDefaultValue=false)] public Mouse mouseGroup;
            [DataMember(EmitDefaultValue=false)] public Sensitivity sensitivityGroup;
            [DataMember(EmitDefaultValue=false)] public Navigation profileNavigationGroup;
            [DataMember(EmitDefaultValue=false)] public MacroRef macroGroup;
        }

        [DataContract] internal sealed class Mouse
        {
            [DataMember] public string mouseAssignment;
            [DataMember(EmitDefaultValue=false)] public Turbo turboMode;
        }

        [DataContract] internal sealed class Turbo
        {
            [DataMember] public bool? isTurbo;
            [DataMember] public int? keysPerSecond;
        }

        [DataContract] internal sealed class Sensitivity
        {
            [DataMember] public string sensitivityAssignment;
            [DataMember(EmitDefaultValue=false)] public bool? independent;
            [DataMember(EmitDefaultValue=false)] public int? x,y;
        }

        [DataContract] internal sealed class Navigation
        {
            [DataMember] public string profileNavigationAssignment;
        }

        [DataContract] internal sealed class MacroRef
        {
            [DataMember] public string guid,macroPlaybackOption;
        }
#pragma warning restore 0649

        private static string InputType(int key)
        {
            return Inputs[key].StartsWith("DKM_",StringComparison.Ordinal) ? "DKMInput" : "MouseInput";
        }

        internal static int Key(Mapping m)
        {
            if (m==null) return -1;
            // The profile export and the driver use different names for right tilt.
            int key=m.inputID=="RepeatScrollRight" ? 4 : Array.IndexOf(Inputs,m.inputID);
            return key>=0 && m.inputType==InputType(key) ? key : -1;
        }

        internal static string CheckSource(Mapping m,int key)
        {
            if (m==null) return "Пустая запись";
            if (m.isHyperShift==true) return "Слой Hypershift";
            if (m.outputType=="launchProgram") return "Запуск программы";
            if (m.outputType=="hyperShiftGroup") return "Модификатор Hypershift";
            if (key==0) return "Левая кнопка защищена";
            if (key<0) return "Неизвестный вход или тип кнопки";
            if (!m.isHyperShift.HasValue) return "Не указан слой";
            if ((m.mouseInput!=null && (m.inputType!="MouseInput" || m.mouseInput!=m.inputID)) ||
                (m.dkmInput!=null && (m.inputType!="DKMInput" || m.dkmInput!=m.inputID)))
                return "Не совпадают коды кнопки";
            if (m.uiThresholdH.GetValueOrDefault()!=0 || m.uiThresholdL.GetValueOrDefault()!=0)
                return "Заданы пороги срабатывания";
            if ((m.mouseGroup!=null && m.outputType!="mouseGroup") ||
                (m.sensitivityGroup!=null && m.outputType!="sensitivityGroup") ||
                (m.profileNavigationGroup!=null && m.outputType!="profileNavigationGroup") ||
                (m.macroGroup!=null && m.outputType!="macroGroup"))
                return "Тип и параметры назначения не совпадают";
            return null;
        }

        internal static string Decode(Mapping m,out int action)
        {
            action=-1;
            if (m.outputType=="mouseGroup")
            {
                var mouse=m.mouseGroup;
                if (mouse==null || String.IsNullOrEmpty(mouse.mouseAssignment)) return "Нет действия мыши";
                int id=Array.IndexOf(MouseActions,mouse.mouseAssignment);
                if (id<0) return "Неизвестное действие мыши";
                var turbo=mouse.turboMode;
                if (id==3 || id==4)
                {
                    // The local tilt action repeats every 20 ms.
                    if (turbo==null || turbo.isTurbo!=true || turbo.keysPerSecond!=50)
                        return "Для наклона поддерживается только 50 повторов в секунду";
                }
                else if (turbo!=null) return "Режим Turbo для этого действия не поддерживается";
                action=id;
            }
            else if (m.outputType=="profileNavigationGroup")
            {
                if (m.profileNavigationGroup==null || m.profileNavigationGroup.profileNavigationAssignment!="CycleUp")
                    return "Неизвестный режим смены профиля";
                action=10;
            }
            else if (m.outputType=="sensitivityGroup")
            {
                var sensitivity=m.sensitivityGroup;
                if (sensitivity==null) return "Нет параметров чувствительности";
                if (sensitivity.sensitivityAssignment=="DPI_CycleUp") action=6;
                else if (sensitivity.sensitivityAssignment=="DPI_Clutch")
                {
                    if (!sensitivity.x.HasValue || !sensitivity.y.HasValue) return "Нет обеих координат DPI";
                    if (sensitivity.independent==true || sensitivity.x!=sensitivity.y)
                        return "Раздельные оси при удержании DPI не подтверждены";
                    action=BasiliskActions.Clutch(sensitivity.x.Value);
                    if (action<0) return "DPI при удержании вне диапазона 100–30 000";
                }
                else return "Неизвестное действие чувствительности";
            }
            else return "Неподдерживаемое действие";
            return null;
        }

        internal static Mapping[] Encode(BasiliskProfile p)
        {
            var defaults=BasiliskProfile.DefaultBindings();
            var result=new List<Mapping>();
            for (int key=1;key<Inputs.Length;key++)
            {
                int id=p.Bindings[key];
                if (id==defaults[key] || p.Local(key)!=null || !BasiliskActions.Valid(id)) continue;
                var m=new Mapping {inputType=InputType(key),inputID=Inputs[key],isHyperShift=false};
                if (id<MouseActions.Length && MouseActions[id]!=null)
                {
                    m.outputType="mouseGroup";
                    m.mouseGroup=new Mouse {mouseAssignment=MouseActions[id]};
                    if (id==3 || id==4) m.mouseGroup.turboMode=new Turbo {isTurbo=true,keysPerSecond=50};
                }
                else if (id==10)
                {
                    m.outputType="profileNavigationGroup";
                    m.profileNavigationGroup=new Navigation {profileNavigationAssignment="CycleUp"};
                }
                else if (id==6 || BasiliskActions.IsClutch(id))
                {
                    m.outputType="sensitivityGroup";
                    if (id==6) m.sensitivityGroup=new Sensitivity {sensitivityAssignment="DPI_CycleUp"};
                    else
                    {
                        int dpi=BasiliskActions.ClutchX(id);
                        if (dpi!=BasiliskActions.ClutchY(id)) continue;
                        m.sensitivityGroup=new Sensitivity {sensitivityAssignment="DPI_Clutch",x=dpi,y=dpi};
                    }
                }
                else continue;
                result.Add(m);
            }
            return result.ToArray();
        }
    }
}
