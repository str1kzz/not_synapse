using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Windows.Forms;

namespace BarracudaOverlay
{
    internal sealed class BasiliskChromaDialog : Form
    {
        private readonly BasiliskChromaOptions value;
        private readonly MouseUi ui;
        private readonly Timer timer=new Timer { Interval=65 };
        private readonly Timer ledTimer=new Timer { Interval=3000 };
        private readonly Stopwatch clock=Stopwatch.StartNew(),waiting=new Stopwatch();
        private readonly MouseButton color,testButton,cancel,pause,reset;
        private readonly MouseButton capture;
        private readonly MouseButton[] swatches=new MouseButton[8],points=new MouseButton[13];
        private readonly MouseSwitch active;
        private readonly MouseSelect direction;
        private readonly Label info,detail,colorLabel,hex,previewLabel,directionLabel,position,progress;
        private readonly Panel preview;
        private readonly Control[] speedControls,levelControls;
        private readonly Func<IBasiliskFrames> open;
        private readonly bool game;
        private Control[] editing,testing;
        private double previewTime;
        private BasiliskChromaLedEditor leds;
        private BasiliskChroma.LedTest test;
        private bool playing,finishing,closeAfter,testOnly;
        private string fault;

        internal static float Fit(float scale,Size area)
        {
            return Math.Min(scale,Math.Min((area.Width-16)/632f,(area.Height-16)/556f));
        }

