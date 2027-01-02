// Compile with *.cs, /main:CheckChangelog and /r:System.Runtime.Serialization.dll.
using System;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows.Forms;
using BarracudaOverlay;

internal static class CheckChangelog
{
    private const BindingFlags Instance = BindingFlags.Instance | BindingFlags.NonPublic;

    private static T Field<T>(object instance, string name)
    {
        return (T)instance.GetType().GetField(name, Instance).GetValue(instance);
    }

    private static void Check(bool success, string detail)
    {
        if (!success) throw new InvalidOperationException(detail);
    }

    private static void Click(Control control)
    {
        typeof(Control).GetMethod("OnClick", Instance).Invoke(control, new object[] { EventArgs.Empty });
    }

    private static bool Command(Form form, Keys keys)
    {
        return (bool)form.GetType().GetMethod("ProcessCmdKey", Instance)
            .Invoke(form, new object[] { new Message(), keys });
    }

    private static NocturneReleaseButton[] Releases(Control navigation)
    {
        return navigation.Controls.OfType<NocturneReleaseButton>().ToArray();
    }

    private static bool HasText(Control viewport, string text)
    {
        return viewport.Controls.OfType<Label>().Any(label => label.Text == text);
    }

    private static void SavePreview(Form form, string name, string outputDirectory)
    {
        if (outputDirectory == null) return;
        using (var bitmap = new Bitmap(form.Width, form.Height))
        {
            form.DrawToBitmap(bitmap, new Rectangle(Point.Empty, bitmap.Size));
            bitmap.Save(Path.Combine(outputDirectory, name));
        }
    }

    private static void CheckLayout(ScrollableControl viewport)
    {
        Check(!viewport.HorizontalScroll.Visible, "History should scroll vertically only");
        foreach (Control control in viewport.Controls)
            Check(control.Left >= 0 && control.Right <= viewport.ClientSize.Width, "Clipped control: " + control.Text);
    }

