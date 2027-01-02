using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text;
using System.Windows.Forms;
using System.Xml;
using Mapping=BarracudaOverlay.BasiliskSynapseAssignments.Mapping;

namespace BarracudaOverlay
{
    // Only the confirmed Basilisk V3 Pro 30K export layout. Ignore executable paths and
    // unsupported commands. A file never changes the device or enables an action on its own.
    internal sealed class BasiliskSynapseImport
    {
        // The JSON serializer populates these private DTOs by reflection.
#pragma warning disable 0649
        [DataContract] private class Package
        {
            [DataMember] public int productId;
            [DataMember] public string category;
            [DataMember] public Entry[] profiles,macros;
        }
        [DataContract] private class Entry
        {
            [DataMember] public string name,payload;
        }
        [DataContract] private class Macro
        {
            [DataMember] public string guid;
        }
        [DataContract] private class Profile
        {
            [DataMember] public Stages dpiStages;
            [DataMember] public Pair dpi;
            [DataMember] public Wheel scrollWheel;
            [DataMember] public Brightness brightness;
            [DataMember] public IdleSettings switchOffLighting;
            [DataMember] public int pollingRateWireless;
        }
        [DataContract] private class IdleSettings
        {
            [DataMember] public bool? isIdleEnabled;
            [DataMember] public object isDisplayOn;
            [DataMember] public int? idleMinutes;
        }
        [DataContract] private class Brightness
        {
            [DataMember] public bool? isEnabled;
            [DataMember] public int? value;
        }
        [DataContract] private class Stages
        {
            [DataMember] public Pair[] stages;
            [DataMember] public int active;
            [DataMember] public bool? enable;
        }
        [DataContract] private class Pair
        {
            [DataMember] public int x,y;
            [DataMember] public bool? visible;
        }
        [DataContract] private class Wheel
        {
            [DataMember] public string scrollMode;
            [DataMember] public bool? smartReelEnabled,accelerationEnabled;
        }
#pragma warning restore 0649
        internal string Name;
        internal string Preview;
        internal int Rate;
        internal int? IdleMinutes;
        internal string MacroText;
        internal readonly BasiliskMacro[] Library;
        private Dictionary<string,Func<BasiliskMacroXml>> originalMacros;
        internal readonly int SkippedMacros;
        internal readonly BasiliskProfile Draft=new BasiliskProfile();
        internal BasiliskSynapseOriginal Original { get; private set; }
        internal readonly Dictionary<int,int> Assignments=new Dictionary<int,int>();
        internal readonly Dictionary<string,int> SkippedMappings=new Dictionary<string,int>();
        internal readonly HashSet<string> IgnoredGroups=new HashSet<string>();
        internal readonly bool HasWheel,HasBrightness,HasIdle;
        internal readonly int WirelessRate;
        internal readonly int? DisabledBrightness;

        private string ReadMacro(Mapping m,int key,Dictionary<string,BasiliskMacro> macros)
        {
            if (key!=4) return "Макрос на другой кнопке";
            if (m.macroGroup==null || String.IsNullOrEmpty(m.macroGroup.guid)) return "Нет ссылки на макрос";
            if (m.macroGroup.macroPlaybackOption!="Once") return "Макрос с другим режимом повтора";
            BasiliskMacro found;
            if (!macros.TryGetValue(m.macroGroup.guid,out found)) return "Макрос недоступен или ссылка неоднозначна";
            MacroText=found.Commands;
            return null;
        }

