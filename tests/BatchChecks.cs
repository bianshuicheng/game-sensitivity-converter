using System;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows.Forms;

public sealed partial class Converter
{
    static void CheckBatch(string dir)
    {
        foreach (Action<Converter, string> test in new Action<Converter, string>[] {
            CheckBatchFilter, CheckBatchTargets, CheckBatchConflict, CheckBatchAll, CheckBatchControls, CheckRecreated })
        {
            string file = Path.Combine(dir, Guid.NewGuid() + ".xml");
            try
            {
                Example(file);
                using (var f = new Converter(new ProfileStore(file)))
                using (f.shell)
                {
                    f.shell.Parent = null;
                    f.shell.CreateControl();
                    f.SelectPage(2);
                    test(f, file);
                }
            }
            finally { File.Delete(file); }
        }
    }

    static void CheckBatchControls(Converter f, string file)
    {
        f.shell.Dock = DockStyle.None;
        f.ChangeDpi(144);
        f.shell.Size = new Size(f.Px(948), f.Px(682));
        f.path.Text = @"配置文件    %LOCALAPPDATA%\鼠标灵敏度转换\profiles-v2.xml";
        var panels = f.history.Controls.OfType<Surface>().ToArray();
        var rows = panels.SelectMany(p => p.Controls.OfType<ListBox>()).Single();
        var buttons = panels.SelectMany(p => p.Controls.OfType<UiButton>()).ToArray();
        var check = panels.SelectMany(p => p.Controls.OfType<Panel>())
            .SelectMany(p => p.Controls.OfType<CheckBox>()).Single();
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
        var down = typeof(Control).GetMethod("OnMouseDown", flags);
        var press = typeof(Control).GetMethod("OnKeyDown", flags);
        var click = typeof(Control).GetMethod("OnClick", flags);
        click.Invoke(check, new object[] { EventArgs.Empty });
        Check(check.CheckState == CheckState.Checked && f.history.CheckedCount == 5, "header click");
        click.Invoke(check, new object[] { EventArgs.Empty });
        Check(check.CheckState == CheckState.Unchecked && f.history.CheckedCount == 0, "header clear");
        var row = rows.GetItemRectangle(0);
        down.Invoke(rows, new object[] { new MouseEventArgs(MouseButtons.Left, 1, f.Px(22), row.Top + row.Height/2, 0) });
        Check(check.CheckState == CheckState.Indeterminate && f.history.CheckedCount == 1, "checkbox hit test");
        rows.SelectedIndex = 1;
        press.Invoke(rows, new object[] { new KeyEventArgs(Keys.Space) });
        Check(f.history.CheckedCount == 2 && buttons.Single(b => b.Danger).Text.Contains("2"), "keyboard check and count");
        string dir = Path.GetDirectoryName(file);
        using (var b = new Bitmap(f.shell.Width, f.shell.Height))
        {
            f.shell.DrawToBitmap(b, f.shell.ClientRectangle);
            b.Save(Path.Combine(dir, "batch.png"));
            press.Invoke(rows, new object[] { new KeyEventArgs(Keys.Delete) });
            Check(f.confirmDelete.Visible && f.confirmation.Text.Contains("2"), "keyboard confirm");
            f.shell.DrawToBitmap(b, f.shell.ClientRectangle);
            b.Save(Path.Combine(dir, "batch-confirm.png"));
        }
        f.cancelDelete.PerformClick();
        buttons.Single(b => b.Text == "取消勾选").PerformClick();
        Check(f.history.CheckedCount == 0 && ReadRecords(file).Profiles.Length == 5, "clear checked items");
        press.Invoke(rows, new object[] { new KeyEventArgs(Keys.Control | Keys.A) });
        buttons.Single(b => b.Danger).PerformClick();
        Check(f.confirmDelete.Visible && f.confirmation.Text.Contains("5"), "delete checked button");
        f.confirmDelete.PerformClick();
        Check(ReadRecords(file).Profiles.Length == 0, "delete checked controls");
        f.undoDelete.PerformClick();
        Check(ReadRecords(file).Profiles.Length == 5, "undo from controls");
    }

    static void CheckRecreated(Converter f, string file)
    {
        f.history.ToggleRecord(0);
        f.history.ToggleRecord(1);
        f.RequestDelete(f.history.DeleteTargets);
        f.ConfirmDelete();
        f.EditFor(1);
        f.pending = new GameProfile {Name="Apex Legends", Sensitivity=3, Dpi=1600};
        f.SampleSaved(4500);
        f.SelectPage(2);
        f.UndoDelete();
        var db = ReadRecords(file);
        Check(db.Profiles.Length == 5 && db.Find("Apex Legends").Counts == 4500 &&
              db.Find("Apex Legends"+GameProfile.ScopeSuffix).Counts == 12000, "undo overwrote recreated record");
    }

