// Run from the repository root in PowerShell. No hardware traffic or persistent UI changes.
// & "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /main:CheckBasiliskSettings /out:dist\check\CheckBasiliskSettings.exe /r:System.Runtime.Serialization.dll /resource:assets\basilisk.png,basilisk.png *.cs tests\CheckBasiliskSettings.cs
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
        if (type == 7 && command == 0x81) return new byte[] { 0x4e };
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
            saved.Current.Bindings[7]=BasiliskActions.Keyboard(3,22);
            saved.Current.Bindings[9]=BasiliskActions.Clutch(1250);
            saved.Current.Bindings[11]=21;
            saved.Current.Bindings[12]=22;
            Check(saved.Save(path)==null,"Save extended bindings");
            var loaded=BasiliskProfiles.Load(path,out error);
            Check(error==null && loaded.Current.Bindings.SequenceEqual(saved.Current.Bindings)
                && loaded.Profiles[0].Bindings[7]==11, "Load extended bindings and preserve other profiles");
            File.WriteAllText(path, "{}");
            BasiliskProfiles.Load(path, out error);
            Check(error != null && File.ReadAllText(path) == "{}", "Keep invalid file");
        }
        finally { File.Delete(path); }
    }

    static void Lighting()
    {
        var state = new System.Collections.Generic.Dictionary<int,byte[]>();
        foreach (byte z in new byte[] {1,4,10})
        {
            state[z] = new byte[] {3,z,3,1,40,1,0,255,0,0,255,0};
            state[z+16] = new byte[] {3,z,85};
        }
        bool badEffect = false, rejectLive = false, brightnessOnly = false;
        BasiliskCharge.QuerySetting get = (type,cmd,size,args) => {
            if (type == 2 && cmd == 0x8c)
            {
                if (args[1] == 0x34 || args[1] == 0x35)
                    return new byte[] {3,args[1],0,14,1,(byte)(args[1]+0x34),0,20,0,0};
                if (args[1] == 15) return new byte[] {3,15,0,6,1,5,1,144,1,144};
            }
            if (type == 7 && cmd == 0x81) return new byte[] {77};
            if (type == 7 && cmd == 0x83) return new byte[] {1,44};
            if (type != 15) return Query(type,cmd,size,args);
            Check(cmd == 0x82 || cmd == 0x84, "LED query");
            Check(!brightnessOnly || cmd == 0x84, "Power buttons must not query effects");
            var value = new byte[size];
            state[args[1] + (cmd == 0x84 ? 16 : 0)].CopyTo(value,0);
            value[0] = cmd == 0x82 ? (byte)0 : args[0];
            if (cmd == 0x82 && badEffect) value[2] = 8;
            if (rejectLive && args[0] == 0 && cmd == 0x84 && value[2] != 85) value[2] = 85;
            return value;
        };
        var snapshot = BasiliskCharge.ReadSnapshot(0,get);
        Check(snapshot.SpectrumZones == 3 && snapshot.Brightness.All(v => v == 33) &&
            snapshot.Colors.All(v => v == -1), "Spectrum is not static");
        Check(snapshot.Actions[3] == 3 && snapshot.Actions[4] == 4 && snapshot.Actions[9] == 9, "0100 bindings");
        Check(snapshot.Minutes == 5 && !snapshot.ThresholdSkipped && snapshot.Threshold == 30, "Factory threshold 0x4D");
        int writes = 0, failAt = 3;
        Action<byte[]> write = b => {
            Check(!brightnessOnly || b.Length == 3, "Power buttons must not write effects");
            Check(b[0] == 3 && (b.Length == 3 || b.Length == 9 || b.Length == 12), "Assigned bank");
            state[b[1]+(b.Length == 3 ? 16 : 0)] = b;
            if (++writes == failAt) throw new IOException("ACK lost");
        };
        int[] rgb = {0xff609c,0x41efc3,0x58b7ff}, levels = {75,50,0};
        Action apply = () => BasiliskCharge.SetLighting(rgb,levels,MouseLightAction.Colors,get,write);
        badEffect = true;
        try { apply(); throw new Exception("Unknown effect accepted"); } catch (IOException) { }
        Check(writes == 0, "No writes on unknown initial state");
        badEffect = false;
        for (int i=0;i<2;i++)
        {
            rejectLive = i==1;
            try { apply(); throw new Exception("Expected rollback"); }
            catch (IOException error) { Check(error.Message.Contains("восстановлена"), "Verified rollback"); }
            Check(state[1][2]==3 && state[4][2]==3 && state[17][2]==85 && state[26][2]==85, "Restore raw state");
        }
        rejectLive = false;
        apply();
        int total = writes;
        apply();
        Check(writes == total && state[1][6]==255 && state[4][7]==239 && state[10][8]==255 &&
            state[17][2]==191 && state[20][2]==128 && state[26][2]==0, "RGB, brightness and no redundant writes");
        BasiliskCharge.SetLighting(rgb,levels,MouseLightAction.Spectrum,get,write);
        Check(writes == total+3 && state[10][2]==3, "Spectrum");
        brightnessOnly = badEffect = true;
        state[26][2] = 1;
        Action off = () => BasiliskCharge.SetLighting(rgb,levels,MouseLightAction.Off,get,write);
        failAt = writes + 2;
        try { off(); throw new Exception("Brightness failure ignored"); }
        catch (IOException error) { Check(error.Message.Contains("восстановлена"), "Brightness rollback"); }
        Check(state[17][2]==191 && state[20][2]==128 && state[26][2]==1, "Restore exact brightness");
        off();
        total = writes;
        off();
        Check(writes == total && state[17][2]+state[20][2]+state[26][2]==0, "Off even at raw 1, no repeats");
        BasiliskCharge.SetLighting(rgb,levels,MouseLightAction.On,get,write);
        Check(state[17][2]==191 && state[20][2]==128 && state[26][2]==0, "On keeps individual zero zones");
        off();
        BasiliskCharge.SetLighting(rgb,new int[3],MouseLightAction.On,get,write);
        Check(state[17][2]==84 && state[20][2]==84 && state[26][2]==84, "On with empty profile");
        off();
        brightnessOnly = badEffect = false;
        foreach (byte z in new byte[] {1,4,10}) state[z] = new byte[] {3,z,3,0,0,0,0,0,0,0,0,0};
        failAt = writes + 3;
        try { apply(); throw new Exception("Expected effect rollback"); }
        catch (IOException error) { Check(error.Message.Contains("восстановлена"), "Zero parameter rollback"); }
        Check(state[1][2]==3 && state[1].Skip(3).All(n => n==0) && state[17][2]==0, "Restore observed spectrum");
        apply();
        Check(state[1][2]==1 && state[17][2]==191, "Apply colors over zero parameter spectrum");
    }

    [STAThread]
    static int Main()
    {
        try { Run(); return 0; }
        catch (Exception error) { Console.Error.WriteLine(error); return 1; }
    }

    static void Actions()
    {
        Check(BasiliskActions.Usage(Keys.F12)==69 && BasiliskActions.Usage(Keys.D0)==39 &&
            BasiliskActions.Usage(Keys.PageDown)==78 && BasiliskActions.Usage(Keys.NumPad0)==98 &&
            BasiliskActions.Usage(Keys.S)==22 && BasiliskActions.Usage(Keys.ControlKey)==-1,"Keyboard usages");
        // Send only test messages to the in-process form. Do not generate system input.
        using (var dialog=new BasiliskActionDialog(7,11,1f))
        {
            dialog.StartPosition=FormStartPosition.Manual;
            dialog.Location=new Point(-16000,-16000);
            dialog.Show();
            var body=dialog.Controls.OfType<Panel>().Single();
            var capture=body.Controls.OfType<Button>().Single(c=>c.Text=="Записать сочетание");
            var ok=dialog.Controls.OfType<Button>().Single(c=>c.Text=="В черновик");
            var method=typeof(BasiliskActionDialog).GetMethod("ProcessCmdKey",BindingFlags.Instance|BindingFlags.NonPublic);
            Func<Keys,bool> send=k=>(bool)method.Invoke(dialog,new object[]{new Message(),k});
            capture.PerformClick();
            Check(!ok.Enabled && send(Keys.Escape) && ok.Enabled && dialog.Selection==11,"Cancel recording");
            capture.PerformClick();
            Check(send(Keys.Control|Keys.Shift|Keys.S) && ok.Enabled && dialog.Selection==BasiliskActions.Keyboard(3,22),"Capture shortcut");
            dialog.Controls.OfType<Button>().Single(b=>b.Text=="Мультимедиа").PerformClick();
            body.Controls.OfType<Button>().Single(b=>b.Text=="Стоп").PerformClick();
            Check(dialog.Selection==27,"Media selection");
            dialog.Controls.OfType<Button>().Single(b=>b.Text=="Клавиатура").PerformClick();
            Check(dialog.Selection==BasiliskActions.Keyboard(3,22),"Keep combination");
            dialog.Controls.OfType<Button>().Single(b=>b.Text=="Отмена").PerformClick();
            Check(dialog.DialogResult!=DialogResult.OK,"Cancel draft");
        }
        foreach(float scale in new[]{1f,1.25f,1.5f})
        foreach(int action in new[]{17,BasiliskActions.Keyboard(3,22),BasiliskActions.Clutch(1250),24})
        using(var dialog=new BasiliskActionDialog(9,action,scale))
        {
            dialog.TopLevel=false;
            dialog.Show();
            Check(dialog.Selection==action,"Opening changed selection");
            int group=BasiliskActions.Group(action);
            using(var bitmap=new Bitmap(dialog.Width,dialog.Height))
            {
                dialog.DrawToBitmap(bitmap,dialog.ClientRectangle);
                if (scale==1.25f)
                    bitmap.Save(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"button-dialog-"+group+".png"));
            }
            var body=dialog.Controls.OfType<Panel>().Single();
            foreach(Control child in body.Controls)
                Check(body.ClientRectangle.Contains(child.Bounds),"Body bounds "+group+" "+scale+" "+child.Text+" "+child.Bounds+" "+body.ClientRectangle);
            if(group==1)
            {
                var boxes=body.Controls.OfType<MouseSelect>().ToArray();
                var categories=boxes.Single(c=>c.AccessibleName=="Группа клавиш");
                var keys=boxes.Single(c=>c.AccessibleName=="Клавиша");
                for(int i=0;i<categories.Items.Count;i++)
                {
                    categories.SelectedIndex=i;
                    for(int j=0;j<keys.Items.Count;j++)
                    {
                        keys.SelectedIndex=j;
                        Check(BasiliskActions.Name(dialog.Selection)=="Ctrl+Shift+"+keys.Items[j], "Manual selection");
                    }
                }
                body.Controls.OfType<MouseSwitch>().Single(c=>c.Text=="Win").Checked=true;
                Check(BasiliskActions.Name(dialog.Selection)=="Ctrl+Shift+Win+Меню","Modifier switch");
            }
            if(group==2)
            {
                var number=body.Controls.OfType<Panel>().Single().Controls.OfType<Panel>().Single().Controls.OfType<MouseNumber>().Single();
                number.Value=2200;
                Check(dialog.Selection==BasiliskActions.Clutch(2200),"Clutch selection");
            }
        }
    }

    static void Run()
    {
        Transfer();
        Lighting();
        Application.EnableVisualStyles();
        Actions();
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
        var latest = typeof(BasiliskCharge).GetField("latest", BindingFlags.Static | BindingFlags.NonPublic);
        latest.SetValue(null,new BatteryStatus(70,false,"2,4 ГГц · Зарядка не идёт"));
        using (var page = new NocturneMousePage(n => n, delegate { }))
        {
            page.Size = new Size(497, 760);
            page.CreateControl();
            var content = (Panel)typeof(NocturneMousePage).GetField("content", flags).GetValue(page);
            for (int i = 0; i < 5; i++)
            {
                typeof(NocturneMousePage).GetField("tab", flags).SetValue(page, i);
                typeof(NocturneMousePage).GetMethod("Build", flags).Invoke(page, null);
                int extent = page.Arrange(432, false)+16;
                Check(extent >= content.Bottom, "Scroll extent " + i);
                Check(content.Height > 300 && content.Height <= (i==1 ? 810 : 730), "Layout " + i);
                using (var bitmap = new Bitmap(content.Width, content.Height))
                {
                    content.DrawToBitmap(bitmap, content.ClientRectangle);
                    bitmap.Save(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "mouse-page-" + i + ".png"));
                }
                if (i == 3)
                {
                    var buttons = content.Controls.OfType<Panel>().SelectMany(c => c.Controls.OfType<Button>());
                    Check(buttons.Single(c => c.Text=="Применить цвета").Enabled &&
                        buttons.Single(c => c.Text=="Включить").Enabled &&
                        buttons.Single(c => c.Text=="Выключить").Enabled &&
                        buttons.Single(c => c.Text=="Включить спектр").Enabled, "Wireless controls");
                }
                else
                {
                    var apply = content.Controls.OfType<Panel>().SelectMany(c => c.Controls.OfType<Button>())
                        .Single(c => c.Text=="Применить к мыши");
                    Check(apply.Enabled && apply.Parent.Bottom < page.Height, "Apply visible on tab " + i);
                }
                if (i == 0)
                {
                    var number = content.Controls.OfType<Panel>().SelectMany(c => c.Controls.OfType<Panel>())
                        .SelectMany(c => c.Controls.OfType<NumericUpDown>()).First();
                    number.Value = number.Value < 30000 ? number.Value + 1 : number.Value - 1;
                    Check(page.HasChanges, "Local draft");
                }
            }
            latest.SetValue(null,null);
            typeof(NocturneMousePage).GetField("tab",flags).SetValue(page,1);
            typeof(NocturneMousePage).GetMethod("Build",flags).Invoke(page,null);
            Check(page.Arrange(432,false)+16 >= content.Bottom, "Offline button list fits scroll range");
            typeof(NocturneMousePage).GetField("tab",flags).SetValue(page,3);
            typeof(NocturneMousePage).GetMethod("Build",flags).Invoke(page,null);
            var offline = content.Controls.OfType<Panel>().SelectMany(c => c.Controls.OfType<Button>());
            foreach (string text in new[] {"Применить цвета","Включить спектр","Включить","Выключить"})
                Check(!offline.Single(c => c.Text==text).Enabled, "Offline " + text);
        }
        Console.WriteLine("PASS: HID fixtures, lighting and rollback, selective import, JSON, five pages, shortcut capture, cancel and action editor at 100/125/150%");
    }
}
