using System;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace BarracudaOverlay
{
    internal sealed partial class NocturneMousePage
    {
        private bool LightPower
        {
            get { return RequestedLightPower ?? (!Profile.LightOff && (data.UsesChroma || DeviceLightOn!=false)); }
        }

        private string LightTestBlock
        {
            get
            {
                if (!LightPower) return "Включите подсветку для проверки точек.";
                if (data.UsesChroma || savedChroma) return "Остановите живой эффект и сохраните изменения.";
                if (!Receiver) return Paused ? "Для теста закройте Synapse." : "Для теста нужен приёмник 2,4 ГГц.";
                if (LightingAvailable!=null && !LightingAvailable()) return "Дождитесь выхода из режима автогашения.";
                if (DeviceLightOn==false) return "Сначала примените включение подсветки к мыши.";
                if (Profile.Brightness.All(v=>v==0)) return "Увеличьте яркость хотя бы одной зоны.";
                return null;
            }
        }

        private void TestLights()
        {
            if (LightTestBlock!=null) return;
            float factor=BasiliskChromaDialog.Fit(ui.Scale,Screen.FromControl(this).WorkingArea.Size);
            using (var dialog=new BasiliskChromaDialog(data,factor,false,()=>new BasiliskCharge.DirectFrames()))
            {
                dialog.StandaloneTest();
                dialog.ShowDialog(FindForm());
            }
        }

        private void StopLiveLights()
        {
            if (!data.UsesChroma) return;
            data.Chroma.Enabled=data.Chroma.DirectUsb=data.Chroma.ExternalSdk=false;
            data.PauseLightRules=data.AutoLighting;
        }

        private void SetLightPower(bool on)
        {
            if (!on) StopLiveLights();
            Profile.LightOff=!on;
            if (on && Profile.Brightness.All(v=>v==0))
                Profile.Brightness=new[]{33,33,33};
            RequestLightPower(on);
            Edit();
            Rebuild();
        }

        private void SelectLightMode(int mode)
        {
            if (!LightPower) return;
            if (mode==2)
            {
                if (data.UsesChroma) return;
                if (data.Chroma==null) data.Chroma=new BasiliskChromaOptions();
                data.Chroma.ExternalSdk=false;
                data.Chroma.Enabled=data.Chroma.DirectUsb=true;
            }
            else
            {
                StopLiveLights();
                Profile.Spectrum=mode==1;
            }
            Edit();
            Rebuild();
        }

        private void EditLiveLights()
        {
            if (!LightPower || !data.UsesChroma) return;
            float factor=BasiliskChromaDialog.Fit(ui.Scale,Screen.FromControl(this).WorkingArea.Size);
            using (var dialog=new BasiliskChromaDialog(data,factor))
            {
                dialog.EditLiveEffect();
                if (dialog.ShowDialog(FindForm())!=DialogResult.OK) return;
                Edit();
                Rebuild();
            }
        }

        private void LightPowerRow(Control parent,int y)
        {
            bool on=LightPower;
            var toggle=new MouseSwitch(ui) { Text=on ? "Включена" : "Выключена",AccessibleName="Подсветка",
                Font=ui.Face(14),Checked=on };
            NocturneHelp.Bind(toggle,()=>new HelpTopic("Подсветка","Переключатель меняет предпросмотр. Сохраните изменения для записи в мышь.",
                "При выключении цвета и яркость остаются в профиле. Если все зоны на нуле, включение предложит 33%."));
            toggle.CheckedChanged+=delegate { SetLightPower(toggle.Checked); };
            ui.Put(parent,toggle,RightEdge-140,y,140,24);
        }

        private MouseButton lightTest;
        private Action refreshLivePreview;

        private void LightingEffects()
        {
            bool on=LightPower,live=on && data.UsesChroma;
            refreshLivePreview=null;
            var art=Card();
            art.Hero=true;
            ui.Label(art,"Предпросмотр",inset,pad,Inner-142,24,15,true);
            if (!dual) LightPowerRow(art,pad);
            else ui.Label(art,live ? "Через ПК" : "Профиль мыши",RightEdge-138,pad,138,24,13,false,MouseUi.Muted,true);
            int y=pad+28;
            int height=dual ? (compact ? 296 : 332) : (compact ? 268 : 292);
            bool staticMode=on && !live && !Profile.Spectrum;
            var model=live || Profile.Spectrum ? new BasiliskProfile() : Profile;
            Action<int> select=staticMode ? (Action<int>)(i=>{ zone=i; Rebuild(); }) : null;
            preview=ui.Put(art,new BasiliskPreview(model,zone,select),inset,y,Inner,height);
            preview.LightingView(!on);
            if (on && !staticMode) AnimateLightPreview(preview,model,live);
            y+=height+4;
            string description=!on ? "Зоны погашены" : live ? "Пример эффекта" :
                Profile.Spectrum ? "Смена цветов" : "Выберите зону";
            ui.Label(art,description,inset,y,Inner-146,32,13,false,MouseUi.Muted);
            string block=LightTestBlock;
            lightTest=ui.Button(art,"Тест 13 точек",RightEdge-138,y,138,32,TestLights,MouseStyle.Secondary);
            lightTest.Enabled=block==null;
            NocturneHelp.Bind(lightTest,()=>new HelpTopic("Тест 13 точек",LightTestBlock ?? "Каждая точка загорится отдельно.",
                "Esc завершает тест и возвращает исходную подсветку."));
            y+=32;
            if (block!=null && on && !Profile.Brightness.All(v=>v==0))
                y+=gap+ui.Note(art,block,inset,y+gap,Inner);
            else if (!on && DeviceLightOn==true)
                y+=gap+ui.Note(art,"В мыши свет пока включён. Для выключения примените изменения.",inset,y+gap,Inner);
            Finish(art,y);
            if (!dual) bottom+=CardGap;
        }

        private void AnimateLightPreview(BasiliskPreview view,BasiliskProfile model,bool live)
        {
            // Simulated inputs only. Nothing here opens a receiver or starts the runtime.
            var effect=live ? data.Chroma : new BasiliskChromaOptions {Effect="spectrum",Brightness=100};
            var clock=System.Diagnostics.Stopwatch.StartNew();
            Action draw=delegate {
                double time=clock.Elapsed.TotalSeconds;
                double age=time%(225.0/effect.Speed);
                int[] cells=effect.Render(time,(float)(.52+.47*Math.Sin(time*4)),age,age,false);
                model.Brightness=live ? new[]{100,100,100} : Profile.Brightness;
                model.Colors=new[]{cells[BasiliskChromaFrames.LedCell(BasiliskChromaFrames.WheelLed)],
                    cells[BasiliskChromaFrames.LedCell(BasiliskChromaFrames.LogoLed)],
                    cells[BasiliskChromaFrames.LedCell(5)]};
                view.Relight();
            };
            draw();
            refreshLivePreview=draw;
            view.Disposed+=delegate { if (refreshLivePreview==draw) refreshLivePreview=null; };
            if (effect.IsStatic) return;
            var ticker=new Timer { Interval=125 };
            ticker.Tick+=delegate { if (view.Visible && !view.IsDisposed) draw(); };
            view.VisibleChanged+=delegate { ticker.Enabled=view.Visible && !view.IsDisposed; };
            view.Disposed+=delegate { ticker.Dispose(); };
            ticker.Enabled=view.Visible;
        }

        private void Lighting()
        {
            bool on=LightPower;
            var card=Card();
            int y=pad;
            ui.Label(card,"Режим",inset,y,Inner-145,24,16,true);
            if (dual) LightPowerRow(card,y);
            y+=24+gap;
            int mode=data.UsesChroma ? 2 : Profile.Spectrum ? 1 : 0;
            Segments(card,new[]{"Статика","Спектр",Inner<365 ? "Живой" : "Живой эффект"},mode,y,SelectLightMode);
            foreach(var segment in card.Controls.OfType<MousePanel>().SelectMany(r=>r.Controls.OfType<MouseButton>()))
            {
                segment.Enabled=on;
                NocturneHelp.Bind(segment,()=>new HelpTopic("Режим подсветки","Статика и спектр работают в памяти мыши.",
                    "Живой эффект управляет 13 точками, пока запущен " + AppBrand.Name + "."));
            }
            y+=42+gap;
            if (!on)
            {
                string hint=DeviceLightOn==false && !Profile.LightOff ?
                    "Мышь погашена. Включите подсветку, чтобы вернуть яркость из профиля." :
                    "Цвета и яркость останутся в профиле. Для настройки включите подсветку.";
                y+=ui.Note(card,hint,inset,y,Inner);
                for (int i=0;i<3;i++)
                {
                    y+=8;
                    ui.Label(card,BasiliskProfile.Zones[i],inset,y,Inner-178,23,13,false,MouseUi.Muted);
                    ui.Label(card,(Profile.Spectrum ? "Спектр" : "#"+Profile.Colors[i].ToString("X6"))+"   ·   "+Profile.Brightness[i]+"%",
                        RightEdge-175,y,175,23,13,false,MouseUi.Muted,true);
                    y+=23;
                }
            }
            else if (data.UsesChroma) y=LiveEditor(card,y);
            else y=ZoneEditor(card,y);
            Finish(card,y);
            bottom+=CardGap;
            var options=Card();
            ui.Label(options,"Автовыключение",inset,pad,Inner-128,32,14,true);
            var automatic=ui.Button(options,"Настроить…",RightEdge-122,pad,122,32,delegate {
                using (var dialog=new BasiliskLightOptions(data,ui.Scale))
                {
                    if (dialog.ShowDialog(FindForm())!=DialogResult.OK) return;
                    Edit(); Rebuild();
                }
            },MouseStyle.Secondary);
            automatic.Enabled=on;
            NocturneHelp.Bind(automatic,()=>new HelpTopic("Автовыключение подсветки",
                "Можно гасить свет при отключении экрана или простое от 1 до 15 минут.",
                "Для всех профилей, пока открыт " + AppBrand.Name + "."));
            string info=!on ? "Недоступно при выключенной подсветке." : data.PauseLightRules && !data.UsesChroma ?
                "На паузе. Проверьте параметры гашения." : !data.AutoLighting ? "Выкл. · нужен " + AppBrand.Name :
                (data.LightsOnDisplayOff ? "С экраном" : "")+
                (data.LightsOnDisplayOff && data.LightsIdleMinutes>0 ? " · " : "")+
                (data.LightsIdleMinutes>0 ? "Простой "+data.LightsIdleMinutes+" мин" : "")+" · на ПК";
            Finish(options,pad+36+ui.Note(options,info,inset,pad+36,Inner));
        }

        private int LiveEditor(Panel card,int y)
        {
            var effect=data.Chroma;
            ui.Label(card,"Эффект",inset,y,Inner-150,30,14,true);
            var edit=ui.Button(card,"Настроить…",RightEdge-144,y,144,30,EditLiveLights,MouseStyle.Secondary);
            NocturneHelp.Bind(edit,()=>new HelpTopic("Живые эффекты","Выберите эффект, его цвет и направление.",
                "Можно снять кадр в три зоны, отключив переключатель в редакторе."));
            y+=34;
            ui.Label(card,BasiliskChromaOptions.Names[Array.IndexOf(BasiliskChromaOptions.Effects,effect.Effect)],
                inset,y,Inner,24,16,true,MouseUi.Green);
            y+=24+gap;
            if (!effect.IsStatic && effect.Effect!="audio")
            {
                ui.Label(card,"Скорость",inset,y,Inner,20,14,true);
                Range(card,"Скорость",25,200,5,effect.Speed,y+24,v=>effect.Speed=v,"%");
                foreach(var c in card.Controls.Cast<Control>().Where(c=>c.AccessibleName=="Скорость"))
                    NocturneHelp.Bind(c,()=>new HelpTopic("Скорость эффекта","Скорость движения или смены цветов.",
                        "100% соответствует обычной скорости эффекта."));
                y+=46+gap;
            }
            ui.Label(card,"Яркость эффекта",inset,y,Inner,20,14,true);
            Range(card,"Яркость",1,100,1,effect.Brightness,y+24,v=>{
                effect.Brightness=v;
                if (refreshLivePreview!=null) refreshLivePreview();
            },"%");
            y=Rule(card,y+46+gap);
            return y+ui.Note(card,(data.UsesDirectFrames ? "13 точек через приёмник 2,4 ГГц." : "Выбран внешний Chroma SDK.")+
                " Работает, пока открыт " + AppBrand.Name + ". При выходе вернутся цвета слота.",inset,y,Inner);
        }

        private int ZoneEditor(Panel card,int y)
        {
            var p=Profile;
            ui.Label(card,"Зона",inset,y,Inner,20,14,true);
            y+=20+gap;
            Segments(card,BasiliskProfile.Zones,zone,y,i=>{zone=i;Rebuild();});
            y+=42+gap;
            if (!p.Spectrum)
            {
                int[] palette=NocturneColorDialog.Palette;
                int stride=Math.Min(36,(Inner-106)/palette.Length);
                int diameter=Math.Min(28,stride-1);
                foreach(int i in Enumerable.Range(0,palette.Length))
                {
                    int rgb=palette[i];
                    var swatch=ui.Button(card,"",inset+i*stride,y+(30-diameter)/2,diameter,diameter,
                        ()=>{p.Colors[zone]=rgb; Edit(); Rebuild();},MouseStyle.Swatch,p.Colors[zone]==rgb);
                    swatch.Value=rgb;
                    swatch.AccessibleName="#"+rgb.ToString("X6");
                    NocturneHelp.Bind(swatch,"Статичный цвет");
                }
                var picker=ui.Button(card,"",inset+stride*palette.Length,y,36,30,delegate {
                    int? color=NocturneColorDialog.Pick(this,p.Colors[zone]);
                    if (!color.HasValue) return;
                    p.Colors[zone]=color.Value;
                    Edit(); Rebuild();
                },MouseStyle.Picker);
                picker.Value=p.Colors[zone];
                picker.AccessibleName="Свой цвет";
                ui.Label(card,"#"+picker.Value.ToString("X6"),inset+stride*palette.Length+46,y,Inner-stride*palette.Length-46,30,13,false,MouseUi.Muted);
                y+=30+gap;
            }
            ui.Label(card,"Яркость зоны",inset,y,Inner,20,14,true);
            y+=24;
            Range(card,"Яркость",0,100,1,p.Brightness[zone],y,v=>{
                p.Brightness[zone]=v;
                preview.Relight();
                lightTest.Enabled=LightTestBlock==null;
            },"%");
            y+=27;
            if (!p.Spectrum)
            {
                var copy=ui.Button(card,"Цвет для всех зон",inset,y,137,28,delegate {
                    for(int i=0;i<3;i++) p.Colors[i]=p.Colors[zone];
                    Edit(); Rebuild();
                });
                NocturneHelp.Bind(copy,()=>new HelpTopic("Цвет для всех зон","Переносит только цвет выбранной зоны.","Яркость остаётся прежней."));
            }
            var all=ui.Button(card,"Яркость для всех зон",RightEdge-156,y,156,28,delegate {
                for(int i=0;i<3;i++) p.Brightness[i]=p.Brightness[zone];
                Edit(); Rebuild();
            });
            NocturneHelp.Bind(all,()=>new HelpTopic("Яркость для всех зон","Переносит только яркость выбранной зоны.","Цвет остаётся прежним."));
            y+=28;
            if (p.Spectrum && data.Chroma!=null && data.Chroma.Effect=="spectrum" && p.Brightness.Any(v=>v!=data.Chroma.Brightness))
            {
                var copy=ui.Button(card,"Взять яркость эффекта · "+data.Chroma.Brightness+"%",inset,y+4,Inner,32,
                    delegate {data.UseLightingPreset(data.Chroma,0);Edit();Rebuild();},MouseStyle.Secondary);
                NocturneHelp.Bind(copy,"Яркость");
                y+=36;
            }
            return y;
        }
    }
}
