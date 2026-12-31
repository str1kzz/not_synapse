using System;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Threading;
using System.Threading.Tasks;

namespace BarracudaOverlay
{
    // One point in time. Null means "not observed", never an instruction to reset a field.
    [DataContract]
    internal sealed class HeadsetSnapshot
    {
        [DataMember(IsRequired=true)] internal string Format = "Barracuda-X-Chroma/1532-0574/1";
        [DataMember(IsRequired=true)] internal long UtcTicks = DateTime.UtcNow.Ticks;
        [DataMember(IsRequired=true)] internal bool Synapse;
        [DataMember(IsRequired=true)] internal int Receivers;
        [DataMember] internal int? Output, Input, Charge, Timer, Preset, MonitorLevel, Brightness, Route, Chroma;
        [DataMember] internal bool? OutputMuted, InputMuted, ButtonMuted, Charging, Monitor, Connected;
        [DataMember] internal bool LastKnown, Direct;
        [DataMember] internal int[] Curve;
        // The Razer log records the slider even when the light or timer is off.
        // Keep percentages separate from the 0..15 device scale.
#pragma warning disable 0649 // Filled by DataContractJsonSerializer on comparison only.
        [DataMember(EmitDefaultValue=false)] internal bool FromLog;
        [DataMember(EmitDefaultValue=false)] internal int? SavedBrightness, SavedDelay, SideTonePercent, EffectId, Direction;
        [DataMember(EmitDefaultValue=false)] internal bool? LightEnabled, ScreenOff, IdleEnabled;
        [DataMember(EmitDefaultValue=false)] internal int? IdleMinutes;
        [DataMember(EmitDefaultValue=false)] internal int[] StoredCustom;
#pragma warning restore 0649
        [IgnoreDataMember] internal string Warning;
        [IgnoreDataMember] internal DateTime? LastContactUtc;
        // Compared only within this process. Never include machine IDs in a portable file.
        [IgnoreDataMember] internal string InputId, OutputId, Receiver;

        internal string Time { get { return new DateTime(UtcTicks,DateTimeKind.Utc).ToLocalTime().ToString("dd.MM.yyyy  HH:mm:ss"); } }

        internal static HeadsetSnapshot Observe(BatteryStatus status, bool? mute)
        {
            var result = new HeadsetSnapshot { Synapse=Battery.SynapseRunning(), Receivers=Battery.ReceiverCount() };
            if (result.Receivers==1 && status!=null && !status.AmbiguousSource)
            {
                if (status.Link!=HeadsetLink.Unknown) result.Connected=status.Link==HeadsetLink.Connected;
                if (result.Connected!=false)
                {
                    result.Charge=status.Percent;
                    result.LastKnown=status.IsLastKnown && status.Percent.HasValue;
                    if (result.Synapse && result.Connected==null) result.LastContactUtc=status.LastContactUtc;
                    if (status.Percent.HasValue && !result.LastKnown && status.ChargingKnown) result.Charging=status.Charging;
                    result.ButtonMuted=mute;
                }
            }
            try
            {
                using(var audio=new BarracudaAudio())
                {
                    var pair=audio.Read(false);
                    result.InputId=pair.Input.Id; result.OutputId=pair.Output.Id;
                    if(pair.Input.Id!=null) { result.Input=pair.Input.Level; result.InputMuted=pair.Input.Muted; }
                    if(pair.Output.Id!=null) { result.Output=pair.Output.Level; result.OutputMuted=pair.Output.Muted; }
                }
            }
            catch(System.Runtime.InteropServices.COMException) { result.Warning="Windows не предоставила уровни звука."; }
            return result;
        }