        internal BasiliskChromaDialog(BasiliskProfiles data,float scale,bool forApps=false,Func<IBasiliskFrames> open=null)
        {
            this.open=open;
            game=forApps;
            value=((forApps ? data.Current.GameChroma : null) ?? data.Chroma ?? new BasiliskChromaOptions()).Copy();
            if (forApps) value.Enabled=data.Current.GameChroma!=null;
            ui=new MouseUi(scale);
            AutoScaleMode=AutoScaleMode.None;
            StartPosition=FormStartPosition.CenterParent;
            FormBorderStyle=FormBorderStyle.None;
            BackColor=MouseUi.Page;
            DoubleBuffered=true;
            ShowInTaskbar=false;
            Text=AccessibleName=forApps ? "Эффект для приложений" : "Живые эффекты";
            ClientSize=new Size(ui.S(632),ui.S(556));
            using (var path=NocturneTheme.Rounded(ClientRectangle,ui.S(16))) Region=new Region(path);
            NocturneHelp.Install(this);
            ui.Label(this,Text,24,12,320,38,21,true);
            ui.Label(this,"Basilisk V3 Pro   ·   13 светодиодов",25,49,280,20,13,false,MouseUi.Muted);
            active=ui.Put(this,new MouseSwitch(ui) { Text=forApps ? "Свой эффект для игры" : "Живой эффект",
                Checked=value.Enabled,Font=ui.Face(15,true) },354,20,254,36);
            bool external=value.ExternalSdk;
            Action selectOutput=delegate {
                if (forApps) return;
                value.ExternalSdk=active.Checked && external;
                value.DirectUsb=active.Checked && !external;
            };
            if (!forApps)
            {
                ui.Label(this,"Вывод",280,374,88,36,14,true);
                ui.Select(this,"Вывод подсветки",new[]{"Приёмник · без Razer","Внешний Chroma SDK"},
                    external ? 1 : 0,374,374,234,i=>{ external=i==1; selectOutput(); UpdateHint(); });
            }
            active.CheckedChanged+=delegate {
                value.Enabled=active.Checked;
                selectOutput();
                if (capture!=null) capture.Visible=!active.Checked;
                UpdateHint();
            };
            preview=ui.Put(this,new MousePanel(0,MouseUi.Inset,MouseUi.Inset),44,98,195,244);
            preview.Paint+=Draw;
            preview.MouseClick+=SelectLed;
            previewLabel=ui.Label(preview,"Предпросмотр",9,211,178,26,14,true,MouseUi.Muted);
            ui.Label(this,"Эффект",280,84,86,36,14,true);
            ui.Select(this,"Эффект Chroma",BasiliskChromaOptions.Names,
                Array.IndexOf(BasiliskChromaOptions.Effects,value.Effect),374,84,234,
                i=>{ value.Effect=BasiliskChromaOptions.Effects[i]; UpdateEffect(); });
            colorLabel=ui.Label(this,"Цвет",280,138,122,36,14,true);
            hex=ui.Label(this,"",407,138,96,36,14,false,MouseUi.Muted,true);
            color=ui.Button(this,"",515,138,93,36,Pick,MouseStyle.Picker);
            color.AccessibleName="Цвет эффекта";
            for(int i=0;i<swatches.Length;i++)
            {
                int rgb=NocturneColorDialog.Palette[i];
                var b=swatches[i]=ui.Button(this,"",280+i*35,186,28,28,()=>SetColor(rgb),MouseStyle.Swatch);
                b.Value=rgb;
                b.AccessibleName="Цвет #"+rgb.ToString("X6");
            }
            reset=ui.Button(this,"Сброс",556,185,52,30,()=>SetColor(null),MouseStyle.Link);
            reset.AccessibleName="Вернуть исходный цвет эффекта";
            levelControls=Adjustment("Яркость","Яркость Chroma",233,1,100,value.Brightness,1,n=>value.Brightness=n);
            speedControls=Adjustment("Скорость","Скорость эффекта",279,25,200,value.Speed,5,n=>value.Speed=n);
            directionLabel=ui.Label(this,"Волна",280,324,88,36,14,true);
            direction=ui.Select(this,"Направление волны",new[]{"По часовой стрелке","Против часовой стрелки"},
                value.Direction==1 ? 0 : 1,374,324,234,i=>{value.Direction=i==0 ? 1 : -1;preview.Invalidate();});
            info=ui.Label(this,"",24,424,584,24,14,true,MouseUi.Ink);
            detail=ui.Label(this,"",24,450,584,24,13,false,MouseUi.Muted);
            if (!forApps)
            {
                capture=ui.Button(this,"Снять кадр",24,496,160,40,delegate {
                    data.UseLightingPreset(value,previewTime);
                    data.Current.Spectrum=value.Effect=="spectrum";
                    StoreEffect(data);
                    DialogResult=DialogResult.OK;
                },MouseStyle.Secondary,false,14);
                capture.Visible=!active.Checked;
                capture.Enabled=!active.Checked;
                active.CheckedChanged+=delegate { capture.Enabled=!active.Checked; };
                NocturneHelp.Bind(capture,()=>new HelpTopic("Снимок эффекта",
                    "Переносит яркость и цвета в черновик трёх зон. Для спектра переносится яркость.",
                    "Цвет контура усредняется. Запись в память мыши выполняется отдельно."));
            }
            testButton=ui.Button(this,"Тест 13 точек",24,374,235,36,ToggleTest,MouseStyle.Secondary,false,14);
            // Hardware tests start only in the main lighting page, which checks
            // power, receiver and ownership. Offline previews still have a test.
            if (forApps && open!=null) testButton.Visible=testButton.Enabled=false;
            NocturneHelp.Bind(testButton,()=>new HelpTopic("Проверка светодиодов",
                "Тест временно подсвечивает по одной точке даже без сохранённого эффекта.",
                "Пауза и стрелки помогают проверить каждую точку. Esc вернёт подсветку."));
            cancel=ui.Button(this,"Отмена",334,496,112,40,Close,MouseStyle.Secondary,false,14);
            ui.Button(this,"В черновик",458,496,150,40,delegate {
                if (forApps) data.Current.GameChroma=value.Enabled && data.Current.HasApplications ? value.Copy() : null;
                else StoreEffect(data);
                DialogResult=DialogResult.OK;
            },MouseStyle.Primary,false,14);
            var prior=Controls.Cast<Control>().ToArray();
            progress=ui.Label(this,"",284,94,320,26,14,true,MouseUi.Green);
            position=ui.Label(this,"",284,127,324,38,17,true);
            for (int i=0;i<points.Length;i++)
            {
                int id=i;
                int x=i<10 ? 284+65*(i%5) : i==10 ? 284 : i==11 ? 349 : 479;
                int width=i<=10 ? 56 : 121;
                points[i]=ui.Button(this,i<11 ? (i+1).ToString() : i==11 ? "Колесо" : "Логотип",
                    x,186+50*(i/5),width,40,()=>ShowLed(id,false),MouseStyle.Assignment,false,14);
                points[i].AccessibleName="Точка "+(i+1)+" · "+LedPositions[i];
            }
            ui.Button(this,"←  Назад",284,374,153,36,()=>Step(-1),MouseStyle.Secondary,false,14);
            ui.Button(this,"Вперёд  →",447,374,153,36,()=>Step(1),MouseStyle.Secondary,false,14);
            pause=ui.Button(this,"Пауза",458,496,150,40,TogglePause,MouseStyle.Primary,false,14);
            testing=Controls.Cast<Control>().Except(prior).ToArray();
            foreach(var item in testing) item.Visible=false;
            UpdateEffect();
            timer.Tick+=delegate {
                if (test!=null) UpdateTestStatus();
                else preview.Invalidate();
            };
            ledTimer.Tick+=delegate { AdvanceLedTest(); };
            Shown+=delegate { timer.Enabled=!value.IsStatic; };
        }

