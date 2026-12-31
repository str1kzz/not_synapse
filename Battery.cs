using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32.SafeHandles;

namespace BarracudaOverlay
{
    internal enum HeadsetLink { Unknown, Disconnected, Connected }

    internal sealed class BatteryStatus
    {
        public readonly int? Percent;
        public readonly bool Charging;
        internal bool ChargingKnown = true;
        public readonly string Detail;
        public readonly HeadsetLink Link;
        public readonly int? RemainingMinutes;
        internal bool ForecastCharging { get; private set; }
        internal bool ForecastIsFallback { get; private set; }
        public readonly bool IsLastKnown;
        internal DateTime? LastContactUtc;
        public bool ExternalPower { get; internal set; }
        internal bool AmbiguousSource;
        internal bool PassiveHeadset, ReceiverMissing;
        public bool CanEstimate
        {
            get
            {
                return Link==HeadsetLink.Connected && Percent>=0 && Percent<=100 && ChargingKnown &&
                    !IsLastKnown && !AmbiguousSource && (!ExternalPower || Charging);
            }
        }

        public BatteryStatus(int? percent, bool charging, string detail, HeadsetLink link = HeadsetLink.Unknown,
            int? remainingMinutes = null, bool isLastKnown = false)
        {
            Percent = percent;
            Charging = charging;
            Detail = detail;
            Link = link;
            RemainingMinutes = remainingMinutes;
            ForecastCharging = charging;
            IsLastKnown = isLastKnown;
        }

        public BatteryStatus WithRemainingMinutes(int? minutes,bool? forecastCharging=null,bool fallback=false)
        {
            bool direction=forecastCharging??Charging;
            return minutes==RemainingMinutes && direction==ForecastCharging && fallback==ForecastIsFallback ? this :
                new BatteryStatus(Percent, Charging, Detail, Link, minutes, IsLastKnown) {
                ChargingKnown=this.ChargingKnown, ExternalPower=this.ExternalPower, AmbiguousSource=this.AmbiguousSource,
                PassiveHeadset=this.PassiveHeadset, ReceiverMissing=this.ReceiverMissing, LastContactUtc=this.LastContactUtc,
                ForecastCharging=direction, ForecastIsFallback=fallback
            };
        }
    }

    internal static class Battery
    {
        private const string ReceiverId = "vid_1532&pid_0574";
        private const ushort StatusUsagePage = 0xff14;
        private const int ReportSize = 64;
        internal const byte LinkProperty = 0x20;
        internal const byte LevelProperty = 0x21;
        internal const byte ChargingProperty = 0x2a;
        private const byte AutoOffProperty = 0x2c;
        private const byte SetAutoOffProperty = 0xac;
        private const byte EqPresetProperty = 0x13;
        private const byte EqCurveProperty = 0x15;
        private const byte SetEqPresetProperty = 0x93;
        private const byte SetEqCurveProperty = 0x95;
        private const int SynapseCheckMilliseconds = 2000;
        private const int DirectLinkCheckMilliseconds = 1000;
        private const int DirectBatteryCheckMilliseconds = 15000;
        private static readonly string[] SynapseProcessNames = {
            "RazerAppEngine", "Razer Synapse 3", "Razer Synapse Service", "Razer Synapse Service Process"
        };

        public static void Watch(IProgress<BatteryStatus> progress, HeadsetEqualizer equalizer, HeadsetAutoOff autoOff,
            HeadsetMicrophone microphone, CancellationToken cancellation, LightingControl lighting,
            HeadsetSnapshotQueue snapshots=null, BatteryForecast forecast=null)
        {
            HeadsetChargeHistory history = null;
            while (!cancellation.IsCancellationRequested)
            {
                try
                {
                    bool singleReceiver;
                    string path = FindReceiver(out singleReceiver);
                    if (path == null)
                    {
                        lighting.ReportBrightness(null);
                        lighting.Report("USB-приёмник Barracuda не найден.");
                        microphone.ReceiverUnavailable();
                        if (history != null && (history.Percent.HasValue || history.ConfirmedDisconnect || history.LastContactUtc.HasValue))
                            history.Remember(null, DateTime.UtcNow);
                        progress.Report(new BatteryStatus(null, false, "USB-приёмник Barracuda X Chroma не найден") { ReceiverMissing=true });
                    }
                    else
                    {
                        if (history == null || !history.IsFor(path))
                        {
                            microphone.ReceiverUnavailable();
                            history = new HeadsetChargeHistory(path);
                        }
                        if (SynapseRunning())
                        {
                            lighting.YieldToSynapse();
                            WatchIncoming(path, progress, cancellation, history, singleReceiver, forecast, microphone);
                            if (!cancellation.IsCancellationRequested && !SynapseRunning())
                                continue;
                        }
                        else
                        {
                            if (!singleReceiver)
                            {
                                lighting.ReportBrightness(null);
                                lighting.Report("Обнаружено несколько USB-приёмников Barracuda.");
                            }
                            try { WatchDirect(path, progress, cancellation, history, forecast, equalizer, autoOff, microphone, singleReceiver, lighting, snapshots); }
                            finally { autoOff.DiscardPending(); microphone.ReceiverUnavailable(); }
                            if (!cancellation.IsCancellationRequested && SynapseRunning())
                                continue;
                        }
                    }
                }
                catch (IOException)
                {
                    progress.Report(new BatteryStatus(null, false, "Ожидание USB-приёмника"));
                }
                catch (Win32Exception)
                {
                    progress.Report(new BatteryStatus(null, false, "USB-приёмник недоступен"));
                }
                catch (UnauthorizedAccessException)
                {
                    progress.Report(new BatteryStatus(null, false, "Нет доступа к USB-приёмнику"));
                }
                finally
                {
                    // This includes transitions to and from Synapse and cancellation during an open stream.
                    if (forecast!=null) forecast.Pause();
                }
                microphone.ReceiverUnavailable();
                cancellation.WaitHandle.WaitOne(SynapseCheckMilliseconds);
            }
        }

