// Compile as /main:CheckBasiliskWriter together with *.cs, /r:System.Runtime.Serialization.dll.
// No HID access. Emulates the 0100 receiver with independent stored/current reads.
using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using BarracudaOverlay;

internal static class CheckBasiliskWriter
{
    static void Check(bool ok,string detail) { if (!ok) throw new Exception(detail); }

    // Independent 0100 reports, in the order of the editable controls.
    static readonly byte[] Ids = {2,3,52,53,14,96,5,4,15,106,9,10};
    static readonly string[] Factory = {
        "01010200000000","01010300000000","0E016800140000","0E016900140000",
        "07010400000000","06010600000000","01010500000000","01010400000000",
        "06010501900190","12010100000000","01010900000000","01010A00000000"
    };

    sealed class Mouse
    {
        public readonly Dictionary<int,byte[]> Fields = new Dictionary<int,byte[]>();
        public readonly Dictionary<byte,byte[]> Buttons = new Dictionary<byte,byte[]>();
        public int Writes, LoseAck;
        public bool StaleLive;
        public byte Active = 1;

        public Mouse()
        {
            Fields[5] = new byte[] {1};
            Fields[0x701] = new byte[] {77};
            Fields[0x703] = new byte[] {1,44};
            Fields[0x405] = new byte[] {1,6,64,6,64,0,0};
            var stages = new byte[38];
            new byte[] {1,7,2,4,1,144,1,144,1,144,7,6,64,6,64,6,64}.CopyTo(stages,0);
            Fields[0x406] = stages;
            for(int i=0;i<Ids.Length;i++)
                Buttons[Ids[i]] = new byte[] {1,Ids[i],0}.Concat(Enumerable.Range(0,7)
                    .Select(k => Convert.ToByte(Factory[i].Substring(k*2,2),16))).ToArray();
            foreach (int i in new int[]{20,22,23}) Fields[512+i] = new byte[] {1,0};
        }

        public byte[] Get(byte type,byte cmd,int length,params byte[] args)
        {
            Check(cmd>=128,"Unexpected write");
            if (type==5) return cmd==129 ? new byte[]{5,1} : new byte[]{cmd==132 ? Active : (byte)1};
            if (type==15) return null; // No lighting data in this fixture.
            byte[] source = type==2 && cmd==0x8c ? Buttons[args[1]] : Fields[256*type+cmd-128];
            byte[] data = (byte[])source.Clone();
            Check(data.Length==length,"GET size");
            if (args.Length>0) data[0] = args[0];
            if (StaleLive && type==2 && cmd==150 && args[0]==0) data[1] = 0;
            return data;
        }

        public void Set(byte type,byte cmd,byte[] data)
        {
            Check(BasiliskCharge.ValidControlWrite(type,cmd,data),"Write allowlist");
            if (type==2 && cmd==12) Buttons[data[1]] = (byte[])data.Clone();
            else Fields[256*type+cmd] = (byte[])data.Clone();
            if (++Writes==LoseAck) throw new IOException("Lost ACK");
        }

        public string State()
        {
            return string.Join(";",Fields.OrderBy(k=>k.Key).Select(k=>k.Value)
                .Concat(Ids.Select(id=>Buttons[id])).Select(b=>BitConverter.ToString(b)));
        }

        public BasiliskProfiles Import()
        {
            var snapshot = BasiliskCharge.ReadSnapshot(0,Get);
            Check(snapshot.Active==Active && snapshot.Slot==Active, "Active slot");
            Check(snapshot.Actions.Skip(1).All(a=>a>=0), "Incomplete assignment read");
            var result = new BasiliskProfiles();
            // Defaults must not mask a skipped import during restoration.
            for(int i=1;i<result.Current.Bindings.Length;i++) result.Current.Bindings[i]=13;
            snapshot.Merge(result,new[]{false,true,false,false,false,false});
            return result;
        }

        public void Apply(BasiliskProfiles draft, MouseSection part)
        {
            BasiliskCharge.SetControls(draft,part,9,Get,Set);
        }
    }

