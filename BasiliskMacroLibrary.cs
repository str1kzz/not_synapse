using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using System.Text;
using System.Windows.Forms;

namespace BarracudaOverlay
{
    [DataContract]
    internal sealed class BasiliskMacro
    {
        [DataMember] internal string Name;
        [DataMember] internal string Commands;
        internal BasiliskMacro Copy() { return new BasiliskMacro { Name=Name, Commands=Commands }; }
    }

    internal sealed partial class BasiliskProfiles
    {
        // Only the local collection is serialized here. Portable profiles contain a single BasiliskProfile.
        [DataMember(EmitDefaultValue=false)] internal BasiliskMacro[] MacroLibrary;
        internal const int MacroLimit=64;

        internal bool ValidLibrary()
        {
            string error;
            return InvalidMacro(MacroLibrary,out error)<0;
        }

        internal static int InvalidMacro(IList<BasiliskMacro> macros,out string error)
        {
            error=null;
            if (macros==null) return -1;
            if (macros.Count>MacroLimit) { error="В библиотеке может быть до 64 макросов."; return MacroLimit; }
            for (int i=0;i<macros.Count;i++)
            {
                error=MacroNameError(macros,i);
                if (error!=null) return i;
            }
            for (int i=0;i<macros.Count;i++)
            {
                var item=macros[i];
                try { BasiliskLocalActions.Plan("macro",ExpandMacro(macros,item.Commands,item.Name)); }
                catch (ArgumentException ex) { error=ex.Message; return i; }
            }
            return -1;
        }

        internal static string MacroNameError(IList<BasiliskMacro> macros,int index)
        {
            var item=macros[index];
            if (item==null || !ValidName(item.Name))
                return "Введите название от 1 до 32 символов без пробелов по краям.";
            if (macros.Where((m,i)=>i!=index && m!=null).Any(m=>String.Equals(item.Name,m.Name,StringComparison.OrdinalIgnoreCase)))
                return "Это название уже занято. Выберите другое.";
            return null;
        }

        internal static List<BasiliskLocalActions.Step> MacroPlan(IList<BasiliskMacro> library,int index)
        {
            if (library==null || index<0 || index>=library.Count)
                throw new IOException("Выберите макрос из библиотеки.");
            if (library.Count>BasiliskProfiles.MacroLimit)
                throw new IOException("В библиотеке может быть до "+BasiliskProfiles.MacroLimit+" макросов.");
            // CALL must identify a unique template, including in an unsaved draft.
            for (int i=0;i<library.Count;i++)
            {
                string error=BasiliskProfiles.MacroNameError(library,i);
                if (error!=null) throw new IOException(error);
            }
            try
            {
                var item=library[index];
                string commands=BasiliskProfiles.ExpandMacro(library,item.Commands,item.Name);
                return BasiliskLocalActions.Plan("macro",commands);
            }
            catch (ArgumentException error) { throw new IOException(error.Message,error); }
        }

        internal static string CallName(string line)
        {
            string value=line.Trim();
            if (value.Equals("CALL",StringComparison.OrdinalIgnoreCase)) return "";
            return value.StartsWith("CALL ",StringComparison.OrdinalIgnoreCase) ? value.Substring(5).Trim() : null;
        }

        // Resolve only in editors. The dispatcher and portable profiles never
        // interpret references. Count commands while expanding to bound fan-out.
        internal static string ExpandMacro(IList<BasiliskMacro> library,string source,string root=null)
        {
            if (source==null || source.IndexOf("CALL",StringComparison.OrdinalIgnoreCase)<0 ||
                !source.Split('\n').Any(line=>CallName(line)!=null)) return source;
            var active=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (root!=null) active.Add(root);
            var output=new StringBuilder();
            int count=0;
            AppendCommands(library,source,active,output,ref count);
            return output.ToString();
        }

