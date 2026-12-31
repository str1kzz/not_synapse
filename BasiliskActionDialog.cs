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
            "Навигация", "Цифровой блок", "Num 1 – 0", "Другие", "F13 – F24" };
        private static readonly int[] Starts = { 4,17,30,40,45,58,70,83,89,99,104,116 };
        // All presets use the existing single-key HID format, including the Win modifier.
        private sealed class Shortcut
        {
            internal readonly string Title;
            internal readonly int Mask,Code;
            internal Shortcut(string title,int mask,Keys key)
            {
                Title=title;
                Mask=mask;
                Code=BasiliskActions.Usage(key);
            }
        }
        private static readonly Shortcut[] Shortcuts = {
            new Shortcut("Рабочий стол",8,Keys.D),new Shortcut("Проводник",8,Keys.E),
            new Shortcut("Просмотр задач",8,Keys.Tab),new Shortcut("Переключить окно",4,Keys.Tab),
            new Shortcut("Параметры",8,Keys.I),new Shortcut("Поиск",8,Keys.S),
            new Shortcut("Диспетчер задач",3,Keys.Escape),new Shortcut("Снимок области",10,Keys.S),
            new Shortcut("История буфера",8,Keys.V),new Shortcut("Закрепить слева",8,Keys.Left),
            new Shortcut("Закрепить справа",8,Keys.Right),new Shortcut("Новый рабочий стол",9,Keys.D),
            new Shortcut("Стол слева",9,Keys.Left),new Shortcut("Стол справа",9,Keys.Right),
            new Shortcut("Закрыть окно",4,Keys.F4),new Shortcut("Блокировка ПК",8,Keys.L),
            new Shortcut("Вырезать",1,Keys.X),new Shortcut("Обновить",0,Keys.F5),
            new Shortcut("Меню кнопки «Пуск»",8,Keys.X),new Shortcut("Лупа · увеличить",8,Keys.Oemplus),
            new Shortcut("Лупа · уменьшить",8,Keys.OemMinus),new Shortcut("Закрыть лупу",8,Keys.Escape)
        };
        private readonly MouseUi ui;
        private readonly Panel body;
        private readonly Label summary;
        private readonly MouseButton save;
        private readonly MouseButton[] tabs = new MouseButton[4];
        private int usage, mask, dpiX, dpiY;
        private bool separateAxes;
        private MouseButton capture;
        private bool listening;
        private readonly bool embedded;
        private readonly Action cancel;
        internal int Selection { get; private set; }

        internal BasiliskActionDialog(int key, int action, float scale, string saveText="В черновик",
            Action<int> acceptAction=null,Action cancelAction=null)
        {
            embedded=acceptAction!=null;
            cancel=cancelAction ?? Close;
            if (embedded) TopLevel=false;
            ui = new MouseUi(scale);
            if (!embedded) NocturneHelp.Install(this);
            AutoScaleMode = AutoScaleMode.None;
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.CenterParent;
            ShowInTaskbar = false;
            DoubleBuffered = true;
            BackColor = MouseUi.Page;
            Text = AccessibleName = "Действие кнопки";
            ClientSize = embedded ? new Size(ui.S(528),ui.S(449)) : new Size(ui.S(510),ui.S(390));
            if (!embedded)
            {
                using (var path = NocturneTheme.Rounded(ClientRectangle,ui.S(16))) Region = new Region(path);
                var title = ui.Label(this,(key+1)+". "+BasiliskProfile.Buttons[key],20,12,412,32,19,true);
                NocturneHelp.Bind(title,"Назначения кнопок");
                NocturneHelp.Mark(title);
                ui.Button(this,"×",460,12,32,32,Close,MouseStyle.Close,false,21).AccessibleName = "Закрыть";
            }
            for (int i=0;i<tabs.Length;i++)
            {
                int index=i;
                tabs[i]=ui.Button(this,Categories[i],embedded ? i*133 : 20+i*119,embedded ? 0 : 54,
                    embedded ? 129 : 113,34,() => ShowGroup(index),MouseStyle.Segment);
            }
            body=ui.Put(this,new MousePanel(0,MouseUi.Page,Color.Empty),embedded ? 28 : 20,embedded ? 54 : 101,472,214);
            if (embedded)
            {
                var help=ui.Put(this,new MousePanel(ui.S(10),MouseUi.Card,MouseUi.Line),0,279,528,86);
                summary=ui.Label(help,"",12,5,504,25,14,true,MouseUi.Green);
                ui.Note(help,"Встроенное действие работает без приложения. После настройки нажмите «Сохранить…» и подтвердите запись в мышь.",12,33,504);
            }
            else summary=ui.Label(this,"",20,329,230,38,14,true,MouseUi.Green);
            int y=embedded ? 411 : 329;
            ui.Button(this,"Отмена",embedded ? 259 : 252,y,embedded ? 114 : 100,38,cancel,MouseStyle.Secondary);
            save=ui.Button(this,saveText,embedded ? 383 : 360,y,embedded ? 145 : 130,38,delegate {
                if (embedded) acceptAction(Selection);
                else DialogResult=DialogResult.OK;
            },MouseStyle.Primary);
            int initial=BasiliskActions.Group(action);
            Selection=action;
            dpiX=BasiliskActions.IsClutch(action) ? BasiliskActions.ClutchX(action) : 400;
            dpiY=BasiliskActions.IsClutch(action) ? BasiliskActions.ClutchY(action) : 400;
            separateAxes=dpiX!=dpiY;
            usage=BasiliskActions.IsKeyboard(action) ? action & 255 : action==12 ? 25 : 6;
            mask=BasiliskActions.IsKeyboard(action) ? (action >> 8) & 15 : 1;
            ShowGroup(initial);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            if (!embedded) MouseUi.Box(e.Graphics,ClientRectangle,ui.S(16),Color.Transparent,MouseUi.C(0x454e59));
        }

        private void Choose(int action)
        {
            Selection=action;
            summary.Text=BasiliskActions.Name(action);
            foreach (var b in body.Controls.OfType<MouseButton>())
                if (b.Tag is int) { b.SetSelected((int)b.Tag==action); }
        }

        private void ShowGroup(int index)
        {
            StopCapture();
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
            // Browsing another category must not replace the last explicit selection.
            Choose(Selection);
            body.ResumeLayout(true);
        }

        private void Clutch()
        {
            NocturneHelp.Mark(ui.Label(body,"Свой DPI при удержании",0,86,215,30,14,true));
            var split=ui.Put(body,new MouseSwitch(ui) { Text="Раздельно по X и Y",
                AccessibleName="Раздельный DPI при удержании по X и Y", Font=ui.Face(), Checked=separateAxes },
                250,86,220,30);
            NocturneHelp.Bind(split,"Удержание DPI");
            var xLabel=ui.Label(body,"",0,122,32,34,14,true);
            var yLabel=ui.Label(body,"Y",171,122,20,34,14,true);
            ClutchField(36,"X",dpiX,value=>dpiX=value);
            MousePanel yField=null;
            Action showAxes=delegate {
                xLabel.Text=separateAxes ? "X" : "DPI";
                yLabel.Visible=separateAxes;
                if (separateAxes) yField=ClutchField(192,"Y",dpiY,value=>dpiY=value);
                else if (yField!=null) { yField.Dispose(); yField=null; }
            };
            showAxes();
            split.CheckedChanged+=delegate {
                separateAxes=split.Checked;
                showAxes();
                ChooseClutch();
            };
            NocturneHelp.Bind(ui.Button(body,"Выбрать",335,122,135,34,ChooseClutch,MouseStyle.Secondary),"Удержание DPI");
            ui.Note(body,"От 100 до 30 000 DPI. X задаёт чувствительность по горизонтали, Y по вертикали. После отпускания вернётся обычный DPI.",0,168,470);
        }

        private void ChooseClutch()
        {
            Choose(BasiliskActions.Clutch(dpiX,separateAxes ? dpiY : dpiX));
        }

        private MousePanel ClutchField(int left,string axis,int initial,Action<int> change)
        {
            string name="DPI при удержании по "+axis;
            var n=new MouseNumber {Minimum=100, Maximum=30000, Increment=50, Value=initial,
                AccessibleName=name, Font=ui.Face()};
            NocturneHelp.Bind(n,"Удержание DPI");
            var box=ui.Put(body,new MousePanel(ui.S(8),n.BackColor,MouseUi.Line),left,122,122,34);
            ui.Button(box,"−",1,3,28,28,n.DownButton,MouseStyle.Nudge,false,17).AccessibleName = "Уменьшить "+name;
            ui.Button(box,"+",93,3,28,28,n.UpButton,MouseStyle.Nudge,false,17).AccessibleName = "Увеличить "+name;
            var clip=ui.Put(box,new MousePanel(0,n.BackColor,Color.Empty),31,6,60,22);
            ui.Put(clip,n,0,0,60,22);
            n.ValueChanged+=delegate { change((int)n.Value); ChooseClutch(); };
            return box;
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
            ui.Label(body,"Или выберите клавишу и модификаторы",0,48,340,22,13,false,MouseUi.Muted);
            var useKey=ui.Button(body,"Выбрать",355,43,115,31,
                ()=>Choose(BasiliskActions.Keyboard(mask,usage)),MouseStyle.Secondary);
            int first=Array.FindLastIndex(Starts,x => x<=usage);
            MouseSelect keys=null;
            ui.Select(body,"Группа клавиш",KeyGroups,first,0,79,220,i => {
                if (i<0) return;
                first=i;
                keys.SelectedIndex=-1;
                keys.Items.Clear();
                keys.Items.AddRange(Names(first));
                useKey.Enabled=false;
            });
            keys=ui.Select(body,"Клавиша",Names(first),usage-Starts[first],230,79,240,i => {
                if (i<0) return;
                useKey.Enabled=true;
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
                    if (keys.SelectedIndex>=0) Choose(BasiliskActions.Keyboard(mask,usage));
                };
                ui.Put(body,toggle,i*118,130,96,26);
            }
            ui.Button(body,"Копировать",0,175,118,32,() => SetKeyboard(1,6),MouseStyle.Secondary);
            ui.Button(body,"Вставить",126,175,105,32,() => SetKeyboard(1,25),MouseStyle.Secondary);
            const string label="Быстрые команды Windows";
            var items=new[]{label}.Concat(Shortcuts.Select(s=>s.Title)).ToArray();
            ui.Select(body,label,items,0,240,173,230,i=>{
                if (i>0) SetKeyboard(Shortcuts[i-1].Mask,Shortcuts[i-1].Code);
            });
        }

        private void SetKeyboard(int modifiers,int code)
        {
            usage=code;
            mask=modifiers;
            Selection=BasiliskActions.Keyboard(mask,usage);
            ShowGroup(1);
            save.Focus();
        }

        private static string[] Names(int index)
        {
            if (Starts[index]==104) return Enumerable.Range(13,12).Select(n=>"F"+n).ToArray();
            return BasiliskActions.KeyNames.Skip(Starts[index]-4).Take(Starts[index+1]-Starts[index]).ToArray();
        }

        internal void StopCapture()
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
                if (listening) StopCapture(); else cancel();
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
