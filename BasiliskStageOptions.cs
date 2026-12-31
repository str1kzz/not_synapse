using System;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using System.Windows.Forms;

namespace BarracudaOverlay
{
    internal sealed partial class BasiliskProfile
    {
        // Only hidden rows need extra DPI storage. The existing X/Y arrays and
        // Stage always describe the complete table sent to the device.
        [DataContract]
        private sealed class HiddenStage
        {
            [DataMember(IsRequired=true)] internal int Position;
            [DataMember(IsRequired=true)] internal int X;
            [DataMember(IsRequired=true)] internal int Y;
        }

        [DataMember(EmitDefaultValue=false)] private HiddenStage[] HiddenStages;
        [DataMember(EmitDefaultValue=false)] private int[] StageColors;
        private static readonly int[] StagePalette={0xff5454,0x9bfa42,0x6199ff,0x41efef,0xffcf59};

        internal static int[] DefaultStageColors(int count) { return StagePalette.Take(count).ToArray(); }
        internal int StageCount { get { return X.Length+(HiddenStages==null ? 0 : HiddenStages.Length); } }
        internal bool HasHiddenStages { get { return HiddenStages!=null; } }

        internal bool ValidStageOptions()
        {
            if (X==null || StageCount>5) return false;
            if (StageColors!=null && (StageColors.Length!=StageCount || StageColors.Any(c=>c<0 || c>0xffffff)))
                return false;
            if (HiddenStages==null) return true;
            if (HiddenStages.Length==0) return false;
            int last=-1;
            foreach (var row in HiddenStages)
            {
                if (row==null || row.Position<=last || row.Position>=StageCount || !ValidDpi(row.X) || !ValidDpi(row.Y))
                    return false;
                last=row.Position;
            }
            return true;
        }

        internal void ClearStageOptions()
        {
            HiddenStages=null;
            StageColors=null;
            rememberedY=null;
            hiddenSelection=null;
        }

        private int FullIndex(int index)
        {
            if (index<0 || index>=X.Length) throw new ArgumentOutOfRangeException("index");
            if (HiddenStages!=null)
                foreach (var row in HiddenStages)
                    if (row.Position<=index) index++;
            return index;
        }

        internal int StageColor(int index) { return (StageColors ?? StagePalette)[FullIndex(index)]; }

        internal void SwapStageColors(int first,int second)
        {
            int a=FullIndex(first), b=FullIndex(second);
            var colors=StageColors ?? DefaultStageColors(StageCount);
            if (rememberedY!=null && rememberedY.Length==StageCount)
            {
                int y=rememberedY[a]; rememberedY[a]=rememberedY[b]; rememberedY[b]=y;
            }
            int color=colors[a];
            colors[a]=colors[b];
            colors[b]=color;
            StageColors=colors.SequenceEqual(StagePalette.Take(StageCount)) ? null : colors;
        }

        internal void SetStageOptions(int[] x,int[] y,int[] colors,bool[] visible,int active)
        {
            if (x==null || x.Length<1 || x.Length>5 || y==null || y.Length!=x.Length ||
                visible==null || visible.Length!=x.Length || !visible.Any(v=>v) || active<0 || active>=x.Length ||
                !x.All(ValidDpi) || !y.All(ValidDpi) || (colors!=null &&
                (colors.Length!=x.Length || colors.Any(c=>c<0 || c>0xffffff))))
                throw new InvalidDataException("Проверьте значения, цвета и видимость ступеней DPI.");
            var shown=Enumerable.Range(0,x.Length).Where(i=>visible[i]).ToArray();
            var hidden=Enumerable.Range(0,x.Length).Where(i=>!visible[i])
                .Select(i=>new HiddenStage {Position=i,X=x[i],Y=y[i]}).ToArray();
            X=shown.Select(i=>x[i]).ToArray();
            Y=shown.Select(i=>y[i]).ToArray();
            SelectStage(Math.Min(shown.Count(i=>i<active),shown.Length-1));
            Split=Split || !X.SequenceEqual(Y);
            HiddenStages=hidden.Length==0 ? null : hidden;
            StageColors=colors==null || colors.SequenceEqual(StagePalette.Take(x.Length)) ? null : (int[])colors.Clone();
        }

