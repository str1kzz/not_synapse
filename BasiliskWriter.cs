using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using Microsoft.Win32.SafeHandles;

namespace BarracudaOverlay
{
    internal enum MouseSection { Sensor, Buttons, Wheel, Lighting, Power }

    internal static partial class BasiliskCharge
    {
        // Indexed by BasiliskProfile.Buttons and .Actions. Zero is never a writable button ID.
        private static readonly byte[] ButtonIds = { 0, 2, 3, 0x34, 0x35, 0x0e, 0x60, 5, 4, 0x0f, 0x6a, 0x09, 0x0a };
        private static readonly byte[][] ActionBlocks = {
            new byte[] {1,1,1,0,0,0,0}, new byte[] {1,1,2,0,0,0,0}, new byte[] {1,1,3,0,0,0,0},
            new byte[] {14,3,0x68,0,20,0,0}, new byte[] {14,3,0x69,0,20,0,0},
            new byte[] {7,1,4,0,0,0,0}, new byte[] {6,1,6,0,0,0,0},
            new byte[] {1,1,5,0,0,0,0}, new byte[] {1,1,4,0,0,0,0},
            new byte[] {6,5,5,1,144,1,144}, new byte[] {18,1,1,0,0,0,0},
            new byte[] {2,2,1,6,0,0,0}, new byte[] {2,2,1,25,0,0,0},
            new byte[7], new byte[] {6,5,5,3,32,3,32},
            new byte[] {1,1,9,0,0,0,0}, new byte[] {1,1,10,0,0,0,0}, new byte[] {11,1,1,0,0,0,0},
            new byte[] {6,1,1,0,0,0,0}, new byte[] {6,1,2,0,0,0,0}, new byte[] {6,1,7,0,0,0,0},
            Media(0xe9), Media(0xea), Media(0xe2), Media(0xcd), Media(0xb5), Media(0xb6), Media(0xb7)
        };

        private static byte[] Media(byte usage) { return new byte[] {10,2,0,usage,0,0,0}; }

        private static byte[] EncodeAction(int action)
        {
            if (BasiliskActions.IsKeyboard(action))
                return new byte[] {2,2,(byte)((action >> 8) & 15),(byte)(action & 255),0,0,0};
            if (BasiliskActions.IsClutch(action))
            {
                byte[] block = {6,5,5,0,0,0,0};
                PutWord(block,3,BasiliskActions.ClutchX(action));
                PutWord(block,5,BasiliskActions.ClutchY(action));
                return block;
            }
            return ActionBlocks[action];
        }

        private enum WriteScope { Standard, Hypershift, Slot, Copy, MacroLink, MacroUpload }

        private static T WithReceiver<T>(Func<string,QuerySetting,Action<byte,byte,byte[]>,T> apply, WriteScope scope = WriteScope.Standard)
        {
            lock (Channel)
            {
                CheckAccess(CancellationToken.None);
                string[] paths = CandidatePaths(Battery.PresentHidPaths());
                if (paths.Any(p => p.IndexOf("pid_00aa", StringComparison.OrdinalIgnoreCase) >= 0))
                    throw new IOException("Отключите кабель мыши и выберите подключение 2,4 ГГц.");
                string receiver;
                using (SafeFileHandle handle = OpenReceiver(paths,out receiver))
                {
                    QuerySetting get = (type, cmd, size, args) =>
                        ReadSetting(handle, CancellationToken.None, type, cmd, size, args);
                    RequireReceiverMode(get);
                    return apply(receiver,get, (type, cmd, payload) =>
                    {
                        byte[] ack = ExchangeSetting(handle, CancellationToken.None, type, cmd, payload.Length, payload, scope);
                        if (ack == null || !ack.SequenceEqual(payload))
                            throw new IOException(String.Format("Мышь не подтвердила команду {0:X2}/{1:X2}.",type,cmd));
                    });
                }
            }
        }

        // A missing GET is transient on some reconnects. A nonzero mode is
        // definitive and must never be polled until it changes.
        internal static void RequireReceiverMode(QuerySetting get)
        {
            var mode=SlotReader(get,CancellationToken.None)(0,0x84,2);
            if (mode==null)
                throw new IOException("Мышь не отвечает. Проверьте режим 2,4 ГГц и подвигайте мышью.");
            if (mode.Length!=2 || mode[0]!=0 || mode[1]!=0)
                throw new IOException("Закройте ПО Razer и проверьте режим мыши.");
        }

