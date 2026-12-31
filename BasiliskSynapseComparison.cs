using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace BarracudaOverlay
{
    // The right side is the result of the actual import on a private copy. Missing
    // source fields receive the new profile's defaults, not the current profile's values.
    internal sealed class BasiliskSynapseComparison
    {
        internal sealed class Row
        {
            internal string Parameter,Before,After,Detail;
            internal bool Changed,Skipped;
        }

        internal readonly List<Row> Rows=new List<Row>();
        internal readonly string BeforeName,AfterName;
        internal readonly int SkippedAssignments;
        internal int Differences { get { return Rows.Count(row=>row.Changed); } }
        internal int Skipped { get { return Rows.Count(row=>row.Skipped); } }

        private void Add(string parameter,string before,string after,string detail="Из файла",bool skipped=false,
            bool? changed=null)
        {
            Rows.Add(new Row { Parameter=parameter, Before=before, After=after, Detail=detail,
                Changed=changed ?? before!=after, Skipped=skipped });
        }

        private static string Stage(BasiliskProfile.StageDraft table,int i)
        {
            if (i>=table.X.Length) return "Нет";
            return table.X[i]+(table.X[i]==table.Y[i] ? "" : " × "+table.Y[i])+
                (table.Visible[i] ? "" : " · скрыта");
        }

        private static string State(bool on) { return on ? "Вкл." : "Выкл."; }
        private static string Minutes(int value) { return value==0 ? "Выкл." : value+" мин"; }
        private static string Wheel(BasiliskProfile p) { return p.FreeSpin ? "Свободный ход" : "С отсечками"; }

        private static string Button(BasiliskProfile profile,int i)
        {
            var local=profile.Local(i);
            if (local==null) return BasiliskActions.Name(profile.Bindings[i]);
            return local.Title+" на ПК · "+BasiliskLocalBinding.Chord(i,local.UsesSingleKey)+
                (local.Shifted==null ? "" : " + слой 2");
        }

        internal BasiliskSynapseComparison(BasiliskProfiles source,BasiliskProfiles next,BasiliskSynapseImport item,
            bool rate,bool idle,int macroKey,bool library,bool assignments=false)
        {
            BeforeName=source.Names[source.Selected];
            AfterName=next.Names[next.Selected];
            var a=source.Current;
            var b=next.Current;
            var old=new BasiliskProfile.StageDraft(a);
            var current=new BasiliskProfile.StageDraft(b);
            for (int i=0;i<Math.Max(old.X.Length,current.X.Length);i++)
                Add("Ступень №"+(i+1)+" · DPI",Stage(old,i),Stage(current,i));
            Add("Активная ступень","№"+(old.Active+1),"№"+(current.Active+1));
            Add("Раздельные оси X/Y",State(a.Split),State(b.Split),"По значениям X и Y");
            if (!old.Colors.SequenceEqual(BasiliskProfile.DefaultStageColors(a.StageCount)))
                Add("Цвета ступеней","Свои","Стандартные","Параметр на ПК",true);

            const string fallback="Стандартное значение · нет подходящих данных";
            string wheel=item.HasWheel ? "Из файла" : fallback;
            Add("Режим колеса",Wheel(a),Wheel(b),wheel,!item.HasWheel);
            Add("Smart-Reel",State(a.Smart),State(b.Smart),wheel,!item.HasWheel);
            Add("Ускорение прокрутки",State(a.Acceleration),State(b.Acceleration),wheel,!item.HasWheel);
            for (int i=0;i<3;i++)
            {
                string zone=BasiliskProfile.Zones[i];
                Add(zone+" · яркость",a.Brightness[i]+"%",b.Brightness[i]+"%",
                    item.DisabledBrightness.HasValue ? "Выключено · в файле "+item.DisabledBrightness+"%" :
                    item.HasBrightness ? "Общая яркость из файла" : fallback,!item.HasBrightness);
                Add(zone+" · цвет","#"+a.Colors[i].ToString("X6"),"#"+b.Colors[i].ToString("X6"),"Стандартный цвет",true);
            }

            const string global="Для всех профилей";
            Add("Частота приёмника",source.Rate+" Гц",next.Rate+" Гц",
                item.Rate==0 ? (item.WirelessRate>0 ? item.WirelessRate+" Гц не поддерживается" : "Нет данных") :
                rate ? global : "Не выбрано · "+item.Rate+" Гц",!rate || item.Rate==0);
            Add("Гашение при простое",Minutes(source.LightsIdleMinutes),Minutes(next.LightsIdleMinutes),
                !item.IdleMinutes.HasValue ? (item.HasIdle ? "Неизвестное правило" : "Нет данных") :
                idle ? global : "Не выбрано · "+Minutes(item.IdleMinutes.Value),!idle || !item.IdleMinutes.HasValue);
            Add("Таймер сна",Minutes(source.Minutes),Minutes(next.Minutes),"Питание не импортируется",true);
            Add("Порог заряда",source.Threshold+"%",next.Threshold+"%","Питание не импортируется",true);
            if (a.HasApplications)
                Add("Привязки приложений",a.ApplicationPaths.Length.ToString(),"Нет","Не импортируются",true);
            if (a.GameChroma!=null) Add("Эффект игры","Настроен","Нет","Не импортируется",true);

            for (int i=1;i<BasiliskProfile.Buttons.Length;i++)
            {
                var previous=a.Local(i);
                var imported=b.Local(i);
                bool changed=a.Bindings[i]!=b.Bindings[i] || (previous==null)!=(imported==null) ||
                    (previous!=null && imported!=null && (previous.Kind!=imported.Kind ||
                        previous.Value!=imported.Value || previous.Repeat!=imported.Repeat ||
                        previous.Shifted!=null || previous.Queue!=imported.Queue));
                int action;
                bool available=item.Assignments.TryGetValue(i,out action);
                string detail=imported!=null ? "Макрос с правого наклона · один раз" :
                    !available ? "Стандартное назначение" : assignments ? "Обычный слой из файла" :
                    "Не выбрано · "+BasiliskActions.Name(action);
                Add("№"+(i+1)+" · "+BasiliskProfile.Buttons[i],Button(a,i),Button(b,i),detail,available && !assignments,changed);
            }
            if (item.MacroText!=null && macroKey==0)
                Add("Наклон вправо · макрос","—","Без макроса","Не выбрано",true,false);
            SkippedAssignments=item.SkippedMappings.Values.Sum();
            foreach (var group in item.SkippedMappings)
                Add("Назначения · "+group.Value,"—","Не импортируются",group.Key,true,false);
            foreach (string group in item.IgnoredGroups)
                Add(group,"—","—","Поле файла не переносится",true,false);

            int before=source.MacroLibrary==null ? 0 : source.MacroLibrary.Length;
            int after=next.MacroLibrary==null ? 0 : next.MacroLibrary.Length;
            if (item.Library.Length!=0 || item.SkippedMacros!=0)
            {
                int additions=item.Additions(source.MacroLibrary).Length;
                Add("Библиотека на ПК",before.ToString(),after.ToString(),
                    (library ? "Добавится "+(after-before) : "Без добавления")+" · повторов "+
                    (item.Library.Length-additions)+" · пропущено "+item.SkippedMacros,
                    item.SkippedMacros>0 || (!library && additions>0));
            }
        }
    }

    internal sealed class BasiliskSynapseComparisonDialog : Form
    {
        private readonly MouseUi ui;
        private readonly DataGridView table;
        private readonly BasiliskSynapseComparison comparison;

        internal BasiliskSynapseComparisonDialog(BasiliskSynapseComparison comparison,float scale)
        {
            this.comparison=comparison;
            ui=new MouseUi(scale);
            AutoScaleMode=AutoScaleMode.None;
            StartPosition=FormStartPosition.CenterParent;
            FormBorderStyle=FormBorderStyle.None;
            ShowInTaskbar=false;
            BackColor=MouseUi.Page;
            Text=AccessibleName="Сравнение перед импортом";
            ClientSize=new Size(ui.S(816),ui.S(552));
            using (var path=NocturneTheme.Rounded(ClientRectangle,ui.S(16))) Region=new Region(path);
            ui.Label(this,Text,20,12,376,34,19,true);
            var filter=ui.Select(this,"Какие строки показать",new[]{"Все параметры","Только различия","Только пропуски"},
                0,576,12,220,ShowRows);
            ui.Label(this,"Различий "+comparison.Differences+"    ·    Пропущено назначений "+comparison.SkippedAssignments,
                20,46,544,28,14,true,MouseUi.Green);
            table=ui.Put(this,new DataGridView {
                AccessibleName="Сравнение профилей",ReadOnly=true,AllowUserToAddRows=false,
                AllowUserToDeleteRows=false,AllowUserToResizeRows=false,AllowUserToResizeColumns=false,
                RowHeadersVisible=false,BorderStyle=BorderStyle.None,BackgroundColor=MouseUi.Inset,
                GridColor=MouseUi.Line,CellBorderStyle=DataGridViewCellBorderStyle.SingleHorizontal,
                ColumnHeadersBorderStyle=DataGridViewHeaderBorderStyle.None,
                ColumnHeadersHeightSizeMode=DataGridViewColumnHeadersHeightSizeMode.AutoSize,
                EnableHeadersVisualStyles=false,AutoSizeColumnsMode=DataGridViewAutoSizeColumnsMode.Fill,
                AutoSizeRowsMode=DataGridViewAutoSizeRowsMode.AllCells,
                SelectionMode=DataGridViewSelectionMode.FullRowSelect, MultiSelect=false,
                DefaultCellStyle=new DataGridViewCellStyle { BackColor=MouseUi.Inset,ForeColor=MouseUi.Ink,
                    SelectionBackColor=MouseUi.C(0x283740),SelectionForeColor=MouseUi.Ink,Font=ui.Face(13),
                    WrapMode=DataGridViewTriState.True,Padding=new Padding(ui.S(5),ui.S(4),ui.S(5),ui.S(4)) },
                ColumnHeadersDefaultCellStyle=new DataGridViewCellStyle { BackColor=MouseUi.Card,
                    ForeColor=MouseUi.Ink,Font=ui.Face(13,true),WrapMode=DataGridViewTriState.True,
                    Padding=new Padding(ui.S(5),ui.S(6),ui.S(5),ui.S(6)) }
            },20,85,776,383);
            table.Columns.Add("key","Параметр");
            table.Columns.Add("before","Черновик · "+comparison.BeforeName);
            table.Columns.Add("after","Новый · "+comparison.AfterName);
            table.Columns.Add("detail","Перенос из Synapse");
            foreach (DataGridViewColumn c in table.Columns) c.SortMode=DataGridViewColumnSortMode.NotSortable;
            ShowRows(filter.SelectedIndex);
            ui.Note(this,"≠ отмечает различия. В черновик добавится новый профиль. Общие настройки и библиотека изменятся только по вашему выбору.",20,486,600);
            ui.Button(this,"Назад",650,490,146,38,Close,MouseStyle.Secondary);
        }

        private void ShowRows(int filter)
        {
            table.SuspendLayout();
            try
            {
                table.Rows.Clear();
                foreach (var row in comparison.Rows)
                {
                    if ((filter==1 && !row.Changed) || (filter==2 && !row.Skipped)) continue;
                    int i=table.Rows.Add((row.Changed ? "≠  " : "")+row.Parameter,row.Before,row.After,row.Detail);
                    if (row.Changed) PaintCell(table.Rows[i].Cells[2],MouseUi.Green);
                    if (row.Skipped) PaintCell(table.Rows[i].Cells[3],MouseUi.C(0xffcf80));
                }
                table.ClearSelection();
            }
            finally { table.ResumeLayout(); }
        }

        private static void PaintCell(DataGridViewCell cell,Color color)
        {
            cell.Style.ForeColor=cell.Style.SelectionForeColor=color;
        }

        protected override bool ProcessCmdKey(ref Message msg,Keys key)
        {
            if (key!=Keys.Escape) return base.ProcessCmdKey(ref msg,key);
            Close(); return true;
        }

        protected override void Dispose(bool disposing)
        {
            base.Dispose(disposing);
            if (disposing) ui.Dispose();
        }
    }
}
