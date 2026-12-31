using System;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using MacroChoice = BarracudaOverlay.BasiliskMacroLinkDialog.Choice;
using LibraryChoice = BarracudaOverlay.BasiliskMacroUploadDialog.Choice;

namespace BarracudaOverlay
{
    internal sealed class BasiliskMemoryDialog : Form
    {
        private const int DialogWidth=736, DialogHeight=430;
        private readonly MouseUi ui;
        private readonly MouseButton[] slots=new MouseButton[5];
        private readonly MouseButton macros,refresh,manage,apply,close;
        private readonly Label summary,heading,hint;
        private readonly TextBox details;
        private readonly Action<Task> track;
        private readonly Func<CancellationToken,BasiliskMemory> read;
        private readonly Func<BasiliskMemory,CancellationToken,string> references;
        private enum Operation { Switch, Copy, Remove, FromPC, Link, Library }
        private readonly Func<BasiliskMemory,byte,BasiliskMemory> change,copy,remove;
        private readonly BasiliskProfiles draft;
        private readonly Func<BasiliskMemory,byte,BasiliskProfiles,string> previewPc;
        private readonly Func<BasiliskMemory,byte,BasiliskProfiles,BasiliskMemory> writePc;
        private readonly Func<BasiliskMemory,int[]> macroIds;
        private readonly Func<BasiliskMemory,int[],MacroChoice> chooseLink;
        private readonly Func<BasiliskMemory,int,byte,int,int,BasiliskMemory> writeLink;
        private readonly Func<BasiliskMemory,BasiliskProfiles,LibraryChoice> chooseLibrary;
        private readonly Func<BasiliskMemory,BasiliskProfiles,int,int,BasiliskMemory> changeMacro;
        private int[] availableMacros;
        private bool pcReady;
        private readonly Func<string,bool> confirm;
        private CancellationTokenSource reading;
        private BasiliskMemory memory;
        private byte selected;
        private bool writing;

        private byte initialSlot;
        private bool startWithMacros,readOnly;

        internal static BasiliskMemory Open(Control source,float scale,Action<Task> track,BasiliskProfiles draft,
            byte focusSlot=0,bool showMacros=false,bool readOnly=false)
        {
            var area=Screen.FromControl(source).WorkingArea;
            scale=Math.Min(scale,Math.Min((area.Width-16)/(float)DialogWidth,(area.Height-16)/(float)DialogHeight));
            using (var dialog=new BasiliskMemoryDialog(scale,track,BasiliskCharge.ReadMemory,
                BasiliskCharge.SwitchMemory,BasiliskCharge.ReadMacroReferences,
                BasiliskCharge.CopyMemory,BasiliskCharge.RemoveMemoryCopy,draft,
                BasiliskCharge.PreviewPcSlot,BasiliskCharge.WritePcSlot,
                BasiliskCharge.MacroIds,BasiliskCharge.ApplyMacroLink,changeMacro:BasiliskCharge.ChangeMacro))
            {
                dialog.initialSlot=focusSlot;
                dialog.startWithMacros=showMacros;
                dialog.readOnly=readOnly;
                dialog.ShowDialog(source.FindForm());
                return dialog.memory;
            }
        }

