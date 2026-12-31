using System;
using System.Drawing;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;
using Row = BarracudaOverlay.BasiliskCharge.LayerRow;

namespace BarracudaOverlay
{
    internal sealed class BasiliskHypershiftDialog : Form
    {
        private readonly MouseUi ui;
        private readonly MouseButton[] buttons=new MouseButton[BasiliskProfile.Buttons.Length];
        private readonly MouseButton choose,modifier,fromNormal,factory,refresh,close;
        private static readonly int[] Defaults=BasiliskProfile.DefaultBindings();
        private static readonly string ModifierButtons=String.Join(", ",Enumerable.Range(1,BasiliskProfile.Buttons.Length-1)
            .Where(BasiliskCharge.SupportsHypershiftModifier).Select(i=>"№"+(i+1)));
        private readonly Label summary,heading,normal,shifted;
        private readonly TextBox status;
        private readonly Func<Row[]> read;
        private readonly Func<Row[],int,int,Row[]> write;
        private readonly Func<string,bool> confirm;
        private readonly Func<int,int,int?> pick;
        private readonly Action<Task> track;
        private Row[] rows;
        private int key;
        private bool writing;

        internal static void Open(Control source,float scale,int key,Action<Task> track)
        {
            var area=Screen.FromControl(source).WorkingArea;
            scale=Math.Min(scale,Math.Min((area.Width-16)/754f,(area.Height-16)/544f));
            using (var dialog=new BasiliskHypershiftDialog(scale,key,track,BasiliskCharge.ReadHypershift,
                BasiliskCharge.ApplyHypershift))
                dialog.ShowDialog(source.FindForm());
        }

        internal BasiliskHypershiftDialog(float scale,int key,Action<Task> track,Func<Row[]> read,
            Func<Row[],int,int,Row[]> write,Func<int,int,int?> pick=null,Func<string,bool> confirm=null)
        {
            this.key=key;
            this.read=read;
            this.write=write;
            this.track=track;
            this.pick=pick ?? Pick;
            this.confirm=confirm ?? Confirm;
            ui=new MouseUi(scale);
            AutoScaleMode=AutoScaleMode.None;
            StartPosition=FormStartPosition.CenterParent;
            FormBorderStyle=FormBorderStyle.None;
            ShowInTaskbar=false;
            BackColor=MouseUi.Page;
            Text=AccessibleName="Hypershift в мыши";
            ClientSize=new Size(ui.S(754),ui.S(544));
            using (var path=NocturneTheme.Rounded(ClientRectangle,ui.S(16))) Region=new Region(path);
            NocturneHelp.Install(this);
            ui.Label(this,Text,20,12,240,32,20,true);
            summary=ui.Label(this,"",264,14,470,28,14,true,MouseUi.Green,true);
            var list=ui.Put(this,new MousePanel(ui.S(10),MouseUi.Card,MouseUi.Line),20,56,218,468);
            for (int i=0;i<buttons.Length;i++)
            {
                int index=i;
                var button=ui.Button(list,BasiliskProfile.Buttons[i],10,13+34*i,198,32,
                    delegate { this.key=index; UpdateSelection(); },MouseStyle.Mapping);
                button.Value=i+1;
                button.AccessibleName="№"+(i+1)+" "+button.Text;
                buttons[i]=button;
            }
            var detail=ui.Put(this,new MousePanel(ui.S(10),MouseUi.Card,MouseUi.Line),254,56,480,156);
            heading=ui.Label(detail,"",16,10,448,28,17,true);
            ui.Label(detail,"Обычный слой",16,46,448,20,13,false,MouseUi.Muted);
            normal=ui.Label(detail,"",16,66,448,25,15,true);
            ui.Label(detail,"При удержании модификатора",16,98,448,20,13,false,MouseUi.Muted);
            shifted=ui.Label(detail,"",16,118,448,25,15,true,MouseUi.Green);
            choose=ui.Button(this,"Действие Hypershift…",254,224,220,38,Choose,MouseStyle.Primary);
            modifier=ui.Button(this,"Сделать модификатором…",484,224,250,38,Toggle,MouseStyle.Secondary);
            NocturneHelp.Bind(choose,()=>new HelpTopic("Действие Hypershift","Выберите действие второго слоя.",
                "Сравните назначения перед записью в мышь.",NocturneIcon.Mouse));
            NocturneHelp.Bind(modifier,()=>new HelpTopic("Модификатор","Подходят кнопки "+ModifierButtons+" со штатными действиями в обоих слоях.",
                "Удерживайте модификатор и нажмите другую кнопку.",NocturneIcon.Mouse));
            fromNormal=ui.Button(this,"Как в обычном слое…",254,272,220,36,()=>QuickAction(true),MouseStyle.Secondary);
            factory=ui.Button(this,"Заводское действие…",484,272,250,36,()=>QuickAction(false),MouseStyle.Secondary);
            NocturneHelp.Bind(fromNormal,()=>new HelpTopic("Как в обычном слое",
                "Копирует основное действие этой кнопки в Hypershift.",
                "Обычное действие не меняется. Защищённые назначения скопировать нельзя."));
            NocturneHelp.Bind(factory,()=>new HelpTopic("Заводское действие",
                "Восстанавливает заводское действие этой кнопки только в Hypershift.",
                "Для снятия модификатора нажмите «Вернуть стандартное…»."));
            ui.Note(this,"Удерживайте модификатор и нажмите другую кнопку. Запись меняет назначения в мыши. "+
                "Проверьте конфликты с командами на ПК. Synapse может вернуть свои настройки.",254,320,480);
            status=ui.Put(this,new TextBox { ReadOnly=true,Multiline=true,ScrollBars=ScrollBars.Vertical,
                BackColor=MouseUi.Inset,ForeColor=MouseUi.Ink,Font=ui.Face(13),BorderStyle=BorderStyle.FixedSingle,
                AccessibleName="Результат проверки" },254,398,480,74);
            refresh=ui.Button(this,"Прочитать снова",254,486,166,38,ReadAgain,MouseStyle.Secondary);
            close=ui.Button(this,"Закрыть",594,486,140,38,Close,MouseStyle.Secondary);
            UpdateSelection();
            refresh.Enabled=false;
            Shown+=delegate { ReadAgain(); };
        }