        private static void AppendCommands(IList<BasiliskMacro> library,string source,HashSet<string> active,
            StringBuilder output,ref int count)
        {
            const string limit="В макросе допускается до 4096 символов до и после раскрытия CALL.";
            if (String.IsNullOrWhiteSpace(source) || source.Length>4096) throw new ArgumentException(limit);
            foreach (string line in source.Replace("\r\n","\n").Split('\n'))
            {
                if (String.IsNullOrWhiteSpace(line)) continue;
                string name=CallName(line);
                if (name==null)
                {
                    if (++count>64) throw new ArgumentException("После раскрытия CALL допускается до 64 команд.");
                    if (output.Length!=0) output.AppendLine();
                    if (output.Length+line.Length>4096) throw new ArgumentException(limit);
                    output.Append(line);
                    continue;
                }
                if (!ValidName(name)) throw new ArgumentException("После CALL укажите название шаблона из библиотеки.");
                var item=library==null ? null : library.FirstOrDefault(m=>m!=null &&
                    String.Equals(m.Name,name,StringComparison.OrdinalIgnoreCase));
                if (item==null) throw new ArgumentException("В библиотеке нет шаблона «"+name+"».");
                if (!active.Add(name)) throw new ArgumentException("Обнаружен цикл CALL через шаблон «"+name+"».");
                if (active.Count>8) throw new ArgumentException("В цепочке CALL допускается до 8 шаблонов.");
                AppendCommands(library,item.Commands,active,output,ref count);
                active.Remove(name);
            }
        }
    }

    internal sealed class BasiliskMacroLibraryDialog : Form
    {
        private readonly MouseUi ui;
        private readonly BasiliskProfiles data;
        private string initial;
        private readonly List<BasiliskMacro> draft;
        private readonly ListBox names;
        private readonly TextBox title,commands;
        private readonly MouseSelect calls;
        private readonly Label counter,error;
        private readonly MouseButton create,fromField,remove,insert,append,export;
        private bool updating;
        private int editing=-1;
        private string originalName;
        internal string Result { get; private set; }

        internal static bool Edit(Control owner,BasiliskProfiles data,float scale,string initialText,out string result)
        {
            using (var dialog=new BasiliskMacroLibraryDialog(data,scale,initialText))
            {
                bool accepted=dialog.ShowDialog(owner)==DialogResult.OK;
                result=accepted ? dialog.Result : initialText;
                return accepted;
            }
        }

        internal static bool Manage(Control owner,BasiliskProfiles data,float scale)
        {
            var area=Screen.FromControl(owner).WorkingArea;
            scale=Math.Min(scale,Math.Min((area.Width-16)/590f,(area.Height-16)/478f));
            using (var dialog=new BasiliskMacroLibraryDialog(data,scale,null,true))
                return dialog.ShowDialog(owner)==DialogResult.OK;
        }

