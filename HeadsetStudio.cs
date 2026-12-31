using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Xml;

namespace BarracudaOverlay
{
    // Local transfer only. Neither parsing nor previewing a file acquires the lighting controller.
    internal static class HeadsetStudio
    {
        private const int FileLimit = 64 * 1024;
        private const string Model = "Barracuda-X-Chroma-1532-0574";

        private static LightingEffect? Quick(int? id)
        {
            switch (id)
            {
                case 1: return LightingEffect.Static;
                case 2: return LightingEffect.Breathing;
                case 3: return LightingEffect.Spectrum;
                case 7: return LightingEffect.Starlight;
                case 8: return LightingEffect.Fire;
                case 11: return LightingEffect.Ambient;
                case 12: return LightingEffect.Audio;
                case 13: return LightingEffect.Wheel;
                default: return null;
            }
        }

        internal static LightingSettings FromSnapshot(HeadsetSnapshot data, LightingSettings current)
        {
            if (data == null) throw new ArgumentNullException("data");
            var result = current == null ? new LightingSettings() : current.Copy();
            // The profile slider and the device's effective brightness have different meanings.
            int? slider = data.SavedBrightness ?? data.Brightness;
            if (slider > 0 && slider <= 100) result.Brightness = slider.Value;
            if (data.LightEnabled.HasValue) result.Enabled = data.LightEnabled.Value;
            else if (data.Brightness.HasValue) result.Enabled = data.Brightness > 0;
            if (data.ScreenOff.HasValue) result.ScreenOff = data.ScreenOff.Value;
            if (data.IdleMinutes >= 1 && data.IdleMinutes <= 60)
            {
                result.SavedIdleMinutes = data.IdleMinutes.Value;
                if (data.IdleEnabled == true) result.IdleMinutes = data.IdleMinutes.Value;
            }
            if (data.IdleEnabled == false) result.IdleMinutes = 0;
            var effect = Quick(data.EffectId);
            if (effect.HasValue)
            {
                result.Profile = -1;
                result.Quick.Effect = effect.Value;
                result.Quick.Zones = 63;
                result.Quick.Hidden = false;
                if (effect == LightingEffect.Wheel && (data.Direction == 1 || data.Direction == 2))
                    result.Quick.Reverse = data.Direction == 2;
            }
            return result;
        }

        internal static string Describe(HeadsetSnapshot data)
        {
            var labels = new List<string>();
            if (data == null) return "—";
            if (data.LightEnabled.HasValue) labels.Add(data.LightEnabled.Value ? "Кольца включены" : "Кольца выключены");
            if (data.SavedBrightness.HasValue) labels.Add("ползунок " + data.SavedBrightness + "%");
            else if (data.Brightness.HasValue) labels.Add("яркость " + data.Brightness + "%");
            var effect = Quick(data.EffectId);
            if (effect.HasValue)
            {
                labels.Add(LightingPatterns.Names[(int)effect.Value]);
                if (effect == LightingEffect.Wheel)
                    labels.Add(data.Direction == 1 ? "по часовой" : data.Direction == 2 ? "против часовой" : "направление без изменений");
                else if (effect != LightingEffect.Spectrum && effect != LightingEffect.Fire)
                    labels.Add("параметры эффекта с ПК");
            }
            else if (data.EffectId.HasValue) labels.Add("эффект " + data.EffectId + " пропущен");
            if (data.ScreenOff.HasValue) labels.Add(data.ScreenOff.Value ? "гасить с экраном" : "не гасить с экраном");
            if (data.IdleEnabled == false) labels.Add("таймер выключен");
            if (data.IdleEnabled == true)
                labels.Add(data.IdleMinutes >= 1 && data.IdleMinutes <= 60 ? "простой " + data.IdleMinutes + " мин" : "таймер пропущен");
            return labels.Count == 0 ? "—" : String.Join(" · ", labels);
        }

