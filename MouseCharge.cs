using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using Microsoft.Win32.SafeHandles;

namespace BarracudaOverlay
{
    internal static class MouseCharge
    {
        private const ushort VendorId = 0x09da;
        private const ushort Receiver503E = 0x503e;
        private const ushort Receiver5F45 = 0x5f45;
        private const ushort Receiver5F45Revision = 0x00d1;
        private const int ReportLength = 16;
        private const int FeatureLength = 72;
        private const int BatteryReportTimeoutMilliseconds = 22000;
        private const int Receiver5F45ReportTimeoutMilliseconds = 90000;
        private const int ReceiverRetryDelayMilliseconds = 4000;
        private const int AdcMask = 0x3ff;
        // WorkShop8 uses this reference on both verified receivers when the report has no reference sample.
        private const int DefaultReference = 1095;
        private static readonly BatteryStatus WaitingForReports = new BatteryStatus(null, false, "Ожидание данных от мыши");
        private static readonly string LastReadingPath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "PeripheralBatteryOverlay", "bloody-charge.txt");

        // Voltage thresholds for this device, in 10 μV units, indexed by battery percentage.
        private static readonly int[] DischargeCurve = {
            0, 353723, 358033, 361466, 363841, 364900, 365443, 365791, 366049, 366268,
            366454, 366712, 367212, 367894, 368471, 368943, 369401, 369849, 370326, 370789,
            371161, 371494, 371795, 372071, 372376, 372701, 373025, 373363, 373707, 374007,
            374303, 374603, 374851, 375109, 375309, 375490, 375705, 375910, 376096, 376329,
            376511, 376744, 376949, 377169, 377421, 377665, 377908, 378151, 378428, 378709,
            378990, 379257, 379572, 379872, 380249, 380573, 380902, 381289, 381641, 382085,
            382514, 382948, 383444, 383959, 384531, 385118, 385752, 386405, 387087, 387735,
            388384, 389042, 389667, 390272, 390897, 391498, 392108, 392723, 393319, 393949,
            394564, 395155, 395770, 396409, 397053, 397720, 398402, 399094, 399814, 400577,
            401316, 402093, 402851, 403657, 404425, 405207, 405951, 406713, 407534, 408340,
            409184
        };
        private static readonly int[] ChargeCurve = {
            0, 376164, 380325, 383609, 385836, 386746, 387140, 387339, 387448, 387519,
            387556, 387665, 388016, 388549, 388978, 389301, 389610, 389909, 390237, 390552,
            390775, 390959, 391111, 391238, 391395, 391571, 391746, 391935, 392130, 392282,
            392429, 392580, 392679, 392788, 392840, 392872, 392938, 392994, 393031, 393116,
            393149, 393233, 393289, 393360, 393464, 393559, 393653, 393747, 393875, 394008,
            394140, 394258, 394424, 394575, 394804, 394979, 395159, 395397, 395600, 395896,
            396176, 396461, 396808, 397174, 397598, 398036, 398521, 399025, 399558, 400058,
            400558, 401067, 401543, 401999, 402476, 402928, 403389, 403855, 404302, 404784,
            405250, 405692, 406158, 406648, 407144, 407662, 408195, 408738, 409309, 409924,
            410514, 411142, 411751, 412408, 413028, 413661, 414256, 414869, 415541, 416199,
            416894
        };