    static void Run()
    {
        TestButtonSlots();
        TestExtendedActions();
        TestClutchAxes();
        TestRotation(11,0x09);
        TestRotation(12,0x0a);
        TestWrongReadback(true);
        TestWrongReadback(false);
        var d = new BasiliskProfiles { Rate=500, Minutes=12, Threshold=5 };
        var p = d.Current;
        p.Split=true; p.X[2]=1300; p.Y[2]=1500; p.Acceleration=true;
        p.Bindings[9]=14;
        foreach (var group in new[]{MouseSection.Sensor,MouseSection.Buttons,MouseSection.Wheel,MouseSection.Power})
        {
            var mouse = new Mouse();
            mouse.Apply(d,group);
            int writes = mouse.Writes;
            Check(writes>0,"No changes");
            mouse.Apply(d,group);
            Check(mouse.Writes==writes,"Repeated write");
            for(int i=1;i<=writes;i++)
            {
                var interrupted = new Mouse { LoseAck=i };
                string before=interrupted.State();
                try { interrupted.Apply(d,group); throw new Exception("Lost ACK accepted"); }
                catch(IOException e) { Check(e.Message.Contains("восстановлены"),"Rollback report "+e.Message); }
                Check(before==interrupted.State(),"Rollback "+group);
            }
        }
        var device = new Mouse();
        device.Apply(d,MouseSection.Sensor);
        byte[] table = device.Fields[0x406];
        Check(table[3]==4 && table[10]==7 && table[17]==table[1] && table[2]==5,"Stage IDs");
        Check(device.Fields[5][0]==2 && device.Fields[0x405].SequenceEqual(new byte[]{1,5,20,5,220,0,0}),"Sensor values");
        for (int n=1;n<=5;n++)
        {
            p.ResizeStages(n); p.Stage=n-1;
            device.Apply(d,MouseSection.Sensor);
            Check(device.Fields[0x406][2]==n,"Resize");
        }
        for (int n=0;n<BasiliskProfile.Actions.Length;n++)
        {
            p.Bindings[9]=n;
            device.Apply(d,MouseSection.Buttons);
            var result=BasiliskCharge.ReadSnapshot(0,device.Get);
            Check(result.Actions[9]==n,"Action "+n);
        }
        for(int n=5;n<=100;n++)
        {
            d.Threshold=n;
            device.Apply(d,MouseSection.Power);
            Check((device.Fields[0x701][0]*100+127)/255==n,"Threshold "+n);
            Check(BasiliskCharge.ReadSnapshot(0,device.Get).Threshold==n,"Threshold readback "+n);
            if (n==50 || n==100) Check(device.Fields[0x701][0]==(n==50 ? 128 : 255),"Synapse raw "+n);
        }
        var stale=new Mouse { StaleLive=true };
        string original=stale.State();
        try { stale.Apply(d,MouseSection.Wheel); throw new Exception("Wrong live value accepted"); }
        catch (IOException) { Check(original==stale.State(),"Restore live mismatch"); }
        var bad=new Mouse { Active=0 };
        try { bad.Apply(d,MouseSection.Power); throw new Exception("No slot"); } catch(IOException) { }
        bad.Active=1;
        bad.Buttons[15][3]=99;
        try { bad.Apply(d,MouseSection.Buttons); throw new Exception("Unknown action"); } catch(IOException) { }
        try { BasiliskCharge.SetControls(d,MouseSection.Buttons,0,bad.Get,bad.Set); throw new Exception("Left"); }
        catch (ArgumentException) { }
        Check(bad.Writes==0,"Invalid originals");
        Check(!BasiliskCharge.ValidControlWrite(2,12,new byte[]{1,1,0,1,1,2,0,0,0,0}) &&
            !BasiliskCharge.ValidControlWrite(2,12,new byte[]{1,2,1,1,1,2,0,0,0,0}) &&
            !BasiliskCharge.ValidControlWrite(5,4,new byte[]{1}) &&
            !BasiliskCharge.ValidControlWrite(7,1,new byte[]{11}) &&
            !BasiliskCharge.ValidControlWrite(7,1,new byte[]{128,255}) &&
            !BasiliskCharge.ValidControlWrite(4,6,new byte[38]),"Reject unsupported reports");
        Console.WriteLine("PASS: button actions, stage IDs, axes, rate, power, wheel, missing ACK, stale state and rollback");
    }