        internal static LightingProfile Selected(LightingSettings settings)
        {
            if (settings.Profile >= 0) return settings.Profiles[settings.Profile].Copy();
            return new LightingProfile { Name = LightingPatterns.Names[(int)settings.Quick.Effect],
                Layers = new[] { settings.Quick.Copy() } };
        }

        private static void Validate(LightingProfile profile)
        {
            if (profile == null || String.IsNullOrWhiteSpace(profile.Name) || profile.Name.Length > 24 ||
                profile.Name != profile.Name.Trim() || profile.Name.Any(Char.IsControl))
                throw new InvalidDataException("Укажите название от 1 до 24 символов без пробелов по краям.");
            if (profile.Layers == null || profile.Layers.Length < 1 || profile.Layers.Length > LightingProfile.MaxLayers)
                throw new InvalidDataException("Профиль должен содержать от 1 до 24 слоёв.");
            foreach (var layer in profile.Layers)
            {
                if (layer == null || !Enum.IsDefined(typeof(LightingEffect), layer.Effect) ||
                    layer.Zones < 0 || layer.Zones > 63 || layer.Color < 0 || layer.Color > 0xffffff ||
                    layer.Second < 0 || layer.Second > 0xffffff || layer.Colors < 0 || layer.Colors > 2 ||
                    layer.Duration < 1 || layer.Duration > 3 || layer.Boost < 0 || layer.Boost > 100 ||
                    layer.Region < 0 || layer.Region > 8)
                    throw new InvalidDataException("Проверьте эффект, шесть зон и параметры каждого слоя.");
            }
        }

