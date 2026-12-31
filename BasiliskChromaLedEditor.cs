using System;
using System.Linq;
using System.Windows.Forms;

namespace BarracudaOverlay
{
    // Edits only the parent dialog's private copy. The copied color stays in this
    // editor and never replaces the user's Windows clipboard.
    internal sealed class BasiliskChromaLedEditor : Panel
    {
        private const int Rim=BasiliskChromaFrames.LedCount, All=Rim+1;
        private static readonly int[] Groups={All,Rim,BasiliskChromaFrames.WheelLed,BasiliskChromaFrames.LogoLed};
        private readonly BasiliskChromaOptions options;
        private readonly Action<string> redraw;
        private readonly MouseButton[] groups=new MouseButton[Groups.Length];
        private readonly MouseButton[] swatches=new MouseButton[9];
        private readonly MouseButton picker,mixed,copy,paste;
        private readonly MouseSelect choice;
        private int? copied;
        internal string Caption { get; private set; }

        internal BasiliskChromaLedEditor(MouseUi ui,BasiliskChromaOptions options,Action<string> redraw)
        {
            this.options=options;
            this.redraw=redraw;
            if (options.LedColors==null)
                options.LedColors=Enumerable.Repeat(options.Color,BasiliskChromaFrames.LedCount).ToArray();
            BackColor=MouseUi.Page;
            AccessibleName="Цвета светодиодов Basilisk";
            string[] labels={"Все","Контур","Колесо","Логотип"};
            int[] edges={0,59,139,220,313};
            for (int i=0;i<groups.Length;i++)
            {
                int group=Groups[i];
                groups[i]=ui.Button(this,labels[i],edges[i],0,edges[i+1]-edges[i]-6,32,()=>SelectLed(group),MouseStyle.Assignment);
            }
            var names=Enumerable.Range(1,BasiliskChromaFrames.RimCount).Select(n=>"Контур · №"+n)
                .Concat(new[]{"Колесо","Логотип","Весь контур","Все 13 точек"}).ToArray();
            choice=ui.Select(this,"Светодиод или группа",names,All,0,39,165,i=>RefreshSelection());
            picker=ui.Button(this,"",173,39,134,36,Pick,MouseStyle.Picker);
            mixed=ui.Button(this,"Разные цвета…",173,39,134,36,Pick,MouseStyle.Secondary);
            copy=ui.Button(this,"Копировать цвет",0,82,150,32,CopyColor,MouseStyle.Secondary);
            paste=ui.Button(this,"Вставить",157,82,150,32,()=>Apply(copied.Value),MouseStyle.Secondary);
            paste.Enabled=false;
            for (int i=0;i<swatches.Length;i++)
            {
                int rgb=i<NocturneColorDialog.Palette.Length ? NocturneColorDialog.Palette[i] : 0;
                var button=swatches[i]=ui.Button(this,"",i*35,121,27,27,()=>Apply(rgb),MouseStyle.Swatch);
                button.AccessibleName=rgb==0 ? "Погасить выбранные точки" : "#"+rgb.ToString("X6");
                button.Value=rgb;
            }
            RefreshSelection();
        }

        internal void SelectLed(int index)
        {
            choice.SelectedIndex=index;
        }

        internal bool Includes(int led)
        {
            int index=choice.SelectedIndex;
            return index==All || index==led || index==Rim && led<BasiliskChromaFrames.RimCount;
        }

        private void RefreshSelection()
        {
            int index=choice.SelectedIndex;
            for (int i=0;i<groups.Length;i++) groups[i].SetSelected(index==Groups[i]);
            int rgb=options.LedColors[index<Rim ? index : 0];
            bool uniform=true;
            for (int i=0;i<options.LedColors.Length;i++)
                if (Includes(i) && options.LedColors[i]!=rgb) uniform=false;
            picker.Value=rgb;
            picker.AccessibleName="Выбрать цвет · #"+rgb.ToString("X6");
            picker.Visible=copy.Enabled=uniform;
            picker.Invalidate();
            mixed.Visible=!uniform;
            foreach (var swatch in swatches) swatch.SetSelected(uniform && swatch.Value==rgb);
            Caption=uniform ? "Цвет · #"+rgb.ToString("X6") : "Разные цвета";
            redraw(Caption);
        }

        private void Pick()
        {
            var next=NocturneColorDialog.Pick(this,picker.Value);
            if (next.HasValue) Apply(next.Value);
        }

        private void CopyColor()
        {
            copied=picker.Value;
            paste.Enabled=true;
            paste.Text=paste.AccessibleName="Вставить #"+copied.Value.ToString("X6");
        }

        internal void Apply(int rgb)
        {
            if (rgb<0 || rgb>0xffffff) throw new ArgumentOutOfRangeException("rgb");
            for (int i=0;i<options.LedColors.Length;i++)
                if (Includes(i)) options.LedColors[i]=rgb;
            RefreshSelection();
        }
    }
}
