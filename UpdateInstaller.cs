using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace BarracudaOverlay
{
    internal sealed class UpdateInstaller
    {
        private const string Prefix = ".not-synapse-update-";
        private const string Worker = "apply.exe";
        private const string ReadyPrefix = @"Local\NotSynapseUpdateReady-";
        internal const string GateName = @"Local\NotSynapseUpdateInProgress";
        private readonly Guid id;
        private readonly int workerPid;
        private readonly long workerStart;
        internal readonly UpdateState State;

        private UpdateInstaller(Guid id, int workerPid, long workerStart, UpdateState state)
        {
            this.id = id;
            this.workerPid = workerPid;
            this.workerStart = workerStart;
            State = state;
        }

        internal static string GetDirectory(Guid id)
        {
            return Path.Combine(Path.GetDirectoryName(Application.ExecutablePath), Prefix + id.ToString("N"));
        }

        internal static void Stage(UpdateRelease release, string directory, IProgress<int> progress, CancellationToken token)
        {
            Directory.CreateDirectory(directory);
            release.Download(Path.Combine(directory, UpdateRelease.Asset), progress, token);
            token.ThrowIfCancellationRequested();
            File.WriteAllBytes(Path.Combine(directory, UpdateRelease.Manifest), release.Envelope);
            File.Copy(Application.ExecutablePath, Path.Combine(directory, Worker));
        }

        internal static void StartWorker(Guid id)
        {
            using (Process current = Process.GetCurrentProcess())
            using (Process worker = Launch(Path.Combine(GetDirectory(id), Worker),
                "--apply-update " + InstanceArguments(id, current) + " \"" + Path.GetFileName(Application.ExecutablePath) + "\""))
            {
            }
        }

        internal static bool TryRunWorker(string[] args)
        {
            if (args.Length == 0 || args[0] != "--apply-update")
                return false;
            Guid id;
            int pid;
            long start;
            string executable = Application.ExecutablePath;
            string directory = Path.GetDirectoryName(executable);
            if (args.Length == 5 && ReadInstanceArguments(args, out id, out pid, out start) &&
                Path.GetFileName(executable) == Worker && Path.GetFileName(directory) == Prefix + id.ToString("N") &&
                args[4].Length > 4 && args[4].EndsWith(".exe", StringComparison.OrdinalIgnoreCase) &&
                args[4].IndexOfAny(Path.GetInvalidFileNameChars()) < 0 && args[4][0] != '.')
            {
                string target = Path.Combine(Path.GetDirectoryName(directory), args[4]);
                Apply(id, pid, start, directory, target);
            }
            return true;
        }

        internal static UpdateInstaller ReadStartup(string[] args)
        {
            Guid id;
            int pid;
            long start;
            if ((args.Length != 4 && args.Length != 5) || !ReadInstanceArguments(args, out id, out pid, out start))
                return null;
            if (args[0] == "--update-start" && args.Length == 5 && args[4] == AppChangelog.CurrentVersion)
                return new UpdateInstaller(id, pid, start, UpdateState.Installed);
            if (args.Length == 4 && args[0] == "--update-restored")
                return new UpdateInstaller(id, pid, start, UpdateState.Restored);
            if (args.Length == 4 && args[0] == "--update-failed")
                return new UpdateInstaller(id, pid, start, UpdateState.InstallError);
            return null;
        }

        internal void ConfirmStartup()
        {
            if (State == UpdateState.Installed)
            {
                EventWaitHandle ready;
                if (!EventWaitHandle.TryOpenExisting(ReadyPrefix + id.ToString("N"), out ready))
                    return;
                using (ready)
                    ready.Set();
            }
            Task.Run(delegate
            {
                if (WaitForExit(workerPid, workerStart, 45000))
                    Cleanup(GetDirectory(id));
            });
        }

        internal static bool TryEnter(Mutex mutex)
        {
            try { return mutex.WaitOne(0); }
            catch (AbandonedMutexException) { return true; }
        }

        private static void Apply(Guid id, int parentPid, long parentStart, string directory, string target)
        {
            string backup = target + ".previous";
            string candidate = Path.Combine(directory, UpdateRelease.Asset);
            bool replaced = false;
            using (var gate = new Mutex(false, GateName))
            {
                if (!TryEnter(gate))
                    return;
                try
                {
                    if (!WaitForExit(parentPid, parentStart, 45000))
                    {
                        ShowError("Текущая версия ещё работает. Обновление отложено.");
                        return;
                    }
                    using (var original = File.OpenRead(target))
                    using (var worker = File.OpenRead(Application.ExecutablePath))
                    {
                        if (UpdateRelease.Hash(original) != UpdateRelease.Hash(worker))
                            throw new InvalidDataException("The original executable changed.");
                    }
                    string manifest = Path.Combine(directory, UpdateRelease.Manifest);
                    if (new FileInfo(manifest).Length > UpdateRelease.ManifestLimit)
                        throw new InvalidDataException();
                    UpdateRelease release = UpdateRelease.Parse(File.ReadAllBytes(manifest));
                    if (release.Version <= UpdateRelease.CurrentVersion)
                        throw new InvalidDataException("The candidate is not newer.");
                    release.VerifyFile(candidate);
                    File.Replace(candidate, target, backup, true);
                    replaced = true;

                    if (StartAndConfirm(id, target, release.Version))
                        return;
                    Restore(backup, target);
                    replaced = false;
                    Restart(id, target, "--update-restored");
                }
                catch (Exception ex)
                {
                    if (!IsInstallFailure(ex))
                        throw;
                    try
                    {
                        if (replaced || (!File.Exists(target) && File.Exists(backup)))
                        {
                            Restore(backup, target);
                            Restart(id, target, "--update-restored");
                        }
                        else
                            Restart(id, target, "--update-failed");
                    }
                    catch (Exception recoveryError)
                    {
                        if (!IsInstallFailure(recoveryError))
                            throw;
                        ShowError("Не удалось запустить прежнюю версию. Если файл резервной копии сохранился, его можно восстановить: " + backup);
                    }
                }
                finally { gate.ReleaseMutex(); }
            }
        }

        private static bool StartAndConfirm(Guid id, string target, Version version)
        {
            using (var ready = new EventWaitHandle(false, EventResetMode.ManualReset, ReadyPrefix + id.ToString("N")))
            using (Process current = Process.GetCurrentProcess())
            using (Process next = Launch(target, "--update-start " + InstanceArguments(id, current) + " " + version.ToString(3)))
            {
                var elapsed = Stopwatch.StartNew();
                while (elapsed.ElapsedMilliseconds < 15000)
                {
                    if (next.HasExited)
                        return false;
                    if (ready.WaitOne(200))
                        return !next.WaitForExit(500);
                }
                if (!next.HasExited && !(next.CloseMainWindow() && next.WaitForExit(4500)))
                {
                    try { next.Kill(); }
                    catch (InvalidOperationException) { if (!next.HasExited) throw; }
                    if (!next.WaitForExit(5000))
                        throw new IOException("The unconfirmed executable is still running.");
                }
                return false;
            }
        }

        private static void Restore(string backup, string target)
        {
            string restored = backup + ".restore-" + Guid.NewGuid().ToString("N");
            File.Copy(backup, restored);
            try
            {
                if (File.Exists(target))
                    File.Replace(restored, target, null, true);
                else
                    File.Move(restored, target);
            }
            finally { DeleteFile(restored); }
        }

        private static void Restart(Guid id, string target, string command)
        {
            using (Process current = Process.GetCurrentProcess())
            using (Process restarted = Launch(target, command + " " + InstanceArguments(id, current)))
            {
            }
        }

        private static Process Launch(string executable, string arguments)
        {
            var start = new ProcessStartInfo(executable, arguments) {
                UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(executable)
            };
            Process process = Process.Start(start);
            if (process == null)
                throw new IOException("Could not start " + Path.GetFileName(executable));
            return process;
        }

        private static string InstanceArguments(Guid id, Process process)
        {
            return id.ToString("N") + " " + process.Id.ToString(CultureInfo.InvariantCulture) + " " +
                process.StartTime.ToUniversalTime().Ticks.ToString(CultureInfo.InvariantCulture);
        }

        private static bool ReadInstanceArguments(string[] args, out Guid id, out int pid, out long start)
        {
            bool validId = Guid.TryParseExact(args[1], "N", out id);
            bool validPid = Int32.TryParse(args[2], NumberStyles.None, CultureInfo.InvariantCulture, out pid);
            bool validTime = Int64.TryParse(args[3], NumberStyles.None, CultureInfo.InvariantCulture, out start);
            return validId && validPid && pid > 0 && validTime && start > 0;
        }

        private static bool WaitForExit(int pid, long start, int milliseconds)
        {
            try
            {
                using (Process process = Process.GetProcessById(pid))
                    return process.HasExited || process.StartTime.ToUniversalTime().Ticks != start || process.WaitForExit(milliseconds);
            }
            catch (ArgumentException) { return true; }
            catch (InvalidOperationException) { return true; }
        }

        internal static void Cleanup(string directory)
        {
            DeleteFile(Path.Combine(directory, UpdateRelease.Asset));
            DeleteFile(Path.Combine(directory, UpdateRelease.Manifest));
            DeleteFile(Path.Combine(directory, Worker));
            try { Directory.Delete(directory); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        private static void DeleteFile(string path)
        {
            try { File.Delete(path); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        private static bool IsInstallFailure(Exception ex)
        {
            return UpdateRelease.IsExpected(ex) || ex is Win32Exception;
        }

        private static void ShowError(string message)
        {
            MessageBox.Show(message, "Обновление " + AppBrand.Name, MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }
}