        public static void Watch(IProgress<BatteryStatus> progress, CancellationToken cancellation)
        {
            var lastReading = new LastBatteryReading(LastReadingPath);
            var dischargeFilter = new DischargeFilter();
            while (!cancellation.IsCancellationRequested)
            {
                try
                {
                    bool foundReceiver = false;
                    var receivers = FindReceivers().Where(item => item.SupportsAutonomousReading)
                        .OrderByDescending(item => item.Attributes.ProductId == Receiver503E);
                    foreach (Receiver receiver in receivers)
                    {
                        if (cancellation.IsCancellationRequested)
                            break;
                        foundReceiver = true;
                        if (lastReading.SelectReceiver(receiver.Path))
                        {
                            dischargeFilter.Reset();
                            progress.Report(lastReading.Status ?? WaitingForReports);
                        }

                        BatteryStatus status = WatchReceiver(receiver, progress, cancellation,
                            receiver.IsSupported5F45 ? null : lastReading, dischargeFilter);
                        if (cancellation.IsCancellationRequested)
                            break;
                        if (status != WaitingForReports || receiver.IsSupported5F45)
                            dischargeFilter.Reset();
                        progress.Report(lastReading.AfterRead(status));
                    }
                    if (!foundReceiver && !cancellation.IsCancellationRequested)
                    {
                        lastReading.SelectReceiver(null);
                        progress.Report(new BatteryStatus(null, false, "Поддерживаемый USB-приёмник мыши не найден"));
                    }
                }
                catch (Win32Exception)
                {
                    lastReading.SelectReceiver(null);
                    if (!cancellation.IsCancellationRequested)
                        progress.Report(new BatteryStatus(null, false, "USB-приёмник мыши недоступен"));
                }
                cancellation.WaitHandle.WaitOne(ReceiverRetryDelayMilliseconds);
            }
        }

        private static IEnumerable<Receiver> FindReceivers()
        {
            foreach (string path in Battery.PresentHidPaths())
            {
                Battery.HidAttributes attributes;
                Battery.HidCaps caps;
                using (SafeFileHandle handle = Battery.OpenHid(path))
                {
                    if (handle.IsInvalid || !Battery.ReadAttributes(handle, out attributes) || attributes.VendorId != VendorId)
                        continue;
                    caps = Battery.ReadCaps(handle);
                }
                yield return new Receiver(path, attributes, caps);
            }
        }

        internal static string DescribeReceivers(CancellationToken cancellation)
        {
            var diagnostics = new StringBuilder();
            diagnostics.AppendLine(WorkShopRunning() ? "WorkShop8 запущен" : "WorkShop8 закрыт");
            bool found = false;
            foreach (Receiver receiver in FindReceivers())
            {
                found = true;
                diagnostics.AppendFormat("USB {0:X4}:{1:X4}, ревизия {2:X4}, HID {3:X4}:{4:X4}, вход {5}, feature {6}{7}",
                    receiver.Attributes.VendorId, receiver.Attributes.ProductId, receiver.Attributes.VersionNumber,
                    receiver.Caps.UsagePage, receiver.Caps.Usage, receiver.Caps.InputLength, receiver.Caps.FeatureLength,
                    receiver.SupportsAutonomousReading ? " (автономное чтение)" : "").AppendLine();
                if (receiver.IsSupported5F45 && !cancellation.IsCancellationRequested)
                    DescribePassiveReports(receiver, diagnostics, cancellation);
            }
            if (!found)
                diagnostics.AppendLine("Устройства A4Tech (USB VID 09DA) не обнаружены");
            return diagnostics.ToString();
        }

        private static void DescribePassiveReports(Receiver receiver, StringBuilder diagnostics, CancellationToken cancellation)
        {
            var reportTypes = new SortedSet<string>();
            var batterySamples = new HashSet<string>();
            using (var sampleTime = CancellationTokenSource.CreateLinkedTokenSource(cancellation))
            {
                sampleTime.CancelAfter(5500);
                BatteryStatus result = ReadReports(receiver, null, sampleTime.Token, false, false, (report, length) =>
                {
                    if (length >= 2)
                        reportTypes.Add(BitConverter.ToString(report, 0, 2));
                    if (length == ReportLength && report[0] == 0x07 && (report[1] == 0x09 || report[1] == 0x19) &&
                        batterySamples.Count < 4)
                        batterySamples.Add(BitConverter.ToString(report, 0, 8));
                });
                diagnostics.AppendLine(reportTypes.Count > 0 ? "Входные отчёты: " + string.Join(", ", reportTypes) : result.Detail);
                foreach (string sample in batterySamples)
                    diagnostics.AppendLine("Начало отчёта батареи: " + sample);
            }
        }

