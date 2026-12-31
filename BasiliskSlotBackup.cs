using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;

namespace BarracudaOverlay
{
    internal static partial class BasiliskCharge
    {
        internal static BasiliskSlotBackup BackupSlots(CancellationToken token)
        {
            return WithReceiver((path,get,unused)=>BasiliskSlotBackup.CaptureWithLayers(SlotReader(get,token),token));
        }

        internal static byte[] BackupButtonIds { get { return ButtonIds.Skip(1).ToArray(); } }
    }

    // The disk format stores GET replies only. A file is replayed into the decoder in memory,
    // never into the transport. Unknown button reports are preserved solely for comparison.
    internal sealed class BasiliskSlotBackup
    {
        private const string Header="not_synapse Basilisk 1532:00AB 0100 slots v1";
        private const string LayerHeader="not_synapse Basilisk 1532:00AB 0100 slots v2";
        internal const string Filter="Копия слотов Basilisk (*.bslots)|*.bslots";
        private readonly SortedDictionary<string,string> reports=new SortedDictionary<string,string>(StringComparer.Ordinal);
        private readonly List<BasiliskSnapshot> slots=new List<BasiliskSnapshot>();
        private readonly List<string> layerSummary=new List<string>();
        private bool HasLayer { get { return layerSummary.Count!=0; } }
        private byte Active { get { return slots[0].Active; } }
        internal BasiliskSnapshot[] Slots { get { return slots.ToArray(); } }
        private BasiliskSlotBackup() {}

        private static InvalidDataException Invalid()
        {
            return new InvalidDataException("Копия слотов неполная или повреждена. Проверьте подключение и повторите чтение.");
        }

        private static string Key(byte type,byte command,int length,byte[] args)
        {
            return BitConverter.ToString(new byte[]{type,command,(byte)length}.Concat(args).ToArray());
        }

        private static void Validate(byte type,byte command,int size,byte[] args,byte[] value,bool layers)
        {
            if (value==null || command<128 || (size!=0 && value.Length!=size)) throw Invalid();
            if (type==5)
            {
                if (command==0x81 ? value.Length<2 || value.Length>6 : value.Length!=1) throw Invalid();
                return;
            }
            if (args.Length==0) return;
            for (int i=0;i<args.Length;i++)
                if (value[i]!=args[i] && !(type==15 && command==0x82 && i==0 && value[0]==0) &&
                    !(layers && type==2 && command==0x8c && i==2 && value[2]==1)) throw Invalid();
        }

        private void Decode(BasiliskCharge.QuerySetting read,CancellationToken token,bool layers)
        {
            BasiliskCharge.QuerySetting query=(type,cmd,size,args)=>{
                token.ThrowIfCancellationRequested();
                var reply=read(type,cmd,size,args);
                token.ThrowIfCancellationRequested();
                Validate(type,cmd,size,args,reply,layers);
                string key=Key(type,cmd,size,args),hex=BitConverter.ToString(reply),previous;
                if (reports.TryGetValue(key,out previous) && previous!=hex)
                    throw new IOException("Во время чтения изменились настройки мыши. Повторите попытку.");
                reports[key]=hex;
                return reply;
            };
            var first=BasiliskCharge.ReadSnapshot(0,query);
            if (first.Active==0) throw Invalid();
            slots.Add(first);
            foreach (byte slot in first.Slots.Where(n=>n!=first.Active))
                slots.Add(BasiliskCharge.ReadSnapshot(slot,query));
            query(5,0x84,0);
            foreach (var s in slots)
                if (s.X==null || !s.FreeSpin.HasValue || !s.Smart.HasValue || !s.Acceleration.HasValue ||
                    s.FreeSpin==true && s.Smart==true || s.Rate==0 || s.Minutes==0 ||
                    s.Brightness.Any(v=>v<0)) throw Invalid();
        }

        internal static BasiliskSlotBackup Capture(BasiliskCharge.QuerySetting get,CancellationToken token)
        {
            return Capture(get,token,false);
        }

