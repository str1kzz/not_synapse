// Compile with *.cs, /main:CheckColorDialog and /r:System.Runtime.Serialization.dll.
// No device access. Exercise the modal form using temporary test colors.
using System;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows.Forms;
using BarracudaOverlay;

internal static class CheckColorDialog
{
    static void Check(bool ok, string detail) { if (!ok) throw new Exception(detail); }

    static void At(Control surface, int x, int y)
    {
        surface.GetType().GetMethod("MoveTo",BindingFlags.Instance | BindingFlags.NonPublic)
            .Invoke(surface,new object[] {new Point(x,y)});
    }

    static void Key(Control control, Keys key)
    {
        var message = Message.Create(control.Handle,0x100,(IntPtr)(int)key,IntPtr.Zero);
        Check(control.PreProcessMessage(ref message), "Key not handled: " + key);
    }

    static void Test(float scale, bool accept)
    {
        using (var dialog = new NocturneColorDialog(0x6779f8, scale))
        {
            dialog.Location = new Point(40,40);
            Exception failure = null;
            dialog.Shown += delegate
            {
                dialog.BeginInvoke(new Action(delegate
                {
                    try
                    {
                        var boxes = dialog.Controls.OfType<Panel>().SelectMany(c => c.Controls.OfType<TextBox>()).ToArray();
                        var buttons = dialog.Controls.OfType<Button>();
                        var ok = (Button)dialog.AcceptButton;
                        Check(boxes.Length == 4 && boxes[0].Text == "#6779F8" && boxes[1].Text == "103" &&
                            boxes[2].Text == "121" && boxes[3].Text == "248", "Initial RGB and HEX");
                        foreach (Control child in dialog.Controls)
                            Check(dialog.ClientRectangle.Contains(child.Bounds), "Out of bounds: " + child.Text);
                        boxes[0].Text = "ABC";
                        Check(!ok.Enabled && dialog.SelectedRgb==0x6779f8, "Short HEX");
                        boxes[0].Text = "#ff7047";
                        Check(ok.Enabled && boxes[1].Text=="255" && boxes[2].Text=="112" && boxes[3].Text=="71", "HEX input");
                        boxes[2].Text = "256";
                        Check(!ok.Enabled, "Invalid RGB");
                        boxes[2].Text = "0";
                        Check(ok.Enabled && boxes[0].Text=="#FF0047", "RGB input");
                        var plane = dialog.Controls.Cast<Control>().Single(c=>c.AccessibleName=="Насыщенность и яркость");
                        var hue = dialog.Controls.Cast<Control>().Single(c=>c.AccessibleName=="Оттенок");
                        At(plane,-5,-5);
                        Check(dialog.SelectedRgb==0xffffff,"White corner");
                        At(plane,plane.Width,plane.Height);
                        Check(dialog.SelectedRgb==0,"Black corner");
                        At(hue,-1,0);
                        At(plane,plane.Width,0);
                        Check(dialog.SelectedRgb==0xff0000, "Pure red");
                        At(hue,hue.Width,0);
                        Check(dialog.SelectedRgb==0xff0000, "End of hue strip");
                        Key(hue,Keys.Left);
                        Check(dialog.SelectedRgb!=0xff0000, "Hue keyboard step");
                        Key(plane,Keys.Down);
                        Check(boxes[1].Text=="254", "Brightness keyboard step");
                        buttons.Single(b => b.Text=="Было").PerformClick();
                        Check(dialog.SelectedRgb==0x6779f8,"Reset");
                        buttons.Single(b => b.AccessibleName=="#41EFC3").PerformClick();
                        Check(dialog.SelectedRgb==0x41efc3,"Preset");
                        boxes[0].Text="8B67F8";
                        Check(ok.Enabled && dialog.SelectedRgb==0x8b67f8,"HEX without prefix");
                        boxes[0].Text="#8B67F8";
                        using (var bitmap = new Bitmap(dialog.Width, dialog.Height))
                        {
                            dialog.DrawToBitmap(bitmap,dialog.ClientRectangle);
                            bitmap.Save(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,
                                "picker-" + (int)(100*scale) + ".png"));
                        }
                        if (scale == 1f) ok.PerformClick();
                        else Key(boxes[0],accept ? Keys.Enter : Keys.Escape);
                    }
                    catch (Exception ex) { failure=ex; dialog.Close(); }
                }));
            };
            var result = dialog.ShowDialog();
            if (failure != null) throw failure;
            Check(result==(accept ? DialogResult.OK : DialogResult.Cancel), "Confirmation and cancellation");
            Console.WriteLine("OK: {0}% RGB, HEX, gradients, presets, reset, {1}",100*scale,result);
        }
    }

    [STAThread]
    static int Main()
    {
        try
        {
            Application.EnableVisualStyles();
            Test(1f,true);
            Test(1.25f,false);
            Test(1.5f,true);
            return 0;
        }
        catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
    }
}
