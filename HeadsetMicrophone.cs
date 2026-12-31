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
        private bool testOpen;
        private PermanentRequest permanent;
        private string liveReceiver;
        private int generation;

        internal sealed class PermanentState
        {
            internal readonly bool Enabled;
            internal readonly int Level, Generation;
            internal PermanentState(bool enabled, int level, int generation)
            {
                Enabled = enabled;
                Level = level;
                Generation = generation;
            }
        }

        private sealed class PermanentRequest
        {
            internal readonly TaskCompletionSource<PermanentState> Completion = new TaskCompletionSource<PermanentState>();
            internal PermanentState Target, Expected;
            internal CancellationToken Token;
            internal int Generation;
            internal bool InProgress;
        }

        internal bool Testing
        {
            get { lock (gate) return testOpen || requestedLevel.HasValue || original != null; }
        }

        internal bool TryBeginTest()
        {
            lock (gate)
            {
                if (permanent != null || Testing) return false;
                testOpen = true;
                return true;
            }
        }

        internal void EndTest()
        {
            lock (gate)
            {
                testOpen = false;
                SetTestLevel(null);
            }
        }

        internal bool IsCurrent(PermanentState entry)
        {
            lock (gate) return entry != null && entry.Generation == generation && liveReceiver != null;
        }

        internal Task<PermanentState> ReadPermanent(CancellationToken token)
        {
            return Submit(null, null, token);
        }

        internal async Task<bool> ApplyPermanent(bool enabled, int level, CancellationToken token)
        {
            return await CommitPermanent(enabled, level, token, null).ConfigureAwait(false) != null;
        }

        internal Task<PermanentState> CommitPermanent(bool enabled, int level, CancellationToken token, PermanentState expected)
        {
            if (level < 0 || level > MaximumMonitorLevel) return Task.FromResult<PermanentState>(null);
            return Submit(new PermanentState(enabled, level, 0), expected, token);
        }

        private async Task<PermanentState> Submit(PermanentState target, PermanentState expected, CancellationToken token)
        {
            PermanentRequest request;
            lock (gate)
            {
                if (Testing || permanent != null || token.IsCancellationRequested ||
                    (target != null && liveReceiver == null) ||
                    (expected != null && !IsCurrent(expected))) return null;
                permanent = request = new PermanentRequest { Target = target, Expected = expected,
                    Token = token, Generation = generation };
            }
            // Withdraw only an unclaimed request. A started write must finish its verification or rollback.
            var task = request.Completion.Task;
            if (await Task.WhenAny(task, Task.Delay(4200, token)).ConfigureAwait(false) != task)
            {
                lock (gate)
                {
                    if (permanent == request && !request.InProgress)
                    {
                        permanent = null;
                        return null;
                    }
                }
            }
            return await task.ConfigureAwait(false);
        }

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
                if (level.HasValue && (permanent != null || level < 0 || level > MaximumMonitorLevel))
                    return;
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
            get { lock (gate) return original != null || (permanent != null && permanent.Target != null); }
        }

        internal async Task WaitForRestoreAsync()
        {
            var elapsed = Stopwatch.StartNew();
            while (HasChanges && elapsed.ElapsedMilliseconds < 4200)
                await Task.Delay(75);
        }

        internal void ReceiverUnavailable()
        {
            PermanentRequest waiting = null;
            lock (gate)
            {
                liveReceiver = null;
                generation++;
                if (permanent != null && !permanent.InProgress)
                {
                    waiting = permanent;
                    permanent = null;
                }
                SetTestLevel(null);
            }
            if (waiting != null) waiting.Completion.TrySetResult(null);
            ReportMute(null);
        }

        internal void ServiceMonitor(string path, Func<bool> canAccess, Func<byte, int?> read, Func<byte, int, bool> write)
        {
            bool replaced;
            lock (gate) replaced = liveReceiver != null && !String.Equals(path, liveReceiver, StringComparison.OrdinalIgnoreCase);
            if (replaced) ReceiverUnavailable();
            PermanentRequest request;
            lock (gate)
            {
                liveReceiver = path;
                request = permanent;
                if (request != null) request.InProgress = true;
            }
            if (request == null)
            {
                ServiceTest(path, canAccess, key => canAccess() ? read(key) : null,
                    (key, value) => canAccess() && write(key, value));
                return;
            }
            PermanentState result = null;
            try { result = ServicePermanent(request, path, canAccess, read, write); }
            finally
            {
                lock (gate)
                {
                    permanent = null;
                    if (request.Generation != generation) result = null;
                }
                request.Completion.TrySetResult(result);
            }
        }

        private PermanentState ServicePermanent(PermanentRequest request, string path,
            Func<bool> canAccess, Func<byte, int?> read, Func<byte, int, bool> write)
        {
            Func<bool> current = delegate {
                lock (gate) if (request.Generation != generation) return false;
                return !request.Token.IsCancellationRequested && canAccess();
            };
            Func<byte, int?> get = property => current() ? read(property) : null;
            int? enabled = get(MonitorEnabled), level = get(MonitorLevel);
            if (!Valid(enabled, level) || !current()) return null;
            var before = new PermanentState(enabled == 1, level.Value, request.Generation);
            if (request.Target == null) return before;
            if (request.Expected != null &&
                (request.Expected.Enabled != before.Enabled || request.Expected.Level != before.Level)) return null;
            int target = request.Target.Enabled ? 1 : 0;
            int volume = request.Target.Level;
            if (enabled == target && level == volume) return before;

            // Reuse temporary monitor recovery. Only revert fields whose value still matches our attempt.
            lock (gate)
            {
                original = applied = new MonitorSettings(enabled.Value, level.Value, true);
                receiver = path;
            }
            Func<byte, int, bool> set = delegate(byte property, int value) {
                if (!current()) return false;
                lock (gate) applied = new MonitorSettings(property == (MonitorEnabled | 0x80) ? value : applied.Enabled,
                    property == (MonitorLevel | 0x80) ? value : applied.Level, false);
                return write(property, value);
            };
            bool success = false;
            try
            {
                // Disable before changing gain. On enable, set the requested gain first.
                if (target == 0 && !ApplyProperty(MonitorEnabled, 0, enabled.Value, get, set)) return null;
                if (!ApplyProperty(MonitorLevel, volume, level.Value, get, set)) return null;
                if (target == 1 && !ApplyProperty(MonitorEnabled, 1, enabled.Value, get, set)) return null;
                if (get(MonitorEnabled) != target || get(MonitorLevel) != volume || !current()) return null;
                lock (gate)
                {
                    if (generation != request.Generation || request.Token.IsCancellationRequested) return null;
                    success = true;
                    original = applied = null;
                    receiver = monitorError = null;
                    retryAt = 0;
                    request.Generation = ++generation;
                    return new PermanentState(target == 1, volume, generation);
                }
            }
            finally
            {
                if (!success)
                {
                    Func<bool> sameDevice = delegate {
                        lock (gate) if (request.Generation != generation) return false;
                        return canAccess();
                    };
                    if (sameDevice())
                        Restore(original, applied, key => sameDevice() ? read(key) : null,
                            (key, value) => sameDevice() && write(key, value));
                }
            }
        }

        private void ServiceTest(string path, Func<bool> canAccess, Func<byte, int?> read, Func<byte, int, bool> write)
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
