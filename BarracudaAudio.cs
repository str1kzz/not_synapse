using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace BarracudaOverlay
{
    internal sealed class BarracudaAudio : IDisposable
    {
        private readonly IMMDeviceEnumerator devices = (IMMDeviceEnumerator)new MMDeviceEnumerator();
        private CaptureTest capture;

        internal static RenderMeter OpenRenderMeter()
        {
            using (var audio = new BarracudaAudio())
            using (Endpoint output = audio.FindEndpoint(0, "выход"))
                return output.Device == null ? null : new RenderMeter(Activate<IAudioMeterInformation>(output.Device));
        }

        internal sealed class RenderMeter : IDisposable
        {
            private readonly IAudioMeterInformation meter;
            internal RenderMeter(IAudioMeterInformation meter) { this.meter = meter; }
            internal float Peak()
            {
                float value;
                Check(meter.GetPeakValue(out value));
                return value;
            }
            public void Dispose() { Release(meter); }
        }

        internal AudioSnapshot Read(bool includeSessions)
        {
            var result = new AudioSnapshot();
            using (var endpoints = FindEndpoints())
            {
                result.Input = endpoints.Input.ReadVolume();
                result.Output = endpoints.Output.ReadVolume();
                if (includeSessions && result.Output.Id != null)
                {
                    try
                    {
                        VisitSessions(endpoints.Output.Device, delegate(IAudioSessionControl2 session, string id, uint processId, ISimpleAudioVolume volume)
                        {
                            float level;
                            Check(volume.GetMasterVolume(out level));
                            IntPtr icon;
                            string iconPath = session.GetIconPath(out icon) >= 0 ? TakeString(icon) : null;
                            result.Sessions.Add(new AudioSessionReading(id, SessionName(session, processId),
                                Percent(level), processId, iconPath));
                            return false;
                        });
                    }
                    catch (COMException)
                    {
                        result.SessionError = "Микшер Barracuda временно недоступен.";
                    }
                }
            }
            return result;
        }

        internal bool SetEndpoint(string id, bool input, int? level, bool? mute)
        {
            if (id == null)
                return false;
            using (var endpoints = FindEndpoints())
            {
                Endpoint endpoint = input ? endpoints.Input : endpoints.Output;
                if (!String.Equals(endpoint.Id, id, StringComparison.Ordinal))
                    return false;

                IAudioEndpointVolume volume = Activate<IAudioEndpointVolume>(endpoint.Device);
                try
                {
                    if (level.HasValue)
                        Check(volume.SetMasterVolumeLevelScalar(level.Value / 100f, IntPtr.Zero));
                    if (mute.HasValue)
                        Check(volume.SetMute(mute.Value, IntPtr.Zero));
                    return true;
                }
                finally { Release(volume); }
            }
        }

        internal void ToggleMicrophoneMute()
        {
            using (var endpoints = FindEndpoints())
            {
                if (endpoints.Input.Device == null)
                    return;

                IAudioEndpointVolume volume = Activate<IAudioEndpointVolume>(endpoints.Input.Device);
                try
                {
                    bool muted;
                    Check(volume.GetMute(out muted));
                    Check(volume.SetMute(!muted, IntPtr.Zero));
                }
                finally { Release(volume); }
            }
        }

        internal bool SetSession(string endpointId, string sessionId, int value)
        {
            if (endpointId == null)
                return false;
            using (var endpoints = FindEndpoints())
            {
                if (!String.Equals(endpoints.Output.Id, endpointId, StringComparison.Ordinal))
                    return false;
                return VisitSessions(endpoints.Output.Device, delegate(IAudioSessionControl2 session, string id, uint processId, ISimpleAudioVolume volume)
                {
                    if (!String.Equals(id, sessionId, StringComparison.Ordinal))
                        return false;
                    Check(volume.SetMasterVolume(value / 100f, IntPtr.Zero));
                    return true;
                });
            }
        }

        internal bool StartTest(string inputId)
        {
            StopTest();
            if (inputId == null)
                return false;
            using (var endpoints = FindEndpoints())
            {
                if (!String.Equals(endpoints.Input.Id, inputId, StringComparison.Ordinal))
                    return false;
                capture = new CaptureTest(endpoints.Input.Device);
                return true;
            }
        }

        internal float TestPeak()
        {
            return capture == null ? 0f : capture.ReadPeak();
        }

        internal void StopTest()
        {
            if (capture != null)
            {
                capture.Dispose();
                capture = null;
            }
        }

        public void Dispose()
        {
            StopTest();
            Release(devices);
        }

        private EndpointPair FindEndpoints()
        {
            Endpoint input = FindEndpoint(1, "вход");
            try
            {
                Endpoint output = FindEndpoint(0, "выход");
                if (input.Id != null && output.Id != null &&
                    !String.Equals(input.Receiver, output.Receiver, StringComparison.OrdinalIgnoreCase))
                {
                    input.Dispose();
                    output.Dispose();
                    const string message = "Вход и выход относятся к разным приёмникам Barracuda.";
                    return new EndpointPair(new Endpoint(message), new Endpoint(message));
                }
                return new EndpointPair(input, output);
            }
            catch
            {
                input.Dispose();
                throw;
            }
        }

        private Endpoint FindEndpoint(int flow, string direction)
        {
            IMMDeviceCollection list;
            Check(devices.EnumAudioEndpoints(flow, 1, out list));
            Endpoint match = null;
            try
            {
                uint count;
                Check(list.GetCount(out count));
                for (uint index = 0; index < count; index++)
                {
                    IMMDevice device;
                    Check(list.Item(index, out device));
                    try
                    {
                        IntPtr name;
                        Check(device.GetId(out name));
                        string id = TakeString(name);
                        string receiver = ReceiverForEndpoint(id);
                        if (receiver == null)
                            continue;
                        if (match != null)
                        {
                            match.Dispose();
                            return new Endpoint("Windows нашла несколько устройств Barracuda (" + direction + ").");
                        }
                        match = new Endpoint(id, receiver, device);
                        device = null;
                    }
                    finally { Release(device); }
                }
                return match ?? new Endpoint("В Windows не найден " + direction + " Barracuda. Проверьте USB-приёмник.");
            }
            catch
            {
                if (match != null)
                    match.Dispose();
                throw;
            }
            finally { Release(list); }
        }

        private static string ReceiverForEndpoint(string id)
        {
            uint node, audioInterface, receiver;
            if (String.IsNullOrEmpty(id) || CM_Locate_DevNode(out node, @"SWD\MMDEVAPI\" + id, 0) != 0 ||
                CM_Get_Parent(out audioInterface, node, 0) != 0 ||
                !DeviceId(audioInterface).StartsWith(@"USB\VID_1532&PID_0574&MI_00\", StringComparison.OrdinalIgnoreCase) ||
                CM_Get_Parent(out receiver, audioInterface, 0) != 0)
                return null;
            string instance = DeviceId(receiver);
            return instance.StartsWith(@"USB\VID_1532&PID_0574\", StringComparison.OrdinalIgnoreCase) ? instance : null;
        }

        private static string DeviceId(uint node)
        {
            var text = new StringBuilder(256);
            return CM_Get_Device_ID(node, text, (uint)text.Capacity, 0) == 0 ? text.ToString() : String.Empty;
        }

        private delegate bool SessionVisitor(IAudioSessionControl2 session, string id, uint processId, ISimpleAudioVolume control);

        private static bool VisitSessions(IMMDevice device, SessionVisitor visitor)
        {
            IAudioSessionManager2 manager = Activate<IAudioSessionManager2>(device);
            try
            {
                IAudioSessionEnumerator list;
                Check(manager.GetSessionEnumerator(out list));
                try
                {
                    int count;
                    Check(list.GetCount(out count));
                    for (int index = 0; index < count; index++)
                    {
                        object control;
                        if (list.GetSession(index, out control) < 0)
                            continue;
                        try
                        {
                            var session = control as IAudioSessionControl2;
                            var volume = control as ISimpleAudioVolume;
                            int state;
                            uint pid;
                            IntPtr guid;
                            if (session == null || volume == null || session.GetState(out state) < 0 || state != 1 ||
                                session.GetProcessId(out pid) < 0 || pid == 0 || session.GetSessionInstanceIdentifier(out guid) < 0)
                                continue;
                            string id = TakeString(guid);
                            if (!String.IsNullOrEmpty(id) && visitor(session, id, pid, volume))
                                return true;
                        }
                        finally { Release(control); }
                    }
                    return false;
                }
                finally { Release(list); }
            }
            finally { Release(manager); }
        }

        private static string SessionName(IAudioSessionControl2 session, uint processId)
        {
            IntPtr name;
            if (session.GetDisplayName(out name) >= 0)
            {
                string displayName = TakeString(name);
                if (!String.IsNullOrWhiteSpace(displayName) && !displayName.StartsWith("@", StringComparison.Ordinal))
                    return displayName;
            }
            try
            {
                using (Process process = Process.GetProcessById((int)processId))
                    return String.IsNullOrWhiteSpace(process.MainWindowTitle) ? process.ProcessName : process.MainWindowTitle;
            }
            catch (ArgumentException) { }
            catch (InvalidOperationException) { }
            catch (System.ComponentModel.Win32Exception) { }
            return "Приложение";
        }

        private static string TakeString(IntPtr address)
        {
            try { return Marshal.PtrToStringUni(address); }
            finally { Marshal.FreeCoTaskMem(address); }
        }

        private static T Activate<T>(IMMDevice device) where T : class
        {
            Guid iid = typeof(T).GUID;
            object value;
            Check(device.Activate(ref iid, 23, IntPtr.Zero, out value));
            return (T)value;
        }

        internal static void Check(int result)
        {
            if (result < 0)
                Marshal.ThrowExceptionForHR(result);
        }

        private static void Release(object value)
        {
            if (value != null)
                Marshal.ReleaseComObject(value);
        }

        private static int Percent(float value)
        {
            return (int)Math.Round(Math.Min(1, Math.Max(0, value)) * 100f);
        }

        [DllImport("cfgmgr32.dll", EntryPoint = "CM_Locate_DevNodeW", CharSet = CharSet.Unicode)]
        private static extern uint CM_Locate_DevNode(out uint node, string instanceId, uint flags);
        [DllImport("cfgmgr32.dll")]
        private static extern uint CM_Get_Parent(out uint parent, uint node, uint flags);
        [DllImport("cfgmgr32.dll", EntryPoint = "CM_Get_Device_IDW", CharSet = CharSet.Unicode)]
        private static extern uint CM_Get_Device_ID(uint node, StringBuilder id, uint length, uint flags);

        private sealed class Endpoint : IDisposable
        {
            internal readonly string Id, Receiver, Error;
            internal readonly IMMDevice Device;

            internal Endpoint(string error) { Error = error; }

            internal Endpoint(string id, string receiver, IMMDevice device)
            {
                Id = id;
                Receiver = receiver;
                Device = device;
            }

            internal EndpointReading ReadVolume()
            {
                if (Device == null)
                    return new EndpointReading(Error);
                try
                {
                    var volume = Activate<IAudioEndpointVolume>(Device);
                    try
                    {
                        float level;
                        bool mute;
                        Check(volume.GetMasterVolumeLevelScalar(out level));
                        Check(volume.GetMute(out mute));
                        return new EndpointReading(Id, Percent(level), mute);
                    }
                    finally { Release(volume); }
                }
                catch (COMException)
                {
                    return new EndpointReading("Устройство Barracuda временно недоступно.");
                }
            }

            public void Dispose() { Release(Device); }
        }

        private sealed class EndpointPair : IDisposable
        {
            internal readonly Endpoint Input, Output;
            internal EndpointPair(Endpoint input, Endpoint output) { Input = input; Output = output; }
            public void Dispose() { Input.Dispose(); Output.Dispose(); }
        }

        private sealed class CaptureTest : IDisposable
        {
            private IAudioClient client;
            private IAudioCaptureClient packets;
            private IAudioMeterInformation meter;

            internal CaptureTest(IMMDevice device)
            {
                try
                {
                    client = Activate<IAudioClient>(device);
                    meter = Activate<IAudioMeterInformation>(device);
                    IntPtr format;
                    Check(client.GetMixFormat(out format));
                    try { Check(client.Initialize(0, 0, 0, 0, format, IntPtr.Zero)); }
                    finally { Marshal.FreeCoTaskMem(format); }
                    Guid iid = typeof(IAudioCaptureClient).GUID;
                    object service;
                    Check(client.GetService(ref iid, out service));
                    packets = (IAudioCaptureClient)service;
                    Check(client.Start());
                }
                catch
                {
                    Dispose();
                    throw;
                }
            }

            internal float ReadPeak()
            {
                // Drain shared capture without copying or storing audio.
                for (int i = 0; i < 32; i++)
                {
                    uint frames;
                    Check(packets.GetNextPacketSize(out frames));
                    if (frames == 0)
                        break;
                    IntPtr data;
                    uint flags;
                    ulong position, timestamp;
                    Check(packets.GetBuffer(out data, out frames, out flags, out position, out timestamp));
                    Check(packets.ReleaseBuffer(frames));
                }
                float peak;
                Check(meter.GetPeakValue(out peak));
                return peak;
            }

            public void Dispose()
            {
                if (client != null)
                    client.Stop();
                Release(packets);
                Release(meter);
                Release(client);
            }
        }
    }

    internal sealed class AudioSnapshot
    {
        internal EndpointReading Input, Output;
        internal string SessionError;
        internal readonly List<AudioSessionReading> Sessions = new List<AudioSessionReading>();
    }

    internal sealed class EndpointReading
    {
        internal readonly string Id, Error;
        internal readonly int Level;
        internal readonly bool Muted;

        internal EndpointReading(string reason) { Error = reason; }
        internal EndpointReading(string id, int level, bool muted) { Id = id; Level = level; Muted = muted; }
    }

    internal sealed class AudioSessionReading
    {
        internal readonly string Id, Name, IconPath;
        internal readonly int Level;
        internal readonly uint ProcessId;

        internal AudioSessionReading(string id, string name, int level, uint processId, string iconPath)
        {
            Id = id;
            Name = name;
            Level = level;
            ProcessId = processId;
            IconPath = iconPath;
        }
    }
}
