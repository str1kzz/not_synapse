// Run from the repository root after Build.ps1 -OutputDirectory .\dist\check:
// & "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /out:dist\check\CheckBasilisk.exe tests\CheckBasilisk.cs
// .\dist\check\CheckBasilisk.exe
using System;
using System.ComponentModel;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;

internal static class CheckBasilisk
{
    const BindingFlags Instance = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
    const BindingFlags Static = BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public;
    static readonly Assembly App = Assembly.LoadFile(BuildPath());

    static string BuildPath()
    {
        string directory = AppDomain.CurrentDomain.BaseDirectory;
        string localBuild = Path.Combine(directory, "Nocturne.exe");
        return File.Exists(localBuild) ? localBuild : Path.Combine(directory, "PeripheralBatteryOverlay.exe");
    }

    static Type T(string name) { return App.GetType("BarracudaOverlay." + name, true); }
    static object Field(object obj, string name) { return obj.GetType().GetField(name, Instance).GetValue(obj); }
    static object Call(object obj, string method, params object[] args)
    {
        return obj.GetType().GetMethod(method, Instance).Invoke(obj, args);
    }
    static object Reader(string name, params object[] args)
    {
        return T("BasiliskCharge").GetMethod(name, Static).Invoke(null, args);
    }
    static void Check(bool ok, string detail) { if (!ok) throw new Exception(detail); }

    sealed class DpiSamples : IProgress<string>
    {
        internal int Count;
        internal string Last;
        public void Report(string value) { Count++; Last = value; }
    }

    static void CheckDpiLoss()
    {
        var samples = new DpiSamples();
        using (var stop = new CancellationTokenSource(5000))
        {
            Func<bool> visible = () => true;
            Func<string> read = () =>
            {
                if (samples.Count == 0) return "800 DPI";
                if (samples.Count == 1) throw new IOException();
                if (samples.Count == 2) return null;
                if (samples.Count == 3) return "1600 DPI";
                return null;
            };
            object[] args = { stop.Token, visible, read, samples, false };
            Reader("WaitForBatteryPoll", args);
            Check(!stop.IsCancellationRequested && samples.Count == 2 && samples.Last == null && !(bool)args[4],
                "Loss of a live DPI reading must prompt an early battery poll");
            // Battery still available. A repeated failure must not cause another immediate poll.
            Reader("WaitForBatteryPoll", args);
            Check(!stop.IsCancellationRequested && samples.Count == 5 && samples.Last == null && !(bool)args[4],
                "Poll early again only after DPI recovers");
        }
    }

    static void DeviceFilter()
    {
        string[] paths = { "hid#vid_1532&pid_00ab&mi_00", "hid#vid_1532&pid_0574",
            "hid#vid_ffff&pid_00ab", "HID#VID_1532&PID_00AA&MI_00" };
        var chosen = (string[])Reader("CandidatePaths", (object)paths);
        Check(chosen.Length == 2 && chosen[0] == paths[3] && chosen[1] == paths[0], "Prefer USB");
        foreach (int[] sample in new[] {
            new[] {0x1532, 0xaa, 1, 2, 91, 1}, new[] {0x1532, 0xab, 1, 2, 91, 1},
            new[] {0x1532, 0x574, 1, 2, 91, 0}, new[] {0xffff, 0xab, 1, 2, 91, 0},
            new[] {0x1532, 0xab, 1, 2, 0, 0}, new[] {0x1532, 0xaa, 1, 6, 91, 0},
            new[] {0x1532, 0xab, 0x59, 1, 51, 0}, new[] {0x1532, 0xcd, 1, 2, 91, 0} })
        {
            object a = Activator.CreateInstance(T("Battery+HidAttributes"));
            object c = Activator.CreateInstance(T("Battery+HidCaps"));
            int i = 0;
            foreach (string key in new[] { "VendorId", "ProductId", "UsagePage", "Usage", "FeatureLength" })
            {
                object target = i < 2 ? a : c;
                target.GetType().GetField(key).SetValue(target, (ushort)sample[i++]);
            }
            Check((bool)Reader("Matches", a, c) == (sample[5] == 1), "HID collection");
        }
    }

