using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Runtime.Serialization.Json;
using System.Text;
using System.Xml;

namespace BarracudaOverlay
{
    // One keyboard-only pass. No playback, installation or action registration.
    internal static class BasiliskMacroImport
    {
        internal static string ConvertOnce(byte[] json,string expectedGuid,Action<int,int> keyboard=null,Action<int> delay=null)
        {
            Guid expected;
            if (json==null || json.Length==0 || json.Length>262144 ||
                !Guid.TryParseExact(expectedGuid,"D",out expected) || expected==Guid.Empty)
                throw new InvalidDataException("Проверьте размер и идентификатор макроса.");
            try
            {
                var document=new XmlDocument { XmlResolver=null };
                var quotas=new XmlDictionaryReaderQuotas { MaxDepth=10, MaxStringContentLength=4096 };
                using (var reader=JsonReaderWriterFactory.CreateJsonReader(json,0,json.Length,
                    new UTF8Encoding(false,true),quotas,null)) document.Load(reader);
                var root=document.DocumentElement;
                Guid found;
                if (!Guid.TryParseExact(Field(root,"guid","string").InnerText,"D",out found) || found!=expected)
                    throw new InvalidDataException("Идентификаторы макроса не совпадают.");
                if (root["macroPlaybackOption"]!=null &&
                    Field(root,"macroPlaybackOption","string").InnerText.Length!=0)
                    throw new InvalidDataException("Поддерживается только однократное воспроизведение.");
                var events=Field(root,"macroEvents","array");
                if (events.ChildNodes.Count>2048) throw Invalid();
                var state=new Sequence();
                foreach(XmlElement item in events.ChildNodes) state.Read(item);
                string script=state.Finish();
                BasiliskLocalActions.Validate("macro",script);
                // Replay the validated data to the XML writer only. The editor script
                // simplifies modifier timing and combines adjacent delays.
                if (keyboard!=null && delay!=null)
                    foreach(XmlElement item in events.ChildNodes)
                    {
                        if (item["Type"].GetAttribute("type")=="string") continue;
                        if (Integer(item,"Type")==0) delay(Milliseconds(Field(item,"Number","string").InnerText));
                        else
                        {
                            var key=Field(item,"KeyEvent","object");
                            keyboard(Integer(key,"Makecode"),Integer(key,"State"));
                        }
                    }
                return script;
            }
            catch (XmlException ex) { throw new InvalidDataException("Повреждён JSON макроса.",ex); }
            catch (InvalidCastException ex) { throw new InvalidDataException("Неверная структура макроса.",ex); }
            catch (ArgumentException ex) { throw new InvalidDataException("Макрос нельзя перенести. "+ex.Message,ex); }
        }

        private static InvalidDataException Invalid()
        {
            return new InvalidDataException("Нераспознанное или непарное событие. Можно перенести только клавиатурные макросы.");
        }

        private static XmlElement Field(XmlElement parent,string name,string type)
        {
            if (parent==null || parent.GetAttribute("type")!="object") throw Invalid();
            XmlElement result=null;
            foreach(XmlElement child in parent.ChildNodes)
                if (child.Name==name)
                {
                    if (result!=null || child.GetAttribute("type")!=type) throw Invalid();
                    result=child;
                }
            if (result==null) throw Invalid();
            return result;
        }

        private static int Integer(XmlElement node,string name)
        {
            int value;
            if (!Int32.TryParse(Field(node,name,"number").InnerText,NumberStyles.None,
                CultureInfo.InvariantCulture,out value)) throw Invalid();
            return value;
        }

        private static int Milliseconds(string number)
        {
            decimal seconds;
            if (String.IsNullOrEmpty(number) || number.Length>24 || number[0]=='.' || number[number.Length-1]=='.' ||
                !Decimal.TryParse(number,NumberStyles.AllowDecimalPoint,CultureInfo.InvariantCulture,out seconds) ||
                seconds>10 || seconds*1000!=Decimal.Truncate(seconds*1000))
                throw new InvalidDataException("Пауза должна быть от 0 до 10 секунд с точностью до миллисекунды.");
            return (int)(seconds*1000);
        }

        private static void FieldsOnly(XmlElement node,params string[] allowed)
        {
            var seen=new HashSet<string>();
            foreach(XmlElement child in node.ChildNodes)
                if (!seen.Add(child.Name) || Array.IndexOf(allowed,child.Name)<0) throw Invalid();
        }