        private static BasiliskSlotBackup Capture(BasiliskCharge.QuerySetting get,CancellationToken token,bool layers)
        {
            var a=new BasiliskSlotBackup();
            a.Decode(get,token,layers);
            var b=new BasiliskSlotBackup();
            b.Decode(get,token,layers);
            if (!a.reports.SequenceEqual(b.reports))
                throw new IOException("Два чтения не совпали. Проверьте соединение и настройки мыши.");
            return a;
        }

        private string ButtonKey(byte id,byte selector)
        {
            return Key(2,0x8c,10,new byte[]{Active,id,selector});
        }

        // The response marker belongs to the button, not to an individual layer.
        private void AddShifted(int key,byte id,byte[] reply)
        {
            if (reply.Length!=10 || reply[0]!=Active || reply[1]!=id || reply[2]>1 ||
                !reports[ButtonKey(id,0)].StartsWith(BitConverter.ToString(reply,0,3)+"-",StringComparison.Ordinal))
                throw Invalid();
            reports.Add(ButtonKey(id,1),BitConverter.ToString(reply));
            layerSummary.Add("№"+(key+1)+"  "+BasiliskProfile.Buttons[key]+"   ·   "+BasiliskCharge.DescribeLayer(reply));
        }

        internal static BasiliskSlotBackup CaptureWithLayers(BasiliskCharge.QuerySetting get,CancellationToken token)
        {
            var backup=Capture(get,token,true);
            var rows=BasiliskCharge.CompareLayers(backup.Active,get,token);
            token.ThrowIfCancellationRequested();
            var ids=BasiliskCharge.BackupButtonIds;
            if (rows.Length!=ids.Length) throw Invalid();
            for (int i=0;i<ids.Length;i++)
            {
                // CompareLayers checks bank zero against the active slot and returns the live reports.
                var normal=(byte[])rows[i].NormalReport.Clone();
                var shifted=(byte[])rows[i].ShiftedReport.Clone();
                normal[0]=shifted[0]=backup.Active;
                if (backup.reports[backup.ButtonKey(ids[i],0)]!=BitConverter.ToString(normal))
                    throw new IOException("Обычный слой изменился при проверке Hypershift. Повторите чтение.");
                backup.AddShifted(i+1,ids[i],shifted);
            }
            return backup;
        }

        internal string Serialize()
        {
            return (HasLayer ? LayerHeader : Header)+"\r\n"+String.Join("\r\n",reports.Select(p=>p.Key+"="+p.Value))+"\r\n";
        }

