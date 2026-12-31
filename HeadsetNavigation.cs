using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;

namespace BarracudaOverlay
{
    internal interface IHeadsetPageGuard
    {
        bool CanLeave();
    }

    internal sealed partial class BatteryOverlay
    {
        private readonly HeadsetSessionHistory headsetSession = new HeadsetSessionHistory();

        private Panel CreateHeadsetPanel(int route, Func<int,int> scale)
        {
            switch(route)
            {
                case 0:
                case 1:
                case 10: return CreateSoundPage(route,scale);
                case 2:
                case 4: return CreateTuningPage(route,scale);
                case 8:
                case 9: return CreateManagementPage(route,scale);
                default: throw new ArgumentOutOfRangeException("route");
            }
        }
    }

    // Only the overlay's existing UI-thread readings are observed. No polling, logs or files.
    internal sealed class HeadsetSessionHistory
    {
        internal sealed class Entry
        {
            internal DateTime Time;
            internal string Charge, State;
            internal bool Charging;
            public override string ToString() { return Time.ToString("dd.MM   HH:mm:ss")+"   "+Charge+"   "+State; }
        }

        internal const int Limit = 100;
        private readonly List<Entry> rows = new List<Entry>();
        private BatteryStatus previous;
        internal event Action Changed;

        internal Entry[] Snapshot() { return rows.ToArray(); }

        internal void Observe(BatteryStatus reading, DateTime now)
        {
            if (previous != null && previous.Percent == reading.Percent && previous.Charging == reading.Charging &&
                previous.Link == reading.Link && previous.IsLastKnown == reading.IsLastKnown &&
                previous.ChargingKnown==reading.ChargingKnown) return;

            previous = reading;
            string state = reading.Link == HeadsetLink.Disconnected ? "Нет связи" :
                reading.IsLastKnown ? "Последнее показание" :
                !reading.Percent.HasValue ? "Нет показания" :
                reading.ChargingKnown && reading.Charging ? "Зарядка" : "Уровень заряда";
            string charge = reading.Percent.HasValue && reading.Link != HeadsetLink.Disconnected ?
                reading.Percent.Value + "%" : "—";

            rows.Insert(0,new Entry {Time=now,Charge=charge,State=state,Charging=reading.ChargingKnown && reading.Charging && !reading.IsLastKnown});
            if (rows.Count > Limit) rows.RemoveAt(Limit);
            if (Changed != null) Changed();
        }
    }

    internal sealed class HeadsetSessionPage : Panel
    {
        private readonly HeadsetSessionHistory history;
        private readonly MouseUi ui;
        private readonly Label heading,summary,date,percent,state;
        private readonly Control stats,card;
        private readonly ListBox rows;

        internal HeadsetSessionPage(HeadsetSessionHistory history, Func<int,int> scale, Action openStats)
        {
            this.history=history;
            ui=new MouseUi(scale(100)/100f);
            BackColor=MouseUi.Page;
            AccessibleName="История заряда";
            heading=ui.Label(this,AccessibleName,0,0,1,1,26,true);
            summary=ui.Label(this,"",0,0,1,1,14,false,MouseUi.Muted);
            stats=ui.Button(this,"Прогноз и статистика",0,0,1,1,openStats,MouseStyle.Secondary);
            card=ui.Put(this,new MousePanel(ui.S(14),MouseUi.Card,MouseUi.Line),0,0,1,1);
            date=ui.Label(card,"Дата и время",0,0,1,1,13,true,MouseUi.Muted);
            percent=ui.Label(card,"Заряд",0,0,1,1,13,true,MouseUi.Muted);
            state=ui.Label(card,"Событие",0,0,1,1,13,true,MouseUi.Muted);
            rows=new HeadsetListBox {AccessibleName=AccessibleName, DrawMode=DrawMode.OwnerDrawFixed,
                ItemHeight=ui.S(40), Font=ui.Face(14), BackColor=MouseUi.Card,
                BorderStyle=BorderStyle.None, IntegralHeight=false };
            rows.DrawItem+=PaintEntry;
            card.Controls.Add(rows);
            history.Changed+=RefreshRows;
            RefreshRows();
            SizeChanged+=delegate {Arrange();};
            Arrange();
        }