        internal void StandaloneTest()
        {
            testOnly=true;
            Shown+=delegate { ToggleTest(); };
        }

        internal void EditLiveEffect()
        {
            testButton.Enabled=testButton.Visible=false;
        }

        private Control[] Adjustment(string title,string name,int y,int min,int max,int current,int step,Action<int> change)
        {
            var label=ui.Label(this,title,280,y,85,34,14,true);
            var number=ui.Put(this,new MouseNumber { HideSpinner=true,Minimum=min,Maximum=max,Value=current,Increment=step,
                Font=ui.Face(15,true),AccessibleName=name },543,y+7,37,20);
            var track=ui.Put(this,new BasiliskTrack(ui,number),366,y,166,34);
            var unit=ui.Label(this,"%",581,y+4,24,26,13,false,MouseUi.Muted);
            unit.BackColor=number.BackColor;
            number.ValueChanged+=delegate { change((int)number.Value); preview.Invalidate(); };
            return new Control[]{label,number,track,unit};
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            if (ui==null) return;
            MouseUi.Box(e.Graphics,new Rectangle(ui.S(24),ui.S(84),ui.S(235),ui.S(273)),ui.S(15),MouseUi.Inset,MouseUi.Line);
            using(var pen=new Pen(MouseUi.Line))
                e.Graphics.DrawLine(pen,ui.S(24),ui.S(484),ui.S(608),ui.S(484));
            if (test!=null || levelControls==null) return;
            if (value.Effect=="spectrum")
            {
                var strip=new Rectangle(ui.S(280),ui.S(273),ui.S(328),ui.S(13));
                using(var brush=new LinearGradientBrush(strip,Color.Red,Color.Red,0f))
                {
                    var stops=new ColorBlend(7);
                    stops.Colors=new[]{0xff4362,0xffbb39,0x82e940,0x23dbd0,0x4f85ff,0xd84afa,0xff4362}.Select(MouseUi.C).ToArray();
                    stops.Positions=Enumerable.Range(0,7).Select(i=>i/6f).ToArray();
                    brush.InterpolationColors=stops;
                    NocturneTheme.FillRounded(e.Graphics,brush,strip,ui.S(6));
                }
                MouseUi.TextAt(e.Graphics,"Полный цикл цветов",ui.Face(14),new Rectangle(ui.S(280),ui.S(243),ui.S(328),ui.S(22)),MouseUi.Muted);
            }
            foreach(var row in new[]{levelControls,speedControls})
                if (row[0].Visible) MouseUi.Box(e.Graphics,new Rectangle(ui.S(540),row[0].Top,ui.S(68),ui.S(34)),
                    ui.S(7),MouseUi.C(0x12161c),MouseUi.Line);
        }

        private void StoreEffect(BasiliskProfiles data)
        {
            if (data.UsesChroma && !value.Enabled) data.PauseLightRules=data.AutoLighting;
            data.Chroma=value.Copy();
        }

        private void ToggleTest()
        {
            if (test!=null) { EndTest(); return; }
            if (testOnly)
            {
                Text=AccessibleName="Проверка 13 точек";
                foreach(var title in Controls.OfType<Label>().Where(c=>c.Text=="Живые эффекты"))
                    title.Text=Text;
            }
            fault=null;
            editing=Controls.Cast<Control>().Where(c=>c.Visible && c!=testButton && c!=cancel &&
                c!=preview && c!=info && c!=detail && c.Top>=ui.S(75) && !testing.Contains(c)).ToArray();
            foreach(var item in editing) item.Visible=item.Enabled=false;
            active.Visible=false;
            foreach(var item in testing) item.Visible=item.Enabled=true;
            test=BasiliskChroma.BeginLedTest(open);
            testButton.Text=testButton.AccessibleName="Завершить тест";
            preview.Cursor=Cursors.Hand;
            timer.Start();
            ShowLed(0);
            Invalidate();
        }

