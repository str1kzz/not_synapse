using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;

namespace BarracudaOverlay
{
    internal sealed class MouseDraftDialog : Form
    {
        private readonly MouseUi ui;
        internal int RestoreIndex=-1;

        internal MouseDraftDialog(List<string[]> changes,float scale,List<Action> restore=null,
            bool local=true,bool hardware=false,string detail=null,string message=null)
        {
            var screen=Screen.FromPoint(Cursor.Position).WorkingArea;
            scale=Math.Min(scale,Math.Min((screen.Width-24)/670f,(screen.Height-32)/480f));
            ui=new MouseUi(scale);
            AutoScaleMode=AutoScaleMode.None;
            StartPosition=FormStartPosition.CenterParent;
            FormBorderStyle=FormBorderStyle.None;
            ShowInTaskbar=false;
            BackColor=MouseUi.Page;
            Text=AccessibleName="Проверка изменений";
            int w=Math.Min(820,(int)(Screen.FromPoint(Cursor.Position).WorkingArea.Width/scale)-24);
            int h=Math.Min(Math.Min(640,Math.Max(370,292+changes.Count*39)),(int)(screen.Height/scale)-32);
            ClientSize=new Size(ui.S(w),ui.S(h));
            using(var path=NocturneTheme.Rounded(ClientRectangle,ui.S(16))) Region=new Region(path);
            ui.Label(this,Text,20,13,w-40,32,19,true);
            ui.Note(this,detail ?? "Изменения локального профиля.",20,49,w-40);
            var view=new DataGridView {
                BackgroundColor=MouseUi.Page,BorderStyle=BorderStyle.None,ReadOnly=true,
                AllowUserToAddRows=false,AllowUserToDeleteRows=false,AllowUserToResizeRows=false,
                AutoSizeColumnsMode=DataGridViewAutoSizeColumnsMode.Fill,
                AutoSizeRowsMode=DataGridViewAutoSizeRowsMode.AllCells,
                RowHeadersVisible=false,GridColor=MouseUi.Line,
                ColumnHeadersHeight=ui.S(38),ColumnHeadersHeightSizeMode=DataGridViewColumnHeadersHeightSizeMode.DisableResizing,
                EnableHeadersVisualStyles=false,SelectionMode=DataGridViewSelectionMode.FullRowSelect,
                MultiSelect=false,AccessibleName="Место записи и изменения",Font=ui.Face(14,false)
            };
            view.ColumnHeadersBorderStyle=DataGridViewHeaderBorderStyle.None;
            view.CellBorderStyle=DataGridViewCellBorderStyle.SingleHorizontal;
            view.ColumnHeadersDefaultCellStyle.BackColor=MouseUi.Inset;
            view.ColumnHeadersDefaultCellStyle.ForeColor=MouseUi.Muted;
            view.ColumnHeadersDefaultCellStyle.SelectionBackColor=MouseUi.Inset;
            view.DefaultCellStyle.BackColor=MouseUi.Card;
            view.DefaultCellStyle.ForeColor=MouseUi.Ink;
            view.DefaultCellStyle.SelectionBackColor=Color.FromArgb(46,57,65);
            view.DefaultCellStyle.SelectionForeColor=MouseUi.Ink;
            view.DefaultCellStyle.WrapMode=DataGridViewTriState.True;
            view.DefaultCellStyle.Padding=new Padding(ui.S(6));
            foreach(string header in new[]{"Где","Параметр","Сейчас","После"})
                view.Columns.Add(new DataGridViewTextBoxColumn { HeaderText=header,SortMode=DataGridViewColumnSortMode.NotSortable });
            view.Columns[3].DefaultCellStyle.ForeColor=MouseUi.Green;
            view.Columns[3].DefaultCellStyle.SelectionForeColor=MouseUi.Green;
            ui.Put(this,view,20,98,w-40,h-234);
            foreach(string[] row in changes)
            {
                int index=view.Rows.Add(row);
                view.Rows[index].Cells[0].Style.ForeColor=row[0].StartsWith("ПК · ") ? MouseUi.Muted : MouseUi.C(0x86dcd2);
            }
            ui.Note(this,message ?? "Сохранение также применит остальные изменения настроек приложения.",20,h-128,w-40);
            var back=ui.Button(this,"Назад",20,h-54,89,36,()=>DialogResult=DialogResult.Cancel,MouseStyle.Secondary);
            if(restore!=null && restore.Exists(a=>a!=null))
            {
                var revert=ui.Button(this,"Отменить правку",119,h-54,146,36,delegate {
                    if(view.CurrentRow==null) return;
                    RestoreIndex=view.CurrentRow.Index;
                    if(RestoreIndex<restore.Count && restore[RestoreIndex]!=null) DialogResult=DialogResult.Retry;
                },MouseStyle.Secondary);
                Action update=delegate {
                    int i=view.CurrentRow==null ? -1 : view.CurrentRow.Index;
                    revert.Enabled=i>=0 && i<restore.Count && restore[i]!=null;
                };
                view.SelectionChanged+=delegate{update();};
                view.CurrentCellChanged+=delegate{update();};
                Shown+=delegate{update();};
                update();
            }
            if(hardware && local)
                ui.Button(this,"Только на ПК",w-362,h-54,128,36,()=>DialogResult=DialogResult.Ignore,MouseStyle.Secondary);
            if(local || hardware)
                ui.Button(this,hardware ? (local ? "Сохранить и применить" : "Применить к мыши") : "Сохранить на ПК",
                    w-224,h-54,204,36,()=>DialogResult=DialogResult.OK,MouseStyle.Primary);
            CancelButton=back; ActiveControl=back;
        }
        internal static bool SelectOperations(Form owner,float scale,List<MouseOperation> choices)
        {
            var screen=Screen.FromControl(owner).WorkingArea;
            scale=Math.Min(scale,Math.Min((screen.Width-24)/560f,(screen.Height-32)/480f));
            using(var face=new MouseUi(scale))
            using(var box=new Form {
                AutoScaleMode=AutoScaleMode.None,FormBorderStyle=FormBorderStyle.None,
                ShowInTaskbar=false,StartPosition=FormStartPosition.CenterParent,
                ClientSize=new Size(face.S(560),face.S(480)),BackColor=MouseUi.Card,
                Text="Сравнить с мышью" })
            {
                using(var path=NocturneTheme.Rounded(box.ClientRectangle,face.S(16))) box.Region=new Region(path);
                face.Label(box,"Что сравнить с активным слотом?",20,14,520,34,19,true);
                face.Note(box,"Выберите параметры сохранённого профиля. Перед записью появится список отличий. Левый клик закреплён.",20,55,520);
                var list=face.Put(box,new CheckedListBox { BorderStyle=BorderStyle.None,IntegralHeight=false,
                    CheckOnClick=true,BackColor=MouseUi.Page,ForeColor=MouseUi.Ink,Font=face.Face(15),
                    AccessibleName="Параметры для сверки" },20,115,520,295);
                foreach(var op in choices)
                    list.Items.Add(op.Title+(op.Section==MouseSection.Power ? " · вся мышь" :
                        op.Section==MouseSection.Sensor ? " · включая общую частоту опроса" : ""));
                var back=face.Button(box,"Назад",20,425,114,36,()=>box.DialogResult=DialogResult.Cancel,MouseStyle.Secondary);
                var next=face.Button(box,"Сравнить",378,425,162,36,()=>box.DialogResult=DialogResult.OK,MouseStyle.Primary);
                next.Enabled=false;
                list.ItemCheck+=delegate(object sender,ItemCheckEventArgs e) {
                    next.Enabled=e.NewValue==CheckState.Checked || list.CheckedIndices.Count>1;
                };
                box.CancelButton=back;box.ActiveControl=list;
                if(box.ShowDialog(owner)!=DialogResult.OK) return false;
                for(int i=choices.Count-1;i>=0;i--)
                    if(!list.GetItemChecked(i)) choices.RemoveAt(i);
                return choices.Count>0;
            }
        }

