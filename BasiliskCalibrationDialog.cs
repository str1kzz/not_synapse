using System;
using System.Drawing;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace BarracudaOverlay
{
    internal sealed class BasiliskCalibrationDialog : Form
    {
        private static readonly string[] Modes={"Асимметрия","Низкая","Средняя","Высокая"};
        private readonly MouseUi ui;
        private readonly Label current;
        private readonly TextBox status;
        private readonly Panel levels,guide;
        private readonly MouseButton[] choices=new MouseButton[4];
        private readonly MouseNumber lift,landing;
        private readonly MouseButton apply,refresh,close;
        private readonly Func<BasiliskCalibration> read;
        private readonly Func<BasiliskCalibration,int,int,int,BasiliskCalibration> write;
        private readonly Func<string,bool> confirm;
        private readonly Action<Task> track;
        private BasiliskCalibration original;
        private int distance;
        private bool writing;

        internal static void Open(Control source,float scale,Action<Task> track)
        {
            var area=Screen.FromControl(source).WorkingArea;
            scale=Math.Min(scale,Math.Min((area.Width-16)/540f,(area.Height-16)/462f));
            using (var dialog=new BasiliskCalibrationDialog(scale,track,BasiliskCharge.ReadCalibration,
                BasiliskCharge.ApplyCalibration))
                dialog.ShowDialog(source.FindForm());
        }

        internal BasiliskCalibrationDialog(float scale,Action<Task> track,Func<BasiliskCalibration> read,
            Func<BasiliskCalibration,int,int,int,BasiliskCalibration> write,Func<string,bool> confirm=null)
        {
            this.read=read;
            this.write=write;
            this.track=track;
            this.confirm=confirm ?? Confirm;
            ui=new MouseUi(scale);
            AutoScaleMode=AutoScaleMode.None;
            StartPosition=FormStartPosition.CenterParent;
            FormBorderStyle=FormBorderStyle.None;
            ShowInTaskbar=false;
            BackColor=MouseUi.Page;
            Text=AccessibleName="Калибровка Basilisk";
            ClientSize=new Size(ui.S(540),ui.S(462));
            using (var path=NocturneTheme.Rounded(ClientRectangle,ui.S(16))) Region=new Region(path);
            NocturneHelp.Install(this);
            ui.Label(this,Text,20,12,500,32,20,true);
            current=ui.Label(this,"",20,48,500,24,14,true,MouseUi.Green);
            ui.Label(this,"Высота отслеживания",20,83,500,22,14,true);
            for (int i=0;i<4;i++)
            {
                int mode=(i+1)%4;
                choices[mode]=ui.Button(this,Modes[mode],20+i*126,111,122,36,delegate {
                    distance=mode;
                    UpdateSelection();
                },MouseStyle.Assignment);
                NocturneHelp.Bind(choices[mode],()=>new HelpTopic(Modes[mode],
                    mode==0 ? "Отдельные уровни отрыва и приземления." : "Единая высота отслеживания при подъёме и опускании мыши.",
                    "Проверьте выбор перед записью.",NocturneIcon.Mouse));
            }
            guide=ui.Put(this,new MousePanel(ui.S(10),MouseUi.Card,MouseUi.Line),20,158,500,100);
            ui.Note(guide,"Чем ниже высота, тем раньше сенсор перестаёт отслеживать движение при подъёме мыши.",14,11,472,MouseUi.Ink);
            ui.Note(guide,"Выберите «Асимметрия», чтобы настроить отрыв и приземление по отдельности.",14,54,472);
            levels=ui.Put(this,new MousePanel(ui.S(10),MouseUi.Card,MouseUi.Line),20,158,500,100);
            lift=Level("Отрыв",2,BasiliskCalibration.MaxLift,7);
            landing=Level("Приземление",1,BasiliskCalibration.MaxLift-1,39);
            lift.ValueChanged+=delegate {
                if (landing.Value>=lift.Value) landing.Value=lift.Value-1;
                UpdateSelection();
            };
            landing.ValueChanged+=delegate {
                if (lift.Value<=landing.Value) lift.Value=landing.Value+1;
                UpdateSelection();
            };
            ui.Note(levels,"Уровень приземления всегда ниже уровня отрыва.",14,73,472);
            ui.Note(this,"Запись меняет настройку мыши сразу после подтверждения. Она не входит в профиль на ПК и в копию .bslots. При запуске Synapse может вернуть свои значения.",20,268,500);
            status=ui.Put(this,new TextBox { ReadOnly=true,Multiline=true,ScrollBars=ScrollBars.Vertical,
                BackColor=MouseUi.Inset,ForeColor=MouseUi.Ink,Font=ui.Face(13),BorderStyle=BorderStyle.FixedSingle,
                AccessibleName="Результат проверки" },20,337,500,54);
            refresh=ui.Button(this,"Прочитать снова",20,404,150,38,ReadAgain,MouseStyle.Secondary);
            close=ui.Button(this,"Закрыть",214,404,110,38,Close,MouseStyle.Secondary);
            apply=ui.Button(this,"Записать в мышь…",334,404,186,38,Apply,MouseStyle.Primary);
            NocturneHelp.Bind(refresh,()=>new HelpTopic("Прочитать снова","Загружает текущие значения из мыши.",
                "Выбранные в окне изменения будут сброшены."));
            NocturneHelp.Bind(apply,()=>new HelpTopic("Записать в мышь","Сравните старое и новое значения перед подтверждением.",
                "До завершения проверки оставьте мышь включённой."));
            UpdateSelection();
            refresh.Enabled=false;
            Shown+=delegate { ReadAgain(); };
        }

        private MouseNumber Level(string name,int min,int max,int y)
        {
            ui.Label(levels,name,14,y,114,30,13);
            var number=ui.Put(levels,new MouseNumber { Minimum=min,Maximum=max,Value=min,Visible=false,
                AccessibleName=name,Font=ui.Face() },442,y,40,30);
            var slider=ui.Put(levels,new BasiliskTrack(ui,number),132,y,310,30);
            var output=ui.Label(levels,min.ToString(),446,y,36,30,14,true,MouseUi.Green,true);
            number.ValueChanged+=delegate { output.Text=number.Value.ToString(); };
            NocturneHelp.Bind(slider,()=>new HelpTopic(name,"Уровни от "+min+" до "+max+".",
                "При совпадении уровней второй ползунок сдвинется автоматически.",NocturneIcon.Mouse));
            return number;
        }

        private static string Describe(int mode,int up,int down)
        {
            return mode==0 ? "Асимметрия · отрыв "+up+" · приземление "+down : Modes[mode];
        }

        private void UpdateSelection()
        {
            bool ready=original!=null && !writing;
            for (int i=0;i<4;i++)
            {
                choices[i].Enabled=ready && original.Active;
                choices[i].SetSelected(original!=null && i==distance);
            }
            levels.Visible=original!=null && distance==0;
            guide.Visible=original==null || distance!=0;
            levels.Enabled=ready && original.Active;
            apply.Text=apply.AccessibleName=original!=null && !original.Active ? "Включить…" : "Записать в мышь…";
            apply.Enabled=ready && (!original.Active || distance!=original.Distance || distance==0 &&
                (lift.Value!=original.Lift || landing.Value!=original.Landing));
            close.Enabled=!writing;
        }

        private void ShowReading(BasiliskCalibration value)
        {
            original=value;
            distance=value.Distance;
            lift.Value=value.Lift;
            landing.Value=value.Landing;
            current.ForeColor=value.Active ? MouseUi.Green : MouseUi.C(0xffcf80);
            current.Text="Слот "+value.Slot+(value.Active ? " · В мыши · "+Describe(distance,value.Lift,value.Landing)
                : " · Калибровка выключена · Сохранено — "+Modes[distance]);
            if (!value.Active) status.Text="После выключения мыши калибровка может отключиться. Параметры сохранены. Чтобы изменить высоту, нажмите «Включить…».";
        }

        private async void ReadAgain()
        {
            original=null;
            current.ForeColor=MouseUi.Muted;
            current.Text="Читаем параметры мыши…";
            status.Clear();
            refresh.Enabled=false;
            UpdateSelection();
            try
            {
                var value=await Task.Run(read);
                if (!IsDisposed) ShowReading(value);
            }
            catch (Exception ex) { if (!IsDisposed) ShowError(ex); }
            finally
            {
                if (!IsDisposed) { refresh.Enabled=true; UpdateSelection(); }
            }
        }

        private void ShowError(Exception ex)
        {
            original=null;
            current.ForeColor=MouseUi.C(0xffcf80);
            current.Text="Текущая калибровка не подтверждена";
            status.Text=ex.Message;
        }

        private bool Confirm(string message)
        {
            return MessageBox.Show(this,message,Text,MessageBoxButtons.YesNo,
                MessageBoxIcon.Question,MessageBoxDefaultButton.Button2)==DialogResult.Yes;
        }

        private async void Apply()
        {
            if (!apply.Enabled || writing || original==null) return;
            var expected=original;
            int mode=distance;
            int up=mode==0 ? (int)lift.Value : expected.Lift;
            int down=mode==0 ? (int)landing.Value : expected.Landing;
            string message="Basilisk · слот "+expected.Slot+"\r\n"+
                Describe(expected.Distance,expected.Lift,expected.Landing)+" → "+Describe(mode,up,down)+
                "\r\n\r\nЗаписать калибровку в мышь и проверить результат?";
            if (!expected.Active) message="Слот "+expected.Slot+" · "+Describe(mode,up,down)+
                "\r\n\r\nВключить сохранённую калибровку без изменения высоты и уровней? "+
                "После выключения мыши флаг может сброситься.";
            if (!confirm(message)) return;
            writing=true;
            refresh.Enabled=false;
            status.Text="Записываем и проверяем. Оставьте мышь включённой.";
            UpdateSelection();
            var task=WriteAndCheck(expected,mode,up,down);
            track(task);
            try { await task; }
            finally
            {
                track(null);
                writing=false;
                if (!IsDisposed) { refresh.Enabled=true; UpdateSelection(); }
            }
        }

        private async Task WriteAndCheck(BasiliskCalibration expected,int mode,int up,int down)
        {
            try
            {
                var result=await Task.Run(()=>write(expected,mode,up,down));
                if (IsDisposed) return;
                ShowReading(result);
                status.Text="Мышь подтвердила настройку · "+Describe(result.Distance,result.Lift,result.Landing);
            }
            catch (Exception ex) { if (!IsDisposed) ShowError(ex); }
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            base.OnFormClosing(e);
            if (writing) e.Cancel=true;
        }

        protected override bool ProcessCmdKey(ref Message msg,Keys key)
        {
            if (key!=Keys.Escape) return base.ProcessCmdKey(ref msg,key);
            if (!writing) Close();
            return true;
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing && !IsDisposed) ui.Dispose();
            base.Dispose(disposing);
        }
    }
}
