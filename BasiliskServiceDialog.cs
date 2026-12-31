using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace BarracudaOverlay
{
    internal static partial class BasiliskCharge
    {
        internal static int[] DpiReference()
        {
            lock (Channel)
            {
                CheckAccess(CancellationToken.None);
                foreach (string path in CandidatePaths(Battery.PresentHidPaths()))
                using (var handle=Battery.OpenHid(path))
                {
                    Battery.HidAttributes attributes;
                    if (handle.IsInvalid || !Battery.ReadAttributes(handle,out attributes) ||
                        !Matches(attributes,Battery.ReadCaps(handle))) continue;
                    var raw=ReadSetting(handle,CancellationToken.None,4,0x85,7,new byte[]{0});
                    if (FormatDpi(raw)!=null) return new[]{Word(raw,1),Word(raw,3)};
                }
                return null;
            }
        }

        internal static BasiliskHealth ReadHealth(CancellationToken token)
        {
            return WithReceiver((path,source,unused)=>ReadHealth(path,SlotReader(source,token)));
        }

        internal static BasiliskHealth ReadHealth(string path,QuerySetting read)
        {
            var calibration=BasiliskCalibration.Read(path,read);
            byte slot=calibration.Slot;
            string dpi=FormatDpi(read(4,0x85,7,0));
            var hz=read(0,0x85,1);
            var delay=read(7,0x83,2);
            var low=read(7,0x81,1);
            if (dpi==null || hz==null || hz.Length!=1 || !new[]{1,2,8}.Contains((int)hz[0]) ||
                !ValidControlWrite(7,3,delay) || !ValidControlWrite(7,1,low))
                throw new IOException("Не удалось подтвердить DPI, частоту или питание. Повторите чтение.");
            Func<byte,bool> flag=command=>{
                var stored=read(2,command,2,slot);
                var live=read(2,command,2,0);
                if (stored==null || stored.Length!=2 || stored[0]!=slot || stored[1]>1 ||
                    live==null || live.Length!=2 || live[0]!=0 || stored[1]!=live[1])
                    throw new IOException("Настройки колеса в слоте и на мыши различаются или недоступны.");
                return live[1]==1;
            };
            bool free=flag(0x94),smart=flag(0x97),accel=flag(0x96);
            if (free && smart) throw new IOException("Проверьте режим колеса и Smart-Reel.");
            CheckSlot(read,slot);
            return new BasiliskHealth(path,slot,new[]{
                dpi,(1000/hz[0])+" Гц",
                (calibration.Asymmetric ? "раздельно" : new[]{"","низкая","средняя","высокая"}[calibration.Distance])+
                    (calibration.Active ? "" : " (калибровка выключена)"),
                calibration.Lift+" / "+calibration.Landing,
                free ? "свободный ход" : smart ? "Smart-Reel" : "с отсечками",
                accel ? "вкл." : "выкл.",(Word(delay,0)/60)+" мин",((low[0]*100+127)/255)+"%"
            });
        }
    }

    internal sealed class BasiliskHealth
    {
        private readonly string path;
        private readonly string[] values;
        private readonly byte slot;
        private static readonly string[] Fields={"Чувствительность","Частота","Высота","Отрыв / приземление (сохранено)",
            "Колесо","Ускорение","Таймер сна","Энергосбережение"};
        internal BasiliskHealth(string path,byte slot,string[] values)
        {
            this.path=path;
            this.slot=slot;
            this.values=values;
        }
        internal string Describe(BasiliskHealth baseline)
        {
            if (baseline!=null && (baseline.slot!=slot || path!=baseline.path))
                throw new IOException("Сменился слот или приёмник. Верните прежний или начните заново.");
            int changes=0;
            var rows=new string[values.Length];
            for (int i=0;i<values.Length;i++)
            {
                bool changed=baseline!=null && values[i]!=baseline.values[i];
                if (changed) changes++;
                rows[i]=Fields[i]+"   ·   "+(changed ? baseline.values[i]+" → " : "")+values[i];
            }
            return "Слот "+slot+"   ·   "+(baseline==null ? "Первое чтение" :
                changes==0 ? "Настройки совпали" : "Изменений относительно первого чтения   "+changes)+
                "\r\n"+String.Join("\r\n",rows);
        }
    }

    internal sealed class BasiliskServiceDialog : Form
    {
        private readonly MouseUi ui;
        private readonly TextBox details;
        private readonly MouseButton check,reset;
        private readonly Func<CancellationToken,BasiliskHealth> read;
        private CancellationTokenSource pending;
        private BasiliskHealth baseline;
        private const string Intro="Закройте Synapse и выберите подключение 2,4 ГГц без кабеля.\r\n\r\n"+
            "Нажмите «Прочитать», оставьте мышь до сна и разбудите её движением. Затем нажмите «Сравнить».\r\n\r\n"+
            "Сравниваются показания одного приёмника и слота. Момент засыпания определяется визуально.";
        private const string Root="https://mysupport.razer.com/app/answers/detail/a_id/";
        internal static readonly string[] Pages={"6188#usb-hs-dongle-utility","6405","21544","6219"};
        internal static void Open(Form owner,float scale)
        {
            var area=Screen.FromControl(owner).WorkingArea;
            using (var view=new BasiliskServiceDialog(Math.Min(scale,Math.Min((area.Width-16)/560f,(area.Height-16)/534f))))
                view.ShowDialog(owner);
        }

        internal BasiliskServiceDialog(float scale,Func<CancellationToken,BasiliskHealth> reader=null,Action<string> browse=null)
        {
            read=reader ?? BasiliskCharge.ReadHealth;
            ui=new MouseUi(scale);
            AutoScaleMode=AutoScaleMode.None;
            StartPosition=FormStartPosition.CenterParent;
            FormBorderStyle=FormBorderStyle.None;
            BackColor=MouseUi.Page;
            ShowInTaskbar=false;
            Text=AccessibleName="Проверка и поддержка Basilisk";
            ClientSize=new Size(ui.S(560),ui.S(534));
            using (var path=NocturneTheme.Rounded(ClientRectangle,ui.S(16))) Region=new Region(path);
            ui.Label(this,"Проверка после сна",20,12,385,34,19,true);
            ui.Button(this,"×",508,12,32,32,Close,MouseStyle.Close,false,21).AccessibleName="Закрыть";
            ui.Label(this,"Приёмник 1532:00AB  ·  ревизия 0100  ·  только чтение",20,51,520,22,13,false,MouseUi.Muted);
            details=ui.Put(this,new TextBox { ReadOnly=true,Multiline=true,ScrollBars=ScrollBars.Vertical,
                Font=ui.Face(14),BackColor=MouseUi.Inset,ForeColor=MouseUi.Ink,BorderStyle=BorderStyle.FixedSingle,
                AccessibleName="Сверка параметров",Text=Intro },20,82,520,202);
            check=ui.Button(this,"Прочитать",20,296,252,36,RefreshHealth,MouseStyle.Primary);
            reset=ui.Button(this,"Начать заново",286,296,254,36,()=>{
                baseline=null; details.Text=Intro; reset.Enabled=false; check.Text=check.AccessibleName="Прочитать";
            },MouseStyle.Secondary);
            reset.Enabled=false;
            ui.Label(this,"Поддержка Razer   ·   Basilisk V3 Pro 30K",20,350,520,26,16,true);
            ui.Label(this,"Ссылки открывают инструкции. Сопряжение и прошивка остаются в Razer.",20,379,520,22,13,false,MouseUi.Muted);
            var names=new[]{"Сопряжение HyperSpeed","Обновление прошивки","Док-станции и приёмники","Справка RZ01-04620"};
            for(int i=0;i<names.Length;i++)
            {
                string address=Root+Pages[i];
                ui.Button(this,names[i]+" ↗",20+266*(i%2),413+47*(i/2),254,36,()=>{
                    try
                    {
                        if (browse!=null) browse(address);
                        else using (Process.Start(new ProcessStartInfo(address){UseShellExecute=true,Verb="open"})) { }
                    }
                    catch (Exception ex) { MessageBox.Show(this,ex.Message,Text,MessageBoxButtons.OK,MessageBoxIcon.Warning); }
                },MouseStyle.Secondary);
            }
        }

        private async void RefreshHealth()
        {
            if (pending!=null) return;
            check.Enabled=reset.Enabled=false;
            details.Text="Читаю параметры мыши…";
            using (var stop=new CancellationTokenSource())
            {
                pending=stop;
                try
                {
                    var snapshot=await Task.Run(()=>read(stop.Token));
                    if (stop.IsCancellationRequested) return;
                    details.Text=snapshot.Describe(baseline);
                    if (baseline==null) baseline=snapshot;
                    check.Text=check.AccessibleName="Сравнить";
                }
                catch (Exception ex)
                {
                    if (!stop.IsCancellationRequested)
                        details.Text=ex.Message+"\r\n\r\n"+(baseline==null ? "" : "Первое чтение сохранено. ")+
                            "Разбудите мышь и повторите проверку.";
                }
                finally
                {
                    pending=null;
                    if (!stop.IsCancellationRequested) { reset.Enabled=baseline!=null; check.Enabled=true; }
                }
            }
        }
        protected override bool ProcessCmdKey(ref Message msg,Keys keys)
        {
            if (keys!=Keys.Escape) return base.ProcessCmdKey(ref msg,keys);
            Close(); return true;
        }
        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            base.OnFormClosing(e);
            if (!e.Cancel && pending!=null) pending.Cancel();
        }
        protected override void Dispose(bool disposing)
        {
            if (disposing && pending!=null) pending.Cancel();
            base.Dispose(disposing);
            if (disposing) ui.Dispose();
        }
    }
}