    static void CheckBatchFilter(Converter f, string file)
    {
        var h = f.history;
        var search = h.Controls.OfType<Surface>().SelectMany(panel => panel.Controls.OfType<Panel>())
            .SelectMany(panel => panel.Controls.OfType<TextBox>()).Single();
        string before = File.ReadAllText(file);
        h.ToggleRecord(2);
        search.Text = "Apex";
        Check(h.CheckedCount == 0, "search retained a hidden check");
        h.ToggleAll();
        Check(h.CheckedCount == 2 && h.DeleteTargets.All(p => p.GameName == "Apex Legends") &&
            h.DeleteTargets.Select(p => p.ViewMode).Distinct().Count() == 2, "filtered check-all missed a view");
        f.RequestDelete(h.DeleteTargets);
        Check(f.confirmDelete.Visible && f.confirmation.Text.Contains("2"), "batch prompt missing count");
        h.ToggleRecord(1);
        Check(!f.confirmDelete.Visible && h.CheckedCount == 1, "changed checks kept old prompt");
        f.ConfirmDelete();
        Check(File.ReadAllText(file) == before, "changed checks allowed stale deletion");

        h.ToggleRecord(1);
        f.RequestDelete(h.DeleteTargets);
        search.Text = "Apex Legends";
        Check(!f.confirmDelete.Visible && h.CheckedCount == 0, "search with same matches kept old checks");
        h.ToggleAll();
        f.RequestDelete(h.DeleteTargets);
        f.confirmDelete.PerformClick();
        var disk = ReadRecords(file);
        Check(disk.Profiles.Length == 3 && disk.Profiles.All(p => p.GameName != "Apex Legends") &&
            disk.LastSource == "CS2" && disk.LastTarget == "", "filtered delete affected other games");
        Check(h.CheckedCount == 0 && h.DeleteTargets.Length == 0 && f.undoDelete.Visible,
            "empty search retained delete targets");
        f.undoDelete.PerformClick();
        disk = ReadRecords(file);
        var scoped = disk.Find("Apex Legends" + GameProfile.ScopeSuffix);
        Check(disk.Profiles.Length == 5 && disk.LastTarget == "Apex Legends" && scoped != null &&
            scoped.ViewKey == (int)Keys.RButton && scoped.Matches.SequenceEqual(new[] { 98, 99, 97 }) &&
            scoped.Samples == "11999 / 12000 / 12001", "batch undo lost scoped data");
        Check(h.CheckedCount == 0 && !f.undoDelete.Visible && f.resultText == "1.44", "batch undo left stale state");
    }

    static void CheckBatchTargets(Converter f, string file)
    {
        f.sourceSetting.Text = "2.25";
        f.sourceDpi.Text = "1200";
        f.targetDpi.Text = "1600";
        string result = f.resultText;
        var h = f.history;
        for (int pass = 0; pass < 2; pass++)
        {
            // Example is ordered by measurement time. Leave the active row
            // outside the checked set to ensure it is never implicitly added.
            h.ToggleRecord(1);
            h.ToggleRecord(2);
            h.SelectRecord("VALORANT");
            Check(h.CheckedCount == 2 && h.DeleteTargets.Length == 2 &&
                h.DeleteTargets.Any(p => p.Name == "CS2") && h.DeleteTargets.Any(p => p.Name == "Apex Legends"),
                "cursor replaced the checked batch");
            f.RequestDelete(h.DeleteTargets);
            f.ConfirmDelete();
            var disk = ReadRecords(file);
            Check(disk.LastSource == "" && disk.LastTarget == "" && disk.Profiles.Length == 3 &&
                disk.Find("VALORANT") != null && disk.Find("Apex Legends" + GameProfile.ScopeSuffix) != null &&
                f.current == null && !f.copy.Enabled, "batch did not clear both conversion sides");
            if (pass == 1)
            {
                f.UseProfile(f.store.Find("VALORANT"), 0);
                f.sourceSetting.Text = "0.4";
                f.SelectPage(2);
            }
            f.UndoDelete();
            disk = ReadRecords(file);
            Check(disk.Profiles.Length == 5 && disk.LastTarget == "Apex Legends" && disk.OutputDpi == 1600 &&
                f.targetDpi.Text == "1600", "batch restore lost the target selection");
            if (pass == 0)
                Check(disk.LastSource == "CS2" && disk.SourcePlayDpi == 1200 && disk.SourcePlaySensitivity == 2.25m &&
                    f.resultText == result, "batch restore lost the source overrides");
            else
                Check(disk.LastSource == "VALORANT" && disk.SourcePlaySensitivity == 0.4m &&
                    f.source.Text == "VALORANT", "batch undo replaced a newer selection");
        }
    }

    static void CheckBatchConflict(Converter f, string file)
    {
        f.history.ToggleAll();
        f.RequestDelete(f.history.DeleteTargets);
        var other = ReadRecords(file);
        other.OutputDpi = 3200;
        other.Save();
        string changed = File.ReadAllText(file);
        f.ConfirmDelete();
        Check(f.saveIssue != null && f.store.Profiles.Length == 5 && f.resultText == "1.44" &&
            !f.undoDelete.Visible && File.ReadAllText(file) == changed, "concurrent edit allowed partial batch deletion");
    }

    static void CheckBatchAll(Converter f, string file)
    {
        var h = f.history;
        h.ToggleAll();
        Check(h.CheckedCount == 5, "check-all skipped records");
        h.ToggleAll();
        Check(h.CheckedCount == 0 && h.DeleteTargets.Single().Name == h.SelectedName,
            "uncheck-all lost single-row fallback");
        h.ToggleAll();
        f.RequestDelete(h.DeleteTargets);
        f.ConfirmDelete();
        Check(ReadRecords(file).Profiles.Length == 0 && h.CheckedCount == 0 && h.DeleteTargets.Length == 0 &&
            f.choices.Length == 0 && f.source.Text == "" && f.target.Text == "", "delete-all retained stale rows");
        f.UndoDelete();
        Check(ReadRecords(file).Profiles.Length == 5 && f.resultText == "1.44" && h.CheckedCount == 0,
            "undo from empty list did not restore all records");
    }
}