    static object Sample(int level, int charging, int corrupt = -1, int synapseAfter = 99, bool cancel = false, string link="USB")
    {
        int sent = 0, received = 0;
        using (var cts = new CancellationTokenSource())
        {
            Func<byte[], bool> send = packet =>
            {
                Check(++sent <= 2 && packet.Length == 91, "Request count or length");
                byte[] expected = new byte[91];
                expected[2] = 31; expected[6] = 2; expected[7] = 7;
                expected[8] = (byte)(sent == 1 ? 128 : 132);
                expected[89] = (byte)(sent == 1 ? 133 : 129);
                Check(BitConverter.ToString(packet) == BitConverter.ToString(expected), "Request bytes");
                if (cancel) cts.Cancel();
                return true;
            };
            Func<byte[], bool> receive = reply =>
            {
                received++;
                if (level < 0 || (received == 2 && charging < 0)) return false;
                reply[1] = 2; reply[2] = 31; reply[6] = 2; reply[7] = 7;
                reply[8] = (byte)(received == 1 ? 128 : 132);
                reply[10] = (byte)(received == 1 ? level : charging);
                if (corrupt >= 0 && corrupt != 89) reply[corrupt] ^= 1;
                for (int i = 3; i <= 88; ++i) reply[89] ^= reply[i];
                if (corrupt == 89) reply[89] ^= 1;
                return true;
            };
            Func<bool> synapse = () => received >= synapseAfter;
            object status = Reader("Read", link, cts.Token, synapse, send, receive, new StringBuilder());
            if (synapseAfter < 2) Check(sent == synapseAfter && received == synapseAfter, "Synapse active");
            if (cancel) Check(sent == 1 && received == 0, "Cancellation");
            return status;
        }
    }

    static void Expect(object status, int? percent, bool charging)
    {
        Check((int?)Field(status, "Percent") == percent && (bool)Field(status, "Charging") == charging, "Battery status");
    }

    static void CheckMeasurement(object status,bool known,bool allowed)
    {
        Check((bool)Field(status,"ChargingKnown")==known,"Unknown charging flag treated as confirmed");
        Check((bool)status.GetType().GetProperty("CanEstimate",Instance).GetValue(status,null)==allowed,"Measurement gate");
    }

    [DllImport("user32.dll")] static extern IntPtr WindowFromPoint(Point p);
    [DllImport("user32.dll")] static extern int GetWindowLong(IntPtr hwnd, int index);

    static bool Animating(object device)
    {
        return (bool)device.GetType().GetProperty("AnimatingLink", Instance).GetValue(device, null);
    }

    static void CheckOverlayColors(Form window, object headset, object mouse)
    {
        object connected = Enum.Parse(T("HeadsetLink"), "Connected");
        foreach (int percent in new[] { 31, 30, 16, 15, 0 })
        {
            Color expected = percent > 30 ? Color.FromArgb(117, 230, 169) :
                percent > 15 ? Color.FromArgb(255, 200, 125) : Color.FromArgb(255, 121, 127);
            foreach (object device in new[] { headset, mouse })
            {
                var reading = Activator.CreateInstance(T("BatteryStatus"), percent, false, "test", connected, null, false);
                Call(window, "SetReading", device, reading);
                var color = (Color)device.GetType().GetProperty("DisplayColor", Instance).GetValue(device, null);
                Check(color == expected && !Animating(device), "Battery threshold " + percent);
            }
        }
    }