        internal static DialogResult ConfirmExit(Form owner,float scale)
        {
            scale=Math.Min(scale,(Screen.FromControl(owner).WorkingArea.Width-24)/540f);
            using(var face=new MouseUi(scale))
            using(var box=new Form {
                AutoScaleMode=AutoScaleMode.None,FormBorderStyle=FormBorderStyle.None,
                ShowInTaskbar=false,StartPosition=FormStartPosition.CenterParent,
                ClientSize=new Size(face.S(540),face.S(186)),BackColor=MouseUi.Card,
                Text="Несохранённые изменения" })
            {
                using(var path=NocturneTheme.Rounded(box.ClientRectangle,face.S(16))) box.Region=new Region(path);
                face.Label(box,"Сохранить изменения перед выходом?",20,14,500,35,19,true);
                face.Note(box,"Можно вернуться к редактированию или закрыть настройки без сохранения. Уже выполненные операции с мышью сохранятся.",20,59,500);
                var back=face.Button(box,"Вернуться",20,128,112,38,()=>box.DialogResult=DialogResult.Cancel,MouseStyle.Secondary);
                face.Button(box,"Не сохранять",142,128,140,38,()=>box.DialogResult=DialogResult.No,MouseStyle.Secondary);
                face.Button(box,"Проверить и сохранить",292,128,228,38,()=>box.DialogResult=DialogResult.Yes,MouseStyle.Primary);
                box.CancelButton=back;box.ActiveControl=back;
                return box.ShowDialog(owner);
            }
        }

        protected override void Dispose(bool disposing)
        {
            base.Dispose(disposing);
            if(disposing)ui.Dispose();
        }
    }
}
