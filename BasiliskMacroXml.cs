using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Windows.Forms;
using System.Xml;

namespace BarracudaOverlay
{
    // Standalone Synapse 4 macro XML. No device profile, paths or playback bindings.
    internal sealed class BasiliskMacroXml
    {
        private readonly byte[] content;
        internal readonly string SuggestedName;

        internal BasiliskMacroXml(IList<BasiliskMacro> library,int index)
            : this(BasiliskProfiles.MacroPlan(library,index),library[index].Name) { }

        private BasiliskMacroXml(List<BasiliskLocalActions.Step> steps,string name)
            : this(name,xml=>{foreach (var step in steps) WriteStep(xml,step);}) { }

        internal static BasiliskMacroXml FromSource(string name,byte[] json,string guid)
        {
            return new BasiliskMacroXml(name,xml=>BasiliskMacroImport.ConvertOnce(json,guid,
                (key,state)=>KeyEvent(xml,key,state),ms=>Pause(xml,ms)));
        }

        private BasiliskMacroXml(string name,Action<XmlWriter> events)
        {
            string fileName=name;
            foreach(char c in Path.GetInvalidFileNameChars()) fileName=fileName.Replace(c,'_');
            SuggestedName="Basilisk - "+fileName+".xml";
            using (var buffer=new MemoryStream())
            {
                var settings=new XmlWriterSettings { Encoding=new UTF8Encoding(false,true),Indent=true,
                    OmitXmlDeclaration=true,NewLineHandling=NewLineHandling.Entitize };
                using (var xml=XmlWriter.Create(buffer,settings))
                {
                    xml.WriteStartElement("Macro");
                    xml.WriteElementString("Name",name);
                    xml.WriteStartElement("MacroEvents");
                    Start(xml,"actionBar");
                    xml.WriteElementString("recordProfile","");
                    xml.WriteEndElement();
                    events(xml);
                    xml.WriteEndElement();
                    xml.WriteElementString("DelaySetting","0");
                    xml.WriteElementString("Guid",Guid.NewGuid().ToString("D"));
                    xml.WriteElementString("Version","4");
                    xml.WriteElementString("MouseMoveType","none");
                    xml.WriteEndElement();
                }
                content=buffer.ToArray();
            }
        }

        internal static void Export(Func<BasiliskMacroXml> create,Func<string,string> choose,Label status)
        {
            status.ForeColor=MouseUi.C(0xffcf80);
            status.Text="";
            try
            {
                var file=create();
                string path=choose(file.SuggestedName);
                if (path==null) return;
                file.Save(path);
                status.Text="XML сохранён. В Synapse 4 откройте «Макрос» и выберите импорт файла.";
                status.ForeColor=MouseUi.Green;
            }
            catch (InvalidDataException ex) { status.Text=ex.Message; }
            catch (IOException ex) { status.Text=ex.Message; }
            catch (UnauthorizedAccessException) { status.Text="Нет доступа к папке. Выберите другую папку."; }
            catch (ArgumentException) { status.Text="Проверьте имя файла и символы в названии и тексте макроса."; }
        }

        internal static string ChooseFile(Form owner,string suggestedName)
        {
            using (var dialog=new SaveFileDialog { Title="Сохранить макрос для Synapse 4 в новый файл",
                Filter="Макрос Synapse 4 (*.xml)|*.xml",DefaultExt="xml",FileName=suggestedName,
                AddExtension=true,OverwritePrompt=false,RestoreDirectory=true })
                return dialog.ShowDialog(owner)==DialogResult.OK ? dialog.FileName : null;
        }

        internal void Save(string path)
        {
            if (!String.Equals(Path.GetExtension(path),".xml",StringComparison.OrdinalIgnoreCase))
                throw new IOException("Выберите новый файл с расширением .xml.");
            BasiliskSynapseExport.SaveNew(path,file=>file.Write(content,0,content.Length));
        }

        private static void Start(XmlWriter xml,string type)
        {
            xml.WriteStartElement("MacroEvent");
            xml.WriteElementString("Type",type);
        }

        private static void Pause(XmlWriter xml,int milliseconds)
        {
            Start(xml,"0");
            xml.WriteElementString("Number",(milliseconds/1000m).ToString("0.000",CultureInfo.InvariantCulture));
            xml.WriteEndElement();
        }

        private static void WriteStep(XmlWriter xml,BasiliskLocalActions.Step step)
        {
            if (step.Delay>0) { Pause(xml,step.Delay); return; }
            if (step.Text!=null)
            {
                // TEXT is literal UTF-16, including paired surrogates and trailing spaces.
                var text=new StringBuilder();
                foreach(var scalar in step.Text)
                    foreach(var input in scalar.Events)
                        if (!input.IsRelease) text.Append((char)input.Key.Scan);
                Start(xml,"4");
                xml.WriteElementString("Text",text.ToString());
                xml.WriteEndElement();
                return;
            }
            for (int i=0;i<step.Events.Length;i++)
            {
                if (step.Hold>0 && i==step.Events.Length/2) Pause(xml,step.Hold);
                var input=step.Events[i];
                if (input.IsMouse) Mouse(xml,input);
                else Keyboard(xml,input);
            }
        }

        private static void Keyboard(XmlWriter xml,BasiliskLocalActions.Input input)
        {
            int key=input.Key.Virtual;
            switch ((Keys)key)
            {
                case Keys.LControlKey: key=17; break;
                case Keys.LShiftKey: key=16; break;
                case Keys.LMenu: key=18; break;
            }
            int state=(input.Key.Flags&1)!=0 ? 2 : 0;
            KeyEvent(xml,key,state+(input.IsRelease ? 1 : 0));
        }

        private static void KeyEvent(XmlWriter xml,int key,int state)
        {
            Start(xml,"1");
            xml.WriteStartElement("KeyEvent");
            xml.WriteElementString("Makecode",XmlConvert.ToString(key));
            xml.WriteElementString("State",XmlConvert.ToString(state));
            xml.WriteEndElement();
            xml.WriteEndElement();
        }

        private static void Mouse(XmlWriter xml,BasiliskLocalActions.Input input)
        {
            var mouse=input.Mouse;
            int button;
            switch (mouse.Flags)
            {
                case 0x02: case 0x04: button=0; break;
                case 0x08: case 0x10: button=1; break;
                case 0x20: case 0x40: button=2; break;
                case 0x80: case 0x100: button=mouse.Data==1 ? 3 : 4; break;
                // Version 4 recorder codes (horizontal left/right, vertical up/down).
                case 0x1000: button=mouse.Data==120 ? 7 : 6; break;
                case 0x0800: button=mouse.Data==120 ? 8 : 9; break;
                default: throw new IOException("Неизвестная команда мыши. Экспорт отменён.");
            }
            Start(xml,"2");
            xml.WriteStartElement("MouseEvent");
            xml.WriteElementString("MouseButton",XmlConvert.ToString(button));
            if (button<5) xml.WriteElementString("State",input.IsRelease ? "1" : "0");
            xml.WriteEndElement();
            xml.WriteEndElement();
        }
    }
}