    static void Overlay(string path, bool shared, object good, object other, object paused)
    {
        object state = Enum.Parse(T("UpdateState"), "Idle");
        using (var window = (Form)Activator.CreateInstance(T("BatteryOverlay"), Instance, null, new[] {state, path}, null))
        using (var behind = new Form { ShowInTaskbar = false, StartPosition = FormStartPosition.Manual,
            Bounds = new Rectangle(70, 70, 320, 220), FormBorderStyle = FormBorderStyle.None })
        {
            // Suppress real HID readers and update checks before showing the window.
            var events = (EventHandlerList)typeof(Component).GetProperty("Events", Instance).GetValue(window, null);
            object key = typeof(Form).GetField("EVENT_SHOWN", Static).GetValue(null);
            Check(events[key] != null, "Shown handlers");
            events.RemoveHandler(key, events[key]);
            behind.Show();
            window.Location = new Point(90, 90);
            window.Show();
            Application.DoEvents();
            window.Location = new Point(90, 90);
            Check(window.TopMost && (GetWindowLong(window.Handle, -20) & 0x80028) == 0x80028, "Topmost layered transparent window");
            Check(WindowFromPoint(new Point(120, 110)) == behind.Handle, "Click-through");
            object mouse = Field(window, "mouse"), headset = Field(window, "headset");
            var mt = (NotifyIcon)Field(mouse, "tray");
            var ht = (NotifyIcon)Field(headset, "tray");
            var combined = (NotifyIcon)Field(window, "sharedTray");
            Check(combined.Visible == shared && mt.Visible != shared && ht.Visible != shared, "Tray mode");
            CheckOverlayColors(window, headset, mouse);
            Call(window, "SetReading", headset, other);
            Call(window, "SetMouseReading", good);
            bool showDpi = (bool)Field(Field(window, "settings"), "ShowDpi");
            float scale = (float)Field(window, "overlayScale");
            Check(window.ClientSize.Height == (int)Math.Round((showDpi ? 84 : 68) * scale), "DPI height");
            Call(window, "SetMouseDpi", "1600 DPI");
            Check(window.AccessibleDescription.Contains("1600 DPI") == showDpi, "DPI visibility");
            if (showDpi)
            {
                Call(window, "SetMouseDpi", "30000×29999 DPI");
                Check(window.AccessibleDescription.Contains("30000×29999 DPI"), "DPI change without battery change");
                Call(window, "SetMouseDpi", (object)null);
                Call(window, "SetMouseReading", good);
                Check(mt.Text.Contains("100%") && !Animating(mouse), "DPI failure alone keeps confirmed charge");
                Call(window, "SetMouseDpi", "1600 DPI");
                window.Hide();
                Check(Field(window, "mouseDpi") == null && !(bool)Field(window, "pollDpi"), "Pause while hidden");
                window.Show();
                Call(window, "SetMouseDpi", "800 DPI");
            }
            Check(mt.Text.Contains("Basilisk") && mt.Text.Contains("100%") && ht.Text.Contains("50%"), "Basilisk + headset");
            if (!shared)
                Check((int)Field(mouse, "iconPercent") == 100 && (int)Field(headset, "iconPercent") == 50, "Numeric icons");
            var menu = combined.ContextMenuStrip;
            menu.Show(new Point(440, 50));
            var item = (ToolStripMenuItem)Field(mouse, "menuItem");
            Check(item.Text.Contains("Basilisk") && item.Text.Contains("100%") &&
                ((ToolStripMenuItem)Field(headset, "menuItem")).Text.Contains("50%"), "Menu readings");
            Call(window, "SetMouseReading", paused);
            Check(!Animating(mouse), "Synapse is not a disconnect");
            Check(Field(window, "mouseDpi") == null, "Synapse clears DPI");
            Application.DoEvents();
            Check(menu.Width == 400 && item.Bounds.Left == 8 && menu.Width - item.Bounds.Right == 8, "Open menu width and margins");
            Check(item.Text.Contains("Synapse") && !item.Text.Contains("%"), "No stale percent");
            Call(window, "SetMouseReading", good);
            Check(!Animating(mouse), "Resuming polling is not a reconnect");
            Call(window, "SetMouseDpi", "800 DPI");
            Call(window, "SetMouseReading", (object)null);
            Check(Animating(mouse) && !Animating(headset), "Only mouse loss animates");
            Check(Field(window, "mouseDpi") == null, "Unplug clears DPI");
            Check(item.Text.Contains("Basilisk") && item.Text.Contains("Нет связи") && !item.Text.Contains("%") &&
                !mt.Text.Contains("%") && ht.Text.Contains("50%"), "Unplug clears only the mouse");
            if (!shared)
                Check(Field(mouse, "iconPercent") == null, "No stale numeric icon");
            Call(window, "SetMouseReading", other);
            Check(item.Text.Contains("Basilisk") && item.Text.Contains("50%") && mt.Text.Contains("50%"), "Reconnect");
            Check(Animating(mouse) && !Animating(headset), "Only mouse recovery animates");
            menu.Close();
            if (!shared && !showDpi)
            {
                object offline = Sample(-1, 0);
                Call(window, "SetMouseReading", offline);
                Check(Field(offline, "Link").ToString() == "Disconnected" && Animating(mouse), "Receiver without mouse");
                Call(window, "SetReading", headset, offline);
                Call(window, "SetMouseReading", good);
                Check(Animating(headset) && Animating(mouse), "Simultaneous loss and recovery");
                Thread.Sleep(2100);
                Application.DoEvents();
                Check(!Animating(headset) && !Animating(mouse) &&
                    !((System.Windows.Forms.Timer)Field(window, "linkTimer")).Enabled, "Animations finish");
                Call(window, "SetMouseReading", other);
                Check(!Animating(mouse), "Battery changes do not restart animation");
            }
            Call(Field(window, "settings"), "Save", path);
        }
    }