        internal static int ReceiverCount()
        {
            bool single;
            return FindReceiver(out single)==null ? 0 : single ? 1 : 2;
        }

        internal static string FindReceiver(out bool singleReceiver)
        {
            string receiver = null;
            singleReceiver = false;
            foreach (string path in PresentHidPaths())
            {
                if (path.IndexOf(ReceiverId, StringComparison.OrdinalIgnoreCase) < 0)
                    continue;

                using (SafeFileHandle info = OpenHid(path))
                {
                    if (info.IsInvalid)
                        continue;

                    HidCaps caps = ReadCaps(info);
                    HidAttributes attributes;
                    if (caps.UsagePage == StatusUsagePage && caps.Usage == 0x0001 &&
                        caps.OutputLength == ReportSize && caps.InputLength == ReportSize &&
                        ReadAttributes(info, out attributes) && attributes.VendorId == 0x1532 && attributes.ProductId == 0x0574)
                    {
                        if (receiver != null)
                        {
                            singleReceiver = false;
                            break;
                        }
                        receiver = path;
                        singleReceiver = true;
                    }
                }
            }
            return receiver;
        }

        private static void WatchIncoming(string path, IProgress<BatteryStatus> progress, CancellationToken cancellation,
            HeadsetChargeHistory history, bool singleReceiver, BatteryForecast forecast, HeadsetMicrophone microphone)
        {
            using (SafeFileHandle handle = OpenHid(path, FileAccess.Read))
            {
                if (handle.IsInvalid)
                {
                    progress.Report(new BatteryStatus(null, false, "USB-приёмник недоступен для чтения · Synapse"));
                    return;
                }

                using (var stream = new FileStream(handle, FileAccess.Read, 1, true))
                {
                    // Recover the previous contact separately from live radio and charging state.
                    if (singleReceiver) history.RestoreFromSynapse(cancellation);
                    var state = singleReceiver ? new HeadsetReports(history.Percent, history.ConfirmedDisconnect, history.LastContactUtc)
                                               : new HeadsetReports(null, false);
                    if (!cancellation.IsCancellationRequested)
                    {
                        var initial=state.Status;
                        initial.PassiveHeadset=true;
                        initial.AmbiguousSource=!singleReceiver;
                        progress.Report(initial);
                    }
                    var lastCheck = Stopwatch.StartNew();
                    byte[] report = new byte[ReportSize];
                    while (!cancellation.IsCancellationRequested)
                    {
                        if (lastCheck.ElapsedMilliseconds >= SynapseCheckMilliseconds)
                        {
                            if (!SynapseRunning())
                                return;
                            lastCheck.Restart();
                        }

                        Task<int> read = stream.ReadAsync(report, 0, report.Length);
                        if (!WaitForIo(read, handle, SynapseCheckMilliseconds, cancellation))
                            continue;
                        if (read.Result == 0)
                            break;
                        byte property, value;
                        if (!DecodeReport(report, read.Result, true, out property, out value))
                            continue;
                        if (property == HeadsetMicrophone.MuteProperty)
                        {
                            if (!singleReceiver || state.Status.Link == HeadsetLink.Disconnected) continue;
                            microphone.ReportMute(value == 1);
                            // Only a new hardware notification can resolve an unknown radio link.
                            if (state.Status.Link != HeadsetLink.Unknown || !IsCurrentReceiver(path,handle)) continue;
                        }
                        if (property == LinkProperty && value == 0)
                            microphone.ReceiverUnavailable();
                        BatteryStatus reading = state.Accept(property, value);
                        if (reading != null)
                        {
                            if (singleReceiver)
                            {
                                if (property == LevelProperty || (property == LinkProperty && value == 0))
                                    history.Remember(reading.Percent, DateTime.UtcNow, reading.Link == HeadsetLink.Disconnected);
                                else if (!reading.Percent.HasValue && reading.Link == HeadsetLink.Connected &&
                                    (property == LinkProperty || property == HeadsetMicrophone.MuteProperty))
                                    history.Remember(null, DateTime.UtcNow, contactWithoutLevel:true);
                            }
                            if (cancellation.IsCancellationRequested) return;
                            reading.PassiveHeadset=true;
                            reading.AmbiguousSource=!singleReceiver || (reading.CanEstimate && !IsCurrentReceiver(path,handle));
                            var update=state.Measure(forecast,reading,path,property);
                            if (update!=null) progress.Report(update);
                        }
                    }
                    if (!cancellation.IsCancellationRequested)
                        progress.Report(new BatteryStatus(null, false, "Связь с USB-приёмником прервана"));
                }
            }
        }

