using System;
using System.Diagnostics;
using System.Drawing;
using System.Windows.Forms;

namespace BarracudaOverlay
{
    internal sealed partial class BatteryOverlay
    {
        private Panel CreateSoundPage(int route, Func<int,int> scale)
        {
            return new HeadsetSoundPage(route, scale, microphone, () => headset.Status.Link, settings.MonitorLevel,
                level => SaveOverlayPreference(settings.WithPreferences(monitorLevel: level)), new HeadsetAudioSource());
        }
    }

    // Only the production constructor binds Windows endpoints. A preview owns no audio or HID resources.
    internal sealed class HeadsetAudioSource : IDisposable
    {
        private BarracudaAudio audio;
        internal Func<bool> SynapseRunning;
        internal Func<bool,AudioSnapshot> Read;
        internal Func<string,bool,int?,bool?,bool> SetEndpoint;
        internal Func<string,string,int,bool> SetSession;
        internal Func<string,bool> StartTest;
        internal Func<float> TestPeak;
        internal Action StopTest, OpenSettings;

        internal HeadsetAudioSource()
        {
            SynapseRunning = Battery.SynapseRunning;
            Read = sessions => {
                if (audio == null) audio = new BarracudaAudio();
                return audio.Read(sessions);
            };
            SetEndpoint = (id,input,level,mute) => audio != null && audio.SetEndpoint(id,input,level,mute);
            SetSession = (endpoint,id,level) => audio != null && audio.SetSession(endpoint,id,level);
            StartTest = id => audio != null && audio.StartTest(id);
            TestPeak = () => audio.TestPeak();
            StopTest = () => { if (audio != null) audio.StopTest(); };
            OpenSettings = () => Process.Start(new ProcessStartInfo("ms-settings:sound") { UseShellExecute = true });
        }

        internal HeadsetAudioSource(AudioSnapshot preview)
        {
            SynapseRunning = () => false;
            Read = sessions => preview;
            SetEndpoint = (id,input,level,mute) => false;
            SetSession = (endpoint,id,level) => false;
            StartTest = id => false;
            TestPeak = () => 0;
            StopTest = OpenSettings = delegate {};
        }

        public void Dispose()
        {
            if (audio != null) { audio.Dispose(); audio = null; }
        }
    }

    // The three routes share the tray controller and its controls. Only panels are ever mounted in settings.
    internal sealed class HeadsetSoundPage : NocturneResponsiveScrollPanel, IHeadsetPageGuard
    {
        private readonly NocturneAudioDialog controller;
        private readonly Panel body = new Panel();
        private readonly MouseUi ui;
        private const int BaseWidth = 370;
        private const AnchorStyles Stretch = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
        private bool arranging;

        internal static Panel Preview(int route, Func<int,int> scale)
        {
            var empty = new AudioSnapshot { Input = new EndpointReading("Нет входа Barracuda."),
                Output = new EndpointReading("Нет выхода Barracuda.") };
            return new HeadsetSoundPage(route, scale, new HeadsetMicrophone(), () => HeadsetLink.Disconnected,
                6, n => null, new HeadsetAudioSource(empty));
        }

        internal HeadsetSoundPage(int route, Func<int,int> scale, HeadsetMicrophone mic, Func<HeadsetLink> link,
            int level, Func<int,string> save, HeadsetAudioSource source)
        {
            if (route != 0 && route != 1 && route != 10) throw new ArgumentOutOfRangeException("route");
            ui = new MouseUi(scale(100)/100f);
            BackColor = body.BackColor = MouseUi.Page;
            DoubleBuffered = AutoScroll = true;
            body.Size = new Size(ui.S(BaseWidth),ui.S(530));
            Controls.Add(body);
            AccessibleName = route == 0 ? "Звук и микшер" : route == 1 ? "Микрофон" : "Свой голос";
            ui.Label(body, AccessibleName,0,0,BaseWidth,38,26,true).Anchor = Stretch;
            controller = new NocturneAudioDialog(mic,link,level,save);
            controller.Mount(this,route,source);
            ArrangePage();
        }

        internal Panel Card(string title,int top,int height)
        {
            var card = ui.Put(body,new MousePanel(ui.S(12),MouseUi.Card,MouseUi.Line),
                0,top,BaseWidth,height);
            card.Anchor = Stretch;
            ui.Label(card,title,17,12,BaseWidth-34,28,17,true).Anchor = Stretch;
            return card;
        }

        internal void Place(Control parent,Control item,int top,int height,int left = 17,int right = 17,
            AnchorStyles anchor = Stretch)
        {
            parent = parent ?? body;
            item.BackColor = parent.BackColor;
            item.Font = ui.Face(item is Label ? 13 : 14);
            var slider = item as NocturneAudioSlider;
            if (slider != null) slider.ViewScale = ui.Scale;
            var toggle = item as NocturneMuteSwitch;
            if (toggle != null) toggle.ViewScale = ui.Scale;
            ui.Put(parent,item,left,top,BaseWidth-left-right,height);
            item.Anchor = anchor;
        }

        internal void StyleSession(NocturneAudioSlider slider)
        {
            slider.ViewScale = ui.Scale;
            slider.Font = ui.Face(14);
            slider.Height = ui.S(57);
            slider.BackColor = MouseUi.Card;
        }

        internal void Hint(Control card,string text,int top,int height)
        {
            var hint = new NocturneAudioLabel {Text=text, Wrap=true, ForeColor=MouseUi.Muted};
            Place(card,hint,top,height);
        }

        private Label feedback;
        internal void Finish(Label note,int y)
        {
            Place(null,note,y,52,0,0);
            feedback=note;
            note.TextChanged+=delegate {FitFeedback();};
            FitFeedback();
        }

