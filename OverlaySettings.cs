using System;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Windows.Forms;

namespace BarracudaOverlay
{
    internal enum OverlayCorner { TopRight, TopLeft, BottomRight, BottomLeft }
    internal enum DisconnectAnimation { DoublePulse, SignalGlitch }
    internal enum RestoreAnimation { RunningOutline, GreenWave }
    internal enum TrayIconMode { Separate, Shared }
    internal enum TrayDesign { Classic, Windows11, Battery }

    internal sealed class OverlaySettings
    {
        private const Keys DefaultModeHotkey = Keys.Control | Keys.F2;
        private const int DefaultMonitorLevel = 6;
        internal const int MaximumTransparency = 70;
        private static readonly string SettingsPath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "PeripheralBatteryOverlay", "settings.ini");

        public readonly OverlayCorner Corner;
        public readonly Keys Hotkey;
        public readonly Keys MoveHotkey;
        public readonly Keys ModeHotkey;
        public readonly Keys MicrophoneHotkey;
        public readonly Point? CustomPosition;
        public readonly DisconnectAnimation HeadsetDisconnectAnimation;
        public readonly RestoreAnimation HeadsetRestoreAnimation;
        public readonly TrayIconMode TrayMode;
        public readonly TrayDesign TrayAppearance;
        public readonly bool ShowRuntime;
        public readonly bool ShowDpi;
        public readonly bool CloseSynapseAtStartup;
        public readonly bool OverlayHidden;
        public readonly int MonitorLevel;
        public readonly bool OverlayTopMost;
        public readonly int OverlayTransparency;
        internal byte OverlayAlpha { get { return (byte)Math.Round(byte.MaxValue * (100 - OverlayTransparency) / 100.0); } }

        public OverlaySettings(OverlayCorner corner, Keys hotkey, Keys moveHotkey, Keys modeHotkey, Point? customPosition,
            DisconnectAnimation headsetDisconnectAnimation, RestoreAnimation headsetRestoreAnimation, TrayIconMode trayMode)
            : this(corner, hotkey, moveHotkey, modeHotkey, customPosition, headsetDisconnectAnimation,
                headsetRestoreAnimation, trayMode, false, false, DefaultMonitorLevel) { }

        internal OverlaySettings(OverlayCorner corner, Keys hotkey, Keys moveHotkey, Keys modeHotkey, Point? customPosition,
            DisconnectAnimation headsetDisconnectAnimation, RestoreAnimation headsetRestoreAnimation, TrayIconMode trayMode,
            bool showRuntime, bool overlayHidden, int monitorLevel, Keys microphoneHotkey = Keys.None,
            bool overlayTopMost = false, int overlayTransparency = 0, TrayDesign trayAppearance = TrayDesign.Classic,
            bool showDpi = true, bool closeSynapseAtStartup = false)
        {
            Corner = corner;
            Hotkey = hotkey;
            MoveHotkey = moveHotkey;
            ModeHotkey = modeHotkey;
            MicrophoneHotkey = microphoneHotkey;
            CustomPosition = customPosition;
            HeadsetDisconnectAnimation = headsetDisconnectAnimation;
            HeadsetRestoreAnimation = headsetRestoreAnimation;
            TrayMode = trayMode;
            TrayAppearance = trayAppearance;
            ShowRuntime = showRuntime;
            ShowDpi = showDpi;
            CloseSynapseAtStartup = closeSynapseAtStartup;
            OverlayHidden = overlayHidden;
            MonitorLevel = monitorLevel;
            OverlayTopMost = overlayTopMost;
            OverlayTransparency = overlayTransparency;
        }

        public static OverlaySettings Load() { return Load(null); }