        internal sealed class StageDraft
        {
            internal readonly int[] X,Y,Colors;
            internal readonly bool[] Visible;
            internal int Active;

            internal StageDraft(BasiliskProfile p)
            {
                int n=p.StageCount;
                X=new int[n];
                Y=new int[n];
                Colors=p.StageColors==null ? DefaultStageColors(n) : (int[])p.StageColors.Clone();
                Visible=new bool[n];
                Active=p.FullIndex(p.Stage);
                for (int i=0;i<p.X.Length;i++)
                {
                    int full=p.FullIndex(i);
                    X[full]=p.X[i];
                    Y[full]=p.Y[i];
                    Visible[full]=true;
                }
                if (p.HiddenStages!=null)
                    foreach (var row in p.HiddenStages)
                    {
                        X[row.Position]=row.X;
                        Y[row.Position]=row.Y;
                    }
            }

            internal void Apply(BasiliskProfile p) { p.SetStageOptions(X,Y,Colors,Visible,Active); }
        }

        // Keep reversible choices for the lifetime of the draft, outside the device table.
        private int[] rememberedY;
        private int? hiddenSelection;
        private bool resumeSmart;

        internal void SelectStage(int index)
        {
            hiddenSelection=null;
            Stage=index;
        }

        internal void SetSplit(bool split)
        {
            if (Split==split) return;
            var draft=new StageDraft(this);
            if (!split)
            {
                rememberedY=(int[])draft.Y.Clone();
                Array.Copy(draft.X,draft.Y,draft.X.Length);
            }
            else if (rememberedY!=null)
                Array.Copy(rememberedY,draft.Y,Math.Min(rememberedY.Length,draft.Y.Length));
            Split=split;
            draft.Apply(this);
        }

        internal void SetSpin(bool free)
        {
            if (FreeSpin==free) return;
            if (free) { resumeSmart=Smart; Smart=false; }
            else Smart=resumeSmart;
            FreeSpin=free;
        }

        internal void ShowStageCount(int count)
        {
            if (count<1 || count>5) throw new ArgumentOutOfRangeException("count");
            var draft=new StageDraft(this);
            int preferred=hiddenSelection ?? draft.Active;
            if (preferred<draft.X.Length) draft.Active=preferred;
            for (int i=0;i<draft.Visible.Length;i++) draft.Visible[i]=i<count;
            draft.Apply(this);
            if (count>draft.X.Length) ResizeStages(count);
            hiddenSelection=preferred>=count && preferred<StageCount ? (int?)preferred : null;
        }

        internal void ToggleSolo()
        {
            var draft=new StageDraft(this);
            bool restore=X.Length==1;
            for (int i=0;i<draft.Visible.Length;i++) draft.Visible[i]=restore || i==draft.Active;
            draft.Apply(this);
        }
    }

    internal sealed class BasiliskStageDialog : Form
    {
        private readonly MouseUi ui;
        private readonly BasiliskProfile.StageDraft draft;
        private readonly MouseButton[] choices;
        private readonly MouseSwitch[] toggles;

        internal static bool Edit(Control source,BasiliskProfile profile,float scale)
        {
            var screen=Screen.FromControl(source).WorkingArea;
            scale=Math.Min(scale,Math.Min((screen.Width-16)/470f,(screen.Height-16)/444f));
            using (var dialog=new BasiliskStageDialog(profile,scale))
            {
                if (dialog.ShowDialog(source.FindForm())!=DialogResult.OK) return false;
                dialog.draft.Apply(profile);
                return true;
            }
        }