        internal static void Export(string path, LightingProfile profile)
        {
            Validate(profile);
            string temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write))
                using (var output = XmlWriter.Create(stream, new XmlWriterSettings { Encoding = new UTF8Encoding(false), Indent = true }))
                {
                    output.WriteStartElement("HeadsetLighting");
                    output.WriteAttributeString("version", "1");
                    output.WriteAttributeString("model", Model);
                    output.WriteAttributeString("name", profile.Name);
                    foreach (var layer in profile.Layers)
                    {
                        output.WriteStartElement("Layer");
                        output.WriteAttributeString("effect", layer.Effect.ToString());
                        output.WriteAttributeString("zones", XmlConvert.ToString(layer.Zones));
                        output.WriteAttributeString("color", XmlConvert.ToString(layer.Color));
                        output.WriteAttributeString("second", XmlConvert.ToString(layer.Second));
                        output.WriteAttributeString("colors", XmlConvert.ToString(layer.Colors));
                        output.WriteAttributeString("reverse", XmlConvert.ToString(layer.Reverse));
                        output.WriteAttributeString("duration", XmlConvert.ToString(layer.Duration));
                        output.WriteAttributeString("boost", XmlConvert.ToString(layer.Boost));
                        output.WriteAttributeString("region", XmlConvert.ToString(layer.Region));
                        output.WriteAttributeString("hidden", XmlConvert.ToString(layer.Hidden));
                        output.WriteEndElement();
                    }
                    output.WriteEndElement();
                }
                if (File.Exists(path)) File.Replace(temp, path, null);
                else File.Move(temp, path);
            }
            finally { if (File.Exists(temp)) File.Delete(temp); }
        }

        private static string Required(XmlReader input, string key)
        {
            var value = input.GetAttribute(key);
            if (value == null) throw new InvalidDataException("Отсутствует параметр слоя «" + key + "».");
            return value;
        }

        // A Studio file may list a headset in the workspace while the effect itself
        // belongs only to a mouse. Always check the layer's actual region separately.
        private static void StudioCheck(bool ok)
        {
            if (!ok) throw new InvalidDataException("Нужен экспорт Studio версии 1 для Barracuda с одним слоем «Спектр» и стандартной палитрой. Другие проекты откройте в Razer Chroma.");
        }

        private static XmlElement Field(XmlElement parent, string key, string kind)
        {
            var fields = parent.SelectNodes(key);
            StudioCheck(fields.Count == 1);
            var child = (XmlElement)fields[0];
            StudioCheck(child.GetAttribute("type") == kind);
            return child;
        }

        private static XmlElement SingleItem(XmlElement parent, string key)
        {
            var items = Field(parent, key, "array");
            StudioCheck(items.ChildNodes.Count == 1);
            return Field(items, "item", "object");
        }

        private static int Number(XmlElement parent, string key)
        {
            int value;
            StudioCheck(Int32.TryParse(Field(parent, key, "number").InnerText,
                System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out value));
            return value;
        }

        private static void CheckPositions(XmlElement device, int[] expected)
        {
            var positions = Field(device, "leds", "array");
            StudioCheck(positions.ChildNodes.Count == expected.Length);
            var cells = new HashSet<int>();
            foreach (XmlElement led in positions.ChildNodes)
            {
                int row = Number(led,"row"), col = Number(led,"col");
                StudioCheck(row < 10 && col < 10 && cells.Add(row * 10 + col));
            }
            StudioCheck(cells.SetEquals(expected));
        }

        // The framework JSON reader can silently stop at the first closing brace.
        private static void CheckEnvelope(byte[] bytes)
        {
            bool quoted=false, escaped=false;
            int depth=0;
            for (int i=0;i<bytes.Length;i++)
            {
                char c = (char)bytes[i];
                if (escaped) { escaped=false;continue; }
                if (quoted && c=='\\') {escaped=true;continue;}
                if (c=='"') quoted=!quoted;
                if (quoted) continue;
                if (c=='{') depth++;
                if (c=='}' && --depth==0)
                {
                    while (++i<bytes.Length) StudioCheck(" \n\t\r".IndexOf((char)bytes[i])>=0);
                    return;
                }
            }
            StudioCheck(false);
        }

        internal static LightingProfile ImportStudio(string path, out bool mouseRegion)
        {
            mouseRegion = false;
            var document = new XmlDocument { XmlResolver = null };
            try
            {
                using (var file = File.OpenRead(path))
                {
                    if (file.Length > FileLimit) throw new InvalidDataException("Размер проекта Studio превышает 64 КиБ.");
                    var quotas = new XmlDictionaryReaderQuotas { MaxDepth = 28, MaxStringContentLength = 4096 };
                    byte[] data = new BinaryReader(file).ReadBytes((int)file.Length);
                    CheckEnvelope(data);
                    using (var reader = System.Runtime.Serialization.Json.JsonReaderWriterFactory.CreateJsonReader(data,quotas))
                        document.Load(reader);
                }
            }
            catch (XmlException ex) { throw new InvalidDataException("Повреждён файл .ChromaEffects.",ex); }
            var root = document.DocumentElement;
            StudioCheck(root != null && Number(root,"version") == 1);
            var profile = SingleItem(root,"profiles");
            var device = SingleItem(profile,"devices");
            var config = Field(device,"config","object");
            StudioCheck(Number(device,"vendorId")==5426 && Number(device,"productId")==1396 &&
                Number(device,"deviceProductId")==1396 && Field(device,"category","string").InnerText=="audio" &&
                Number(config,"VID")==5426 && Number(config,"PID")==1395 &&
                Number(config,"MatrixMaxRow")==4 && Number(config,"MatrixMaxCol")==4);
            var headset = new[] {2,13,23,32,31,30};
            CheckPositions(device,headset);
            var layer = SingleItem(profile,"layers");
            StudioCheck(Field(layer,"name","string").InnerText=="spectrum" && Number(layer,"value")==4 &&
                Field(layer,"type","string").InnerText=="layer" && !Field(layer,"params","object").HasChildNodes);
            bool visible = Field(layer,"visible","boolean").InnerText == "true";
            var region = SingleItem(layer,"regions");
            var settings = Field(region,"params","object");
            StudioCheck(settings.ChildNodes.Count==3 && Number(settings,"duration")>0 &&
                Field(settings,"colorStopsCustom","boolean").InnerText=="false");
            var stops = Field(settings,"colorStops","array");
            int[] at = {0,18,28,35,42,49,52,64,77,100};
            int[] colors = {16718079,16715792,16744448,15728384,14679808,65280,65535,1595647,1595647,16718079};
            StudioCheck(stops.ChildNodes.Count==at.Length);
            for (int i=0; i<at.Length; i++)
            {
                var stop = (XmlElement)stops.ChildNodes[i];
                StudioCheck(Number(stop,"Stop")==at[i] && Number(stop,"Color")==colors[i]);
            }
            var target = SingleItem(region,"devices");
            int pid = Number(target,"productId");
            StudioCheck(pid==1396 || pid==170);
            mouseRegion = pid==170;
            CheckPositions(target, mouseRegion ? new[] {2,52,4,14,24,44,54,62,50,40,30,20,0} : headset);
            return new LightingProfile { Name = mouseRegion ? "Спектр · по Basilisk" : "Спектр · Barracuda",
                Layers = new[] { new LightingLayer { Effect=LightingEffect.Spectrum, Zones=63, Hidden=!visible } } };
        }

        internal static LightingProfile Import(string path)
        {
            try
            {
                using (var file = File.OpenRead(path))
                {
                    if (file.Length > FileLimit) throw new InvalidDataException("Размер профиля превышает 64 КиБ.");
                    using (var input = XmlReader.Create(file, new XmlReaderSettings { XmlResolver = null,
                        DtdProcessing = DtdProcessing.Prohibit, MaxCharactersInDocument = FileLimit }))
                    {
                        if (input.MoveToContent() != XmlNodeType.Element || input.Name != "HeadsetLighting" ||
                            input.AttributeCount != 3 || input.GetAttribute("version") != "1" || input.GetAttribute("model") != Model)
                            throw new InvalidDataException("Выберите профиль Barracuda X Chroma версии 1 (.blight).");
                        var profile = new LightingProfile { Name = Required(input,"name") };
                        var layers = new List<LightingLayer>();
                        input.ReadStartElement();
                        while (input.MoveToContent() == XmlNodeType.Element)
                        {
                            if (layers.Count == LightingProfile.MaxLayers)
                                throw new InvalidDataException("В файле больше 24 слоёв. Импорт отменён.");
                            var name = Required(input,"effect");
                            if (input.Name != "Layer" || input.AttributeCount != 10 || !Enum.IsDefined(typeof(LightingEffect), name))
                                throw new InvalidDataException("Неизвестный эффект или формат слоя.");
                            layers.Add(new LightingLayer {
                                Effect = (LightingEffect)Enum.Parse(typeof(LightingEffect),name),
                                Zones = XmlConvert.ToInt32(Required(input,"zones")),
                                Color = XmlConvert.ToInt32(Required(input,"color")),
                                Second = XmlConvert.ToInt32(Required(input,"second")),
                                Colors = XmlConvert.ToInt32(Required(input,"colors")),
                                Reverse = XmlConvert.ToBoolean(Required(input,"reverse")),
                                Duration = XmlConvert.ToInt32(Required(input,"duration")),
                                Boost = XmlConvert.ToInt32(Required(input,"boost")),
                                Region = XmlConvert.ToInt32(Required(input,"region")),
                                Hidden = XmlConvert.ToBoolean(Required(input,"hidden"))
                            });
                            bool empty = input.IsEmptyElement;
                            input.ReadStartElement();
                            if (!empty) input.ReadEndElement();
                        }
                        input.ReadEndElement();
                        if (input.MoveToContent() != XmlNodeType.None) throw new InvalidDataException("Лишние данные в профиле.");
                        profile.Layers = layers.ToArray();
                        Validate(profile);
                        return profile;
                    }
                }
            }
            catch (XmlException ex) { throw new InvalidDataException("Повреждён файл .blight.",ex); }
            catch (FormatException ex) { throw new InvalidDataException("Некорректный параметр в файле .blight.",ex); }
            catch (OverflowException ex) { throw new InvalidDataException("Число вне допустимого диапазона.",ex); }
        }
    }
}