        private void ReadAssignments(Mapping[] mappings,Dictionary<string,BasiliskMacro> macros,List<string> notes)
        {
            if (mappings==null) mappings=new Mapping[0];
            // Both names for right tilt identify the same physical input. Never
            // select between conflicting actions by their position in the file.
            var duplicates=new HashSet<int>(mappings.Where(m=>m!=null && m.isHyperShift==false)
                .GroupBy(BasiliskSynapseAssignments.Key).Where(g=>g.Key>0 && g.Count()>1).Select(g=>g.Key));
            foreach (var m in mappings)
            {
                int key=BasiliskSynapseAssignments.Key(m);
                string reason=BasiliskSynapseAssignments.CheckSource(m,key);
                if (reason==null)
                {
                    if (duplicates.Contains(key)) reason="Несколько назначений одной кнопки";
                    else if (m.outputType=="macroGroup") reason=ReadMacro(m,key,macros);
                    else
                    {
                        int action;
                        reason=BasiliskSynapseAssignments.Decode(m,out action);
                        if (reason==null) Assignments.Add(key,action);
                    }
                }
                if (reason==null) continue;
                if (key>=0) reason=BasiliskProfile.Buttons[key]+" · "+reason;
                int count;
                SkippedMappings.TryGetValue(reason,out count);
                SkippedMappings[reason]=count+1;
            }
            if (Assignments.Count>0)
            {
                notes.Add("Доступные назначения обычного слоя");
                foreach (var pair in Assignments.OrderBy(a=>a.Key))
                    notes.Add("№"+(pair.Key+1)+" "+BasiliskProfile.Buttons[pair.Key]+" → "+BasiliskActions.Name(pair.Value));
            }
            if (SkippedMappings.Count>0)
            {
                notes.Add("Пропущено назначений   "+SkippedMappings.Values.Sum());
                foreach (var group in SkippedMappings) notes.Add(group.Key+" · "+group.Value);
            }
        }

        // Isolate each mapping so an invalid numeric field in one assignment
        // cannot prevent reading the rest of the profile.
        private Mapping[] ReadMappingList(XmlDictionaryReader json)
        {
            if (json.GetAttribute("type")!="array")
            {
                if (json.GetAttribute("type")!="null") SkippedMappings["Неверный формат списка назначений"]=1;
                json.Skip();
                return null;
            }
            var result=new List<Mapping>();
            var serializer=new DataContractJsonSerializer(typeof(Mapping));
            var document=new XmlDocument { XmlResolver=null };
            const string invalid="Неверный формат назначения";
            json.ReadStartElement();
            while (json.NodeType==XmlNodeType.Element)
            {
                var node=document.ReadNode(json);
                try
                {
                    using (var reader=new XmlNodeReader(node))
                        result.Add((Mapping)serializer.ReadObject(reader,false));
                    continue;
                }
                catch (SerializationException) { }
                catch (XmlException) { }
                catch (FormatException) { }
                catch (OverflowException) { }
                int count;
                SkippedMappings.TryGetValue(invalid,out count);
                SkippedMappings[invalid]=count+1;
            }
            json.ReadEndElement();
            return result.ToArray();
        }

        // Never display arbitrary property names, arguments or paths.
        private Mapping[] DescribeGroups(byte[] bytes)
        {
            int other=0;
            Mapping[] mappings=null;
            bool seenMappings=false;
            var limits=new XmlDictionaryReaderQuotas { MaxDepth=64,MaxStringContentLength=4194304,
                MaxArrayLength=4194304,MaxNameTableCharCount=4194304 };
            using (var json=JsonReaderWriterFactory.CreateJsonReader(bytes,limits))
            {
                json.MoveToContent();
                json.Read();
                while (json.Depth==1 && json.NodeType==XmlNodeType.Element)
                {
                    switch (json.LocalName)
                    {
                        case "mappings":
                            if (seenMappings) throw new InvalidDataException("Список назначений указан несколько раз.");
                            seenMappings=true;
                            mappings=ReadMappingList(json);
                            continue;
                        case "name": case "guid": case "dpi": case "dpiStages":
                        case "brightness": case "switchOffLighting": case "scrollWheel": case "pollingRateWireless": break;
                        case "pollingRate": IgnoredGroups.Add("Частота по кабелю"); break;
                        case "quickEffects": IgnoredGroups.Add("Быстрые эффекты"); break;
                        case "ledPowerSettings": IgnoredGroups.Add("Питание светодиодов"); break;
                        case "lowBatteryEffects": IgnoredGroups.Add("Индикация разряда"); break;
                        case "sidePanelMappings": IgnoredGroups.Add("Назначения панели"); break;
                        default: other++; break;
                    }
                    json.Skip();
                }
            }
            if (other>0) IgnoredGroups.Add("Прочие поля · "+other);
            return mappings;
        }

