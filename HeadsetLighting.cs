using System;
using System.IO;
using System.Runtime.InteropServices;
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

        internal static SafeFileHandle OpenLamp(string statusPath)
        {
            const string statusCollection = "&mi_03&col04#";
            int position = statusPath.IndexOf(statusCollection, StringComparison.OrdinalIgnoreCase);
            if (position < 0 || Battery.SynapseRunning()) return null;
            string prefix = statusPath.Substring(0, position) + "&mi_03&col05#";
            string instance = statusPath.Substring(position + statusCollection.Length);
            // The collections share the Windows instance prefix; the final ordinal identifies each collection.
            int ordinal = instance.LastIndexOf('&', instance.IndexOf('#') >= 0 ? instance.IndexOf('#') : instance.Length - 1);
            if (ordinal < 0) return null;
            prefix += instance.Substring(0, ordinal + 1);
            string selected = null;
            foreach (string path in Battery.PresentHidPaths())
            {
                if (!path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) continue;
                if (selected != null) return null;
                selected = path;
            }
            if (selected == null) return null;
            SafeFileHandle handle = Battery.OpenHid(selected, FileAccess.ReadWrite);
            if (!handle.IsInvalid && IsHeadsetLampArray(handle))
            {
                var report = new byte[FeatureLength];
                report[0] = AttributesReport;
                if (HidD_GetFeature(handle, report, report.Length) && report[0] == AttributesReport &&
                    BitConverter.ToUInt16(report, 1) == LampCount && BitConverter.ToUInt32(report, 15) == HeadsetKind)
                    return handle;
            }
            handle.Dispose();
            return null;
        }

        internal static bool Control(SafeFileHandle handle, bool autonomous)
        {
            var report = new byte[FeatureLength];
            report[0] = ControlReport;
            report[1] = autonomous ? (byte)1 : (byte)0;
            return !Battery.SynapseRunning() && HidD_SetFeature(handle, report, report.Length);
        }

        internal static bool SetFrame(SafeFileHandle handle, int[] colors)
        {
            if (colors.Length != LampCount || Battery.SynapseRunning()) return false;
            var report = new byte[FeatureLength];
            report[0] = MultiUpdateReport;
            report[1] = LampCount;
            report[2] = 1;
            for (byte zone = 0; zone < LampCount; zone++)
            {
                report[3 + zone * 2] = zone;
                int offset = 19 + zone * 4;
                report[offset] = (byte)(colors[zone] >> 16);
                report[offset + 1] = (byte)(colors[zone] >> 8);
                report[offset + 2] = (byte)colors[zone];
                report[offset + 3] = 255;
            }
            return HidD_SetFeature(handle, report, report.Length);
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

        [DllImport("hid.dll")]
        [return: MarshalAs(UnmanagedType.U1)]
        private static extern bool HidD_GetFeature(SafeFileHandle handle, [In, Out] byte[] report, int length);

        [DllImport("hid.dll")]
        [return: MarshalAs(UnmanagedType.U1)]
        private static extern bool HidD_SetFeature(SafeFileHandle handle, byte[] report, int length);
    }
}
