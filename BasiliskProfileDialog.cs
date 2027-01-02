using System;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace BarracudaOverlay
{
    internal sealed class BasiliskProfileDialog : Form
    {
        private readonly MouseUi ui;
        private readonly ListBox list;
        private readonly TextBox name;
        private readonly Label summary, status;
        private readonly MouseButton create, duplicate, remove, import, application;
        internal readonly BasiliskProfiles Draft;
        private bool updating;

        internal BasiliskProfileDialog(BasiliskProfiles source,float scale)
        {
            Draft=source.Copy();
            ui=new MouseUi(scale);
            AutoScaleMode=AutoScaleMode.None;
            StartPosition=FormStartPosition.CenterParent;
            FormBorderStyle=FormBorderStyle.None;
            ShowInTaskbar=false;
            BackColor=MouseUi.Page;
            DoubleBuffered=true;
            Text=AccessibleName="Профили Basilisk";
            ClientSize=new Size(ui.S(600),ui.S(460));
            using (var path=NocturneTheme.Rounded(ClientRectangle,ui.S(16))) Region=new Region(path);
            NocturneHelp.Install(this);
            ui.Label(this,"Профили на компьютере",20,13,490,32,20,true);
            ui.Button(this,"×",548,13,32,32,Close,MouseStyle.Close,false,21).AccessibleName="Закрыть";
            list=ui.Put(this,new ListBox {
                IntegralHeight=false, AccessibleName="Локальный профиль", Font=ui.Face(),
                BorderStyle=BorderStyle.None, BackColor=MouseUi.Inset, ForeColor=MouseUi.Ink,
                DrawMode=DrawMode.OwnerDrawFixed, ItemHeight=ui.S(33)
            },20,62,220,231);
            list.DrawItem+=DrawRow;
            name=ui.Put(this,new TextBox { AccessibleName="Имя профиля Basilisk",
                Font=ui.Face(15), ForeColor=MouseUi.Ink, BackColor=MouseUi.Inset,
                MaxLength=BasiliskProfiles.NameLimit, BorderStyle=BorderStyle.FixedSingle
            },260,66,320,30);
            summary=ui.Label(this,"",260,99,320,24,13,false,MouseUi.Muted);
            create=ActionButton("Новый",260,136,154,()=>{ if (CommitName()) Change(()=>Draft.Add(false),true); });
            duplicate=ActionButton("Дублировать",426,136,154,DuplicateSelected);
            ActionButton("Переименовать",260,180,154,()=>Change(()=>Draft.Rename(name.Text),false));
            remove=ActionButton("Удалить",426,180,154,DeleteSelected);
            import=ActionButton("Импорт…",260,224,154,Import);
            ActionButton("Экспорт JSON",426,224,154,Export);
            ActionButton("Значения для Synapse 4 (.txt)…",260,266,320,ExportWorksheet);
            ui.Label(this,"Действия, Chroma и слот",20,308,230,36,14,true);
            application=ActionButton("Приложения…",260,308,320,Link);
            NocturneHelp.Bind(application,"Привязка игры");
            status=ui.Label(this,"",20,354,560,28,13,false,MouseUi.Muted);
            ActionButton("Сбросить профиль",20,399,174,ResetSelected);
            ui.Button(this,"Отмена",302,398,120,38,Close,MouseStyle.Secondary);
            ui.Button(this,"В черновик",432,398,148,38,AcceptDraft,MouseStyle.Primary);
            list.SelectedIndexChanged+=delegate {
                if (updating || list.SelectedIndex<0) return;
                if (CommitName()) SelectProfile();
                else {
                    updating=true;
                    list.SelectedIndex=Draft.Selected;
                    updating=false;
                }
            };
            name.KeyDown+=(s,e)=>{
                if (e.KeyCode!=Keys.Enter) return;
                e.SuppressKeyPress=true;
                Change(()=>Draft.Rename(name.Text),false);
            };
            RefreshList();
        }

        private MouseButton ActionButton(string text,int x,int y,int w,Action action)
        {
            var button=ui.Button(this,text,x,y,w,36,action,MouseStyle.Secondary);
            NocturneHelp.Bind(button,"Профили");
            return button;
        }

        private void DrawRow(object sender,DrawItemEventArgs e)
        {
            if (e.Index<0) return;
            bool active=(e.State & DrawItemState.Selected)!=0;
            using (var b=new SolidBrush(active ? MouseUi.C(0x26361e) : MouseUi.Inset))
                e.Graphics.FillRectangle(b,e.Bounds);
            MouseUi.TextAt(e.Graphics,list.Items[e.Index].ToString(),list.Font,
                Rectangle.Inflate(e.Bounds,-ui.S(10),0),active ? MouseUi.Green : MouseUi.Ink,TextFormatFlags.EndEllipsis);
        }

        private void SelectProfile()
        {
            if (list.SelectedIndex<0) return;
            Draft.Selected=list.SelectedIndex;
            name.Text=Draft.Names[Draft.Selected];
            var p=Draft.Current;
            int count=p.ApplicationPaths.Length;
            application.Text=application.AccessibleName=count==0 ? "Приложения…  ·  Без ограничений" :
                "Приложения…  ·  Выбрано "+count+(p.GameSlot>0 ? "  ·  Слот "+p.GameSlot : "");
            summary.Text=p.X[p.Stage]+(p.Split ? " × "+p.Y[p.Stage] : "")+" DPI   ·   "+
                (p.FreeSpin ? "Свободный ход" : p.Smart ? "Smart-Reel" : "С отсечками");
            status.ForeColor=MouseUi.Muted;
            status.Text="Профилей "+Draft.Profiles.Length+" из "+BasiliskProfiles.Limit+". Для записи на ПК нажмите «Сохранить» в настройках.";
        }

        private void RefreshList()
        {
            updating=true;
            list.BeginUpdate();
            list.Items.Clear();
            list.Items.AddRange(Draft.Names);
            list.SelectedIndex=Draft.Selected;
            list.EndUpdate();
            updating=false;
            SelectProfile();
            remove.Enabled=list.Items.Count>1;
            create.Enabled=duplicate.Enabled=import.Enabled=list.Items.Count<BasiliskProfiles.Limit;
        }

        private void Change(Action action,bool editName)
        {
            try
            {
                action();
                RefreshList();
                if (editName) { name.Focus(); name.SelectAll(); }
            }
            catch (Exception ex) { Error(ex.Message); }
        }

        private void Error(string message)
        {
            status.ForeColor=MouseUi.C(0xffcf80);
            status.Text=message;
        }

        private bool CommitName()
        {
            try { Draft.Rename(name.Text); }
            catch (ArgumentException ex) { Error(ex.Message); name.Focus(); return false; }
            if (!Equals(list.Items[Draft.Selected],Draft.Names[Draft.Selected]))
            {
                updating=true;
                list.Items[Draft.Selected]=Draft.Names[Draft.Selected];
                updating=false;
            }
            return true;
        }

        private void AcceptDraft()
        {
            if (CommitName()) DialogResult=DialogResult.OK;
        }

        private void ResetSelected()
        {
            if (!CommitName()) return;
            if (MessageBox.Show(this,"Сбросить настройки профиля «"+Draft.Names[Draft.Selected]+
                "» в черновике? Частота, питание и память мыши останутся без изменений.",
                Text,MessageBoxButtons.YesNo,MessageBoxIcon.Question,MessageBoxDefaultButton.Button2)==DialogResult.Yes)
                Change(Draft.ResetCurrent,false);
        }

        private void Link()
        {
            if (!CommitName()) return;
            using (var dialog=new BasiliskApplicationDialog(Draft,ui.Scale))
            {
                dialog.ShowDialog(this);
                ApplyApplications(dialog);
            }
        }

        internal void ApplyApplications(BasiliskApplicationDialog dialog)
        {
            if (dialog.DialogResult!=DialogResult.OK) return;
            Change(()=>{
                Draft.SetApplications(dialog.Paths);
                Draft.Current.GameChroma=dialog.GameChroma;
                Draft.Current.GameSlot=dialog.GameSlot;
            },false);
        }

        private void DuplicateSelected()
        {
            if (!CommitName()) return;
            if (Draft.Current.HasApplications && MessageBox.Show(this,
                "Создать копию без привязок к EXE, переключения слота, эффекта Chroma и действий на ПК? В исходном профиле они сохранятся.",
                Text,MessageBoxButtons.YesNo,MessageBoxIcon.Question,MessageBoxDefaultButton.Button2)!=DialogResult.Yes) return;
            Change(()=>Draft.Add(true),true);
        }

        private void DeleteSelected()
        {
            if (MessageBox.Show(this,"Удалить профиль «"+Draft.Names[Draft.Selected]+"» из черновика?",
                Text,MessageBoxButtons.YesNo,MessageBoxIcon.Question,MessageBoxDefaultButton.Button2)==DialogResult.Yes)
                Change(Draft.RemoveCurrent,false);
        }

        private const string Filter="Профиль Basilisk в " + AppBrand.Name + " (*.json)|*.json";
        private void Import()
        {
            if (!CommitName()) return;
            using (var file=new OpenFileDialog { Filter="Профили Basilisk (*.json, *.synapse4, *.bslots)|*.json;*.synapse4;*.bslots|"+Filter+"|"+BasiliskSlotBackup.Filter,RestoreDirectory=true })
            {
                if (file.ShowDialog(this)!=DialogResult.OK) return;
                try
                {
                    if (String.Equals(Path.GetExtension(file.FileName),".synapse4",StringComparison.OrdinalIgnoreCase))
                    {
                        var items=BasiliskSynapseImport.Load(file.FileName);
                        var area=Screen.FromControl(this).WorkingArea;
                        var scale=Math.Min(ui.Scale,Math.Min((area.Width-16)/550f,(area.Height-16)/520f));
                        using (var preview=new SynapsePreviewDialog(items,scale,Draft))
                        {
                            if (preview.ShowDialog(this)!=DialogResult.OK) return;
                            preview.Apply(Draft);
                        }
                    }
                    else if (String.Equals(Path.GetExtension(file.FileName),".bslots",StringComparison.OrdinalIgnoreCase))
                    {
                        var backup=BasiliskSlotBackup.Load(file.FileName);
                        using (var dialog=new BasiliskSlotBackupDialog(ui.Scale,backup))
                            if (dialog.ShowDialog(this)!=DialogResult.OK) return;
                        Draft.ImportSlots(backup);
                    }
                    else Draft.ImportProfile(file.FileName);
                    RefreshList();
                }
                catch (InvalidDataException ex) { Error(ex.Message); }
                catch (Exception) { Error("Проверьте файл Basilisk. Поддерживаются JSON " + AppBrand.Name + " и экспорт Synapse 4."); }
            }
        }

        private void ExportWorksheet()
        {
            if (!CommitName()) return;
            try
            {
                string text=BasiliskSynapseExport.Worksheet(Draft);
                using (var file=new SaveFileDialog { Filter="Параметры для ручного переноса (*.txt)|*.txt",
                    Title="Сохранить значения для ручного переноса в Synapse 4",
                    DefaultExt="txt",AddExtension=true,FileName="basilisk-settings.txt",
                    RestoreDirectory=true,OverwritePrompt=false })
                {
                    if (file.ShowDialog(this)!=DialogResult.OK) return;
                    if (!String.Equals(Path.GetExtension(file.FileName),".txt",StringComparison.OrdinalIgnoreCase))
                        throw new InvalidDataException("Выберите новый текстовый файл .txt.");
                    if (File.Exists(file.FileName)) throw new IOException("Такой файл уже есть. Выберите другое имя.");
                    using (var output=new FileStream(file.FileName,FileMode.CreateNew,FileAccess.Write,FileShare.None))
                    using (var writer=new StreamWriter(output,new System.Text.UTF8Encoding(true))) writer.Write(text);
                    status.ForeColor=MouseUi.Green;
                    status.Text="Значения для ручного переноса в Synapse 4 сохранены.";
                }
            }
            catch (Exception ex) { Error(ex.Message); }
        }

        private void Export()
        {
            if (!CommitName()) return;
            using (var file=new SaveFileDialog { Filter=Filter,DefaultExt="json",AddExtension=true,
                FileName="basilisk-profile.json",RestoreDirectory=true,OverwritePrompt=true })
            {
                if (file.ShowDialog(this)!=DialogResult.OK) return;
                try
                {
                    Draft.ExportProfile(file.FileName);
                    status.ForeColor=MouseUi.Green;
                    status.Text="Профиль «"+Draft.Names[Draft.Selected]+"» экспортирован.";
                }
                catch (Exception ex) { Error(ex.Message); }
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

    internal sealed class BasiliskApplicationDialog : Form
    {
        private readonly MouseUi ui;
        private readonly BasiliskProfiles draft;
        private readonly ListBox list;
        private readonly Label status,slotHint,returnHint;
        private readonly MouseButton unlink, clear, chroma;
        private readonly MouseSelect slot;
        private readonly int originalSlot;
        private readonly string[] originalPaths;
        private readonly Func<string,bool> confirm;
        internal int GameSlot { get { return draft.Current.GameSlot; } }
        internal BasiliskChromaOptions GameChroma { get { return draft.Current.GameChroma; } }
        internal string[] Paths { get { return draft.Current.ApplicationPaths; } }

        internal BasiliskApplicationDialog(BasiliskProfiles source,float scale,Func<string,bool> confirm=null)
        {
            draft=source.Copy();
            originalSlot=GameSlot;
            originalPaths=Paths;
            this.confirm=confirm ?? Confirm;
            ui=new MouseUi(scale);
            AutoScaleMode=AutoScaleMode.None;
            StartPosition=FormStartPosition.CenterParent;
            FormBorderStyle=FormBorderStyle.None;
            ShowInTaskbar=false;
            BackColor=MouseUi.Page;
            DoubleBuffered=true;
            Text=AccessibleName="Приложения профиля";
            ClientSize=new Size(ui.S(600),ui.S(412));
            using (var path=NocturneTheme.Rounded(ClientRectangle,ui.S(16))) Region=new Region(path);
            NocturneHelp.Install(this);
            ui.Label(this,Text,20,13,490,32,20,true);
            ui.Button(this,"×",548,13,32,32,Close,MouseStyle.Close,false,21).AccessibleName="Закрыть";
            ui.Label(this,"Профиль «"+draft.Names[draft.Selected]+"»",20,49,560,24,14,true,MouseUi.Green);
            list=ui.Put(this,new ListBox {
                IntegralHeight=false, AccessibleName="Привязанные EXE", Font=ui.Face(),
                BorderStyle=BorderStyle.None, BackColor=MouseUi.Inset, ForeColor=MouseUi.Ink,
                DrawMode=DrawMode.OwnerDrawFixed, ItemHeight=ui.S(28), HorizontalScrollbar=true
            },20,78,560,102);
            list.DrawItem+=(s,e)=>{
                if (e.Index<0) return;
                bool active=(e.State & DrawItemState.Selected)!=0;
                using (var b=new SolidBrush(active ? MouseUi.C(0x26361e) : MouseUi.Inset))
                    e.Graphics.FillRectangle(b,e.Bounds);
                MouseUi.TextAt(e.Graphics,list.Items[e.Index].ToString(),list.Font,
                    Rectangle.Inflate(e.Bounds,-ui.S(10),0),active ? MouseUi.Green : MouseUi.Ink);
            };
            var add=ui.Button(this,"Добавить EXE…",20,188,178,34,Choose,MouseStyle.Secondary);
            unlink=ui.Button(this,"Отвязать",211,188,178,34,Unlink,MouseStyle.Secondary);
            clear=ui.Button(this,"Отвязать все",402,188,178,34,()=>{ draft.LinkApplication(null); RefreshPaths(0); },MouseStyle.Secondary);
            foreach (var b in new[]{add,unlink,clear}) NocturneHelp.Bind(b,"Привязка игры");
            status=ui.Label(this,"",20,225,560,24,13,false,MouseUi.Muted);
            ui.Label(this,"Слот мыши для всех EXE",20,254,235,36,14,true);
            slot=ui.Select(this,"Слот мыши для всех EXE",new[]{"Не менять","Слот 1","Слот 2","Слот 3","Слот 4","Слот 5"},
                GameSlot,264,254,316,i=>{
                    draft.Current.GameSlot=draft.Current.HasApplications && i>0 ? i : 0;
                    UpdateSlotHint();
                });
            NocturneHelp.Bind(slot,()=>new HelpTopic("Переключение слота",
                "Выберите занятый слот. Настройки в памяти мыши не перезаписываются.",
                "После выбора нажмите «Готово», «В черновик» и сохраните настройки."));
            slotHint=ui.Label(this,"",20,294,560,22,13,false,MouseUi.Muted);
            returnHint=ui.Label(this,"В других окнах вернётся прежний слот. При запущенном Synapse переключение на паузе.",
                20,317,560,22,13,false,MouseUi.Muted);
            chroma=ui.Button(this,"Эффект Chroma…",20,352,264,38,ConfigureChroma,MouseStyle.Secondary);
            ui.Button(this,"Отмена",302,352,120,38,Close,MouseStyle.Secondary);
            ui.Button(this,"Готово",432,352,148,38,AcceptApplications,MouseStyle.Primary);
            list.SelectedIndexChanged+=delegate { unlink.Enabled=list.SelectedIndex>=0; };
            RefreshPaths(0);
        }

        private void UpdateSlotHint()
        {
            slotHint.Text=!draft.Current.HasApplications ? "Для автоматического переключения слота добавьте EXE." :
                GameSlot==0 ? "Для переключения при активации окна выберите занятый слот." :
                "При переходе в окно приложения включится слот "+GameSlot+", если он занят. Без перезаписи.";
            returnHint.Visible=GameSlot>0;
        }

        private bool Confirm(string message)
        {
            return MessageBox.Show(this,message,Text,MessageBoxButtons.YesNo,
                MessageBoxIcon.Question,MessageBoxDefaultButton.Button2)==DialogResult.Yes;
        }

        private void AcceptApplications()
        {
            var paths=Paths;
            if (GameSlot>0 && (GameSlot!=originalSlot || paths.Except(originalPaths,StringComparer.OrdinalIgnoreCase).Any()))
            {
                string message="Включить слот "+GameSlot+" для всех связанных EXE профиля «"+
                    draft.Names[draft.Selected]+"» ("+paths.Length+")?\r\n\r\n"+
                    "При переходе в окно приложения мышь переключится на этот слот, если он занят. "+
                    "Возможны изменения DPI, назначений кнопок и подсветки. Содержимое слота не перезаписывается.\r\n\r\n"+
                    "При уходе из приложения вернётся прежний слот. Пока работает Synapse, переключение приостановлено.\r\n\r\n"+
                    "Для включения нажмите «В черновик», затем «Сохранить» в настройках.";
                if (!confirm(message)) return;
            }
            DialogResult=DialogResult.OK;
        }

        private void ConfigureChroma()
        {
            var area=Screen.FromControl(this).WorkingArea;
            var scale=BasiliskChromaDialog.Fit(ui.Scale,area.Size);
            using (var dialog=new BasiliskChromaDialog(draft,scale,true,()=>new BasiliskCharge.DirectFrames()))
                if (dialog.ShowDialog(this)==DialogResult.OK) RefreshPaths(list.SelectedIndex);
        }

        private void RefreshPaths(int index)
        {
            var paths=Paths;
            list.BeginUpdate();
            list.Items.Clear();
            list.Items.AddRange(paths);
            list.HorizontalExtent=paths.Length==0 ? 0 : paths.Max(p=>MouseUi.Measure(p,list.Font))+ui.S(22);
            list.SelectedIndex=Math.Min(index,paths.Length-1);
            list.EndUpdate();
            unlink.Enabled=clear.Enabled=paths.Length>0;
            slot.Enabled=paths.Length>0;
            slot.SelectedIndex=GameSlot;
            UpdateSlotHint();
            chroma.Enabled=paths.Length>0;
            chroma.Text=chroma.AccessibleName=GameChroma==null ? "Эффект Chroma…" :
                "Chroma · "+BasiliskChromaOptions.Names[Array.IndexOf(BasiliskChromaOptions.Effects,GameChroma.Effect)]+"…";
            status.ForeColor=paths.Length==0 ? MouseUi.C(0xffcf80) : MouseUi.Muted;
            status.Text=paths.Length==0 ? "Без привязки действия выбранного профиля доступны во всех приложениях." :
                GameChroma!=null && !draft.UsesChroma ? "Включите живой эффект в разделе «Подсветка»." :
                "Действия и свой эффект доступны в окнах выбранных приложений.";
        }

        private void Choose()
        {
            using (var file=new OpenFileDialog { Filter="Игра или приложение (*.exe)|*.exe",
                Title="Выберите приложения профиля",RestoreDirectory=true,Multiselect=true })
                if (file.ShowDialog(this)==DialogResult.OK) AddPaths(file.FileNames);
        }

        internal void AddPaths(string[] paths)
        {
            try
            {
                int first=list.Items.Count;
                draft.SetApplications(Paths.Concat(paths).ToArray());
                RefreshPaths(first);
            }
            catch (ArgumentException ex)
            {
                status.ForeColor=MouseUi.C(0xffcf80);
                status.Text=ex.Message;
            }
        }

        private void Unlink()
        {
            int index=list.SelectedIndex;
            if (index<0) return;
            draft.UnlinkApplication((string)list.SelectedItem);
            RefreshPaths(index);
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
