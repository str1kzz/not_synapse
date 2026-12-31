using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;

namespace BarracudaOverlay
{
    // Only records with our metadata are eligible for event readback.
    internal sealed class BasiliskMacroCatalog
    {
        internal readonly int Count;
        internal readonly int[] Ids;
        internal readonly Dictionary<int,string> Names=new Dictionary<int,string>();
        internal readonly Dictionary<int,string> Owned=new Dictionary<int,string>();
        internal bool Complete { get { return Count==Ids.Length; } }

        private BasiliskMacroCatalog(int count=-1,int[] ids=null)
        {
            Count=count;
            Ids=ids ?? new int[0];
        }

        private static int Word(byte[] b,int at) { return b[at]*256+b[at+1]; }

        private static int[] Directory(BasiliskCharge.QuerySetting get,int count)
        {
            var ids=new int[count];
            for (int offset=0;offset<count;offset+=32)
            {
                int n=Math.Min(32,count-offset),size=4+n*2;
                var reply=offset==0 ? get(6,0x8b,size) : get(6,0x8b,size,0,(byte)offset);
                if (reply==null || reply.Length!=size || Word(reply,0)!=offset || Word(reply,2)!=n) return null;
                for (int i=0;i<n;i++) ids[offset+i]=Word(reply,4+2*i);
            }
            if (ids.Contains(0) || ids.Distinct().Count()!=count) return null;
            return ids;
        }

        private static byte[] NamePages(BasiliskCharge.QuerySetting get,int id)
        {
            byte high=(byte)(id>>8),low=(byte)id;
            var bytes=new List<byte>(128);
            foreach (byte offset in new byte[]{0,64})
            {
                var page=get(6,0x8c,70,high,low,0,offset);
                if (page==null || page.Length!=70 ||
                    !page.Take(6).SequenceEqual(new byte[]{high,low,0,offset,0,250})) return null;
                bytes.AddRange(page.Skip(6));
                if (bytes.IndexOf(0,20)>=0) break;
            }
            return bytes.ToArray();
        }

        internal static string Label(byte[] data)
        {
            int end=Array.IndexOf(data,(byte)0,20);
            if (end<=20 || end>=120) return null;
            string name;
            try { name=new UTF8Encoding(false,true).GetString(data,20,end-20); }
            catch (DecoderFallbackException) { return null; }
            if (String.IsNullOrWhiteSpace(name) || name.Any(ch=>Char.IsControl(ch) ||
                Char.GetUnicodeCategory(ch)==UnicodeCategory.Format || ch=='\u2028' || ch=='\u2029')) return null;
            return name.Trim();
        }

        internal static BasiliskMacroCatalog Read(BasiliskCharge.QuerySetting get,int[] referenced,CancellationToken token,
            bool includeUploads=false)
        {
            BasiliskCharge.QuerySetting read=(type,cmd,size,args)=>{
                token.ThrowIfCancellationRequested();
                byte[] result;
                try { result=get(type,cmd,size,args); }
                catch (IOException) { result=null; }
                token.ThrowIfCancellationRequested();
                return result;
            };
            var first=read(6,0x80,2);
            if (first==null || first.Length!=2 || Word(first,0)>100) return new BasiliskMacroCatalog();
            int count=Word(first,0);
            var ids=Directory(read,count);
            var catalog=new BasiliskMacroCatalog(count,ids==null ? null : ids.OrderBy(x=>x).ToArray());
            foreach (int id in catalog.Ids)
            {
                bool linked=referenced.Contains(id);
                if (!linked && !includeUploads) continue;
                var one=NamePages(read,id);
                if (one==null) continue;
                bool ours=includeUploads && BasiliskCharge.HasUploadPrefix(one);
                if (!linked && !ours) continue;
                var two=NamePages(read,id);
                if (two==null || !one.SequenceEqual(two)) continue;
                var name=Label(one);
                if (name==null) continue;
                if (ours)
                {
                    string signature=BasiliskCharge.VerifiedUpload(read,id,one);
                    if (signature!=null) catalog.Owned.Add(id,signature);
                }
                if (linked || catalog.Owned.ContainsKey(id)) catalog.Names.Add(id,name);
            }
            var last=read(6,0x80,2);
            if (last==null || !first.SequenceEqual(last)) return new BasiliskMacroCatalog();
            if (ids!=null && count>0)
            {
                var again=Directory(read,count);
                if (again==null || !ids.SequenceEqual(again)) return new BasiliskMacroCatalog(count);
            }
            return catalog;
        }
    }
}
