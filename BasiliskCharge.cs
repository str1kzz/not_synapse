using System;
using System.ComponentModel;
using System.Linq;
using System.IO;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using Microsoft.Win32.SafeHandles;

namespace BarracudaOverlay
{
    internal static partial class BasiliskCharge
    {
        // Settings and charge share the same HID request/response channel.
        private static readonly object Channel = new object();
        private static volatile BatteryStatus latest;
        internal static BatteryStatus Latest { get { return latest; } }
        private const ushort Wired = 0x00aa;
        private const ushort Wireless = 0x00ab;
        private const int FeatureLength = 91; // Report ID 0 followed by the 90-byte Razer packet.
        private const byte Level = 0x80;
        private const byte Charging = 0x84;
        private const byte Transaction = 0x1f;
        private static volatile string diagnostics = "Basilisk V3 Pro: ожидание проверки";

        internal static string Diagnostics { get { return diagnostics; } }

        // A null reading means no usable Basilisk interface was found.
        internal static void Watch(IProgress<BatteryStatus> progress, CancellationToken token,
            Func<bool> showDpi, IProgress<string> dpiProgress, BatteryForecast forecast=null)
        {
            try { WatchBattery(progress,token,showDpi,dpiProgress,forecast); }
            finally { if(forecast!=null) forecast.Pause(); }
        }

        private static void WatchBattery(IProgress<BatteryStatus> progress, CancellationToken token,
            Func<bool> showDpi, IProgress<string> dpiProgress, BatteryForecast forecast)
        {
            bool hadDpi = false;
            while (!token.IsCancellationRequested)
            {
                BatteryStatus reading = null;
                string path = null;
                var trace = new StringBuilder();
                try
                {
                    lock (Channel)
                        reading = Poll(trace, token, out path);
                }
                catch (Win32Exception error)
                {
                    trace.AppendLine("Ошибка Windows: " + error.NativeErrorCode);
                }
                if (token.IsCancellationRequested)
                    return;
                diagnostics = trace.Length == 0 ? "Basilisk V3 Pro: USB и приёмник не обнаружены" : trace.ToString();
                // Forecasting and persistence stay outside the shared HID channel.
                reading = Battery.Observe(forecast,reading,path);
                latest = reading;
                progress.Report(reading);
                if (reading == null || !reading.Percent.HasValue)
                {
                    hadDpi = false;
                    token.WaitHandle.WaitOne(4000);
                    continue;
                }

                // Reuse the selected device between battery polls. No USB enumeration per DPI sample.
                WaitForBatteryPoll(token, showDpi, () => ReadDpi(path, token), dpiProgress, ref hadDpi);
            }
        }

        private static void WaitForBatteryPoll(CancellationToken token, Func<bool> showDpi,
            Func<string> readDpi, IProgress<string> dpiProgress, ref bool hadDpi)
        {
            var clock = Stopwatch.StartNew();
            while (!token.IsCancellationRequested && clock.ElapsedMilliseconds < 10000)
            {
                if (showDpi())
                {
                    string dpi = null;
                    try
                    {
                        lock (Channel)
                        {
                            if (!showDpi() || token.IsCancellationRequested) continue;
                            dpi = readDpi();
                        }
                    }
                    catch (IOException) { }
                    catch (Win32Exception) { }
                    catch (OperationCanceledException) { return; }
                    dpiProgress.Report(dpi);

                    // Confirm a lost DPI signal once. Only the battery poll decides link state.
                    bool lostDpi = hadDpi && dpi == null;
                    hadDpi = dpi != null;
                    if (lostDpi) return;
                }
                int remaining = 10000 - (int)clock.ElapsedMilliseconds;
                if (remaining > 0) token.WaitHandle.WaitOne(Math.Min(1000, remaining));
            }
        }

        private static string ReadDpi(string path, CancellationToken token)
        {
            CheckAccess(token);
            using (SafeFileHandle handle = Battery.OpenHid(path))
            {
                Battery.HidAttributes attributes;
                if (handle.IsInvalid || !Battery.ReadAttributes(handle, out attributes) ||
                    !Matches(attributes, Battery.ReadCaps(handle))) return null;
                // 04:85, bank 0 is the effective X/Y pair, independent of stored profiles.
                return FormatDpi(ReadSetting(handle, token, 4, 0x85, 7, new byte[] { 0 }));
            }
        }

        internal static string FormatDpi(byte[] value)
        {
            if (value == null || value.Length != 7 || value[0] != 0 || Word(value, 5) != 0) return null;
            int x = Word(value, 1), y = Word(value, 3);
            if (!BasiliskProfile.ValidDpi(x) || !BasiliskProfile.ValidDpi(y)) return null;
            return (x == y ? x.ToString() : x + "×" + y) + " DPI";
        }

        // Prefer a cable even when the receiver is still plugged in.
        internal static string[] CandidatePaths(string[] present)
        {
            return present.Where(path =>
                path.IndexOf("vid_1532&pid_00aa", StringComparison.OrdinalIgnoreCase) >= 0 ||
                path.IndexOf("vid_1532&pid_00ab", StringComparison.OrdinalIgnoreCase) >= 0)
                .OrderBy(path => path.IndexOf("pid_00aa", StringComparison.OrdinalIgnoreCase) < 0).ToArray();
        }