        private void Step(int delta)
        {
            if (test!=null && !finishing) ShowLed((test.Index+delta+points.Length)%points.Length,false);
        }

        private void TogglePause()
        {
            if (test==null || finishing) return;
            SetPlaying(!playing);
            UpdateTestStatus();
        }

        private void SetPlaying(bool run)
        {
            playing=run;
            ledTimer.Enabled=run && (!test.Hardware || test.Confirmed);
            pause.Text=pause.AccessibleName=run ? "Пауза" : "Продолжить";
        }

        private void ShowLed(int index,bool run=true)
        {
            if (finishing) return;
            ledTimer.Stop();
            waiting.Restart();
            test.Show(index);
            for (int i=0;i<points.Length;i++) points[i].SetSelected(i==index);
            string zone=index==BasiliskChromaFrames.WheelLed ? "Колесо" :
                index==BasiliskChromaFrames.LogoLed ? "Логотип" : "Контур";
            previewLabel.Text="№"+(index+1)+" из "+points.Length+" · "+zone;
            progress.Text="Проверка   /   "+(index+1)+" из "+points.Length;
            position.Text=LedPositions[index];
            previewLabel.ForeColor=MouseUi.Green;
            preview.Invalidate();
            SetPlaying(run);
            UpdateTestStatus();
        }

        private static readonly string[] LedPositions={
            "Спереди слева","Слева ближе к передней части","Слева по центру","Слева ближе к задней части",
            "Сзади слева","Сзади по центру","Сзади справа","Справа ближе к задней части","Справа по центру",
            "Справа ближе к передней части","Спереди справа","Колесо","Логотип"
        };

        private void UpdateTestStatus()
        {
            if (finishing)
            {
                if (test.Completion.IsCompleted) FinishTest();
                return;
            }
            bool shown=test.Confirmed;
            if (test.Error!=null || (test.Hardware && !test.Linked))
            {
                fault=test.Error ?? "Связь с мышью прервана.";
                EndTest();
                return;
            }
            if (test.Hardware && !shown)
            {
                ledTimer.Stop();
                if (waiting.ElapsedMilliseconds>12000)
                {
                    fault="Нет ответа. Проверьте приёмник и включите подсветку мыши.";
                    EndTest();
                    return;
                }
            }
            if (shown)
            {
                waiting.Restart();
                if (playing && !ledTimer.Enabled) ledTimer.Start();
            }
            info.ForeColor=shown ? MouseUi.Green : MouseUi.C(0xffcf80);
            info.Text=shown ? "Кадр принят · На мыши должна гореть одна белая точка." :
                test.Linked ? "Ждём ответа мыши…" : LedPositions[test.Index]+" · Только на схеме";
            detail.Text=playing ? "Каждая точка горит 3 секунды. Выберите точку, чтобы задержаться на ней." :
                "Пауза. Переключайте точки стрелками ← → или нажимайте на схему.";
        }

        internal void AdvanceLedTest()
        {
            if (test==null || !ledTimer.Enabled || finishing || (test.Hardware && !test.Confirmed)) return;
            if (test.Index+1==points.Length) EndTest();
            else ShowLed(test.Index+1);
        }

        private void EndTest()
        {
            if (test==null || finishing) return;
            finishing=true;
            ledTimer.Stop();
            test.Dispose();
            if (test.Completion.IsCompleted) { FinishTest(); return; }
            foreach(var item in testing) if (item is Button) item.Enabled=false;
            testButton.Enabled=false;
            info.Text="Возвращаем исходную подсветку…";
            detail.Text="Оставьте приёмник подключённым.";
        }

        private void FinishTest()
        {
            string error=test.Error ?? fault;
            test=null;
            finishing=false;
            foreach (var item in testing) item.Visible=false;
            foreach (var item in editing) item.Enabled=item.Visible=true;
            active.Visible=true;
            testButton.Enabled=true;
            testButton.Text=testButton.AccessibleName="Тест 13 точек";
            UpdateEffect();
            if (error!=null)
            {
                info.ForeColor=MouseUi.C(0xffcf80);
                info.Text="Тест прерван. Проверьте подсветку мыши.";
                detail.Text=error;
                if (MouseUi.Measure(detail.Text,detail.Font)>detail.Width)
                {
                    var words=error.Split(' ');
                    int k=words.Length;
                    while (k>1 && MouseUi.Measure(String.Join(" ",words.Take(k)),info.Font)>info.Width) k--;
                    info.Text=String.Join(" ",words.Take(k));
                    detail.Text=String.Join(" ",words.Skip(k));
                }
                closeAfter=false;
            }
            if (testOnly || closeAfter)
            {
                if (testOnly && error!=null)
                    MessageBox.Show(this,error,"Проверка подсветки",MessageBoxButtons.OK,MessageBoxIcon.Warning);
                closeAfter=false;
                // EndTest may be synchronous inside OnFormClosing.
                if (testOnly) BeginInvoke(new Action(delegate { if (!IsDisposed) Close(); }));
                else Close();
            }
        }