        private static BatteryStatus WatchReceiver(Receiver receiver, IProgress<BatteryStatus> progress,
            CancellationToken cancellation, LastBatteryReading lastReading, DischargeFilter dischargeFilter)
        {
            bool workShopWasRunning = WorkShopRunning();
            if (workShopWasRunning)
            {
                BatteryStatus passiveStatus = ReadReports(receiver, progress, cancellation, false, workShopWasRunning,
                    lastReading: lastReading, dischargeFilter: dischargeFilter);
                if (receiver.IsSupported5F45)
                    return passiveStatus;
                if (!cancellation.IsCancellationRequested)
                {
                    if (passiveStatus != WaitingForReports)
                        dischargeFilter.Reset();
                    progress.Report(lastReading.AfterRead(passiveStatus));
                }
            }
            if (cancellation.IsCancellationRequested)
                return null;
            return ReadReports(receiver, progress, cancellation, true, workShopWasRunning,
                lastReading: lastReading, dischargeFilter: dischargeFilter);
        }

        private static BatteryStatus ReadReports(Receiver receiver, IProgress<BatteryStatus> progress, CancellationToken cancellation,
            bool startTelemetry, bool workShopWasRunning, Action<byte[], int> trace = null,
            LastBatteryReading lastReading = null, DischargeFilter dischargeFilter = null)
        {
            FileAccess access = startTelemetry ? FileAccess.ReadWrite : FileAccess.Read;
            try
            {
                using (SafeFileHandle handle = Battery.OpenHid(receiver.Path, access))
                {
                    if (handle.IsInvalid)
                        return new BatteryStatus(null, false, "Нет доступа к USB-приёмнику мыши");

                    using (var stream = new FileStream(handle, access, 1, true))
                    {
                        try
                        {
                            if (startTelemetry && (!SendStatusControl(handle, 0x07) ||
                                !SendStatusControl(handle, 0x1e, 2) || !SendStatusControl(handle, 0x09, 8)))
                                return new BatteryStatus(null, false, "Приёмник отклонил запрос заряда");

                            byte[] report = new byte[ReportLength];
                            int reference = DefaultReference;
                            int waitMilliseconds = startTelemetry || receiver.IsSupported5F45
                                ? BatteryReportTimeoutMilliseconds : 5000;
                            int nextReportTimeout = receiver.IsSupported5F45
                                ? Receiver5F45ReportTimeoutMilliseconds : BatteryReportTimeoutMilliseconds;
                            Stopwatch lastBattery = Stopwatch.StartNew();
                            while (!cancellation.IsCancellationRequested && lastBattery.ElapsedMilliseconds < waitMilliseconds)
                            {
                                int timeout = Math.Min(2200, Math.Max(1, waitMilliseconds - (int)lastBattery.ElapsedMilliseconds));
                                var read = stream.ReadAsync(report, 0, report.Length);
                                if (!Battery.WaitForIo(read, handle, timeout, cancellation))
                                    continue;
                                if (read.Result == 0)
                                    return new BatteryStatus(null, false, "Связь с USB-приёмником мыши прервана");
                                if (trace != null)
                                    trace(report, read.Result);
                                bool onBattery;
                                BatteryStatus reading = DecodeReport(report, read.Result, ref reference, out onBattery);
                                if (reading == null)
                                    continue;
                                if (dischargeFilter != null)
                                    reading = dischargeFilter.Apply(reading, onBattery, Stopwatch.GetTimestamp(), nextReportTimeout);
                                if (lastReading != null && reading.Percent.HasValue)
                                    lastReading.Update(reading);
                                if (progress != null)
                                    progress.Report(reading);
                                waitMilliseconds = nextReportTimeout;
                                lastBattery.Restart();
                            }

                            return WaitingForReports;
                        }
                        finally
                        {
                            // Leave the stream running if WorkShop8 took over after we started it.
                            if (startTelemetry && (workShopWasRunning || !WorkShopRunning()))
                            {
                                SendStatusControl(handle, 0x09);
                                SendStatusControl(handle, 0x08);
                            }
                        }
                    }
                }
            }
            catch (IOException)
            {
                return new BatteryStatus(null, false, "Связь с USB-приёмником мыши прервана");
            }
            catch (UnauthorizedAccessException)
            {
                return new BatteryStatus(null, false, "Нет доступа к USB-приёмнику мыши");
            }
        }

