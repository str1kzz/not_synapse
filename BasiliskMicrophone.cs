using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;

namespace BarracudaOverlay
{
    internal static class BasiliskMicrophone
    {
        private const int Capture=1, Render=0, ConsoleRole=0;
        private const float Step=0.05f;

        internal static bool Supports(string command)
        {
            return command=="mic-up" || command=="mic-down" || command=="mic-mute" || command=="mute-all";
        }

        internal interface IVolume : IDisposable
        {
            float Level { get; set; }
            bool Muted { get; set; }
        }

        internal static void Apply(string command,CancellationToken token,Func<int,IVolume> open)
        {
            if (!Supports(command)) throw new ArgumentException("Неизвестная команда звука.");
            var failures=new List<string>();
            // Mute the input first. Failure on one device must never unmute the other.
            foreach (int flow in command=="mute-all" ? new[]{Capture,Render} : new[]{Capture})
            {
                token.ThrowIfCancellationRequested();
                try
                {
                    using (var endpoint=open(flow))
                    {
                        if (command=="mic-up" || command=="mic-down")
                        {
                            float level=endpoint.Level;
                            if (!(level>=0 && level<=1)) throw new InvalidOperationException();
                            float next=Math.Max(0f,Math.Min(1f,level+(command=="mic-up" ? Step : -Step)));
                            token.ThrowIfCancellationRequested();
                            if (next!=level) endpoint.Level=next;
                        }
                        else
                        {
                            bool mute=command=="mute-all" || !endpoint.Muted;
                            token.ThrowIfCancellationRequested();
                            endpoint.Muted=mute;
                            if (endpoint.Muted!=mute) throw new InvalidOperationException();
                        }
                    }
                }
                catch (OperationCanceledException) { throw; }
                catch (Exception ex)
                {
                    if (!(ex is COMException || ex is InvalidOperationException ||
                        ex is UnauthorizedAccessException || ex is InvalidCastException)) throw;
                    failures.Add(flow==Capture ? "микрофон" : "выход звука");
                }
            }
            if (failures.Count!=0)
                throw new InvalidOperationException("Не удалось подтвердить команду. Проверьте "+
                    String.Join(" и ",failures)+" по умолчанию в Windows.");
        }

        // Resolve the current Windows defaults on every invocation, independent of headset selection.
        internal static IVolume OpenDefault(int flow)
        {
            var devices=(IMMDeviceEnumerator)new MMDeviceEnumerator();
            IMMDevice device=null;
            object volume=null;
            try
            {
                Marshal.ThrowExceptionForHR(devices.GetDefaultAudioEndpoint(flow,ConsoleRole,out device));
                Guid iid=typeof(IAudioEndpointVolume).GUID;
                Marshal.ThrowExceptionForHR(device.Activate(ref iid,23,IntPtr.Zero,out volume));
                var result=new Endpoint((IAudioEndpointVolume)volume);
                volume=null; // Ownership passes to Endpoint.
                return result;
            }
            finally
            {
                if (volume!=null) Marshal.ReleaseComObject(volume);
                if (device!=null) Marshal.ReleaseComObject(device);
                Marshal.ReleaseComObject(devices);
            }
        }

        private sealed class Endpoint : IVolume
        {
            private readonly IAudioEndpointVolume volume;
            internal Endpoint(IAudioEndpointVolume volume) { this.volume=volume; }

            public float Level
            {
                get
                {
                    float value;
                    Marshal.ThrowExceptionForHR(volume.GetMasterVolumeLevelScalar(out value));
                    return value;
                }
                set { Marshal.ThrowExceptionForHR(volume.SetMasterVolumeLevelScalar(value,IntPtr.Zero)); }
            }
            public bool Muted
            {
                get
                {
                    bool value;
                    Marshal.ThrowExceptionForHR(volume.GetMute(out value));
                    return value;
                }
                set { Marshal.ThrowExceptionForHR(volume.SetMute(value,IntPtr.Zero)); }
            }
            public void Dispose() { Marshal.ReleaseComObject(volume); }
        }
    }
}
