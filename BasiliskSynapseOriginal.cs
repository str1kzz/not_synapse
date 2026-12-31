using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Xml;

namespace BarracudaOverlay
{
    // Keep only immutable strings read from the package used for the preview. Neither
    // the source path nor an editable BasiliskProfile participates in extraction.
    internal sealed partial class BasiliskSynapseOriginal
    {
        private const int Limit=4194304;
        [DataContract] private sealed class Package
        {
            [DataMember(Order=0)] public int productId;
            [DataMember(Order=1)] public string deviceName;
            [DataMember(Order=2)] public string category;
            [DataMember(Order=3)] public Entry[] profiles;
            [DataMember(Order=4)] public Entry[] macros;
        }

        [DataContract] private sealed class Entry
        {
            [DataMember(Order=0)] public string name;
            [DataMember(Order=1)] public string payload;
            [DataMember(Order=2)] public string hash;
        }

        private readonly Package package;
        private readonly byte[] unchanged;
        internal readonly string Reason;
        internal bool Available { get { return package!=null; } }
        internal int MacroCount { get { return Available ? package.macros.Length : 0; } }

        private BasiliskSynapseOriginal(Package package,byte[] unchanged)
        {
            this.package=package;
            this.unchanged=unchanged;
        }

        private BasiliskSynapseOriginal(string reason) { Reason=reason; }

        private static InvalidDataException Invalid()
        {
            return new InvalidDataException("Для сохранения оригинала нужен исходный экспорт Basilisk из Synapse 4.");
        }

        private static XmlElement Parse(byte[] bytes)
        {
            var quota=new XmlDictionaryReaderQuotas {MaxDepth=32,MaxNameTableCharCount=65536,
                MaxStringContentLength=Limit,MaxArrayLength=65536};
            var doc=new XmlDocument { XmlResolver=null };
            try
            {
                // A short malicious JSON array can expand into a very large DOM.
                using (var json=JsonReaderWriterFactory.CreateJsonReader(bytes,quota))
                {
                    int nodes=0;
                    while (json.Read()) if (++nodes>196608) throw Invalid();
                }
                using (var json=JsonReaderWriterFactory.CreateJsonReader(bytes,quota)) doc.Load(json);
            }
            catch (XmlException) { throw Invalid(); }
            catch (FormatException) { throw Invalid(); }
            var root=doc.DocumentElement;
            if (root==null || root.GetAttribute("type")!="object") throw Invalid();
            foreach (XmlElement obj in doc.SelectNodes("//*[@type='object']"))
            {
                if (obj.HasAttribute("__type")) throw Invalid();
                var fields=new HashSet<string>(StringComparer.Ordinal);
                foreach (XmlElement field in obj.ChildNodes)
                    if (field.NamespaceURI.Length!=0 || !fields.Add(field.Name)) throw Invalid();
            }
            return root;
        }

        private static string Field(XmlElement obj,string name,string type="string")
        {
            var child=obj[name];
            if (child==null || child.GetAttribute("type")!=type) throw Invalid();
            return child.InnerText;
        }

        private static XmlElement[] Items(XmlElement obj,string name,int limit)
        {
            var list=obj[name];
            if (list==null || list.GetAttribute("type")!="array" || list.ChildNodes.Count>limit) throw Invalid();
            return list.ChildNodes.Cast<XmlElement>().ToArray();
        }

        private static Guid Id(XmlElement obj)
        {
            Guid id;
            if (obj==null || !Guid.TryParseExact(Field(obj,"guid"),"D",out id) || id==Guid.Empty) throw Invalid();
            return id;
        }

        private static Entry ReadEntry(XmlElement item,out XmlElement payload)
        {
            if (item.GetAttribute("type")!="object" || item.ChildNodes.Count!=3) throw Invalid();
            var entry=new Entry {name=Field(item,"name"),payload=Field(item,"payload"),hash=Field(item,"hash")};
            // Treat the original hash as opaque. Never synthesize one for a modified entry.
            if (String.IsNullOrWhiteSpace(entry.name) || entry.name.Length>256 || entry.name.Any(Char.IsControl) ||
                entry.hash.Length!=32 || !entry.hash.All(Uri.IsHexDigit)) throw Invalid();
            byte[] decoded;
            try { decoded=Convert.FromBase64String(entry.payload); }
            catch (FormatException) { throw Invalid(); }
            payload=Parse(decoded);
            return entry;
        }