    static void TestExtendedActions()
    {
        var draft=new BasiliskProfiles();
        Check(draft.Current.Bindings.Length==13 && draft.Serialize().Contains("\"Bindings\":[0,1,2,3,4,5,6,7,8,9,10]"),"Legacy shape");
        Check(draft.Copy().Current.Bindings.SequenceEqual(BasiliskProfile.DefaultBindings()),"Legacy defaults");
        var ids=BasiliskActions.Groups.SelectMany(group=>group).OrderBy(n=>n);
        Check(ids.SequenceEqual(Enumerable.Range(0,BasiliskProfile.Actions.Length)), "All fixed choices");
        Check(BasiliskActions.Keyboard(1,6)==11 && BasiliskActions.Keyboard(1,25)==12 &&
            BasiliskActions.Clutch(400)==9 && BasiliskActions.Clutch(800)==14, "Original IDs");
        Check(!BasiliskActions.Valid(0x10000) && !BasiliskActions.Valid(0x11004) &&
            !BasiliskActions.Valid(0x20190) && !BasiliskActions.Valid(0x30190) &&
            !BasiliskActions.Valid(-1) && BasiliskActions.Clutch(30001)==-1, "Invalid IDs");
        Check(BasiliskActions.KeyNames.Length==98 && BasiliskActions.Keyboard(0,102)==-1 &&
            BasiliskActions.Keyboard(0,103)==-1 && BasiliskActions.Keyboard(0,116)==-1,"Keyboard ranges");
        for(int i=0;i<12;i++)
        {
            int usage=BasiliskActions.Usage(System.Windows.Forms.Keys.F13+i);
            Check(usage==104+i && BasiliskActions.Name(BasiliskActions.Keyboard(0,usage))=="F"+(13+i),"Function key");
        }

        // Explicit expectations for the standard layer, independent from the encoder.
        int[] values={15,16,17,18,19,20,21,22,23,24,25,26,27,
            BasiliskActions.Keyboard(3,22),BasiliskActions.Keyboard(0,69),
            BasiliskActions.Keyboard(0,104),BasiliskActions.Keyboard(0,115),
            BasiliskActions.Clutch(100),BasiliskActions.Clutch(1250),BasiliskActions.Clutch(30000),
            BasiliskActions.Clutch(100,30000),BasiliskActions.Clutch(30000,100),BasiliskActions.Clutch(256,512)};
        string[] expected={
            "01010900000000","01010A00000000","0B010100000000",
            "06010100000000","06010200000000","06010700000000",
            "0A0200E9000000","0A0200EA000000","0A0200E2000000","0A0200CD000000",
            "0A0200B5000000","0A0200B6000000","0A0200B7000000",
            "02020316000000","02020045000000","02020068000000","02020073000000",
            "06050500640064","06050504E204E2","06050575307530",
            "06050500647530","06050575300064","06050501000200"};
        for(int i=0;i<values.Length;i++)
        {
            draft.Current.Bindings[9]=values[i];
            var mouse=new Mouse();
            mouse.Apply(draft,MouseSection.Buttons);
            var report=mouse.Buttons[15];
            Check(BitConverter.ToString(report).Replace("-","")=="010F00"+expected[i],"Encoding "+i);
            mouse.Apply(draft,MouseSection.Buttons);
            Check(mouse.Writes==1,"Duplicate "+i);
            var imported=mouse.Import();
            Check(imported.Copy().Current.Bindings[9]==values[i],"Import "+i);
            var fail=new Mouse {LoseAck=1};
            string before=fail.State();
            try { fail.Apply(draft,MouseSection.Buttons); throw new Exception("Missing ACK accepted"); }
            catch(IOException) { Check(fail.State()==before,"Restore "+i); }
        }
        foreach(var b in new byte[][] {
            new byte[]{1,9,1,2,2,0,4,0,0,0},new byte[]{1,9,0,2,2,16,4,0,0,0},
            new byte[]{1,9,0,2,2,0,4,0,0,1},new byte[]{1,9,0,10,2,0,255,0,0,0},
            new byte[]{1,9,0,6,1,5,1,0,2,0},new byte[]{1,9,0,6,5,5,0,99,0,99},
            new byte[]{1,9,0,6,5,5,255,255,255,255},new byte[]{1,9,0,2,2,0,0,0,0,0}})
            Check(!BasiliskCharge.ValidControlWrite(2,12,b),"Unsafe action "+BitConverter.ToString(b));
        Console.WriteLine("PASS: extended reports, legacy profiles, import and rollback");
    }