        private void FitFeedback()
        {
            feedback.Visible=!String.IsNullOrEmpty(feedback.Text);
            body.Height=feedback.Top+(String.IsNullOrEmpty(feedback.Text)?0:feedback.Height);
            ArrangePage();
        }

        internal void FitMixer(Panel list,int rows)
        {
            // Share the page scroll area so a wheel over a session still scrolls the whole page.
            int height=Math.Max(ui.S(114),rows*ui.S(57));
            if(list.Height==height) return;
            list.Height=height;
            list.Parent.Height=list.Bottom+ui.S(15);
            feedback.Top=list.Parent.Bottom+ui.S(5);
            FitFeedback();
        }

        private void ArrangePage()
        {
            if (arranging || ui==null || IsDisposed || Disposing) return;
            arranging=true;
            try
            {
                int margin=ui.S(24);
                int height=body.Height+ui.S(30);
                AutoScrollMinSize = new Size(0,height);
                int width=Math.Max(ui.S(344),Math.Min(ui.S(1150), ClientSize.Width-2*margin));
                Point scroll=AutoScrollPosition;
                body.SetBounds(Math.Max(0,(ClientSize.Width-width)/2)+scroll.X,ui.S(15)+scroll.Y,width,body.Height);
            }
            finally {arranging=false;}
        }

        protected override void OnSizeChanged(EventArgs e)
        {
            base.OnSizeChanged(e);
            ArrangePage();
            if(!arranging && ui!=null && HorizontalScroll.Visible) HideHorizontalScrollBar();
        }

        protected override void OnVisibleChanged(EventArgs e)
        {
            base.OnVisibleChanged(e);
            if (controller!=null && !IsDisposed && !Disposing && !controller.IsDisposed)
                controller.SetEmbeddedActive(Visible);
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            if (controller!=null && Visible) controller.SetEmbeddedActive(true);
        }

        public bool CanLeave() { return controller.CanLeaveSound(); }

        protected override void Dispose(bool disposing)
        {
            if (disposing && controller!=null && !controller.IsDisposed) controller.Dispose();
            base.Dispose(disposing);
            if (disposing && ui!=null) ui.Dispose();
        }
    }

    internal sealed partial class NocturneAudioDialog
    {
        private HeadsetSoundPage embedded;
        private bool savingMonitor;
        private bool MonitorChanged
        {
            get {return reference!=null && (monitorSwitch.Checked!=reference.Enabled || monitorVolume.Value!=reference.Level);}
        }

        internal bool CanLeaveSound()
        {
            if (savingMonitor) { message.Text="Дождитесь проверки записи на гарнитуре."; return false; }
            if (showMonitor && MonitorChanged && microphone.IsCurrent(reference))
            {
                monitorMessage="Примените изменения или нажмите «Прочитать», чтобы отменить их.";
                RefreshMonitor();
                embedded.ScrollControlIntoView(saveMonitor);
                return false;
            }
            return true;
        }

        internal void SetEmbeddedActive(bool active)
        {
            if (!active)
            {
                refreshTimer.Stop();
                StopTest();
            }
            else if (!refreshTimer.Enabled)
            {
                RefreshAudio();
                refreshTimer.Start();
            }
        }

        internal void Mount(HeadsetSoundPage page,int route,HeadsetAudioSource source)
        {
            embedded=page;
            audio=source;
            showVolume = route==0;
            showMonitor = readAfterTest = route==10;
            const AnchorStyles left = AnchorStyles.Top | AnchorStyles.Left;
            const AnchorStyles right = AnchorStyles.Top | AnchorStyles.Right;
            if (showVolume)
            {
                Panel output=page.Card("Выход Windows",52,208);
                page.Place(output,headsetLevel,47,51);
                page.Place(output,outputMute,108,36,17,187);
                page.Place(output,soundSettings,108,36,195,17,right);
                page.Place(output,outputNote,148,49);
                Panel apps=page.Card("Микшер приложений",274,214);
                sessionList.AutoScroll=false;
                page.Place(apps,sessionList,46,153);
                page.Place(apps,appsNote,46,68);
                page.Finish(message,493);
            }
            else if (showMonitor)
            {
                Panel voice=page.Card("Постоянное прослушивание",52,278);
                page.Hint(voice,"Слышно только вам. Громкость для собеседника не изменится.",43,46);
                page.Place(voice,monitorSwitch,98,36);
                page.Place(voice,monitorVolume,145,52);
                page.Place(voice,monitorState,205,64);
                Panel write=page.Card("Настройки гарнитуры",344,139);
                page.Hint(write,"«Прочитать» заменит правки текущими значениями гарнитуры.",41,42);
                page.Place(write,readMonitor,89,36,17,242,left);
                page.Place(write,saveMonitor,89,36,136,17,left);
                page.Finish(message,489);
            }
            else
            {
                Panel input=page.Card("Вход Windows",52,187);
                page.Place(input,physicalLabel,45,28,17,161);
                page.Place(input,physicalStatus,45,28,214,17,right);
                page.Place(input,mute,77,36);
                page.Place(input,micLevel,119,51);
                Panel test=page.Card("Проверка микрофона",253,244);
                page.Place(test,testButton,43,36,17,157,left);
                page.Place(test,new NocturneAudioLabel { Text="Входной сигнал", ForeColor=MouseUi.Muted },84,22);
                page.Place(test,meter,110,8);
                page.Place(test,testNote,122,49);
                voiceLevel.Text=voiceLevel.AccessibleName="Свой голос во время проверки";
                voiceLevel.ShowSteps=true;
                page.Place(test,voiceLevel,174,52);
                page.Finish(message,502);
            }
        }
    }
}