        internal HeadsetSnapshot OverviewWith(BatteryStatus reading)
        {
            if(reading==null) return this;
            var view=(HeadsetSnapshot)MemberwiseClone();
            view.Receivers=reading.ReceiverMissing?0:reading.AmbiguousSource?2:
                reading.PassiveHeadset || reading.Link!=HeadsetLink.Unknown?1:Receivers;
            view.Synapse=reading.PassiveHeadset;
            view.Connected=view.Receivers!=1 || reading.Link==HeadsetLink.Unknown
                ? (bool?)null : reading.Link==HeadsetLink.Connected;
            view.Charge=view.Receivers==1 && view.Connected!=false?reading.Percent:null;
            view.LastKnown=view.Charge.HasValue && reading.IsLastKnown;
            view.LastContactUtc=view.Synapse && view.Receivers==1 && view.Connected==null ? reading.LastContactUtc : null;
            view.Charging=view.Charge.HasValue && !view.LastKnown && reading.ChargingKnown?(bool?)reading.Charging:null;
            if(view.Connected!=true || view.Synapse || Receivers!=1)
            {
                view.Direct=false;
                view.Preset=view.Timer=view.Brightness=null;
            }
            if(Connected!=view.Connected || Synapse!=view.Synapse || Receivers!=view.Receivers) view.Warning=null;
            return view;
        }

        // No SET callback is available here, including when a Custom curve is inactive.
        internal bool ReadDevice(Func<byte,int?> read, Func<int[]> curve, Func<bool> current)
        {
            if(Synapse || Receivers!=1 || !current() || read(Battery.LinkProperty)!=1) return false;
            Func<byte,int?> get=key=>current()?read(key):null;
            int? preset=get(0x13);
            if(ValidPreset(preset)) Preset=preset;
            if(Preset==255 && current())
            {
                var values=curve();
                if(ValidCurve(values)) Curve=values;
            }
            Timer=(int?)HeadsetAutoOff.Decode(get(0x2c));
            Monitor=Flag(get(0x18));
            MonitorLevel=Range(get(0x19),HeadsetMicrophone.MaximumMonitorLevel);
            Chroma=Range(get(0x40),255);
            Brightness=Range(get(0x41),100);
            Route=Range(get(0x43),1);
            Charge=Range(get(Battery.LevelProperty),100);
            Charging=Flag(get(Battery.ChargingProperty));
            LastKnown=false;
            if (get(Battery.LinkProperty)!=1 || !current()) return false;
            Direct=true;
            Connected=true;
            return true;
        }

        static int? Range(int? n,int max) {return n>=0 && n<=max?n:null;}
        static bool? Flag(int? n) {return n==0 || n==1?(bool?)(n==1):null;}
        static bool ValidPreset(int? n) {return n==7 || n==8 || n==9 || n==255;}
        static bool ValidCurve(int[] values)
        {
            return values!=null && values.Length==10 && values.All(v=>v>=-12 && v<=12);
        }

        internal void Save(string path)
        {
            string temp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
            try
            {
                using(var stream=new FileStream(temp,FileMode.CreateNew,FileAccess.Write))
                    new DataContractJsonSerializer(typeof(HeadsetSnapshot)).WriteObject(stream,this);
                Load(temp);
                if(File.Exists(path)) File.Replace(temp,path,null);
                else File.Move(temp,path);
            }
            finally { if(File.Exists(temp)) File.Delete(temp); }
        }

        internal static HeadsetSnapshot Load(string path)
        {
            HeadsetSnapshot value;
            using(var file=File.OpenRead(path))
            {
                if(file.Length>16384) throw new InvalidDataException("Слишком большой файл снимка.");
                value=(HeadsetSnapshot)new DataContractJsonSerializer(typeof(HeadsetSnapshot)).ReadObject(file);
            }
            Validate(value);
            return value;
        }

        internal static void Validate(HeadsetSnapshot value)
        {
            if(value==null || value.Format!=new HeadsetSnapshot().Format ||
                value.UtcTicks<=0 || value.UtcTicks>DateTime.MaxValue.Ticks ||
                value.Receivers<0 || value.Receivers>255 ||
                value.Output!=Range(value.Output,100) || value.Input!=Range(value.Input,100) ||
                value.Charge!=Range(value.Charge,100) || value.Brightness!=Range(value.Brightness,100) ||
                value.Route!=Range(value.Route,1) || value.Chroma!=Range(value.Chroma,255) ||
                value.MonitorLevel!=Range(value.MonitorLevel,HeadsetMicrophone.MaximumMonitorLevel) ||
                value.Timer.HasValue && !HeadsetAutoOff.Decode(value.Timer).HasValue ||
                value.Preset.HasValue && !ValidPreset(value.Preset) ||
                value.Curve!=null && (value.Preset!=255 || !ValidCurve(value.Curve)) ||
                value.SavedBrightness!=Range(value.SavedBrightness,100) || value.SideTonePercent!=Range(value.SideTonePercent,100) ||
                value.SavedDelay.HasValue && !HeadsetAutoOff.Decode(value.SavedDelay).HasValue ||
                value.EffectId!=Range(value.EffectId,255) || value.Direction!=Range(value.Direction,255) ||
                value.IdleMinutes!=Range(value.IdleMinutes,1440) || value.StoredCustom!=null && !ValidCurve(value.StoredCustom) ||
                value.FromLog && (!value.Synapse || value.Direct) ||
                value.Direct && (value.Synapse || value.Receivers!=1 || value.Connected!=true))
                throw new InvalidDataException("Нужен снимок Barracuda X Chroma версии 1.");
        }

