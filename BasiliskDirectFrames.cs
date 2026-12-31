using System;
using System.IO;
using System.Linq;
using System.Threading;
using Microsoft.Win32.SafeHandles;

namespace BarracudaOverlay
{
    internal static partial class BasiliskCharge
    {
        // 00AB/0100 wireless mouse. The wire order is logo, wheel, then 11 rim LEDs.
        // This is a fixed-size volatile RGB row, separate from slot effect and level writes.
        internal static byte[] FrameReport(int[] grid)
        {
            if (grid==null || grid.Length!=BasiliskChromaFrames.Rows*BasiliskChromaFrames.Columns)
                throw new ArgumentException("Ожидалась матрица подсветки Basilisk.");
            var packet=new byte[FeatureLength];
            packet[2]=0x1c;
            packet[6]=0x47;
            packet[7]=0x0f;
            packet[8]=3;
            packet[13]=12;
            for (int i=0;i<13;i++)
            {
                int led=i==0 ? BasiliskChromaFrames.LogoLed : i==1 ? BasiliskChromaFrames.WheelLed : i-2;
                int rgb=grid[BasiliskChromaFrames.LedCell(led)];
                if (rgb<0 || rgb>0xffffff) throw new ArgumentOutOfRangeException("grid");
                packet[14+3*i]=(byte)(rgb>>16);
                packet[15+3*i]=(byte)(rgb>>8);
                packet[16+3*i]=(byte)rgb;
            }
            packet[89]=Checksum(packet);
            return packet;
        }

        // Only a recognised slot snapshot can produce the release message. The normal
        // settings writer keeps its original restrictions and never receives this packet.
        private static byte[] ReleaseReport(byte[] saved)
        {
            if (!ValidLightingWrite(2,saved)) throw new IOException("Эффект в слоте не распознан.");
            var packet=new byte[FeatureLength];
            packet[2]=0x1c;
            packet[6]=12;
            packet[7]=0x0f;
            packet[8]=2;
            Array.Copy(saved,1,packet,10,saved.Length-1);
            packet[89]=Checksum(packet);
            return packet;
        }

        internal static bool FrameAck(byte[] request,byte[] response)
        {
            return response!=null && response.Length==FeatureLength && response[0]==0 && response[1]==2 &&
                response[89]==Checksum(response) && response.Skip(2).SequenceEqual(request.Skip(2));
        }

        private static void SendTemporary(SafeFileHandle h,byte[] packet)
        {
            CheckAccess(CancellationToken.None);
            if (!HidD_SetFeature(h,packet,packet.Length)) throw new IOException("Приёмник не принял кадр.");
            var reply=new byte[FeatureLength];
            // Never resend an unacknowledged operation. Only poll the response.
            for (int i=0;i<4;i++)
            {
                Thread.Sleep(i==0 ? 14 : 16);
                if (!HidD_GetFeature(h,reply,reply.Length)) break;
                if (FrameAck(packet,reply)) return;
                if (reply[1]!=1 || reply[2]!=packet[2] || reply[7]!=15 ||
                    reply[8]!=packet[8] || reply[89]!=Checksum(reply)) break;
            }
            throw new IOException("Нет подтверждения временной подсветки Basilisk.");
        }

        internal sealed class FrameState
        {
            private readonly string path;
            internal readonly byte Slot;
            private readonly System.Collections.Generic.List<byte[]> original;

            internal FrameState(string path,QuerySetting get)
            {
                this.path=path;
                Slot=ReadInventory(get).Active;
                if (Slot==0) throw new IOException("Не выбран слот Basilisk.");
                original=ReadLights(get,Slot,Slot,true);
                VerifyLights(get,Slot,original,true);
                if (!original.Any(x=>x.Length==3 && x[2]>0))
                    throw new IOException("Яркость всех зон равна нулю. Сначала включите подсветку слота.");
            }

            internal void Validate(string current,QuerySetting get)
            {
                if (!String.Equals(path,current,StringComparison.OrdinalIgnoreCase))
                    throw new IOException("Приёмник Basilisk изменился.");
                CheckSlot(get,Slot);
                if (ReadLights(get,Slot,Slot,true).Where((b,i)=>!b.SequenceEqual(original[i])).Any())
                    throw new IOException("Подсветка слота изменилась. Возврат остановлен.");
            }

