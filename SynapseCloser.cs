using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.ServiceProcess;
using System.Threading;
using System.Threading.Tasks;

namespace BarracudaOverlay
{
    internal sealed class SynapseCloseResult
    {
        internal readonly bool Success;
        internal readonly string Title;
        internal readonly string Detail;

        internal SynapseCloseResult(bool success, string title, string detail)
        {
            Success = success;
            Title = title;
            Detail = detail;
        }
    }

    internal static class SynapseCloser
    {
        private const int CloseTimeoutMs = 8000;
        private const int WmClose = 0x0010;
        private delegate bool EnumWindowsProc(IntPtr window, IntPtr parameter);

        internal static Task<SynapseCloseResult> CloseAsync(CancellationToken cancellation)
        {
            Process[] processes = Battery.SynapseProcesses();
            if (processes.Length == 0)
                return Task.FromResult(new SynapseCloseResult(true, "Synapse закрыт", "Пресеты доступны"));
            bool engineRequested;
            try { engineRequested = RequestAppEngineExit(processes); }
            catch (Exception error)
            {
                foreach (Process process in processes)
                    process.Dispose();
                return Task.FromResult(new SynapseCloseResult(false, "Synapse ещё запущен", error.Message));
            }
            return Task.Run(() => WaitForExit(processes, engineRequested, cancellation), cancellation);
        }

        private static SynapseCloseResult WaitForExit(Process[] processes, bool engineRequested, CancellationToken cancellation)
        {
            try
            {
                if (!engineRequested)
                {
                    foreach (Process process in processes)
                    {
                        try
                        {
                            if (process.HasExited)
                                continue;
                            process.CloseMainWindow();
                            CloseProcessWindows(process.Id);
                        }
                        catch (InvalidOperationException) { }
                        catch (System.ComponentModel.Win32Exception) { }
                    }
                }
                StopSynapseServices(processes, cancellation);

                var clock = Stopwatch.StartNew();
                while (clock.ElapsedMilliseconds < CloseTimeoutMs)
                {
                    if (cancellation.IsCancellationRequested)
                        return new SynapseCloseResult(false, "Закрытие отменено", "Оверлей завершает работу");
                    if (!Battery.SynapseRunning())
                        return new SynapseCloseResult(true, "Synapse закрыт", "Пресеты доступны");
                    Thread.Sleep(200);
                }
                return new SynapseCloseResult(false, "Synapse ещё запущен", "Не удалось закрыть автоматически. Завершите его вручную.");
            }
            finally
            {
                foreach (Process process in processes)
                    process.Dispose();
            }
        }

        private static bool RequestAppEngineExit(Process[] processes)
        {
            foreach (Process process in processes)
            {
                try
                {
                    if (process.HasExited || process.ProcessName != "RazerAppEngine")
                        continue;
                    string arguments = "/c start \"\" \"" + process.MainModule.FileName + "\" --exit-application";
                    int result = ShellExecute(IntPtr.Zero, "open", "cmd.exe", arguments, null, 0).ToInt32();
                    if (result <= 32)
                        throw new System.ComponentModel.Win32Exception(result);
                    return true;
                }
                catch (InvalidOperationException) { }
            }
            return false;
        }

        private static void StopSynapseServices(Process[] processes, CancellationToken cancellation)
        {
            bool required = false;
            foreach (Process process in processes)
            {
                string name;
                try { name = process.ProcessName; }
                catch (InvalidOperationException) { continue; }
                if (name == "Razer Synapse Service" || name == "Razer Synapse Service Process")
                    required = true;
            }
            if (!required)
                return;

            foreach (ServiceController service in ServiceController.GetServices())
            {
                using (service)
                {
                    if (service.ServiceName != "Razer Synapse Service" && service.DisplayName != "Razer Synapse Service" &&
                        service.ServiceName != "Razer Synapse Service Process" && service.DisplayName != "Razer Synapse Service Process")
                        continue;
                    if (service.Status == ServiceControllerStatus.Stopped || service.Status == ServiceControllerStatus.StopPending)
                        continue;
                    if (!service.CanStop)
                        throw new InvalidOperationException("Служба Razer Synapse не разрешает остановку.");
                    service.Stop();
                    service.WaitForStatus(ServiceControllerStatus.Stopped, TimeSpan.FromSeconds(8));
                }
            }
        }

        private static void CloseProcessWindows(int processId)
        {
            EnumWindows(delegate(IntPtr window, IntPtr parameter)
            {
                int owner;
                GetWindowThreadProcessId(window, out owner);
                if (owner == processId)
                    PostMessage(window, WmClose, IntPtr.Zero, IntPtr.Zero);
                return true;
            }, IntPtr.Zero);
        }

        [DllImport("user32.dll")]
        private static extern bool EnumWindows(EnumWindowsProc callback, IntPtr parameter);

        [DllImport("user32.dll")]
        private static extern int GetWindowThreadProcessId(IntPtr window, out int processId);

        [DllImport("user32.dll")]
        private static extern bool PostMessage(IntPtr window, int message, IntPtr wParam, IntPtr lParam);

        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr ShellExecute(IntPtr window, string operation, string file,
            string parameters, string directory, int showCommand);
    }
}
