using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;

namespace BarracudaOverlay
{
    internal sealed class HeadsetDischarge
    {
        private const int MinimumMeasuredPoints = 5;
        private const int MaxSamples = 20;
        private const int RetentionDays = 30;
        private static readonly string DefaultPath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "PeripheralBatteryOverlay", "razer-discharge.csv");

        private readonly string receiver;
        private readonly string path;
        private readonly List<Sample> samples = new List<Sample>();
        private int? lastPercent;
        private bool haveDrop;
        private DateTime lastReadingAt;
        private TimeSpan lastReadingUptime;
        private TimeSpan lastDropUptime;

        public int? RemainingMinutes { get; private set; }

        public HeadsetDischarge(string receiver, string path = null)
        {
            this.receiver = receiver;
            this.path = path ?? DefaultPath;
            Load(DateTime.UtcNow);
        }

        public void Pause()
        {
            lastPercent = null;
            haveDrop = false;
            RemainingMinutes = null;
        }

        public void Observe(int percent)
        {
            ulong uptime;
            if (QueryUnbiasedInterruptTime(out uptime))
                Observe(percent, DateTime.UtcNow, TimeSpan.FromTicks((long)uptime));
            else
                Pause();
        }

        internal void Observe(int percent, DateTime now, TimeSpan uptime)
        {
            if (lastPercent.HasValue)
            {
                TimeSpan elapsed = uptime - lastReadingUptime;
                TimeSpan wallTime = now - lastReadingAt;
                if (percent > lastPercent.Value || elapsed < TimeSpan.Zero || wallTime < TimeSpan.Zero ||
                    (wallTime - elapsed).Duration() > TimeSpan.FromMinutes(2))
                    Pause();
            }

            if (lastPercent.HasValue && percent < lastPercent.Value)
            {
                int points = lastPercent.Value - percent;
                double minutes = (uptime - lastDropUptime).TotalMinutes;
                if (haveDrop && IsPlausible(points, minutes))
                {
                    samples.Add(new Sample(now, points, minutes));
                    Trim(now);
                    Save();
                }

                // The first drop marks a percentage boundary. Time spent at the initial level is partial.
                lastDropUptime = uptime;
                haveDrop = true;
            }

            lastPercent = percent;
            lastReadingAt = now;
            lastReadingUptime = uptime;
            Trim(now);
            int measuredPoints = samples.Sum(sample => sample.Points);
            RemainingMinutes = measuredPoints >= MinimumMeasuredPoints
                ? (int?)RoundMinutes(samples.Sum(sample => sample.Minutes) * percent / measuredPoints)
                : null;
        }

        private static bool IsPlausible(int points, double minutes)
        {
            return points >= 1 && points <= 3 && minutes >= 2 * points && minutes <= 180 * points;
        }

        private static int RoundMinutes(double minutes)
        {
            if (minutes < 10)
                return (int)Math.Ceiling(minutes);
            int step = minutes < 120 ? 5 : 60;
            return (int)(Math.Round(minutes / step, MidpointRounding.AwayFromZero) * step);
        }

        private void Trim(DateTime now)
        {
            samples.RemoveAll(sample => sample.At < now.AddDays(-RetentionDays) || sample.At > now);
            if (samples.Count > MaxSamples)
                samples.RemoveRange(0, samples.Count - MaxSamples);
        }

        private void Load(DateTime now)
        {
            try
            {
                using (var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete))
                using (var reader = new StreamReader(file))
                {
                    if (file.Length > 8192 || !string.Equals(reader.ReadLine(), receiver, StringComparison.OrdinalIgnoreCase))
                        return;
                    string line;
                    while ((line = reader.ReadLine()) != null)
                    {
                        string[] fields = line.Split(',');
                        DateTime at;
                        int points;
                        double minutes;
                        if (fields.Length == 3 &&
                            DateTime.TryParseExact(fields[0], "o", CultureInfo.InvariantCulture,
                                DateTimeStyles.RoundtripKind, out at) && at.Kind == DateTimeKind.Utc &&
                            int.TryParse(fields[1], NumberStyles.None, CultureInfo.InvariantCulture, out points) &&
                            double.TryParse(fields[2], NumberStyles.Float, CultureInfo.InvariantCulture, out minutes) &&
                            IsPlausible(points, minutes))
                            samples.Add(new Sample(at, points, minutes));
                    }
                }
                Trim(now);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        private void Save()
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                string staged = path + ".tmp";
                File.WriteAllLines(staged, new[] { receiver }.Concat(samples.Select(sample => string.Format(
                    CultureInfo.InvariantCulture, "{0:o},{1},{2:R}", sample.At, sample.Points, sample.Minutes))));
                if (File.Exists(path))
                    File.Replace(staged, path, null);
                else
                    File.Move(staged, path);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        private sealed class Sample
        {
            public readonly DateTime At;
            public readonly int Points;
            public readonly double Minutes;

            public Sample(DateTime at, int points, double minutes)
            {
                At = at;
                Points = points;
                Minutes = minutes;
            }
        }

        [DllImport("kernel32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool QueryUnbiasedInterruptTime(out ulong unbiasedTime);
    }
}