    [STAThread]
    static int Main()
    {
        try { Run(); return 0; }
        catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
    }

    static void Run()
    {
        Application.EnableVisualStyles();
        DeviceFilter();
        CheckDpiLoss();
        Console.WriteLine("OK: early battery check on DPI loss, persistent failure and recovery");
        Check((string)Reader("FormatDpi", new byte[] {0,6,64,6,64,0,0}) == "1600 DPI", "Live bank");
        Check((string)Reader("FormatDpi", new byte[] {0,0,100,117,48,0,0}) == "100×30000 DPI", "Split axes");
        foreach (byte[] b in new byte[][] {null, new byte[6], new byte[] {1,6,64,6,64,0,0},
            new byte[] {0,0,99,6,64,0,0}, new byte[] {0,0,100,117,49,0,0}, new byte[] {0,6,64,6,64,0,1}})
            Check(Reader("FormatDpi", (object)b) == null, "Reject unknown DPI");
        var full = Sample(255, 1);
        var half = Sample(128, 0);
        var paused = Sample(128, 0, -1, 0);
        Expect(full, 100, true); Expect(half, 50, false); Expect(paused, null, false);
        var failed=Sample(69,-1);
        var unsupported=Sample(69,3,link:"2,4 ГГц");
        Expect(Sample(0, 0), 0, false); Expect(failed, 27, false);
        Expect(unsupported, 27, false); Expect(Sample(-1, 1), null, false);
        CheckMeasurement(failed,false,false);
        CheckMeasurement(unsupported,false,false);
        CheckMeasurement(full,true,true);
        CheckMeasurement(half,true,false);
        CheckMeasurement(Sample(255,0),true,false);
        CheckMeasurement(Sample(128,0,link:"2,4 ГГц"),true,true);
        CheckMeasurement(Sample(128,1,link:"2,4 ГГц"),true,true);
        Expect(Sample(128, 1, -1, 1), null, false);
        Expect(Sample(128, 1, -1, 99, true), null, false);
        foreach (int i in new[] {0, 1, 2, 3, 5, 6, 7, 8, 89}) Expect(Sample(128, 1, i), null, false);
        Console.WriteLine("OK: HID filters, packets, charging, errors, Synapse, cancellation");
        string path = Path.GetTempFileName();
        try
        {
            foreach (string mode in new[] {"Separate", "Shared"})
            {
                File.WriteAllLines(path, new[] {"TrayMode=" + mode, "OverlayTopMost=True", "ModeHotkey=0",
                    "HeadsetDisconnectAnimation=" + (mode == "Shared" ? "SignalGlitch" : "DoublePulse"),
                    "HeadsetRestoreAnimation=" + (mode == "Shared" ? "RunningOutline" : "GreenWave")});
                for (int i = 0; i < 2; ++i)
                {
                    Overlay(path, mode == "Shared", full, half, paused);
                    Check(Array.IndexOf(File.ReadAllLines(path), "ShowDpi=True") >= 0, "Default DPI for existing settings");
                }
                File.AppendAllText(path, "ShowDpi=False" + Environment.NewLine);
                Overlay(path, mode == "Shared", full, half, paused);
                Check(Array.IndexOf(File.ReadAllLines(path), "ShowDpi=False") >= 0, "DPI opt-out persists");
                Console.WriteLine("OK: " + mode + ", reload, menu, unplug/reconnect, topmost, hit test");
            }
        }
        finally { File.Delete(path); }
    }
}
