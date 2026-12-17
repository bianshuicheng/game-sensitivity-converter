using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Threading;

// The old process stays alive until the new window has loaded the existing profile.
// All executable paths are local, beside this image, regardless of its original name.
internal static class UpdateInstaller
{
    const string SessionKey = "SENSITIVITY_CONVERTER_UPDATE_SESSION";
    const string Prefix = @"Local\SensitivityConverter.Update.";
    const int StartupTimeoutMs = 30000;
    const int ExitTimeoutMs = 5000;
    static readonly string ProgramPath = Assembly.GetExecutingAssembly().Location;

    internal static bool Restarting { get { return Environment.GetEnvironmentVariable(SessionKey) != null; } }

    internal static string NewDownloadPath()
    {
        return Path.Combine(Path.GetDirectoryName(ProgramPath), ".sensitivity-" + Guid.NewGuid().ToString("N") + ".tmp");
    }

    internal static void Install(UpdateRelease release, string staged, ProfileStore store)
    {
        using (var gate = new Mutex(false, Prefix + "Install"))
        {
            try
            {
                if (!gate.WaitOne(0)) throw new IOException("另一个窗口正在更新，请稍后再试。");
            }
            catch (AbandonedMutexException) { }
            try
            {
                Version running = Assembly.GetExecutingAssembly().GetName().Version;
                if (AssemblyName.GetAssemblyName(ProgramPath).Version != running || release.Version <= running)
                    throw new IOException("当前程序版本已改变，请重新打开程序后检查更新。");
                UpdateFeed.Verify(release, staged);
                store.BackupForUpdate();
                ReplaceAndLaunch(release, staged);
            }
            finally { gate.ReleaseMutex(); }
        }
    }

    static string BackupPath(string session) { return ProgramPath + "." + session + ".bak"; }

    static void WaitForStartup(Process child, EventWaitHandle ready)
    {
        if (child == null) throw new IOException("无法启动新版程序。");
        var clock = Stopwatch.StartNew();
        while (!child.HasExited)
        {
            long remaining = StartupTimeoutMs - clock.ElapsedMilliseconds;
            if (remaining <= 0) break;
            if (!ready.WaitOne((int)Math.Min(100, remaining))) continue;
            if (child.HasExited) break;
            if (clock.ElapsedMilliseconds < StartupTimeoutMs) return;
            break;
        }
        throw new IOException(clock.ElapsedMilliseconds >= StartupTimeoutMs
            ? "新版启动确认超时。" : "新版未能正常启动或读取游戏记录。");
    }

    // Keep the original process handle. Never look up a process by name or a reused PID.
    static void StopUnconfirmedChild(Process child)
    {
        if (child == null || child.WaitForExit(0)) return;
        Exception killError = null;
        try { child.Kill(); }
        catch (InvalidOperationException ex) { killError = ex; }
        catch (Win32Exception ex) { killError = ex; }
        // The child can exit between the check and Kill. Only a signaled process
        // handle proves that termination has completed and the locks are gone.
        if (!child.WaitForExit(ExitTimeoutMs))
            throw new IOException("新版进程未能在限定时间内退出。", killError);
    }

    static void ReplaceAndLaunch(UpdateRelease release, string staged)
    {
        string session = Guid.NewGuid().ToString("N");
        string backup = BackupPath(session);
        using (var ready = new EventWaitHandle(false, EventResetMode.ManualReset, Prefix + session))
        using (var accepted = new EventWaitHandle(false, EventResetMode.ManualReset, Prefix + session + ".ok"))
        {
            Process child = null;
            try
            {
                File.Replace(staged, ProgramPath, backup);
                // Keep the verified image read-only until startup confirmation.
                using (var locked = new FileStream(ProgramPath, FileMode.Open, FileAccess.Read, FileShare.Read))
                {
                    UpdateFeed.Verify(release, ProgramPath);
                    var start = new ProcessStartInfo(ProgramPath) {
                        UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(ProgramPath) };
                    start.EnvironmentVariables[SessionKey] = session;
                    child = Process.Start(start);
                    WaitForStartup(child, ready);
                }
                if (!accepted.Set()) throw new IOException("无法确认新版启动。");
            }
            catch (Exception error)
            {
                try { StopUnconfirmedChild(child); }
                catch (Exception stopError)
                {
                    throw new IOException("无法确认新版进程已退出，已停止自动回退。请先关闭新版，再手动恢复旧版备份。\r\n" +
                        backup, new AggregateException(error, stopError));
                }
                if (!File.Exists(backup)) throw;
                // The backup is still mapped as this process's image. Windows
                // allows copying it but cannot use it directly as replacement.
                string recovery = NewDownloadPath();
                try
                {
                    File.Copy(backup, recovery);
                    if (File.Exists(ProgramPath)) File.Replace(recovery, ProgramPath, null);
                    else File.Move(recovery, ProgramPath);
                }
                catch (Exception restoreError)
                {
                    throw new IOException("无法自动恢复程序，请退出后将旧版备份恢复为原文件名。\r\n" + backup,
                        new AggregateException(error, restoreError));
                }
                finally
                {
                    try { File.Delete(recovery); }
                    catch (IOException) { }
                    catch (UnauthorizedAccessException) { }
                }
                throw new IOException("已恢复原版本。" + error.Message, error);
            }
            finally { if (child != null) child.Dispose(); }
        }
    }

    internal static bool ConfirmStartup()
    {
        string session = Environment.GetEnvironmentVariable(SessionKey);
        if (session == null) return false;
        Environment.SetEnvironmentVariable(SessionKey, null);
        Guid id;
        if (!Guid.TryParseExact(session, "N", out id)) throw new IOException("更新会话无效。");
        using (var ready = EventWaitHandle.OpenExisting(Prefix + session))
        using (var accepted = EventWaitHandle.OpenExisting(Prefix + session + ".ok"))
        {
            ready.Set();
            if (!accepted.WaitOne(5000)) throw new IOException("更新确认超时。");
        }
        // The previous executable is locked until the parent process exits.
        ThreadPool.QueueUserWorkItem(delegate {
            for (int i = 0; i < 60; i++)
            {
                try { File.Delete(BackupPath(session)); return; }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
                Thread.Sleep(250);
            }
        });
        return true;
    }
}