        internal static OverlaySettings Load(string path)
        {
            OverlayCorner corner = OverlayCorner.TopRight;
            Keys hotkey = Keys.None;
            Keys moveHotkey = Keys.None;
            Keys modeHotkey = DefaultModeHotkey;
            Keys microphoneHotkey = Keys.None;
            DisconnectAnimation disconnectAnimation = DisconnectAnimation.DoublePulse;
            RestoreAnimation restoreAnimation = RestoreAnimation.GreenWave;
            TrayIconMode trayMode = TrayIconMode.Separate;
            TrayDesign trayAppearance = TrayDesign.Classic;
            bool showRuntime = false;
            bool showDpi = true;
            bool closeSynapseAtStartup = false;
            bool overlayHidden = false;
            bool overlayTopMost = false;
            int overlayTransparency = 0;
            int monitorLevel = DefaultMonitorLevel;
            int x = 0;
            int y = 0;
            bool hasX = false;
            bool hasY = false;
            try
            {
                foreach (string line in File.ReadAllLines(path ?? SettingsPath))
                {
                    string[] entry = line.Split(new[] { '=' }, 2);
                    if (entry.Length != 2)
                        continue;

                    OverlayCorner savedCorner;
                    DisconnectAnimation savedAnimation;
                    RestoreAnimation savedRestoreAnimation;
                    TrayIconMode savedTrayMode;
                    TrayDesign savedTrayAppearance;
                    int savedHotkey;
                    int savedLevel;
                    bool savedFlag;
                    if (entry[0] == "Corner" && Enum.TryParse(entry[1], out savedCorner) &&
                        Enum.IsDefined(typeof(OverlayCorner), savedCorner))
                        corner = savedCorner;
                    if (entry[0] == "HeadsetDisconnectAnimation" && Enum.TryParse(entry[1], out savedAnimation) &&
                        Enum.IsDefined(typeof(DisconnectAnimation), savedAnimation))
                        disconnectAnimation = savedAnimation;
                    if (entry[0] == "HeadsetRestoreAnimation" && Enum.TryParse(entry[1], out savedRestoreAnimation) &&
                        Enum.IsDefined(typeof(RestoreAnimation), savedRestoreAnimation))
                        restoreAnimation = savedRestoreAnimation;
                    if (entry[0] == "TrayMode" && Enum.TryParse(entry[1], out savedTrayMode) &&
                        Enum.IsDefined(typeof(TrayIconMode), savedTrayMode))
                        trayMode = savedTrayMode;
                    if (entry[0] == "TrayDesign" && Enum.TryParse(entry[1], out savedTrayAppearance) &&
                        Enum.IsDefined(typeof(TrayDesign), savedTrayAppearance))
                        trayAppearance = savedTrayAppearance;
                    if (entry[0] == "ShowDpi" && Boolean.TryParse(entry[1], out savedFlag))
                        showDpi = savedFlag;
                    if (entry[0] == "CloseSynapseAtStartup" && Boolean.TryParse(entry[1], out savedFlag))
                        closeSynapseAtStartup = savedFlag;
                    if (entry[0] == "ShowRuntime" && Boolean.TryParse(entry[1], out savedFlag))
                        showRuntime = savedFlag;
                    if (entry[0] == "OverlayHidden" && Boolean.TryParse(entry[1], out savedFlag))
                        overlayHidden = savedFlag;
                    if (entry[0] == "OverlayTopMost" && Boolean.TryParse(entry[1], out savedFlag))
                        overlayTopMost = savedFlag;
                    if (entry[0] == "OverlayTransparency" && int.TryParse(entry[1], NumberStyles.Integer,
                        CultureInfo.InvariantCulture, out savedLevel) && savedLevel >= 0 && savedLevel <= MaximumTransparency)
                        overlayTransparency = savedLevel;
                    if (entry[0] == "MonitorLevel" && int.TryParse(entry[1], NumberStyles.Integer,
                        CultureInfo.InvariantCulture, out savedLevel) && savedLevel >= 0 &&
                        savedLevel <= HeadsetMicrophone.MaximumMonitorLevel)
                        monitorLevel = savedLevel;
                    if ((entry[0] == "Hotkey" || entry[0] == "MoveHotkey" || entry[0] == "ModeHotkey" ||
                        entry[0] == "MicrophoneHotkey") &&
                        int.TryParse(entry[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out savedHotkey) &&
                        (savedHotkey == 0 || IsHotkey((Keys)savedHotkey)))
                    {
                        if (entry[0] == "Hotkey")
                            hotkey = (Keys)savedHotkey;
                        else if (entry[0] == "MoveHotkey")
                            moveHotkey = (Keys)savedHotkey;
                        else if (entry[0] == "ModeHotkey")
                            modeHotkey = (Keys)savedHotkey;
                        else
                            microphoneHotkey = (Keys)savedHotkey;
                    }
                    if (entry[0] == "PositionX")
                        hasX = int.TryParse(entry[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out x);
                    if (entry[0] == "PositionY")
                        hasY = int.TryParse(entry[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out y);
                }
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            Point? customPosition = hasX && hasY ? new Point(x, y) : (Point?)null;
            if (moveHotkey == hotkey)
                moveHotkey = Keys.None;
            if (modeHotkey == hotkey || modeHotkey == moveHotkey)
                modeHotkey = Keys.None;
            if (microphoneHotkey == hotkey || microphoneHotkey == moveHotkey || microphoneHotkey == modeHotkey)
                microphoneHotkey = Keys.None;
            return new OverlaySettings(corner, hotkey, moveHotkey, modeHotkey, customPosition, disconnectAnimation,
                restoreAnimation, trayMode, showRuntime, overlayHidden, monitorLevel, microphoneHotkey,
                overlayTopMost, overlayTransparency, trayAppearance, showDpi, closeSynapseAtStartup);
        }

        internal void Save(string path)
        {
            path = path ?? SettingsPath;
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            string staged = path + ".tmp";
            File.WriteAllLines(staged, new[] {
                "Corner=" + Corner,
                "Hotkey=" + ((int)Hotkey).ToString(CultureInfo.InvariantCulture),
                "MoveHotkey=" + ((int)MoveHotkey).ToString(CultureInfo.InvariantCulture),
                "ModeHotkey=" + ((int)ModeHotkey).ToString(CultureInfo.InvariantCulture),
                "MicrophoneHotkey=" + ((int)MicrophoneHotkey).ToString(CultureInfo.InvariantCulture),
                "HeadsetDisconnectAnimation=" + HeadsetDisconnectAnimation,
                "HeadsetRestoreAnimation=" + HeadsetRestoreAnimation,
                "TrayMode=" + TrayMode,
                "TrayDesign=" + TrayAppearance,
                "ShowRuntime=" + ShowRuntime,
                "ShowDpi=" + ShowDpi,
                "CloseSynapseAtStartup=" + CloseSynapseAtStartup,
                "OverlayHidden=" + OverlayHidden,
                "OverlayTopMost=" + OverlayTopMost,
                "OverlayTransparency=" + OverlayTransparency.ToString(CultureInfo.InvariantCulture),
                "MonitorLevel=" + MonitorLevel.ToString(CultureInfo.InvariantCulture),
                "PositionX=" + (CustomPosition.HasValue ? CustomPosition.Value.X.ToString(CultureInfo.InvariantCulture) : ""),
                "PositionY=" + (CustomPosition.HasValue ? CustomPosition.Value.Y.ToString(CultureInfo.InvariantCulture) : "")
            });
            if (File.Exists(path))
                File.Replace(staged, path, null);
            else
                File.Move(staged, path);
        }

        internal OverlaySettings WithPosition(Point position)
        {
            return new OverlaySettings(Corner, Hotkey, MoveHotkey, ModeHotkey, position, HeadsetDisconnectAnimation,
                HeadsetRestoreAnimation, TrayMode, ShowRuntime, OverlayHidden, MonitorLevel, MicrophoneHotkey,
                OverlayTopMost, OverlayTransparency, TrayAppearance, ShowDpi, CloseSynapseAtStartup);
        }

        internal OverlaySettings WithPreferences(bool? showRuntime = null, bool? overlayHidden = null, int? monitorLevel = null)
        {
            return new OverlaySettings(Corner, Hotkey, MoveHotkey, ModeHotkey, CustomPosition, HeadsetDisconnectAnimation,
                HeadsetRestoreAnimation, TrayMode, showRuntime ?? ShowRuntime, overlayHidden ?? OverlayHidden,
                monitorLevel ?? MonitorLevel, MicrophoneHotkey, OverlayTopMost, OverlayTransparency, TrayAppearance, ShowDpi, CloseSynapseAtStartup);
        }

        public Point Locate(Rectangle workArea, Size size)
        {
            int margin = size.Height / 4;
            bool left = Corner == OverlayCorner.TopLeft || Corner == OverlayCorner.BottomLeft;
            bool bottom = Corner == OverlayCorner.BottomRight || Corner == OverlayCorner.BottomLeft;
            int x = left ? workArea.Left + margin : workArea.Right - size.Width - margin;
            int y = bottom ? workArea.Bottom - size.Height - margin : workArea.Top + margin;
            if (CustomPosition.HasValue)
            {
                x = CustomPosition.Value.X;
                y = CustomPosition.Value.Y;
            }
            x = Math.Max(workArea.Left, Math.Min(x, workArea.Right - size.Width));
            y = Math.Max(workArea.Top, Math.Min(y, workArea.Bottom - size.Height));
            return new Point(x, y);
        }

        public static bool IsHotkey(Keys hotkey)
        {
            Keys prefix = PrefixKey(hotkey);
            hotkey &= ~PrefixMask;
            return IsSingleHotkey(hotkey) &&
                (prefix == Keys.None || (IsSingleHotkey(prefix) && prefix > Keys.XButton2 && prefix != (hotkey & Keys.KeyCode)));
        }

        private const Keys PrefixMask = unchecked((Keys)0xFF000000);

        // The high byte stores the optional first ordinary key. Existing INI values use only the lower bits.
        public static Keys PrefixKey(Keys shortcut) { return (Keys)((uint)shortcut >> 24); }

        public static Keys WithPrefix(Keys shortcut, Keys prefix) { return shortcut | (Keys)((int)prefix << 24); }

        private static bool IsSingleHotkey(Keys hotkey)
        {
            Keys key = hotkey & Keys.KeyCode;
            const Keys modifiers = Keys.Alt | Keys.Control | Keys.Shift;
            return (hotkey & ~(Keys.KeyCode | modifiers)) == Keys.None &&
                key > Keys.None && (int)key < 255 &&
                key != Keys.ControlKey && key != Keys.LControlKey && key != Keys.RControlKey &&
                key != Keys.ShiftKey && key != Keys.LShiftKey && key != Keys.RShiftKey &&
                key != Keys.Menu && key != Keys.LMenu && key != Keys.RMenu && key != Keys.LWin && key != Keys.RWin;
        }
    }
}
