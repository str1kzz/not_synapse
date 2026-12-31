using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace BarracudaOverlay
{
    // One opt-in, in-memory lighting session. Never opens a direct HID transport.
    internal sealed class HeadsetSdk : IDisposable
    {
        private readonly LightingControl control;
        private readonly Action<string> warning;
        private readonly Action check;
        private readonly Func<IBasiliskFrames> open;
        private readonly object gate = new object();
        private CancellationTokenSource stop;
        private Task worker = Task.FromResult(0);
        private bool disposed;
        private volatile bool mirror;
        private volatile string status = "Chroma SDK выключен.";
        private static volatile int mouseColor = -1;

        internal HeadsetSdk(LightingControl control, Action<string> warning)
            : this(control, warning, CheckDevice, BasiliskChromaSdk.ForHeadset) {}

        internal HeadsetSdk(LightingControl control, Action<string> warning, Action check, Func<IBasiliskFrames> open)
        {
            this.control = control;
            this.warning = warning;
            this.check = check;
            this.open = open;
        }

        internal string Status { get { return status; } }
        internal bool Mirror { get { return mirror; } set { mirror = value; } }
        internal Task Completion { get { lock (gate) return worker; } }

        internal bool Enabled
        {
            get { lock (gate) return stop != null; }
            set
            {
                lock (gate)
                {
                    if (disposed || value == (stop != null)) return;
                    if (!value) { Stop(); return; }
                    var previous = worker;
                    var token = (stop = new CancellationTokenSource()).Token;
                    status = "Проверяем Barracuda в Chroma…";
                    worker = Task.Run(async delegate {
                        await previous.ConfigureAwait(false);
                        Run(token);
                    });
                }
            }
        }

        private void Stop()
        {
            if (stop == null) return;
            var source = stop;
            stop = null;
            source.Cancel();
            worker.ContinueWith(t => source.Dispose(), TaskScheduler.Default);
            status = "Chroma SDK выключен.";
        }

        public void Dispose()
        {
            lock (gate)
            {
                disposed = true;
                Stop();
            }
        }

        // Repeated static mouse frames are suppressed by the mouse renderer.
        // The last color therefore remains valid until the renderer explicitly releases it.
        internal static void MouseFrame(int[] colors)
        {
            if (colors == null || colors.Length != BasiliskChromaFrames.Rows * BasiliskChromaFrames.Columns)
            {
                mouseColor = -1;
                return;
            }
            int rgb = colors[BasiliskChromaFrames.LedCell(BasiliskChromaFrames.LogoLed)] & 0xffffff;
            if (rgb == 0)
            {
                int best = 0;
                for (int i = 0; i < BasiliskChromaFrames.LedCount; i++)
                {
                    int candidate = colors[BasiliskChromaFrames.LedCell(i)] & 0xffffff;
                    int weight = (candidate >> 16) + ((candidate >> 8) & 255) + (candidate & 255);
                    if (weight > best) { rgb = candidate; best = weight; }
                }
            }
            mouseColor = rgb;
        }

        internal static string Payload(int[] colors)
        {
            if (colors == null || colors.Length != 6 || colors.Any(c => c < 0 || c > 0xffffff))
                throw new ArgumentException("Для Barracuda нужны шесть цветов RGB.");
            var text = new StringBuilder("{\"effect\":\"CHROMA_CUSTOM\",\"param\":[");
            // /headset CHROMA_CUSTOM takes five virtual positions (six returns result 87).
            // Average adjacent zones by their overlap on a 30-unit strip: five units per
            // physical zone, six per SDK position. Solid colors and all six inputs survive.
            for (int i = 0; i < 5; i++)
            {
                if (i != 0) text.Append(',');
                int bgr = 0;
                for (int shift = 0; shift <= 16; shift += 8)
                {
                    int a = (colors[i] >> shift) & 255;
                    int b = (colors[i + 1] >> shift) & 255;
                    int value = (a * (5 - i) + b * (i + 1) + 3) / 6;
                    bgr |= value << (16 - shift);
                }
                text.Append(bgr.ToString(CultureInfo.InvariantCulture));
            }
            return text.Append("]}").ToString();
        }

#pragma warning disable 0649 // The installed SDK supplies this descriptor.
        [DataContract] private sealed class FileData { [DataMember] public Device param; }
        [DataContract] private sealed class Device
        {
            [DataMember] public string category;
            [DataMember] public int pid;
            [DataMember] public Layout ledConfig;
        }
        [DataContract] private sealed class Layout
        {
            [DataMember] public int VID, PID, DeviceMaxRow, DeviceMaxCol, MatrixMaxRow, MatrixMaxCol;
            [DataMember] public Position[] LedMatrix;
        }
        [DataContract] private sealed class Position
        {
            [DataMember] public int[] DevicePos, MatrixPos;
        }
#pragma warning restore 0649

        private static bool Valid(Layout config)
        {
            if (config == null || config.VID != 0x1532 || config.PID != 1395 ||
                config.DeviceMaxRow != 1 || config.DeviceMaxCol != 6 ||
                config.MatrixMaxRow != 4 || config.MatrixMaxCol != 4 ||
                config.LedMatrix == null || config.LedMatrix.Length != 6) return false;
            // Physical 1 x 6 lamp indices in Studio's 4 x 4 preview. Do not send 16 colors.
            int[] matrix = { 2, 7, 11, 14, 13, 12 };
            int seen = 0;
            foreach (var position in config.LedMatrix)
            {
                if (position == null || position.DevicePos == null || position.DevicePos.Length != 2 ||
                    position.MatrixPos == null || position.MatrixPos.Length != 2 || position.DevicePos[0] != 0)
                    return false;
                int index = position.DevicePos[1];
                if (index < 0 || index >= 6 || position.MatrixPos[0] != matrix[index] / 4 ||
                    position.MatrixPos[1] != matrix[index] % 4) return false;
                seen |= 1 << index;
            }
            return seen == 63;
        }

        private static void CheckDevice()
        {
            if (!Battery.SynapseRunning()) throw new IOException("Откройте Synapse и Razer Chroma для работы SDK.");
            string folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
                "Razer Chroma SDK", "Devices");
            CheckDevice(folder, Battery.PresentHidPaths());
        }

        internal static void CheckDevice(string folder, string[] paths)
        {
            if (!Directory.Exists(folder)) throw new IOException("Включите Chroma Apps в Razer Chroma.");
            int count = 0;
            foreach (string file in Directory.EnumerateFiles(folder, "*.json"))
            {
                FileData entry;
                using (var stream = File.OpenRead(file))
                {
                    if (stream.Length > 1048576) throw new InvalidDataException("Проверьте конфигурацию Chroma.");
                    entry = (FileData)new DataContractJsonSerializer(typeof(FileData)).ReadObject(stream);
                }
                var item = entry == null ? null : entry.param;
                if (item == null || String.IsNullOrEmpty(item.category))
                    throw new InvalidDataException("Не удалось определить устройство Chroma.");
                if (!String.Equals(item.category, "audio", StringComparison.OrdinalIgnoreCase) &&
                    !String.Equals(item.category, "headset", StringComparison.OrdinalIgnoreCase)) continue;
                if (++count != 1 || item.pid != 1396 || !Valid(item.ledConfig))
                    throw new IOException("Оставьте в Chroma одну гарнитуру Barracuda X Chroma с шестью зонами.");
            }
            const string match = "vid_1532&pid_0574&mi_03&col04#";
            if (count != 1 || paths.Count(path => path.IndexOf(match, StringComparison.OrdinalIgnoreCase) >= 0) != 1)
                throw new IOException("Проверьте приёмник Barracuda 2,4 ГГц и доступ к Chroma Apps.");
        }

        internal static void CheckBlack()
        {
            ProbeBlack(CheckDevice, BasiliskChromaSdk.ForHeadset);
        }

        internal static void ProbeBlack(Action validate, Func<IBasiliskFrames> connect)
        {
            validate();
            using (var output = connect())
            {
                validate();
                output.Put(new int[6]);
                output.Heartbeat();
            }
        }

        private void Report(CancellationToken token, string text)
        {
            lock (gate) if (!token.IsCancellationRequested) status = text;
        }

        private void Run(CancellationToken token)
        {
            bool reported = false;
            while (!token.IsCancellationRequested)
            {
                try
                {
                    if ((!mirror && control.Current == null) || (mirror && mouseColor < 0))
                    {
                        Report(token, mirror ? "Ждём эффект мыши Basilisk." : "Сохраните эффект в разделе «Подсветка».");
                        if (token.WaitHandle.WaitOne(250)) return;
                        continue;
                    }
                    check();
                    if (token.IsCancellationRequested) return;
                    using (var output = open())
                    {
                        check();
                        Render(output, token, ref reported);
                    }
                }
                catch (Exception error)
                {
                    if (token.IsCancellationRequested) return;
                    string text = error is IOException ? error.Message :
                        "Нет связи с Chroma SDK. Проверьте Chroma Apps и доступ к Barracuda.";
                    Report(token, text);
                    if (!reported && warning != null)
                    {
                        try { warning(text); }
                        catch (InvalidOperationException) { if (token.IsCancellationRequested) return; }
                    }
                    reported = true;
                    if (token.WaitHandle.WaitOne(4000)) return;
                }
            }
        }

        private void Render(IBasiliskFrames output, CancellationToken token, ref bool reported)
        {
            var clock = Stopwatch.StartNew();
            int[] previous = null;
            string lastMode = null;
            int[] screen = new int[9];
            long nextCheck = 1000;
            BarracudaAudio.RenderMeter meter = null;
            try
            {
                while (!token.IsCancellationRequested)
                {
                    bool copy = mirror;
                    int color = mouseColor;
                    var settings = control.Current;
                    if (copy ? color < 0 : settings == null) return;
                    if (clock.ElapsedMilliseconds >= nextCheck)
                    {
                        check();
                        output.Heartbeat();
                        nextCheck = clock.ElapsedMilliseconds + 1000;
                        reported = false;
                    }
                    bool dark = settings != null && (!settings.Enabled || control.Sleeping(settings));
                    var frame = new int[6];
                    var layers = copy || dark ? null : settings.ActiveLayers;
                    bool audio = layers != null && layers.Any(l => !l.Hidden && l.Zones != 0 &&
                        (l.Effect == LightingEffect.Audio || l.Effect == LightingEffect.AudioPulse));
                    if (!audio && meter != null) { meter.Dispose(); meter = null; }
                    if (!dark)
                    {
                        if (copy) for (int i = 0; i < 6; i++) frame[i] = color;
                        else
                        {
                            if (audio && meter == null) meter = BarracudaAudio.OpenRenderMeter();
                            if (layers.Any(l => !l.Hidden && l.Zones != 0 && l.Effect == LightingEffect.Ambient))
                                LightingSensors.SampleScreen(layers, screen);
                            LightingPatterns.Render(layers, clock.Elapsed.TotalSeconds, meter == null ? 0 : meter.Peak(),
                                area => screen[area], frame);
                        }
                        if (settings != null)
                            for (int i = 0; i < 6; i++) frame[i] = LightingPatterns.Scale(frame[i], settings.Brightness / 100.0);
                    }
                    string mode = dark ? "Чёрный кадр подтверждён Chroma SDK." :
                        copy ? "Chroma SDK · цвет Basilisk" : "Chroma SDK · 6 зон сведены к 5 позициям";
                    if (mode != lastMode || previous == null || !previous.SequenceEqual(frame))
                    {
                        if (token.IsCancellationRequested) return;
                        if (settings != control.Current || copy != mirror) continue;
                        output.Put(frame);
                        previous = frame;
                        lastMode = mode;
                        Report(token, mode);
                    }
                    if (token.WaitHandle.WaitOne(dark ? 200 : 80)) return;
                }
            }
            finally { if (meter != null) meter.Dispose(); }
        }
    }
}