        private void UpdateHint()
        {
            info.ForeColor=MouseUi.Ink;
            info.Text=value.Effect=="custom" ? "Выберите светодиод на схеме или группу справа." :
                value.Effect=="audio" ? "Аудиометр реагирует на звук Windows. На схеме показан пример." :
                value.Reacts ? "На схеме показан пример реакции мыши." :
                value.Effect=="spectrum" ? "В спектре цвета сменяются автоматически." :
                value.Effect=="fire" ? "Выберите оттенок огня или нажмите «Сброс» для естественного пламени." :
                testButton.Visible ? "Проверка точек доступна без сохранения эффекта." :
                "Тест точек доступен на странице подсветки при остановленном эффекте.";
            detail.Text=game ? "Эффект игры работает при включённом общем живом эффекте." :
                !active.Checked ? "Предпросмотр. Снимок переносит цвета в черновик трёх зон." :
                "Для запуска нажмите «В черновик», затем сохраните изменения.";
        }

        private void UpdateEffect()
        {
            if (capture!=null) capture.Text=capture.AccessibleName=value.Effect=="spectrum" ? "Взять яркость" : "Снять кадр";
            bool custom=value.Effect=="custom",rainbow=value.Effect=="spectrum";
            if (custom && leds==null)
                leds=ui.Put(this,new BasiliskChromaLedEditor(ui,value,caption=>{
                    previewLabel.Text=caption;
                    preview.Invalidate();
                }),289,134,307,150);
            if (leds!=null) leds.Visible=custom;
            bool palette=!custom && !rainbow;
            colorLabel.Visible=color.Visible=hex.Visible=reset.Visible=palette;
            colorLabel.Text=value.Effect=="fire" ? "Цвет огня" : "Цвет";
            foreach (var button in swatches) button.Visible=palette;
            foreach(var item in levelControls)
                item.Top=ui.S((custom ? 307 : rainbow ? 147 : 233)+(item is MouseNumber ? 7 : item==levelControls[3] ? 4 : 0));
            foreach(var item in speedControls)
            {
                item.Top=ui.S((rainbow ? 193 : 279)+(item is MouseNumber ? 7 : item==speedControls[3] ? 4 : 0));
                item.Visible=!value.IsStatic && value.Effect!="audio";
            }
            preview.Cursor=custom ? Cursors.Hand : Cursors.Default;
            previewLabel.Text=custom ? leds.Caption : "Предпросмотр";
            previewLabel.ForeColor=MouseUi.Muted;
            if (Visible) timer.Enabled=!value.IsStatic;
            directionLabel.Visible=direction.Visible=value.Effect=="wave";
            UpdateHint();
            UpdatePalette();
            Invalidate();
        }

        private void UpdatePalette()
        {
            color.Value=value.Effect=="fire" ? value.FlameColor ?? 0xe83702 : value.Color;
            color.Invalidate();
            hex.Text=value.Effect=="fire" && !value.FlameColor.HasValue ? "Оригинал" : "#"+color.Value.ToString("X6");
            foreach(var b in swatches) b.SetSelected(b.Value==color.Value);
            preview.Invalidate();
        }

        private void SetColor(int? rgb)
        {
            if (value.Effect=="fire") value.FlameColor=rgb;
            else value.Color=rgb ?? 0x5bddff;
            UpdatePalette();
        }

        private void Pick()
        {
            var next=NocturneColorDialog.Pick(this,color.Value);
            if (next.HasValue) SetColor(next);
        }

        // The diagram and the running effect use the same LED indices.
        private static readonly int[] LedX={49,40,36,37,44,96,147,155,158,156,145,98,98};
        private static readonly int[] LedY={28,66,100,132,165,190,170,137,94,58,27,51,149};