    static void TestClutchAxes()
    {
        foreach (int value in new[]{100,400,800,1023,30000})
        {
            int id=BasiliskActions.Clutch(value,value);
            Check(id==BasiliskActions.Clutch(value) && BasiliskActions.Valid(id) &&
                BasiliskActions.ClutchX(id)==value && BasiliskActions.ClutchY(id)==value,"Linked axes "+value);
            Check(!BasiliskActions.Valid(0x40000000 | (value<<15) | value),"Duplicate split ID");
        }
        foreach (int bad in new[]{-1,0,99,30001,32767,65536})
            Check(BasiliskActions.Clutch(bad,400)==-1 && BasiliskActions.Clutch(400,bad)==-1,"Invalid axis "+bad);
        foreach (int bad in new[]{0,99,30001,32767})
            Check(!BasiliskActions.Valid(0x40000000 | (bad<<15) | 800) &&
                !BasiliskActions.Valid(0x40000000 | (800<<15) | bad),"Invalid packed ID "+bad);

        var mouse=new Mouse();
        mouse.Buttons[15]=new byte[]{1,15,0,6,5,5,1,144,3,32};
        var original=mouse.Import();
        int split=original.Current.Bindings[9];
        Check(split==(0x40000000 | (400<<15) | 800) && BasiliskActions.Group(split)==2 &&
            BasiliskActions.Name(split)=="Удержание 400×800 DPI","Split ID and caption");
        Check(!original.Current.Split && original.Copy().Current.Bindings[9]==split,"Independent of stage axes");
        var draft=original.Copy();
        draft.Current.Bindings[9]=BasiliskActions.Clutch(800,400);
        mouse.LoseAck=1;
        string before=mouse.State();
        try { mouse.Apply(draft,MouseSection.Buttons); throw new Exception("Lost ACK accepted"); }
        catch(IOException) { Check(mouse.State()==before && mouse.Writes==2,"Restore original split axes"); }

        foreach (var action in new byte[][] {
            new byte[]{6,1,5,1,144,3,32}, new byte[]{6,5,6,1,144,3,32}, new byte[]{6,4,5,1,144,3,32},
            new byte[]{6,5,5,0,99,3,32}, new byte[]{6,5,5,3,32,0,99},
            new byte[]{6,5,5,117,49,3,32}, new byte[]{6,5,5,3,32,117,49}})
        {
            var unknown=new Mouse();
            unknown.Buttons[15]=new byte[]{1,15,0}.Concat(action).ToArray();
            var snapshot=BasiliskCharge.ReadSnapshot(0,unknown.Get);
            Check(snapshot.Actions[9]<0 && !BasiliskCharge.ValidControlWrite(2,12,unknown.Buttons[15]),"Unsafe report");
            snapshot.Merge(draft,new[]{false,true,false,false,false,false});
            Check(draft.Current.Bindings[9]==BasiliskActions.Clutch(800,400),"Unknown report changed draft");
            try { unknown.Apply(draft,MouseSection.Buttons); throw new Exception("Unknown report overwritten"); }
            catch(IOException) { Check(unknown.Writes==0,"Write before validation"); }
        }
        Console.WriteLine("PASS: independent clutch axes, canonical IDs, unknown actions and rollback");
    }