        private static BatteryStatus Poll(StringBuilder trace, CancellationToken token, out string selectedPath)
        {
            selectedPath = null;
            var paths = CandidatePaths(Battery.PresentHidPaths());
            BatteryStatus result = null;
            foreach (string path in paths)
            {
                if (token.IsCancellationRequested)
                    break;
                // Windows reserves mouse input. Only open for feature queries.
                using (SafeFileHandle handle = Battery.OpenHid(path))
                {
                    Battery.HidAttributes attributes;
                    if (handle.IsInvalid || !Battery.ReadAttributes(handle, out attributes))
                    {
                        trace.AppendLine("Basilisk: нет доступа к HID");
                        continue;
                    }
                    Battery.HidCaps caps = Battery.ReadCaps(handle);
                    trace.AppendFormat("USB {0:X4}:{1:X4}, ревизия {2:X4}, HID {3:X4}:{4:X4}, вход {5}, feature {6}",
                        attributes.VendorId, attributes.ProductId, attributes.VersionNumber,
                        caps.UsagePage, caps.Usage, caps.InputLength, caps.FeatureLength).AppendLine();
                    if (result != null || !Matches(attributes, caps))
                        continue;
                    string link = attributes.ProductId == Wired ? "USB" : "2,4 ГГц";
                    selectedPath = path;
                    result = Read(link, token, Battery.SynapseRunning,
                        request => HidD_SetFeature(handle, request, request.Length),
                        reply => HidD_GetFeature(handle, reply, reply.Length), trace);
                }
            }
            return result;
        }

        internal static bool Matches(Battery.HidAttributes attributes, Battery.HidCaps caps)
        {
            return attributes.VendorId == 0x1532 &&
                (attributes.ProductId == Wired || attributes.ProductId == Wireless) &&
                caps.UsagePage == 1 && caps.Usage == 2 && caps.FeatureLength == FeatureLength;
        }

        internal static BatteryStatus Read(string link, CancellationToken token, Func<bool> synapse,
            Func<byte[], bool> send, Func<byte[], bool> receive, StringBuilder trace)
        {
            bool paused = false;
            Func<bool> stop = () => token.IsCancellationRequested || (paused = synapse());
            byte? level = Query(Level, stop, token, send, receive, trace);
            byte? charging = level.HasValue ? Query(Charging, stop, token, send, receive, trace) : null;
            if (paused)
            {
                trace.AppendLine("Synapse запущен, прямой опрос приостановлен");
                return new BatteryStatus(null, false, "Для чтения закройте Synapse");
            }
            if (!level.HasValue)
                return new BatteryStatus(null, false, link + " · Нет ответа о заряде", HeadsetLink.Disconnected);
            string state = charging == 1 ? "Заряжается" : charging == 0 ? "Зарядка не идёт" : "Зарядка неизвестна";
            return new BatteryStatus((level.Value * 100 + 127) / 255, charging == 1, link + " · " + state,
                HeadsetLink.Connected) { ChargingKnown=charging==0 || charging==1, ExternalPower=link=="USB" };
        }

        private static byte? Query(byte command, Func<bool> stop, CancellationToken token,
            Func<byte[], bool> send, Func<byte[], bool> receive, StringBuilder trace)
        {
            var request = new byte[FeatureLength];
            request[2] = Transaction;
            request[6] = 2;
            request[7] = 7;
            request[8] = command;
            request[89] = Checksum(request);
            if (stop())
                return null;
            trace.AppendFormat("07:{0:X2} ", command);
            if (!send(request))
            {
                trace.AppendLine("ошибка запроса " + Marshal.GetLastWin32Error());
                return null;
            }
            var reply = new byte[FeatureLength];
            if (token.WaitHandle.WaitOne(50) || stop())
                return null;
            if (!receive(reply))
            {
                trace.AppendLine("ошибка ответа " + Marshal.GetLastWin32Error());
                return null;
            }
            bool valid = reply[0] == 0 && reply[1] == 2 && reply[2] == Transaction &&
                reply[3] == 0 && reply[4] == 0 && reply[5] == 0 && reply[6] == 2 &&
                reply[7] == 7 && reply[8] == command && reply[89] == Checksum(reply);
            trace.AppendFormat("статус {0:X2}, транзакция {1:X2}, команда {2:X2}:{3:X2}, длина {4}, XOR {5}",
                reply[1], reply[2], reply[7], reply[8], reply[6], reply[89] == Checksum(reply) ? "OK" : "ошибка");
            if (!valid)
            {
                trace.AppendLine(" (ответ отклонён)");
                return null;
            }
            trace.AppendLine(", значение " + reply[10]);
            return reply[10];
        }

        private static byte Checksum(byte[] packet)
        {
            byte value = 0;
            for (int i = 3; i <= 88; i++)
                value ^= packet[i];
            return value;
        }

        [DllImport("hid.dll", SetLastError = true)]
        private static extern bool HidD_SetFeature(SafeFileHandle handle, byte[] request, int length);

        [DllImport("hid.dll", SetLastError = true)]
        private static extern bool HidD_GetFeature(SafeFileHandle handle, [In, Out] byte[] reply, int length);
    }
}
