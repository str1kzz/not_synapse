using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Management;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace BarracudaOverlay
{
    internal static class BasiliskLocalActions
    {
        internal static void Validate(string kind, string value)
        {
            if (kind==BasiliskDpiWheel.Kind)
            {
                if (!BasiliskDpiWheel.Valid(value)) throw new ArgumentException("Выберите шаг DPI.");
                return;
            }
            if (kind=="profile")
            {
                if (!BasiliskLocalBinding.ProfileCommand(value))
                    throw new ArgumentException("Выберите действие с профилем на ПК.");
                return;
            }
            if (kind=="text") { Literal(value); return; }
            if (kind=="tool" && (BasiliskMicrophone.Supports(value) || IsBrightness(value) || BasiliskChroma.IsCommand(value))) return;
            if (kind=="app" || BasiliskLocalLaunch.Supports(kind) || (kind=="tool" && !IsZoom(value))) ProgramStart(kind,value);
            else Plan(kind,value);
        }

        internal static void Run(string kind,string value,CancellationToken token,Func<int,BasiliskMicrophone.IVolume> open,
            Action checkTrigger=null,Action<Input[]> onHold=null)
        {
            token.ThrowIfCancellationRequested();
            if (kind=="profile")
                throw new InvalidOperationException("Сменить профиль можно только через диспетчер действий на ПК.");
            if (kind=="tool" && BasiliskMicrophone.Supports(value))
            {
                BasiliskMicrophone.Apply(value,token,open);
                return;
            }
            if (kind=="tool" && IsBrightness(value))
            {
                SetDisplayBrightness(value=="brightness-up",token);
                return;
            }
            if (kind=="app" || BasiliskLocalLaunch.Supports(kind) || (kind=="tool" && !IsZoom(value)))
            {
                bool elevated;
                using (var user=WindowsIdentity.GetCurrent())
                    elevated=new WindowsPrincipal(user).IsInRole(WindowsBuiltInRole.Administrator);
                Launch(kind,value,token,checkTrigger,elevated,start=>{ using (Process.Start(start)) { } });
                return;
            }

            if (kind=="text") value=Literal(value);
            IntPtr target=GetForegroundWindow();
            Action check=delegate {
                token.ThrowIfCancellationRequested();
                if (checkTrigger!=null) checkTrigger();
                if (GetAsyncKeyState((int)Keys.Escape)<0)
                    throw new OperationCanceledException("Ввод остановлен клавишей Esc.");
                if (target==IntPtr.Zero || target!=GetForegroundWindow())
                    throw new OperationCanceledException("Активное окно изменилось. Ввод остановлен.");
            };
            if (kind=="text" && value.IndexOf('\n')>=0)
            {
                InsertLines(target,value,delegate {
                    check();
                    if (HeldModifier()) throw new OperationCanceledException("Отпустите модификаторы перед вставкой текста.");
                },new TextField());
                return;
            }
            var steps=Plan(kind,value);
            // Do not mix the physical trigger chord into the first typed character.
            var time=Stopwatch.StartNew();
            if (kind=="text")
                while (HeldModifier() && time.ElapsedMilliseconds<1000) { check(); Thread.Sleep(10); }
            bool mouseHeld=false;
            Action checkPointer=delegate {
                // Mouse events go to the pointer, not necessarily the foreground window.
                Point position;
                if (!GetCursorPos(out position) || GetAncestor(WindowFromPoint(position),2)!=target)
                    throw new OperationCanceledException("Указатель за пределами активного окна.");
                check();
                if (HeldModifier()) throw new OperationCanceledException("Отпустите Ctrl, Alt, Shift и Win перед вводом.");
            };
            Execute(steps,events=>SendInput((uint)events.Length,events,Marshal.SizeOf(typeof(Input))),
                delegate(int ms) {
                    check();
                    if (ms==0 && kind=="macro")
                        WaitForModifiers(check,HeldModifier,()=>time.ElapsedMilliseconds,Thread.Sleep);
                    else if (ms==0 && HeldModifier())
                        throw new OperationCanceledException("Отпустите Ctrl, Alt, Shift и Win перед вводом.");
                    if (ms>0) WaitDuration(ms,mouseHeld ? checkPointer : check,()=>time.ElapsedMilliseconds,Thread.Sleep);
                },checkPointer,key=>GetAsyncKeyState((int)key)<0,pressed=>{
                    mouseHeld=pressed!=null && pressed[0].IsMouse;
                    if (onHold!=null) onHold(pressed);
                });
        }

        // Only the direct text action accepts LF or CRLF. The macro TEXT
        // command and its keyboard plan remain strictly single-line.
        internal static string Literal(string value)
        {
            const string error="Введите до 1000 символов. Допустимы переносы строк, но не табуляция и управляющие знаки.";
            if (String.IsNullOrEmpty(value) || value.Length>2000) throw new ArgumentException(error);
            value=value.Replace("\r\n","\n");
            int count=0;
            bool content=false;
            for (int i=0;i<value.Length;i++)
            {
                char c=value[i];
                if (++count>1000) throw new ArgumentException(error);
                if (c=='\n') continue;
                if (Char.IsControl(c) || c=='\u2028' || c=='\u2029' ||
                    (c>='\u202a' && c<='\u202e') || (c>='\u2066' && c<='\u2069') ||
                    (Char.IsSurrogate(c) && !Char.IsSurrogatePair(value,i))) throw new ArgumentException(error);
                if (Char.IsHighSurrogate(c)) i++;
                content=true;
            }
            if (!content) throw new ArgumentException("Введите текст помимо переносов строк.");
            return value.Replace("\n","\r\n");
        }

        private const string UnsupportedField="Для вставки нескольких строк выберите доступное многострочное поле Windows Edit или RichEdit.";

        internal static void InsertLines(IntPtr window,string value,Action check,TextField field)
        {
            value=Literal(value);
            check();
            IntPtr target=field.Focused(window);
            if (target==IntPtr.Zero || !field.Writable(target)) throw new InvalidOperationException(UnsupportedField);
            field.CheckCapacity(target,value.Length);
            check();
            if (field.Focused(window)!=target || !field.Writable(target))
                throw new OperationCanceledException("Фокус ввода изменился.");
            check();
            // A single insertion supports undo without clipboard access or
            // Enter key events. A timed-out message must never be replayed.
            field.Replace(target,value);
        }

        internal class TextField
        {
            private const uint TimeoutFlags=0x01|0x02|0x20; // BLOCK, ABORTIFHUNG, ERRORONEXIT
            private const uint ReplaceSelection=0xc2;

            internal virtual IntPtr Focused(IntPtr window)
            {
                uint pid,focusPid;
                uint thread=GetWindowThreadProcessId(window,out pid);
                var info=new GuiThreadInfo { Size=(uint)Marshal.SizeOf(typeof(GuiThreadInfo)) };
                if (thread==0 || !GetGUIThreadInfo(thread,ref info) || info.Active!=window ||
                    info.Focus==IntPtr.Zero || (info.Flags&0x1e)!=0 || !IsWindowVisible(info.Focus) ||
                    GetAncestor(info.Focus,2)!=window || GetWindowThreadProcessId(info.Focus,out focusPid)!=thread ||
                    pid!=focusPid) return IntPtr.Zero;
                return info.Focus;
            }

            internal virtual bool Writable(IntPtr field)
            {
                var name=new StringBuilder(128);
                if (!IsWindowUnicode(field) || !IsWindowEnabled(field) || GetClassName(field,name,name.Capacity)==0)
                    return false;
                string kind=name.ToString();
                if (!String.Equals(kind,"Edit",StringComparison.OrdinalIgnoreCase) &&
                    !String.Equals(kind,"RichEdit20W",StringComparison.OrdinalIgnoreCase) &&
                    !String.Equals(kind,"RichEdit50W",StringComparison.OrdinalIgnoreCase) &&
                    !String.Equals(kind,"RichEditD2DPT",StringComparison.OrdinalIgnoreCase)) return false;
                int style=GetWindowLong(field,-16);
                // Require ES_MULTILINE. Exclude password, read-only, numeric and case-converting controls.
                return (style&4)!=0 && (style&(0x20|0x800|0x2000|0x08|0x10))==0;
            }

            internal virtual void CheckCapacity(IntPtr field,int length)
            {
                if (Query(field,0xd2)!=0) throw new InvalidOperationException(UnsupportedField); // EM_GETPASSWORDCHAR
                long limit=Query(field,0xd5); // EM_GETLIMITTEXT
                long used=Query(field,0x0e); // WM_GETTEXTLENGTH, never read the field's contents
                uint range=unchecked((uint)Query(field,0xb0)); // EM_GETSEL
                if (limit<=0 || used<0 || range==uint.MaxValue) throw new InvalidOperationException(UnsupportedField);
                if ((range>>16)!=(range&65535))
                    throw new InvalidOperationException("Снимите выделение и поставьте курсор в место вставки.");
                if (used+length>limit)
                    throw new InvalidOperationException("В поле недостаточно места для всего текста.");
            }

            private static long Query(IntPtr field,uint message)
            {
                IntPtr value;
                if (SendMessageTimeout(field,message,IntPtr.Zero,null,TimeoutFlags,250,out value)==IntPtr.Zero)
                    throw new InvalidOperationException("Не удалось проверить поле Windows. Вставка отменена.");
                return value.ToInt64();
            }

            internal virtual void Replace(IntPtr field,string value)
            {
                IntPtr ignored;
                if (SendMessageTimeout(field,ReplaceSelection,new IntPtr(1),value,TimeoutFlags,500,out ignored)==IntPtr.Zero)
                    throw new InvalidOperationException("Окно не подтвердило вставку. Проверьте текст перед повтором.");
            }

            [StructLayout(LayoutKind.Sequential)]
            private struct GuiThreadInfo
            {
                internal uint Size,Flags;
                internal IntPtr Active,Focus,Capture,MenuOwner,MoveSize,Caret;
                internal int Left,Top,Right,Bottom;
            }

            [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr handle,out uint pid);
            [DllImport("user32.dll")] private static extern bool GetGUIThreadInfo(uint thread,ref GuiThreadInfo info);
            [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr handle);
            [DllImport("user32.dll")] private static extern bool IsWindowEnabled(IntPtr handle);
            [DllImport("user32.dll")] private static extern bool IsWindowUnicode(IntPtr handle);
            [DllImport("user32.dll",CharSet=CharSet.Unicode)] private static extern int GetClassName(
                IntPtr field,StringBuilder name,int length);
            [DllImport("user32.dll",CharSet=CharSet.Unicode)] private static extern int GetWindowLong(IntPtr field,int index);
            [DllImport("user32.dll",CharSet=CharSet.Unicode)] private static extern IntPtr SendMessageTimeout(
                IntPtr field,uint message,IntPtr parameter,string input,uint flags,uint timeout,out IntPtr result);
        }

        // Account for scheduler latency instead of adding it to every sleep slice.
        internal static void WaitDuration(int ms,Action check,Func<long> milliseconds,Action<int> sleep)
        {
            long end=milliseconds()+ms,remaining;
            while ((remaining=end-milliseconds())>0)
            {
                sleep((int)Math.Min(remaining,10));
                check();
            }
        }

        // A second hotkey may arrive during a macro. Pause before the next
        // chord so physical modifiers cannot be combined with generated keys.
        internal static void WaitForModifiers(Action check,Func<bool> held,Func<long> milliseconds,Action<int> sleep)
        {
            long start=milliseconds();
            while (held())
            {
                if (milliseconds()-start>=5000) throw new OperationCanceledException();
                sleep(10);
                check();
                if (milliseconds()-start>5000) throw new OperationCanceledException();
            }
        }

        private static bool HeldModifier()
        {
            return GetAsyncKeyState((int)Keys.ControlKey)<0 || GetAsyncKeyState((int)Keys.Menu)<0 ||
                GetAsyncKeyState((int)Keys.ShiftKey)<0 || GetAsyncKeyState((int)Keys.LWin)<0 ||
                GetAsyncKeyState((int)Keys.RWin)<0;
        }

        private static bool IsZoom(string value) { return value=="office-zoom-in" || value=="office-zoom-out"; }
        private static bool IsBrightness(string value) { return value=="brightness-up" || value=="brightness-down"; }

        internal static void Launch(string kind,string value,CancellationToken token,Action checkTrigger,
            bool elevated,Action<ProcessStartInfo> start)
        {
            token.ThrowIfCancellationRequested();
            if (elevated) throw new InvalidOperationException("Для запуска программ откройте " + AppBrand.Name + " без прав администратора.");
            var info=ProgramStart(kind,value);
            if (BasiliskLocalLaunch.Supports(kind) && checkTrigger!=null) checkTrigger();
            token.ThrowIfCancellationRequested();
            start(info);
        }

        internal static ProcessStartInfo ProgramStart(string kind,string value)
        {
            if (BasiliskLocalLaunch.Supports(kind)) return BasiliskLocalLaunch.Prepare(kind,value);
            if (kind!="app" && kind!="tool") throw new ArgumentException("Выберите действие запуска.");
            if (kind=="tool" && value=="mail")
                return new ProcessStartInfo("mailto:") { UseShellExecute=true };
            string exe=ResolveProgram(kind,value);
            var start=new ProcessStartInfo(exe) { UseShellExecute=false, WorkingDirectory=Path.GetDirectoryName(exe) };
            if (kind=="tool" && value=="user-folder") start.Arguments="shell:Profile";
            if (kind=="tool" && value=="this-pc") start.Arguments="shell:MyComputerFolder";
            return start;
        }

        private static string ResolveProgram(string kind,string value)
        {
            if (kind=="tool")
            {
                switch (value)
                {
                    case "calc": return Path.Combine(Environment.SystemDirectory,"calc.exe");
                    case "paint": return Path.Combine(Environment.SystemDirectory,"mspaint.exe");
                    case "notepad": return Path.Combine(Environment.SystemDirectory,"notepad.exe");
                    case "snip": return Path.Combine(Environment.SystemDirectory,"SnippingTool.exe");
                    case "user-folder":
                    case "this-pc":
                    case "home": return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows),"explorer.exe");
                    default: throw new ArgumentException("Выберите инструмент Windows из списка.");
                }
            }
            const string error="Выберите существующий локальный файл .exe без кавычек, ссылок и аргументов.";
            if (String.IsNullOrEmpty(value) || value.Length<7 || value[1]!=':' || value[2]!='\\' ||
                !((value[0]>='A' && value[0]<='Z') || (value[0]>='a' && value[0]<='z')) ||
                value.IndexOf(':',2)>=0 || value.IndexOfAny(Path.GetInvalidPathChars())>=0 ||
                !value.EndsWith(".exe",StringComparison.OrdinalIgnoreCase)) throw new ArgumentException(error);
            CheckLocalPath(value,false,error);
            return value;
        }

        internal static void CheckLocalPath(string value,bool directory,string error)
        {
            try
            {
                if (Path.GetFullPath(value)!=value) throw new ArgumentException(error);
                var drive=new DriveInfo(value.Substring(0,3));
                if (drive.DriveType!=DriveType.Fixed && drive.DriveType!=DriveType.Removable)
                    throw new ArgumentException(error);
                string part=drive.Name;
                foreach(string segment in value.Substring(3).Split('\\'))
                {
                    part=Path.Combine(part,segment);
                    if ((File.GetAttributes(part) & FileAttributes.ReparsePoint)!=0) throw new ArgumentException(error);
                }
                if (directory ? !Directory.Exists(value) : !File.Exists(value)) throw new ArgumentException(error);
            }
            catch (Exception ex) { throw new ArgumentException(error,ex); }
        }

        private const string NoBrightness="Windows не предоставила управление яркостью встроенного дисплея через WMI.";

        internal static bool IsInternalDisplay(uint output)
        {
            // D3DKMDT_VIDEO_OUTPUT_TECHNOLOGY: LVDS, embedded DisplayPort, embedded UDI, internal.
            return output==6 || output==11 || output==13 || output==0x80000000;
        }

        private static void SetDisplayBrightness(bool up,CancellationToken token)
        {
            try
            {
                var panels=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                using (var connections=new ManagementObjectSearcher(@"root\WMI",
                    "SELECT * FROM WmiMonitorConnectionParams WHERE Active = TRUE"))
                using (var rows=connections.Get())
                    foreach (ManagementObject row in rows)
                        using (row)
                            if (IsInternalDisplay(unchecked((uint)Convert.ToInt64(row["VideoOutputTechnology"]))))
                                panels.Add((string)row["InstanceName"]);

                if (panels.Count==0) throw new InvalidOperationException(NoBrightness);
                token.ThrowIfCancellationRequested();
                using (var displays=new ManagementObjectSearcher(@"root\WMI",
                    "SELECT * FROM WmiMonitorBrightness WHERE Active = TRUE"))
                using (var rows=displays.Get())
                    foreach (ManagementObject display in rows)
                    using (display)
                    {
                        string name=(string)display["InstanceName"];
                        if (!panels.Contains(name)) continue;
                        using (var methods=new ManagementObjectSearcher(@"root\WMI",
                            "SELECT * FROM WmiMonitorBrightnessMethods WHERE Active = TRUE"))
                        using (var writers=methods.Get())
                            foreach (ManagementObject writer in writers)
                            using (writer)
                            {
                                if (!String.Equals(name,(string)writer["InstanceName"],StringComparison.OrdinalIgnoreCase)) continue;
                                ChangeBrightness(up,token,display["Level"] as byte[],
                                    delegate {
                                        display.Get();
                                        if (!(bool)display["Active"]) throw new InvalidOperationException(NoBrightness);
                                        return (byte)display["CurrentBrightness"];
                                    },level=>{
                                        using (var args=writer.GetMethodParameters("WmiSetBrightness"))
                                        {
                                            args["Timeout"]=0u;
                                            args["Brightness"]=level;
                                            using (var result=writer.InvokeMethod("WmiSetBrightness",args,null))
                                                if (result==null || result["ReturnValue"]==null ||
                                                    Convert.ToUInt32(result["ReturnValue"])!=0)
                                                    throw new InvalidOperationException("WMI отклонила изменение яркости дисплея.");
                                        }
                                    });
                                return;
                            }
                    }
            }
            catch (ManagementException ex) { throw new InvalidOperationException(NoBrightness,ex); }
            catch (COMException ex) { throw new InvalidOperationException(NoBrightness,ex); }
            catch (UnauthorizedAccessException ex) { throw new InvalidOperationException("Нет прав на изменение яркости дисплея.",ex); }
            throw new InvalidOperationException(NoBrightness);
        }

        internal static void ChangeBrightness(bool up,CancellationToken token,byte[] levels,Func<int> read,Action<byte> write)
        {
            token.ThrowIfCancellationRequested();
            if (levels==null || levels.Length<2) throw new InvalidOperationException(NoBrightness);
            int current=read(),target=current+(up ? 5 : -5),best=current;
            if (current<0 || current>100) throw new InvalidOperationException(NoBrightness);
            foreach (byte level in levels)
            {
                if (level>100) throw new InvalidOperationException(NoBrightness);
                if (up ? level<=current : level>=current) continue;
                if (best==current || Math.Abs(target-level)<Math.Abs(target-best)) best=level;
            }
            token.ThrowIfCancellationRequested();
            if (best==current) return;
            write((byte)best);
            if (read()!=best) throw new InvalidOperationException("Дисплей не подтвердил изменение яркости.");
        }

        internal sealed class Step
        {
            internal int Delay,Hold;
            internal Input[] Events;
            // TEXT occupies one editor command but can be interrupted between Unicode scalars.
            internal List<Step> Text;
        }

        private static readonly Dictionary<string,Keys> Special=new Dictionary<string,Keys>(StringComparer.OrdinalIgnoreCase) {
            {"Tab",Keys.Tab},{"Space",Keys.Space},{"Enter",Keys.Enter},{"Backspace",Keys.Back},
            {"Delete",Keys.Delete},{"Insert",Keys.Insert},{"Home",Keys.Home},{"End",Keys.End},
            {"Left",Keys.Left},{"Right",Keys.Right},{"Up",Keys.Up},{"Down",Keys.Down},
            {"PageUp",Keys.PageUp},{"PageDown",Keys.PageDown}
        };

        private static Keys ParseKey(string key)
        {
            Keys result;
            if (Special.TryGetValue(key,out result)) return result;
            if (key.Length==1 && ((key[0]>='A' && key[0]<='Z') || (key[0]>='0' && key[0]<='9')))
                return (Keys)key[0];
            int n;
            if (key.StartsWith("F",StringComparison.Ordinal) &&
                Int32.TryParse(key.Substring(1),NumberStyles.None,CultureInfo.InvariantCulture,out n) &&
                n>=1 && n<=12 && key=="F"+n) return Keys.F1+(n-1);
            throw new ArgumentException("Укажите одну клавишу, например A, F8 или Enter. Esc служит для отмены.");
        }

        private static Input[] Chord(string line)
        {
            string[] parts=line.ToUpperInvariant().Split('+');
            var held=new List<Keys>();
            for(int i=0;i<parts.Length-1;i++)
            {
                Keys key;
                switch(parts[i].Trim())
                {
                    case "CTRL": key=Keys.LControlKey; break;
                    case "SHIFT": key=Keys.LShiftKey; break;
                    case "ALT": key=Keys.LMenu; break;
                    case "WIN": key=Keys.LWin; break;
                    default: throw new ArgumentException("Перед клавишей допускаются Ctrl, Shift, Alt и Win.");
                }
                if (held.Contains(key)) throw new ArgumentException("Модификатор указан дважды.");
                held.Add(key);
            }
            Keys main=ParseKey(parts[parts.Length-1].Trim());
            if (((main>=Keys.F1 && main<=Keys.F12) || main==Keys.D0) && held.Contains(Keys.LControlKey) &&
                held.Contains(Keys.LShiftKey) && held.Contains(Keys.LMenu))
                throw new ArgumentException("Ctrl+Alt+Shift с F1…F12 или 0 зарезервированы.");
            held.Add(main);
            var events=new Input[2*held.Count];
            for(int i=0;i<held.Count;i++)
            {
                Keys key=held[i];
                bool extended=key==Keys.LWin || (key>=Keys.PageUp && key<=Keys.Down) ||
                    key==Keys.Insert || key==Keys.Delete;
                events[i]=new Input((ushort)key,0,extended ? 1u : 0u);
                events[events.Length-1-i]=events[i].Release();
            }
            return events;
        }

        private static Input[] Click(string button)
        {
            uint down,data=0;
            switch (button.Trim().ToUpperInvariant())
            {
                case "LEFT": down=0x02; break;
                case "RIGHT": down=0x08; break;
                case "MIDDLE": down=0x20; break;
                case "X1": down=0x80; data=1; break;
                case "X2": down=0x80; data=2; break;
                default: throw new ArgumentException("Для CLICK выберите LEFT, RIGHT, MIDDLE, X1 или X2.");
            }
            var press=new Input(down,data);
            return new[]{press,press.Release()};
        }

        private static Input[] HoldInputs(string target)
        {
            if (target.StartsWith("CLICK ",StringComparison.OrdinalIgnoreCase)) return Click(target.Substring(6));
            Keys single;
            switch (target.ToUpperInvariant())
            {
                case "CTRL": single=Keys.LControlKey; break;
                case "SHIFT": single=Keys.LShiftKey; break;
                case "ALT": single=Keys.LMenu; break;
                case "WIN": single=Keys.LWin; break;
                default: return Chord(target);
            }
            var press=new Input((ushort)single,0,single==Keys.LWin ? 1u : 0u);
            return new[]{press,press.Release()};
        }

        private static Input[] Wheel(string direction)
        {
            uint flags;
            int delta;
            switch (direction.Trim().ToUpperInvariant())
            {
                case "UP": flags=0x800; delta=120; break;
                case "DOWN": flags=0x800; delta=-120; break;
                case "LEFT": flags=0x1000; delta=-120; break;
                case "RIGHT": flags=0x1000; delta=120; break;
                default: throw new ArgumentException("Для WHEEL выберите UP, DOWN, LEFT или RIGHT.");
            }
            return new[]{new Input(flags,unchecked((uint)delta))};
        }

        internal static List<Step> Plan(string kind,string value)
        {
            var steps=new List<Step>();
            if (kind=="tool" && IsZoom(value))
            {
                var ctrl=new Input((ushort)Keys.LControlKey,0,0);
                var wheel=Wheel(value=="office-zoom-in" ? "UP" : "DOWN");
                steps.Add(new Step { Events=new[]{ctrl,wheel[0],ctrl.Release()} });
                return steps;
            }
            if (kind=="text")
            {
                const string error="Введите до 1000 символов в одну строку без управляющих знаков.";
                if (String.IsNullOrEmpty(value) || value.Length>2000) throw new ArgumentException(error);
                for(int i=0;i<value.Length;i++)
                {
                    char c=value[i];
                    if (steps.Count>=1000 || Char.IsControl(c) || c=='\u2028' || c=='\u2029' ||
                        (Char.IsSurrogate(c) && !Char.IsSurrogatePair(value,i))) throw new ArgumentException(error);
                    var events=new Input[Char.IsHighSurrogate(c) ? 4 : 2];
                    for(int j=0;j<events.Length;j+=2)
                    {
                        events[j]=new Input(0,value[i+j/2],4);
                        events[j+1]=events[j].Release();
                    }
                    steps.Add(new Step { Events=events });
                    if (events.Length==4) i++;
                }
                return steps;
            }
            if (kind!="macro") throw new ArgumentException("Неизвестный вид локального действия.");
            if (String.IsNullOrWhiteSpace(value) || value.Length>4096)
                throw new ArgumentException("Введите макрос до 4096 символов.");
            int total=0, commands=0, characters=0;
            foreach(string raw in value.Replace("\r\n","\n").Split('\n'))
            {
                string line=raw.TrimStart();
                if (line.Length==0) continue;
                if (steps.Count>=64) throw new ArgumentException("В макросе допускается до 64 команд.");
                if (line.StartsWith("DELAY ",StringComparison.OrdinalIgnoreCase))
                {
                    int delay;
                    if (!Int32.TryParse(line.Substring(6).Trim(),NumberStyles.None,CultureInfo.InvariantCulture,out delay) ||
                        delay<1 || delay>2000 || (total+=delay)>10000)
                        throw new ArgumentException("Пауза DELAY от 1 до 2000 мс. Сумма DELAY и HOLD до 10 секунд.");
                    steps.Add(new Step { Delay=delay });
                }
                else
                {
                    if (line.StartsWith("HOLD ",StringComparison.OrdinalIgnoreCase))
                    {
                        string parameters=line.Substring(5).Trim();
                        int space=parameters.IndexOf(' '),duration;
                        if (space<1 || !Int32.TryParse(parameters.Substring(0,space),NumberStyles.None,
                            CultureInfo.InvariantCulture,out duration) || duration<1 || duration>2000)
                            throw new ArgumentException("Укажите HOLD, от 1 до 2000 мс и клавишу или клик. Например, HOLD 350 Ctrl+K.");
                        if ((total+=duration)>10000) throw new ArgumentException("Сумма DELAY и HOLD до 10 секунд.");
                        steps.Add(new Step { Hold=duration,Events=HoldInputs(parameters.Substring(space+1).Trim()) });
                    }
                    else if (line.StartsWith("TEXT ",StringComparison.OrdinalIgnoreCase))
                    {
                        // Everything after the first space is literal, even trailing spaces.
                        var text=Plan("text",line.Substring(5));
                        characters+=text.Count;
                        if (characters>1000) throw new ArgumentException("Суммарно в TEXT допускается до 1000 символов.");
                        steps.Add(new Step { Text=text });
                    }
                    else if (line.StartsWith("CLICK ",StringComparison.OrdinalIgnoreCase))
                        steps.Add(new Step { Events=Click(line.Substring(6)) });
                    else if (line.StartsWith("WHEEL ",StringComparison.OrdinalIgnoreCase))
                        steps.Add(new Step { Events=Wheel(line.Substring(6)) });
                    else steps.Add(new Step { Events=Chord(line) });
                    commands++;
                }
            }
            if (commands==0) throw new ArgumentException("Добавьте хотя бы одну команду ввода в макрос.");
            return steps;
        }

        // Send each complete chord atomically. If only a prefix was accepted, release
        // exactly the keys still down before reporting the failure.
        internal static void Execute(List<Step> steps,Func<Input[],uint> send,Action<int> wait,Action checkPointer=null,
            Func<Keys,bool> isDown=null,Action<Input[]> onHold=null)
        {
            foreach(var step in steps)
            {
                if (step.Text!=null) { Execute(step.Text,send,wait,checkPointer); continue; }
                wait(step.Delay);
                if (step.Events==null) continue;
                if (checkPointer!=null && Array.Exists(step.Events,e=>e.IsMouse)) checkPointer();
                if (step.Hold>0)
                {
                    TimedHold(step,send,wait,isDown,onHold);
                    continue;
                }
                int sent=(int)send(step.Events);
                if (sent==step.Events.Length) continue;
                var pending=new Stack<Input>();
                for(int i=0;i<sent;i++)
                {
                    if (step.Events[i].IsMouse && (step.Events[i].Mouse.Flags&0x1800)!=0) continue;
                    if (step.Events[i].IsRelease) pending.Pop();
                    else pending.Push(step.Events[i].Release());
                }
                if (pending.Count>0 && send(pending.ToArray())!=pending.Count)
                    throw new IOException("Windows прервала ввод. Проверьте отпускание клавиш и кнопок мыши.");
                throw new IOException("Windows не приняла ввод в активном окне.");
            }
        }

        private static Keys ButtonOrKey(Input press)
        {
            if (!press.IsMouse) return (Keys)press.Key.Virtual;
            switch (press.Mouse.Flags)
            {
                case 0x02: return Keys.LButton;
                case 0x08: return Keys.RButton;
                case 0x20: return Keys.MButton;
                default: return press.Mouse.Data==1 ? Keys.XButton1 : Keys.XButton2;
            }
        }

        private static void TimedHold(Step step,Func<Input[],uint> send,Action<int> wait,
            Func<Keys,bool> isDown,Action<Input[]> onHold)
        {
            var down=new Input[step.Events.Length/2];
            Array.Copy(step.Events,down,down.Length);
            if (isDown!=null && Array.Exists(down,e=>isDown(ButtonOrKey(e))))
                throw new OperationCanceledException("Клавиша или кнопка мыши уже нажата.");
            if (onHold!=null) onHold(down);
            // If the sender throws before reporting its count, release the full chord.
            int pressed=down.Length;
            try
            {
                pressed=(int)send(down);
                if (pressed!=down.Length) throw new IOException("Windows не приняла команду HOLD полностью.");
                wait(step.Hold);
            }
            finally
            {
                // No token, focus or pointer guard may prevent key-up.
                try { ReleaseHold(down,pressed,send); }
                finally { if (onHold!=null) onHold(null); }
            }
        }

        private static void ReleaseHold(Input[] down,int pressed,Func<Input[],uint> send)
        {
            if (pressed==0) return;
            var up=new Input[pressed];
            for (int i=0;i<pressed;i++) up[i]=down[pressed-1-i].Release();
            int sent=0;
            try { sent=(int)send(up); }
            catch (Exception) { /* Retry individually, including all modifiers. */ }
            bool failed=false;
            for (int i=sent;i<up.Length;i++)
            {
                try { if (send(new[]{up[i]})!=1) failed=true; }
                catch (Exception) { failed=true; }
            }
            if (failed) throw new IOException("Windows не подтвердила отпускание HOLD. Проверьте клавиши и кнопки мыши.");
        }

        // Native INPUT is sized by its largest union member (MOUSEINPUT).
        [StructLayout(LayoutKind.Sequential)]
        internal struct KeyData
        {
            internal ushort Virtual, Scan;
            internal uint Flags, Time;
            internal UIntPtr Extra;
        }
        [StructLayout(LayoutKind.Sequential)]
        internal struct MouseData
        {
            internal uint X,Y,Data,Flags,Time;
            internal UIntPtr Extra;
        }
        [StructLayout(LayoutKind.Explicit)]
        private struct Payload
        {
            [FieldOffset(0)] internal KeyData Keyboard;
            [FieldOffset(0)] internal MouseData Mouse;
        }
        [StructLayout(LayoutKind.Sequential)]
        internal struct Input
        {
            private uint Type;
            private Payload Data;
            internal KeyData Key { get { return Data.Keyboard; } }
            internal MouseData Mouse { get { return Data.Mouse; } }
            internal bool IsMouse { get { return Type==0; } }
            internal bool IsRelease { get { return IsMouse ? (Mouse.Flags&0x154)!=0 : (Key.Flags&2)!=0; } }
            internal Input(ushort key,ushort scan,uint flags) : this()
            {
                Type=1;
                Data.Keyboard=new KeyData { Virtual=key,Scan=scan,Flags=flags };
            }
            internal Input(uint flags,uint data) : this()
            {
                Type=0;
                Data.Mouse=new MouseData { Flags=flags,Data=data };
            }
            internal Input Release()
            {
                // LEFT, RIGHT, MIDDLE and X all use UP = DOWN << 1. Wheel steps never hold a button.
                return IsMouse ? new Input(Mouse.Flags<<1,Mouse.Data) : new Input(Key.Virtual,Key.Scan,Key.Flags|2u);
            }
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct Point { internal int X,Y; }
        [DllImport("user32.dll")]
        private static extern bool GetCursorPos(out Point point);
        [DllImport("user32.dll")]
        private static extern IntPtr WindowFromPoint(Point point);
        [DllImport("user32.dll")]
        private static extern IntPtr GetAncestor(IntPtr window,uint flags);
        [DllImport("user32.dll")]
        private static extern uint SendInput(uint count,[In] Input[] events,int size);
        [DllImport("user32.dll")]
        private static extern short GetAsyncKeyState(int key);
        [DllImport("user32.dll")]
        private static extern IntPtr GetForegroundWindow();
    }
}