        internal BasiliskMacroLibraryDialog(BasiliskProfiles data,float scale,string initialText,bool standalone=false)
        {
            this.data=data;
            initial=Result=initialText;
            draft=(data.MacroLibrary ?? new BasiliskMacro[0]).Select(m=>m.Copy()).ToList();
            ui=new MouseUi(scale);
            NocturneHelp.Install(this);
            AutoScaleMode=AutoScaleMode.None;
            FormBorderStyle=FormBorderStyle.None;
            StartPosition=FormStartPosition.CenterParent;
            ShowInTaskbar=false;
            DoubleBuffered=true;
            BackColor=MouseUi.Page;
            Text=AccessibleName="Библиотека макросов";
            ClientSize=new Size(ui.S(590),ui.S(478));
            using (var path=NocturneTheme.Rounded(ClientRectangle,ui.S(16))) Region=new Region(path);

            ui.Label(this,Text,20,12,308,32,19,true);
            export=ui.Button(this,"XML для Synapse…",338,12,188,32,
                ()=>ExportXml(name=>BasiliskMacroXml.ChooseFile(this,name)),MouseStyle.Secondary);
            NocturneHelp.Bind(export,()=>new HelpTopic("Экспорт выбранного макроса",
                "Сохраняет текущие команды в отдельный XML для Synapse 4. Вызовы CALL заменяются командами шаблонов.",
                "Файл содержит введённый текст. Экспорт не меняет библиотеку и назначения кнопок.",NocturneIcon.Keyboard));
            var close=ui.Button(this,"×",538,12,32,32,Close,MouseStyle.Close,false,21);
            close.AccessibleName="Закрыть";
            ui.Note(this,"Библиотека остаётся на ПК. В XML попадут команды выбранного макроса, включая текст и содержимое CALL. Не сохраняйте пароли.",20,49,550);

            counter=ui.Label(this,"",20,98,208,24,14,true);
            names=ui.Put(this,new ListBox { IntegralHeight=false,DrawMode=DrawMode.OwnerDrawFixed,
                ItemHeight=ui.S(29),BorderStyle=BorderStyle.FixedSingle,
                AccessibleName="Список макросов",BackColor=MouseUi.Inset,ForeColor=MouseUi.Ink,Font=ui.Face(15) },20,128,208,195);
            names.DrawItem+=delegate(object sender,DrawItemEventArgs e) {
                if (e.Index<0 || e.Index>=names.Items.Count) return;
                bool selected=(e.State & DrawItemState.Selected)!=0;
                using (var fill=new SolidBrush(selected ? MouseUi.C(0x263823) : MouseUi.Inset))
                    e.Graphics.FillRectangle(fill,e.Bounds);
                MouseUi.TextAt(e.Graphics,(string)names.Items[e.Index],names.Font,
                    Rectangle.Inflate(e.Bounds,-ui.S(6),0),selected ? MouseUi.Green : MouseUi.Ink,TextFormatFlags.EndEllipsis);
                e.DrawFocusRectangle();
            };
            create=ui.Button(this,"Создать",20,332,99,34,()=>Add(false),MouseStyle.Secondary);
            remove=ui.Button(this,"Удалить",129,332,99,34,Remove,MouseStyle.Secondary);

            ui.Label(this,"Название",246,98,324,24,14,true);
            title=ui.Put(this,new TextBox { AccessibleName="Название макроса",BorderStyle=BorderStyle.FixedSingle,
                Multiline=true,WordWrap=false,
                BackColor=MouseUi.Inset,ForeColor=MouseUi.Ink,Font=ui.Face(16) },246,128,324,30);
            ui.Label(this,"Команды",246,167,90,24,14,true);
            calls=ui.Select(this,"Вызвать шаблон",new[]{"CALL · выбрать шаблон"},0,339,161,231,InsertCall);
            commands=ui.Put(this,new TextBox { AccessibleName="Команды макроса",BorderStyle=BorderStyle.FixedSingle,
                BackColor=MouseUi.Inset,ForeColor=MouseUi.Ink,Font=ui.Face(15),Multiline=true,AcceptsReturn=true,
                ScrollBars=ScrollBars.Both,WordWrap=false },246,201,324,122);
            if (standalone) commands.Height=ui.S(165);
            else fromField=ui.Button(this,"Добавить из поля макроса",246,332,324,34,()=>Add(true),MouseStyle.Secondary);
            error=ui.Put(this,new Label { AccessibleName="Ошибка макроса",TextAlign=ContentAlignment.MiddleLeft,
                ForeColor=MouseUi.C(0xffcf80),Font=ui.Face(13),UseMnemonic=false },20,370,550,44);
            error.TextChanged+=delegate { error.ForeColor=MouseUi.C(0xffcf80); };
            var cancel=ui.Button(this,"Отмена",20,420,90,38,Close,MouseStyle.Secondary);
            if (standalone)
            {
                var save=ui.Button(this,"В черновик",404,420,166,38,()=>Accept(false),MouseStyle.Primary);
                Hint("В черновик","Переносит библиотеку в черновик. Назначенные действия сохранятся.",save);
            }
            else
            {
                var save=ui.Button(this,"Только библиотека",119,420,160,38,()=>Accept(false),MouseStyle.Secondary,false,13);
                append=ui.Button(this,"В конец",288,420,107,38,()=>Accept(true,true),MouseStyle.Secondary);
                insert=ui.Button(this,"Вставить копию",404,420,166,38,()=>Accept(true),MouseStyle.Primary);
                Hint("В конец","Добавляет команды выбранного макроса после имеющихся. После вставки копия редактируется независимо.",append);
                Hint("Добавить из поля макроса","Создаёт новый шаблон из команд, с которыми открыли библиотеку.",fromField);
                Hint("Только библиотека","Переносит изменения в черновик, сохраняя исходные команды в поле макроса.",save);
                Hint("Вставить копию","Переносит библиотеку в черновик и заменяет команды в поле макроса выбранной копией.",insert);
            }
            Hint("Отмена","Закрывает окно без сохранения правок библиотеки.",cancel,close);
            Hint("Библиотека","Выберите макрос для правки. Смена выделения сохраняет правки в этом окне.",names);
            Hint("Создать","Добавляет пустой макрос. Задайте название и введите команды справа.",create);
            Hint("Удалить","Сначала уберите вызовы CALL этого шаблона. Команды на кнопках сохранятся.",remove);
            Hint("Название","При переименовании вызовы CALL обновятся. Выберите уникальное имя до 32 символов.",title);
            Hint("Команды","По одной команде в строке. Поддерживаются клавиши, DELAY, TEXT, CLICK, WHEEL, HOLD и CALL.",commands);
            Hint("Вызвать шаблон","Добавляет CALL в конец. До 8 шаблонов в цепочке и до 64 команд после раскрытия. На кнопку попадёт независимая копия.",calls);

            names.SelectedIndexChanged+=delegate {
                if (updating) return;
                if (CommitName()) ShowSelection();
                else { updating=true; names.SelectedIndex=editing; updating=false; }
            };
            title.TextChanged+=delegate {
                int i=names.SelectedIndex;
                if (updating || i<0) return;
                draft[i].Name=title.Text;
                updating=true;
                names.Items[i]=Caption(draft[i]);
                updating=false;
                error.Text="";
            };
            commands.TextChanged+=delegate {
                if (updating || names.SelectedIndex<0) return;
                draft[names.SelectedIndex].Commands=commands.Text;
                error.Text="";
            };
            RefreshNames(draft.Count==0 ? -1 : 0);
        }

