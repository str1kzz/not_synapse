// Compile as CheckBasiliskSettings.cs with /main:CheckHelp. No writes to device or settings.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows.Forms;
using BarracudaOverlay;

internal static class CheckHelp
{
    const BindingFlags Flags = BindingFlags.Instance | BindingFlags.NonPublic;
    static object Field(object obj, string name) { return obj.GetType().GetField(name,Flags).GetValue(obj); }
    static void Check(bool ok,string detail) { if (!ok) throw new Exception(detail); }

    static IEnumerable<Control> Children(Control c)
    {
        foreach (Control child in c.Controls)
        {
            yield return child;
            foreach (var nested in Children(child)) yield return nested;
        }
    }

    static void Render(Control form,string file,HelpBadge badge = null)
    {
        using (var bitmap = new Bitmap(form.Width,form.Height))
        {
            if (badge != null) badge.Lit = true;
            form.DrawToBitmap(bitmap,form.ClientRectangle);
            if (badge != null)
            {
                var anchor = form.RectangleToClient(badge.RectangleToScreen(badge.ClientRectangle));
                using (var card = new HelpCard())
                {
                    card.LayoutTip(anchor,form.ClientRectangle,1,NocturneHelp.Lookup(badge));
                    using (var layer = new Bitmap(card.Width,card.Height))
                    using (var g = Graphics.FromImage(bitmap))
                    {
                        card.DrawToBitmap(layer,card.ClientRectangle);
                        g.TranslateTransform(card.Left,card.Top);
                        g.Clip = card.Region;
                        g.DrawImageUnscaled(layer,0,0);
                    }
                }
                badge.Lit = false;
            }
            bitmap.Save(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,file+".png"));
        }
    }

    static void Coverage(Control root)
    {
        foreach (var c in Children(root).Where(c => c.Visible && (c is ButtonBase || c is ComboBox ||
                 c is HelpBadge || c is HotkeyBox || c is BasiliskTrack || c is NocturneSettingsIconButton ||
                 c is NocturneAudioSlider || c is NocturneSettingsNavButton || c is NocturneDialogButton)))
            Check(NocturneHelp.Lookup(c) != null,"Missing: " + c.GetType().Name+" "+c.Text+" / "+c.AccessibleName);
    }

    static void Mouse()
    {
        var latest = typeof(BasiliskCharge).GetField("latest", BindingFlags.Static | BindingFlags.NonPublic);
        latest.SetValue(null,new BatteryStatus(70,false,"2,4 ГГц · Зарядка не идёт"));
        var settings = new OverlaySettings(0,Keys.None,Keys.None,Keys.None,null,0,0,0);
        using (var panel = new Panel { Size = new Size(1000,950) })
        using (var updates = new AppUpdates(UpdateState.Idle,() => null,delegate {}))
        using (var form = new SettingsDialog(settings, Point.Empty, "", s => null, delegate {}, updates,
            new LightingControl(Path.Combine(Path.GetTempPath(),Guid.NewGuid().ToString("N")+".json"))))
        {
            form.TopLevel = false;
            panel.Controls.Add(form);
            panel.CreateControl();
            form.Show();
            form.Size = new Size(850,850);
            var session = new NocturneHelp(form);
            var show = typeof(SettingsDialog).GetMethod("ShowPage",Flags);
            foreach (var name in new[]{"overlayPage","trayPage","animationsPage","hotkeysPage","batteriesPage","lightingPage","updatesPage","mousePage"})
            {
                show.Invoke(form,new[]{Field(form,name)});
                Application.DoEvents();
                if (name == "overlayPage") Render(form,"help-overlay");
                Coverage(form);
            }
            var page = (NocturneMousePage)Field(form,"mousePage");
            var data = (BasiliskProfiles)Field(page,"data");
            data.Current.FreeSpin = false;
            foreach (int section in new[]{1,0,3,4,2})
            {
                page.NavigateSection(section);
                Application.DoEvents();
                Coverage(page);
            }
            foreach (var free in new[]{false,true})
            {
                if (free) Children(page).OfType<MouseButton>().Single(c=>c.Text=="Свободная").PerformClick();
                Application.DoEvents();
                var mark = Children(page).OfType<HelpBadge>().Single(b => b.Parent.Text=="Smart-Reel");
                Check(mark.Visible && NocturneHelp.Lookup(mark).Warning==free,"Badge state");
                Check(session.AtPoint(mark.PointToScreen(new Point(7,7))) == mark,"Badge hit test");
                var toggle = Children(page).OfType<MouseSwitch>().Single(c => c.AccessibleName=="Smart-Reel");
                Check(session.AtPoint(toggle.PointToScreen(new Point(8,8)))==toggle &&
                    NocturneHelp.Lookup(toggle).Warning==free,"Disabled hit test");
                Render(form,free ? "help-locked" : "help-smart",mark);
            }
            page.NavigateSection(7);
            Application.DoEvents();
            foreach (string state in new[]{"USB","Synapse",""})
            {
                latest.SetValue(null,state == "" ? null : new BatteryStatus(state == "USB" ? (int?)72 : null,false,state));
                typeof(NocturneMousePage).GetMethod("RefreshStatus",Flags).Invoke(page,null);
                Application.DoEvents();
                Check(!Children(page).OfType<MouseButton>().Any(c=>c.Text=="Применить к мыши"),"Duplicate mouse write");
                var button = Children(page).OfType<MouseButton>().Single(c=>c.Text=="Сравнить с мышью…");
                var tip = NocturneHelp.Lookup(button);
                Check(!button.Enabled && tip.Warning && tip.Body.Contains(state),"Write blocked: "+state);
            }
            {
                show.Invoke(form,new[]{Field(form,"lightingPage")});
                var lighting = (NocturneLightingPage)Field(form,"lightingPage");
                for (int i=0;i<8;i++)
                {
                    typeof(NocturneLightingPage).GetMethod("SelectScene",Flags).Invoke(lighting,new object[]{i});
                    Coverage(lighting);
                }
                typeof(NocturneLightingPage).GetMethod("AddProfileFromQuick",Flags).Invoke(lighting,null);
                Coverage(lighting);
                Render(form,"help-lighting");
            }
        }
        foreach (int action in new[]{1,11,14,21})
        using (var dlg = new BasiliskActionDialog(7,action,1))
        {
            dlg.TopLevel = false;
            dlg.Show();
            Coverage(dlg);
        }
    }

    static void Interact()
    {
        using (var host = new Form { ShowInTaskbar = false, StartPosition = FormStartPosition.Manual,
            Location = new Point(-5000,-5000) })
        {
            var label = new NocturneSettingsLabel { Text="Smart-Reel", Size=new Size(220,28) };
            host.Controls.Add(label);
            NocturneHelp.Mark(label);
            var badge = label.Controls.OfType<HelpBadge>().Single();
            Point pointer = Point.Empty;
            var session = new NocturneHelp(host,() => pointer);
            host.Show();
            typeof(NocturneHelp).GetMethod("Watch",Flags).Invoke(session,new object[]{true});
            var focused = Form.ActiveForm;
            pointer = badge.PointToScreen(new Point(5,5));
            var move = Message.Create(badge.Handle,0x200,IntPtr.Zero,IntPtr.Zero);
            session.PreFilterMessage(ref move);
            Check(Field(session,"target") == badge && Field(session,"card") == null,"Delay hover");
            typeof(NocturneHelp).GetField("started",Flags).SetValue(session,unchecked(Environment.TickCount-450));
            var tick = typeof(NocturneHelp).GetMethod("Check",Flags);
            tick.Invoke(session,null);
            var hover = (HelpCard)Field(session,"card");
            Check(hover.Visible,"Hover");
            var click = Message.Create(badge.Handle,0x201,IntPtr.Zero,IntPtr.Zero);
            Check(session.PreFilterMessage(ref click),"Click on badge");
            pointer = Point.Empty;
            tick.Invoke(session,null);
            Check(hover.Visible && (bool)Field(session,"pinned"),"Pinned after leave");
            pointer = badge.PointToScreen(new Point(5,5));
            Check(session.PreFilterMessage(ref click) && !hover.Visible,"Click again");
            var enter = Message.Create(badge.Handle,0x100,(IntPtr)Keys.Enter,IntPtr.Zero);
            Check(session.PreFilterMessage(ref enter),"Enter");
            var popup = (HelpCard)Field(session,"card");
            Check(popup.Visible && Form.ActiveForm == focused && (bool)Field(session,"pinned"),"Nonactivating pin");
            var escape = Message.Create(host.Handle,0x100,(IntPtr)Keys.Escape,IntPtr.Zero);
            Check(session.PreFilterMessage(ref escape) && !popup.Visible,"Escape");
            Check(!session.PreFilterMessage(ref escape),"Do not consume a second Escape");
            var f1 = Message.Create(label.Handle,0x100,(IntPtr)Keys.F1,IntPtr.Zero);
            Check(session.PreFilterMessage(ref f1) && popup.Visible,"F1");
            host.Hide();
            Check(!popup.Visible,"Close with owner");
        }
        Console.WriteLine("OK: hover, pin, unpin, no activation, Esc, F1 and window hide");
    }

    static void Layout()
    {
        var work = new Rectangle(-1920,0,1920,1080);
        var topics = (Dictionary<string,HelpTopic>)typeof(HelpTopics).GetField("topics",BindingFlags.Static|BindingFlags.NonPublic).GetValue(null);
        using (var card = new HelpCard())
        foreach (float factor in new[]{1f,1.25f,1.5f,2f})
        foreach (var topic in topics.Values.Distinct())
        foreach (var point in new[]{new Point(-1920,0), new Point(-20,1060)})
        {
            var anchor = new Rectangle(point,new Size(20,20));
            card.LayoutTip(anchor,work,factor,topic);
            Check(work.Contains(card.Bounds) && !anchor.IntersectsWith(card.Bounds),"Edge: "+topic.Title);
        }
        Console.WriteLine("OK: {0} topics, four scales, upper left and lower right corners",topics.Values.Distinct().Count());
    }

    [STAThread] static int Main()
    {
        try {
            using (var audio = new NocturneAudioDialog(null,() => HeadsetLink.Disconnected,6,i => null))
            {
                foreach (var c in Children(audio).Where(c => c is NocturneAudioSlider || c is HelpBadge ||
                    c is NocturneAudioButton || c is NocturneMuteSwitch))
                    Check(NocturneHelp.Lookup(c) != null,"Audio: "+c.Text);
            }
            using (var eq = new HeadsetEqualizerDialog(null,() => "Synapse","Demo",new sbyte[10]))
            {
                eq.TopLevel = false;
                eq.Show();
                Coverage(eq);
                Render(eq,"help-equalizer");
            }
            using (var menu = new ContextMenuStrip())
            using (var item = new NocturneActionItem("Настройки…",NocturneIcon.Settings))
            using (var card = new HelpCard())
            {
                NocturneHelp.Menu(menu);
                menu.Items.Add(item);
                menu.CreateControl();
                card.Present(menu,new Rectangle(20,20,380,30),HelpTopics.ForMenu(item));
                Check(card.Visible && !menu.ShowItemToolTips,"Tray card");
                card.Hide();
            }
            Layout();
            Mouse();
            Interact();
            Console.WriteLine("OK: settings, five mouse tabs, assignments, blocked controls, USB and Synapse");
            return 0;
        } catch (Exception ex) { Console.WriteLine(ex); return 1; }
    }
}