        private sealed class DischargeFilter
        {
            private const int WindowSize = 5;
            private static readonly long ConfirmationTicks = 20 * Stopwatch.Frequency;
            private readonly int[] samples = new int[WindowSize];
            private readonly int[] orderedSamples = new int[WindowSize];
            private int? displayedPercent;
            private int sampleCount;
            private int nextSample;
            private long lastSampleTime;
            private int pendingDirection;
            private long pendingSince;

            public BatteryStatus Apply(BatteryStatus reading, bool onBattery, long timestamp, int reportTimeoutMilliseconds)
            {
                if (!onBattery || !reading.Percent.HasValue)
                {
                    Reset();
                    return reading;
                }

                long sampleGapTicks = reportTimeoutMilliseconds * Stopwatch.Frequency / 1000;
                if (sampleCount != 0 && timestamp - lastSampleTime >= sampleGapTicks)
                    ResetWindow();
                lastSampleTime = timestamp;

                int percent = reading.Percent.Value;
                samples[nextSample] = percent;
                nextSample = (nextSample + 1) % WindowSize;
                if (sampleCount < WindowSize)
                    sampleCount++;

                if (!displayedPercent.HasValue)
                    displayedPercent = percent;
                else if (sampleCount == WindowSize)
                {
                    // The discharge curve is monotonic, so the median of five percentages
                    // equals the percentage for the median voltage.
                    Array.Copy(samples, orderedSamples, WindowSize);
                    Array.Sort(orderedSamples);
                    int median = orderedSamples[WindowSize / 2];
                    int direction = median.CompareTo(displayedPercent.Value);
                    if (direction != pendingDirection)
                    {
                        pendingDirection = direction;
                        pendingSince = timestamp;
                    }
                    else if (direction != 0 && timestamp - pendingSince >= ConfirmationTicks)
                    {
                        displayedPercent = median;
                        pendingDirection = 0;
                    }
                }

                return displayedPercent == percent ? reading :
                    new BatteryStatus(displayedPercent, reading.Charging, reading.Detail);
            }

            public void Reset()
            {
                displayedPercent = null;
                ResetWindow();
            }

            private void ResetWindow()
            {
                sampleCount = 0;
                nextSample = 0;
                pendingDirection = 0;
            }
        }

        private sealed class LastBatteryReading
        {
            private readonly string historyPath;
            private string receiverPath;
            private string savedReceiverPath;
            private int? savedPercent;

            public BatteryStatus Status { get; private set; }

            public LastBatteryReading(string historyPath)
            {
                this.historyPath = historyPath;
                try
                {
                    string[] lines = File.ReadAllLines(historyPath);
                    int percent;
                    if (lines.Length == 2 && int.TryParse(lines[1], NumberStyles.None, CultureInfo.InvariantCulture, out percent) &&
                        percent >= 0 && percent <= 100)
                    {
                        savedReceiverPath = lines[0];
                        savedPercent = percent;
                    }
                }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }

            public bool SelectReceiver(string path)
            {
                if (string.Equals(receiverPath, path, StringComparison.OrdinalIgnoreCase))
                    return false;
                receiverPath = path;
                Status = savedPercent.HasValue && string.Equals(savedReceiverPath, path, StringComparison.OrdinalIgnoreCase)
                    ? Format(savedPercent.Value) : null;
                return true;
            }