        private static void Hint(string title,string body,params Control[] targets)
        {
            foreach (var target in targets)
                NocturneHelp.Bind(target,()=>new HelpTopic(title,body,
                    "Изменения попадут в локальные настройки после сохранения черновика.",NocturneIcon.Keyboard));
        }

        private static string Caption(BasiliskMacro item)
        {
            return String.IsNullOrWhiteSpace(item.Name) ? "Без названия" : item.Name;
        }

        private static string Lines(string text)
        {
            return (text ?? "").Replace("\r\n","\n").Replace("\n",Environment.NewLine);
        }

        private void RefreshNames(int index)
        {
            updating=true;
            names.BeginUpdate();
            names.Items.Clear();
            foreach (var entry in draft) names.Items.Add(Caption(entry));
            names.SelectedIndex=index;
            names.EndUpdate();
            updating=false;
            counter.Text="Макросы   "+draft.Count+" / "+BasiliskProfiles.MacroLimit;
            create.Enabled=draft.Count<BasiliskProfiles.MacroLimit;
            if (fromField!=null) fromField.Enabled=create.Enabled && !String.IsNullOrWhiteSpace(initial);
            ShowSelection();
        }

        private void ShowSelection()
        {
            int i=names.SelectedIndex;
            updating=true;
            editing=i;
            originalName=i<0 ? null : draft[i].Name;
            calls.Items.Clear();
            calls.Items.Add("CALL · выбрать шаблон");
            calls.Items.AddRange(draft.Where((item,n)=>n!=i).Select(item=>item.Name));
            calls.SelectedIndex=0;
            calls.Enabled=i>=0 && calls.Items.Count>1;
            title.Enabled=commands.Enabled=remove.Enabled=export.Enabled=i>=0;
            if (insert!=null) insert.Enabled=i>=0;
            if (append!=null) append.Enabled=i>=0 && !String.IsNullOrWhiteSpace(initial);
            title.Text=i<0 ? "" : draft[i].Name;
            commands.Text=i<0 ? "" : Lines(draft[i].Commands);
            error.Text="";
            updating=false;
        }

