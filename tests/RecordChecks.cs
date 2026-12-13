using System;
using System.IO;
using System.Linq;
using System.Windows.Forms;

// Exercise the main window with private XML files. Feed completed samples
// directly to the form, without arming hotkeys or presenting the overlay.
public sealed partial class Converter
{
    static void CheckRecords(string dir)
    {
        foreach (Action<string> test in new Action<string>[] {
            CheckRecordDeletion, CheckFilteredDeletion, CheckLastRecord, CheckRemeasurement, CheckConflict, CheckUnreadableFile })
        {
            string file = Path.Combine(dir, Guid.NewGuid() + ".xml");
            try { test(file); }
            finally { File.Delete(file); }
        }
    }

    static void CheckFilteredDeletion(string file)
    {
        Example(file);
        using (var f = new Converter(new ProfileStore(file)))
        using (f.shell)
        {
            f.shell.Parent = null;
            f.shell.CreateControl();
            f.SelectPage(2);
            var table = f.history.Controls.OfType<Surface>().Single(panel => panel.Controls.OfType<ListBox>().Any());
            var rows = table.Controls.OfType<ListBox>().Single();
            var search = table.Controls.OfType<Panel>().SelectMany(panel => panel.Controls.OfType<TextBox>()).Single();
            var keyDown = typeof(Control).GetMethod("OnKeyDown",
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
            search.Text = "开镜";
            Check(rows.Items.Count == 1, "filter scoped profiles");
            keyDown.Invoke(search, new object[]{new KeyEventArgs(Keys.Delete)});
            Check(f.deleting == null, "Delete key in search triggered deletion");
            keyDown.Invoke(rows, new object[]{new KeyEventArgs(Keys.Delete)});
            keyDown.Invoke(rows, new object[]{new KeyEventArgs(Keys.Delete)});
            Check(f.deleting != null && ReadRecords(file).Profiles.Length == 5, "repeat Delete bypassed confirmation");
            f.SelectPage(0);
            Check(f.deleting == null, "navigation left a pending deletion");
            f.SelectPage(2);
            keyDown.Invoke(rows, new object[]{new KeyEventArgs(Keys.Delete)});
            f.confirmDelete.PerformClick();
            Check(rows.Items.Count == 0 && f.history.SelectedName == null && ReadRecords(file).Profiles.Length == 4,
                "filtered deletion removed wrong rows");
            search.Text = "CS2";
            f.undoDelete.PerformClick();
            Check(f.history.SelectedName == "Apex Legends" + GameProfile.ScopeSuffix && search.Text == "",
                "undo failed to reveal a filtered record");
        }
    }

    static ProfileStore ReadRecords(string file)
    {
        var db = new ProfileStore(file);
        db.Load();
        return db;
    }

    static void CheckRecordDeletion(string file)
    {
        Example(file);
        using (var f = new Converter(new ProfileStore(file)))
        using (f.shell)
        {
            // Like the layout preview, detach the panel so PerformClick works
            // while the actual window stays hidden.
            f.shell.Parent = null;
            f.shell.CreateControl();
            GameProfile scoped = f.store.Find("Apex Legends" + GameProfile.ScopeSuffix);
            f.UseProfile(scoped, 1);
            f.sourceSetting.Text = "2.25";
            f.sourceDpi.Text = "1200";
            f.targetDpi.Text = "1600";
            string result = f.resultText;
            f.SelectPage(2);
            f.history.SelectRecord(scoped.Name);
            var delete = f.history.Controls.OfType<Surface>()
                .SelectMany(panel => panel.Controls.OfType<UiButton>()).Single(button => button.Danger);
            string before = File.ReadAllText(file);
            delete.PerformClick();
            Check(f.deleting != null && f.confirmDelete.Visible && f.cancelDelete.Visible &&
                f.confirmation.Text.Contains(scoped.GameName) && f.confirmation.Text.Contains("开镜"), "delete prompt");
            var message = new Message();
            Check(f.ProcessCmdKey(ref message, Keys.Escape) && f.deleting == null && !f.confirmDelete.Visible,
                "escape cancels deletion");
            delete.PerformClick();
            f.cancelDelete.PerformClick();
            Check(f.deleting == null, "cancel deletion button");
            delete.PerformClick();
            f.history.SelectRecord("CS2");
            Check(f.deleting == null, "selection change cancels deletion");
            f.ConfirmDelete();
            Check(f.removed == null && File.ReadAllText(file) == before, "cancel changed XML");

            f.history.SelectRecord(scoped.Name);
            delete.PerformClick();
            f.confirmDelete.PerformClick();
            var disk = ReadRecords(file);
            Check(disk.Find(scoped.Name) == null && disk.Find(scoped.GameName) != null &&
                disk.LastTarget == "" && disk.LastSource == "CS2", "delete only the selected view");
            Check(f.Selected(f.target) == null && f.target.Text == "" && f.targetDpi.Text == "" && f.gameName.Text == "" &&
                f.sourceSetting.Text == "2.25" && f.sourceDpi.Text == "1200", "clear only the deleted inputs");
            Check(f.undoDelete.Visible && f.current == null && !f.copy.Enabled && !f.copyFormula.Enabled &&
                !f.swap.Enabled && !f.choices.Any(p => p.Name == scoped.Name), "stale conversion after deletion");
            f.undoDelete.PerformClick();
            var restored = ReadRecords(file).Find(scoped.Name);
            Check(restored != null && restored.ViewMode == scoped.ViewMode && restored.ViewKey == scoped.ViewKey &&
                restored.MeasuredUtc == scoped.MeasuredUtc && restored.AutoScore == scoped.AutoScore &&
                restored.Samples == scoped.Samples && restored.Matches.SequenceEqual(scoped.Matches), "restore sample data");
            Check(f.history.SelectedName == scoped.Name && f.target.Text == scoped.Name &&
                f.targetDpi.Text == "1600" && f.resultText == result && !f.undoDelete.Visible, "restore conversion");

            f.history.SelectRecord("CS2");
            delete.PerformClick();
            f.confirmDelete.PerformClick();
            f.UseProfile(f.store.Find("VALORANT"), 0);
            f.SelectPage(2);
            f.undoDelete.PerformClick();
            Check(ReadRecords(file).LastSource == "VALORANT" && f.source.Text == "VALORANT" &&
                f.store.Find("CS2") != null, "undo replaced a newer selection");
        }
    }

    static void CheckLastRecord(string file)
    {
        string old = file + ".legacy.xml";
        const string xml = "<profiles version='1'><selection source='A' target='A' outputDpi='1600' speed='1'/>" +
            "<game name='A' counts='5400' sensitivity='1' dpi='800' measuredUtc='2026-01-01T00:00:00Z'/></profiles>";
        File.WriteAllText(old, xml);
        try
        {
            using (var f = new Converter(new ProfileStore(file, Path.GetFileName(old))))
            {
                Check(f.resultText == "0.5" && File.Exists(file), "legacy migration");
                f.SelectPage(2);
                f.RequestDelete(f.store.Find("A"));
                f.ConfirmDelete();
                Check(f.history.SelectedName == null && f.choices.Length == 0 && f.source.Text == "" && f.target.Text == "" &&
                    f.sourceSetting.Text == "" && f.sourceDpi.Text == "" && f.targetDpi.Text == "", "remove both sides");
            }
            var reopened = new ProfileStore(file, Path.GetFileName(old));
            reopened.Load();
            Check(reopened.Profiles.Length == 0 && reopened.LastSource == "" && reopened.LastTarget == "" &&
                File.ReadAllText(old) == xml, "deleted record returned from legacy file");
        }
        finally { File.Delete(old); }
    }

    static void CheckRemeasurement(string file)
    {
        Example(file);
        var db = ReadRecords(file);
        var scoped = db.Find("Apex Legends" + GameProfile.ScopeSuffix);
        scoped.Dpi = 1600;
        scoped.UseCurrentStart = true;
        scoped.ViewKey = (int)Keys.XButton1;
        db.Upsert(scoped);
        db.Save();
        using (var f = new Converter(new ProfileStore(file)))
        {
            f.EditFor(1);
            f.viewMode.SelectedIndex = 1;
            Check(f.measuredDpi.Text == "1600" && f.startMode.SelectedIndex == 1 &&
                f.viewKey.Value == Keys.XButton1 && f.EditorName() == scoped.Name, "restore scoped fields");
            f.viewMode.SelectedIndex = 0;
            Check(f.measuredDpi.Text == "800" && f.startMode.SelectedIndex == 0 &&
                f.measuredSetting.Text == "1.2", "restore normal fields");
            string existing = f.writeHint.Text;
            f.gameName.Text = "New profile";
            Check(f.writeHint.Text != existing, "missing overwrite hint");
            f.SelectPage(0);
            Check(f.measureFor == -1, "stale measurement side after navigation");
            f.EditFor(0);
            f.pending = new GameProfile();
            f.LockMeasurement(true);
            f.MeasurementCancelled("cancel");
            Check(f.measureFor == -1 && f.pending == null && f.nav[2].Enabled, "stale measurement side after cancel");

            f.UseProfile(f.store.Find("CS2"), 1);
            f.sourceSetting.Text = "2.25";
            f.sourceDpi.Text = "1200";
            f.EditFor(1);
            f.pending = new GameProfile { Name = "CS2", Sensitivity = 3m, Dpi = 3200 };
            f.SampleSaved(4000);
            Check(f.sourceSetting.Text == "2.25" && f.sourceDpi.Text == "1200" &&
                f.targetDpi.Text == "3200" && f.resultText == "0.84375", "target retest reset source overrides");
            f.targetDpi.Text = "2400";
            f.EditFor(0);
            f.pending = new GameProfile { Name = "CS2", Sensitivity = 1.5m, Dpi = 600 };
            f.SampleSaved(8000);
            Check(f.targetDpi.Text == "2400" && f.resultText == "0.375", "source retest reset target DPI");
            f.SelectPage(1);
            f.sourceSetting.Text = "2.5";
            f.pending = new GameProfile { Name = "CS2", Sensitivity = 2m, Dpi = 1200 };
            f.SampleSaved(6000);
            Check(f.resultText == "1.25" && !f.overlay.Visible && f.measurement == null, "history retest defaults");
            db = ReadRecords(file);
            Check(db.SourcePlayDpi == 1200 && db.SourcePlaySensitivity == 2.5m && db.OutputDpi == 2400 &&
                db.Find("CS2").Counts == 6000, "persist retest and custom settings");
        }
    }

    static void CheckConflict(string file)
    {
        Example(file);
        using (var f = new Converter(new ProfileStore(file)))
        {
            f.SelectPage(2);
            f.history.SelectRecord("VALORANT");
            f.RequestDelete(f.store.Find("VALORANT"));
            f.ConfirmDelete();
            var other = ReadRecords(file);
            other.OutputDpi = 3200;
            other.Save();
            string changed = File.ReadAllText(file);
            f.UndoDelete();
            Check(f.saveIssue != null && !f.notice.Enabled && f.removed != null &&
                f.store.Find("VALORANT") == null, "failed undo changed memory");
            f.history.SelectRecord("CS2");
            f.RequestDelete(f.store.Find("CS2"));
            f.ConfirmDelete();
            Check(f.store.Find("CS2") != null && f.removed.Profiles.Single().Name == "VALORANT" &&
                f.source.Text == "CS2" && f.resultText == "1.44", "failed delete changed memory");
            f.EditFor(0);
            f.pending = new GameProfile { Name = "CS2", Sensitivity = 4m, Dpi = 800 };
            f.LockMeasurement(true);
            f.SampleSaved(3000);
            Check(f.pageIndex == 1 && f.pending == null && f.saveIssue != null && !f.notice.Enabled &&
                f.store.Find("CS2").Counts == 8000 && f.sourceSetting.Text == "1.5", "failed retest replaced original");
            Check(File.ReadAllText(file) == changed, "stale instance overwrote external changes");
        }
    }

    static void CheckUnreadableFile(string file)
    {
        File.WriteAllText(file, "<profiles>");
        using (var f = new Converter(new ProfileStore(file)))
        {
            Check(f.loadFailed && !f.autoBegin.Enabled && !f.begin.Enabled && !f.countdownBegin.Enabled &&
                f.saveIssue != null && !f.notice.Enabled, "broken XML still allows measuring");
            f.speed.SelectedIndex = 2;
            f.SaveSettings();
            Check(File.ReadAllText(file) == "<profiles>", "damaged XML overwritten");
        }
    }
}
