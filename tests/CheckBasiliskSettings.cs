// Run from the repository root in PowerShell. No hardware traffic or persistent UI changes.
// & "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /main:CheckBasiliskSettings /out:dist\check\CheckBasiliskSettings.exe /r:System.Runtime.Serialization.dll /r:System.Management.dll /resource:assets\basilisk.png,basilisk.png *.cs tests\CheckBasiliskSettings.cs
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
        if (type == 2 && command == 0x8c && args[1] == 0x09)
            return new byte[] { 3, 9, 0, 2, 2, 3, 22, 0, 0, 0 };
        if (type == 2 && command == 0x8c && args[1] == 0x0a)
            return new byte[] { 3, 10, 0, 2, 2, 1, 25, 0, 0, 0 };
        if (type == 2 && command == 0x8c)
            return new byte[] { 3, 5, 0, 2, 2, 1, 6, 0, 0, 0 };
        if (type == 2 && command == 0x94) return new byte[] { 3, 1 };
        if (type == 15 && command == 0x82)
            return new byte[] { 0, 1, 1, 0, 0, 1, 0x91, 0x22, 0x31, 0, 0, 0 };
        if (type == 0 && command == 0x85) return new byte[] { 2 };
        if (type == 7 && command == 0x81) return new byte[] { 0x0b };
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
        Check(p.Bindings[11] == BasiliskActions.Keyboard(3,22) && p.Bindings[12] == 12,
            "Distinct rotation shortcuts from active slot 3");
        Check(p.Colors[0] == 0x912231 && p.Colors[1] == 0x41efc3, "Static and skipped LEDs");
        Check(saved.Rate == 500 && saved.Threshold == 15 && snapshot.ThresholdSkipped && saved.Valid(), "Device-wide settings");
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
                && loaded.Profiles[0].Bindings.SequenceEqual(p.Bindings), "Load extended bindings and preserve other profiles");
            File.WriteAllText(path, "{}");
            BasiliskProfiles.Load(path, out error);
            Check(error != null && File.ReadAllText(path) == "{}", "Keep invalid file");
        }
        finally { File.Delete(path); }
    }

    static void Profiles()
    {
        string dir=Path.Combine(Path.GetTempPath(),Guid.NewGuid().ToString("N"));
        string path=Path.Combine(dir,"set.json"),file=Path.Combine(dir,"one.json");
        try
        {
            var data=new BasiliskProfiles { Rate=500, Selected=1 };
            data.Current.Smart=true;
            data.Current.Bindings[11]=BasiliskActions.Keyboard(1,65);
            string old=data.Serialize(),error;
            Check(!old.Contains("\"Name\"") && data.Save(path)==null,"Unchanged v1");
            data=BasiliskProfiles.Load(path,out error);
            data.Add(true);
            Check(data.Selected==3 && data.Names[3]=="Игры (2)" && data.Version==2,"Duplicate and migrate");
            data.Current.X[0]=data.Current.Y[0]=350;
            data.Current.Bindings[12]=21;
            Check(data.Profiles[1].X[0]==400 && data.Profiles[1].Bindings[12]==16,"Independent arrays");
            data.Rename("  Тест  ");
            try { data.Rename("иГрЫ"); throw new Exception("Duplicate name"); } catch(ArgumentException) {}
            Check(data.Names[3]=="Тест" && data.Save(path)==null,"Save named set");
            Check(File.ReadAllText(Directory.GetFiles(dir,"*.bak").Single())==old,"Exact legacy backup");
            string power=Path.Combine(dir,"power.json");
            var wide=new BasiliskProfiles();
            Check(wide.Save(power)==null,"Initial power file");
            wide.Threshold=100;
            Check(wide.Save(power)==null && wide.Version==2 && Directory.GetFiles(dir,"power.json.v1-*.bak").Length==1 &&
                BasiliskProfiles.Load(power,out error).Threshold==100 && error==null,"Extended power migration");
            wide.Threshold=101;
            Check(!wide.Valid(),"Upper bound");
            wide.Threshold=4;
            Check(!wide.Valid(),"Lower bound");
            Check(BasiliskProfiles.Load(path,out error).Serialize()==data.Serialize() && error==null,"Reload v2");
            data.ExportProfile(file);
            data.Rate=125;
            data.ImportProfile(file);
            Check(data.Names[4]=="Тест (2)" && data.Rate==125 && data.Current.X[0]==350 &&
                data.Current.Bindings.SequenceEqual(data.Profiles[3].Bindings),"Independent import");
            data.ResetCurrent();
            Check(data.Names[4]=="Тест (2)" && data.Rate==125 && data.Current.X[0]==400 &&
                data.Profiles[3].X[0]==350 && data.Current.Bindings[11]==15,"Reset just one profile");
            File.WriteAllText(file,File.ReadAllText(file).Replace("\"FreeSpin\":false","\"FreeSpin\":true"));
            try { data.ImportProfile(file); throw new Exception("FreeSpin with Smart-Reel"); }
            catch(InvalidDataException) {}
            data.Add(false);
            Check(data.Current.Bindings.SequenceEqual(BasiliskProfile.DefaultBindings()),"New defaults");
            string before=data.Serialize();
            File.WriteAllText(file,"{}");
            try { data.ImportProfile(file); throw new Exception("Accepted invalid file"); }
            catch(System.Runtime.Serialization.SerializationException) {}
            Check(data.Serialize()==before,"Bad import changed draft");
            data.SetLocal(7,new BasiliskLocalBinding {Key=7,Kind="text",Value="Частное сообщение"});
            data.LinkApplication(@"C:\Games\Test.exe");
            Check(data.Current.Bindings[7]==BasiliskActions.Keyboard(7,64) && data.Valid(),"Local F7 trigger");
            Check(data.Save(path)==null && BasiliskProfiles.Load(path,out error).Serialize()==data.Serialize(),"Local reload");
            data=BasiliskProfiles.Load(path,out error);
            Check(!data.Serialize().Contains("AdditionalApplicationPaths") && data.Current.HasApplications &&
                data.Current.ApplicationPaths.SequenceEqual(new[]{@"C:\Games\Test.exe"}),"Legacy v2 single application");
            data.LinkApplication(@"D:\Games\Test.exe");
            data.LinkApplication(@"D:\Apps\Example.exe");
            Check(data.Save(path)==null && BasiliskProfiles.Load(path,out error).Serialize()==data.Serialize(),"Multiple EXE reload");
            int linked=data.Selected;
            data.Add(true);
            Check(data.Valid() && !data.Current.HasApplications && data.Current.LocalActions==null &&
                data.Current.Bindings[7]==7 && data.Profiles[linked].Local(7)!=null,"Clone must not make restricted actions global");
            Check(data.SelectForApplication(@"d:\games\TEST.EXE")==linked &&
                data.SelectForApplication(@"E:\Games\Test.exe")==data.Selected &&
                !data.Profiles[linked].MatchesApplication(null),"Match full paths only");
            before=data.Serialize();
            try { data.SetApplications(new[]{@"C:\OK.exe",@"d:\apps\example.exe"}); throw new Exception("Batch conflict"); }
            catch(ArgumentException) {}
            Check(data.Serialize()==before,"Conflict must roll back entire batch");
            var invalid=data.Copy();
            invalid.Current.ApplicationPath=@"d:\apps\EXAMPLE.exe";
            Check(!invalid.Valid(),"Reject conflicting saved paths");
            data.Selected=linked;
            data.ExportProfile(file);
            string json=File.ReadAllText(file);
            Check(!json.Contains("LocalActions") && !json.Contains("ApplicationPath") &&
                !json.Contains("Test.exe") && !json.Contains("Example.exe") && !json.Contains("Частное"),"Private actions exported");
            before=data.Serialize();
            foreach(string extra in new[]{"\"ApplicationPath\":\"C:\\\\Game.exe\",","\"AdditionalApplicationPaths\":[\"D:\\\\Game.exe\"],"})
            {
                File.WriteAllText(file,json.Replace("\"Profile\":{","\"Profile\":{"+extra));
                try { data.ImportProfile(file); throw new Exception("Imported linked EXE"); }
                catch(InvalidDataException) {}
                Check(data.Serialize()==before,"Rejected EXE import changed data");
            }
            File.WriteAllText(file,json);
            data.ImportProfile(file);
            Check(data.Current.Bindings[7]==7 && data.Current.Local(7)==null,"Portable profile restores prior command");
            try { data.LinkApplication(@"c:\games\test.exe"); throw new Exception("Duplicate link"); }
            catch(ArgumentException) {}
            data.Selected=linked;
            foreach (string bad in new[]{@"c:\GAMES\TEST.EXE",@"C:\Games\..\Test.exe",@"\\server\share\Test.exe",
                @"C:\Games\*.exe",@"C:\Game.exe:other.exe",@"C:\Game.exe /s"})
            {
                try { data.LinkApplication(bad); throw new Exception("Accepted duplicate or invalid path"); }
                catch(ArgumentException) {}
            }
            data.UnlinkApplication(@"c:\GAMES\Test.exe");
            Check(data.Current.ApplicationPath==@"D:\Games\Test.exe" && data.Current.ApplicationPaths.Length==2 &&
                data.Current.MatchesApplication(@"D:\Apps\Example.exe") && data.Valid(),"Promote next EXE");
            data.SetLocal(7,new BasiliskLocalBinding {Key=7,Kind="tool",Value="paint"});
            data.SetLocal(7,null);
            Check(data.Current.Bindings[7]==7 && data.Current.LocalActions==null,"Unlink after edit");
            data.LinkApplication(null);
            Check(!data.Current.HasApplications && data.Current.ApplicationPaths.Length==0,"Clear all paths");
            while(data.Profiles.Length>1) data.RemoveCurrent();
            try { data.RemoveCurrent(); throw new Exception("Deleted last profile"); } catch(InvalidOperationException) {}
            Check(data.Selected==0 && data.Valid(),"Preserve last profile");
            data.Rename(new string('Я',32));
            while(data.Profiles.Length<BasiliskProfiles.Limit) data.Add(true);
            Check(data.Valid() && data.Save(path)==null && Directory.GetFiles(dir,"set.json.v1-*.bak").Length==1 &&
                BasiliskProfiles.Load(path,out error).Serialize()==data.Serialize(),"Full library");
            try { data.Add(false); throw new Exception("Limit"); } catch(InvalidOperationException) {}
        }
        finally
        {
            if(Directory.Exists(dir)) {
                foreach(string item in Directory.GetFiles(dir)) File.Delete(item);
                Directory.Delete(dir);
            }
        }
        foreach(float scale in new[]{1f,1.25f,1.5f,2f})
        {
            var source=new BasiliskProfiles();
            using(var dialog=new BasiliskProfileDialog(source,scale))
            {
                dialog.TopLevel=false;
                dialog.Show();
                var buttons=dialog.Controls.OfType<Button>();
                buttons.Single(b=>b.Text=="Дублировать").PerformClick();
                var name=dialog.Controls.OfType<TextBox>().Single();
                name.Text="Тест";
                buttons.Single(b=>b.Text=="Переименовать").PerformClick();
                Check(dialog.Draft.Names.Last()=="Тест" && source.Version==1,"Dialog isolated");
                var list=dialog.Controls.OfType<ListBox>().Single();
                name.Text="Новый тест";
                list.SelectedIndex=0;
                Check(dialog.Draft.Names.Last()=="Новый тест" && dialog.Draft.Selected==0,"Commit on selection");
                name.Text="игры";
                list.SelectedIndex=1;
                Check(list.SelectedIndex==0 && dialog.Draft.Selected==0,"Keep selection on invalid edit");
                name.Text="Основной";
                list.SelectedIndex=3;
                foreach(Control c in dialog.Controls) Check(dialog.ClientRectangle.Contains(c.Bounds),"Profile layout");
                if(scale==1) using(var image=new Bitmap(dialog.Width,dialog.Height))
                {
                    dialog.DrawToBitmap(image,dialog.ClientRectangle);
                    image.Save(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"profiles.png"));
                }
                buttons.Single(b=>b.Text=="Отмена").PerformClick();
                Check(source.Profiles.Length==3,"Cancel profile changes");
            }
            source.LinkApplication(@"C:\Games\Test.exe");
            Check(source.Version==2 && source.Valid(),"Migrate v1 on first link");
            using (var dialog=new BasiliskApplicationDialog(source,scale))
            {
                dialog.TopLevel=false;
                dialog.Show();
                var buttons=dialog.Controls.OfType<Button>();
                var list=dialog.Controls.OfType<ListBox>().Single();
                dialog.AddPaths(new[]{@"D:\Games\Test.exe",@"D:\Apps\Example.exe"});
                foreach(Control c in dialog.Controls) Check(dialog.ClientRectangle.Contains(c.Bounds),"App layout");
                if(scale==1) using(var image=new Bitmap(dialog.Width,dialog.Height))
                {
                    dialog.DrawToBitmap(image,dialog.ClientRectangle);
                    image.Save(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"profile-applications.png"));
                }
                dialog.AddPaths(new[]{@"D:\Other.exe",@"D:\Apps\EXAMPLE.exe"});
                Check(list.Items.Count==3 && list.SelectedIndex==1 && dialog.Paths.Length==3,"Multiselect and duplicate rollback");
                buttons.Single(b=>b.Text=="Отвязать").PerformClick();
                Check(dialog.Paths.SequenceEqual(new[]{@"C:\Games\Test.exe",@"D:\Apps\Example.exe"}),"Remove selected EXE");
                buttons.Single(b=>b.Text=="Отвязать все").PerformClick();
                Check(dialog.Paths.Length==0 && !buttons.Single(b=>b.Text=="Отвязать").Enabled,"Empty applications UI");
                buttons.Single(b=>b.Text=="Отмена").PerformClick();
                Check(dialog.DialogResult!=DialogResult.OK && source.Current.ApplicationPath==@"C:\Games\Test.exe","Cancel applications");
            }
            using (var dialog=new BasiliskApplicationDialog(source,scale))
            {
                dialog.TopLevel=false;
                dialog.Show();
                dialog.AddPaths(new[]{@"D:\Games\Test.exe"});
                dialog.Controls.OfType<Button>().Single(b=>b.Text=="Готово").PerformClick();
                Check(dialog.DialogResult==DialogResult.OK && dialog.Paths.Length==2 && source.Current.ApplicationPaths.Length==1,
                    "Confirm app choices for draft only");
            }
        }
        Console.WriteLine("PASS: named profiles, migration backup, clone, private multi-EXE links, import/export, cancellation and layout at 100/125/150/200%");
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
        var profiles=new BasiliskProfiles();
        for(int key=1;key<=12;key++)
        {
            var binding=new BasiliskLocalBinding { Key=key, Kind="macro", Value="A", Repeat=-2, Interval=50 };
            profiles.SetLocal(key,binding);
            Check(BasiliskLocalBinding.Trigger(key,true)==Keys.F13+key-1 &&
                BasiliskLocalBinding.Chord(key,true)=="F"+(12+key) &&
                binding.ActionId==BasiliskActions.Keyboard(0,0x68+key-1),"Hold mapping");
        }
        Check(profiles.Copy().Valid() && profiles.Copy().Current.Local(12).Interval==50,"Hold serialization");
        foreach (int repeat in new[]{-3,-2,-1,0,1,100,101})
        foreach (int interval in new[]{-1,0,49,50,2000,2001})
        foreach (bool queue in new[]{false,true})
        {
            var binding=new BasiliskLocalBinding { Key=1, Kind="macro", Value="A", Repeat=repeat, Interval=interval, Queue=queue };
            bool valid=repeat>=-2 && repeat<=100 && (!queue || repeat>=0) &&
                (interval==0 || repeat!=0 && interval>=50 && interval<=2000);
            Check(binding.Valid()==valid,"Macro interval, repeat and queue bounds");
            binding.Kind="text";
            Check(binding.Valid()==(repeat==0 && interval==0 && !queue),"Reject macro options on text");
        }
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
            Check(dialog.Selection==27,"Browsing keyboard must keep the selected media action");
            var lastKey=body.Controls.OfType<MouseSelect>().Single(c=>c.AccessibleName=="Клавиша");
            Check(lastKey.Items[lastKey.SelectedIndex].ToString()=="S",
                "Keep the last combination in the editor without assigning it");
            body.Controls.OfType<Button>().Single(b=>b.Text=="Выбрать").PerformClick();
            Check(dialog.Selection==BasiliskActions.Keyboard(3,22),"Explicitly restore the combination");
            string[] shortcuts={"Win+D","Win+E","Win+Tab","Alt+Tab","Win+I","Win+S","Ctrl+Shift+Esc",
                "Shift+Win+S","Win+V","Win+Влево","Win+Вправо","Ctrl+Win+D","Ctrl+Win+Влево",
                "Ctrl+Win+Вправо","Alt+F4","Win+L","Ctrl+X","F5","Win+X","Win+=","Win+-","Win+Esc"};
            for(int i=0;i<shortcuts.Length;i++)
            {
                var menu=body.Controls.OfType<MouseSelect>().Single(c=>c.AccessibleName=="Быстрые команды Windows");
                Check(menu.Items.Count==shortcuts.Length+1,"Coverage of shortcut list");
                menu.SelectedIndex=i+1;
                Check(BasiliskActions.Name(dialog.Selection)==shortcuts[i],"Shortcut "+shortcuts[i]);
            }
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
                Check(BasiliskActions.Name(dialog.Selection)=="Ctrl+Shift+Win+F24","Modifier switch on F24");
            }
            if(group==2)
            {
                var number=body.Controls.OfType<Panel>().Single().Controls.OfType<Panel>().Single().Controls.OfType<MouseNumber>().Single();
                number.Value=2200;
                Check(dialog.Selection==BasiliskActions.Clutch(2200),"Clutch selection");
            }
        }
    }

    static System.Collections.Generic.IEnumerable<Control> Descendants(Control parent)
    {
        foreach(Control item in parent.Controls)
        {
            yield return item;
            foreach(var child in Descendants(item)) yield return child;
        }
    }

    static void Run()
    {
        Transfer();
        Lighting();
        Application.EnableVisualStyles();
        Profiles();
        Actions();
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
        var getStyle = typeof(Control).GetMethod("GetStyle", flags);
        var latest = typeof(BasiliskCharge).GetField("latest", BindingFlags.Static | BindingFlags.NonPublic);
        latest.SetValue(null,new BatteryStatus(70,false,"2,4 ГГц · Зарядка не идёт"));
        using (var page = new NocturneMousePage(n => n, delegate { }))
        {
            page.Size = new Size(497, 760);
            // The owner's Chroma settings must not affect the synthetic wireless fixture.
            var fixture = new BasiliskProfiles();
            typeof(NocturneMousePage).GetField("data",flags).SetValue(page,fixture);
            typeof(NocturneMousePage).GetField("saved",flags).SetValue(page,fixture.Serialize());
            typeof(NocturneMousePage).GetField("savedChroma",flags).SetValue(page,false);
            page.CreateControl();
            var content = (Panel)typeof(NocturneMousePage).GetField("content", flags).GetValue(page);
            for (int i = 0; i < 5; i++)
            {
                typeof(NocturneMousePage).GetField("tab", flags).SetValue(page, i);
                typeof(NocturneMousePage).GetMethod("Build", flags).Invoke(page, null);
                int extent = page.Arrange(432, false)+16;
                Check(extent >= content.Bottom, "Scroll extent " + i);
                Check(content.Height>200 && content.Controls.Cast<Control>().All(c=>content.ClientRectangle.Contains(c.Bounds)), "Layout " + i);
                Check(!page.HorizontalScroll.Visible && extent >= content.Top + content.Controls.Cast<Control>().Max(c=>c.Bottom),
                    "Reachable controls "+i);
                Console.WriteLine("Page {0}: {1}px, extent {2}px",i,content.Height,extent);
                using (var bitmap = new Bitmap(content.Width, content.Height))
                {
                    content.DrawToBitmap(bitmap, content.ClientRectangle);
                    bitmap.Save(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "mouse-page-" + i + ".png"));
                }
                var controls=Descendants(content).ToArray();
                // DrawToBitmap does not show stale pixels from the live paint buffer.
                foreach (var toggle in controls.OfType<MouseSwitch>())
                    Check(!(bool)getStyle.Invoke(toggle,new object[]{ControlStyles.Opaque}),
                        "Switch must paint its transparent background: " + toggle.AccessibleName);
                Check(!controls.Any(c=>c.Text=="Применить к мыши"),"Duplicate primary button "+i);
                if (i==3)
                {
                    Check(controls.OfType<MouseSwitch>().Single(c=>c.AccessibleName=="Подсветка").Checked,"Light switch");
                    Check(controls.Single(c=>c.Text=="Спектр").Enabled &&
                        controls.Single(c=>c.Text=="Тест 13 точек").Enabled,"Wireless controls");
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
            var offline = Descendants(content).OfType<MouseButton>();
            Check(!offline.Single(c=>c.Text=="Тест 13 точек").Enabled,"Test without receiver");
            Check(offline.Single(c=>c.Text=="Спектр").Enabled,"Offline editing");
        }
        Console.WriteLine("PASS: HID fixtures, lighting and rollback, selective import, JSON, five pages, shortcut capture, cancel and action editor at 100/125/150%");
    }
}