        internal static Process[] SynapseProcesses()
        {
            var processes = new System.Collections.Generic.List<Process>();
            foreach (string name in SynapseProcessNames)
                processes.AddRange(Process.GetProcessesByName(name));
            return processes.ToArray();
        }

        internal static bool SynapseRunning()
        {
            Process[] processes = Process.GetProcesses();
            try
            {
                foreach (Process process in processes)
                {
                    string processName = process.ProcessName;
                    foreach (string synapseName in SynapseProcessNames)
                    {
                        if (String.Equals(processName, synapseName, StringComparison.OrdinalIgnoreCase))
                            return true;
                    }
                }
                return false;
            }
            finally
            {
                foreach (Process process in processes)
                    process.Dispose();
            }
        }

        private static void WatchDirect(string path, IProgress<BatteryStatus> progress, CancellationToken cancellation,
            HeadsetChargeHistory history, BatteryForecast forecast, HeadsetEqualizer equalizer, HeadsetAutoOff autoOff,
            HeadsetMicrophone microphone, bool singleReceiver, LightingControl lighting, HeadsetSnapshotQueue snapshots)
        {
            if (cancellation.IsCancellationRequested || SynapseRunning())
                return;

            using (SafeFileHandle handle = OpenHid(path, FileAccess.ReadWrite))
            {
                if (handle.IsInvalid)
                {
                    progress.Report(new BatteryStatus(null, false, "Нет доступа к USB-приёмнику"));
                    return;
                }

                using (var stream = new FileStream(handle, FileAccess.ReadWrite, 1, true))
                using (var light = new LightingConnection(lighting, path, handle))
                {
                    var clock = Stopwatch.StartNew();
                    HeadsetLink lastLink = history.ConfirmedDisconnect ? HeadsetLink.Disconnected : HeadsetLink.Unknown;
                    if (lastLink == HeadsetLink.Disconnected)
                        progress.Report(new BatteryStatus(null, false, "Наушники отключены от USB-приёмника", lastLink));
                    int linkRevision = 0;
                    int linkEvents = 0;
                    long nextBatteryCheck = 0;
                    Action<int> setLink = value =>
                    {
                        HeadsetLink link = value == 0 ? HeadsetLink.Disconnected : HeadsetLink.Connected;
                        if (link == lastLink)
                            return;

                        bool restored = lastLink == HeadsetLink.Disconnected;
                        lastLink = link;
                        linkRevision++;
                        if (link == HeadsetLink.Disconnected)
                        {
                            light.Suspend();
                            microphone.ReceiverUnavailable();
                            autoOff.DiscardPending();
                            history.Remember(null, DateTime.UtcNow, true);
                            if (forecast!=null) forecast.Pause();
                            progress.Report(new BatteryStatus(null, false, "Наушники отключены от USB-приёмника", link));
                        }
                        else
                        {
                            nextBatteryCheck = 0;
                            if (restored)
                            {
                                history.Remember(null, DateTime.UtcNow);
                                progress.Report(new BatteryStatus(null, false, "Ожидание данных о заряде", link));
                            }
                        }
                    };
                    Action<byte, byte> acceptEvent = (property, value) =>
                    {
                        if (property == LinkProperty)
                        {
                            linkEvents++;
                            setLink(value);
                        }
                        else if (singleReceiver && lastLink != HeadsetLink.Disconnected)
                            microphone.ReportMute(value == 1);
                    };

                    try
                    {
                        while (!cancellation.IsCancellationRequested && !SynapseRunning())
                        {
                            long started = clock.ElapsedMilliseconds;
                            int eventsBeforeQuery = linkEvents;
                            int? connected = Query(stream, handle, LinkProperty, cancellation, acceptEvent);
                            if (cancellation.IsCancellationRequested || SynapseRunning())
                                return;

                            // A link event received during the query is newer than its requested snapshot.
                            if (eventsBeforeQuery == linkEvents)
                            {
                                if (connected == 0 || connected == 1)
                                    setLink(connected.Value);
                                else if (lastLink != HeadsetLink.Disconnected)
                                {
                                    if (lastLink == HeadsetLink.Connected)
                                    {
                                        light.Suspend();
                                        autoOff.DiscardPending();
                                        microphone.ReceiverUnavailable();
                                    }
                                    lastLink = HeadsetLink.Unknown;
                                    if (forecast!=null) forecast.Pause();
                                    progress.Report(new BatteryStatus(null, false, "Ожидание ответа от USB-приёмника"));
                                }
                            }
                            if (snapshots!=null && snapshots.Process(delegate {
                                int revision=linkRevision;
                                if(!singleReceiver || lastLink!=HeadsetLink.Connected) return null;
                                var sample=ReadSnapshot(path,stream,handle,cancellation,acceptEvent,
                                    ()=>lastLink==HeadsetLink.Connected && revision==linkRevision);
                                if(sample!=null) sample.ButtonMuted=microphone.Muted;
                                return sample;
                            })) continue;
                            if(snapshots!=null && snapshots.Holding)
                            {
                                ReadDirectEvents(stream,handle,150,cancellation,acceptEvent);
                                continue;
                            }
                            HeadsetEqualizer.Request eqRequest = equalizer.TakeRequest();
                            if (eqRequest != null)
                            {
                                int revision = linkRevision;
                                ProcessEqualizerRequest(eqRequest, path, stream, handle, cancellation, acceptEvent,
                                    () => lastLink == HeadsetLink.Connected && revision == linkRevision);
                            }

                            HeadsetAutoOff.Request autoOffRequest = autoOff.TakeRequest();
                            if (autoOffRequest != null)
                            {
                                int revision = linkRevision;
                                ProcessAutoOffRequest(autoOffRequest, path, stream, handle, cancellation, acceptEvent,
                                    () => lastLink == HeadsetLink.Connected && revision == linkRevision);
                            }

                            if (lastLink == HeadsetLink.Connected)
                            {
                                int revision = linkRevision;
                                Func<bool> stillConnected = () => lastLink == HeadsetLink.Connected && revision == linkRevision &&
                                    !cancellation.IsCancellationRequested && !SynapseRunning();
                                microphone.ServiceMonitor(path,
                                    () => stillConnected() && IsCurrentReceiver(path, handle),
                                    property => stillConnected() ? Query(stream, handle, property, cancellation, acceptEvent) : null,
                                    (property, value) => stillConnected() && WriteRequest(stream, handle, property,
                                        new[] { (byte)value }, cancellation));
                                if (singleReceiver)
                                {
                                    bool verifiedReceiver = IsCurrentReceiver(path, handle);
                                    Func<bool> lightingCurrent = () => verifiedReceiver && stillConnected();
                                    light.Update(lightingCurrent,
                                        property => lightingCurrent() ? Query(stream, handle, property, cancellation, acceptEvent) : null,
                                        (property, value) => lightingCurrent() && WriteRequest(stream, handle, property, new[] { value }, cancellation));
                                }
                            }

                            if (lastLink == HeadsetLink.Connected && started >= nextBatteryCheck)
                            {
                                int revision = linkRevision;
                                bool chargeRead = ReadDirectBattery(stream, handle, progress, cancellation, history, forecast, path,
                                    acceptEvent, () => revision == linkRevision);
                                if (revision == linkRevision)
                                    nextBatteryCheck = started + (chargeRead ? DirectBatteryCheckMilliseconds : DirectLinkCheckMilliseconds);
                            }

                            int delay = (int)Math.Max(0, DirectLinkCheckMilliseconds - (clock.ElapsedMilliseconds - started));
                            while (light.WantsFrames && delay > 0 && !cancellation.IsCancellationRequested &&
                                lastLink == HeadsetLink.Connected && !SynapseRunning())
                            {
                                light.Animate(() => !cancellation.IsCancellationRequested && lastLink == HeadsetLink.Connected);
                                ReadDirectEvents(stream, handle, Math.Min(delay, 45), cancellation, acceptEvent);
                                delay = (int)Math.Max(0, DirectLinkCheckMilliseconds - (clock.ElapsedMilliseconds - started));
                            }
                            ReadDirectEvents(stream, handle, delay, cancellation, acceptEvent);
                        }
                    }
                    finally
                    {
                        if (light.NeedsRestore && cancellation.IsCancellationRequested && lastLink == HeadsetLink.Connected &&
                            !SynapseRunning() && IsCurrentReceiver(path, handle))
                        {
                            CancellationToken restore = CancellationToken.None;
                            Func<bool> canRestore = () => lastLink == HeadsetLink.Connected && !SynapseRunning();
                            if (Query(stream, handle, LinkProperty, restore, acceptEvent) == 1)
                                light.Restore(canRestore,
                                    property => canRestore() ? Query(stream, handle, property, restore, acceptEvent) : null,
                                    (property, value) => canRestore() && WriteRequest(stream, handle, property, new[] { value }, restore));
                        }
                    }
                }
            }
        }

