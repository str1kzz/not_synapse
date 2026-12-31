using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using System.Windows.Forms;

namespace BarracudaOverlay
{
    // Registration and WM_INPUT dispatch stay on the overlay thread. The lighting
    // worker can read the two event ages without retaining movement or event history.
    internal sealed class BasiliskChromaInput : IDisposable
    {
        private const uint InputSink=0x100;
        private static readonly HashSet<BasiliskChromaInput> enabled=new HashSet<BasiliskChromaInput>();
        private static int meterDepth;
        private readonly IntPtr owner;
        private readonly BasiliskDpiMeter.Platform system;
        private readonly BasiliskDpiMeter.MouseRegistration registration;
        private readonly Func<long> now;
        private long click=-1,wheel=-1;
        private bool listening,disposed;

        internal BasiliskChromaInput(IntPtr owner)
            : this(owner,new BasiliskDpiMeter.Platform(),Stopwatch.GetTimestamp) { }

        internal BasiliskChromaInput(IntPtr owner,BasiliskDpiMeter.Platform system,Func<long> timestamp)
        {
            this.owner=owner;
            this.system=system;
            registration=new BasiliskDpiMeter.MouseRegistration(system,InputSink);
            now=timestamp;
        }

        internal string Error { get; private set; }
        internal double ClickAge { get { return Age(ref click); } }
        internal double WheelAge { get { return Age(ref wheel); } }

        private double Age(ref long timestamp)
        {
            long last=Interlocked.Read(ref timestamp);
            return last<0 ? 100 : Math.Max(0,now()-last)/(double)Stopwatch.Frequency;
        }

        internal void SetEnabled(bool enable)
        {
            if (disposed) return;
            if (!enable)
            {
                enabled.Remove(this);
                Pause();
                return;
            }
            enabled.Add(this);
            if (meterDepth==0 && !listening) Resume();
        }

        private void Resume()
        {
            Error=registration.Start(owner);
            listening=Error==null;
        }

        private void Pause()
        {
            listening=false;
            Interlocked.Exchange(ref click,-1);
            Interlocked.Exchange(ref wheel,-1);
            Error=registration.Stop() ? null : "Не удалось подтвердить снятие регистрации мыши для Chroma.";
        }

        // A modal meter pumps messages. SetEnabled or Dispose may run while it
        // is open, so re-check the live subscriptions on return.
        internal static void DuringMeasurement(Action show)
        {
            meterDepth++;
            try
            {
                if (meterDepth==1) foreach (var input in enabled) input.Pause();
                show();
            }
            finally
            {
                if (--meterDepth==0) foreach (var input in enabled) input.Resume();
            }
        }

        internal void Process(ref Message message)
        {
            if (!listening || message.Msg!=0x00ff || message.HWnd!=owner ||
                (message.WParam!=IntPtr.Zero && message.WParam!=new IntPtr(1))) return;
            BasiliskDpiMeter.Packet packet;
            if (!system.Read(message.LParam,out packet) || packet.Header.Type!=0 ||
                packet.Header.Device==IntPtr.Zero || packet.Header.Param!=message.WParam) return;
            // RAWMOUSE.usButtonFlags is the low word. Button-up, motion-only
            // packets and wheel reports with a zero delta are not effects.
            bool pressed=(packet.Buttons&0x155)!=0;
            bool scrolled=(packet.Buttons&0xc00)!=0 && (packet.Buttons>>16)!=0;
            if ((!pressed && !scrolled) || !BasiliskDpiMeter.Matches(system.Path(packet.Header.Device))) return;
            long time=now();
            if (pressed) Interlocked.Exchange(ref click,time);
            if (scrolled) Interlocked.Exchange(ref wheel,time);
            // The overlay still forwards this message to DefWindowProc.
        }

        public void Dispose()
        {
            if (disposed) return;
            SetEnabled(false);
            disposed=true;
        }
    }
}