        internal BasiliskMemoryDialog(float scale,Action<Task> track,Func<CancellationToken,BasiliskMemory> read,
            Func<BasiliskMemory,byte,BasiliskMemory> change,Func<BasiliskMemory,CancellationToken,string> references,
            Func<BasiliskMemory,byte,BasiliskMemory> copy,Func<BasiliskMemory,byte,BasiliskMemory> remove,
            BasiliskProfiles draft,Func<BasiliskMemory,byte,BasiliskProfiles,string> previewPc,
            Func<BasiliskMemory,byte,BasiliskProfiles,BasiliskMemory> writePc,
            Func<BasiliskMemory,int[]> macroIds,Func<BasiliskMemory,int,byte,int,int,BasiliskMemory> writeLink,
            Func<string,bool> confirm=null,Func<BasiliskMemory,int[],MacroChoice> chooseLink=null,
            Func<BasiliskMemory,BasiliskProfiles,int,int,BasiliskMemory> changeMacro=null,
            Func<BasiliskMemory,BasiliskProfiles,LibraryChoice> chooseLibrary=null)
        {
            this.track=track;
            this.read=read;
            this.change=change;
            this.copy=copy;
            this.remove=remove;
            this.draft=draft;
            this.previewPc=previewPc;
            this.writePc=writePc;
            this.macroIds=macroIds;
            this.writeLink=writeLink;
            this.chooseLink=chooseLink ?? ChooseLink;
            this.changeMacro=changeMacro;
            this.chooseLibrary=chooseLibrary ?? ChooseLibrary;
            this.references=references;
            this.confirm=confirm ?? Confirm;
            ui=new MouseUi(scale);
            AutoScaleMode=AutoScaleMode.None;
            StartPosition=FormStartPosition.CenterParent;
            FormBorderStyle=FormBorderStyle.None;
            ShowInTaskbar=false;
            BackColor=MouseUi.Page;
            Text=AccessibleName="Память Basilisk";
            ClientSize=new Size(ui.S(DialogWidth),ui.S(DialogHeight));
            using (var path=NocturneTheme.Rounded(ClientRectangle,ui.S(16))) Region=new Region(path);
            NocturneHelp.Install(this);
            ui.Label(this,Text,20,12,240,32,20,true);
            summary=ui.Label(this,"",270,14,446,28,14,true,MouseUi.Green,true);
            for (int i=0;i<slots.Length;i++)
            {
                byte id=(byte)(i+1);
                slots[i]=ui.Button(this,"Слот "+id,20,60+i*44,166,36,()=>SelectSlot(id),MouseStyle.Assignment);
            }
            macros=ui.Button(this,"Привязки макросов",20,292,166,38,()=>LoadData(true),MouseStyle.Assignment);
            NocturneHelp.Bind(macros,()=>new HelpTopic("Привязки макросов",
                "Показывает номера макросов, слоты, слои и кнопки.",
                "Откройте библиотеку для загрузки макроса с ПК, затем назначьте его на боковую кнопку."));
            heading=ui.Label(this,"",206,55,510,28,16,true);
            details=ui.Put(this,new TextBox { ReadOnly=true,Multiline=true,ScrollBars=ScrollBars.Vertical,
                BackColor=MouseUi.Inset,ForeColor=MouseUi.Ink,Font=ui.Face(),BorderStyle=BorderStyle.FixedSingle,
                AccessibleName="Сведения о памяти мыши" },206,92,510,238);
            hint=ui.Label(this,"",20,336,696,24,13,false,MouseUi.Muted);
            refresh=ui.Button(this,"Прочитать снова",20,372,166,38,()=>LoadData(false),MouseStyle.Secondary);
            manage=ui.Button(this,"Создать копию…",198,372,178,38,()=>Write(ManagementAction),MouseStyle.Secondary);
            NocturneHelp.Bind(manage,()=>ManagementAction==Operation.Library
                ? new HelpTopic("Библиотека макросов","Загрузка с ПК без запуска и назначения на кнопку.",
                    "Удалять можно только собственные макросы без привязок.")
                : ManagementAction==Operation.Copy
                ? new HelpTopic("Создать копию","Копирует настройки и ссылки на макросы из активного слота.",
                    "Выберите свободный слот с номером от 2 до 5.")
                : new HelpTopic("Освободить слот","Удаляет проверенную копию или профиль, записанный с ПК.",
                    "Слот 1 и активный профиль защищены."));
            close=ui.Button(this,"Закрыть",388,372,120,38,Close,MouseStyle.Secondary);
            apply=ui.Button(this,"Переключить слот…",520,372,196,38,()=>Write(PrimaryAction),MouseStyle.Primary);
            NocturneHelp.Bind(apply,()=>PrimaryAction==Operation.Link
                ? new HelpTopic("Назначить макрос","Кнопки №8 и №9 в обычном слое или Hypershift.",
                    "Можно назначить существующий макрос или вернуть заводское действие.")
                : PrimaryAction==Operation.FromPC
                ? new HelpTopic("Записать с ПК","Переносит настройки из текущего черновика в свободный слот.",
                    "Проверьте список настроек. Активный слот не изменится.")
                : new HelpTopic("Переключить слот","Меняет активный профиль в памяти мыши после подтверждения.",
                    "Для возврата выберите предыдущий слот и подтвердите переключение."));
            UpdateButtons();
            refresh.Enabled=false;
            Shown+=delegate { LoadData(false); };
        }

        private bool Assigned(byte id) { return memory!=null && memory.Slots.Contains(id); }
        private bool ShowingMacros { get { return selected==0 && availableMacros!=null; } }

        private Operation PrimaryAction
        {
            get
            {
                if (ShowingMacros) return Operation.Link;
                return selected>=2 && selected<=5 && !Assigned(selected) ? Operation.FromPC : Operation.Switch;
            }
        }