        private int ChargeX {get {return Math.Min(ui.S(260),Math.Max(ui.S(117),card.Width/3));}}
        private int EventX {get {return ChargeX+Math.Min(ui.S(183),Math.Max(ui.S(60),card.Width/6));}}
        private void Arrange()
        {
            int w=Math.Min(ui.S(1150),Math.Max(1,Width-ui.S(48))), x=(Width-w)/2;
            bool narrow=w<ui.S(550);
            heading.SetBounds(x,ui.S(15),w,ui.S(37));
            summary.SetBounds(x,ui.S(55),w,ui.S(25));
            stats.SetBounds(narrow?x:x+w-ui.S(184),ui.S(narrow?90:18),ui.S(184),ui.S(36));
            int top=ui.S(narrow?144:99);
            card.SetBounds(x,top,w,Math.Max(ui.S(100),Height-top-ui.S(20)));
            int pad=ui.S(15);
            date.SetBounds(pad,ui.S(10),ChargeX,ui.S(23));
            percent.SetBounds(pad+ChargeX,ui.S(10),EventX-ChargeX,ui.S(23));
            state.SetBounds(pad+EventX,ui.S(10),Math.Max(1,w-2*pad-EventX),ui.S(23));
            rows.SetBounds(pad,ui.S(42),Math.Max(1,w-pad*2),card.Height-ui.S(54));
            rows.Invalidate();
        }

        private void PaintEntry(object sender,DrawItemEventArgs e)
        {
            if(e.Index<0 || e.Index>=rows.Items.Count) return;
            var entry=rows.Items[e.Index] as HeadsetSessionHistory.Entry;
            var b=e.Bounds;
            bool selected=(e.State&DrawItemState.Selected)!=0;
            using(var fill=new SolidBrush(selected?MouseUi.C(0x303a42):MouseUi.Card))
                e.Graphics.FillRectangle(fill,b);
            using(var edge=new Pen(MouseUi.Line)) e.Graphics.DrawLine(edge,0,b.Top,b.Right,b.Top);
            if(entry==null)
            {
                MouseUi.TextAt(e.Graphics,rows.Items[e.Index].ToString(),ui.Face(14),b,MouseUi.Muted);
                return;
            }
            MouseUi.TextAt(e.Graphics,entry.Time.ToString("dd.MM   HH:mm:ss"),ui.Face(13),
                new Rectangle(0,b.Y,ChargeX,b.Height),MouseUi.Muted);
            MouseUi.TextAt(e.Graphics,entry.Charge,ui.Face(14,true),
                new Rectangle(ChargeX,b.Y,EventX-ChargeX,b.Height),entry.Charging?MouseUi.Green:MouseUi.Ink);
            MouseUi.TextAt(e.Graphics,entry.State,ui.Face(14),new Rectangle(EventX,b.Y,b.Width-EventX,b.Height),
                entry.Charging?MouseUi.Green:MouseUi.Ink,TextFormatFlags.EndEllipsis);
        }

        private void RefreshRows()
        {
            int top = rows.TopIndex, selected=rows.SelectedIndex;
            var entries = history.Snapshot();
            summary.Text="За этот сеанс   ·   "+entries.Length+" из "+HeadsetSessionHistory.Limit+" последних изменений";
            rows.BeginUpdate();
            try
            {
                rows.Items.Clear();
                if (entries.Length == 0) rows.Items.Add("Ожидаем первое показание гарнитуры.");
                else rows.Items.AddRange(entries);
                if(selected>=0 && selected+1<rows.Items.Count) rows.SelectedIndex=selected+1;
                rows.TopIndex=top>0 ? Math.Min(top+1,rows.Items.Count-1) : 0;
            }
            finally { rows.EndUpdate(); }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) history.Changed -= RefreshRows;
            base.Dispose(disposing);
            if(disposing) ui.Dispose();
        }
    }

    internal sealed class HeadsetListBox : ListBox
    {
        [System.Runtime.InteropServices.DllImport("uxtheme.dll",CharSet=System.Runtime.InteropServices.CharSet.Unicode)]
        private static extern int SetWindowTheme(IntPtr window,string app,string id);

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            SetWindowTheme(Handle,"DarkMode_Explorer",null);
        }
    }
}