        private Row Selected { get { return rows==null ? null : rows.FirstOrDefault(r=>r.Key==key); } }
        private bool SupportsModifier { get { return BasiliskCharge.SupportsHypershiftModifier(key); } }

        private void UpdateSelection()
        {
            var row=Selected;
            bool ready=rows!=null && !writing;
            for (int i=0;i<buttons.Length;i++)
            {
                buttons[i].Enabled=ready;
                buttons[i].SetSelected(i==key);
            }
            close.Enabled=!writing;
            heading.Text="№"+(key+1)+"  "+BasiliskProfile.Buttons[key];
            normal.Text=row!=null ? row.Normal : key==0 ? "Левый клик" : "—";
            shifted.Text=row!=null ? row.Shifted : "—";
            choose.Enabled=ready && row!=null && key!=0 && key!=4 && !row.IsModifier && row.CanEdit && row.ShiftAction>=0;
            modifier.Enabled=ready && SupportsModifier && row!=null && row.CanToggleModifier;
            int primary=BasiliskCharge.HypershiftNormalAction(row);
            fromNormal.Enabled=choose.Enabled && primary>=0 && primary!=row.ShiftAction;
            factory.Enabled=choose.Enabled && Defaults[key]!=row.ShiftAction;
            modifier.Text=modifier.AccessibleName=row!=null && row.IsModifier ?
                "Вернуть стандартное…" : "Сделать модификатором…";
            if (!ready) return;
            var active=rows.FirstOrDefault(r=>r.IsModifier);
            summary.Text="Слот "+rows[0].Slot+"   ·   "+(active==null ?
                "Модификатор не назначен" : "Модификатор №"+(active.Key+1));
            if (key==0) status.Text="Левая кнопка закреплена. Назначение изменить нельзя.";
            else if (key==4) status.Text="Наклон вправо защищён от записи.";
            else if (modifier.Enabled && row.IsModifier)
                status.Text="Кнопка включает Hypershift. Возврат стандартного действия изменит оба слоя.";
            else if (!choose.Enabled) status.Text=row==null ? "Нет данных для этой кнопки." : row.Reason;
            else if (SupportsModifier && !modifier.Enabled)
                status.Text=active!=null ? "Чтобы перенести модификатор, сначала верните стандартное действие кнопке №"+(active.Key+1)+"." :
                    "Для модификатора нужны штатные назначения в обоих слоях и отсутствие другого модификатора.";
            else if (active==null)
                status.Text="Модификатор можно назначить на одну из кнопок "+ModifierButtons+".";
            else status.Text="Проверены оба слоя. Запись выбранного действия изменит только Hypershift.";
        }