        private Operation ManagementAction
        {
            get
            {
                if (ShowingMacros) return Operation.Library;
                return Assigned(selected) && selected!=memory.Active ? Operation.Remove : Operation.Copy;
            }
        }

        private bool CanWrite(Operation action)
        {
            if (readOnly || writing || reading!=null || memory==null || !Assigned(memory.Active)) return false;
            if (action==Operation.Link) return ShowingMacros &&
                (availableMacros.Length>0 || BasiliskCharge.HasMissingSideLink(memory));
            if (action==Operation.Library) return ShowingMacros && changeMacro!=null;
            if (selected<1 || selected>5 || selected==memory.Active) return false;
            if (action==Operation.Switch) return Assigned(selected);
            if (selected==1) return false;
            if (action==Operation.FromPC) return !Assigned(selected) && pcReady;
            return action==Operation.Copy ? !Assigned(selected) && String.IsNullOrEmpty(memory.CopyBlock)
                                          : Assigned(selected) && memory.Removable[selected-1];
        }

        private void UpdateButtons()
        {
            bool idle=reading==null && !writing;
            bool ready=memory!=null && idle;
            if (ready && readOnly) hint.Text="Только просмотр. Для изменений сначала сохраните или отмените правки профиля на ПК.";
            close.Enabled=!writing;
            refresh.Enabled=idle;
            macros.Enabled=ready;
            macros.SetSelected(memory!=null && selected==0);
            manage.Text=manage.AccessibleName=ManagementAction==Operation.Library ? "Библиотека…" :
                ManagementAction==Operation.Copy ? "Создать копию…" : "Освободить слот…";
            manage.Enabled=CanWrite(ManagementAction);
            apply.Text=apply.AccessibleName=PrimaryAction==Operation.Link ? "Назначить…" :
                PrimaryAction==Operation.FromPC ? "Записать с ПК…" : "Переключить слот…";
            apply.Enabled=CanWrite(PrimaryAction);
            summary.Text=memory==null ? (idle ? "Активный слот неизвестен" : "Читаем память мыши…") :
                "Активный слот "+memory.Active+"     ·     Занято "+memory.Slots.Length+" из 5";
            for (int i=0;i<slots.Length;i++)
            {
                byte id=(byte)(i+1);
                var button=slots[i];
                button.Text=button.AccessibleName="Слот "+id+(memory==null ? "" : "  ·  "+
                    (id==memory.Active ? "Активен" : Assigned(id) ? "Занят" : "Свободен"));
                button.Enabled=ready;
                button.SetSelected(selected==id);
            }
        }

        private void SelectSlot(byte id)
        {
            selected=id;
            availableMacros=null;
            pcReady=false;
            heading.Text="Слот "+id+(id==memory.Active ? " · текущий профиль" : " · просмотр");
            if (Assigned(id))
            {
                bool fromPC=memory.FromPC[id-1];
                details.Text=(fromPC ? "Профиль записан с ПК.\r\n\r\n" : "")+memory.Details[id-1];
                if (id==memory.Active)
                    hint.Text=memory.Slots.Length==5 ? "Все слоты заняты. Для просмотра выберите слот слева." :
                        "Для записи с ПК или копирования выберите свободный слот с номером от 2 до 5.";
                else hint.Text=id==1 ? "Слот 1 защищён от удаления." :
                    !memory.Removable[id-1] ? "Этот профиль защищён от удаления." :
                    fromPC ? "При освобождении слота профиль будет удалён из памяти мыши." :
                    "Это проверенная копия. Её можно удалить, не меняя активный слот.";
            }
            else if (id==1) details.Text=hint.Text="Слот 1 защищён от записи.";
            else
            {
                heading.Text="Слот "+id+" · свободен";
                if (!String.IsNullOrEmpty(memory.CopyBlock))
                {
                    details.Text=memory.CopyBlock;
                    hint.Text="Копирование и запись с ПК недоступны.";
                }
                else
                {
                    details.Text="Записать с ПК\r\n"+PcPreview(id)+"\r\n\r\nСоздать копию\r\n"+
                        "Настройки и ссылки на макросы из активного слота "+memory.Active+".\r\n"+
                        memory.Details[memory.Active-1];
                    hint.Text=pcReady ? "После записи активным останется слот "+memory.Active+"." :
                        "Запись с ПК недоступна. Можно создать копию активного слота "+memory.Active+".";
                }
            }
            UpdateButtons();
        }