        internal string Notice
        {
            get
            {
                if(Warning!=null) return Warning;
                if(Receivers==0) return "Приёмник не найден. Подключите USB-приёмник Barracuda.";
                if(Receivers>1) return "Подключено несколько приёмников. Оставьте один для чтения.";
                if(Connected==false) return "Нет радиосвязи. Включите гарнитуру в режиме 2,4 ГГц.";
                if(Synapse && Connected==null && (LastContactUtc.HasValue || LastKnown))
                    return "Synapse управляет приёмником. Для свежего замера закройте Synapse или дождитесь сообщения гарнитуры.";
                if(Synapse) return Connected==true
                    ? "Synapse открыт. Заряд обновляется автоматически. Для чтения всех настроек закройте Synapse."
                    : "Synapse управляет приёмником. Статус обновится автоматически, когда гарнитура передаст данные.";
                if(!Direct) return "Нажмите «Обновить», чтобы прочитать параметры гарнитуры без изменения настроек.";
                return "Прочитано через USB. Прочерк означает, что значение не получено.";
            }
        }
    }

    // Only the existing single USB reader may service a snapshot.
    internal sealed class HeadsetSnapshotQueue
    {
        private TaskCompletionSource<HeadsetSnapshot> pending;
        private int hold;
        internal bool Holding { get { return Volatile.Read(ref hold)!=0; } }

        internal async Task<HeadsetSnapshot> AfterExit(Func<Task<SynapseCloseResult>> close,
            Func<Task<HeadsetSnapshot>> read)
        {
            // Hold the normal watcher before requesting exit, including the gap while
            // Core Audio is enumerated and before the first direct request is queued.
            Interlocked.Increment(ref hold);
            try
            {
                var result=await close();
                if(!result.Success) throw new InvalidOperationException(result.Title+" · "+result.Detail);
                return await read();
            }
            finally { Interlocked.Decrement(ref hold); }
        }

        internal async Task<HeadsetSnapshot> Capture(BatteryStatus status, bool? muted, CancellationToken token)
        {
            var data=await Task.Run(()=>HeadsetSnapshot.Observe(status,muted),token);
            if(data.Synapse || data.Receivers!=1 || token.IsCancellationRequested) return data;
            var request=new TaskCompletionSource<HeadsetSnapshot>();
            if(Interlocked.CompareExchange(ref pending,request,null)!=null)
                throw new InvalidOperationException("Уже идёт чтение гарнитуры.");
            try
            {
                var done=await Task.WhenAny(request.Task,Task.Delay(16000,token));
                var device=done==request.Task?await request.Task:null;
                if(device==null)
                {
                    var fallback=await Task.Run(()=>HeadsetSnapshot.Observe(null,null),token);
                    if(!fallback.Synapse && fallback.Receivers==1)
                        fallback.Warning="Гарнитура не ответила. Проверьте связь и обновите снимок.";
                    return fallback;
                }
                device.Input=data.Input; device.Output=data.Output;
                device.InputId=data.InputId; device.OutputId=data.OutputId;
                device.InputMuted=data.InputMuted; device.OutputMuted=data.OutputMuted;
                device.Warning=data.Warning;
                return device;
            }
            finally { Interlocked.CompareExchange(ref pending,null,request); }
        }

        internal bool Process(Func<HeadsetSnapshot> read)
        {
            var request=Interlocked.Exchange(ref pending,null);
            if(request==null) return false;
            HeadsetSnapshot result=null;
            try { result=read(); }
            finally { request.TrySetResult(result); }
            return true;
        }
    }
}
