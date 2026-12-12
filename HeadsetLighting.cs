using System;
using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using Microsoft.Win32.SafeHandles;

namespace BarracudaOverlay
{
    internal static class HeadsetLighting
    {
        private const ushort VendorId = 0x1532;
        private const ushort ProductId = 0x0574;
        private const ushort LampArrayPage = 0x59;
        private const int FeatureLength = 51;
        private const byte LampCount = 6;
        private const uint HeadsetKind = 11;
        private const byte AttributesReport = 0x31;
        private const byte MultiUpdateReport = 0x34;
        private const byte ControlReport = 0x36;
        private const string SynapseMessage = "Закройте Razer Synapse, чтобы управлять подсветкой из оверлея.";

        public static string SetEnabled(bool enabled, CancellationToken cancellation)
        {
            if (cancellation.IsCancellationRequested)
                return null;
            if (Battery.SynapseRunning())
                return SynapseMessage;

            try
            {
                string receiver = null;
                foreach (string path in Battery.PresentHidPaths())
                {
                    if (path.IndexOf("vid_1532&pid_0574", StringComparison.OrdinalIgnoreCase) < 0)
                        continue;
                    using (SafeFileHandle handle = Battery.OpenHid(path))
                    {
                        if (handle.IsInvalid || !IsHeadsetLampArray(handle))
                            continue;
                    }
                    if (receiver != null)
                        return "Обнаружено несколько USB-приёмников Barracuda X Chroma.";
                    receiver = path;
                }

                if (receiver == null)
                    return "USB-интерфейс подсветки Barracuda X Chroma не найден.";

                using (SafeFileHandle handle = Battery.OpenHid(receiver, FileAccess.ReadWrite))
                {
                    if (handle.IsInvalid || !IsHeadsetLampArray(handle))
                        return "Нет доступа к USB-интерфейсу подсветки.";

                    var attributes = new byte[FeatureLength];
                    attributes[0] = AttributesReport;
                    if (!HidD_GetFeature(handle, attributes, attributes.Length) || attributes[0] != AttributesReport ||
                        BitConverter.ToUInt16(attributes, 1) != LampCount || BitConverter.ToUInt32(attributes, 15) != HeadsetKind)
                        return "USB-приёмник не подтвердил параметры подсветки Barracuda X Chroma.";

                    if (cancellation.IsCancellationRequested)
                        return null;
                    if (Battery.SynapseRunning())
                        return SynapseMessage;

                    var control = new byte[FeatureLength];
                    control[0] = ControlReport; // AutonomousMode = 0: the host supplies the colors.
                    if (!HidD_SetFeature(handle, control, control.Length))
                        return "USB-приёмник не принял команду управления подсветкой.";

                    byte[] update = CreateUpdate(enabled);
                    if (!HidD_SetFeature(handle, update, update.Length))
                    {
                        // Return control to the receiver if taking control succeeded but the frame failed.
                        control[1] = 1;
                        if (!Battery.SynapseRunning())
                            HidD_SetFeature(handle, control, control.Length);
                        return "USB-приёмник не принял команду изменения подсветки.";
                    }
                    return null;
                }
            }
            catch (Win32Exception)
            {
                return "Не удалось открыть интерфейс подсветки Barracuda X Chroma.";
            }
        }

        private static bool IsHeadsetLampArray(SafeFileHandle handle)
        {
            Battery.HidAttributes attributes;
            if (!Battery.ReadAttributes(handle, out attributes) ||
                attributes.VendorId != VendorId || attributes.ProductId != ProductId)
                return false;

            Battery.HidCaps caps = Battery.ReadCaps(handle);
            return caps.UsagePage == LampArrayPage && caps.Usage == 1 && caps.InputLength == 0 &&
                caps.OutputLength == 0 && caps.FeatureLength == FeatureLength;
        }

        private static byte[] CreateUpdate(bool enabled)
        {
            var report = new byte[FeatureLength];
            report[0] = MultiUpdateReport;
            report[1] = LampCount;
            report[2] = 1; // LampUpdateComplete
            const int lampIdsOffset = 3;
            const int colorsOffset = lampIdsOffset + 8 * 2;
            byte color = enabled ? (byte)64 : (byte)0;
            byte intensity = enabled ? (byte)255 : (byte)0;
            for (byte lamp = 0; lamp < LampCount; lamp++)
            {
                report[lampIdsOffset + 2 * lamp] = lamp;
                int offset = colorsOffset + 4 * lamp;
                report[offset] = report[offset + 1] = report[offset + 2] = color;
                report[offset + 3] = intensity;
            }
            return report;
        }

        [DllImport("hid.dll")]
        [return: MarshalAs(UnmanagedType.U1)]
        private static extern bool HidD_GetFeature(SafeFileHandle handle, [In, Out] byte[] report, int length);

        [DllImport("hid.dll")]
        [return: MarshalAs(UnmanagedType.U1)]
        private static extern bool HidD_SetFeature(SafeFileHandle handle, byte[] report, int length);
    }
}