        private static void ReadDirectEvents(FileStream stream, SafeFileHandle handle, int timeout,
            CancellationToken cancellation, Action<byte, byte> acceptEvent)
        {
            var elapsed = Stopwatch.StartNew();
            byte[] report = new byte[ReportSize];
            while (!cancellation.IsCancellationRequested && elapsed.ElapsedMilliseconds < timeout)
            {
                Task<int> read = stream.ReadAsync(report, 0, report.Length);
                if (!WaitForIo(read, handle, Math.Max(1, timeout - (int)elapsed.ElapsedMilliseconds), cancellation) ||
                    read.Result == 0 || HandleDirectEvent(report, read.Result, acceptEvent))
                    return;
            }
        }

        private static bool ReadDirectBattery(FileStream stream, SafeFileHandle handle, IProgress<BatteryStatus> progress,
            CancellationToken cancellation, HeadsetChargeHistory history, BatteryForecast forecast, string path, Action<byte, byte> acceptEvent,
            Func<bool> linkStillCurrent)
        {
            int? level = Query(stream, handle, LevelProperty, cancellation, acceptEvent);
            if (cancellation.IsCancellationRequested || SynapseRunning() || !linkStillCurrent())
                return false;
            if (!level.HasValue || level.Value > 100)
            {
                if (history.ConfirmedDisconnect)
                    history.Remember(null, DateTime.UtcNow);
                if (forecast!=null) forecast.Pause();
                progress.Report(new BatteryStatus(history.Percent, false,
                    history.Percent.HasValue ? "Последний заряд · USB" : "Ожидание данных о заряде",
                    HeadsetLink.Connected, isLastKnown:history.Percent.HasValue));
                return false;
            }

            int? chargeState = Query(stream, handle, ChargingProperty, cancellation, acceptEvent);
            if (cancellation.IsCancellationRequested || SynapseRunning() || !linkStillCurrent())
                return false;
            bool charging = chargeState == 1;
            history.Remember(level, DateTime.UtcNow);
            var sample=new BatteryStatus(level, charging, charging ? "Заряжается" : "Подключено", HeadsetLink.Connected)
                { ChargingKnown=chargeState==0 || chargeState==1, AmbiguousSource=!IsCurrentReceiver(path,handle) };
            progress.Report(Observe(forecast,sample,path));
            return true;
        }