        private async void ReadAgain()
        {
            rows=null;
            summary.Text="Читаем оба слоя…";
            status.Clear();
            refresh.Enabled=false;
            UpdateSelection();
            try
            {
                var result=await Task.Run(read);
                if (!IsDisposed) { rows=result; UpdateSelection(); }
            }
            catch (Exception ex) { if (!IsDisposed) ShowError(ex); }
            finally { if (!IsDisposed) refresh.Enabled=true; }
        }

        private void ShowError(Exception ex)
        {
            rows=null;
            summary.Text="Назначения не подтверждены";
            status.Text=ex.Message;
            UpdateSelection();
        }

        private int? Pick(int index,int current)
        {
            using (var dialog=new BasiliskActionDialog(index,current,ui.Scale,"Выбрать"))
                return dialog.ShowDialog(this)==DialogResult.OK ? (int?)dialog.Selection : null;
        }

        private bool Confirm(string message)
        {
            return MessageBox.Show(this,message,Text,MessageBoxButtons.YesNo,
                MessageBoxIcon.Question,MessageBoxDefaultButton.Button2)==DialogResult.Yes;
        }

        private void Choose()
        {
            if (!choose.Enabled) return;
            var row=Selected;
            var action=pick(key,row.ShiftAction);
            if (!action.HasValue || !BasiliskActions.Valid(action.Value)) return;
            if (row.ShiftAction==action.Value) { status.Text="Действие уже назначено."; return; }
            Apply(action.Value,BasiliskActions.Name(action.Value),false);
        }

        private void Toggle()
        {
            if (!modifier.Enabled) return;
            if (Selected.IsModifier)
                Apply(BasiliskCharge.RemoveModifier,BasiliskActions.Name(Defaults[key]),true);
            else Apply(BasiliskCharge.SetModifier,"Модификатор Hypershift",true);
        }

        private void QuickAction(bool copyNormal)
        {
            if (!(copyNormal ? fromNormal : factory).Enabled) return;
            int action=copyNormal ? BasiliskCharge.HypershiftNormalAction(Selected) : Defaults[key];
            if (BasiliskActions.Valid(action)) Apply(action,BasiliskActions.Name(action),false);
        }

        private async void Apply(int action,string name,bool both)
        {
            var row=Selected;
            string message="Слот "+row.Slot+" · "+row.Button+"\r\n\r\n"+
                "Обычный слой   "+row.Normal+(both ? " → "+name : " (без изменений)")+
                "\r\nHypershift   "+row.Shifted+" → "+name+"\r\n\r\n"+
                (both ? "Будут заменены назначения обоих слоёв этой кнопки.\r\n" : "")+
                (action==BasiliskCharge.SetModifier ? "Кнопка перестанет выполнять «"+row.Normal+
                    "». При удержании она включит Hypershift.\r\n" : "")+
                "Профиль на ПК останется прежним. Возможен конфликт с локальными командами.\r\n\r\nЗаписать в мышь и проверить оба слоя?";
            if (!confirm(message)) return;
            writing=true;
            refresh.Enabled=false;
            status.Text="Идёт запись и проверка обоих слоёв. Оставьте мышь включённой.";
            UpdateSelection();
            var task=WriteAndCheck(rows,key,action);
            track(task);
            try { await task; }
            finally
            {
                track(null);
                writing=false;
                if (!IsDisposed)
                {
                    refresh.Enabled=true;
                    UpdateSelection();
                    if (rows!=null) status.Text="Мышь подтвердила оба слоя. "+status.Text;
                }
            }
        }

        private async Task WriteAndCheck(Row[] expected,int index,int action)
        {
            try
            {
                var result=await Task.Run(()=>write(expected,index,action));
                if (!IsDisposed) rows=result;
            }
            catch (Exception ex) { if (!IsDisposed) ShowError(ex); }
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            base.OnFormClosing(e);
            if (writing) e.Cancel=true;
        }

        protected override bool ProcessCmdKey(ref Message msg,Keys keyData)
        {
            if (keyData!=Keys.Escape) return base.ProcessCmdKey(ref msg,keyData);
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
