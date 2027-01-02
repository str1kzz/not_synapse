using System;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace BarracudaOverlay
{
    internal sealed class BasiliskLocalDialog : Form
    {
        private static readonly string[] Kinds = { "app", "text", "tool", "macro", "profile", BasiliskDpiWheel.Kind };
        private static readonly string[] Titles = { "Программа", "Текст", "Windows", "Макрос", "Профиль ПК", "DPI" };
        private static readonly string[] Tools = { "calc", "paint", "notepad", "snip", "home",
            "mic-up", "mic-down", "mic-mute", "mute-all", "user-folder", "this-pc", "mail",
            "office-zoom-in", "office-zoom-out", "brightness-up", "brightness-down",
            "chroma-up","chroma-down","chroma-toggle" };
        private static readonly string[] ToolLabels = { "Калькулятор", "Paint", "Блокнот", "Ножницы", "Проводник",
            "Микрофон громче", "Микрофон тише", "Включить или выключить микрофон", "Выключить звук и микрофон",
            "Папка пользователя", "Этот компьютер", "Новое письмо без получателя", "Масштаб · увеличить (Ctrl + колесо)",
            "Масштаб · уменьшить (Ctrl + колесо)", "Встроенный экран · ярче", "Встроенный экран · темнее",
            "Basilisk Chroma · ярче на 5 п. п.","Basilisk Chroma · темнее на 5 п. п.","Basilisk Chroma · погасить или вернуть свет" };
        private readonly MouseUi ui;
        private readonly MouseButton[] tabs = new MouseButton[Kinds.Length];
        private readonly Panel[] pages = new Panel[Kinds.Length];
        private readonly TextBox program, arguments, literal, macro;
        private static readonly string[] LaunchKinds={"app",BasiliskLocalLaunch.Folder,BasiliskLocalLaunch.Document,BasiliskLocalLaunch.Website};
        private readonly MouseSelect launchType;
        private readonly MouseButton browse;
        private readonly Label argumentsLabel,launchHelp;
        private readonly Func<string,bool> confirmLaunch;
        private readonly MouseButton start, stop;
        private readonly Label recording;
        private readonly MouseSelect tool,profile,dpiStep;
        private readonly int[] targetProfiles;
        private readonly MouseSelect mode,insert;
        private readonly int builtInCount;
        private readonly NumericUpDown count,interval;
        private readonly Label trigger;
        private readonly CheckBox queue;
        private readonly CheckBox recordTiming;
        private readonly System.Diagnostics.Stopwatch sinceKey=new System.Diagnostics.Stopwatch();
        private readonly Panel playback;
        private readonly Label reminder,textHelp,profileHelp;
        private readonly Label error;
        private readonly int key;
        private int current;

        internal BasiliskLocalBinding Selection { get; private set; }
        private readonly BasiliskProfiles draft;
        private bool editedLibrary;
        private readonly bool? requiredHold;
        internal bool LibraryOnly { get; private set; }
        private readonly BasiliskActionDialog builtIn;
        private readonly MouseButton builtInTab,localTab;
        private readonly Control localPage;
        internal int? BuiltInSelection { get; private set; }

        internal BasiliskLocalDialog(BasiliskLocalBinding initial,float scale,BasiliskProfiles draft=null,bool shifted=false,
            Func<string,bool> confirmLaunch=null,int? builtInAction=null)
        {
            this.confirmLaunch=confirmLaunch ?? ConfirmLaunch;
            this.draft=draft ?? new BasiliskProfiles();
            if (initial==null || initial.Key<1 || initial.Key>=BasiliskProfile.Buttons.Length)
                throw new ArgumentException("Выберите кнопку мыши, кроме левой.");
            key=initial.Key;
            if (shifted) requiredHold=this.draft.Current.Local(key).UsesSingleKey;
            else if (initial.Shifted!=null) requiredHold=initial.UsesSingleKey;
            ui=new MouseUi(scale);
            NocturneHelp.Install(this);
            AutoScaleMode=AutoScaleMode.None;
            FormBorderStyle=FormBorderStyle.None;
            StartPosition=FormStartPosition.CenterParent;
            ShowInTaskbar=false;
            DoubleBuffered=true;
            BackColor=MouseUi.Page;
            bool unified=builtInAction.HasValue && !shifted;
            Text=AccessibleName=unified ? "Назначение кнопки" : shifted ? "Слой ПК" : "Действие на ПК";
            ClientSize=new Size(ui.S(568),ui.S(unified ? 568 : 524));
            using (var path=NocturneTheme.Rounded(ClientRectangle,ui.S(16))) Region=new Region(path);

            ui.Label(this,(unified ? "" : Text+"  ·  ")+"№"+(key+1)+"  ·  "+BasiliskProfile.Buttons[key],20,12,484,32,19,true);
            ui.Button(this,"×",516,12,32,32,Close,MouseStyle.Close,false,21).AccessibleName="Закрыть";
            localPage=this;
            if (unified)
            {
                var options=ui.Put(this,new MousePanel(ui.S(10),MouseUi.Inset,MouseUi.Line),20,48,528,40);
                builtInTab=ui.Button(options,"Встроенные",3,3,259,34,()=>SwitchSource(false),MouseStyle.Segment);
                localTab=ui.Button(options,"Команды ПК",266,3,259,34,()=>SwitchSource(true),MouseStyle.Segment);
                NocturneHelp.Bind(builtInTab,()=>new HelpTopic("Встроенные действия",
                    "Назначение записывается в активный слот Basilisk при сохранении.",
                    "Если выбрана команда ПК, здесь показано предыдущее действие этой кнопки."));
                localTab.Enabled=initial.Kind!="shift";
                NocturneHelp.Bind(localTab,()=>localTab.Enabled ? HelpTopics.Get("Действие на ПК") :
                    HelpTopics.Locked("Модификатор ПК","Эта кнопка включает второй слой.","Сначала снимите модификатор на вкладке «Слой ПК»."));
                builtIn=new BasiliskActionDialog(key,builtInAction.Value,scale,"В черновик",id=>{
                    BuiltInSelection=id;
                    DialogResult=DialogResult.OK;
                },Close);
                builtIn.Location=new Point(ui.S(20),ui.S(99));
                Controls.Add(builtIn);
                Deactivate+=delegate { builtIn.StopCapture(); };
                localPage=ui.Put(this,new MousePanel(0,MouseUi.Page,Color.Empty),1,99,566,449);
            }
            int offset=unified ? 55 : 0;
            for (int i=0;i<tabs.Length;i++)
            {
                int index=i;
                tabs[i]=ui.Button(localPage,Titles[i],20+i*90,55-offset,84,34,()=>Switch(index),MouseStyle.Segment);
                pages[i]=ui.Put(localPage,new MousePanel(0,MouseUi.Page,Color.Empty),20,104-offset,528,130);
            }

            pages[0].Height=ui.S(220);
            launchType=ui.Select(pages[0],"Что открыть",new[]{"Программа EXE","Папка","Документ или медиа","Сайт HTTP или HTTPS"},
                0,0,0,240,i=>ChangeLaunchType());
            ui.Label(pages[0],"Открывать при каждом нажатии",254,0,274,36,13,false,MouseUi.Muted);
            program=Editor(pages[0],"Путь к программе",false,394);
            program.Top=ui.S(48);
            program.MaxLength=BasiliskLocalLaunch.MaxUrl;
            browse=ui.Button(pages[0],"Выбрать файл",405,44,123,34,Browse,MouseStyle.Secondary);
            argumentsLabel=ui.Label(pages[0],"Аргументы программы (необязательно)",0,84,528,22,14,true);
            arguments=Editor(pages[0],"Аргументы программы",false,528);
            arguments.Top=ui.S(111);
            arguments.MaxLength=BasiliskLocalLaunch.MaxArgs;
            launchHelp=ui.Put(pages[0],new Label {AccessibleName="Ограничения запуска",UseMnemonic=false,
                Font=ui.Face(13),ForeColor=MouseUi.Muted},0,148,528,72);
            Hint(0,"Выберите программу, папку, документ или введите адрес сайта.",
                "Команды действуют при запущенном " + AppBrand.Name + " без прав администратора. Закройте Synapse.",
                program,browse,launchType);
            NocturneHelp.Bind(arguments,()=>new HelpTopic("Аргументы программы",
                "Например, -windowed для игры, которая поддерживает этот режим. Пути с пробелами заключайте в кавычки.",
                "Параметры хранятся на ПК в открытом виде. Не указывайте пароли и ключи доступа."));

            ui.Label(pages[1],"Текст для активного окна",0,0,370,24,14,true);
            literal=Editor(pages[1],"Текст для ввода",true,528);
            var textCount=ui.Label(pages[1],"0 / 1000",378,0,150,24,13,false,MouseUi.Muted,true);
            literal.TextChanged+=delegate {
                int length=literal.Text.Replace("\r\n","\n").Count(c=>!Char.IsLowSurrogate(c));
                textCount.Text=length+" / 1000";
                textCount.ForeColor=length>1000 ? MouseUi.C(0xffcf80) : MouseUi.Muted;
            };
            ui.Note(pages[1],"Перенос считается за один символ. Без табуляции. Не вводите пароли.",0,107,528);
            Hint(1,"Для нескольких строк поставьте курсор в стандартное многострочное поле Windows без выделения.",
                "Enter не отправляется. Буфер обмена не меняется. Если поле не поддерживается, вставка отменяется.",literal);

            ui.Label(pages[2],"Действие Windows",0,0,528,24,14,true);
            var explanation=ui.Put(pages[2],new Label { ForeColor=MouseUi.Muted,Font=ui.Face(13),
                BackColor=MouseUi.Page },0,79,528,50);
            Action<int> describe=i=>explanation.Text=i>=0 && BasiliskChroma.IsCommand(Tools[i]) ?
                "Включите живой эффект в подсветке мыши. Яркость меняется до следующего сохранения или перезапуска." :
                "Масштаб меняется под курсором в активном окне. Яркость доступна на поддерживаемых встроенных экранах.";
            tool=ui.Select(pages[2],"Действие Windows",ToolLabels,0,0,31,528,i=>{ describe(i); ClearError(); });
            describe(0);
            Hint(2,"Открывает программу Windows или управляет звуком и микрофоном.",
                "Чтобы вернуть звук после общего отключения, включите его и микрофон отдельно.",tool);

            recording=ui.Label(pages[3],"По одной команде на строку",0,0,290,24,14,true);
            macro=Editor(pages[3],"Команды макроса",true,290,new MacroEditor(this));
            macro.Height=ui.S(96);
            macro.WordWrap=false;
            macro.ScrollBars=ScrollBars.Both;
            start=ui.Button(pages[3],"Старт",310,0,105,34,StartRecording,MouseStyle.Secondary);
            stop=ui.Button(pages[3],"Стоп",423,0,105,34,StopRecording,MouseStyle.Secondary);
            stop.Enabled=false;
            macro.LostFocus+=delegate { StopRecording(); };
            Deactivate+=delegate { StopRecording(); };
            insert=ui.Select(pages[3],"Вставить команду",new[]{"Вставить команду…","Пауза 150 мс","Текст",
                "Левый клик","Правый клик","Нажатие колеса","Боковая X1","Боковая X2","Прокрутка вверх",
                "Прокрутка вниз","Прокрутка влево","Прокрутка вправо","Удержать клавишу","Удержать сочетание",
                "Удержать левую","Удержать правую","Удержать колесо","Удержать X1","Удержать X2"},0,310,44,218,InsertCommand);
            builtInCount=insert.Items.Count;
            RefreshCalls();
            NocturneHelp.Bind(insert,()=>new HelpTopic("Вставить команду",
                "HOLD 350 Ctrl+K удерживает сочетание 350 мс. Пункты CALL добавляют вызовы шаблонов из библиотеки.",
                "В черновик попадёт копия команд без ссылок. Суммарно HOLD и DELAY до 10 секунд.",NocturneIcon.Keyboard));
            ui.Label(pages[3],"До 64 команд. Esc — остановить.",310,86,218,20,13,false,MouseUi.Muted);
            recordTiming=ui.Put(pages[3],new CheckBox { Text="Записывать паузы",AccessibleName="Записывать паузы",
                Font=ui.Face(13),ForeColor=MouseUi.Ink,BackColor=MouseUi.Page },310,106,218,24);
            NocturneHelp.Bind(recordTiming,()=>new HelpTopic("Записывать паузы","Добавляет DELAY между нажатиями. Первое нажатие не задерживается.",
                "Одна пауза ограничена 2000 мс. Вместе с HOLD допускается 10 с за проход."));
            NocturneHelp.Bind(start,()=>new HelpTopic("Начать запись","Запись действует только в поле макроса. Для системных сочетаний используйте ручной ввод.",
                "Пример трёх строк — Ctrl+C, DELAY 150 и Ctrl+V.",NocturneIcon.Keyboard));
            NocturneHelp.Bind(stop,()=>new HelpTopic("Завершить запись","Останавливает добавление команд. Можно проверить и исправить строки.",
                "Запись также завершится при выходе из поля или нажатии Esc.",NocturneIcon.Keyboard));
            Hint(3,"Используйте Ctrl, Shift, Alt или Win с одной клавишей. Для паузы укажите DELAY и число миллисекунд.",
                "Подходят A–Z, 0–9, F1–F12, Tab, Space, Enter, Backspace, Delete, Insert, Home, End, Left, Right, Up, Down, PageUp, PageDown.",macro);

            var names=this.draft.Names;
            targetProfiles=Enumerable.Range(0,names.Length)
                .Where(i=>i!=this.draft.Selected && !this.draft.Profiles[i].HasApplications).ToArray();
            int choice=0;
            if (initial.Kind=="profile" && initial.Value!="next")
            {
                if (initial.Value=="previous") choice=1;
                else
                {
                    int index=this.draft.ResolveProfileCommand(this.draft.Selected,initial.Value);
                    int pos=Array.IndexOf(targetProfiles,index);
                    choice=pos<0 ? -1 : pos+2;
                }
            }
            ui.Label(pages[4],"Профиль действий на компьютере",0,0,528,24,14,true);
            profile=ui.Select(pages[4],"Профиль на ПК",new[]{"Следующий профиль","Предыдущий профиль"}
                .Concat(targetProfiles.Select(i=>"Перейти к «"+names[i]+"»")).ToArray(),choice,0,31,528,i=>ClearError());
            profile.Enabled=!this.draft.Current.HasApplications && targetProfiles.Length>0;
            ui.Note(pages[4],this.draft.Current.HasApplications ?
                "За этим профилем закреплены программы. Назначьте переключение в профиле без привязки." :
                targetProfiles.Length==0 ? "Для переключения нужен ещё один профиль без привязки к программе." :
                "Меняются только действия на ПК до следующего сохранения или перезапуска. DPI и память мыши не меняются.",0,76,528);
            Hint(4,"Следующий и предыдущий профили выбираются по кругу. Профили для конкретных программ пропускаются.",
                "В связанном приложении действует его собственный профиль. Переключение недоступно при запущенном Synapse.",profile);

            pages[5].Height=ui.S(220);
            ui.Label(pages[5],"Шаг колеса для обеих осей",0,0,290,36,15,true);
            int stepIndex=initial.Kind==BasiliskDpiWheel.Kind ? Array.IndexOf(BasiliskDpiWheel.Steps,initial.Value) : 1;
            dpiStep=ui.Select(pages[5],"Шаг DPI",BasiliskDpiWheel.Steps.Select(s=>s+" DPI").ToArray(),
                stepIndex,302,0,226,i=>ClearError());
            ui.Note(pages[5],"Удерживайте назначенную кнопку и крутите колесо Basilisk. При отпускании текущий DPI запишется в активный слот. Таблица ступеней и профиль на ПК не меняются.",0,48,528);
            ui.Note(pages[5],"Esc или смена окна отменяет настройку. До 20 шагов за 10 секунд, от 100 до 30 000 DPI. Прокрутка в активном окне сохраняется.",0,120,528);
            ui.Note(pages[5],"Только комплектный приёмник 2,4 ГГц. Закройте Synapse.",0,188,528,MouseUi.Green);
            Hint(5,"Изменяет действующий DPI при отпускании кнопки. Разница между X и Y сохраняется.",
                "Сначала примените назначение кнопки к Basilisk. Вращение колеса нельзя назначить как удерживаемую кнопку.",dpiStep);

            playback=ui.Put(localPage,new MousePanel(0,MouseUi.Page,Color.Empty),20,244-offset,528,81);
            string[] modes={"Один раз","Количество повторов","До второго нажатия","Пока нажато"};
            mode=ui.Select(playback,"Повтор макроса",requiredHold==false ? modes.Take(3).ToArray() : modes,
                requiredHold==true || initial.Repeat==-2 ? 3 : initial.Repeat==-1 ? 2 : initial.Repeat>0 ? 1 : 0,0,0,221,i=>UpdatePlayback());
            if (requiredHold==true)
            {
                mode.Enabled=false;
                for (int i=0;i<tabs.Length;i++) tabs[i].Enabled=i==3 || i==5;
            }
            tabs[5].Enabled=key<=10 && requiredHold!=false;
            count=ui.Put(playback,new MouseStepper { Minimum=1,Maximum=100,Value=Math.Max(1,initial.Repeat),
                AccessibleName="Количество повторов",Font=ui.Face(16),BackColor=MouseUi.Inset,ForeColor=MouseUi.Ink },231,5,72,30);
            queue=ui.Put(playback,new CheckBox { Text="В очередь",Checked=initial.Queue,Font=ui.Face(),
                ForeColor=MouseUi.Ink,BackColor=MouseUi.Page },324,0,202,36);
            NocturneHelp.Bind(queue,()=>new HelpTopic("В очередь","До восьми ожидающих запусков в том же окне.",
                "Клавиша Esc отменяет воспроизведение. Непрерывный повтор не ставится в очередь."));
            ui.Label(playback,"Между повторами, мс",0,43,223,34,14,false,MouseUi.Muted);
            interval=ui.Put(playback,new MouseStepper { Minimum=50,Maximum=2000,Increment=10,
                Value=Math.Max(50,initial.Interval),AccessibleName="Пауза между повторами",
                Font=ui.Face(15),BackColor=MouseUi.Inset,ForeColor=MouseUi.Ink },231,48,72,30);
            ui.Button(playback,"Библиотека…",324,43,204,36,OpenLibrary,MouseStyle.Secondary);
            NocturneHelp.Bind(mode,()=>new HelpTopic("Пока нажато","При удержании повторы идут до отпускания кнопки. Для турбо добавьте один клик или клавишу.",
                "Нужно применить новую клавишу F13–F24 к кнопке. Нажатие модификатора прерывает повтор."));
            reminder=ui.Label(localPage,"Действия на ПК приостанавливаются при запуске Synapse.",20,244-offset,528,36,13,false,MouseUi.Muted);
            textHelp=ui.Put(localPage,new Label { AccessibleName="Ограничения вставки",Font=ui.Face(13),
                ForeColor=MouseUi.Ink,UseMnemonic=false,
                Text="Несколько строк — только в полях Windows Edit и RichEdit без выделения. Вставка без Enter и буфера обмена. Браузеры и терминалы не поддерживаются." },20,280-offset,528,52);
            profileHelp=ui.Put(localPage,new Label { AccessibleName="Возврат к профилю",Font=ui.Face(13),
                ForeColor=MouseUi.Ink,UseMnemonic=false,
                Text="Кнопки переключения сохранённого профиля сохраняют приоритет. Повторный выбор того же профиля по имени вернёт исходный." },20,280-offset,528,52);
            var help=ui.Put(localPage,new MousePanel(ui.S(10),MouseUi.Card,MouseUi.Line),20,334-offset,528,86);
            trigger=ui.Label(help,"",12,5,504,25,14,true,MouseUi.Green);
            ui.Note(help,"Нужен запущенный " + AppBrand.Name + ". Сочетание работает и с клавиатуры. При сохранении подтвердите запись сочетания в мышь.",12,33,504);
            error=ui.Put(localPage,new Label { AutoSize=false,AutoEllipsis=true,UseMnemonic=false,
                AccessibleName="Ошибка действия",Font=ui.Face(13),ForeColor=MouseUi.C(0xffcf80),
                TextAlign=ContentAlignment.MiddleLeft },20,422-offset,528,40);

            int indexOfKind=Array.IndexOf(Kinds,initial.Kind);
            if (BasiliskLocalLaunch.Supports(initial.Kind)) indexOfKind=0;
            var unbind=ui.Button(localPage,"Отвязать",20,466-offset,118,38,Unbind,MouseStyle.Secondary);
            unbind.Enabled=indexOfKind>=0 && initial.Shifted==null;
            NocturneHelp.Bind(unbind,()=>initial.Shifted!=null ?
                HelpTopics.Locked("Отвязать","Есть действие второго слоя.","Сначала удалите альтернативную команду на вкладке «Слой ПК».") :
                new HelpTopic("Отвязать","Удаляет локальное действие из черновика.",
                    "Проверьте назначение кнопки перед сохранением."));
            ui.Button(localPage,"Отмена",279,466-offset,114,38,Close,MouseStyle.Secondary);
            ui.Button(localPage,"В черновик",403,466-offset,145,38,AcceptDraft,MouseStyle.Primary);
            ChangeLaunchType();
            if (indexOfKind==0)
            {
                if (initial.Kind==BasiliskLocalLaunch.WithArgs)
                {
                    if (BasiliskLocalLaunch.ValidStored(initial.Kind,initial.Value))
                    {
                        var parts=initial.Value.Split('\n');
                        program.Text=parts[0];
                        arguments.Text=parts[1];
                    }
                }
                else
                {
                    launchType.SelectedIndex=Array.IndexOf(LaunchKinds,initial.Kind);
                    program.Text=initial.Value;
                }
            }
            if (indexOfKind==1) literal.Text=(initial.Value ?? "").Replace("\r\n","\n").Replace("\n",Environment.NewLine);
            if (indexOfKind==2) tool.SelectedIndex=Array.IndexOf(Tools,initial.Value);
            if (indexOfKind==3) macro.Text=(initial.Value ?? "").Replace("\r\n","\n").Replace("\n",Environment.NewLine);
            if (indexOfKind==5 && !tabs[5].Enabled) indexOfKind=0;
            if (requiredHold==true && indexOfKind!=5) indexOfKind=3;
            Switch(Math.Max(0,indexOfKind));
            if (current==4 && choice<0) error.Text="Прежняя цель недоступна. Выберите другой профиль.";
            if (unified) SwitchSource(indexOfKind>=0);
        }

        private void SwitchSource(bool usePc)
        {
            if (usePc && !localTab.Enabled) return;
            builtIn.StopCapture();
            StopRecording();
            builtInTab.SetSelected(!usePc);
            localTab.SetSelected(usePc);
            localPage.Visible=usePc;
            builtIn.Visible=!usePc;
        }

        private void Hint(int index,string body,string advice,params Control[] controls)
        {
            Func<HelpTopic> tip=()=>new HelpTopic(Titles[index],body,advice,NocturneIcon.Keyboard);
            NocturneHelp.Bind(tabs[index],tip);
            foreach (var control in controls) NocturneHelp.Bind(control,tip);
        }

        private TextBox Editor(Panel page,string title,bool multiline,int width,TextBox editor=null)
        {
            var field=editor ?? new TextBox();
            field.AccessibleName=title;
            field.Multiline=field.AcceptsReturn=multiline;
            field.Font=ui.Face(15);
            field.ForeColor=MouseUi.Ink;
            field.BackColor=MouseUi.Inset;
            field.ScrollBars=multiline ? ScrollBars.Vertical : ScrollBars.None;
            field.BorderStyle=BorderStyle.FixedSingle;
            ui.Put(page,field,0,32,width,multiline ? 70 : 30);
            field.TextChanged+=delegate { ClearError(); };
            return field;
        }

        private void OpenLibrary()
        {
            string result;
            if (!BasiliskMacroLibraryDialog.Edit(this,draft,ui.Scale,macro.Text,out result)) return;
            editedLibrary=true;
            RefreshCalls();
            macro.Text=result;
            if (String.IsNullOrWhiteSpace(result))
                error.Text="«В черновик» сохранит библиотеку без изменения этой кнопки.";
        }

        private void RefreshCalls()
        {
            insert.SelectedIndex=0;
            insert.Items.RemoveRange(builtInCount,insert.Items.Count-builtInCount);
            if (draft.MacroLibrary!=null)
                insert.Items.AddRange(draft.MacroLibrary.Select(item=>"CALL "+item.Name));
        }

        private void InsertCommand(int index)
        {
            if (index<=0) return;
            string[] commands={"","DELAY 150","TEXT Текст","CLICK LEFT","CLICK RIGHT","CLICK MIDDLE",
                "CLICK X1","CLICK X2","WHEEL UP","WHEEL DOWN","WHEEL LEFT","WHEEL RIGHT",
                "HOLD 350 A","HOLD 350 Ctrl+K","HOLD 350 CLICK LEFT","HOLD 350 CLICK RIGHT",
                "HOLD 350 CLICK MIDDLE","HOLD 350 CLICK X1","HOLD 350 CLICK X2"};
            string command=index<builtInCount ? commands[index] : (string)insert.Items[index];
            insert.SelectedIndex=0;
            int position=macro.SelectionStart;
            string text=macro.Text;
            if (position<text.Length && position>0 && text[position-1]!='\n')
            {
                int lf=text.IndexOf('\n',position);
                position=lf<0 ? text.Length : lf+1;
            }
            string prefix=position>0 && text[position-1]!='\n' ? Environment.NewLine : "";
            string value=prefix+command+(position<text.Length ? Environment.NewLine : "");
            macro.Select(position,0);
            macro.SelectedText=value;
            macro.Focus();
            if (index==2) macro.Select(position+prefix.Length+5,5);
            else if (index==1) macro.Select(position+prefix.Length+6,3);
            else if (command.StartsWith("HOLD ")) macro.Select(position+prefix.Length+5,3);
            macro.ScrollToCaret();
        }

        private void UpdatePlayback()
        {
            count.Enabled=mode.SelectedIndex==1;
            interval.Enabled=mode.SelectedIndex!=0;
            queue.Enabled=mode.SelectedIndex<2;
            if (!queue.Enabled) queue.Checked=false;
            bool hold=current==5 || current==3 && mode.SelectedIndex==3;
            trigger.Text=BasiliskLocalBinding.Chord(key,hold)+(hold ? "   ·   Удержание, назначьте эту клавишу кнопке" : "   ·   Глобальное сочетание");
        }

        private void Switch(int index)
        {
            StopRecording();
            playback.Visible=index==3;
            reminder.Visible=index!=0 && index!=3 && index!=5;
            textHelp.Visible=index==1;
            profileHelp.Visible=index==4;
            current=index;
            UpdatePlayback();
            ClearError();
            for (int i=0;i<tabs.Length;i++)
            {
                tabs[i].SetSelected(i==index);
                pages[i].Visible=i==index;
            }
        }

        private void ClearError() { error.Text=""; }

        private void StartRecording()
        {
            if (current!=3 || !macro.Focus()) return;
            macro.ReadOnly=true;
            sinceKey.Reset();
            start.Enabled=false;
            stop.Enabled=true;
            recording.ForeColor=MouseUi.Green;
            recording.Text="● Запись в поле   ·   Esc — стоп";
            error.Text="Запись остановится при выходе из поля. Системные сочетания вводите вручную.";
        }

        private void StopRecording()
        {
            if (!macro.ReadOnly) return;
            macro.ReadOnly=false;
            sinceKey.Reset();
            start.Enabled=true;
            stop.Enabled=false;
            recording.ForeColor=MouseUi.Ink;
            recording.Text="По одной команде на строку";
            ClearError();
        }

        // Only the focused field sees these messages. No hooks, input injection or background capture.
        private sealed class MacroEditor : TextBox
        {
            private readonly BasiliskLocalDialog owner;
            internal MacroEditor(BasiliskLocalDialog owner) { this.owner=owner; }

            protected override bool ProcessCmdKey(ref Message msg,Keys keys)
            {
                if (!ReadOnly || !Focused || !Visible) return base.ProcessCmdKey(ref msg,keys);
                Keys main=keys & Keys.KeyCode;
                bool alt=(keys & Keys.Alt)!=0,ctrl=(keys & Keys.Control)!=0,shift=(keys & Keys.Shift)!=0;
                if (keys==Keys.Escape) { owner.StopRecording(); return true; }
                if (main==Keys.LWin || main==Keys.RWin || main==Keys.Tab || main==Keys.Escape ||
                    (alt && (main==Keys.F4 || main==Keys.Space)) || (ctrl && alt && main==Keys.Delete))
                {
                    owner.StopRecording();
                    return base.ProcessCmdKey(ref msg,keys);
                }
                if (main==Keys.ControlKey || main==Keys.ShiftKey || main==Keys.Menu)
                    return base.ProcessCmdKey(ref msg,keys);
                bool letter=main>=Keys.A && main<=Keys.Z, digit=main>=Keys.D0 && main<=Keys.D9;
                if (!letter && !digit && !(main>=Keys.F1 && main<=Keys.F12) &&
                    main!=Keys.Enter && main!=Keys.Space && main!=Keys.Back && main!=Keys.Delete &&
                    main!=Keys.Insert && !(main>=Keys.PageUp && main<=Keys.Down))
                    return base.ProcessCmdKey(ref msg,keys);
                if ((msg.LParam.ToInt64() & 0x40000000)!=0) return true; // Ignore auto-repeat.
                string key=digit ? ((int)(main-Keys.D0)).ToString() :
                    main==Keys.Back ? "Backspace" : main==Keys.Enter ? "Enter" :
                    main==Keys.PageUp ? "PageUp" : main==Keys.PageDown ? "PageDown" : main.ToString();
                string chord=(ctrl?"Ctrl+":"")+(shift?"Shift+":"")+(alt?"Alt+":"")+key;
                string suffix=TextLength==0 || Text.EndsWith("\n") ? "" : Environment.NewLine;
                if (owner.recordTiming.Checked && owner.sinceKey.IsRunning)
                    suffix+="DELAY "+Math.Max(1L,Math.Min(2000L,owner.sinceKey.ElapsedMilliseconds))+Environment.NewLine;
                suffix+=chord;
                try
                {
                    if (owner.recordTiming.Checked) owner.sinceKey.Restart();
                    string expanded=BasiliskProfiles.ExpandMacro(owner.draft.MacroLibrary,Text+suffix);
                    int count=BasiliskLocalActions.Plan("macro",expanded).Count;
                    AppendText(suffix);
                    ScrollToCaret();
                    if (count==64)
                    {
                        owner.StopRecording();
                        owner.error.Text="Запись завершена. В макросе уже 64 команды.";
                    }
                }
                catch (ArgumentException ex) { owner.StopRecording(); owner.error.Text=ex.Message; }
                return true;
            }
        }

        private void ChangeLaunchType()
        {
            program.Clear();
            arguments.Clear();
            int i=launchType.SelectedIndex;
            bool web=i==3;
            program.ReadOnly=!web;
            program.Width=ui.S(web ? 528 : 394);
            program.AccessibleName=web ? "Адрес сайта" : i==1 ? "Путь к папке" : i==2 ? "Путь к документу" : "Путь к программе";
            browse.Visible=!web;
            browse.Text=browse.AccessibleName=i==1 ? "Выбрать папку" : "Выбрать файл";
            arguments.Visible=argumentsLabel.Visible=i==0;
            launchHelp.Top=ui.S(i==0 ? 148 : 94);
            launchHelp.Text=i==0 ? "Выбирайте знакомые программы. Аргументы доступны для приложений с окном. Не вводите пароли или команды оболочки. При работе Synapse запуск приостанавливается." :
                i==1 ? "Папка откроется в Проводнике. Выберите папку на локальном диске без ссылок и перенаправлений." :
                i==2 ? "Файл откроется в приложении Windows по умолчанию. Выбирайте только доверенные локальные файлы. Сценарии, ярлыки и программы недоступны." :
                "Введите полный адрес, например https://example.org/. Откроется браузер по умолчанию. Не используйте ссылки с паролями или ключами доступа.";
            ClearError();
        }

        private bool ConfirmLaunch(string message)
        {
            return MessageBox.Show(this,message,"Действие на ПК",MessageBoxButtons.YesNo,MessageBoxIcon.Warning,
                MessageBoxDefaultButton.Button2)==DialogResult.Yes;
        }

        private void Browse()
        {
            if (launchType.SelectedIndex==1)
            {
                using (var picker=new FolderBrowserDialog { Description="Выберите локальную папку",ShowNewFolderButton=false })
                    if (picker.ShowDialog(this)==DialogResult.OK) program.Text=picker.SelectedPath;
                return;
            }
            bool file=launchType.SelectedIndex==2;
            using (var picker=new OpenFileDialog { Filter=file ? "Документы и медиа|"+BasiliskLocalLaunch.Documents :
                "Программы Windows (*.exe)|*.exe",DereferenceLinks=false,
                Title=file ? "Выберите локальный файл" : "Выберите программу",CheckFileExists=true,RestoreDirectory=true })
                if (picker.ShowDialog(this)==DialogResult.OK)
                {
                    if (program.Text!=picker.FileName) arguments.Clear();
                    program.Text=picker.FileName;
                }
        }

        private void AcceptDraft()
        {
            string kind=Kinds[current];
            string value=current==0 ? program.Text : current==1 ? literal.Text :
                current==2 ? (tool.SelectedIndex>=0 ? Tools[tool.SelectedIndex] : "") : macro.Text;
            if (current==3 && editedLibrary && String.IsNullOrWhiteSpace(value))
            {
                LibraryOnly=true;
                DialogResult=DialogResult.OK;
                return;
            }
            try
            {
                if (current==0)
                {
                    if (launchType.SelectedIndex<0) throw new ArgumentException("Выберите, что открыть.");
                    kind=LaunchKinds[launchType.SelectedIndex];
                    if (kind=="app" && arguments.Text.Length!=0)
                    {
                        kind=BasiliskLocalLaunch.WithArgs;
                        value=BasiliskLocalLaunch.Pack(program.Text,arguments.Text);
                    }
                }
                if (kind==BasiliskDpiWheel.Kind)
                {
                    if (!tabs[5].Enabled || dpiStep.SelectedIndex<0) throw new ArgumentException("Выберите кнопку и шаг DPI.");
                    value=BasiliskDpiWheel.Steps[dpiStep.SelectedIndex];
                }
                if (kind=="profile")
                {
                    if (!profile.Enabled || profile.SelectedIndex<0)
                        throw new ArgumentException("Выберите профиль без привязки к программе.");
                    value=profile.SelectedIndex==0 ? "next" : profile.SelectedIndex==1 ? "previous" :
                        draft.ProfileTarget(targetProfiles[profile.SelectedIndex-2]);
                }
                if (kind=="macro") value=BasiliskProfiles.ExpandMacro(draft.MacroLibrary,value);
                if (kind=="text") value=BasiliskLocalActions.Literal(value);
                else BasiliskLocalActions.Validate(kind,value);
                if (BasiliskLocalLaunch.Supports(kind) &&
                    !confirmLaunch("При каждом срабатывании кнопки или сочетания Windows откроет\r\n\r\n"+
                        program.Text+(kind==BasiliskLocalLaunch.WithArgs ? "\r\n\r\nАргументы программы\r\n"+arguments.Text : "")+
                        "\r\n\r\nДанные сохранятся на ПК в открытом виде. Убедитесь, что доверяете источнику. Добавить действие в черновик?"))
                    return;
            }
            catch (Exception ex) { error.Text=ex.Message; return; }
            Selection=new BasiliskLocalBinding { Key=key, Kind=kind, Value=value };
            if (kind=="macro")
            {
                Selection.Repeat=mode.SelectedIndex==3 ? -2 : mode.SelectedIndex==2 ? -1 : mode.SelectedIndex==1 ? (int)count.Value : 0;
                Selection.Interval=Selection.Repeat==0 || interval.Value==50 ? 0 : (int)interval.Value;
                Selection.Queue=queue.Checked;
            }
            DialogResult=DialogResult.OK;
        }

        private void Unbind()
        {
            Selection=null;
            DialogResult=DialogResult.OK;
        }

        protected override bool ProcessCmdKey(ref Message msg,Keys keys)
        {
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