        private void SelectLed(object sender,MouseEventArgs e)
        {
            if ((test==null && value.Effect!="custom") || e.Button!=MouseButtons.Left) return;
            for (int i=0;i<LedX.Length;i++)
                if (Math.Abs(e.X-ui.S(LedX[i]))<=ui.S(14) &&
                    Math.Abs(e.Y-ui.S(LedY[i]))<=ui.S(i==BasiliskChromaFrames.WheelLed ? 19 : 14))
                {
                    if (test!=null) ShowLed(i,false);
                    else leds.SelectLed(i);
                    return;
                }
        }

        private void Draw(object sender,PaintEventArgs e)
        {
            double t=clock.Elapsed.TotalSeconds;
            if (test==null) previewTime=t;
            double age=t%(225.0/value.Speed);
            var frame=test==null ? value.Render(t,(float)(.52+.47*Math.Sin(t*4)),age,age,false) :
                BasiliskChromaFrames.TestLed(test.Index);
            var g=e.Graphics;
            g.SmoothingMode=SmoothingMode.AntiAlias;
            var state=g.Save();
            g.ScaleTransform(ui.Scale,ui.Scale);
            using(var shape=new GraphicsPath())
            {
                shape.AddBezier(49,28,58,8,133,7,145,27);
                shape.AddBezier(145,27,166,63,164,132,147,170);
                shape.AddBezier(147,170,134,199,66,196,44,165);
                shape.AddBezier(44,165,27,137,33,64,49,28);
                using(var fill=new LinearGradientBrush(new Rectangle(30,10,140,188),MouseUi.C(0x303944),MouseUi.C(0x181d24),70f))
                    g.FillPath(fill,shape);
                using(var edge=new Pen(MouseUi.C(0x48515b),1.4f)) g.DrawPath(edge,shape);
                using(var seam=new Pen(MouseUi.Inset,2))
                {
                    g.DrawBezier(seam,37,85,66,100,122,98,159,83);
                    g.DrawLine(seam,98,14,98,95);
                    g.DrawLine(seam,80,15,85,91);
                    g.DrawLine(seam,115,15,111,92);
                }
                MouseUi.Box(g,new Rectangle(88,26,21,50),10,MouseUi.Inset,MouseUi.C(0x414953));
                MouseUi.Box(g,new Rectangle(91,79,15,9),4,MouseUi.Inset,MouseUi.C(0x414953));
            }
            g.Restore(state);
            for(int i=0;i<LedX.Length;i++)
            {
                int rgb=frame[BasiliskChromaFrames.LedCell(i)];
                int w=i==BasiliskChromaFrames.LogoLed ? 22 : 14,h=i==BasiliskChromaFrames.WheelLed ? 31 : w;
                var r=new Rectangle(ui.S(LedX[i]-w/2),ui.S(LedY[i]-h/2),ui.S(w),ui.S(h));
                var light=MouseUi.C(rgb);
                if (rgb!=0)
                {
                    for(int j=6;j>=1;j--)
                    using(var glow=new SolidBrush(Color.FromArgb(12,light)))
                        g.FillEllipse(glow,Rectangle.Inflate(r,ui.S(j*2),ui.S(j*2)));
                }
                MouseUi.Box(g,r,ui.S(w/2-1),light,rgb==0 ? MouseUi.C(0x505664) : Color.FromArgb(120,Color.White));
                if (test==null ? value.Effect=="custom" && leds.Includes(i) : test.Index==i)
                    MouseUi.Box(g,Rectangle.Inflate(r,ui.S(3),ui.S(3)),ui.S(w/2+2),Color.Transparent,MouseUi.Green);
            }
        }

        protected override bool ProcessCmdKey(ref Message message,Keys keys)
        {
            if (test!=null && (keys==Keys.Left || keys==Keys.Right))
            {
                Step(keys==Keys.Left ? -1 : 1);
                return true;
            }
            if (keys!=Keys.Escape) return base.ProcessCmdKey(ref message,keys);
            if (test!=null) { EndTest(); return true; }
            Close(); return true;
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (test!=null)
            {
                EndTest();
                if (test!=null)
                {
                    e.Cancel=true;
                    closeAfter=true;
                    return;
                }
            }
            base.OnFormClosing(e);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                if (test!=null) { test.Dispose(); test=null; }
                ledTimer.Dispose();
                timer.Dispose();
            }
            base.Dispose(disposing);
            if (disposing) ui.Dispose();
        }
    }
}