        private static T Read<T>(byte[] bytes) where T:class
        {
            using(var stream=new MemoryStream(bytes))
            {
                var value=new DataContractJsonSerializer(typeof(T)).ReadObject(stream) as T;
                if (value==null) throw new InvalidDataException("Пустые данные Synapse.");
                return value;
            }
        }

        internal static BasiliskSynapseImport[] Load(string path)
        {
            byte[] raw;
            using (var file=File.OpenRead(path))
            {
                if (file.Length<2 || file.Length>4194304) throw new InvalidDataException("Допустимый размер файла до 4 МБ.");
                raw=new BinaryReader(file).ReadBytes((int)file.Length);
            }
            var package=Read<Package>(raw);
            if (package.category!="MOUSE" || (package.productId!=170 && package.productId!=171) ||
                package.profiles==null || package.profiles.Length==0 || package.profiles.Length>128)
                throw new InvalidDataException("Нужен экспорт Basilisk V3 Pro 30K из Synapse 4.");
            // Convert each entry once per package, including macros with no button assignment.
            var entries=package.macros ?? new Entry[0];
            var macros=new Dictionary<string,BasiliskMacro>(StringComparer.OrdinalIgnoreCase);
            var sourceById=new Dictionary<string,Func<BasiliskMacroXml>>(StringComparer.OrdinalIgnoreCase);
            var seen=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var order=new List<string>();
            foreach (var m in entries)
            {
                if (m==null || String.IsNullOrEmpty(m.payload)) continue;
                try
                {
                    var bytes=Convert.FromBase64String(m.payload);
                    string guid=Read<Macro>(bytes).guid;
                    if (String.IsNullOrEmpty(guid)) continue;
                    // Ambiguous references must never pick a command by package order.
                    if (!seen.Add(guid)) { macros.Remove(guid); continue; }
                    string commands=BasiliskMacroImport.ConvertOnce(bytes,guid);
                    string name=(m.name ?? "").Trim();
                    if (name.Length==0 || name.Any(Char.IsControl)) name="Макрос";
                    string shortName=ShortName(name,"");
                    macros.Add(guid,new BasiliskMacro { Name=shortName, Commands=commands });
                    sourceById.Add(guid,()=>BasiliskMacroXml.FromSource(shortName,bytes,guid));
                    order.Add(guid);
                }
                catch (InvalidDataException) { }
                catch (FormatException) { }
                catch (SerializationException) { }
                catch (System.Xml.XmlException) { }
            }
            var library=order.Where(macros.ContainsKey).Select(id=>macros[id]).ToArray();
            var items=package.profiles.Select(p=>new BasiliskSynapseImport(p,macros,library,entries.Length-library.Length)).ToArray();
            // Different timings can collapse to identical editor commands. Do not
            // silently choose a source for an ambiguous preview entry.
            var distinct=macros.GroupBy(p=>p.Value.Commands,StringComparer.Ordinal).Where(g=>g.Count()==1)
                .ToDictionary(g=>g.Key,g=>sourceById[g.Single().Key],StringComparer.Ordinal);
            foreach(var item in items) item.originalMacros=distinct;
            // Extraction is stricter than the partial import. Keep the recognized
            // settings available even when a native entry cannot be copied intact.
            try
            {
                var originals=BasiliskSynapseOriginal.Read(raw);
                if (originals.Length==items.Length)
                    for (int i=0;i<items.Length;i++) items[i].Original=originals[i];
            }
            catch (InvalidDataException) { }
            return items;
        }

        internal Func<BasiliskMacroXml> SourceMacro(BasiliskMacro item)
        {
            Func<BasiliskMacroXml> create;
            return originalMacros.TryGetValue(item.Commands,out create) ? create : null;
        }

        private static string ShortName(string name,string suffix)
        {
            int length=Math.Min(name.Length,BasiliskProfiles.NameLimit-suffix.Length);
            if (Char.IsHighSurrogate(name[length-1])) length--;
            return name.Substring(0,length).TrimEnd()+suffix;
        }