        internal void ExportXml(Func<string,string> choose)
        {
            if (editing<0) return;
            BasiliskMacroXml.Export(()=>new BasiliskMacroXml(draft,editing),choose,error);
        }

        private void InsertCall(int index)
        {
            if (index<=0 || updating || editing<0) return;
            string name=(string)calls.Items[index];
            calls.SelectedIndex=0;
            string prefix=commands.TextLength==0 || commands.Text.EndsWith("\n") ? "" : Environment.NewLine;
            commands.AppendText(prefix+"CALL "+name);
            commands.Focus();
            commands.ScrollToCaret();
        }

        private static bool Uses(string source,string name)
        {
            return source!=null && source.Split('\n').Any(line=>
                String.Equals(BasiliskProfiles.CallName(line),name,StringComparison.OrdinalIgnoreCase));
        }

        private static string RenameCalls(string source,string oldName,string newName)
        {
            if (source==null) return null;
            var lines=source.Split('\n');
            for (int i=0;i<lines.Length;i++)
                if (String.Equals(BasiliskProfiles.CallName(lines[i]),oldName,StringComparison.OrdinalIgnoreCase))
                    lines[i]="CALL "+newName+(lines[i].EndsWith("\r") ? "\r" : "");
            return String.Join("\n",lines);
        }

        // Commit once, not on each keystroke. A temporary partial name must
        // never redirect calls to another item with the same prefix.
        private bool CommitName()
        {
            if (editing<0 || draft[editing].Name==originalName) return true;
            string issue=BasiliskProfiles.MacroNameError(draft,editing);
            if (issue!=null) { error.Text=issue; title.Focus(); return false; }
            string name=draft[editing].Name;
            foreach (var item in draft) item.Commands=RenameCalls(item.Commands,originalName,name);
            initial=RenameCalls(initial,originalName,name);
            originalName=name;
            return true;
        }

        private void Add(bool useField)
        {
            if (draft.Count>=BasiliskProfiles.MacroLimit || !CommitName()) return;
            int n=1;
            while (draft.Any(m=>String.Equals(m.Name,"Макрос "+n,StringComparison.OrdinalIgnoreCase))) n++;
            draft.Add(new BasiliskMacro { Name="Макрос "+n, Commands=useField ? initial : "" });
            RefreshNames(draft.Count-1);
            title.Focus();
            title.SelectAll();
        }

        private void Remove()
        {
            int index=names.SelectedIndex;
            if (index<0) return;
            var caller=draft.FirstOrDefault(item=>item!=draft[index] && Uses(item.Commands,originalName));
            if (caller!=null || Uses(initial,originalName))
            {
                error.Text="Сначала удалите CALL "+originalName+(caller==null ? " из поля макроса." : " из шаблона «"+caller.Name+"».");
                return;
            }
            draft.RemoveAt(index);
            RefreshNames(Math.Min(index,draft.Count-1));
        }

        private void Accept(bool copy,bool concatenate=false)
        {
            if ((copy && names.SelectedIndex<0) || !CommitName()) return;
            string message;
            int invalid=BasiliskProfiles.InvalidMacro(draft,out message);
            if (invalid>=0)
            {
                names.SelectedIndex=invalid;
                error.Text=message;
                return;
            }
            string value=initial;
            if (copy)
            {
                try
                {
                    value=Lines(BasiliskProfiles.ExpandMacro(draft,draft[names.SelectedIndex].Commands));
                    if (concatenate) value=initial.TrimEnd('\r','\n')+Environment.NewLine+value;
                    BasiliskLocalActions.Validate("macro",BasiliskProfiles.ExpandMacro(draft,value));
                }
                catch (ArgumentException ex) { error.Text=ex.Message; return; }
            }
            data.MacroLibrary=draft.Count==0 ? null : draft.Select(m=>m.Copy()).ToArray();
            Result=value;
            DialogResult=DialogResult.OK;
        }

        protected override bool ProcessCmdKey(ref Message msg,Keys keys)
        {
            if (title.Focused && keys==Keys.Enter) { commands.Focus(); return true; }
            if (keys!=Keys.Escape) return base.ProcessCmdKey(ref msg,keys);
            Close();
            return true;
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