            private bool Temporary(QuerySetting get,int index)
            {
                byte zone=LightingZones[index];
                var effect=get(15,0x82,12,0,zone);
                var level=get(15,0x84,3,0,zone);
                var expected=original[index*2];
                if (effect==null || effect.Length!=12 || effect[0]!=0 || effect[1]!=zone ||
                    level==null || !level.SequenceEqual(new byte[]{0,zone,original[index*2+1][2]}) ||
                    !effect.Skip(3).SequenceEqual(ReleaseReport(expected).Skip(12).Take(9)) ||
                    (effect[2]!=8 && effect[2]!=expected[2]))
                    throw new IOException("Подсветка изменилась вне приложения. Проверьте активный профиль.");
                return effect[2]==8;
            }

            internal void Restore(string current,QuerySetting get,Action<byte[]> send)
            {
                Validate(current,get);
                var pending=Enumerable.Range(0,3).Where(i=>Temporary(get,i)).ToArray();
                foreach(int i in pending)
                {
                    CheckSlot(get,Slot);
                    if (!Temporary(get,i)) continue;
                    try { send(ReleaseReport(original[i*2])); }
                    catch(IOException) { if (Temporary(get,i)) throw; }
                }
                VerifyLights(get,Slot,original,true);
            }
        }

        // All stream operations share Channel with the battery reader and settings.
        // Never hold the lock between frames. The handle is bound to the checked receiver.
        internal sealed class DirectFrames : IBasiliskFrames
        {
            internal sealed class SlotChange : IOException { }
            private static DirectFrames current;
            private bool releasedForSwitch;

            // Both callers hold Channel through the subsequent selector and readback.
            // Restore the old bank while it is still active, then reopen on the next frame.
            internal static bool ReleaseForSwitch()
            {
                var stream=current;
                if (stream==null) return false;
                stream.Dispose();
                stream.releasedForSwitch=true;
                return true;
            }

            private SafeFileHandle handle;
            private readonly FrameState state;
            private bool sent;
            private int zone;
            private static FrameState interrupted;

            internal DirectFrames()
            {
                state=WithReceiver((path,source,unused)=>{
                    if (current!=null) throw new IOException("Приёмник уже занят живым эффектом.");
                    var get=SlotReader(source,CancellationToken.None);
                    if (interrupted!=null)
                    {
                        var old=interrupted;
                        try
                        {
                            using(var previous=Battery.OpenHid(path))
                                old.Restore(path,get,p=>SendTemporary(previous,p));
                            interrupted=null;
                        }
                        catch(IOException)
                        {
                            // A different slot or receiver must never inherit the old colours.
                            // Only proceed if the new slot and all three live zones agree.
                            var fresh=new FrameState(path,get);
                            interrupted=null;
                            return Open(path,fresh);
                        }
                    }
                    return Open(path,new FrameState(path,get));
                });
            }

            private FrameState Open(string path,FrameState baseline)
            {
                handle=Battery.OpenHid(path);
                if (handle.IsInvalid) { handle.Dispose(); throw new IOException("Приёмник отключён."); }
                current=this;
                return baseline;
            }

            public void Put(int[] colors)
            {
                var packet=FrameReport(colors);
                lock (Channel)
                {
                    if (releasedForSwitch) throw new SlotChange();
                    if (handle==null) throw new ObjectDisposedException("DirectFrames");
                    // A hardware button can change banks between two frames.
                    CheckSlot(Read,state.Slot);
                    sent=true;
                    SendTemporary(handle,packet);
                }
            }

            private byte[] Read(byte type,byte command,int size,params byte[] args)
            {
                return ReadSetting(handle,CancellationToken.None,type,command,size,args);
            }

            public void Heartbeat()
            {
                lock (Channel)
                {
                    if (releasedForSwitch) throw new SlotChange();
                    if (handle==null) throw new ObjectDisposedException("DirectFrames");
                    if (CandidatePaths(Battery.PresentHidPaths()).Any(p=>p.IndexOf("pid_00aa",StringComparison.OrdinalIgnoreCase)>=0))
                        throw new IOException("Отключите кабель для работы эффектов через приёмник.");
                    CheckSlot(Read,state.Slot);
                    byte id=LightingZones[zone++%3];
                    var live=Read(15,0x82,12,0,id);
                    if (live==null || live.Length!=12 || live[0]!=0 || live[1]!=id || live[2]!=8)
                        throw new IOException("Мышь вышла из режима временной подсветки.");
                }
            }

            public void Dispose()
            {
                lock(Channel)
                {
                    if (handle==null) return;
                    current=null;
                    handle.Dispose();
                    handle=null;
                    if (!sent) return;
                    interrupted=state;
                    WithReceiver((path,source,unused)=>{
                        using(var h=Battery.OpenHid(path))
                            state.Restore(path,SlotReader(source,CancellationToken.None),p=>SendTemporary(h,p));
                        return true;
                    });
                    interrupted=null;
                }
            }
        }
    }
}