        internal BasiliskMacro[] Additions(BasiliskMacro[] existing)
        {
            existing=existing ?? new BasiliskMacro[0];
            var names=new HashSet<string>(existing.Select(m=>m.Name),StringComparer.OrdinalIgnoreCase);
            var commands=new HashSet<string>(existing.Select(m=>m.Commands.Replace("\r\n","\n")),StringComparer.Ordinal);
            var additions=Library.Where(m=>commands.Add(m.Commands.Replace("\r\n","\n"))).Select(m=>m.Copy()).ToArray();
            // An oversized set cannot be imported even into an empty library. Count
            // it without generating thousands of suffixes or a menu of that size.
            if (additions.Length>BasiliskProfiles.MacroLimit) return additions;
            foreach (var entry in additions)
            {
                string name=entry.Name;
                for (int n=2;!names.Add(name);n++)
                    name=ShortName(entry.Name," ("+n+")");
                entry.Name=name;
            }
            return additions;
        }

        private BasiliskSynapseImport(Entry entry,Dictionary<string,BasiliskMacro> macros,BasiliskMacro[] library,int skippedMacros)
        {
            Library=library;
            SkippedMacros=skippedMacros;
            if (entry==null || String.IsNullOrWhiteSpace(entry.name) || entry.name.Any(Char.IsControl))
                throw new InvalidDataException("Некорректное имя профиля.");
            Name=entry.name.Trim();
            if (Name.Length>BasiliskProfiles.NameLimit)
                Name=Name.Substring(0,Char.IsHighSurrogate(Name[BasiliskProfiles.NameLimit-1]) ?
                    BasiliskProfiles.NameLimit-1 : BasiliskProfiles.NameLimit).TrimEnd();
            var bytes=Convert.FromBase64String(entry.payload);
            var p=Read<Profile>(bytes);
            var mappings=DescribeGroups(bytes);
            var d=p.dpiStages;
            if (d==null || !d.enable.HasValue) throw new InvalidDataException("Нет данных о ступенях DPI.");
            if (d.enable.Value && p.dpi!=null) IgnoredGroups.Add("DPI вне режима ступеней");
            if (!d.enable.Value && d.stages!=null && d.stages.Length>0) IgnoredGroups.Add("Отключённый набор ступеней");
            var stages=d.enable.Value ? d.stages : new[]{p.dpi};
            int selected=d.enable.Value ? d.active-1 : 0;
            if (stages==null || stages.Length<1 || stages.Length>5 || selected<0 || selected>=stages.Length ||
                stages.Any(s=>s==null) || stages[selected].visible==false)
                throw new InvalidDataException("Проверьте активную ступень в Synapse.");
            Draft.SetStageOptions(stages.Select(s=>s.x).ToArray(),stages.Select(s=>s.y).ToArray(),
                null,stages.Select(s=>s.visible!=false).ToArray(),selected);
            var active=stages.Where(s=>s.visible!=false).ToArray();
            if (!Draft.Valid()) throw new InvalidDataException("DPI вне диапазона 100–30 000.");
            var notes=new List<string>();
            notes.Add("DPI   "+String.Join(" / ",active.Select(s=>s.x==s.y ? s.x.ToString() : s.x+"×"+s.y))+
                "   ·   активна №"+(Draft.Stage+1));
            if (active.Length!=stages.Length) notes.Add("Скрытых ступеней на ПК   "+(stages.Length-active.Length));
            WirelessRate=p.pollingRateWireless;
            if (BasiliskProfiles.Rates.Contains(p.pollingRateWireless)) Rate=p.pollingRateWireless;
            var wheel=p.scrollWheel;
            if (wheel!=null && (wheel.scrollMode=="Tactile" || wheel.scrollMode=="FreeSpin") &&
                wheel.smartReelEnabled.HasValue && wheel.accelerationEnabled.HasValue &&
                !(wheel.scrollMode=="FreeSpin" && wheel.smartReelEnabled.Value))
            {
                HasWheel=true;
                Draft.FreeSpin=wheel.scrollMode=="FreeSpin";
                Draft.Smart=wheel.smartReelEnabled.Value;
                Draft.Acceleration=wheel.accelerationEnabled.Value;
                notes.Add("Колесо   "+(Draft.FreeSpin ? "свободное" : "с отсечками")+
                    (Draft.Smart ? ", Smart-Reel" : "")+(Draft.Acceleration ? ", ускорение" : ""));
            }
            else notes.Add("Режим колеса пропущен.");
            var light=p.brightness;
            if (light!=null && light.isEnabled.HasValue && light.value>=0 && light.value<=100)
            {
                HasBrightness=true;
                if (!light.isEnabled.Value) DisabledBrightness=light.value;
                int level=light.isEnabled.Value ? light.value.Value : 0;
                Draft.Brightness=new[]{level,level,level};
                notes.Add("Яркость трёх зон   "+level+"%");
            }
            var idle=p.switchOffLighting;
            HasIdle=idle!=null;
            if (idle!=null && idle.isDisplayOn!=null) IgnoredGroups.Add("Правило выключения экрана");
            if (idle!=null && idle.isIdleEnabled.HasValue)
            {
                if (!idle.isIdleEnabled.Value) IdleMinutes=0;
                else if (idle.idleMinutes>=1 && idle.idleMinutes<=15) IdleMinutes=idle.idleMinutes;
                if (IdleMinutes.HasValue)
                    notes.Add("Гашение при простое   "+(IdleMinutes==0 ? "выключено" : IdleMinutes+" мин")+
                        ". Общее правило на ПК меняет яркость мыши после сохранения.");
            }
            ReadAssignments(mappings,macros,notes);
            notes.Add("Остальные значения нового профиля стандартные. Питание, привязки игр и эффекты Chroma не переносятся.");
            if (MacroText!=null)
                notes.Add("\r\nНаклон вправо · однократный макрос на ПК. HOLD сохраняет длительность основной клавиши. Время модификаторов упрощается. Исходное назначение на мыши защищено.\r\n\r\n"+MacroText);
            Preview=String.Join("\r\n",notes);
        }
    }

