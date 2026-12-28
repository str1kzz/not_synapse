// Run from the repository root in PowerShell. No hardware traffic or persistent UI changes.
// & "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /main:CheckBasiliskSettings /out:dist\check\CheckBasiliskSettings.exe /r:System.Runtime.Serialization.dll *.cs tests\CheckBasiliskSettings.cs
// .\dist\check\CheckBasiliskSettings.exe
using System;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows.Forms;
using BarracudaOverlay;

internal static class CheckBasiliskSettings
{
    static void Check(bool ok, string detail)
    {
        if (!ok) throw new Exception(detail);
    }

    static byte[] Query(byte type, byte command, int size, params byte[] args)
    {
        Check(command >= 128, "Unexpected write");
        if (type == 5 && command == 0x80) return new byte[] { 2 };
        if (type == 5 && command == 0x81) return new byte[] { 5, 1, 3, 0, 0, 0 };
        if (type == 5 && command == 0x84) return new byte[] { 3 };
        if (type == 4 && command == 0x86)
        {
            byte[] data = new byte[size];
            new byte[] { 3, 7, 2, 4, 1, 144, 1, 144, 0, 0, 7, 3, 32, 6, 64 }.CopyTo(data, 0);
            return data;
        }
        if (type == 2 && command == 0x8c)
            return new byte[] { 3, 5, 0, 2, 2, 1, 6, 0, 0, 0 };
        if (type == 2 && command == 0x94) return new byte[] { 3, 1 };
        if (type == 15 && command == 0x82)
            return new byte[] { 0, 1, 1, 0, 0, 1, 0x91, 0x22, 0x31, 0, 0, 0 };
        if (type == 0 && command == 0x85) return new byte[] { 2 };
        if (type == 7 && command == 0x81) return new byte[] { 0x4c };
        return null;
    }

    static void Transfer()
    {
        var reply = new byte[91];
        reply[1] = 2; reply[2] = 31; reply[7] = 5; reply[8] = 0x84; reply[9] = 3;
        reply[89] = 5 ^ 0x84 ^ 3;
        Check(BasiliskCharge.DecodeSetting(reply, 5, 0x84, 0)[0] == 3, "Selector");
        reply[9] = 4;
        Check(BasiliskCharge.DecodeSetting(reply, 5, 0x84, 0) == null, "Reject stale checksum");
        var snapshot = BasiliskCharge.ReadSnapshot(0, Query);
        Check(snapshot.Slot == 3 && snapshot.Slots.SequenceEqual(new byte[] { 1, 3 }), "Slot list");
        var saved = new BasiliskProfiles();
        snapshot.Merge(saved, new[] { true, true, false, true, true, true });
        var p = saved.Current;
        Check(p.Stage == 1 && p.Split && p.X[1] == 800 && p.Y[1] == 1600, "Stage ID and axes");
        Check(!p.FreeSpin && p.Bindings[7] == 11 && p.Bindings[8] == 8, "Selective import and slot echoes");
        Check(p.Colors[0] == 0x912231 && p.Colors[1] == 0x41efc3, "Static and skipped LEDs");
        Check(saved.Rate == 500 && saved.Threshold == 15 && saved.Valid(), "Device-wide settings");
        try { BasiliskCharge.ReadSnapshot(2, Query); throw new Exception("Unassigned slot"); }
        catch (IOException) { }
        string path = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".json");
        try
        {
            string error;
            Check(saved.Save(path) == null, "Create profile");
            saved.Selected = 2;
            Check(saved.Save(path) == null, "Replace profile");
            Check(BasiliskProfiles.Load(path, out error).Serialize() == saved.Serialize() && error == null, "Load");
            File.WriteAllText(path, "{}");
            BasiliskProfiles.Load(path, out error);
            Check(error != null && File.ReadAllText(path) == "{}", "Keep invalid file");
        }
        finally { File.Delete(path); }
    }

    [STAThread]
    static void Main()
    {
        Transfer();
        Application.EnableVisualStyles();
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
        using (var page = new NocturneMousePage(n => n, delegate { }))
        {
            page.Size = new Size(497, 760);
            page.CreateControl();
            var content = (Panel)typeof(NocturneMousePage).GetField("content", flags).GetValue(page);
            for (int i = 0; i < 5; i++)
            {
                typeof(NocturneMousePage).GetField("tab", flags).SetValue(page, i);
                typeof(NocturneMousePage).GetMethod("Build", flags).Invoke(page, null);
                page.Arrange(432, false);
                Check(content.Height > 300 && content.Height <= 730, "Layout " + i);
                using (var bitmap = new Bitmap(content.Width, content.Height))
                {
                    content.DrawToBitmap(bitmap, content.ClientRectangle);
                    bitmap.Save(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "mouse-page-" + i + ".png"));
                }
                if (i == 0)
                {
                    var number = content.Controls.OfType<Panel>().SelectMany(c => c.Controls.OfType<NumericUpDown>()).First();
                    number.Value = number.Value < 30000 ? number.Value + 1 : number.Value - 1;
                    Check(page.HasChanges, "Local draft");
                }
            }
        }
        Console.WriteLine("PASS: HID fixtures, selective import, JSON, five native pages and draft editing");
    }
}
