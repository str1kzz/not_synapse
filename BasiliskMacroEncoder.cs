using System;
using System.Collections.Generic;
using System.IO;
using System.Windows.Forms;

namespace BarracudaOverlay
{
    // Compile the editor's existing plan without sending input or translating literal text through a layout.
    internal static class BasiliskMacroEncoder
    {
        internal const int Limit=2048;
        private const byte Make=1,Break=2,Buttons=8,Wheel=10,Delay8=17,Delay16=18;

        internal static byte[] Encode(BasiliskProfiles draft,int index,out int eventCount)
        {
            eventCount=0;
            var library=draft==null ? null : draft.MacroLibrary;
            var steps=BasiliskProfiles.MacroPlan(library,index);

            var output=new Sequence();
            foreach (var step in steps)
            {
                if (step.Text!=null)
                    throw new IOException("TEXT работает только на ПК. Мышь не поддерживает ввод произвольного текста.");
                if (step.Delay>0) output.Pause(step.Delay);
                if (step.Events==null) continue;
                for (int i=0;i<step.Events.Length;i++)
                {
                    // HOLD presses the entire chord, waits once, then releases it in reverse order.
                    if (step.Hold>0 && i==step.Events.Length/2) output.Pause(step.Hold);
                    output.Append(step.Events[i]);
                }
            }
            var data=output.Bytes.ToArray();
            if (!Valid(data,output.Count))
                throw new IOException("Проверьте команды и отпускание всех клавиш и кнопок мыши.");
            eventCount=output.Count;
            return data;
        }

        private sealed class Sequence
        {
            internal readonly List<byte> Bytes=new List<byte>();
            internal int Count;

            private void Add(byte code,int value)
            {
                Bytes.Add(code);
                if (code==Delay16) Bytes.Add((byte)(value>>8));
                Bytes.Add((byte)(value&255));
                if (Bytes.Count>Limit) throw new IOException("Размер макроса превышает 2048 байт.");
                Count++;
            }

            internal void Pause(int ms)
            {
                if (ms<1 || ms>65535) throw new IOException("Недопустимая длительность паузы.");
                Add(ms<=255 ? Delay8 : Delay16,ms);
            }

            internal void Append(BasiliskLocalActions.Input input)
            {
                if (!input.IsMouse)
                {
                    var key=input.Key;
                    int usage=Usage((Keys)key.Virtual);
                    if (usage<0 || key.Scan!=0 || (key.Flags&~3u)!=0)
                        throw new IOException("Эту клавишу нельзя перенести в память мыши.");
                    Add(input.IsRelease ? Break : Make,usage);
                    return;
                }
                var mouse=input.Mouse;
                if (mouse.Flags==0x1000)
                    throw new IOException("Горизонтальная прокрутка WHEEL LEFT и WHEEL RIGHT доступна только на ПК.");
                if (mouse.Flags==0x800 && (mouse.Data==120 || mouse.Data==unchecked((uint)-120)))
                {
                    Add(Wheel,mouse.Data==120 ? 1 : 255);
                    return;
                }
                byte bit;
                switch (input.IsRelease ? mouse.Flags>>1 : mouse.Flags)
                {
                    case 0x02: bit=1; break;
                    case 0x08: bit=2; break;
                    case 0x20: bit=4; break;
                    case 0x80:
                        if (mouse.Data!=1 && mouse.Data!=2) throw new IOException("Неизвестная боковая кнопка.");
                        bit=mouse.Data==1 ? (byte)8 : (byte)16;
                        break;
                    default: throw new IOException("Эту команду мыши нельзя перенести в её память.");
                }
                Add(Buttons,input.IsRelease ? 0 : bit);
            }
        }

        private static int Usage(Keys key)
        {
            switch (key)
            {
                case Keys.LControlKey: return 0xe0;
                case Keys.LShiftKey: return 0xe1;
                case Keys.LMenu: return 0xe2;
                case Keys.LWin: return 0xe3;
                default: return BasiliskActions.Usage(key);
            }
        }

        private static bool SupportedKey(byte usage)
        {
            // The local macro grammar includes letters, digits, Enter, Backspace, Tab,
            // Space, F1–F12 and the navigation block. Esc is reserved for cancellation.
            return usage>=4 && usage<=40 || usage>=42 && usage<=44 || usage>=58 && usage<=69 ||
                usage>=73 && usage<=82 || usage>=0xe0 && usage<=0xe3;
        }

        internal static bool Valid(byte[] data,int count)
        {
            if (data==null || data.Length>Limit || count<1 || count>data.Length/2) return false;
            var keys=new HashSet<byte>();
            bool pressed=false,hasInput=false;
            int events=0;
            for (int i=0;i<data.Length;)
            {
                if (i+2>data.Length || ++events>count) return false;
                byte code=data[i++],value=data[i++];
                switch (code)
                {
                    case Make:
                        if (!SupportedKey(value) || !keys.Add(value)) return false;
                        hasInput=true;
                        break;
                    case Break:
                        if (!keys.Remove(value)) return false;
                        break;
                    case Buttons:
                        // CLICK and HOLD CLICK each produce one press and a neutral state.
                        if (value!=0 && value!=1 && value!=2 && value!=4 && value!=8 && value!=16) return false;
                        if (pressed==(value!=0)) return false;
                        pressed=value!=0;
                        hasInput=true;
                        break;
                    case Wheel:
                        if (value!=1 && value!=255) return false;
                        hasInput=true;
                        break;
                    case Delay8:
                        if (value==0) return false;
                        break;
                    case Delay16:
                        if (value==0 || i>=data.Length) return false;
                        i++;
                        break;
                    default: return false;
                }
            }
            return events==count && hasInput && keys.Count==0 && !pressed;
        }
    }
}