    internal sealed partial class BasiliskProfiles
    {
        internal void ImportSynapse(BasiliskSynapseImport item,bool rate,bool macro,int key=4,bool library=false,bool idle=false,
            bool assignments=false)
        {
            var next=Copy();
            var source=new BasiliskProfiles();
            source.Profiles[0]=item.Draft;
            next.Append(source.Copy().Current,item.Name);
            if (rate && item.Rate!=0) next.Rate=item.Rate;
            if (idle && item.IdleMinutes.HasValue) next.LightsIdleMinutes=item.IdleMinutes.Value;
            if (assignments)
            {
                if (macro && item.MacroText!=null && item.Assignments.ContainsKey(key))
                    throw new InvalidDataException("Выберите для макроса кнопку без импортируемого назначения.");
                foreach (var pair in item.Assignments) next.Current.Assign(pair.Key,pair.Value);
            }
            if (macro && item.MacroText!=null)
                next.SetLocal(key,new BasiliskLocalBinding {Key=key,Kind="macro",Value=item.MacroText});
            if (library)
            {
                var existing=next.MacroLibrary ?? new BasiliskMacro[0];
                var additions=item.Additions(existing);
                if (existing.Length+additions.Length>MacroLimit)
                    throw new InvalidDataException("В библиотеке не хватает места. Максимум 64 макроса.");
                if (additions.Length!=0) next.MacroLibrary=existing.Concat(additions).ToArray();
            }
            if (!next.Valid()) throw new InvalidDataException("Не удалось проверить настройки.");
            var result=next.Copy();
            Profiles=result.Profiles;
            Version=result.Version;
            Selected=result.Selected;
            Rate=result.Rate;
            LightsIdleMinutes=result.LightsIdleMinutes;
            if (library) MacroLibrary=result.MacroLibrary;
        }
    }

    internal sealed class SynapsePreviewDialog : Form
    {
        private readonly MouseUi ui;
        private readonly CheckBox rate,macro,library,idle,assignments;
        private readonly TextBox details;
        private readonly MouseSelect target;
        private readonly Label hint,counts;
        private readonly MouseButton review,add,original;
        private readonly BasiliskMacro[] existing;
        private BasiliskMacro[] additions;
        private readonly BasiliskSynapseImport[] items;
        private readonly BasiliskProfiles source;
        private int index;
        internal void Apply(BasiliskProfiles profiles)
        {
            profiles.ImportSynapse(items[index],rate.Checked,macro.Checked,target.SelectedIndex+1,library.Checked,idle.Checked,
                assignments!=null && assignments.Checked);
        }