        private static SafeFileHandle OpenReceiver(string[] paths,out string receiver)
        {
            receiver = null;
            SafeFileHandle found = null;
            try
            {
                foreach (string path in paths)
                {
                    SafeFileHandle handle = Battery.OpenHid(path);
                    try
                    {
                        Battery.HidAttributes a;
                        if (handle.IsInvalid || !Battery.ReadAttributes(handle, out a) ||
                            !Matches(a, Battery.ReadCaps(handle))) continue;
                        if (a.ProductId != Wireless || a.VersionNumber != 0x0100)
                            throw new IOException("Запись доступна для приёмника 1532:00AB ревизии 0100.");
                        if (found != null) throw new IOException("Оставьте один приёмник Basilisk.");
                        found = handle;
                        receiver = path;
                    }
                    finally { if (handle != found) handle.Dispose(); }
                }
                if (found == null) throw new IOException("Подключите приёмник Basilisk V3 Pro и разбудите мышь.");
                return found;
            }
            catch
            {
                if (found != null) found.Dispose();
                throw;
            }
        }

        private static void CheckSlot(QuerySetting get, byte slot)
        {
            var active = get(5, 0x84, 0);
            if (active == null || active.Length!=1 || active[0] != slot)
                throw new IOException("Не удалось подтвердить активный слот мыши.");
        }

        internal static bool ValidControlWrite(byte type, byte command, byte[] b)
        {
            if (b==null) return false;
            if (type == 11) return BasiliskCalibration.ValidWrite(command,b);
            if (type == 0) return command == 5 && b.Length == 1 && (b[0] == 1 || b[0] == 2 || b[0] == 8);
            if (type == 7)
            {
                // 00AB rev 0100, Synapse 4.0.896: 30% = 4D, 50% = 80, 100% = FF.
                if (command == 1) return b.Length == 1 && b[0] >= 12;
                if (command != 3 || b.Length != 2) return false;
                int seconds = Word(b,0);
                return seconds >= 60 && seconds <= 900 && seconds % 60 == 0;
            }
            if (b.Length < 2 || b[0] < 1 || b[0] > 5) return false;
            if (type == 2)
            {
                if (command == 12) return b.Length == 10 && Array.IndexOf(ButtonIds,b[1]) > 0 &&
                    b[2] == 0 && DecodeAction(b) >= 0;
                return (command == 20 || command == 22 || command == 23) && b.Length == 2 && b[1] <= 1;
            }
            if (type != 4) return false;
            if (command == 5) return b.Length == 7 && BasiliskProfile.ValidDpi(Word(b,1)) &&
                BasiliskProfile.ValidDpi(Word(b,3)) && Word(b,5) == 0;
            if (command != 6 || b.Length != 38) return false;
            var stages = new BasiliskSnapshot { Slot = b[0] };
            ReadStages(stages,b);
            return stages.X != null;
        }

        private sealed class Setting
        {
            internal byte Type, Command;
            internal byte[] Before, Target;
            internal bool Changed { get { return !Before.SequenceEqual(Target); } }

