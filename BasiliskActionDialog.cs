using System;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace BarracudaOverlay
{
    internal sealed class BasiliskActionDialog : Form
    {
        private static readonly string[] Categories = { "Мышь", "Клавиатура", "DPI", "Мультимедиа" };
        private static readonly string[] KeyGroups = { "A – M", "N – Z", "Цифры", "Ввод", "Символы", "F1 – F12",
            "Навигация", "Цифровой блок", "Num 1 – 0", "Другие" };
        private static readonly int[] Starts = { 4,17,30,40,45,58,70,83,89,99,102 };
        private readonly MouseUi ui;
        private readonly Panel body;
        private readonly Label summary;
        private readonly MouseButton save;
        private readonly MouseButton[] tabs = new MouseButton[4];
        private readonly int[] choices = { 0,11,6,21 };
        private int group, usage, mask, dpi;
        private MouseButton capture;
        private bool listening;
        internal int Selection { get { return choices[group]; } }

        internal BasiliskActionDialog(int key, int action, float scale)
        {
            ui = new MouseUi(scale);
            NocturneHelp.Install(this);
            AutoScaleMode = AutoScaleMode.None;
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.CenterParent;
            ShowInTaskbar = false;
            DoubleBuffered = true;
            BackColor = MouseUi.Page;
            Text = AccessibleName = "Действие кнопки";
            ClientSize = new Size(ui.S(510),ui.S(390));
            using (var path = NocturneTheme.Rounded(ClientRectangle,ui.S(16))) Region = new Region(path);
            var title = ui.Label(this,(key+1)+". "+BasiliskProfile.Buttons[key],20,12,412,32,19,true);
            NocturneHelp.Bind(title,"Назначения кнопок");
            NocturneHelp.Mark(title);
            ui.Button(this,"×",460,12,32,32,Close,MouseStyle.Close,false,21).AccessibleName = "Закрыть";
            for (int i=0;i<tabs.Length;i++)
            {
                int index=i;
                tabs[i]=ui.Button(this,Categories[i],20+i*119,54,113,34,() => ShowGroup(index),MouseStyle.Segment);
            }
            body=ui.Put(this,new MousePanel(0,MouseUi.Page,Color.Empty),20,101,472,214);
            summary=ui.Label(this,"",20,329,230,38,14,true,MouseUi.Green);
            ui.Button(this,"Отмена",252,329,100,38,Close,MouseStyle.Secondary);
            save=ui.Button(this,"В черновик",360,329,130,38,() => DialogResult=DialogResult.OK,MouseStyle.Primary);
            int initial=BasiliskActions.Group(action);
            choices[initial]=action;
            dpi=BasiliskActions.IsClutch(action) ? action & 65535 : action==14 ? 800 : 400;
            usage=BasiliskActions.IsKeyboard(action) ? action & 255 : action==12 ? 25 : 6;
            mask=BasiliskActions.IsKeyboard(action) ? (action >> 8) & 15 : 1;
            ShowGroup(initial);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            MouseUi.Box(e.Graphics,ClientRectangle,ui.S(16),Color.Transparent,MouseUi.C(0x454e59));
        }

        private void Choose(int action)
        {
            choices[group]=action;
            summary.Text=BasiliskActions.Name(action);
            foreach (var b in body.Controls.OfType<MouseButton>())
                if (b.Tag is int) { b.SetSelected((int)b.Tag==action); }
        }

        private void ShowGroup(int index)
        {
            StopCapture();
            group=index;
            for (int i=0;i<tabs.Length;i++) tabs[i].SetSelected(i==index);
            body.SuspendLayout();
            while (body.Controls.Count>0) body.Controls[0].Dispose();
            capture=null;
            if (index==1) Keyboard();
            else
            {
                var ids=BasiliskActions.Groups[index];
                for (int i=0;i<ids.Length;i++)
                {
                    int id=ids[i];
                    var b=ui.Button(body,BasiliskActions.Name(id),i%3*159,i/3*42,152,36,
                        () => Choose(id),MouseStyle.Assignment,false,13);
                    b.Tag=id;
                }
                if (index==2) Clutch();
            }
            Choose(Selection);
            body.ResumeLayout(true);
        }

        private void Clutch()
        {
            NocturneHelp.Mark(ui.Label(body,"Свой DPI при удержании",0,95,215,34,14,true));
            var n=new MouseNumber {Minimum=100, Maximum=30000, Increment=50, Value=dpi,
                AccessibleName="DPI при удержании", Font=ui.Face()};
            var box=ui.Put(body,new MousePanel(ui.S(8),n.BackColor,MouseUi.Line),218,95,122,34);
            ui.Button(box,"−",1,3,28,28,n.DownButton,MouseStyle.Nudge,false,17).AccessibleName = "Уменьшить DPI при удержании";
            ui.Button(box,"+",93,3,28,28,n.UpButton,MouseStyle.Nudge,false,17).AccessibleName = "Увеличить DPI при удержании";
            var clip=ui.Put(box,new MousePanel(0,n.BackColor,Color.Empty),31,6,60,22);
            ui.Put(clip,n,0,0,60,22);
            n.ValueChanged+=delegate { dpi=(int)n.Value; Choose(BasiliskActions.Clutch(dpi)); };
            NocturneHelp.Bind(ui.Button(body,"Выбрать",350,95,120,34,() => Choose(BasiliskActions.Clutch(dpi)),MouseStyle.Secondary),"Удержание DPI");
            ui.Note(body,"От 100 до 30 000 DPI. Пока кнопка нажата, обе оси работают с выбранной чувствительностью.",0,145,470);
        }

        internal bool RecordingShortcut { get { return listening; } }

        private void Keyboard()
        {
            capture=ui.Button(body,"Записать сочетание",0,0,470,38,delegate {
                if (listening) { StopCapture(); return; }
                capture.Focus();
                listening=true;
                capture.Text="Нажмите клавиши или Esc для отмены";
                save.Enabled=false;
            },MouseStyle.Secondary);
            capture.Leave+=delegate { StopCapture(); };
            ui.Label(body,"Или выберите клавишу и модификаторы",0,48,465,22,13,false,MouseUi.Muted);
            int first=Array.FindLastIndex(Starts,x => x<=usage);
            MouseSelect keys=null;
            ui.Select(body,"Группа клавиш",KeyGroups,first,0,79,220,i => {
                if (i<0) return;
                first=i;
                keys.SelectedIndex=-1;
                keys.Items.Clear();
                keys.Items.AddRange(Names(first));
                keys.SelectedIndex=0;
            });
            keys=ui.Select(body,"Клавиша",Names(first),usage-Starts[first],230,79,240,i => {
                if (i<0) return;
                usage=Starts[first]+i;
                Choose(BasiliskActions.Keyboard(mask,usage));
            });
            string[] names={"Ctrl","Shift","Alt","Win"};
            for (int i=0;i<4;i++)
            {
                int bit=1<<i;
                var toggle=new MouseSwitch(ui) { Text=names[i],AccessibleName=names[i],
                    Font=ui.Face(), Checked=(mask & bit)!=0 };
                toggle.CheckedChanged+=delegate {
                    mask=toggle.Checked ? mask | bit : mask & ~bit;
                    Choose(BasiliskActions.Keyboard(mask,usage));
                };
                ui.Put(body,toggle,i*118,130,96,26);
            }
            ui.Button(body,"Копировать",0,175,118,32,() => SetKeyboard(1,6),MouseStyle.Secondary);
            ui.Button(body,"Вставить",126,175,105,32,() => SetKeyboard(1,25),MouseStyle.Secondary);
            ui.Note(body,"Системные сочетания можно выбрать вручную.",246,171,224);
        }

        private void SetKeyboard(int modifiers,int code)
        {
            usage=code;
            mask=modifiers;
            choices[1]=BasiliskActions.Keyboard(mask,usage);
            ShowGroup(1);
            save.Focus();
        }

        private static string[] Names(int index)
        {
            return BasiliskActions.KeyNames.Skip(Starts[index]-4).Take(Starts[index+1]-Starts[index]).ToArray();
        }

        private void StopCapture()
        {
            if (!listening) return;
            listening=false;
            capture.Text="Записать сочетание";
            save.Enabled=true;
        }

        protected override void OnDeactivate(EventArgs e)
        {
            StopCapture();
            base.OnDeactivate(e);
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keys)
        {
            var key=keys & Keys.KeyCode;
            if (key==Keys.Escape)
            {
                if (listening) StopCapture(); else Close();
                return true;
            }
            if (!listening || !capture.Focused) return base.ProcessCmdKey(ref msg,keys);
            int code=BasiliskActions.Usage(key);
            if (code<0)
            {
                if (key!=Keys.ControlKey && key!=Keys.ShiftKey && key!=Keys.Menu)
                    capture.Text="Клавиша недоступна. Попробуйте другую или Esc";
                return true;
            }
            if (key==Keys.Enter && (msg.LParam.ToInt64() & 0x1000000)!=0) code=88;
            int mods=((keys & Keys.Control)!=0 ? 1 : 0) | ((keys & Keys.Shift)!=0 ? 2 : 0) | ((keys & Keys.Alt)!=0 ? 4 : 0);
            SetKeyboard(mods,code);
            return true;
        }

        protected override void Dispose(bool disposing)
        {
            base.Dispose(disposing);
            if (disposing) ui.Dispose();
        }
    }
}