        internal SynapsePreviewDialog(BasiliskSynapseImport[] items,float scale,BasiliskProfiles profiles=null)
        {
            this.items=items;
            source=profiles;
            existing=profiles==null || profiles.MacroLibrary==null ? new BasiliskMacro[0] : profiles.MacroLibrary;
            ui=new MouseUi(scale);
            AutoScaleMode=AutoScaleMode.None;
            StartPosition=FormStartPosition.CenterParent;
            FormBorderStyle=FormBorderStyle.None;
            ShowInTaskbar=false;
            BackColor=MouseUi.Page;
            Text=AccessibleName="Импорт Synapse 4";
            ClientSize=new Size(ui.S(550),ui.S(520));
            using (var path=NocturneTheme.Rounded(ClientRectangle,ui.S(16))) Region=new Region(path);
            ui.Label(this,"Импорт из Synapse 4",20,12,290,34,19,true);
            ui.Button(this,"Сравнить с черновиком…",312,12,218,34,OpenComparison,MouseStyle.Secondary).Enabled=source!=null;
            ui.Select(this,"Профиль Synapse 4",items.Select(i=>i.Name).ToArray(),0,20,56,510,ShowItem);
            details=ui.Put(this,new TextBox { ReadOnly=true,Multiline=true,ScrollBars=ScrollBars.Vertical,
                Font=ui.Face(),BackColor=MouseUi.Inset,ForeColor=MouseUi.Ink,BorderStyle=BorderStyle.FixedSingle,
                AccessibleName="Содержимое профиля" },20,100,510,110);
            idle=Option(217);
            idle.AccessibleName="Общее правило простоя";
            if (items.Any(item=>item.Assignments.Count>0))
            {
                assignments=Option(246,200,330);
                assignments.AccessibleName="Назначения кнопок";
                assignments.CheckedChanged+=delegate { ShowChord(target.SelectedIndex+1); };
            }
            rate=Option(246,assignments==null ? 510 : 304);
            macro=Option(274);
            target=ui.Select(this,"Кнопка для макроса",BasiliskProfile.Buttons.Skip(1).Select((s,i)=>"№"+(i+2)+"   "+s).ToArray(),
                3,20,306,240,i=>ShowChord(i+1));
            hint=ui.Label(this,"",272,306,258,36,14,true,MouseUi.Green);
            macro.CheckedChanged+=delegate {
                target.Enabled=hint.Visible=macro.Checked;
                ShowChord(target.SelectedIndex+1);
            };
            library=Option(353,325);
            library.AccessibleName="Импорт в библиотеку";
            review=ui.Button(this,"Список и команды…",352,350,178,34,Review,MouseStyle.Secondary);
            counts=ui.Label(this,"",20,385,510,24,13,false,MouseUi.Muted);
            ui.Note(this,"Проверьте команды. Назначенный макрос можно вызвать с клавиатуры. Запись кнопки в мышь выполняется отдельно.",20,412,510);
            original=ui.Button(this,"Сохранить оригинал…",20,462,212,38,SaveOriginal,MouseStyle.Secondary);
            NocturneHelp.Bind(original,()=>new HelpTopic("Копия для Synapse 4",
                "Сохраняет выбранный исходный профиль и связанные макросы в отдельный файл.",
                "Флажки переноса в " + AppBrand.Name + " на эту копию не влияют."));
            ui.Button(this,"Отмена",246,462,116,38,Close,MouseStyle.Secondary);
            add=ui.Button(this,"Добавить профиль",372,462,158,38,()=>DialogResult=DialogResult.OK,MouseStyle.Primary);
            ShowItem(0);
        }

        internal BasiliskSynapseComparison Compare()
        {
            var next=source.Copy();
            Apply(next);
            return new BasiliskSynapseComparison(source,next,items[index],rate.Checked,idle.Checked,
                macro.Checked ? target.SelectedIndex+1 : 0,library.Checked,assignments!=null && assignments.Checked);
        }

