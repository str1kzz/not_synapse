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

    sealed class Mouse
    {
        public readonly Dictionary<int,byte[]> Fields = new Dictionary<int,byte[]>();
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
            Fields[0x20c] = new byte[] {1,15,0,6,1,5,1,144,1,144};
            foreach (int i in new int[]{20,22,23}) Fields[512+i] = new byte[] {1,0};
        }

        public byte[] Get(byte type,byte cmd,int length,params byte[] args)
        {
            Check(cmd>=128,"Unexpected write");
            if (type==5) return cmd==129 ? new byte[]{5,1} : new byte[]{cmd==132 ? Active : (byte)1};
            byte[] data = (byte[])Fields[256*type+cmd-128].Clone();
            Check(data.Length==length,"GET size");
            if (args.Length>0) data[0] = args[0];
            if (StaleLive && type==2 && cmd==150 && args[0]==0) data[1] = 0;
            return data;
        }

        public void Set(byte type,byte cmd,byte[] data)
        {
            Check(BasiliskCharge.ValidControlWrite(type,cmd,data),"Write allowlist");
            Fields[256*type+cmd] = (byte[])data.Clone();
            if (++Writes==LoseAck) throw new IOException("Lost ACK");
        }

        public string State()
        {
            return string.Join(";",Fields.OrderBy(k=>k.Key).Select(k=>BitConverter.ToString(k.Value)));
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
            var result=BasiliskCharge.ReadSnapshot(0,(type,cmd,size,args) => {
                if (type==15 || type==2 && cmd==140 && args[1]!=15) return null;
                return device.Get(type,cmd,size,args);
            });
            Check(result.Actions[9]==n,"Action "+n);
        }
        for(int n=5;n<=30;n++)
        {
            d.Threshold=n;
            device.Apply(d,MouseSection.Power);
            Check((device.Fields[0x701][0]*100+127)/255==n,"Threshold "+n);
        }
        var stale=new Mouse { StaleLive=true };
        string original=stale.State();
        try { stale.Apply(d,MouseSection.Wheel); throw new Exception("Wrong live value accepted"); }
        catch (IOException) { Check(original==stale.State(),"Restore live mismatch"); }
        var bad=new Mouse { Active=0 };
        try { bad.Apply(d,MouseSection.Power); throw new Exception("No slot"); } catch(IOException) { }
        bad.Active=1;
        bad.Fields[0x20c][3]=99;
        try { bad.Apply(d,MouseSection.Buttons); throw new Exception("Unknown action"); } catch(IOException) { }
        try { BasiliskCharge.SetControls(d,MouseSection.Buttons,0,bad.Get,bad.Set); throw new Exception("Left"); }
        catch (ArgumentException) { }
        Check(bad.Writes==0,"Invalid originals");
        Check(!BasiliskCharge.ValidControlWrite(2,12,new byte[]{1,1,0,1,1,2,0,0,0,0}) &&
            !BasiliskCharge.ValidControlWrite(2,12,new byte[]{1,2,1,1,1,2,0,0,0,0}) &&
            !BasiliskCharge.ValidControlWrite(5,4,new byte[]{1}) &&
            !BasiliskCharge.ValidControlWrite(7,1,new byte[]{78}) &&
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
        Check(BasiliskActions.KeyNames.Length==98, "Keyboard range");

        // Explicit expectations for the standard layer, independent from the encoder.
        int[] values={15,16,17,18,19,20,21,22,23,24,25,26,27,
            BasiliskActions.Keyboard(3,22),BasiliskActions.Keyboard(0,69),
            BasiliskActions.Clutch(100),BasiliskActions.Clutch(1250),BasiliskActions.Clutch(30000)};
        string[] expected={
            "01010900000000","01010A00000000","0B010100000000",
            "06010100000000","06010200000000","06010700000000",
            "0A0200E9000000","0A0200EA000000","0A0200E2000000","0A0200CD000000",
            "0A0200B5000000","0A0200B6000000","0A0200B7000000",
            "02020316000000","02020045000000","06050500640064","06050504E204E2","06050575307530"};
        for(int i=0;i<values.Length;i++)
        {
            draft.Current.Bindings[9]=values[i];
            var mouse=new Mouse();
            mouse.Apply(draft,MouseSection.Buttons);
            var report=mouse.Fields[0x20c];
            Check(BitConverter.ToString(report).Replace("-","")=="010F00"+expected[i],"Encoding "+i);
            mouse.Apply(draft,MouseSection.Buttons);
            Check(mouse.Writes==1,"Duplicate "+i);
            var snap=BasiliskCharge.ReadSnapshot(0,(type,cmd,size,args) => {
                if(type==15 || type==2 && cmd==140 && args[1]!=15) return null;
                return mouse.Get(type,cmd,size,args);
            });
            var imported=new BasiliskProfiles();
            snap.Merge(imported,new[]{false,true,false,false,false,false});
            Check(imported.Copy().Current.Bindings[9]==values[i],"Import "+i);
            var fail=new Mouse {LoseAck=1};
            string before=fail.State();
            try { fail.Apply(draft,MouseSection.Buttons); throw new Exception("Missing ACK accepted"); }
            catch(IOException) { Check(fail.State()==before,"Restore "+i); }
        }
        foreach(int key in new[]{11,12})
        {
            byte id=(byte)(key-2);
            var mouse=new Mouse();
            mouse.Fields[0x20c]=new byte[]{1,id,0,1,1,id,0,0,0,0};
            draft.Current.Bindings[key]=BasiliskActions.Keyboard(5,4);
            BasiliskCharge.SetControls(draft.Copy(),MouseSection.Buttons,key,mouse.Get,mouse.Set);
            Check(mouse.Fields[0x20c].SequenceEqual(new byte[]{1,id,0,2,2,5,4,0,0,0}),"Rotation input "+key);
        }
        foreach(var b in new byte[][] {
            new byte[]{1,9,1,2,2,0,4,0,0,0},new byte[]{1,9,0,2,2,16,4,0,0,0},
            new byte[]{1,9,0,2,2,0,4,0,0,1},new byte[]{1,9,0,10,2,0,255,0,0,0},
            new byte[]{1,9,0,6,5,5,1,0,2,0},new byte[]{1,9,0,6,5,5,0,99,0,99},
            new byte[]{1,9,0,6,5,5,255,255,255,255},new byte[]{1,9,0,2,2,0,0,0,0,0}})
            Check(!BasiliskCharge.ValidControlWrite(2,12,b),"Unsafe action "+BitConverter.ToString(b));
        Console.WriteLine("PASS: extended reports, legacy profiles, import, wheel inputs and rollback");
    }

    static void TestButtonSlots()
    {
        // Captured factory action blocks. Neither the ID nor the original data
        // is taken from the implementation under test.
        byte[] ids = {2,3,52,53,14,96,5,4,15,106};
        string[] data = {
            "01010200000000","01010300000000","0E016800140000","0E016900140000",
            "07010400000000","06010600000000","01010500000000","01010400000000",
            "06010501900190","12010100000000"
        };
        for(int i=0;i<ids.Length;i++)
        {
            var mouse = new Mouse();
            var draft = new BasiliskProfiles();
            mouse.Fields[0x20c] = new byte[] {1,ids[i],0}.Concat(Enumerable.Range(0,7)
                .Select(k => Convert.ToByte(data[i].Substring(k*2,2),16))).ToArray();
            BasiliskCharge.SetControls(draft,MouseSection.Buttons,i+1,mouse.Get,mouse.Set);
            Check(mouse.Writes==0,"Preserve factory action "+i);
            draft.Current.Bindings[i+1]=11;
            BasiliskCharge.SetControls(draft,MouseSection.Buttons,i+1,mouse.Get,mouse.Set);
            Check(mouse.Writes==1 && mouse.Fields[0x20c].SequenceEqual(new byte[] {1,ids[i],0,2,2,1,6,0,0,0}),
                "Only selected button "+i);
        }
    }
    static int Main()
    {
        try { Run(); return 0; }
        catch(Exception ex) { Console.Error.WriteLine(ex); return 1; }
    }
}
