using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text;
using System.Globalization;

namespace BarracudaOverlay
{
    internal interface IBasiliskFrames : IDisposable
    {
        void Put(int[] colors);
        void Heartbeat();
    }

    // REST is restricted to the local Razer service. Do not follow redirects or use a web proxy.
    internal sealed class BasiliskChromaSdk : IBasiliskFrames
    {
        private const string Root="http://localhost:54235/razer/chromasdk";
        private const string App="{\"title\":\"" + AppBrand.Name + " Basilisk\",\"description\":\"Basilisk V3 Pro lighting\","+
            "\"author\":{\"name\":\"" + AppBrand.Name + "\",\"contact\":\"local\"},\"device_supported\":[\"mouse\"],\"category\":\"application\"}";
        private const string HeadsetApp="{\"title\":\"" + AppBrand.Name + " Barracuda\",\"description\":\"Barracuda X Chroma lighting\","+
            "\"author\":{\"name\":\"" + AppBrand.Name + "\",\"contact\":\"local\"},\"device_supported\":[\"headset\"],\"category\":\"application\"}";
        private readonly bool headset;
        private string session;
        private readonly Func<string,string,string,string> exchange;
#pragma warning disable 0649
        [DataContract] private sealed class Reply
        {
            [DataMember] public string uri;
            [DataMember] public int? result,tick;
        }
        [DataContract] private sealed class DeviceFile
        {
            [DataMember] public Device param;
        }
        [DataContract] private sealed class Device
        {
            [DataMember] public string category;
            [DataMember] public int pid;
            [DataMember] public Config ledConfig;
        }
        [DataContract] private sealed class Config
        {
            [DataMember] public int VID,PID,DeviceMaxCol;
        }
#pragma warning restore 0649

        internal static void CheckMouse()
        {
            var directory=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
                "Razer Chroma SDK","Devices");
            if (!Directory.Exists(directory)) throw new IOException("Откройте Razer Chroma и включите Chroma Apps.");
            CheckMouse(directory,Battery.PresentHidPaths());
        }

        // /mouse targets the whole class. Require exactly one SDK mouse, and the same PID on USB.
        internal static void CheckMouse(string directory,string[] paths)
        {
            int count=0;
            foreach (var file in Directory.EnumerateFiles(directory,"*.json"))
            {
                Device device;
                using (var stream=File.OpenRead(file))
                {
                    if (stream.Length>1048576) throw new InvalidDataException("Проверьте конфигурацию Chroma.");
                    var data=(DeviceFile)new DataContractJsonSerializer(typeof(DeviceFile)).ReadObject(stream);
                    device=data==null ? null : data.param;
                }
                if (device==null || String.IsNullOrEmpty(device.category))
                    throw new InvalidDataException("Не удалось определить устройства Chroma.");
                if (!String.Equals(device.category,"mouse",StringComparison.OrdinalIgnoreCase)) continue;
                if (++count>1 || (device.pid!=170 && device.pid!=171) || device.ledConfig==null ||
                    device.ledConfig.VID!=0x1532 || device.ledConfig.PID!=device.pid || device.ledConfig.DeviceMaxCol!=13)
                    throw new IOException("Для эффектов оставьте в Chroma только одну мышь Basilisk V3 Pro 30K.");
                string id="vid_1532&pid_"+device.pid.ToString("x4",CultureInfo.InvariantCulture);
                if (!paths.Any(p=>p.IndexOf(id,StringComparison.OrdinalIgnoreCase)>=0))
                    throw new IOException("Проверьте подключение Basilisk к Chroma.");
            }
            if (count!=1) throw new IOException("Внешний SDK не нашёл мышь. В «Живых эффектах» выберите приёмник и сохраните настройки на ПК.");
        }