        private void OpenComparison()
        {
            try
            {
                var area=Screen.FromControl(this).WorkingArea;
                float scale=Math.Min(ui.Scale,Math.Min((area.Width-16)/816f,(area.Height-16)/552f));
                using (var dialog=new BasiliskSynapseComparisonDialog(Compare(),scale)) dialog.ShowDialog(this);
            }
            catch (InvalidDataException ex)
            {
                MessageBox.Show(this,ex.Message,"Сравнение профилей",MessageBoxButtons.OK,MessageBoxIcon.Warning);
            }
        }

        private void ShowChord(int key)
        {
            if (hint==null || add==null) return;
            bool conflict=macro.Checked && assignments!=null && assignments.Checked && items[index].Assignments.ContainsKey(key);
            hint.Text=conflict ? "Выберите свободную кнопку" : BasiliskLocalBinding.Chord(key);
            hint.ForeColor=conflict ? MouseUi.C(0xffcf80) : MouseUi.Green;
            add.Enabled=!conflict;
        }

        private void Review()
        {
            using (var dialog=new SynapseMacroPreview(additions,ui.Scale,items[index].SourceMacro)) dialog.ShowDialog(this);
        }

        private CheckBox Option(int y,int width=510,int x=20)
        {
            return ui.Put(this,new CheckBox {Font=ui.Face(),ForeColor=MouseUi.Ink,BackColor=MouseUi.Page},x,y,width,28);
        }

        private void SaveOriginal()
        {
            var item=items[index];
            var copy=item.Original;
            if (copy==null || !copy.Available)
            {
                MessageBox.Show(this,copy==null ? "В файле нет всех данных для отдельной копии Synapse." : copy.Reason,
                    Text,MessageBoxButtons.OK,MessageBoxIcon.Information);
                return;
            }
            if (MessageBox.Show(this,"Сохранить исходный профиль «"+item.Name+"» и связанные макросы ("+copy.MacroCount+")?"+
                "\r\n\r\nКопия содержит исходные данные Synapse, включая возможные пути к программам и команды. "+
                "Выбранные здесь флажки и изменения черновика в неё не попадут.",
                "Копия для Synapse 4",MessageBoxButtons.YesNo,MessageBoxIcon.Question,
                MessageBoxDefaultButton.Button2)!=DialogResult.Yes) return;
            using (var file=new SaveFileDialog { Filter="Профиль Synapse 4 (*.synapse4)|*.synapse4",
                DefaultExt="synapse4",AddExtension=true,FileName="basilisk-original.synapse4",
                RestoreDirectory=true,OverwritePrompt=false })
            {
                while (file.ShowDialog(this)==DialogResult.OK)
                {
                    if (File.Exists(file.FileName))
                    {
                        MessageBox.Show(this,"Такой файл уже есть. Выберите новое имя.",Text);
                        continue;
                    }
                    try { copy.Save(file.FileName); }
                    catch (Exception ex) { MessageBox.Show(this,ex.Message,Text,MessageBoxButtons.OK,MessageBoxIcon.Warning); }
                    break;
                }
            }
        }

        private void ShowItem(int i)
        {
            index=i;
            var item=items[i];
            details.Text=item.Preview;
            original.Visible=item.Original!=null;
            idle.Checked=false;
            idle.Enabled=item.IdleMinutes.HasValue;
            idle.Text=!idle.Enabled ? "Нет данных о простое" : item.IdleMinutes==0 ?
                "Отключить гашение при простое для всех профилей" :
                "Гасить мышь при простое "+item.IdleMinutes+" мин во всех профилях";
            rate.Checked=macro.Checked=library.Checked=false;
            rate.Enabled=item.Rate!=0;
            rate.Text=rate.Enabled ? "Частота для всех профилей · "+item.Rate+" Гц" : "Частота опроса недоступна";
            if (assignments!=null)
            {
                assignments.Checked=false;
                assignments.Enabled=item.Assignments.Count>0;
                assignments.Text="Назначения кнопок · "+item.Assignments.Count;
            }
            macro.Enabled=item.MacroText!=null;
            macro.Text=macro.Enabled ? "Назначить показанный макрос на кнопку · один раз" : "Нет совместимого назначения на кнопку";
            additions=item.Additions(existing);
            bool full=existing.Length+additions.Length>BasiliskProfiles.MacroLimit;
            review.Enabled=additions.Length!=0 && additions.Length<=BasiliskProfiles.MacroLimit;
            library.Enabled=review.Enabled && !full;
            library.Text=full ? "Не хватает места в библиотеке" : "В библиотеку без назначения · "+additions.Length;
            counts.ForeColor=full ? MouseUi.C(0xffcf80) : MouseUi.Muted;
            counts.Text="В библиотеке "+existing.Length+"/64   ·   Новых "+additions.Length+"   ·   Повторов "+
                (item.Library.Length-additions.Length)+"   ·   Пропущено "+item.SkippedMacros;
            target.SelectedIndex=3;
            target.Enabled=hint.Visible=false;
            ShowChord(4);
        }

