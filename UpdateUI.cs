using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

public sealed partial class Converter
{
    UiButton updateButton;
    UpdateRelease availableUpdate;
    CancellationTokenSource checking;
    bool manualCheck;
    readonly System.Windows.Forms.Timer promptTimer = new System.Windows.Forms.Timer { Interval = 700 };

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        if (UpdateInstaller.Restarting)
        {
            // Do not acknowledge an update if the new build could not read the records.
            if (loadFailed) { Close(); return; }
            try { UpdateInstaller.ConfirmStartup(); }
            catch (Exception) { Close(); return; }
            footer.Text = "已更新到 v" + Release + "，已载入 " + store.Profiles.Length + " 条游戏记录。";
            return;
        }
        BeginUpdateCheck(false);
    }

    void StopUpdateCheck()
    {
        promptTimer.Dispose();
        if (checking != null) checking.Cancel();
    }

    void RefreshUpdateButton()
    {
        bool wide = updateButton.Width >= Px(134);
        bool found = availableUpdate != null;
        updateButton.Selected = found;
        updateButton.Text = found ? (wide && availableUpdate.Tag.Length <= 9 ? "更新至 " + availableUpdate.Tag : "有新版") :
            checking != null ? "检查中" : "v" + Release + (wide ? "   检查更新" : "");
        updateButton.AccessibleName = found ? "更新至 " + availableUpdate.Tag : "检查更新";
        tips.SetToolTip(updateButton, "当前版本 v" + Release + " · " + updateButton.AccessibleName);
        updateButton.Invalidate();
    }

    void ManualUpdateCheck()
    {
        if (pending != null) return;
        ClosePicker();
        CancelDelete();
        // A previously deferred release may have been withdrawn or superseded.
        promptTimer.Stop();
        availableUpdate = null;
        BeginUpdateCheck(true);
    }

    async void BeginUpdateCheck(bool manual)
    {
        manualCheck |= manual;
        if (checking != null) return;
        using (var request = new CancellationTokenSource())
        {
            checking = request;
            RefreshUpdateButton();
            string result;
            try
            {
                Version currentVersion = typeof(Converter).Assembly.GetName().Version;
                availableUpdate = await Task.Run(() => UpdateFeed.Check(currentVersion, request.Token));
                result = "当前已是最新版本 v" + Release + "。";
            }
            catch (Exception ex)
            {
                result = ex is IOException || ex is InvalidDataException ? ex.Message : "检查更新失败，请稍后再试。";
            }
            finally { checking = null; }
            if (request.IsCancellationRequested || IsDisposed || Disposing) return;
            RefreshUpdateButton();
            if (availableUpdate != null)
            {
                // An automatic check may complete after the user has switched to a game.
                promptTimer.Start();
                if (manualCheck) TryPromptUpdate();
            }
            else if (manualCheck && pending == null) footer.Text = result;
            manualCheck = false;
        }
    }

    bool CanPromptUpdate()
    {
        return availableUpdate != null && pending == null && deleting == null && pickerSide < 0 &&
            !source.Composing && !target.Composing && !sourceDpi.DroppedDown && !targetDpi.DroppedDown &&
            !speed.DroppedDown && !viewMode.DroppedDown && !startMode.DroppedDown &&
            ActiveForm == this && Enabled && Visible && WindowState != FormWindowState.Minimized;
    }

    void TryPromptUpdate()
    {
        if (!CanPromptUpdate()) return;
        promptTimer.Stop();
        using (var dialog = new UpdatePrompt(this, availableUpdate))
        {
            var result = dialog.ShowDialog(this);
            if (result == DialogResult.OK) Close();
            else if (result == DialogResult.Retry) ManualUpdateCheck();
        }
    }

    bool PrepareUpdate()
    {
        return pending == null && !loadFailed && SaveSettings() && saveIssue == null;
    }

    sealed class UpdatePrompt : Form
    {
        readonly Converter app;
        readonly UpdateRelease release;
        readonly Label title, details;
        readonly UiButton install, later, notes;
        readonly ProgressBar progress = new ProgressBar();
        CancellationTokenSource download;
        bool installing, retry;

        internal UpdatePrompt(Converter owner, UpdateRelease next)
        {
            app = owner;
            release = next;
            Text = "软件更新";
            StartPosition = FormStartPosition.CenterParent;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            AutoScaleMode = AutoScaleMode.None;
            MaximizeBox = MinimizeBox = ShowInTaskbar = false;
            BackColor = Color.White;
            ClientSize = new Size(app.Px(438), app.Px(246));

            var icon = app.Add(this, new Badge("brand"));
            app.At(icon, 24, 22, 42, 42);
            title = app.Words(this, "发现新版本 " + next.Tag, Design.Ink);
            app.At(title, 80, 16, 340, 32, 20, true);
            var summary = app.Words(this, "当前 v" + Release + "    ·    " +
                Math.Ceiling(next.Size / 1024.0) + " KB    ·    GitHub 正式版", Design.Hint);
            app.At(summary, 81, 46, 337, 23, 13);
            details = app.Words(this, "更新前会自动备份游戏记录。下载并校验成功后，程序将自动重启，保留已保存的记录和设置。", Design.Ink);
            app.At(details, 24, 78, 390, 66, 15);
            app.Add(this, progress).Visible = false;
            app.At(progress, 24, 152, 390, 7);
            var line = app.Add(this, new Panel { BackColor = Design.Line });
            app.At(line, 0, 177, 438, 1);
            notes = app.ButtonFor(this, "查看更新说明", "", OpenNotes);
            notes.Link = true;
            app.At(notes, 13, 193, 112, 37, 14);
            later = app.ButtonFor(this, "稍后再说", "", Defer);
            app.At(later, 181, 193, 102, 37);
            install = app.ButtonFor(this, "立即更新", "", Install, true);
            app.At(install, 294, 193, 120, 37, 14, true);
            ActiveControl = later;
            CancelButton = later;
            later.DialogResult = DialogResult.None;
        }

        void OpenNotes()
        {
            try
            {
                Process.Start(new ProcessStartInfo(
                    UpdateFeed.Releases + "tag/" + release.Tag)
                    { UseShellExecute = true });
            }
            catch (Exception) { details.Text = "无法打开浏览器，请到项目的 GitHub 发布页查看。"; }
        }

        void Defer()
        {
            if (installing) return;
            if (download == null) DialogResult = DialogResult.Cancel;
            else
            {
                later.Enabled = false;
                details.Text = "正在取消下载…";
                download.Cancel();
            }
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (download != null)
            {
                e.Cancel = true;
                Defer();
            }
            base.OnFormClosing(e);
        }

        async void Install()
        {
            if (download != null) return;
            if (retry) { DialogResult = DialogResult.Retry; return; }
            if (!app.PrepareUpdate())
            {
                Failed("游戏记录尚未成功保存或读取。请检查主窗口底部的配置提示，处理后再更新。");
                return;
            }
            string staged = UpdateInstaller.NewDownloadPath();
            using (var request = new CancellationTokenSource())
            {
                download = request;
                install.Enabled = notes.Enabled = false;
                later.Text = "取消下载";
                title.Text = "正在下载 " + release.Tag;
                details.ForeColor = Design.Hint;
                details.Text = "正在连接 GitHub…";
                progress.Value = 0;
                progress.Visible = true;
                var report = new Progress<int>(value => {
                    if (download != request || installing || request.IsCancellationRequested) return;
                    progress.Value = value;
                    details.Text = value < 100 ? "已下载 " + value + "%" : "下载完成，正在验证更新文件…";
                });
                bool downloaded = false;
                try
                {
                    await Task.Run(() => UpdateFeed.Download(release, staged, ((IProgress<int>)report).Report, request.Token));
                    downloaded = true;
                    request.Token.ThrowIfCancellationRequested();
                    installing = true;
                    later.Enabled = false;
                    title.Text = "正在更新";
                    details.Text = "正在备份游戏记录并启动新版本，请稍候…";
                    progress.Value = 100;
                    await Task.Run(() => UpdateInstaller.Install(release, staged, app.store));
                    DialogResult = DialogResult.OK;
                }
                catch (OperationCanceledException) { DialogResult = DialogResult.Cancel; }
                catch (UnauthorizedAccessException)
                {
                    Failed("没有写入权限。请确认程序目录和配置目录可写，或从发布页手动下载。");
                }
                catch (Exception ex)
                {
                    Failed(ex is IOException || ex is InvalidDataException ? ex.Message :
                        "更新未完成。请重试或打开更新说明手动下载。");
                }
                finally
                {
                    if (downloaded)
                    {
                        try { File.Delete(staged); }
                        catch (IOException) { }
                        catch (UnauthorizedAccessException) { }
                    }
                    download = null;
                    installing = false;
                }
            }
        }

        void Failed(string reason)
        {
            title.Text = "更新未完成";
            details.Text = reason;
            details.ForeColor = Design.Danger;
            progress.Visible = false;
            retry = true;
            install.Text = "重新检查";
            later.Text = "关闭";
            install.Enabled = later.Enabled = notes.Enabled = true;
        }
    }
}
