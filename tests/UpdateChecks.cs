using System;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;

public sealed partial class Converter
{
    static void CheckUpdates(string dir)
    {
        string temp = Directory.CreateDirectory(Path.Combine(dir, Guid.NewGuid().ToString("N"))).FullName;
        string file = Path.Combine(temp, "profiles-v2.xml");
        var empty = ReadRecords(file);
        empty.BackupForUpdate();
        Check(!File.Exists(file) && !Directory.Exists(Path.Combine(temp, "Backups")), "empty update creates data");
        Example(file);
        using (var app = new Converter(new ProfileStore(file)))
        using (app.shell)
        {
            app.shell.Dock = DockStyle.None;
            app.shell.Parent = null;
            app.shell.CreateControl();
            app.availableUpdate = new UpdateRelease(new Version(0, 10, 0, 0), "v0.10.0", new string('a', 64), 218000);
            foreach (int dpi in new[] { 96, 120, 144, 192 })
            {
                app.ChangeDpi(dpi);
                foreach (int width in new[] { 684, 710, 819, 820, 948 })
                {
                    app.shell.Size = new Size(app.Px(width), app.Px(600));
                    Check(app.updateButton.Right < app.nav[0].Left && app.updateButton.Selected,
                        "update entry overlaps navigation");
                    app.CheckButtonPaint(app.updateButton);
                }
                using (var dialog = new UpdatePrompt(app, app.availableUpdate))
                {
                    var create = typeof(Control).GetMethod("CreateControl", System.Reflection.BindingFlags.Instance |
                        System.Reflection.BindingFlags.NonPublic, null, new[] { typeof(bool) }, null);
                    create.Invoke(dialog, new object[] { true });
                    dialog.PerformLayout();
                    using (var canvas = new Bitmap(dialog.Width, dialog.Height))
                    {
                        dialog.DrawToBitmap(canvas, new Rectangle(Point.Empty, canvas.Size));
                        canvas.Save(Path.Combine(dir, "update-" + dpi + ".png"));
                    }
                    var defer = dialog.Controls.OfType<UiButton>().Single(b => b.Text == "稍后再说");
                    Check(dialog.CancelButton == defer && dialog.AcceptButton == null, "accidental update by Enter");
                    foreach (Control c in dialog.Controls)
                        Check(dialog.ClientRectangle.Contains(c.Bounds), "dialog clips " + c.Text);
                    Check(dialog.DialogResult == DialogResult.None, "download started without consent");
                }
            }
            app.pending = new GameProfile();
            app.LockMeasurement(true);
            Check(!app.updateButton.Enabled && !app.PrepareUpdate() && !app.CanPromptUpdate(), "update during measurement");
            app.pending = null;
            app.LockMeasurement(false);
            app.targetDpi.Text = "1600";
            Check(app.PrepareUpdate() && !app.dirty && ReadRecords(file).OutputDpi == 1600,
                "pending DPI edits not saved before restart");
            app.store.BackupForUpdate();
            string backup = Directory.GetFiles(Path.Combine(temp, "Backups")).Single();
            Check(File.ReadAllBytes(file).SequenceEqual(File.ReadAllBytes(backup)), "profile backup does not match");
            var concurrent = ReadRecords(file);
            concurrent.OutputDpi = 3200;
            concurrent.Save();
            bool blocked = false;
            try { app.store.BackupForUpdate(); } catch (IOException) { blocked = true; }
            Check(blocked && ReadRecords(file).OutputDpi == 3200, "update after conflicting write");
            app.targetDpi.Text = "800";
            Check(!app.PrepareUpdate() && app.dirty, "allow restart with unsaved changes");
            File.Delete(backup);
            Directory.Delete(Path.GetDirectoryName(backup));
        }
        File.WriteAllText(file, "<broken");
        using (var app = new Converter(new ProfileStore(file)))
            Check(!app.PrepareUpdate() && File.ReadAllText(file) == "<broken", "update with unreadable settings");
        File.Delete(file);
        Directory.Delete(temp);
        Console.WriteLine("Update metadata, verification, consent, UI layout, backup and conflict checks passed.");
    }
}