    private static void Exercise(NocturneChangelogDialog form, string outputDirectory)
    {
        var navigation = Field<NocturneScrollPanel>(form, "releaseNav");
        var detail = Field<NocturneScrollPanel>(form, "releaseDetail");
        var search = Field<TextBox>(form, "search");
        var count = Field<Label>(form, "releaseCount");
        AppRelease latest = AppChangelog.Releases[0];
        AppRelease oldest = AppChangelog.Releases.Last();
        Check(Releases(navigation).Select(button => button.Release).SequenceEqual(AppChangelog.Releases), "Full history and order");
        Check(navigation.Controls.OfType<Label>().Count() >= 2, "Month headings");
        Check(HasText(detail, latest.Title) && HasText(detail, latest.Summary), "Current release headline and summary");
        Check(HasText(detail, "• Текущая") && HasText(detail, "Новое") == (latest.Features.Length > 0) &&
            HasText(detail, "Исправлено") == (latest.Fixes.Length > 0), "Current release metadata and groups");
        CheckLayout(navigation);
        CheckLayout(detail);
        SavePreview(form, "nocturne-history.png", outputDirectory);

        var first = Releases(navigation)[0];
        typeof(Control).GetMethod("OnKeyDown", Instance).Invoke(first, new object[] { new KeyEventArgs(Keys.End) });
        Check(Releases(navigation).Last().Selected && HasText(detail, oldest.Title) &&
            navigation.AutoScrollPosition.Y < 0, "Keyboard selection and sidebar scrolling");
        Click(first);

        var fixes = Field<Control>(form, "fixesButton");
        var features = Field<Control>(form, "featuresButton");
        var all = Field<Control>(form, "allButton");
        Click(fixes);
        Check(Releases(navigation).All(button => button.Release.Fixes.Length > 0) &&
            HasText(detail, "Исправлено") && !HasText(detail, "Новое"), "Fix filter");
        Click(features);
        Check(Releases(navigation).All(button => button.Release.Features.Length > 0) &&
            HasText(detail, "Новое") && !HasText(detail, "Исправлено"), "Features filter");

        search.Text = "24 часа 0.31.4";
        Check(Releases(navigation).Length == 1, "Search in change entries");
        Click(fixes);
        Check(Releases(navigation).Length == 0 && HasText(detail, "Ничего не найдено"), "Filter and search compose");
        Click(all);
        search.Text = "ЧЕТЧЕ 0.31.4";
        Check(Releases(navigation).Single().Release.Version == "0.31.4", "Case, ё and multiple search terms");
        search.Text = latest.Date;
        Check(Releases(navigation).Select(button => button.Release).SequenceEqual(
            AppChangelog.Releases.Where(release => release.Date == latest.Date)), "Date search");
        search.Text = "v" + oldest.Version;
        Check(Releases(navigation).Single().Release == oldest && HasText(detail, oldest.Title) &&
            count.Text.StartsWith("1 из "), "Oldest release and result counter");
        search.Text = "НетСовпаденийЧисло987";
        Check(Releases(navigation).Length == 0 && HasText(detail, "Ничего не найдено"), "Empty search");
        Check(Command(form, Keys.Control | Keys.F) && search.Focused, "Search focus shortcut");
        Check(Command(form, Keys.Escape) && !form.IsDisposed && search.TextLength == 0, "Escape clears the query first");

        var middle = Releases(navigation)[AppChangelog.Releases.Length / 2];
        Click(middle);
        var feed = Field<Control>(form, "timelineButton");
        Click(feed);
        Check(navigation.Visible && Releases(navigation).Length == AppChangelog.Releases.Length, "Feed retains the index");
        Check(HasText(detail, latest.Title) && HasText(detail, oldest.Title) && detail.AutoScrollPosition.Y < 0,
            "Feed preserves the selected release and has all entries");
        var oldScroll = detail.AutoScrollPosition.Y;
        Click(Releases(navigation)[0]);
        Check(detail.AutoScrollPosition.Y == 0 && oldScroll < 0, "Jump from the index inside the feed");
        SavePreview(form, "nocturne-history-feed.png", outputDirectory);
        Click(features);
        Check(!detail.Controls.OfType<Label>().Any(label => label.Text == "Исправлено"), "Filter applies to all feed entries");
        search.Text = "v" + oldest.Version;
        Check(Releases(navigation).Length <= 1 && !HasText(detail, latest.Title), "Search applies to the feed");
        search.Clear();
        Click(all);
        Click(Field<Control>(form, "versionsButton"));
        Click(Releases(navigation)[0]);
        form.ClientSize = new Size(form.ClientSize.Width * 72 / 100, form.ClientSize.Height * 76 / 100);
        CheckLayout(navigation);
        CheckLayout(detail);
        Check(detail.Bottom <= form.ClientSize.Height && navigation.Bottom < detail.Top, "Narrow and short layout");
        SavePreview(form, "nocturne-history-compact.png", outputDirectory);
        Console.WriteLine("OK: {0} releases, keyboard, search, filters, feed, version jumps and compact layout", AppChangelog.Releases.Length);
    }

    [STAThread]
    private static int Main(string[] args)
    {
        try
        {
            Application.EnableVisualStyles();
            var settings = new OverlaySettings(0, Keys.None, Keys.None, Keys.None, null, 0, 0, 0);
            using (var updates = new AppUpdates(UpdateState.Idle, () => null, delegate { }))
            using (var owner = new SettingsDialog(settings, Point.Empty, "", candidate => null, delegate { }, updates,
                new LightingControl(Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".json"))))
            using (var timer = new Timer { Interval = 30 })
            {
                Exception failure = null;
                bool opened = false, closed = false;
                timer.Tick += delegate
                {
                    var dialog = Application.OpenForms.OfType<NocturneChangelogDialog>().FirstOrDefault();
                    if (dialog == null) return;
                    timer.Stop();
                    if (opened)
                    {
                        failure = new InvalidOperationException("Escape did not close the modal history");
                        dialog.Close();
                        return;
                    }
                    opened = true;
                    dialog.FormClosed += delegate { closed = true; };
                    try
                    {
                        Check(dialog.Owner == owner, "History should open modally from settings");
                        Console.WriteLine("History scale: {0} DPI", dialog.DeviceDpi);
                        Exercise(dialog, args.Length > 0 ? args[0] : null);
                        Check(Command(dialog, Keys.Escape), "History should handle Escape");
                        timer.Interval = 1000;
                        timer.Start();
                    }
                    catch (Exception error)
                    {
                        failure = error;
                        if (dialog.Visible) dialog.Close();
                    }
                };
                owner.Show();
                Application.DoEvents();
                timer.Start();
                Click(Field<Control>(owner, "versionHistory"));
                Check(opened, "History did not open from the version button");
                if (failure != null) throw failure;
                Check(closed, "Escape should return control to settings");
            }
            return 0;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine(error);
            return 1;
        }
    }
}
