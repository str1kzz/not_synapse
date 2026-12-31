using System;
using System.Drawing;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace BarracudaOverlay
{
    internal sealed partial class NocturneMousePage : NocturneResponsiveScrollPanel
    {
        private void Pick(int i) { ClearResult(); key = i; Rebuild(); }

        private string Assignment(int index)
        {
            var local=Profile.Local(index);
            if (local!=null && local.Kind=="shift") return "Модификатор ПК";
            if (pcLayer) return local!=null && local.Shifted!=null ? local.Shifted.Title : "Как в основном";
            return local==null ? BasiliskActions.Name(Profile.Bindings[index]) : "ПК · "+local.Title;
        }

        private void Buttons()
        {
            var p=Profile;
            var local=p.Local(key);
            bool modifier=key!=0 && key==p.ShiftKey;
            bool stackReset=width<495;
            int resetWidth=137;
            int modeWidth=stackReset ? width : Math.Min(440,width-resetWidth-8);
            var modes=ui.Put(content,new MousePanel(ui.S(10),MouseUi.Inset,MouseUi.Line),0,bottom,modeWidth,38);
            int segment=(modeWidth-6)/3;
            var primary=ui.Button(modes,"Основной",3,3,segment,32,delegate { pcLayer=false; Rebuild(); },
                MouseStyle.Segment,!pcLayer,small ? 12 : 13);
            NocturneHelp.Bind(primary,"Назначения кнопок");
            var hardware=ui.Button(modes,"Hypershift…",segment+3,3,segment,32,delegate {
                if (!Receiver) return;
                BasiliskHypershiftDialog.Open(this,ui.Scale,key,task=>WriteTask=task);
                Rebuild();
            },MouseStyle.Segment,false,small ? 12 : 13);
            hardware.Enabled=Receiver;
            NocturneHelp.Bind(hardware,()=>hardware.Enabled
                ? new HelpTopic("Hypershift в мыши","Сравните оба слоя и выберите действие при удержании модификатора.",
                    "Для модификатора подойдут кнопки №3, 6, 7, 8 и 9 с заводскими действиями в обоих слоях.",NocturneIcon.Mouse)
                : WriteHelp("Hypershift в мыши",false));
            var pc=ui.Button(modes,"Слой ПК",2*segment+3,3,segment,32,
                delegate { pcLayer=true; Rebuild(); },MouseStyle.Segment,pcLayer,small ? 12 : 13);
            NocturneHelp.Bind(pc,()=>new HelpTopic("Второй слой на ПК",
                "Назначьте действие на ПК в основном слое и выберите другую кнопку для удержания.",
                "Слой работает при запущенном приложении и закрытом Synapse."));
            var resetLayer=ui.Button(content,"Сбросить слой…",
                width-resetWidth,bottom+(stackReset ? 42 : 2),resetWidth,34,ConfirmLayerReset,MouseStyle.Secondary);
            resetLayer.Enabled=LayerKeys().Length>0;
            NocturneHelp.Bind(resetLayer,()=>new HelpTopic("Сброс слоя в черновике",
                pcLayer ? "Убирает все дополнительные действия второго слоя ПК." :
                    "Возвращает стандартные назначения и удаляет команды обоих слоёв ПК в этом профиле.",
                "Требуется подтверждение. Память мыши не меняется."));
            bottom+=(stackReset ? 76 : 38)+CardGap;
            if (pcLayer || !Receiver)
            {
                string sectionHint=pcLayer ?
                    (p.ShiftKey==0 ? "Выберите свободную кнопку для удержания. " : "Для второго слоя удерживайте №"+(p.ShiftKey+1)+". ")+
                    "Команды ПК работают при открытом not_synapse без Synapse." :
                    Paused ? "Закройте Synapse для работы с Hypershift." :
                    "Для Hypershift нужен приёмник 2,4 ГГц. Остальные назначения можно настроить на ПК.";
                bottom+=ui.Note(content,sectionHint,1,bottom,width-2)+gap;
            }

            bool wide=width>=690;
            int leftWidth=wide ? (int)(width*.46) : width;
            int rightWidth=wide ? width-leftWidth-CardGap : width;
            int rowHeight=wide ? (compact ? 30 : 35) : 32;
            int listHeight=13*rowHeight+16;
            int leftHeight=wide ? listHeight : 277;
            bool showModifier=pcLayer && (local==null || modifier);
            bool canReset=key>0 && LayerKeys().Contains(key);
            string title=(key+1)+". "+BasiliskProfile.Buttons[key];
            string name=Assignment(key);
            string detail=key==0 ? "Левый клик закреплён" :
                showModifier && !modifier ? "Нужно основное действие на ПК" : name;
            int textWidth=Math.Max(MouseUi.Measure(title,ui.Face(14,true)),MouseUi.Measure(detail,ui.Face(13)));
            bool inline=!showModifier && !canReset && textWidth<=ui.S(leftWidth-2*inset-114);
            int labelsWidth=leftWidth-2*inset-(inline ? 114 : 0);
            var art=ui.Put(content,new MousePanel(ui.S(14),MouseUi.Card,MouseUi.Line),
                0,bottom,leftWidth,leftHeight);
            var view=ui.Put(art,new BasiliskPreview(p,key,Pick),6,4,leftWidth-12,leftHeight-108);
            NocturneHelp.Bind(view,"Схема кнопок мыши");
            int y=leftHeight-(inline ? 62 : 103);
            ui.Label(art,title,inset,y,labelsWidth,23,14,true);
            if (canReset)
            {
                var reset=ui.Button(art,"Сбросить",inset,y+52,96,35,ResetButton,MouseStyle.Secondary);
                NocturneHelp.Bind(reset,()=>new HelpTopic("Сброс кнопки №"+(key+1),
                    pcLayer ? "Убирает только альтернативное действие этой кнопки." :
                    "Возвращает только эту кнопку к стандартному назначению в черновике.",
                    "Остальные кнопки не меняются."));
            }
            ui.Label(art,detail,inset,y+23,labelsWidth,20,13,false,key==0 ? MouseUi.Muted : MouseUi.Green);
            y=leftHeight-51;
            string label=key==0 || !showModifier ? "Изменить" : modifier ? "Снять модификатор" :
                p.ShiftKey!=0 ? "К кнопке №"+(p.ShiftKey+1) : "Включать слой";
            int actionWidth=inline ? 104 : Math.Min(leftWidth-2*inset-104,showModifier ? 175 : 134);
            var edit=ui.Button(art,label,leftWidth-inset-actionWidth,y,actionWidth,35,delegate {
                if (!showModifier) EditButton();
                else if (p.ShiftKey!=0 && !modifier) Pick(p.ShiftKey);
                else ToggleShift();
            },MouseStyle.Secondary);
            edit.AccessibleName=label+" · "+title+". "+name;
            edit.Enabled=key!=0;
            NocturneHelp.Bind(edit,()=>key==0 ? LockedClick() : showModifier ?
                new HelpTopic("Модификатор второго слоя","Удерживайте эту кнопку для второго слоя команд на ПК.",
                    "Назначение модификатора попадёт в общую проверку изменений.") :
                new HelpTopic(title,name,pcLayer ? "Изменить альтернативную команду при удержании." :
                    "Выберите встроенное действие или команду ПК. Сохранение выполняется для всего черновика."));

            if (!wide) bottom+=leftHeight+CardGap;
            var rows=ui.Put(content,new MousePanel(ui.S(14),MouseUi.Card,MouseUi.Line),
                width-rightWidth,bottom,rightWidth,listHeight);
            for (int i=0;i<p.Bindings.Length;i++)
            {
                int index=i;
                var row=ui.Button(rows,BasiliskProfile.Buttons[i],7,8+i*rowHeight,rightWidth-14,rowHeight,
                    delegate {
                        Pick(index);
                        if (index>0 && (!pcLayer || p.Local(index)!=null && index!=p.ShiftKey)) EditButton();
                    },MouseStyle.Mapping,key==i,rightWidth<400 ? 12 : 13);
                row.Value=i+1;
                row.MappingAction=Assignment(index);
                row.AccessibleName="№"+(i+1)+" "+row.Text+" · "+row.MappingAction;
                NocturneHelp.Bind(row,()=>index==0 ? LockedClick() : pcLayer && (p.Local(index)==null || index==p.ShiftKey) ?
                    HelpTopics.Locked("Слой ПК","Для второй команды нужна основная команда ПК.",
                        "Назначьте её в основном слое. Свободную кнопку можно использовать для включения слоя.") :
                    new HelpTopic(BasiliskProfile.Buttons[index],"В черновике — "+Assignment(index)+".",
                        "Нажмите на строку, чтобы открыть редактор.",NocturneIcon.Mouse));
            }
            bottom+=listHeight;
            string hint=key==4 ? "Назначение в черновике может отличаться от макроса в мыши. Перезапись неизвестных назначений заблокирована." :
                "Схема выбирает кнопку, строка открывает редактор. №11 находится на дне мыши.";
            bottom+=6+ui.Note(content,hint,1,bottom+6,width-2);
        }

        private int[] LayerKeys()
        {
            var defaults=BasiliskProfile.DefaultBindings();
            return Enumerable.Range(1,defaults.Length-1).Where(i=>{
                var local=Profile.Local(i);
                return pcLayer ? local!=null && local.Shifted!=null :
                    local!=null || Profile.Bindings[i]!=defaults[i];
            }).ToArray();
        }

        private void ConfirmLayerReset()
        {
            int count=LayerKeys().Length;
            if (count==0) return;
            string detail=pcLayer ? "Удалить все дополнительные действия второго слоя ПК? Основные команды и модификатор останутся." :
                "Вернуть стандартные действия? Команды обоих слоёв ПК, включая модификатор, будут удалены из черновика.";
            if (MessageBox.Show(FindForm(),detail+"\n\nЗатронуто кнопок — "+count+
                ". Память мыши останется без изменений.", "Сброс слоя в текущем профиле",
                MessageBoxButtons.YesNo,MessageBoxIcon.Question,MessageBoxDefaultButton.Button2)==DialogResult.Yes)
                ResetLayer();
        }

        private void ResetLayer()
        {
            var defaults=BasiliskProfile.DefaultBindings();
            foreach(int index in LayerKeys())
                if(pcLayer) data.SetShifted(index,null);
                else Profile.Assign(index,defaults[index]);
            Edit();
            Rebuild();
        }

        private void ResetButton()
        {
            if (key==0) return;
            var local=Profile.Local(key);
            if (!pcLayer && local!=null && MessageBox.Show(FindForm(),
                "Сбросить №"+(key+1)+"? Команды этой кнопки на ПК в обоих слоях будут удалены из черновика.",
                "Сброс одной кнопки",MessageBoxButtons.YesNo,MessageBoxIcon.Question,
                MessageBoxDefaultButton.Button2)!=DialogResult.Yes) return;
            if (pcLayer) data.SetShifted(key,null);
            else Profile.Assign(key,BasiliskProfile.DefaultBindings()[key]);
            Edit();
            Rebuild();
        }

        private void ToggleShift()
        {
            if (key<=0) return;
            if (Profile.ShiftKey==key) data.SetLocal(key,null);
            else if (Profile.ShiftKey==0 && Profile.Local(key)==null) data.SetShift(key);
            Edit();
            Rebuild();
        }

        private void EditButton()
        {
            if (key<=0) return;
            bool shifted=pcLayer;
            var normal=Profile.Local(key);
            if (shifted && (normal==null || normal.Kind=="shift")) return;
            var binding=(shifted ? normal.Shifted : normal) ?? new BasiliskLocalBinding {Key=key};
            var draft=data.Copy();
            var area=Screen.FromControl(this).WorkingArea;
            float scale=Math.Min(ui.Scale,Math.Min((area.Width-16)/568f,(area.Height-16)/(shifted ? 524f : 568f)));
            int? builtIn=shifted ? (int?)null : normal==null ? Profile.Bindings[key] : normal.Previous;
            using (var dialog=new BasiliskLocalDialog(binding,scale,draft,shifted,builtInAction:builtIn))
            {
                if (dialog.ShowDialog(FindForm())!=DialogResult.OK) return;
                if (dialog.BuiltInSelection.HasValue)
                {
                    int action=dialog.BuiltInSelection.Value;
                    if (normal==null || normal.ActionId!=action)
                    {
                        if (normal!=null && MessageBox.Show(FindForm(),
                            "Новое назначение удалит действия этой кнопки на ПК, включая второй слой. Продолжить?",
                            "Замена действия",MessageBoxButtons.YesNo,MessageBoxIcon.Question,
                            MessageBoxDefaultButton.Button2)!=DialogResult.Yes) return;
                        // Keep library edits explicitly accepted before switching the source.
                        draft.Current.Assign(key,action);
                    }
                }
                else if (!dialog.LibraryOnly)
                {
                    try
                    {
                        if (shifted) draft.SetShifted(key,dialog.Selection);
                        else draft.SetLocal(key,dialog.Selection);
                    }
                    catch (ArgumentException error)
                    {
                        MessageBox.Show(FindForm(),error.Message,"Действие на ПК",MessageBoxButtons.OK,MessageBoxIcon.Warning);
                        return;
                    }
                }
                data=draft;
                Edit();
                Rebuild();
            }
        }

    }
}