        internal static BatteryStatus Observe(BatteryForecast forecast, BatteryStatus sample, string source, bool sparse=false)
        {
            if (forecast==null) return sample;
            if (sample!=null && sample.CanEstimate && !String.IsNullOrEmpty(source))
                return forecast.Observe(sample,source,sparse);
            forecast.Pause();
            return sample==null?null:sample.WithRemainingMinutes(null);
        }

        private static bool HandleDirectEvent(byte[] report, int length, Action<byte, byte> acceptEvent)
        {
            byte property, value;
            if (length != ReportSize || report[1] != 0x0a ||
                !TryDecodeHeadsetReport(report, length, out property, out value) ||
                (property != LinkProperty && property != HeadsetMicrophone.MuteProperty))
                return false;
            acceptEvent(property, value);
            return property == LinkProperty;
        }

        internal static HeadsetSnapshot ReadSnapshot(string path, FileStream stream, SafeFileHandle handle,
            CancellationToken token, Action<byte,byte> acceptEvent, Func<bool> linkUnchanged)
        {
            Func<bool> current=()=>!token.IsCancellationRequested && !SynapseRunning() &&
                linkUnchanged() && IsCurrentReceiver(path,handle);
            var data=new HeadsetSnapshot { Receivers=1, Receiver=path };
            bool ok=data.ReadDevice(key=>Query(stream,handle,key,token,acceptEvent),delegate {
                var report=QueryReport(stream,handle,EqCurveProperty,HeadsetEqualizer.BandCount,token,acceptEvent);
                if(report==null) return null;
                var curve=new int[HeadsetEqualizer.BandCount];
                for(int i=0;i<curve.Length;i++) curve[i]=unchecked((sbyte)report[13+i]);
                return curve;
            },current);
            return ok?data:null;
        }

        private static int? Query(FileStream stream, SafeFileHandle handle, byte property, CancellationToken cancellation,
            Action<byte, byte> acceptEvent)
        {
            byte[] reply = QueryReport(stream, handle, property, 1, cancellation, acceptEvent);
            return reply == null ? (int?)null : reply[13];
        }

        private static byte[] QueryReport(FileStream stream, SafeFileHandle handle, byte property, int size,
            CancellationToken cancellation, Action<byte, byte> acceptEvent)
        {
            if (!WriteRequest(stream, handle, property, null, cancellation))
                return null;

            var elapsed = Stopwatch.StartNew();
            byte[] reply = new byte[ReportSize];
            while (!cancellation.IsCancellationRequested && elapsed.ElapsedMilliseconds < 700)
            {
                Task<int> read = stream.ReadAsync(reply, 0, reply.Length);
                if (!WaitForIo(read, handle, Math.Max(1, 700 - (int)elapsed.ElapsedMilliseconds), cancellation))
                    break;

                HandleDirectEvent(reply, read.Result, acceptEvent);
                if (read.Result == reply.Length && reply[0] == 0x02 && reply[1] == 0x02 && reply[2] == 0x60 &&
                    reply[6] == 4 + size && reply[8] == 0x80 && reply[9] == 0x80 && reply[10] == property &&
                    reply[11] == 0x01 && reply[12] == size && HasValidChecksum(reply))
                    return reply;
            }

            return null;
        }

