using System;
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
        internal sealed class LayerRow
        {
            internal string Button,Normal,Shifted;
            internal byte[] NormalReport,ShiftedReport;
            internal string Receiver;
            internal byte Slot;
            internal int Key;
            internal int ShiftAction;
            internal bool CanEdit,IsModifier,CanToggleModifier;
            internal string Reason;
            internal bool Different;
        }

        internal static LayerRow[] ReadLayers(byte active,CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            return WithReceiver((path,get,unused)=>{
                var rows=CompareLayers(active,get,token);
                foreach (var row in rows) row.Receiver=path;
                return rows;
            });
        }

        // 00AB/0100 returns the last written selector for BOTH layers. Only the request
        // selects the layer. Require one consistent marker on all eight reads per key.
        internal static LayerRow[] CompareLayers(byte active,QuerySetting get,CancellationToken token)
        {
            if (active<1 || active>5) throw new IOException("Активный слот не определён.");
            token.ThrowIfCancellationRequested();
            CheckSlot(get,active);
            var results=new LayerRow[ButtonIds.Length-1];
            for(int key=1;key<ButtonIds.Length;key++)
                results[key-1]=ReadLayerPair(active,key,get,token);
            token.ThrowIfCancellationRequested();
            CheckSlot(get,active);
            DescribeHypershift(results);
            return results;
        }

        private static LayerRow ReadLayerPair(byte active,int key,QuerySetting get,CancellationToken token)
        {
            byte id=ButtonIds[key];
            byte[] normal=null,shifted=null;
            foreach(byte bank in new byte[]{active,0})
            foreach(byte selector in new byte[]{0,1,1,0})
            {
                token.ThrowIfCancellationRequested();
                var reply=get(2,0x8c,10,bank,id,selector);
                if (reply==null || reply.Length!=10 || reply[0]!=bank || reply[1]!=id ||
                    reply[2]>1 || (normal!=null && normal[2]!=reply[2]))
                    throw new IOException("Неполный или неизвестный ответ для кнопки №"+(key+1)+".");
                var previous=selector==0 ? normal : shifted;
                if (previous!=null && !previous.Skip(3).SequenceEqual(reply.Skip(3)))
                    throw new IOException("Назначения в слоте и на мыши различаются или изменились. Прочитайте заново.");
                if (selector==0) normal=(byte[])reply.Clone();
                else shifted=(byte[])reply.Clone();
            }
            return new LayerRow {
                NormalReport=normal,ShiftedReport=shifted,Slot=active,Key=key,
                Button="№"+(key+1)+"  "+BasiliskProfile.Buttons[key],
                Normal=DescribeLayer(normal), Shifted=DescribeLayer(shifted),
                Different=!normal.SequenceEqual(shifted)
            };
        }

        internal static string DescribeLayer(byte[] data)
        {
            if (IsShiftModifier(data)) return "Модификатор Hypershift";
            int id=DecodeAction(data);
            if (id>=0) return BasiliskActions.Name(id);
            int macro=MacroLinkId(data);
            if (macro>0) return "Макрос №"+macro+" · "+MacroPlaybackLabel(data);
            return "Не распознано · "+BitConverter.ToString(data,3);
        }
    }

    internal sealed class BasiliskLayerDialog : Form
    {
        private readonly MouseUi ui;
        private readonly CancellationTokenSource stop=new CancellationTokenSource();
        private readonly DataGridView table;
        private readonly Label summary;
        private readonly CheckBox differences;
        private BasiliskCharge.LayerRow[] result;

        internal BasiliskLayerDialog(float scale,byte slot,Func<byte,CancellationToken,BasiliskCharge.LayerRow[]> read)
        {
            ui=new MouseUi(scale);
            AutoScaleMode=AutoScaleMode.None;
            StartPosition=FormStartPosition.CenterParent;
            FormBorderStyle=FormBorderStyle.None;
            ShowInTaskbar=false;
            BackColor=MouseUi.Page;
            Text=AccessibleName="Слои кнопок · слот "+slot;
            ClientSize=new Size(ui.S(760),ui.S(570));
            using(var path=NocturneTheme.Rounded(ClientRectangle,ui.S(16))) Region=new Region(path);
            ui.Label(this,Text,20,12,470,34,19,true);
            differences=ui.Put(this,new CheckBox { Text="Только различия",Enabled=false,
                Font=ui.Face(),ForeColor=MouseUi.Ink,BackColor=MouseUi.Page },554,12,186,34);
            differences.CheckedChanged+=delegate { ShowRows(); };
            summary=ui.Label(this,"Читаем оба слоя и проверяем повторные ответы…",20,53,720,28,14,true,MouseUi.Muted);
            table=BasiliskSlotDialog.CreateTable(this,ui,89,398,"Сравнение слоёв мыши","Кнопка","Обычный слой","Hypershift");
            ui.Note(this,"Только чтение. Левый клик закреплён. Программный слой на ПК и содержимое макросов здесь не показаны.",20,502,550);
            ui.Button(this,"Закрыть",600,505,140,38,Close,MouseStyle.Secondary);
            Shown+=delegate { LoadLayers(slot,read); };
        }

        private async void LoadLayers(byte slot,Func<byte,CancellationToken,BasiliskCharge.LayerRow[]> read)
        {
            var token=stop.Token;
            try
            {
                var rows=await Task.Run(()=>read(slot,token),token);
                if (token.IsCancellationRequested) return;
                result=rows;
                int count=rows.Count(r=>r.Different);
                summary.Text=count==0 ? "Ответы обоих слоёв совпадают. Различий не обнаружено." :
                    "Проверено кнопок и направлений · "+rows.Length+"     Различий · "+count;
                summary.ForeColor=MouseUi.Green;
                differences.Enabled=count>0;
                ShowRows();
            }
            catch(Exception e)
            {
                if (token.IsCancellationRequested) return;
                summary.Text=e.Message;
                summary.ForeColor=MouseUi.C(0xffcf80);
            }
        }

        private void ShowRows()
        {
            if (result==null) return;
            table.Rows.Clear();
            foreach(var row in result)
            {
                if (differences.Checked && !row.Different) continue;
                var index=table.Rows.Add((row.Different ? "≠  " : "")+row.Button,row.Normal,row.Shifted);
                if (row.Different)
                    table.Rows[index].Cells[2].Style.ForeColor=MouseUi.Green;
            }
            table.ClearSelection();
        }

        protected override bool ProcessCmdKey(ref Message msg,Keys key)
        {
            if (key!=Keys.Escape) return base.ProcessCmdKey(ref msg,key);
            Close(); return true;
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing && !IsDisposed) { stop.Cancel(); stop.Dispose(); ui.Dispose(); }
            base.Dispose(disposing);
        }
    }
}