        internal void Save(string path)
        {
            if (!String.Equals(Path.GetExtension(path),".bslots",StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("Выберите расширение .bslots.");
            byte[] data=Encoding.ASCII.GetBytes(Serialize());
            using (var file=new FileStream(path,FileMode.CreateNew,FileAccess.Write,FileShare.None))
                file.Write(data,0,data.Length);
        }

        internal static BasiliskSlotBackup Load(string path)
        {
            string text;
            using (var file=File.OpenRead(path))
            {
                if (file.Length<Header.Length || file.Length>32768) throw Invalid();
                using (var reader=new StreamReader(file,new UTF8Encoding(false,true),false)) text=reader.ReadToEnd();
            }
            var records=new Dictionary<string,byte[]>(StringComparer.Ordinal);
            bool hasLayer;
            using (var reader=new StringReader(text))
            {
                var header=reader.ReadLine();
                hasLayer=header==LayerHeader;
                if (!hasLayer && header!=Header) throw Invalid();
                string line;
                while ((line=reader.ReadLine())!=null)
                {
                    var pair=line.Split('=');
                    if (pair.Length!=2 || pair[1].Length>114 || records.ContainsKey(pair[0])) throw Invalid();
                    var fields=pair[1].Split('-');
                    var bytes=new byte[fields.Length];
                    for (int i=0;i<fields.Length;i++)
                        if (fields[i].Length!=2 || !Byte.TryParse(fields[i],NumberStyles.AllowHexSpecifier,
                            CultureInfo.InvariantCulture,out bytes[i])) throw Invalid();
                    records.Add(pair[0],bytes);
                }
            }
            var backup=new BasiliskSlotBackup();
            backup.Decode((type,cmd,size,args)=>{
                byte[] bytes;
                if (!records.TryGetValue(Key(type,cmd,size,args),out bytes)) throw Invalid();
                return bytes;
            },CancellationToken.None,hasLayer);
            if (hasLayer)
            {
                var ids=BasiliskCharge.BackupButtonIds;
                for (int i=0;i<ids.Length;i++)
                {
                    byte[] reply;
                    if (!records.TryGetValue(backup.ButtonKey(ids[i],1),out reply)) throw Invalid();
                    backup.AddShifted(i+1,ids[i],reply);
                }
            }
            if (backup.reports.Count!=records.Count) throw Invalid();
            return backup;
        }

        internal string Compare(BasiliskSlotBackup other)
        {
            var differences=new List<string>();
            bool sameLayer=HasLayer && other.HasLayer && Active==other.Active;
            foreach (var key in reports.Keys.Union(other.reports.Keys))
            {
                string a,b;
                reports.TryGetValue(key,out a);
                other.reports.TryGetValue(key,out b);
                if (a==b) continue;
                string[] fields=key.Split('-');
                string prefix=fields.Length>3 ? "Слот "+fields[3]+"   " : "";
                string name;
                switch (key.Substring(0,5))
                {
                    case "05-80": name="Число слотов"; break;
                    case "05-81": name="Список слотов"; break;
                    case "05-84": name="Активный слот"; break;
                    case "04-86": name="Ступени DPI"; break;
                    case "00-85": name="Частота опроса"; break;
                    case "07-83": name="Сон"; break;
                    case "07-81": name="Порог заряда"; break;
                    case "02-8C":
                        bool shifted=fields[5]=="01";
                        if (shifted && !sameLayer) continue;
                        // The third response byte changes on both layers after a single SET.
                        // It is retained for byte-level checks, but is not part of the action.
                        if (a!=null && b!=null && a.Substring(9)==b.Substring(9)) continue;
                        name=(shifted ? "Hypershift · " : "")+"Кнопка HID "+fields[4];
                        break;
                    case "0F-82": name="Эффект зоны "+fields[4]; break;
                    case "0F-84": name="Яркость зоны "+fields[4]; break;
                    case "02-94": name="Режим колеса"; break;
                    case "02-96": name="Ускорение"; break;
                    case "02-97": name="Smart-Reel"; break;
                    default: name=key; break;
                }
                differences.Add(prefix+name+"   "+(a==null ? "только на мыши" : b==null ? "только в файле" : "отличается"));
            }
            string note=sameLayer ? "Hypershift проверен для слота "+Active+"." :
                !HasLayer || !other.HasLayer ? "Hypershift не проверен. Копия v1 не содержит второй слой." :
                "Hypershift не проверен. Активные слоты различаются.";
            return note+"\r\n"+(differences.Count==0 ? "Совпадают все проверенные параметры и назначения." :
                "Различий   "+differences.Count+"\r\n"+String.Join("\r\n",differences));
        }

        internal string Summary()
        {
            var info=HasLayer ? "Hypershift · слот "+Active+" · только для сверки\r\n"+String.Join("\r\n",layerSummary) :
                "Копия v1 · без Hypershift";
            return String.Join("\r\n\r\n",slots.Select(s=>"Слот "+s.Slot+(s.Active==s.Slot ? " · активный" : "")+
                "\r\n"+String.Join("\r\n",s.Summary().Where(v=>v!=null).Concat(
                s.SkippedActions.Select((v,i)=>v==null ? null : "№"+(i+1)+"   "+v).Where(v=>v!=null)))))+
                "\r\n\r\n"+info;
        }
    }

    internal sealed partial class BasiliskProfiles
    {
        internal void ImportSlots(BasiliskSlotBackup backup)
        {
            var snapshots=backup.Slots;
            if (Profiles.Length+snapshots.Length>Limit) throw new InvalidDataException("Не хватает места для всех слотов.");
            var next=Copy();
            foreach (var snapshot in snapshots.Reverse())
            {
                next.Append(new BasiliskProfile(),"Слот "+snapshot.Slot);
                snapshot.Merge(next,new[]{true,true,true,true,false,false});
            }
            if (!next.Valid()) throw new InvalidDataException("Не удалось проверить профили из копии.");
            Profiles=next.Profiles;
            Version=next.Version;
            Selected=next.Selected;
        }
    }
}
