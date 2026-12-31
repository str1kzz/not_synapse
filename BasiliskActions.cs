using System;
using System.Linq;
using System.Windows.Forms;

namespace BarracudaOverlay
{
    // Fixed IDs stay compatible with the original 0..14 assignments. The tag is local to JSON.
    internal static class BasiliskActions
    {
        // KeyTag | (left Ctrl/Shift/Alt/GUI mask << 8) | HID usage, or DpiTag | DPI.
        // Two unequal axes use bit 30 and two 15-bit fields. Equal axes keep their original IDs.
        private const int KeyTag = 0x10000, DpiTag = 0x20000, SplitTag = 0x40000000;
        internal static readonly int[][] Groups = {
            new[] {0,1,2,17,7,8,15,16,3,4,5,10,13},
            new[] {11,12},
            new[] {18,19,6,20,9,14},
            new[] {21,22,23,24,25,26,27}
        };

        // USB Keyboard/Keypad page. The ID is the physical key, independent of the Windows layout.
        internal static readonly string[] KeyNames = (
            "A B C D E F G H I J K L M N O P Q R S T U V W X Y Z " +
            "1 2 3 4 5 6 7 8 9 0 Enter Esc Backspace Tab Пробел - = [ ] \\ # ; ' \u0060 , . / CapsLock " +
            "F1 F2 F3 F4 F5 F6 F7 F8 F9 F10 F11 F12 PrintScreen ScrollLock Pause " +
            "Insert Home PageUp Delete End PageDown Вправо Влево Вниз Вверх NumLock " +
            "Num/ Num* Num- Num+ NumEnter Num1 Num2 Num3 Num4 Num5 Num6 Num7 Num8 Num9 Num0 Num. " +
            "ISO\\ Меню").Split(' ');

        internal static int Keyboard(int modifiers, int usage)
        {
            if (modifiers < 0 || modifiers > 15 || usage < 4 ||
                (usage >= 4 + KeyNames.Length && (usage < 0x68 || usage > 0x73))) return -1;
            if (modifiers == 1 && usage == 6) return 11;
            if (modifiers == 1 && usage == 25) return 12;
            return KeyTag | (modifiers << 8) | usage;
        }

        internal static int Clutch(int dpi)
        {
            if (!BasiliskProfile.ValidDpi(dpi)) return -1;
            return dpi == 400 ? 9 : dpi == 800 ? 14 : DpiTag | dpi;
        }

        internal static int Clutch(int x,int y)
        {
            if (x==y) return Clutch(x);
            if (!BasiliskProfile.ValidDpi(x) || !BasiliskProfile.ValidDpi(y)) return -1;
            return SplitTag | (x << 15) | y;
        }

        private static bool IsSplit(int id) { return id >= SplitTag; }
        internal static int ClutchX(int id)
        {
            if (IsSplit(id)) return (id >> 15) & 0x7fff;
            return id==9 ? 400 : id==14 ? 800 : id & 0xffff;
        }
        internal static int ClutchY(int id) { return IsSplit(id) ? id & 0x7fff : ClutchX(id); }

        internal static bool IsKeyboard(int id) { return (id >> 16) == 1; }
        internal static bool IsClutch(int id) { return id==9 || id==14 || (id >> 16)==2 || IsSplit(id); }
        internal static bool Valid(int id)
        {
            if (IsKeyboard(id)) return Keyboard((id >> 8) & 255,id & 255) == id;
            if (IsClutch(id)) return Clutch(ClutchX(id),ClutchY(id)) == id;
            return id >= 0 && id < BasiliskProfile.Actions.Length;
        }

        internal static string Name(int id)
        {
            if (IsClutch(id)) return "Удержание " + ClutchX(id) + (IsSplit(id) ? "×"+ClutchY(id) : "") + " DPI";
            if (!IsKeyboard(id)) return BasiliskProfile.Actions[id];
            int mask = id >> 8;
            return ((mask & 1) != 0 ? "Ctrl+" : "") + ((mask & 2) != 0 ? "Shift+" : "") +
                ((mask & 4) != 0 ? "Alt+" : "") + ((mask & 8) != 0 ? "Win+" : "") +
                ((id & 255)>=0x68 ? "F"+((id & 255)-0x68+13) : KeyNames[(id & 255)-4]);
        }

        internal static int Group(int id)
        {
            if (IsKeyboard(id)) return 1;
            if (IsClutch(id)) return 2;
            return Array.FindIndex(Groups, g => g.Contains(id));
        }

        private static readonly Keys[] Special = {
            Keys.Enter,Keys.Escape,Keys.Back,Keys.Tab,Keys.Space,Keys.OemMinus,Keys.Oemplus,
            Keys.OemOpenBrackets,Keys.OemCloseBrackets,Keys.OemPipe,Keys.None,Keys.OemSemicolon,
            Keys.OemQuotes,Keys.Oemtilde,Keys.Oemcomma,Keys.OemPeriod,Keys.OemQuestion,Keys.CapsLock
        };
        private static readonly Keys[] Extended = {
            Keys.PrintScreen,Keys.Scroll,Keys.Pause,Keys.Insert,Keys.Home,Keys.PageUp,Keys.Delete,
            Keys.End,Keys.PageDown,Keys.Right,Keys.Left,Keys.Down,Keys.Up,Keys.NumLock,Keys.Divide,
            Keys.Multiply,Keys.Subtract,Keys.Add,Keys.None,Keys.NumPad1,Keys.NumPad2,Keys.NumPad3,
            Keys.NumPad4,Keys.NumPad5,Keys.NumPad6,Keys.NumPad7,Keys.NumPad8,Keys.NumPad9,Keys.NumPad0,
            Keys.Decimal,Keys.Oem102,Keys.Apps
        };

        internal static int Usage(Keys key)
        {
            if (key >= Keys.A && key <= Keys.Z) return 4 + (key - Keys.A);
            if (key >= Keys.D1 && key <= Keys.D9) return 30 + (key - Keys.D1);
            if (key == Keys.D0) return 39;
            if (key >= Keys.F1 && key <= Keys.F12) return 58 + (key - Keys.F1);
            if (key >= Keys.F13 && key <= Keys.F24) return 0x68 + (key - Keys.F13);
            if (key == Keys.None) return -1;
            int index = Array.IndexOf(Special,key);
            if (index >= 0) return 40 + index;
            index = Array.IndexOf(Extended,key);
            return index < 0 ? -1 : 70 + index;
        }
    }
}
