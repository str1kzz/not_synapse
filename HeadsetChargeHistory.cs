using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;

namespace BarracudaOverlay
{
    internal sealed class HeadsetChargeHistory
    {
        private const string RawBuffer = "\"rawBuffer\":[";
        private const int LogTimestampLength = 23;
        private const int LogTailBytes = 256 * 1024;
        private const int DisconnectedValue = -2;
        private const int NoReadingValue = -1;
        private static readonly string LocalData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        private static readonly string HistoryPath = Path.Combine(LocalData, "PeripheralBatteryOverlay", "razer-charge.txt");
        private static readonly string SynapseLogs = Path.Combine(LocalData, "Razer", "RazerAppEngine", "User Data", "Logs");

        private readonly string receiver;
        private DateTime persistedAt;
        private DateTime observedAt;
        private bool differentReceiver;
        public int? Percent { get; private set; }
        public bool ConfirmedDisconnect { get; private set; }

        public HeadsetChargeHistory(string receiver)
        {
            this.receiver = receiver;
            try
            {
                string[] lines = File.ReadAllLines(HistoryPath);
                if (lines.Length != 3)
                    return;
                differentReceiver = !IsFor(lines[0]);
                DateTime time;
                int percent;
                if (differentReceiver || !DateTime.TryParseExact(lines[1], "o", CultureInfo.InvariantCulture,
                    DateTimeStyles.RoundtripKind, out time) || time.Kind != DateTimeKind.Utc || time > DateTime.UtcNow ||
                    !int.TryParse(lines[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out percent) ||
                    percent < DisconnectedValue || percent > 100)
                    return;

                persistedAt = observedAt = time;
                Percent = percent < 0 ? (int?)null : percent;
                ConfirmedDisconnect = percent == DisconnectedValue;
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        public bool IsFor(string path)
        {
            return string.Equals(receiver, path, StringComparison.OrdinalIgnoreCase);
        }

        public void Remember(int? percent, DateTime time, bool confirmedDisconnect = false)
        {
            bool changed = Percent != percent || ConfirmedDisconnect != confirmedDisconnect;
            Percent = percent;
            ConfirmedDisconnect = confirmedDisconnect;
            observedAt = time;
            if (!changed && time - persistedAt < TimeSpan.FromMinutes(1))
                return;

            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(HistoryPath));
                string staged = HistoryPath + ".tmp";
                File.WriteAllLines(staged, new[] {
                    receiver, time.ToString("o", CultureInfo.InvariantCulture),
                    (percent ?? (confirmedDisconnect ? DisconnectedValue : NoReadingValue)).ToString(CultureInfo.InvariantCulture)
                });
                if (File.Exists(HistoryPath))
                    File.Replace(staged, HistoryPath, null);
                else
                    File.Move(staged, HistoryPath);
                persistedAt = time;
                differentReceiver = false;
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        public bool? RestoreFromSynapse(CancellationToken cancellation)
        {
            if (differentReceiver || cancellation.IsCancellationRequested)
                return null;

            DateTime now = DateTime.UtcNow;
            DateTime oldestLogTime = now.AddDays(-1);
            DateTime cutoff = observedAt > oldestLogTime ? observedAt : oldestLogTime;
            DateTime latest = cutoff;
            int? percent = Percent;
            bool confirmedDisconnect = ConfirmedDisconnect;
            DateTime lastEvent = cutoff;
            DateTime lastChargingEvent = oldestLogTime;
            bool? logConnected = null;
            bool? charging = null;
            byte[] report = new byte[64];
            try
            {
                // Synapse 4 names its middleware logs after the decimal USB product ID (0x0574).
                var logs = new DirectoryInfo(SynapseLogs).EnumerateFiles("products_1396_mw *.log")
                    .OrderByDescending(file => file.LastWriteTimeUtc).Take(2).Reverse();
                foreach (FileInfo log in logs)
                {
                    using (var stream = new FileStream(log.FullName, FileMode.Open, FileAccess.Read,
                        FileShare.ReadWrite | FileShare.Delete))
                    using (var reader = new StreamReader(stream, Encoding.UTF8))
                    {
                        if (stream.Length > LogTailBytes)
                        {
                            stream.Position = stream.Length - LogTailBytes;
                            reader.ReadLine();
                        }

                        string line;
                        while (!cancellation.IsCancellationRequested && (line = reader.ReadLine()) != null)
                        {
                            DateTime time;
                            byte property, value;
                            if (!TryReadLogReport(line, report, out time, out property, out value) ||
                                time < oldestLogTime || time > now)
                                continue;

                            // The charging reply often immediately precedes the already cached level.
                            if (time >= lastChargingEvent && property == Battery.LinkProperty)
                            {
                                logConnected = value == 1;
                                if (logConnected == false)
                                    charging = null;
                                lastChargingEvent = time;
                            }
                            else if (time >= lastChargingEvent && property == Battery.ChargingProperty && logConnected != false)
                            {
                                charging = value == 1;
                                lastChargingEvent = time;
                            }

                            if (time < lastEvent)
                                continue;

                            // A legacy -1 only proves loss of radio link if the matching report is available.
                            if (time == cutoff && (time != observedAt || percent.HasValue || confirmedDisconnect ||
                                property != Battery.LinkProperty || value != 0))
                                continue;

                            if (property == Battery.LinkProperty)
                            {
                                bool disconnected = value == 0;
                                lastEvent = time;
                                if (disconnected || confirmedDisconnect)
                                    latest = time;
                                confirmedDisconnect = disconnected;
                                if (disconnected)
                                    percent = null;
                            }
                            else if (property == Battery.LevelProperty && !confirmedDisconnect)
                            {
                                percent = value;
                                latest = lastEvent = time;
                            }
                        }
                    }
                }
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }

            if ((latest > cutoff || confirmedDisconnect != ConfirmedDisconnect) && !cancellation.IsCancellationRequested)
                Remember(percent, latest, confirmedDisconnect);
            return confirmedDisconnect || cancellation.IsCancellationRequested ? null : charging;
        }

        private static bool TryReadLogReport(string line, byte[] report, out DateTime time, out byte property, out byte value)
        {
            time = default(DateTime);
            property = value = 0;
            int start = line.IndexOf(RawBuffer, StringComparison.Ordinal);
            if (start <= LogTimestampLength + 1 || line[0] != '[' || line[LogTimestampLength + 1] != ']' ||
                !DateTime.TryParseExact(line.Substring(1, LogTimestampLength), "yyyy/MM/dd HH:mm:ss.fff",
                    CultureInfo.InvariantCulture, DateTimeStyles.AssumeLocal | DateTimeStyles.AdjustToUniversal, out time))
                return false;

            start += RawBuffer.Length;
            int end = line.IndexOf(']', start);
            if (end < 0 || end - start > report.Length * 4 - 1)
                return false;
            string[] bytes = line.Substring(start, end - start).Split(',');
            if (bytes.Length != report.Length)
                return false;
            for (int i = 0; i < bytes.Length; i++)
                if (!byte.TryParse(bytes[i], NumberStyles.None, CultureInfo.InvariantCulture, out report[i]))
                    return false;

            return Battery.TryDecodeHeadsetReport(report, report.Length, out property, out value);
        }
    }
}