        internal BasiliskStageDialog(BasiliskProfile profile,float scale)
        {
            ui=new MouseUi(scale);
            draft=new BasiliskProfile.StageDraft(profile);
            int count=draft.X.Length;
            choices=new MouseButton[count];
            toggles=new MouseSwitch[count];
            AutoScaleMode=AutoScaleMode.None;
            FormBorderStyle=FormBorderStyle.None;
            StartPosition=FormStartPosition.CenterParent;
            ShowInTaskbar=false;
            BackColor=MouseUi.Page;
            DoubleBuffered=true;
            Text=AccessibleName="Ступени DPI";
            NocturneHelp.Install(this);
            int bottom=94+count*44;
            ClientSize=new Size(ui.S(470),ui.S(bottom+130));
            using (var path=NocturneTheme.Rounded(ClientRectangle,ui.S(16))) Region=new Region(path);
            ui.Label(this,Text,20,13,340,32,20,true);
            ui.Button(this,"×",418,13,32,32,Close,MouseStyle.Close,false,21).AccessibleName="Закрыть";
            ui.Label(this,"Цвет",20,55,60,25,13,true,MouseUi.Muted);
            ui.Label(this,"Чувствительность",93,55,142,25,13,true,MouseUi.Muted);
            ui.Label(this,"Включена",249,55,85,25,13,true,MouseUi.Muted);
            ui.Label(this,"Активная",364,55,85,25,13,true,MouseUi.Muted);
            for (int i=0;i<count;i++) AddRow(i,85+i*44);
            RefreshRows();
            ui.Note(this,"Цвета сохраняются на ПК. В мышь записываются только включённые ступени после подтверждения сохранения.",20,bottom,430);
            ui.Button(this,"Отмена",178,bottom+70,116,38,Close,MouseStyle.Secondary);
            ui.Button(this,"В черновик",304,bottom+70,146,38,()=>DialogResult=DialogResult.OK,MouseStyle.Primary);
        }

        private void AddRow(int i,int y)
        {
            string label="Ступень "+(i+1);
            MouseButton color=null;
            color=ui.Button(this,"",20,y,48,34,delegate
            {
                int? rgb=NocturneColorDialog.Pick(this,draft.Colors[i]);
                if (!rgb.HasValue) return;
                draft.Colors[i]=color.Value=rgb.Value;
                color.Invalidate();
            },MouseStyle.Picker);
            color.Value=draft.Colors[i];
            color.AccessibleName=label+" · цвет";
            NocturneHelp.Bind(color,"Выбор цвета");
            string dpi=draft.X[i]+(draft.X[i]==draft.Y[i] ? "" : " × "+draft.Y[i]);
            ui.Label(this,dpi,93,y,146,34,15,true);
            var toggle=new MouseSwitch(ui) { Checked=draft.Visible[i],AccessibleName=label+" · включена" };
            toggles[i]=ui.Put(this,toggle,264,y,33,34);
            NocturneHelp.Bind(toggle,()=>new HelpTopic("Включить ступень",
                "Выключенная ступень останется в профиле на ПК.","Оставьте включённой хотя бы одну ступень.",NocturneIcon.Mouse));
            toggle.CheckedChanged+=delegate
            {
                draft.Visible[i]=toggle.Checked;
                if (!toggle.Checked && draft.Active==i)
                {
                    int next=Array.FindIndex(draft.Visible,i,v=>v);
                    draft.Active=next<0 ? Array.FindLastIndex(draft.Visible,v=>v) : next;
                }
                RefreshRows();
            };
            choices[i]=ui.Button(this,"",340,y,110,34,()=>{ draft.Active=i; RefreshRows(); },MouseStyle.Assignment);
            choices[i].AccessibleName=label+" · сделать активной";
            NocturneHelp.Bind(choices[i],"Ступени DPI");
        }

        private void RefreshRows()
        {
            int count=draft.Visible.Count(v=>v);
            for(int i=0;i<choices.Length;i++)
            {
                toggles[i].Enabled=!draft.Visible[i] || count>1;
                choices[i].Enabled=draft.Visible[i];
                choices[i].SetSelected(draft.Active==i);
                choices[i].Text=draft.Active==i ? "Активна" : draft.Visible[i] ? "Выбрать" : "Выключена";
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
            base.Dispose(disposing);
            if (disposing) ui.Dispose();
        }
    }
}