        private static bool WriteRequest(FileStream stream, SafeFileHandle handle, byte property, byte[] values,
            CancellationToken cancellation)
        {
            if (cancellation.IsCancellationRequested || SynapseRunning())
                return false;

            // GET and SET requests over the vendor collection (OpenRazer issue #2704).
            var report = new byte[ReportSize];
            report[0] = 0x02;
            report[2] = 0x60;
            report[6] = 0x04;
            report[9] = 0x80;
            report[10] = property;
            if (values != null)
            {
                report[6] += (byte)values.Length;
                report[12] = (byte)values.Length;
                values.CopyTo(report, 13);
            }
            for (int i = 0; i < 62; i++)
                report[62] ^= report[i];

            return WaitForIo(stream.WriteAsync(report, 0, report.Length), handle, 400, cancellation);
        }

        private static bool IsCurrentReceiver(string path, SafeFileHandle handle)
        {
            bool singleReceiver;
            string receiver = FindReceiver(out singleReceiver);
            HidAttributes attributes;
            return singleReceiver && String.Equals(path, receiver, StringComparison.OrdinalIgnoreCase) &&
                ReadAttributes(handle, out attributes) && attributes.VendorId == 0x1532 && attributes.ProductId == 0x0574;
        }

        private static void ProcessAutoOffRequest(HeadsetAutoOff.Request request, string path, FileStream stream,
            SafeFileHandle handle, CancellationToken cancellation, Action<byte, byte> acceptEvent, Func<bool> linkStillCurrent)
        {
            HeadsetAutoOffDelay? confirmed = null;
            try
            {
                if (!linkStillCurrent() || cancellation.IsCancellationRequested || SynapseRunning() ||
                    !IsCurrentReceiver(path, handle))
                    return;

                HeadsetAutoOffDelay? actual = HeadsetAutoOff.Decode(Query(stream, handle, AutoOffProperty, cancellation, acceptEvent));
                if (!actual.HasValue || !linkStillCurrent())
                    return;

                if (request.Delay.HasValue && request.Delay != actual)
                {
                    if (!WriteRequest(stream, handle, SetAutoOffProperty, new[] { (byte)request.Delay.Value }, cancellation))
                        return;
                    // Allow the headset to apply the setting before querying it again.
                    ReadDirectEvents(stream, handle, 150, cancellation, acceptEvent);
                    if (!linkStillCurrent())
                        return;
                    actual = HeadsetAutoOff.Decode(Query(stream, handle, AutoOffProperty, cancellation, acceptEvent));
                }

                if (linkStillCurrent() && !cancellation.IsCancellationRequested && !SynapseRunning())
                    confirmed = actual;
            }
            finally
            {
                request.Result.TrySetResult(confirmed);
            }
        }

        private static void ProcessEqualizerRequest(HeadsetEqualizer.Request request, string path, FileStream stream,
            SafeFileHandle handle, CancellationToken cancellation, Action<byte, byte> acceptEvent, Func<bool> linkStillCurrent)
        {
            HeadsetEqualizer.Snapshot confirmed = null;
            try
            {
                if (!linkStillCurrent() || cancellation.IsCancellationRequested || SynapseRunning() ||
                    (request.Curve != null && request.Curve.Length != HeadsetEqualizer.BandCount))
                    return;

                if (!IsCurrentReceiver(path, handle))
                    return;

                int? value = Query(stream, handle, EqPresetProperty, cancellation, acceptEvent);
                if (!linkStillCurrent() || !value.HasValue)
                    return;

                if (request.Preset.HasValue && value.Value != (byte)request.Preset.Value)
                {
                    if (!WriteRequest(stream, handle, SetEqPresetProperty, new[] { (byte)request.Preset.Value }, cancellation))
                        return;
                    ReadDirectEvents(stream, handle, 150, cancellation, acceptEvent);
                    if (!linkStillCurrent())
                        return;
                    value = Query(stream, handle, EqPresetProperty, cancellation, acceptEvent);
                }

                if (!linkStillCurrent() || !value.HasValue || cancellation.IsCancellationRequested || SynapseRunning())
                    return;

                HeadsetEqPreset? active = Enum.IsDefined(typeof(HeadsetEqPreset), (byte)value.Value)
                    ? (HeadsetEqPreset?)value.Value : null;
                confirmed = new HeadsetEqualizer.Snapshot(active, null);
                if (!request.IncludeCurve)
                    return;

                if (request.Curve != null)
                {
                    if (active != HeadsetEqPreset.Custom ||
                        !WriteRequest(stream, handle, SetEqCurveProperty,
                            Array.ConvertAll(request.Curve, gain => unchecked((byte)gain)), cancellation))
                        return;
                    ReadDirectEvents(stream, handle, 150, cancellation, acceptEvent);
                    if (!linkStillCurrent())
                        return;
                }

                byte[] reply = QueryReport(stream, handle, EqCurveProperty, HeadsetEqualizer.BandCount, cancellation, acceptEvent);
                if (request.Curve != null)
                {
                    value = Query(stream, handle, EqPresetProperty, cancellation, acceptEvent);
                    active = value.HasValue && Enum.IsDefined(typeof(HeadsetEqPreset), (byte)value.Value)
                        ? (HeadsetEqPreset?)value.Value : null;
                }

                if (reply == null || !linkStillCurrent() || cancellation.IsCancellationRequested || SynapseRunning())
                    return;
                var curve = new sbyte[HeadsetEqualizer.BandCount];
                Buffer.BlockCopy(reply, 13, curve, 0, curve.Length);
                confirmed = new HeadsetEqualizer.Snapshot(active, curve);
            }
            finally
            {
                request.Result.TrySetResult(confirmed);
            }
        }