        private static HashSet<Guid> References(XmlElement profile)
        {
            var ids=new HashSet<Guid>();
            int found=0;
            if (profile["mappings"]!=null)
            foreach (var mapping in Items(profile,"mappings",512))
            {
                if (mapping.GetAttribute("type")!="object") throw Invalid();
                var group=mapping["macroGroup"];
                if (mapping["outputType"]!=null && Field(mapping,"outputType")=="macroGroup")
                {
                    ids.Add(Id(group));
                    found++;
                }
                else if (group!=null) throw Invalid();
            }
            if (found!=profile.SelectNodes(".//macroGroup").Count)
                throw new InvalidDataException("В профиле есть ссылки на макросы неизвестного формата.");
            return ids;
        }

        internal static BasiliskSynapseOriginal[] Read(byte[] raw)
        {
            if (raw==null || raw.Length<2 || raw.Length>Limit) throw Invalid();
            var snapshot=(byte[])raw.Clone();
            var root=Parse(snapshot);
            string product=Field(root,"productId","number");
            if ((product!="170" && product!="171") || Field(root,"category")!="MOUSE" ||
                root.ChildNodes.Cast<XmlElement>().Any(n=>n.Name!="productId" && n.Name!="deviceName" &&
                    n.Name!="category" && n.Name!="profiles" && n.Name!="macros")) throw Invalid();
            string device=root["deviceName"]==null ? "" : Field(root,"deviceName");
            if (device.Length>256 || device.Any(Char.IsControl)) throw Invalid();
            var profiles=Items(root,"profiles",128);
            if (profiles.Length==0) throw Invalid();
            var macros=new List<KeyValuePair<Guid,Entry>>();
            var unique=new HashSet<Guid>();
            var ambiguous=new HashSet<Guid>();
            if (root["macros"]!=null)
            foreach (var item in Items(root,"macros",512))
            {
                XmlElement payload;
                var entry=ReadEntry(item,out payload);
                var id=Id(payload);
                if (payload["macroEvents"]==null || payload["macroEvents"].GetAttribute("type")!="array" ||
                    payload.SelectSingleNode(".//macroGroup")!=null) throw Invalid();
                if (!unique.Add(id)) ambiguous.Add(id);
                macros.Add(new KeyValuePair<Guid,Entry>(id,entry));
            }
            var result=new BasiliskSynapseOriginal[profiles.Length];
            for (int i=0;i<profiles.Length;i++)
            {
                try
                {
                    XmlElement payload;
                    var entry=ReadEntry(profiles[i],out payload);
                    Id(payload);
                    if (Field(payload,"name")!=entry.name) throw Invalid();
                    var ids=References(payload);
                    if (ids.Any(id=>!unique.Contains(id) || ambiguous.Contains(id)))
                        throw new InvalidDataException("Не найден связанный макрос или в файле повторяется его идентификатор.");
                    var linked=macros.Where(pair=>ids.Contains(pair.Key)).Select(pair=>pair.Value).ToArray();
                    var package=new Package {productId=product=="170" ? 170 : 171,deviceName=device,category="MOUSE",
                        profiles=new[]{entry},macros=linked};
                    result[i]=new BasiliskSynapseOriginal(package,
                        profiles.Length==1 && macros.Count==linked.Length ? snapshot : null);
                }
                catch (InvalidDataException ex) { result[i]=new BasiliskSynapseOriginal(ex.Message); }
            }
            return result;
        }

        internal void Save(string path)
        {
            if (!Available) throw new InvalidDataException(Reason);
            if (!String.Equals(Path.GetExtension(path),".synapse4",StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("Выберите новый файл с расширением .synapse4.");
            BasiliskSynapseExport.SaveNew(path,file=>{
                if (unchanged!=null) file.Write(unchanged,0,unchanged.Length);
                else new DataContractJsonSerializer(typeof(Package)).WriteObject(file,package);
                if (file.Length>Limit) throw Invalid();
            });
        }
    }
}