            public void Update(BatteryStatus reading)
            {
                int percent = reading.Percent.Value;
                if (Status != null && Status.Percent == percent)
                    return;
                Status = Format(percent);
                if (savedPercent == percent && string.Equals(savedReceiverPath, receiverPath, StringComparison.OrdinalIgnoreCase))
                    return;
                try
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(historyPath));
                    string staged = historyPath + ".tmp";
                    File.WriteAllLines(staged, new[] { receiverPath, percent.ToString(CultureInfo.InvariantCulture) });
                    if (File.Exists(historyPath))
                        File.Replace(staged, historyPath, null);
                    else
                        File.Move(staged, historyPath);
                    savedReceiverPath = receiverPath;
                    savedPercent = percent;
                }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }

            public BatteryStatus AfterRead(BatteryStatus result)
            {
                if (result != WaitingForReports)
                    Status = null;
                return Status ?? result;
            }

            private static BatteryStatus Format(int percent)
            {
                return new BatteryStatus(percent, false, "Последний заряд", isLastKnown: true);
            }
        }

        private sealed class Receiver
        {
            public readonly string Path;
            public readonly Battery.HidAttributes Attributes;
            public readonly Battery.HidCaps Caps;

            public Receiver(string path, Battery.HidAttributes attributes, Battery.HidCaps caps)
            {
                Path = path;
                Attributes = attributes;
                Caps = caps;
            }

            private bool HasBatteryCollection
            {
                get
                {
                    return Attributes.VendorId == VendorId && Caps.UsagePage == 0xff30 && Caps.Usage == 0x40 &&
                        Caps.InputLength == ReportLength && Caps.FeatureLength == FeatureLength;
                }
            }

            public bool SupportsAutonomousReading
            {
                get { return IsSupported5F45 || (Attributes.ProductId == Receiver503E && HasBatteryCollection); }
            }

            public bool IsSupported5F45
            {
                get { return Attributes.ProductId == Receiver5F45 && Attributes.VersionNumber == Receiver5F45Revision && HasBatteryCollection; }
            }
        }

        internal static BatteryStatus DecodeReport(byte[] report, int length, ref int reference, out bool onBattery)
        {
            onBattery = false;
            if (length != ReportLength || report[0] != 0x07)
                return null;

            int sampleReference, idle, loaded;
            bool charging, full;
            if (report[1] == 0x09 && (report[6] & 15) == 1)
            {
                uint sample = BitConverter.ToUInt32(report, 2);
                sampleReference = (int)(sample & AdcMask);
                idle = (int)((sample >> 10) & AdcMask);
                loaded = (int)((sample >> 20) & AdcMask);
                charging = (sample & 0x80000000U) != 0;
                full = (sample & 0x40000000U) != 0;
            }
            else if (report[1] == 0x19 && (report[3] >> 4) == 1)
            {
                sampleReference = BitConverter.ToUInt16(report, 2) & AdcMask;
                idle = BitConverter.ToUInt16(report, 4) & AdcMask;
                loaded = BitConverter.ToUInt16(report, 6) & AdcMask;
                charging = (report[7] & 0x80) != 0;
                full = (report[7] & 0x40) != 0;
            }
            else
                return null;

            if (sampleReference > 0 && sampleReference < AdcMask)
                reference = sampleReference;
            if (loaded == 0 && (idle == 0 || idle == AdcMask))
                return null;
            if (reference == 0)
                return new BatteryStatus(null, false, "В отчёте мыши нет калибровки заряда");

            onBattery = !charging;
            double voltage = 420000.0 * loaded / reference;
            int percent;
            if (charging && full && voltage >= 330000)
                percent = 100;
            else if (charging && !full)
                percent = Math.Min(99, Estimate(ChargeCurve, voltage - 1000));
            else
                percent = Estimate(DischargeCurve, voltage);

            string detail = charging && !full ? "Заряжается" : "По напряжению · USB";
            return new BatteryStatus(percent, charging && !full, detail);
        }

        private static int Estimate(int[] curve, double voltage)
        {
            int low = 0;
            int high = curve.Length - 1;
            while (low < high)
            {
                int middle = (low + high + 1) / 2;
                if (curve[middle] <= voltage)
                    low = middle;
                else
                    high = middle - 1;
            }
            return low;
        }

        private static bool WorkShopRunning()
        {
            Process[] processes = Process.GetProcessesByName("BloodyWorkShop8");
            foreach (Process process in processes)
                process.Dispose();
            return processes.Length != 0;
        }

        private static bool SendStatusControl(SafeFileHandle handle, byte command, int enableByte = 0)
        {
            byte[] request = new byte[FeatureLength];
            request[0] = 0x07;
            request[1] = command;
            if (enableByte != 0)
                request[enableByte] = 1;
            return HidD_SetFeature(handle, request, request.Length);
        }

        [DllImport("hid.dll")]
        [return: MarshalAs(UnmanagedType.U1)]
        private static extern bool HidD_SetFeature(SafeFileHandle handle, byte[] request, int length);
    }
}