        internal sealed class HeadsetReports
        {
            private HeadsetLink link;
            private bool liveDisconnect;
            private int? percent;
            private bool charging;
            private bool chargingKnown;
            private bool liveLevel;
            private readonly DateTime? previousContact;

            private readonly Stopwatch pendingLevel = new Stopwatch();
            private bool? measuredDirection;

            // In passive mode a level and its charging flag can arrive in either order.
            // Link and repeated charging notifications must not advance the sampling clock.
            public BatteryStatus Measure(BatteryForecast forecast,BatteryStatus reading,string path,byte property)
            {
                bool paired=property==ChargingProperty && pendingLevel.IsRunning &&
                    pendingLevel.ElapsedMilliseconds<=SynapseCheckMilliseconds;
                if (property==LevelProperty && !reading.ChargingKnown) pendingLevel.Restart();
                else if (property!=LinkProperty || reading.Link!=HeadsetLink.Connected) pendingLevel.Reset();
                if (!reading.CanEstimate)
                {
                    measuredDirection=null;
                    return Observe(forecast,reading,path,true);
                }
                if (property==LevelProperty || paired)
                {
                    measuredDirection=reading.Charging;
                    return Observe(forecast,reading,path,true);
                }
                if (measuredDirection==reading.Charging) return null;
                if (forecast!=null) forecast.Pause();
                measuredDirection=null;
                return reading;
            }

            public HeadsetReports(int? lastPercent, bool confirmedDisconnect)
                : this(lastPercent, confirmedDisconnect, null) { }

            internal HeadsetReports(int? lastPercent, bool confirmedDisconnect, DateTime? lastContactUtc)
            {
                percent = lastPercent;
                previousContact = confirmedDisconnect ? null : lastContactUtc;
                link = confirmedDisconnect ? HeadsetLink.Disconnected : HeadsetLink.Unknown;
            }

            public BatteryStatus Status
            {
                get
                {
                    if (link == HeadsetLink.Disconnected)
                        return new BatteryStatus(null, false, "Наушники отключены от USB-приёмника", link);
                    if (!liveLevel)
                        return new BatteryStatus(percent, false, percent.HasValue ? "Последний заряд · Synapse" :
                            link == HeadsetLink.Connected ? "Подключено · Synapse" : "Ожидание данных · Synapse",
                            link, isLastKnown:percent.HasValue)
                            { LastContactUtc=link==HeadsetLink.Unknown ? previousContact : null, ChargingKnown=false };
                    return new BatteryStatus(percent, charging, charging ? "Заряжается · Synapse" : "Подключено · Synapse", link)
                        { ChargingKnown=chargingKnown };
                }
            }

            public BatteryStatus Accept(byte property, byte value)
            {
                if (property == LinkProperty)
                {
                    liveDisconnect = value == 0;
                    link = liveDisconnect ? HeadsetLink.Disconnected : HeadsetLink.Connected;
                    if (liveDisconnect)
                    {
                        percent = null;
                        charging = false;
                        chargingKnown = false;
                        liveLevel = false;
                    }
                }
                else if (liveDisconnect || (link == HeadsetLink.Disconnected && property != LevelProperty))
                    return null;
                else if (property == HeadsetMicrophone.MuteProperty && link == HeadsetLink.Unknown)
                    link = HeadsetLink.Connected;
                else if (property == LevelProperty)
                {
                    link = HeadsetLink.Connected;
                    percent = value;
                    liveLevel = true;
                }
                else if (property == ChargingProperty)
                {
                    charging = value == 1;
                    chargingKnown = value==0 || value==1;
                }

                return Status;
            }
        }

        internal static bool TryDecodeHeadsetReport(byte[] report, int length, out byte property, out byte value)
        {
            return DecodeReport(report,length,false,out property,out value);
        }

        private static bool DecodeReport(byte[] report,int length,bool reportUnknownCharging,out byte property,out byte value)
        {
            property = value = 0;
            if (length != ReportSize || report[0] != 0x02 || report[2] != 0x60 ||
                report[6] != 0x05 || report[8] != 0x80 || report[9] != 0x80 || report[12] != 0x01)
                return false;

            bool eventReport = report[1] == 0x0a && report[11] == 0x02;
            bool queryReply = report[1] == 0x02 && report[11] == 0x01;
            if ((!eventReport && !queryReply) || !HasValidChecksum(report))
                return false;

            property = report[10];
            value = report[13];
            if (property == HeadsetMicrophone.MuteProperty)
                return eventReport && value <= 1;
            return property == LevelProperty ? value <= 100 :
                (property == LinkProperty && value <= 1 || property == ChargingProperty && (reportUnknownCharging || value <= 1));
        }