        // Makecode in this format is a Windows VK. Do not interpret ScanCode as a VK.
        private static string KeyName(int vk)
        {
            if ((vk>=65 && vk<=90) || (vk>=48 && vk<=57)) return ((char)vk).ToString();
            if (vk>=112 && vk<=123) return "F"+(vk-111);
            switch (vk)
            {
                case 8: return "Backspace";
                case 9: return "Tab";
                case 13: return "Enter";
                case 32: return "Space";
                case 33: return "PageUp";
                case 34: return "PageDown";
                case 35: return "End";
                case 36: return "Home";
                case 37: return "Left";
                case 38: return "Up";
                case 39: return "Right";
                case 40: return "Down";
                case 45: return "Insert";
                case 46: return "Delete";
                default: throw Invalid();
            }
        }

        private static string Modifier(int vk)
        {
            switch(vk)
            {
                case 16: case 160: return "Shift";
                case 17: case 162: return "Ctrl";
                case 18: case 164: return "Alt";
                case 91: return "Win";
                default: return null;
            }
        }

        private sealed class Sequence
        {
            private readonly List<string> lines=new List<string>();
            private readonly List<string> held=new List<string>();
            private readonly HashSet<int> down=new HashSet<int>();
            private readonly HashSet<int> unused=new HashSet<int>();
            private int count,main=-1,pause,total;
            private bool earlyModifierRelease;

            internal void Read(XmlElement item)
            {
                // Synapse puts a non-executable editor marker at the beginning.
                if (count++==0 && item["Type"]!=null && item["Type"].GetAttribute("type")=="string")
                {
                    FieldsOnly(item,"Type","recordProfile","selected");
                    if (Field(item,"Type","string").InnerText!="actionBar") throw Invalid();
                    return;
                }
                int type=Integer(item,"Type");
                if (type==0)
                {
                    FieldsOnly(item,"Type","Number","selected");
                    int delay=Milliseconds(Field(item,"Number","string").InnerText);
                    total+=delay;
                    if (total>10000) throw new InvalidDataException("Сумма пауз превышает 10 секунд.");
                    pause+=delay;
                    return;
                }
                FieldsOnly(item,"Type","Id","KeyEvent","flag","selected","isPairing","ScanCode");
                if (type!=1 || Integer(item,"flag")!=0) throw Invalid();
                var key=Field(item,"KeyEvent","object");
                FieldsOnly(key,"Makecode","State");
                int vk=Integer(key,"Makecode"), state=Integer(key,"State");
                string modifier=Modifier(vk);
                if (state==1)
                {
                    if (!down.Remove(vk) || unused.Contains(vk)) throw Invalid();
                    if (modifier!=null)
                    {
                        held.Remove(modifier);
                        if (main!=-1) earlyModifierRelease=true;
                    }
                    else
                    {
                        // Pause accumulated since the matching main key-down.
                        // Never extend a modifier past an earlier physical release.
                        if (pause>0 && !earlyModifierRelease)
                        {
                            if (pause>2000) throw new InvalidDataException("Удержание дольше 2000 мс.");
                            int last=lines.Count-1;
                            lines[last]="HOLD "+pause.ToString(CultureInfo.InvariantCulture)+" "+lines[last];
                            pause=0;
                        }
                        main=-1;
                    }
                    return;
                }
                if (state!=0 || !down.Add(vk) || main!=-1) throw Invalid();
                if (modifier!=null)
                {
                    if (held.Contains(modifier)) throw Invalid();
                    held.Add(modifier);
                    unused.Add(vk);
                    return;
                }

                // Modifier lead time remains part of the preceding delay.
                main=vk;
                earlyModifierRelease=false;
                unused.Clear();
                FlushPause();
                string name=KeyName(vk);
                lines.Add(held.Count==0 ? name : String.Join("+",held)+"+"+name);
            }

            private void FlushPause()
            {
                while(pause>0)
                {
                    int part=Math.Min(2000,pause);
                    lines.Add("DELAY "+part.ToString(CultureInfo.InvariantCulture));
                    pause-=part;
                }
            }

            internal string Finish()
            {
                if (down.Count!=0 || lines.Count==0) throw Invalid();
                FlushPause();
                return String.Join(Environment.NewLine,lines);
            }
        }
    }
}
