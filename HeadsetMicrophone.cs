using System;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;

namespace BarracudaOverlay
{
    internal sealed class HeadsetMicrophone
    {
        private const byte MonitorEnabled = 0x18;
        private const byte MonitorLevel = 0x19;
        internal const byte MuteProperty = 0x55;
        internal const int MaximumMonitorLevel = 15;

        private readonly object gate = new object();
        private int hardwareMute = -1;
        private int? requestedLevel;
        private int requestRevision;
        private int failedRevision = -1;
        private MonitorSettings original;
        private MonitorSettings applied;
        private string receiver;
        private long retryAt;
        private readonly Stopwatch clock = Stopwatch.StartNew();
        private string monitorError;

        internal bool? Muted
        {
            get
            {
                int value = Volatile.Read(ref hardwareMute);
                return value < 0 ? (bool?)null : value != 0;
            }
        }

        internal event Action HardwareMuteChanged;

        internal void ReportMute(bool? value)
        {
            int next = value.HasValue ? (value.Value ? 1 : 0) : -1;
            if (Interlocked.Exchange(ref hardwareMute, next) != next)
            {
                Action changed = HardwareMuteChanged;
                if (changed != null)
                    changed();
            }
        }

        internal void SetTestLevel(int? level)
        {
            lock (gate)
            {
                if (requestedLevel == level)
                    return;
                requestedLevel = level;
                requestRevision++;
                monitorError = null;
            }
        }

        internal string TestStatus
        {
            get
            {
                lock (gate)
                {
                    if (monitorError != null)
                        return monitorError;
                    if (requestedLevel.HasValue)
                        return Matches(applied, requestedLevel.Value) ? "Прослушивание включено." : "Подключаем прослушивание…";
                    return original != null ? "Восстанавливаем настройки прослушивания…" : null;
                }
            }
        }

        internal bool HasChanges
        {
            get { lock (gate) return original != null; }
        }

        internal async Task WaitForRestoreAsync()
        {
            var elapsed = Stopwatch.StartNew();
            while (HasChanges && elapsed.ElapsedMilliseconds < 4200)
                await Task.Delay(75);
        }

        internal void ReceiverUnavailable()
        {
            ReportMute(null);
            SetTestLevel(null);
        }

        internal void ServiceMonitor(string path, Func<bool> canAccess, Func<byte, int?> read, Func<byte, int, bool> write)
        {
            int? level;
            int revision;
            MonitorSettings before;
            MonitorSettings expected;
            lock (gate)
            {
                level = requestedLevel;
                revision = requestRevision;
                before = original;
                expected = applied;
                if (before == null && (!level.HasValue || failedRevision == revision))
                    return;
                if (before != null && !String.Equals(path, receiver, StringComparison.OrdinalIgnoreCase))
                    return;
                if (before != null && clock.ElapsedMilliseconds < retryAt)
                    return;
                if (level.HasValue && Matches(expected, level.Value))
                    return;
            }
            if (!canAccess())
                return;

            if (before == null)
            {
                int? enabled = read(MonitorEnabled);
                int? volume = read(MonitorLevel);
                if (!Valid(enabled, volume))
                {
                    Fail(revision, "Гарнитура не подтвердила состояние прослушивания.");
                    return;
                }
                before = new MonitorSettings(enabled.Value, volume.Value, true);
                lock (gate)
                {
                    if (requestRevision != revision)
                        return;
                    original = before;
                    receiver = path;
                    applied = expected = before;
                }
            }

            if (!level.HasValue || failedRevision == revision)
            {
                Restore(before, expected, read, write);
                return;
            }

            if (!IsRequested(revision))
                return;
            if (!expected.Confirmed)
            {
                int? enabled = read(MonitorEnabled);
                int? volume = read(MonitorLevel);
                if (!Valid(enabled, volume))
                {
                    Fail(revision, "Гарнитура не подтвердила состояние прослушивания.");
                    return;
                }
                expected = new MonitorSettings(enabled.Value, volume.Value, true);
                if (!IsRequested(revision))
                    return;
            }
            var target = new MonitorSettings(1, level.Value, false);
            bool confirmed = ApplyProperty(MonitorLevel, target.Level, expected.Level, read, write);
            int lastLevel = target.Level;
            int lastEnabled = expected.Enabled;
            if (confirmed && IsRequested(revision))
            {
                lastEnabled = target.Enabled;
                confirmed = ApplyProperty(MonitorEnabled, target.Enabled, expected.Enabled, read, write);
            }
            else
                confirmed = false;
            lock (gate)
            {
                applied = new MonitorSettings(lastEnabled, lastLevel, confirmed);
                if (!confirmed)
                    Fail(revision, "Гарнитура не подтвердила настройку прослушивания.");
            }
        }

        private void Restore(MonitorSettings before, MonitorSettings expected, Func<byte, int?> read, Func<byte, int, bool> write)
        {
            int? enabled = read(MonitorEnabled);
            int? level = read(MonitorLevel);
            bool restored = false;
            if (Valid(enabled, level))
            {
                // Restore only values that still match our last attempted settings.
                int restoreEnabled = enabled == expected.Enabled ? before.Enabled : enabled.Value;
                int restoreLevel = level == expected.Level ? before.Level : level.Value;
                if (restoreEnabled == 0)
                    restored = ApplyProperty(MonitorEnabled, restoreEnabled, enabled.Value, read, write) &&
                        ApplyProperty(MonitorLevel, restoreLevel, level.Value, read, write);
                else
                    restored = ApplyProperty(MonitorLevel, restoreLevel, level.Value, read, write) &&
                        ApplyProperty(MonitorEnabled, restoreEnabled, enabled.Value, read, write);
            }
            lock (gate)
            {
                if (restored)
                {
                    original = applied = null;
                    receiver = null;
                    retryAt = 0;
                    if (!requestedLevel.HasValue)
                        monitorError = null;
                }
                else
                {
                    retryAt = clock.ElapsedMilliseconds + 1500;
                    monitorError = "Не удалось восстановить прослушивание. Проверьте связь с гарнитурой.";
                }
            }
        }

        private void Fail(int revision, string message)
        {
            lock (gate)
            {
                if (requestRevision == revision)
                {
                    failedRevision = revision;
                    monitorError = message;
                }
            }
        }

        private bool IsRequested(int revision)
        {
            lock (gate) return requestRevision == revision;
        }

        private static bool Valid(int? enabled, int? level)
        {
            return (enabled == 0 || enabled == 1) && level >= 0 && level <= MaximumMonitorLevel;
        }

        private static bool Matches(MonitorSettings actual, int level)
        {
            return actual != null && actual.Confirmed && actual.Enabled == 1 && actual.Level == level;
        }

        private static bool ApplyProperty(byte property, int desired, int current, Func<byte, int?> read,
            Func<byte, int, bool> write)
        {
            return desired == current || (write((byte)(property | 0x80), desired) && read(property) == desired);
        }

        private sealed class MonitorSettings
        {
            internal readonly int Enabled, Level;
            internal readonly bool Confirmed;

            internal MonitorSettings(int enabled, int level, bool confirmed)
            {
                Enabled = enabled;
                Level = level;
                Confirmed = confirmed;
            }
        }
    }
}
