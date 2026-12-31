using System;
using System.Drawing;
using System.Windows.Forms;

namespace BarracudaOverlay
{
    internal sealed class BasiliskWritePreviewDialog : Form
    {
        private readonly MouseUi ui;

        internal BasiliskWritePreviewDialog(BasiliskCharge.WritePreview preview,float scale)
        {
            ui=new MouseUi(scale);
            AutoScaleMode=AutoScaleMode.None;
            FormBorderStyle=FormBorderStyle.None;
            StartPosition=FormStartPosition.CenterParent;
            ShowInTaskbar=false;
            DoubleBuffered=true;
            BackColor=MouseUi.Page;
            Text=AccessibleName="Проверка изменений";
            ui.Label(this,Text,22,12,470,34,19,true);
            ui.Label(this,"Слот "+preview.Slot,500,12,156,34,15,true,MouseUi.Green,true);
            ui.Label(this,preview.Title,22,47,634,24,14,true);
            var table=ui.Put(this,new MousePanel(ui.S(10),MouseUi.Card,MouseUi.Line),
                20,83,640,46+preview.Changes.Count*31);
            ui.Label(table,"Параметр",14,7,160,29,13,true,MouseUi.Muted);
            ui.Label(table,"Сейчас",180,7,215,29,13,true,MouseUi.Muted);
            ui.Label(table,"После записи",408,7,218,29,13,true,MouseUi.Green);
            int y=37;
            foreach (var row in preview.Changes)
            {
                ui.Put(table,new Panel { BackColor=MouseUi.Line },14,y,612,1);
                ui.Label(table,row.Label,14,y+1,160,30,13);
                ui.Label(table,row.Before,180,y+1,215,30,13,false,MouseUi.Muted);
                ui.Label(table,row.After,408,y+1,218,30,13,true);
                y+=31;
            }
            y+=104;
            y+=ui.Note(this,preview.Note,22,y,636)+16;
            var cancel=ui.Button(this,"Отмена",338,y,130,38,()=>DialogResult=DialogResult.Cancel,MouseStyle.Secondary);
            CancelButton=cancel;
            ActiveControl=cancel;
            ui.Button(this,"Записать в мышь",478,y,182,38,()=>DialogResult=DialogResult.OK,
                MouseStyle.Primary).Enabled=preview.Changes.Count>0;
            ClientSize=new Size(ui.S(680),ui.S(y+58));
            using (var path=NocturneTheme.Rounded(ClientRectangle,ui.S(16))) Region=new Region(path);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            MouseUi.Box(e.Graphics,ClientRectangle,ui.S(16),Color.Transparent,MouseUi.C(0x454e59));
        }

        protected override void Dispose(bool disposing)
        {
            base.Dispose(disposing);
            if (disposing) ui.Dispose();
        }
    }
}