            // Global controls have no bank. For banked controls compare both the assigned
            // profile and the effective state. Keep the original payload for exact rollback.
            internal byte[] Read(QuerySetting get,bool verifyLive=true)
            {
                bool banked = Type == 2 || Type == 4;
                byte[] args = banked ? Target.Take(Command == 12 ? 3 : 1).ToArray() : new byte[0];
                byte[] value = get(Type,(byte)(Command | 128),Target.Length,args);
                // After a Hypershift edit, normal GET also carries marker 1. Check both banks
                // and the other selector before constructing a normal-layer SET or rollback.
                if (Type==2 && Command==12 && value!=null && value.Length==10 && value[2]==1)
                {
                    int key=Array.IndexOf(ButtonIds,args[1]);
                    if (key<1 || value[0]!=args[0] || value[1]!=args[1])
                        throw new IOException("Изменился слот или номер кнопки.");
                    var pair=ReadLayerPair(args[0],key,get,CancellationToken.None);
                    if (!value.Skip(1).SequenceEqual(pair.NormalReport.Skip(1)))
                        throw new IOException("Обычный слой изменился. Прочитайте назначения заново.");
                    value=(byte[])value.Clone();
                    value[2]=0;
                    if (!ValidControlWrite(Type,Command,value))
                        throw new IOException("Назначение защищено от изменения. Проверьте Hypershift.");
                    return value;
                }
                if (Type==2 && Command==12 && value!=null && value.Length==10 &&
                    value.Take(3).SequenceEqual(args) && DecodeAction(value)<0)
                    throw new IOException("Назначение выбранной кнопки не поддерживается (02/0C). Оно останется без изменений.");
                if (value == null || value.Length!=Target.Length || !value.Take(args.Length).SequenceEqual(args) ||
                    !ValidControlWrite(Type,Command,value))
                    throw new IOException(String.Format("Не удалось прочитать или распознать параметр {0:X2}/{1:X2}.",Type,Command));
                if (banked && verifyLive)
                {
                    args[0] = 0;
                    byte[] live = get(Type,(byte)(Command | 128),Target.Length,args);
                    if (live == null || live.Length!=value.Length || live[0] != 0 || !value.Skip(1).SequenceEqual(live.Skip(1)))
                        throw new IOException("Текущие параметры мыши отличаются от выбранного слота.");
                }
                return value;
            }
        }

        private static void PutWord(byte[] bytes, int index, int number)
        {
            bytes[index] = (byte)(number >> 8);
            bytes[index+1] = (byte)number;
        }

        private static byte[] EncodeStages(byte[] original, BasiliskProfile p)
        {
            var result = new byte[38];
            int keep = Math.Min(original[2],p.X.Length);
            Array.Copy(original,result,3+keep*7);
            result[2] = (byte)p.X.Length;
            var used = new HashSet<byte>();
            for (int i=0; i<p.X.Length; ++i)
            {
                int row = 3+i*7;
                if (i >= keep)
                {
                    byte id = 1;
                    while (used.Contains(id)) id++;
                    result[row] = id;
                }
                used.Add(result[row]);
                if (i == p.Stage) result[1] = result[row];
                // 0100 stores a third word per stage. Preserve independent values.
                if (i >= keep || Word(original,row+5) == Word(original,row+1))
                    PutWord(result,row+5,p.X[i]);
                PutWord(result,row+1,p.X[i]);
                PutWord(result,row+3,p.Y[i]);
            }
            return result;
        }

        internal static byte SetControls(BasiliskProfiles data, MouseSection section, int key,
            QuerySetting get, Action<byte,byte,byte[]> write)
        {
            byte slot;
            var plan=PrepareControls(data,section,key,get,out slot);
            return CommitControls(section,slot,plan,get,write);
        }

        private static List<Setting> PrepareControls(BasiliskProfiles data,MouseSection section,int key,
            QuerySetting get,out byte slot)
        {
            if (!data.Valid()) throw new ArgumentException("Проверьте значения в профиле мыши.");
            var p = data.Current;
            slot = ReadInventory(get).Active;
            if (slot == 0) throw new IOException("Не удалось определить активный слот мыши.");
            var plan = new List<Setting>();
            Func<byte,byte,byte[],Setting> add = (type,cmd,target) => {
                var field = new Setting { Type=type, Command=cmd, Target=target };
                field.Before = field.Read(get);
                plan.Add(field);
                return field;
            };
            switch (section)
            {
                case MouseSection.Sensor:
                    var table = new byte[38];
                    table[0] = slot;
                    var stages = add(4,6,table);
                    if (stages.Before.Skip(3+7*stages.Before[2]).Any(value=>value!=0))
                        throw new IOException("За пределами ступеней DPI есть неизвестные данные. Запись отменена.");
                    stages.Target = EncodeStages(stages.Before,p);
                    byte[] scalar = {slot,0,0,0,0,0,0};
                    PutWord(scalar,1,p.X[p.Stage]);
                    PutWord(scalar,3,p.Y[p.Stage]);
                    add(4,5,scalar);
                    add(0,5,new byte[] {(byte)(1000/data.Rate)});
                    break;
                case MouseSection.Buttons:
                    if (key <= 0 || key >= ButtonIds.Length) throw new ArgumentException("Выберите кнопку, кроме левой.");
                    var button = add(2,12,new byte[] {slot,ButtonIds[key],0}.Concat(EncodeAction(p.Bindings[key])).ToArray());
                    if (DecodeAction(button.Before) == p.Bindings[key]) button.Target = button.Before;
                    break;
                case MouseSection.Wheel:
                    if (p.FreeSpin && p.Smart) throw new ArgumentException("Для Smart-Reel выберите режим с отсечками.");
                    // Disable Smart-Reel before entering free spin. Enable it only after returning to tactile mode.
                    if (!p.Smart) add(2,23,new byte[] {slot,0});
                    add(2,20,new byte[] {slot,(byte)(p.FreeSpin ? 1 : 0)});
                    if (p.Smart) add(2,23,new byte[] {slot,1});
                    add(2,22,new byte[] {slot,(byte)(p.Acceleration ? 1 : 0)});
                    if (plan.Where(f=>f.Command==20 || f.Command==23).All(f=>f.Before[1]==1))
                        throw new IOException("Одновременно включены свободная прокрутка и Smart-Reel. Проверьте режим колеса.");
                    break;
                case MouseSection.Power:
                    var low = add(7,1,new byte[] {(byte)((data.Threshold*255+50)/100)});
                    if ((low.Before[0]*100+127)/255 == data.Threshold) low.Target = low.Before;
                    // A shorter timeout can send an idle mouse straight to sleep.
                    byte[] sleep = new byte[2];
                    PutWord(sleep,0,data.Minutes*60);
                    add(7,3,sleep);
                    break;
                default: throw new ArgumentOutOfRangeException("section");
            }
            if (plan.Any(f => !ValidControlWrite(f.Type,f.Command,f.Target)))
                throw new IOException("Проверьте параметры записи.");
            CheckSlot(get,slot);
            return plan;
        }