        protected override bool ProcessCmdKey(ref Message msg,Keys keys)
        {
            if (keys!=Keys.Escape) return base.ProcessCmdKey(ref msg,keys);
            Close(); return true;
        }

        protected override void Dispose(bool disposing)
        {
            base.Dispose(disposing);
            if (disposing) ui.Dispose();
        }
    }

    internal sealed class SynapseMacroPreview : Form
    {
        private readonly MouseUi ui;

        internal SynapseMacroPreview(BasiliskMacro[] additions,float scale,
            Func<BasiliskMacro,Func<BasiliskMacroXml>> source)
        {
            ui=new MouseUi(scale);
            AutoScaleMode=AutoScaleMode.None;
            StartPosition=FormStartPosition.CenterParent;
            FormBorderStyle=FormBorderStyle.None;
            ShowInTaskbar=false;
            BackColor=MouseUi.Page;
            Text=AccessibleName="Макросы из Synapse 4";
            ClientSize=new Size(ui.S(550),ui.S(430));
            using (var path=NocturneTheme.Rounded(ClientRectangle,ui.S(16))) Region=new Region(path);
            ui.Label(this,"Новые макросы · "+additions.Length,20,12,510,34,19,true);
            ui.Note(this,"Клавиатура. HOLD задаёт удержание в мс. Время модификаторов упрощается. Кнопки при импорте в библиотеку не меняются.",20,49,510);
            var commands=ui.Put(this,new TextBox { ReadOnly=true,Multiline=true,ScrollBars=ScrollBars.Vertical,
                Font=ui.Face(),BackColor=MouseUi.Inset,ForeColor=MouseUi.Ink,BorderStyle=BorderStyle.FixedSingle,
                AccessibleName="Команды макроса" },20,149,510,162);
            var status=ui.Put(this,new Label { AccessibleName="Экспорт XML",Font=ui.Face(13),
                TextAlign=ContentAlignment.MiddleLeft,UseMnemonic=false },20,316,510,50);
            Func<BasiliskMacroXml> create=null;
            var export=ui.Button(this,"XML с исходными паузами…",20,372,258,38,
                ()=>BasiliskMacroXml.Export(create,name=>BasiliskMacroXml.ChooseFile(this,name),status),MouseStyle.Secondary);
            Action<int> select=i=>{
                commands.Text=additions[i].Commands;
                create=source(additions[i]);
                export.Enabled=create!=null;
                status.ForeColor=MouseUi.Muted;
                status.Text=create!=null ? "XML сохранит нажатия и паузы из исходного файла без добавления в библиотеку." :
                    "Для этих команд нельзя однозначно определить исходный макрос.";
            };
            ui.Select(this,"Новые макросы",additions.Select(m=>m.Name).ToArray(),0,20,102,510,select);
            select(0);
            ui.Button(this,"Назад",394,372,136,38,Close,MouseStyle.Secondary);
        }

        protected override bool ProcessCmdKey(ref Message msg,Keys keys)
        {
            if (keys!=Keys.Escape) return base.ProcessCmdKey(ref msg,keys);
            Close(); return true;
        }

        protected override void Dispose(bool disposing)
        {
            base.Dispose(disposing);
            if (disposing) ui.Dispose();
        }
    }
}