        private static bool HasValidChecksum(byte[] reply)
        {
            byte checksum = 0;
            for (int i = 1; i < 62; i++)
                checksum ^= reply[i];
            return checksum == reply[62];
        }

        private static bool WaitForIo(Task operation, SafeFileHandle handle, int timeoutMilliseconds,
            CancellationToken cancellation = default(CancellationToken))
        {
            if (Task.WhenAny(operation, Task.Delay(timeoutMilliseconds, cancellation)).GetAwaiter().GetResult() == operation)
            {
                operation.GetAwaiter().GetResult();
                return true;
            }

            CancelIoEx(handle, IntPtr.Zero);
            try { operation.GetAwaiter().GetResult(); }
            catch (IOException) { }
            catch (OperationCanceledException) { }
            return false;
        }

        internal static string[] PresentHidPaths()
        {
            Guid hid;
            HidD_GetHidGuid(out hid);
            // A device can arrive between the size lookup and the second call.
            for (int attempt = 0; attempt < 3; attempt++)
            {
                int length;
                int result = CM_Get_Device_Interface_List_Size(out length, ref hid, null, 0);
                if (result != 0)
                    throw new Win32Exception("CM_Get_Device_Interface_List_Size: " + result);

                char[] paths = new char[length];
                result = CM_Get_Device_Interface_List(ref hid, null, paths, length, 0);
                if (result == 0)
                    return new String(paths).Split(new[] { '\0' }, StringSplitOptions.RemoveEmptyEntries);
                if (result != 0x1a)
                    throw new Win32Exception("CM_Get_Device_Interface_List: " + result);
            }

            return new string[0];
        }

        internal static SafeFileHandle OpenHid(string path, FileAccess access = 0)
        {
            uint desiredAccess = 0;
            if ((access & FileAccess.Read) != 0)
                desiredAccess |= 0x80000000U;
            if ((access & FileAccess.Write) != 0)
                desiredAccess |= 0x40000000U;
            return CreateFile(path, desiredAccess, 3, IntPtr.Zero, 3,
                desiredAccess != 0 ? 0x40000000U : 0U, IntPtr.Zero);
        }

        internal static bool ReadAttributes(SafeFileHandle handle, out HidAttributes attributes)
        {
            attributes = new HidAttributes { Size = Marshal.SizeOf(typeof(HidAttributes)) };
            return HidD_GetAttributes(handle, ref attributes);
        }

        internal static HidCaps ReadCaps(SafeFileHandle handle)
        {
            IntPtr data;
            if (!HidD_GetPreparsedData(handle, out data))
                return new HidCaps();
            try
            {
                HidCaps caps;
                return HidP_GetCaps(data, out caps) == 0x110000 ? caps : new HidCaps();
            }
            finally
            {
                HidD_FreePreparsedData(data);
            }
        }

        [StructLayout(LayoutKind.Sequential, Size = 64)]
        internal struct HidCaps
        {
            public ushort Usage, UsagePage, InputLength, OutputLength, FeatureLength;
        }

        [StructLayout(LayoutKind.Sequential)]
        internal struct HidAttributes
        {
            public int Size;
            public ushort VendorId, ProductId, VersionNumber;
        }

        [DllImport("hid.dll")]
        private static extern void HidD_GetHidGuid(out Guid guid);
        [DllImport("hid.dll")]
        [return: MarshalAs(UnmanagedType.U1)]
        private static extern bool HidD_GetAttributes(SafeFileHandle handle, ref HidAttributes attributes);
        [DllImport("hid.dll")]
        [return: MarshalAs(UnmanagedType.U1)]
        private static extern bool HidD_GetPreparsedData(SafeFileHandle handle, out IntPtr data);
        [DllImport("hid.dll")]
        [return: MarshalAs(UnmanagedType.U1)]
        private static extern bool HidD_FreePreparsedData(IntPtr data);
        [DllImport("hid.dll")]
        private static extern int HidP_GetCaps(IntPtr data, out HidCaps caps);

        [DllImport("cfgmgr32.dll", EntryPoint = "CM_Get_Device_Interface_List_SizeW", CharSet = CharSet.Unicode)]
        private static extern int CM_Get_Device_Interface_List_Size(out int length, ref Guid guid, string id, int flags);
        [DllImport("cfgmgr32.dll", EntryPoint = "CM_Get_Device_Interface_ListW", CharSet = CharSet.Unicode)]
        private static extern int CM_Get_Device_Interface_List(ref Guid guid, string id, [Out] char[] paths, int length, int flags);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern SafeFileHandle CreateFile(string path, uint access, uint share, IntPtr security,
            uint disposition, uint flags, IntPtr template);
        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool CancelIoEx(SafeFileHandle handle, IntPtr overlapped);
    }
}