    static void TestRotation(int key,byte id)
    {
        var mouse = new Mouse();
        var before = mouse.Import();
        string raw = mouse.State();
        Check(before.Current.Bindings.SequenceEqual(new[]{0,1,2,3,4,5,6,7,8,9,10,15,16}),"Initial bindings");
        var draft = before.Copy();
        draft.Current.Bindings[key] = BasiliskActions.Keyboard(5,4);
        BasiliskCharge.SetControls(draft,MouseSection.Buttons,key,mouse.Get,mouse.Set);
        Check(mouse.Writes==1 && mouse.Buttons[id].SequenceEqual(new byte[]{1,id,0,2,2,5,4,0,0,0}),
            "Rotation report "+key);
        var readback = mouse.Import();
        Check(readback.Current.Bindings.SequenceEqual(draft.Current.Bindings),"Readback and neighbours "+key);
        readback.Current.Bindings[key] = before.Current.Bindings[key];
        BasiliskCharge.SetControls(readback,MouseSection.Buttons,key,mouse.Get,mouse.Set);
        Check(mouse.Writes==2 && mouse.State()==raw,"Exact report restoration "+key);
        Check(mouse.Import().Current.Bindings.SequenceEqual(before.Current.Bindings),"Restored import "+key);
        Console.WriteLine("PASS: {0:X2} shortcut, fresh import, other bindings and exact restoration",id);
    }

    static void TestWrongReadback(bool restore)
    {
        var mouse = new Mouse();
        string raw = mouse.State();
        var draft = mouse.Import();
        draft.Current.Bindings[11] = BasiliskActions.Keyboard(5,4);
        byte[] wrong = {1,9,0,2,2,5,5,0,0,0};
        Action<byte,byte,byte[]> write = (type,cmd,data) => {
            Check(type==2 && cmd==12 && data[1]==9,"Unexpected write target");
            mouse.Set(type,cmd,data);
            // Both writes get an ACK. The receiver applies another valid shortcut.
            if(mouse.Writes==1 || !restore) mouse.Buttons[9] = wrong;
        };
        try {
            BasiliskCharge.SetControls(draft,MouseSection.Buttons,11,mouse.Get,write);
            throw new Exception("ACK with mismatched assignment accepted");
        }
        catch(IOException error) {
            Check(error.Message.Contains("Не совпало значение 02/0C"),"Wrong error: "+error.Message);
            Check(error.Message.Contains("Исходные параметры восстановлены")==restore &&
                error.Message.Contains("Восстановление не подтверждено")==!restore,"Rollback status: "+error.Message);
        }
        Check(mouse.Writes==2 && (restore ? mouse.State()==raw : mouse.Buttons[9].SequenceEqual(wrong)),
            "Rollback after acknowledged mismatch");
        Console.WriteLine("PASS: ACK with wrong assignment, rollback "+(restore ? "verified" : "unconfirmed"));
    }

    static void TestButtonSlots()
    {
        for(int i=0;i<Ids.Length;i++)
        {
            var mouse = new Mouse();
            var draft = new BasiliskProfiles();
            BasiliskCharge.SetControls(draft,MouseSection.Buttons,i+1,mouse.Get,mouse.Set);
            Check(mouse.Writes==0,"Preserve factory action "+i);
            draft.Current.Bindings[i+1]=11;
            BasiliskCharge.SetControls(draft,MouseSection.Buttons,i+1,mouse.Get,mouse.Set);
            Check(mouse.Writes==1 && mouse.Buttons[Ids[i]].SequenceEqual(new byte[] {1,Ids[i],0,2,2,1,6,0,0,0}),
                "Only selected button "+i);
        }
    }
    static int Main()
    {
        try { Run(); return 0; }
        catch(Exception ex) { Console.Error.WriteLine(ex); return 1; }
    }
}