        private string PcPreview(byte id)
        {
            if (draft==null) return "Черновик недоступен. Проверьте профиль на ПК.";
            try
            {
                string text=previewPc(memory,id,draft);
                pcReady=!String.IsNullOrWhiteSpace(text);
                return pcReady ? text : "Не удалось проверить настройки черновика.";
            }
            catch (IOException ex) { return ex.Message; }
            catch (ArgumentException ex) { return ex.Message; }
        }

        private async void LoadData(bool showMacros)
        {
            if (writing || reading!=null) return;
            if (!showMacros) memory=null;
            selected=0;
            availableMacros=null;
            heading.Text=showMacros ? "Привязки аппаратных макросов" : "Профили в мыши";
            details.Text=showMacros ? "Сверяем назначения в обоих слоях всех занятых слотов…" :
                "Проверяем список слотов и считываем настройки…";
            hint.Text="Чтение можно прервать, закрыв окно.";
            reading=new CancellationTokenSource();
            var token=reading.Token;
            UpdateButtons();
            try
            {
                if (showMacros)
                {
                    var text=await Task.Run(()=>references(memory,token),token);
                    if (token.IsCancellationRequested) return;
                    availableMacros=macroIds(memory);
                    details.Text=text;
                    hint.Text=memory.Catalog!=null && !memory.Catalog.Complete ? "Список неполный. Прочитайте привязки ещё раз." :
                        BasiliskCharge.HasMissingSideLink(memory) ? "Для отсутствующего макроса выберите «Назначить…» и верните заводское действие." :
                        availableMacros.Length==0 ? "Нет макросов для назначения. Загрузите макрос через «Библиотека…»." :
                        "Можно назначить загруженный макрос или макрос активного слота на кнопку №8 или №9.";
                }
                else
                {
                    var result=await Task.Run(()=>read(token),token);
                    if (token.IsCancellationRequested) return;
                    memory=result;
                    SelectSlot(initialSlot>=1 && initialSlot<=5 ? initialSlot : memory.Active);
                    initialSlot=0;
                }
            }
            catch (Exception ex) { if (!token.IsCancellationRequested) ShowError(ex); }
            finally
            {
                reading.Dispose();
                reading=null;
                if (!IsDisposed) UpdateButtons();
            }
            if (startWithMacros && memory!=null && !IsDisposed && !token.IsCancellationRequested)
            {
                startWithMacros=false;
                LoadData(true);
            }
        }

        private void ShowError(Exception ex)
        {
            memory=null;
            selected=0;
            availableMacros=null;
            heading.Text="Не удалось подтвердить состояние памяти";
            details.Text=ex.Message;
            hint.Text="Проверьте подключение и нажмите «Прочитать снова».";
        }

        private bool Confirm(string message)
        {
            return MessageBox.Show(this,message,Text,MessageBoxButtons.YesNo,
                MessageBoxIcon.Question,MessageBoxDefaultButton.Button2)==DialogResult.Yes;
        }

        private MacroChoice ChooseLink(BasiliskMemory source,int[] ids)
        {
            using (var dialog=new BasiliskMacroLinkDialog(ui.Scale,source,ids,BasiliskCharge.PreviewMacroLink))
                return dialog.ShowDialog(this)==DialogResult.OK ? dialog.Selection : null;
        }

        private LibraryChoice ChooseLibrary(BasiliskMemory source,BasiliskProfiles profiles)
        {
            using (var dialog=new BasiliskMacroUploadDialog(ui.Scale,source,profiles,
                BasiliskCharge.OwnMacroIds(source),BasiliskCharge.PreviewMacroUpload))
                return dialog.ShowDialog(this)==DialogResult.OK ? dialog.Selection : null;
        }

        private string Confirmation(Operation action,BasiliskMemory expected,byte target)
        {
            if (action==Operation.Switch)
                return "Переключить мышь со слота "+expected.Active+" на слот "+target+"?\r\n\r\n"+
                    "Могут измениться DPI, назначения кнопок и подсветка. Профиль на ПК останется прежним.";
            string message;
            if (action==Operation.FromPC)
                message="Записать черновик профиля «"+draft.Names[draft.Selected]+"» с ПК в свободный слот "+target+"?\r\n\r\n"+
                    "В мышь попадут только настройки из предпросмотра. Из подсветки переносятся статичные цвета и яркость.\r\n\r\n"+
                    "Макросы не изменятся. Назначения макросов, Hypershift и кнопок с локальными командами "+
                    "останутся как в слоте "+expected.Active+".";
            else if (action==Operation.Copy)
                message="Скопировать настройки и ссылки на макросы из активного слота "+expected.Active+" в свободный слот "+target+"?";
            else if (expected.FromPC[target-1])
                message="Освободить слот "+target+"?\r\n\r\nПрофиль, записанный с ПК, будет удалён из памяти мыши. "+
                    "Настройки на ПК останутся без изменений.";
            else message="Удалить проверенную копию из слота "+target+"?\r\n\r\nСлот "+target+" станет свободным.";
            return message+"\r\n\r\nАктивным останется слот "+expected.Active+".";
        }

