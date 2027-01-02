using System;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace BarracudaOverlay
{
    internal sealed partial class NocturneMousePage
    {
        private MousePanel batteryGauge;
        private BasiliskMemory memorySnapshot;

        private void Power()
        {
            var card=Card();
            ui.Label(card,"Спящий режим",inset,pad,Inner-118,23,16,true);
            ui.Label(card,"Все профили",RightEdge-116,pad,116,23,13,true,MouseUi.Green,true);
            int y=pad+26;
            y+=ui.Note(card,"Если мышь не двигается",inset,y,Inner)+gap;
            Range(card,"Таймер сна",1,15,1,data.Minutes,y,v=>data.Minutes=v," мин");
            y=Rule(card,y+22+gap);
            ui.Label(card,"Энергосбережение",inset,y,Inner,23,16,true);
            y+=26;
            y+=ui.Note(card,"Когда заряд опустится до порога",inset,y,Inner)+gap;
            Range(card,"Порог",5,100,1,data.Threshold,y,v=>data.Threshold=v,"%");
            y+=22+gap;
            Finish(card,y+ui.Note(card,"Таймер и порог действуют во всех профилях мыши.",inset,y,Inner));
        }

        private void Connection()
        {
            if (!dual) bottom+=CardGap;
            var card=Card();
            ui.Label(card,"Заряд мыши",inset,pad,Inner-125,23,16,true);
            ui.Label(card,Link,RightEdge-124,pad,124,23,13,false,MouseUi.Muted,true);
            int y=pad+26;
            batteryGauge=ui.Put(card,new MousePanel(0,MouseUi.Card,Color.Empty),inset,y,Inner,73);
            batteryGauge.AccessibleName="Уровень заряда Basilisk";
            batteryGauge.Paint+=DrawBattery;
            y+=76;
            string detail=Connected ? (Link=="USB" ? "USB-кабель · 1532:00AA" : "Комплектный приёмник · 1532:00AB")
                : Paused ? "Опрос приостановлен." : status==null || status.Detail==Link ? "Показаний нет." : status.Detail;
            y+=ui.Note(card,detail,inset,y,Inner)+gap;
            y=Rule(card,y);
            y=ToolRow(card,y,"После пробуждения","Сверка параметров и поддержка Razer.",
                "Диагностика →",()=>NavigateSection(8));
            Finish(card,y);
        }

        private void DrawBattery(object sender,PaintEventArgs e)
        {
            var g=e.Graphics;
            int w=((Control)sender).ClientSize.Width;
            int level=Connected ? Math.Max(0,Math.Min(100,(int)status.Percent.Value)) : 0;
            var color=!Connected ? MouseUi.Muted : status.Charging ? MouseUi.C(0xffc167) :
                level<=15 ? MouseUi.C(0xff9688) : MouseUi.Green;
            MouseUi.TextAt(g,Connected ? level+"%" : "—",ui.Face(34,true),new Rectangle(0,0,w,ui.S(49)),color);
            if (Connected)
                MouseUi.TextAt(g,status.Charging ? "Идёт зарядка" : "От аккумулятора",ui.Face(13),
                    new Rectangle(ui.S(110),0,w-ui.S(110),ui.S(49)),MouseUi.Muted,TextFormatFlags.Right);
            var track=new Rectangle(0,ui.S(54),w,ui.S(8));
            MouseUi.Box(g,track,ui.S(4),MouseUi.C(0x37404b),Color.Empty);
            if (level>0)
            {
                track.Width=Math.Max(ui.S(2),w*level/100);
                MouseUi.Box(g,track,Math.Min(track.Width/2,ui.S(4)),color,Color.Empty);
            }
        }

        // Keep the action on the same row only when both the title and the button fit.
        private int ToolRow(Control card,int y,string title,string detail,string action,Action run,
            bool available=true,string blocked=null)
        {
            int buttonWidth=Math.Min(Inner,Math.Max(118,(int)Math.Ceiling(MouseUi.Measure(action,ui.Face(13,true))/ui.Scale)+26));
            int left=Inner-buttonWidth-14;
            bool stacked=left<184 || MouseUi.Measure(title,ui.Face(15,true))>ui.S(left);
            int textWidth=stacked ? Inner : left;
            ui.Label(card,title,inset,y,textWidth,23,15,true);
            int end=y+25;
            end+=ui.Note(card,detail,inset,end,textWidth);
            if (!available && !String.IsNullOrEmpty(blocked))
                end+=ui.Note(card,blocked,inset,end,textWidth,MouseUi.C(0xffcf80));
            int top=stacked ? end+gap : (y+end-36)/2;
            var button=ui.Button(card,action,stacked ? inset : RightEdge-buttonWidth,top,stacked ? Inner : buttonWidth,
                36,run,MouseStyle.Secondary);
            button.Enabled=available;
            NocturneHelp.Bind(button,()=>available ? new HelpTopic(title,detail,action,NocturneIcon.Mouse) :
                String.IsNullOrEmpty(blocked) ? WriteHelp(title,false) : HelpTopics.Locked(title,blocked,detail));
            return stacked ? top+36 : end;
        }

        private void ToolCard(string title,string detail,string action,Action run,bool available=true,string blocked=null)
        {
            var card=Card();
            Finish(card,ToolRow(card,pad,title,detail,action,run,available,blocked));
            bottom+=CardGap;
        }

        private void ProfilesPage()
        {
            Columns(delegate {
                var card=Card();
                string[] names=data.Names;
                ui.Label(card,"Профили на ПК",inset,pad,Inner-75,23,16,true);
                ui.Label(card,names.Length+" из "+BasiliskProfiles.Limit,RightEdge-75,pad,75,23,13,true,MouseUi.Muted,true);
                int y=pad+29;
                y+=ui.Note(card,"Выбор на ПК не переключает слот мыши.",inset,y,Inner)+gap;
                int first=Math.Max(0,Math.Min(data.Selected-2,names.Length-5));
                for (int i=first;i<Math.Min(names.Length,first+5);i++)
                {
                    int index=i;
                    string name=names[i];
                    bool current=index==data.Selected;
                    var nameButton=ui.Button(card,name,inset,y,Inner,38,delegate {
                        if (data.Selected==index) return;
                        RequestedLightPower=null;
                        data.Selected=index;
                        Edit();
                        Rebuild();
                    },MouseStyle.Mapping,current);
                    nameButton.Value=i+1;
                    nameButton.MappingAction=current ? "Выбран" : "Выбрать";
                    nameButton.AccessibleName=name+" · "+nameButton.MappingAction;
                    NocturneHelp.Bind(nameButton,()=>new HelpTopic("Профиль на ПК",name,"Память мыши не изменится."));
                    y+=42;
                }
                y=Rule(card,y+gap-4);
                y=ToolRow(card,y,names.Length>5 ? "Все профили и файлы" : "Управление профилями",
                    "Создание, копирование и импорт из JSON, .bslots или .synapse4.","Профили и файлы…",ManageProfiles);
                Finish(card,y);
            },delegate {
                if (!dual) bottom+=CardGap;
                var p=Profile;
                string detail=p.ApplicationPaths.Length==0 ? "Выберите программы, для которых нужны локальные команды или подсветка." :
                    "Привязано программ — "+p.ApplicationPaths.Length+". "+
                    (p.GameSlot>0 ? "При запуске включится слот "+p.GameSlot+"." : "Слот автоматически не меняется.")+
                    (p.GameChroma!=null ? " Настроен игровой эффект." : "");
                ToolCard("Приложения и игры",detail,"Приложения…",EditApplications);
                ToolCard("Профили в мыши","Запись копии в свободный слот и перенос настроек из памяти в черновик.",
                    "Память мыши →",()=>NavigateSection(7));
            });
        }

        private void EditApplications()
        {
            var screen=Screen.FromControl(this).WorkingArea;
            float factor=Math.Min(ui.Scale,Math.Min((screen.Width-16)/600f,(screen.Height-16)/412f));
            using (var dialog=new BasiliskApplicationDialog(data,factor))
            {
                if (dialog.ShowDialog(FindForm())!=DialogResult.OK) return;
                var draft=data.Copy();
                try
                {
                    draft.SetApplications(dialog.Paths);
                    draft.Current.GameChroma=dialog.GameChroma;
                    draft.Current.GameSlot=dialog.GameSlot;
                    if (!draft.Valid()) throw new ArgumentException("Проверьте привязки и настройки игрового профиля.");
                }
                catch (ArgumentException error)
                {
                    MessageBox.Show(FindForm(),error.Message,"Приложения и игры",MessageBoxButtons.OK,MessageBoxIcon.Warning);
                    return;
                }
                data=draft;
                Edit();
                Rebuild();
            }
        }

        private void MacrosPage()
        {
            Columns(delegate {
                var card=Card();
                var library=data.MacroLibrary ?? new BasiliskMacro[0];
                ui.Label(card,"Библиотека на ПК",inset,pad,Inner-75,23,16,true);
                ui.Label(card,library.Length+" из "+BasiliskProfiles.MacroLimit,RightEdge-75,pad,75,23,13,true,MouseUi.Muted,true);
                int y=pad+26;
                y+=ui.Note(card,library.Length==0 ? "Добавьте первый шаблон в библиотеку." :
                    "Правки шаблонов не меняют готовые назначения.",inset,y,Inner)+gap;
                foreach(var template in library.Take(4))
                {
                    y=Rule(card,y);
                    var name=ui.Put(card,new Label { Text=template.Name, Font=ui.Face(14,true),
                        ForeColor=MouseUi.Ink, BackColor=Color.Transparent, UseMnemonic=false,
                        AutoEllipsis=true, TextAlign=ContentAlignment.MiddleLeft },inset,y,Inner,22);
                    NocturneHelp.Bind(name,()=>new HelpTopic("Шаблон",template.Name,"Редактирование доступно в библиотеке."));
                    y+=22+gap;
                }
                if (library.Length>4) y+=ui.Note(card,"Ещё в библиотеке — "+(library.Length-4),inset,y,Inner)+gap;
                var open=ui.Button(card,"Библиотека…",inset,y,Inner,36,ManageMacros,MouseStyle.Secondary);
                NocturneHelp.Bind(open,()=>new HelpTopic("Библиотека на ПК","Создание и настройка шаблонов.",
                    "Для запуска назначьте макрос на кнопку."));
                Finish(card,y+36);
            },delegate {
                if (!dual) bottom+=CardGap;
                ToolCard("Действие на ПК","Выберите кнопку, затем «Изменить» → «Команды ПК» → «Макрос». Для запуска нужен открытый " + AppBrand.Name + ".",
                    "К кнопкам →",delegate { pcLayer=false; NavigateSection(0); });
                ToolCard("Аппаратные макросы",HasChanges ?
                    "Только просмотр. Для загрузки или назначения на №8 и №9 сохраните или отмените правки." :
                    "Загрузка в память и назначение на кнопку №8 или №9 выполняются отдельно.",
                    "Привязки макросов…",()=>OpenMemory(0,true),Receiver,MemoryBlock);
            });
        }

        private void ManageMacros()
        {
            var area=Screen.FromControl(this).WorkingArea;
            float factor=Math.Min(ui.Scale,Math.Min((area.Width-16)/590f,(area.Height-16)/478f));
            if (BasiliskMacroLibraryDialog.Manage(this,data,factor)) { Edit(); Rebuild(); }
        }

        private string MemoryBlock
        {
            get
            {
                if (WriteTask!=null) return "Дождитесь окончания записи.";
                if (Paused) return "Закройте Synapse для доступа к мыши.";
                if (Link=="USB") return "По USB доступно только чтение. Для записи нужен приёмник 2,4 ГГц.";
                if (!Receiver) return "Подключите приёмник 2,4 ГГц.";
                return null;
            }
        }

        private void OpenMemory(byte requestedSlot=0,bool showMacros=false)
        {
            if (!Receiver) return;
            var draft=loadError==null && data.Valid() ? data.Copy() : null;
            memorySnapshot=null;
            DeviceLightOn=null;
            var result=BasiliskMemoryDialog.Open(this,ui.Scale,task=>WriteTask=task,draft,
                requestedSlot,showMacros,HasChanges);
            if (Receiver) memorySnapshot=result;
            nextPowerRead=DateTime.MinValue;
            ClearResult();
            Rebuild();
        }

        private void SlotList()
        {
            var card=Card();
            var snapshot=Receiver ? memorySnapshot : null;
            ui.Label(card,"Слоты Basilisk",inset,pad,Inner-115,23,16,true);
            ui.Label(card,snapshot==null ? "5 слотов" : "Занято "+snapshot.Slots.Length+" из 5",
                RightEdge-115,pad,115,23,13,true,MouseUi.Muted,true);
            int y=pad+28;
            string detail=snapshot==null ? "Выберите слот или нажмите «Прочитать слоты», чтобы увидеть состояние памяти." :
                "Последний снимок. После смены слота на мыши обновите список.";
            y+=ui.Note(card,MemoryBlock ?? detail,inset,y,Inner,Receiver ? MouseUi.Muted : MouseUi.C(0xffcf80))+gap;
            for(byte id=1;id<=5;id++)
            {
                byte slot=id;
                bool active=snapshot!=null && snapshot.Active==id;
                bool occupied=snapshot!=null && snapshot.Slots.Contains(id);
                string state=snapshot==null ? "Не прочитан" : active ? "Активен" :
                    occupied ? (snapshot.FromPC[id-1] ? "Копия с ПК" : "Занят") :
                    id==1 ? "Защищён" : "Свободен";
                var item=ui.Button(card,"Слот "+id,inset,y,Inner,36,()=>OpenMemory(slot),
                    Receiver ? MouseStyle.Mapping : MouseStyle.Assignment,active);
                item.Value=id;
                item.MappingAction=state;
                item.AccessibleName="Слот "+slot+" · "+state;
                item.Enabled=Receiver;
                NocturneHelp.Bind(item,()=>item.Enabled ? new HelpTopic(item.AccessibleName,
                    "Сначала проверим слоты на приёмнике.","Для переключения или записи понадобится подтверждение.") :
                    WriteHelp("Память мыши",false));
                y+=39;
            }
            y=Rule(card,y+gap-3);
            string hint=HasChanges ? "Только просмотр. Для записи сохраните или отмените правки." :
                "Свободные слоты 2–5 подходят для копии. Запись и переключение требуют подтверждения.";
            y+=ui.Note(card,hint,inset,y,Inner,HasChanges ? MouseUi.C(0xffcf80) : MouseUi.Muted)+gap;
            var open=ui.Button(card,snapshot==null ? "Прочитать слоты" : "Обновить и открыть…",
                inset,y,Inner,36,()=>OpenMemory(),MouseStyle.Secondary);
            open.Enabled=Receiver;
            NocturneHelp.Bind(open,()=>Receiver ? new HelpTopic("Память мыши",detail,hint) :
                WriteHelp("Память мыши",false));
            Finish(card,y+36);
        }

        private void MemoryPage()
        {
            Columns(SlotList,delegate {
                if (!dual) bottom+=CardGap;
                var card=Card();
                bool canRead=Connected && !Paused && WriteTask==null;
                int y=ToolRow(card,pad,"С ПК в активный слот","Сравните сохранённый профиль с мышью и проверьте отличия до записи.",
                    "Сравнить с мышью…",CompareSavedProfile,Receiver && !HasChanges,
                    MemoryBlock ?? (HasChanges ? "Сначала сохраните или отмените правки." : null));
                y=Rule(card,y+gap);
                y=ToolRow(card,y,"Из мыши в черновик","Выберите настройки для переноса. Память мыши не изменится.",
                    "Из памяти мыши",BeginTransfer,canRead,Paused ? "Закройте Synapse." : "Нужен USB или приёмник.");
                y=Rule(card,y+gap);
                y=ToolRow(card,y,"Резервная копия","Создайте файл .bslots или сравните его с памятью мыши.",
                    "Копия и сравнение…",()=>BasiliskSlotBackupDialog.Open(FindForm(),ui.Scale),Receiver,MemoryBlock);
                y=Rule(card,y+gap);
                y=ToolRow(card,y,"Из файла в профиль","Импорт на ПК из JSON, .bslots или .synapse4.",
                    "Профили и файлы…",ManageProfiles);
                Finish(card,y);
            });
        }

        private void DiagnosticsPage()
        {
            var card=Card();
            int y=ToolRow(card,pad,"После сна и перезапуска",
                Receiver ? "Сравните восемь параметров до и после пробуждения. Настройки не изменятся." :
                "Для сверки нужен приёмник 2,4 ГГц. Ссылки поддержки доступны без подключения мыши.",
                Receiver ? "Сверить и проверить…" : "Поддержка…",()=>BasiliskServiceDialog.Open(FindForm(),ui.Scale),
                WriteTask==null,MemoryBlock);
            y=Rule(card,y+gap);
            y=ToolRow(card,y,"Измерение DPI","Необязательная проверка по листу А4, карте или линейке.",
                "Измерить DPI…",MeasureDpi,WriteTask==null,MemoryBlock);
            y=Rule(card,y+gap);
            string reason=LightTestBlock;
            y=ToolRow(card,y,"Проверка подсветки","Пройдите 13 точек по очереди. Esc завершает тест.",
                "Тест 13 точек…",TestLights,reason==null,reason);
            if (reason!=null)
            {
                y+=gap;
                var lights=ui.Button(card,"К подсветке →",RightEdge-138,y,138,26,()=>NavigateSection(3));
                NocturneHelp.Bind(lights,()=>new HelpTopic("Подсветка",reason,"Откройте настройки подсветки."));
                y+=26;
            }
            Finish(card,y);
        }
    }
}
