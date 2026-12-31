using System;
using System.Drawing;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace BarracudaOverlay
{
    internal sealed class BasiliskSlotDialog : Form
    {
        internal const int DialogWidth=760, DialogHeight=570;
        private readonly BasiliskProfiles target;
        private readonly BasiliskSnapshot initial;
        private readonly Func<byte,CancellationToken,BasiliskSnapshot> read;
        private readonly CancellationTokenSource cancellation=new CancellationTokenSource();
        private readonly MouseUi ui;
        private readonly MouseButton[] buttons;
        private readonly Label[] counts;
        private readonly BasiliskSlotComparison[] comparisons;
        private readonly Label summary, status;
        private readonly DataGridView table;
        private readonly CheckBox hideEqual;
        private readonly MouseButton backup,layers,choose;
        private int selected;
        internal byte ChosenSlot { get; private set; }
        internal bool InventoryChanged { get; private set; }
        internal bool Reading { get; private set; }

        internal BasiliskSlotDialog(BasiliskProfiles target,BasiliskSnapshot initial,float scale,
            Func<byte,CancellationToken,BasiliskSnapshot> read)
        {
            this.target=target;
            this.initial=initial;
            this.read=read;
            ui=new MouseUi(scale);
            AutoScaleMode=AutoScaleMode.None;
            StartPosition=FormStartPosition.CenterParent;
            FormBorderStyle=FormBorderStyle.None;
            ShowInTaskbar=false;
            BackColor=MouseUi.Page;
            DoubleBuffered=true;
            Text=AccessibleName="Обзор слотов";
            ClientSize=new Size(ui.S(DialogWidth),ui.S(DialogHeight));
            using (var path=NocturneTheme.Rounded(ClientRectangle,ui.S(16))) Region=new Region(path);
            ui.Label(this,Text,20,12,190,34,19,true);
            ui.Label(this,initial.Active==0 ? "Слот неизвестен" : "Активный слот · "+initial.Active,
                216,12,154,34,14,true,initial.Active==0 ? MouseUi.C(0xffcf80) : MouseUi.Green);
            var memory=initial.MacroStorage;
            if (memory!=null)
                ui.Button(this,memory.Summary+"…",371,12,325,34,()=>MessageBox.Show(this,memory.Details,
                    "Память макросов Basilisk",MessageBoxButtons.OK,MessageBoxIcon.Information),MouseStyle.Secondary,false,13);
            else ui.Label(this,"Память макросов · нет данных",371,12,325,34,13,false,MouseUi.Muted,true);
            ui.Button(this,"×",708,13,32,32,Close,MouseStyle.Close,false,21).AccessibleName="Закрыть";
            int n=initial.Slots.Length, width=Math.Min(176,(720+8)/n-8);
            comparisons=new BasiliskSlotComparison[n];
            buttons=new MouseButton[n];
            counts=new Label[n];
            for (int i=0;i<n;i++)
            {
                int index=i, x=20+(width+8)*i;
                byte id=initial.Slots[i];
                buttons[i]=ui.Button(this,"Слот "+id,x,57,width,34,()=>SelectSlot(index),MouseStyle.Segment);
                buttons[i].Enabled=false;
                counts[i]=ui.Label(this,"Ожидание",x,93,width,22,12,false,MouseUi.Muted);
            }
            summary=ui.Label(this,"",20,122,493,29,14,true);
            hideEqual=ui.Put(this,new CheckBox { Text="Скрыть совпадения",Font=ui.Face(),ForeColor=MouseUi.Ink,
                BackColor=MouseUi.Page },545,122,195,29);
            hideEqual.CheckedChanged+=delegate { SelectSlot(selected); };
            table=CreateTable(this,ui,157,298,"Сравнение с черновиком","Параметр","ПК · "+target.Names[target.Selected],"Слот");
            status=ui.Label(this,"",20,461,720,24,13,false,MouseUi.Muted);
            ui.Label(this,"Частота и питание общие.",20,500,180,22,13,false,MouseUi.Muted);
            ui.Label(this,"≠  Различие с черновиком",20,522,180,22,13,false,MouseUi.Muted);
            layers=ui.Button(this,"Слои кнопок…",205,506,141,38,delegate {
                using(var dialog=new BasiliskLayerDialog(ui.Scale,initial.Active,BasiliskCharge.ReadLayers))
                    dialog.ShowDialog(this);
            },MouseStyle.Secondary);
            NocturneHelp.Bind(layers,()=>new HelpTopic("Слои кнопок","Сравнение обычных и дополнительных назначений Hypershift.",
                "Выберите активный слот. Поддерживается комплектный приёмник 00AB/0100.",NocturneIcon.Mouse));
            backup=ui.Button(this,"Копия слотов…",354,506,140,38,
                ()=>BasiliskSlotBackupDialog.Open(this,ui.Scale),MouseStyle.Secondary);
            NocturneHelp.Bind(backup,()=>new HelpTopic("Копия слотов","Сохранение и сравнение всех назначенных слотов.",
                "Подключите комплектный приёмник 2,4 ГГц и дождитесь завершения чтения.",NocturneIcon.Mouse));
            ui.Button(this,"Назад",502,506,82,38,Close,MouseStyle.Secondary);
            choose=ui.Button(this,"",592,506,148,38,delegate {
                if (Reading || InventoryChanged || comparisons[selected]==null) return;
                ChosenSlot=initial.Slots[selected];
                DialogResult=DialogResult.OK;
            },MouseStyle.Primary);
            int current=Array.IndexOf(initial.Slots,initial.Slot);
            ShowCounts(current,initial);
            SelectSlot(current);
            Shown+=delegate { ReadOthers(); };
        }

        internal static DataGridView CreateTable(Form owner,MouseUi ui,int top,int height,string title,
            string key,string first,string second)
        {
            var grid=new DataGridView {
                AccessibleName=title,ReadOnly=true,AllowUserToAddRows=false,
                AllowUserToDeleteRows=false,AllowUserToResizeRows=false,AllowUserToResizeColumns=false,
                RowHeadersVisible=false,BorderStyle=BorderStyle.None,BackgroundColor=MouseUi.Inset,
                GridColor=MouseUi.Line,CellBorderStyle=DataGridViewCellBorderStyle.SingleHorizontal,
                ColumnHeadersBorderStyle=DataGridViewHeaderBorderStyle.None,
                ColumnHeadersHeightSizeMode=DataGridViewColumnHeadersHeightSizeMode.DisableResizing,
                ColumnHeadersHeight=ui.S(35),EnableHeadersVisualStyles=false,
                AutoSizeColumnsMode=DataGridViewAutoSizeColumnsMode.Fill,
                AutoSizeRowsMode=DataGridViewAutoSizeRowsMode.AllCells,
                SelectionMode=DataGridViewSelectionMode.FullRowSelect, MultiSelect=false,
                DefaultCellStyle=new DataGridViewCellStyle { BackColor=MouseUi.Inset,ForeColor=MouseUi.Ink,
                    SelectionBackColor=MouseUi.C(0x283740),SelectionForeColor=MouseUi.Ink,Font=ui.Face(13),
                    WrapMode=DataGridViewTriState.True,Padding=new Padding(ui.S(6),ui.S(4),ui.S(6),ui.S(4)) },
                ColumnHeadersDefaultCellStyle=new DataGridViewCellStyle { BackColor=MouseUi.Card,
                    ForeColor=MouseUi.Ink,Font=ui.Face(13,true),Padding=new Padding(ui.S(6),0,0,0) }
            };
            ui.Put(owner,grid,20,top,720,height);
            grid.Columns.Add("key",key);
            grid.Columns.Add("draft",first);
            grid.Columns.Add("slot",second);
            foreach (DataGridViewColumn c in grid.Columns) c.SortMode=DataGridViewColumnSortMode.NotSortable;
            return grid;
        }

        private void SelectSlot(int index)
        {
            var comparison=comparisons[index];
            if (comparison==null) return;
            selected=index;
            UpdateActions();
            for (int i=0;i<buttons.Length;i++) buttons[i].SetSelected(i==index);
            summary.Text="Различий "+comparison.Differences+"   ·   Совпадений "+comparison.Equal+"   ·   Пропущено "+comparison.Skipped;
            table.SuspendLayout();
            try
            {
                table.Columns[2].HeaderText="Слот "+initial.Slots[index];
                table.Rows.Clear();
                foreach (var row in comparison.Rows)
                {
                    if (hideEqual.Checked && !row.Changed && !row.Skipped) continue;
                    int i=table.Rows.Add((row.Changed ? "≠  " : "")+row.Parameter,row.Draft,
                        row.Skipped ? "Пропуск · "+row.Slot : row.Slot);
                    if (row.Changed || row.Skipped)
                    {
                        var style=table.Rows[i].Cells[2].Style;
                        style.ForeColor=style.SelectionForeColor=row.Skipped ? MouseUi.C(0xffcf80) : MouseUi.Green;
                    }
                }
                table.ClearSelection();
            }
            finally { table.ResumeLayout(); }
        }

        private void UpdateActions()
        {
            choose.Text=choose.AccessibleName="Выбрать слот "+initial.Slots[selected];
            choose.Enabled=!Reading && !InventoryChanged && comparisons[selected]!=null;
            backup.Enabled=choose.Enabled && initial.Link=="2,4 ГГц";
            layers.Enabled=backup.Enabled && initial.Active!=0 && initial.Slots[selected]==initial.Active;
        }

        private void ShowCounts(int index,BasiliskSnapshot snapshot)
        {
            var comparison=comparisons[index]=new BasiliskSlotComparison(target,snapshot);
            counts[index].Text="≠ "+comparison.Differences+"  ·  пропусков "+comparison.Skipped;
            buttons[index].Enabled=true;
        }

        // Every call goes through the same GET-only reader as the parent. Never
        // change the active slot and never combine different inventories.
        private async void ReadOthers()
        {
            if (Reading || IsDisposed) return;
            var token=cancellation.Token;
            Reading=true;
            UpdateActions();
            int failed=0;
            try
            {
                for (int i=0;i<initial.Slots.Length;i++)
                {
                    if (comparisons[i]!=null) continue;
                    byte slot=initial.Slots[i];
                    counts[i].Text="Чтение…";
                    status.Text="Читаем слот "+slot+"… Можно просматривать уже полученные данные.";
                    BasiliskSnapshot snapshot;
                    try { snapshot=await Task.Run(()=>read(slot,token),token); }
                    catch (OperationCanceledException) { return; }
                    catch (Exception)
                    {
                        if (token.IsCancellationRequested) return;
                        counts[i].Text="Нет ответа";
                        counts[i].ForeColor=MouseUi.C(0xffcf80);
                        failed++;
                        continue;
                    }
                    if (token.IsCancellationRequested) return;
                    if (snapshot==null || snapshot.Slot!=slot || snapshot.Active!=initial.Active ||
                        initial.Link!=snapshot.Link || !initial.Slots.SequenceEqual(snapshot.Slots))
                    {
                        InventoryChanged=true;
                        counts[i].Text="Слот изменился";
                        for (int j=i+1;j<counts.Length;j++)
                            if (comparisons[j]==null) counts[j].Text="Не прочитан";
                        status.Text="Состояние мыши изменилось. Вернитесь и повторите чтение.";
                        status.ForeColor=MouseUi.C(0xffcf80);
                        return;
                    }
                    ShowCounts(i,snapshot);
                }
                status.Text=failed==0 ? "Выбранный слот будет прочитан заново. Активный слот мыши не изменится." :
                    "Без ответа · "+failed+". Проверьте подключение и повторите чтение.";
                if (failed!=0) status.ForeColor=MouseUi.C(0xffcf80);
            }
            finally
            {
                Reading=false;
                if (token.IsCancellationRequested) cancellation.Dispose();
                else UpdateActions();
            }
        }

        protected override bool ProcessCmdKey(ref Message msg,Keys key)
        {
            if (key!=Keys.Escape) return base.ProcessCmdKey(ref msg,key);
            Close();
            return true;
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing && !cancellation.IsCancellationRequested)
            {
                cancellation.Cancel();
                if (!Reading) cancellation.Dispose();
                ui.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}