        private async void Write(Operation action)
        {
            if (!CanWrite(action)) return;
            var expected=memory;
            byte target=selected;
            MacroChoice link=null;
            LibraryChoice library=null;
            if (action==Operation.Link)
            {
                link=chooseLink(expected,availableMacros);
                if (link==null) return;
                target=expected.Active;
            }
            else if (action==Operation.Library)
            {
                try { library=chooseLibrary(expected,draft); }
                catch (IOException ex) { details.Text=ex.Message; return; }
                if (library==null) return;
                target=expected.Active;
            }
            else if (!confirm(Confirmation(action,expected,target))) return;
            writing=true;
            hint.Text="Проверяем память и применяем изменения. Оставьте мышь включённой.";
            UpdateButtons();
            var task=WriteAndCheck(expected,target,action,link,library);
            track(task);
            try { await task; }
            finally
            {
                track(null);
                writing=false;
                if (!IsDisposed) UpdateButtons();
            }
        }

        private async Task WriteAndCheck(BasiliskMemory expected,byte target,Operation action,MacroChoice link,
            LibraryChoice library)
        {
            try
            {
                var result=await Task.Run(()=>{
                    switch (action)
                    {
                        case Operation.Switch: return change(expected,target);
                        case Operation.Copy: return copy(expected,target);
                        case Operation.FromPC: return writePc(expected,target,draft);
                        case Operation.Link: return writeLink(expected,link.Key,link.Layer,link.Id,link.Playback);
                        case Operation.Library: return changeMacro(expected,draft,library.Index,library.RemoveId);
                        case Operation.Remove: return remove(expected,target);
                        default: throw new InvalidOperationException();
                    }
                });
                if (IsDisposed) return;
                var wanted=action==Operation.Copy || action==Operation.FromPC ? expected.Slots.Concat(new[]{target}) :
                    action==Operation.Remove ? expected.Slots.Where(id=>id!=target) : expected.Slots;
                if (result==null || result.Path!=expected.Path ||
                    result.Active!=(action==Operation.Switch ? target : expected.Active) ||
                    (action==Operation.FromPC && !result.FromPC[target-1]) ||
                    (action==Operation.Library && result.Catalog==null) ||
                    !result.Slots.OrderBy(id=>id).SequenceEqual(wanted.OrderBy(id=>id)))
                    throw new IOException(action==Operation.Library ? "Мышь не подтвердила изменение библиотеки макросов." :
                        "Мышь не подтвердила изменение слота "+target+".");
                memory=result;
                SelectSlot(target);
                if (action==Operation.Library)
                {
                    hint.Text=(library.RemoveId>0 ? "Макрос удалён." : "Макрос загружен без запуска.")+
                        " Откройте «Привязки макросов» снова.";
                    return;
                }
                hint.Text=action==Operation.Link ? "Слот "+target+" · №"+(link.Key+1)+" · "+
                    (link.Layer==0 ? "Обычный слой" : "Hypershift")+" · "+
                    (link.Id==0 ? "Заводское действие восстановлено." : "Назначен макрос №"+link.Id+".") :
                    action==Operation.Switch ? "Мышь подтвердила переключение на слот "+target+"." :
                    action==Operation.Copy ? "Настройки слота "+expected.Active+" скопированы в слот "+target+"." :
                    action==Operation.FromPC ? "Профиль с ПК записан в слот "+target+". Активным остался слот "+memory.Active+"." :
                    "Слот "+target+" освобождён. Активным остался слот "+memory.Active+".";
            }
            catch (Exception ex) { if (!IsDisposed) ShowError(ex); }
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            base.OnFormClosing(e);
            if (writing) e.Cancel=true;
            else if (!e.Cancel && reading!=null) reading.Cancel();
        }

        protected override bool ProcessCmdKey(ref Message msg,Keys keyData)
        {
            if (keyData!=Keys.Escape) return base.ProcessCmdKey(ref msg,keyData);
            if (!writing) Close();
            return true;
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing && !IsDisposed)
            {
                if (reading!=null) reading.Cancel();
                ui.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}
