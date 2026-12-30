using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace BarracudaOverlay
{
    internal sealed class BasiliskImportDialog : Form
    {
        private readonly BasiliskProfiles target;
        private readonly MouseUi ui;
        private readonly CancellationTokenSource cancellation = new CancellationTokenSource();
        private readonly CheckBox[] groups = new CheckBox[6];
        private readonly Bitmap backdrop;
        private BasiliskSnapshot source;
        private MouseButton copy;
        private bool updating;

        internal BasiliskImportDialog(BasiliskProfiles target, Form owner, float scale)
        {
            this.target = target;
            ui = new MouseUi(scale);
            Text = "Из памяти мыши";
            NocturneHelp.Install(this);
            AutoScaleMode = AutoScaleMode.None;
            StartPosition = FormStartPosition.Manual;
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            DoubleBuffered = true;
            BackColor = MouseUi.C(0x0b0e12);
            Bounds = owner.RectangleToScreen(owner.ClientRectangle);
            backdrop = CaptureBackdrop(owner);
            Present(null,null);
            Shown += delegate { ReadSlot(0); };
        }

        private Bitmap CaptureBackdrop(Form owner)
        {
            // Downsample and interpolate the settings window only, without capturing the desktop.
            var result = new Bitmap(Width,Height);
            using (var original = new Bitmap(Width,Height))
            using (var reduced = new Bitmap(Math.Max(1,Width/ui.S(6)),Math.Max(1,Height/ui.S(6))))
            {
                owner.DrawToBitmap(original,owner.ClientRectangle);
                using (var g = Graphics.FromImage(reduced))
                {
                    g.InterpolationMode = InterpolationMode.HighQualityBilinear;
                    g.DrawImage(original,0,0,reduced.Width,reduced.Height);
                }
                using (var g = Graphics.FromImage(result))
                using (var veil = new SolidBrush(Color.FromArgb(187,7,10,14)))
                {
                    g.Clear(MouseUi.Page);
                    g.InterpolationMode = InterpolationMode.HighQualityBilinear;
                    g.DrawImage(reduced,0,0,Width,Height);
                    g.FillRectangle(veil,ClientRectangle);
                }
            }
            return result;
        }

        protected override void OnPaintBackground(PaintEventArgs e)
        {
            if (backdrop != null) e.Graphics.DrawImageUnscaled(backdrop,0,0);
        }
        protected override void OnMouseClick(MouseEventArgs e)
        {
            base.OnMouseClick(e);
            if (e.Button == MouseButtons.Left && (Controls.Count == 0 || !Controls[0].Bounds.Contains(e.Location))) Close();
        }
        protected override bool ProcessCmdKey(ref Message msg, Keys key)
        {
            if (key != Keys.Escape) return base.ProcessCmdKey(ref msg,key);
            Close();
            return true;
        }

        private void Present(BasiliskSnapshot snapshot,string error)
        {
            source = snapshot;
            SuspendLayout();
            try
            {
                while (Controls.Count > 0) Controls[0].Dispose();
                Array.Clear(groups,0,groups.Length);
                copy = null;
                string[] summary = source == null ? null : source.Summary();
                bool compact = Height <= ui.S(755) || summary != null && summary.Count(s => s != null)>4;
                int gap = compact ? 10 : 14;
                int w = Math.Min(456,(int)(Width/ui.Scale)-20), inner = w-42;
                var panel = ui.Put(this,new MousePanel(ui.S(16),MouseUi.Page,MouseUi.C(0x404750)),0,0,w,1);
                int y = 21;
                NocturneHelp.Mark(ui.Label(panel,Text,21,y,inner-40,32,19,true));
                ui.Button(panel,"×",w-53,y,32,32,Close,MouseStyle.Close,false,20).AccessibleName = "Закрыть";
                y += 32+gap;
                y += ui.Note(panel,"Выберите слот в памяти мыши и отметьте, что перенести в профиль «"+
                    BasiliskProfiles.Names[target.Selected]+"» на ПК.",21,y,inner)+gap;
                if (source == null)
                {
                    y += ui.Note(panel,error ?? "Чтение памяти Basilisk V3 Pro…",21,y,inner,
                        error == null ? MouseUi.Muted : MouseUi.C(0xffcf80))+gap;
                    if (error != null)
                    {
                        ui.Button(panel,"Прочитать снова",21,y,inner,36,Retry,MouseStyle.Secondary,false,14).AccessibleName = "Прочитать память заново";
                        y += 36+gap;
                    }
                }
                else
                {
                    ui.Label(panel,"Память мыши",21,y,105,36);
                    if (!String.IsNullOrEmpty(source.Link))
                        ui.Label(panel,source.Link,126,y,inner-275,36,13,false,MouseUi.Muted);
                    var slots = source.Slots.Select(id => "Слот "+id+(id==source.Active ? " · активный" : "")).ToArray();
                    ui.Select(panel,"Память мыши",slots,Array.IndexOf(source.Slots,source.Slot),w-179,y,158,
                        i => QueueRead(source.Slots[i]));
                    y += 36+gap;
                    if (summary.Any(s => s != null))
                    {
                        int groupHeight = AddGroups(panel,summary,y,inner,compact);
                        y += groupHeight+gap;
                    }
                    else y += ui.Note(panel,"Поддержанные настройки не найдены.",21,y,inner,MouseUi.C(0xffcf80))+gap;
                    y += ui.Note(panel,"Копируются только выбранные группы. Частота опроса и питание общие для всех профилей. Неизвестные значения и макросы пропускаются.",21,y,inner)+gap;
                    ui.Button(panel,"Прочитать",21,y,82,36,Retry).AccessibleName = "Прочитать память заново";
                    ui.Button(panel,"Отмена",w-225,y,84,36,Close,MouseStyle.Secondary,false,14);
                    copy = ui.Button(panel,"В черновик",w-131,y,110,36,Copy,MouseStyle.Primary,false,14);
                    NocturneHelp.Bind(copy,() => copy.Enabled ? HelpTopics.Get("Из памяти мыши") :
                        HelpTopics.Locked("В черновик","Нет выбранных параметров для копирования.",
                            "Дождитесь чтения и отметьте нужные группы настроек."));
                    UpdateCopy();
                    y += 36+gap;
                }
                ui.Put(panel,new Panel { BackColor=MouseUi.Line },21,y,inner,1);
                y += compact ? 10 : 13;
                y += ui.Note(panel,"При переносе настройки самой мыши не меняются.",21,y,inner);
                int height = ui.S(y+21);
                int limit = Height-ui.S(16);
                panel.SetBounds((Width-ui.S(w))/2,(Height-Math.Min(limit,height))/2,ui.S(w),Math.Min(limit,height));
                if (height>limit)
                {
                    panel.Width += SystemInformation.VerticalScrollBarWidth;
                    panel.Left = (Width-panel.Width)/2;
                    panel.AutoScroll = true;
                    panel.AutoScrollMinSize = new Size(0,height);
                }
                using (var path = NocturneTheme.Rounded(panel.ClientRectangle,ui.S(16)))
                    panel.Region = new Region(path);
            }
            finally { ResumeLayout(true); }
        }

        private int AddGroups(Control parent,string[] summary,int y,int width,bool compact)
        {
            var list = ui.Put(parent,new MousePanel(ui.S(10),MouseUi.C(0x11151a),Color.Transparent),21,y,width,1);
            int top = 3;
            int count = summary.Count(s => s != null);
            int padding = count>4 ? 3 : compact ? 7 : 10;
            for (int i=0;i<summary.Length;i++)
            {
                if (summary[i]==null) continue;
                string[] parts = summary[i].Split(new[]{"  ·  "},2,StringSplitOptions.None);
                string title = i==0 ? "Чувствительность" : parts[0];
                string description = parts.Length>1 ? parts[1] : "";
                if (i==0)
                {
                    var culture = System.Globalization.CultureInfo.GetCultureInfo("ru-RU");
                    description = String.Join(" / ",source.X.Select((x,index) => x.ToString("N0",culture) +
                        (source.Y[index]==x ? "" : "×"+source.Y[index].ToString("N0",culture))))+" DPI";
                }
                else if (description.Length>0) description = Char.ToUpper(description[0])+description.Substring(1);
                var item = new ImportGroup(ui,title,description,padding,top>3,width-12) { Checked=i<4 };
                groups[i] = item;
                item.CheckedChanged += delegate { UpdateCopy(); };
                ui.Put(list,item,6,top,width-12,item.RowHeight);
                top += item.RowHeight;
            }
            list.Height = ui.S(top+3);
            return top+3;
        }
        private void UpdateCopy()
        {
            if (copy!=null) copy.Enabled = source!=null && groups.Any(c => c!=null && c.Checked);
        }
        private void Copy()
        {
            if (source==null || updating) return;
            source.Merge(target,groups.Select(c => c!=null && c.Checked).ToArray());
            DialogResult = DialogResult.OK;
        }
        private void Retry() { QueueRead(0); }
        private void QueueRead(byte slot)
        {
            BeginInvoke(new Action(delegate { if (!IsDisposed) ReadSlot(slot); }));
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing && !cancellation.IsCancellationRequested)
            {
                cancellation.Cancel();
                if (!updating) cancellation.Dispose();
                if (backdrop!=null) backdrop.Dispose();
                ui.Dispose();
            }
            base.Dispose(disposing);
        }

        private async void ReadSlot(byte slot)
        {
            if (updating) return;
            updating = true;
            Present(null,null);
            var token = cancellation.Token;
            BasiliskSnapshot snapshot = null;
            string error = null;
            try
            {
                snapshot = await Task.Run(() => BasiliskCharge.ReadProfile(slot,token),token);
            }
            catch (OperationCanceledException) { }
            catch (Exception ex) { error = ex.Message; }
            finally
            {
                updating = false;
                if (token.IsCancellationRequested) cancellation.Dispose();
            }
            if (!token.IsCancellationRequested && !IsDisposed) Present(snapshot,error);
        }
    }

    internal sealed class ImportGroup : CheckBox
    {
        private readonly MouseUi ui;
        private readonly string title;
        private readonly string[] lines;
        private readonly bool divider;
        private bool hot;
        internal readonly int RowHeight;

        internal ImportGroup(MouseUi ui,string title,string description,int padding,bool divider,int width)
        {
            this.ui = ui;
            this.title = title;
            this.divider = divider;
            AccessibleName = title+" "+description;
            Cursor = Cursors.Hand;
            AutoSize = false;
            DoubleBuffered = true;
            var rows = new System.Collections.Generic.List<string>();
            string line = "";
            foreach (string word in description.Split(' '))
            {
                if (MouseUi.Measure(line+" "+word,ui.Face(13))>ui.S(width-52))
                {
                    rows.Add(line);
                    line = "";
                }
                line = line.Length==0 ? word : line+" "+word;
            }
            rows.Add(line);
            lines = rows.ToArray();
            RowHeight = 22+18*lines.Length+2*padding+(divider ? 1 : 0);
        }
        protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); hot=true; Invalidate(); }
        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); hot=false; Invalidate(); }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(Parent.BackColor);
            if (divider) using (var pen = new Pen(MouseUi.Line)) g.DrawLine(pen,ui.S(6),0,Width-ui.S(6),0);
            if (hot || Focused && ShowFocusCues)
                MouseUi.Box(g,ClientRectangle,ui.S(8),MouseUi.C(0x292f37),Focused && ShowFocusCues ? MouseUi.Green : Color.Transparent);
            int top = (Height-ui.S(22+18*lines.Length))/2;
            var r = new Rectangle(ui.S(41),top,Width-ui.S(51),ui.S(20));
            MouseUi.TextAt(g,title,ui.Face(),r,MouseUi.Ink);
            r.Y += ui.S(22);
            foreach (string line in lines)
            {
                MouseUi.TextAt(g,line,ui.Face(13),r,MouseUi.Muted);
                r.Y += ui.S(18);
            }
            int y = Height/2;
            MouseUi.Box(g,new Rectangle(ui.S(14),y-ui.S(8),ui.S(16),ui.S(16)),ui.S(2),
                Checked ? MouseUi.Green : MouseUi.Card,Checked ? MouseUi.Green : MouseUi.Muted);
            if (Checked) using (var p = new Pen(MouseUi.C(0x354229),ui.S(2)))
                g.DrawLines(p,new[]{new Point(ui.S(17),y),new Point(ui.S(21),y+ui.S(4)),new Point(ui.S(27),y-ui.S(5))});
        }
    }
}