        private static byte CommitControls(MouseSection section,byte slot,List<Setting> plan,
            QuerySetting get,Action<byte,byte,byte[]> write)
        {
            if (!plan.Any(f => f.Changed)) return slot;
            var sent = new List<Setting>();
            bool staged=section==MouseSection.Wheel || section==MouseSection.Power;
            try
            {
                foreach (var f in plan.Where(f => f.Changed))
                {
                    // A selector ACK cannot prove the other wheel mode is off.
                    // Check pending fields too before issuing a dependent SET.
                    if (staged && sent.Count>0) VerifyControls(get,slot,plan,sent);
                    sent.Add(f);
                    write(f.Type,f.Command,f.Target);
                }
                VerifyControls(get,slot,plan,sent);
            }
            catch (IOException error)
            {
                // A table write can also update the scalar. Restore the table first and scalar last.
                // On power rollback keep the sleep timer last, just as on apply.
                if (section!=MouseSection.Power) sent.Reverse();
                if (section == MouseSection.Sensor && plan[0].Changed)
                {
                    sent.Remove(plan[1]);
                    sent.Add(plan[1]);
                }
                try
                {
                    foreach (var f in sent)
                    {
                        if (staged)
                        {
                            // A lost ACK can mean no change, and the live wheel
                            // may lag the stored value. Only undo our exact SET.
                            if (!f.Read(get,false).SequenceEqual(f.Target)) continue;
                            if (section==MouseSection.Wheel && f.Before[1]==1 && (f.Command==20 || f.Command==23))
                            {
                                var other=plan.Single(p=>p.Command==(f.Command==20 ? 23 : 20));
                                if (other.Read(get)[1]!=0) continue;
                            }
                            CheckSlot(get,slot);
                        }
                        try { write(f.Type,f.Command,f.Before); }
                        catch (IOException) { /* Verify actual state even after a lost response. */ }
                    }
                    VerifyControls(get,slot,plan,null);
                }
                catch (IOException)
                {
                    throw new IOException(error.Message+" Восстановление не подтверждено. Проверьте раздел и слот "+slot+".",error);
                }
                throw new IOException(error.Message+" Исходные параметры восстановлены.",error);
            }
            return slot;
        }

        private static void VerifyControls(QuerySetting get,byte slot,List<Setting> plan,List<Setting> sent)
        {
            foreach (var f in plan)
                if (!f.Read(get).SequenceEqual(sent!=null && sent.Contains(f) ? f.Target : f.Before))
                    throw new IOException(String.Format("Не совпало значение {0:X2}/{1:X2}.",f.Type,f.Command));
            CheckSlot(get,slot);
        }
    }
}