        internal BasiliskChromaSdk() : this(Request) {}
        internal BasiliskChromaSdk(Func<string,string,string,string> exchange) : this(exchange,false) {}
        internal static BasiliskChromaSdk ForHeadset() {return new BasiliskChromaSdk(Request,true);}
        internal BasiliskChromaSdk(Func<string,string,string,string> exchange,bool headset)
        {
            this.headset=headset;
            this.exchange=exchange;
            var reply=Call("POST",Root,headset ? HeadsetApp : App);
            Uri uri;
            if (!Uri.TryCreate(reply.uri,UriKind.Absolute,out uri) || uri.Scheme!="http" ||
                uri.Host!="localhost" || uri.Port<1024 || uri.UserInfo!="" ||
                uri.AbsolutePath!="/chromasdk" || uri.Query!="" || uri.Fragment!="" ||
                reply.uri!="http://localhost:"+uri.Port+"/chromasdk")
                throw new IOException("Chroma не предоставила локальный сеанс.");
            session=reply.uri;
        }

        private static string Request(string method,string url,string body)
        {
            var request=(HttpWebRequest)WebRequest.Create(url);
            request.Method=method;
            request.AllowAutoRedirect=false;
            request.Proxy=null;
            request.Timeout=request.ReadWriteTimeout=1800;
            request.ServicePoint.Expect100Continue=false;
            request.ServicePoint.UseNagleAlgorithm=false;
            if (body!=null)
            {
                request.ContentType="application/json";
                var data=Encoding.UTF8.GetBytes(body);
                request.ContentLength=data.Length;
                using (var stream=request.GetRequestStream()) stream.Write(data,0,data.Length);
            }
            else request.ContentLength=0;
            using (var response=(HttpWebResponse)request.GetResponse())
            using (var reader=new StreamReader(response.GetResponseStream()))
            {
                if (response.StatusCode!=HttpStatusCode.OK) throw new IOException("Неожиданный ответ Chroma.");
                var chars=new char[4097];
                int n=reader.ReadBlock(chars,0,chars.Length);
                if (n==chars.Length) throw new IOException("Слишком длинный ответ Chroma.");
                return new string(chars,0,n);
            }
        }

        private Reply Call(string method,string url,string body)
        {
            using (var buffer=new MemoryStream(Encoding.UTF8.GetBytes(exchange(method,url,body))))
            {
                var reply=(Reply)new DataContractJsonSerializer(typeof(Reply)).ReadObject(buffer);
                if (headset && reply!=null && reply.result.GetValueOrDefault()!=0)
                    throw new IOException("Chroma SDK · "+method+" "+new Uri(url).AbsolutePath+
                        " · код "+reply.result.Value.ToString(CultureInfo.InvariantCulture)+". Проверьте раздел Chroma Apps.");
                if (reply==null || reply.result.GetValueOrDefault()!=0)
                    throw new IOException("Chroma отклонила команду. Проверьте раздел Chroma Apps.");
                return reply;
            }
        }

        internal static string Payload(int[] colors)
        {
            if (colors==null || colors.Length!=63 || colors.Any(v=>v<0 || v>0xffffff))
                throw new ArgumentException("Ожидается 9 × 7 цветов RGB.");
            var text=new StringBuilder("{\"effect\":\"CHROMA_CUSTOM2\",\"param\":[");
            for (int i=0;i<colors.Length;i++)
            {
                if (i%7==0) text.Append(i==0 ? "[" : "],[");
                else text.Append(',');
                int rgb=colors[i];
                text.Append(((rgb&255)<<16) | (rgb&0xff00) | (rgb>>16));
            }
            return text.Append("]]}").ToString();
        }

        public void Put(int[] colors)
        {
            if (session==null) throw new ObjectDisposedException("Chroma");
            string path=headset ? "/headset" : "/mouse";
            string body=headset ? HeadsetSdk.Payload(colors) : Payload(colors);
            if (Call("PUT",session+path,body).result!=0) throw new IOException("Нет подтверждения Chroma.");
        }

        public void Heartbeat()
        {
            if (session==null) throw new ObjectDisposedException("Chroma");
            if (!Call("PUT",session+"/heartbeat",null).tick.HasValue) throw new IOException("Нет ответа Chroma.");
        }

        public void Dispose()
        {
            var url=session;
            session=null;
            if (url!=null) Call("DELETE",url,null);
        }
    }
}
