// Build twice and run from an isolated fixture folder. No UI or network calls.
using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;

#if OLD
[assembly: AssemblyVersion("1.0.0.0")]
#else
[assembly: AssemblyVersion("1.1.0.0")]
#endif

internal static class Converter
{
#if OLD
    internal const string Release = "1.0";
#else
    internal const string Release = "1.1";
#endif
    const string Game = "示例游戏 · 开镜";
    static readonly string Folder = AppDomain.CurrentDomain.BaseDirectory;
    static string Local(string file) { return Path.Combine(Folder, file); }

    static void VerifyRecord(ProfileStore store, int outputDpi)
    {
        GameProfile profile = store.Find(Game);
        if (profile == null || profile.Counts != 13456 || profile.Dpi != 1600 || profile.Sensitivity != 0.83m ||
            profile.ViewMode != 1 || profile.ViewKey != 2 || !profile.Matches.SequenceEqual(new[] { 98, 96, 99 }) ||
            store.LastSource != Game || store.OutputDpi != outputDpi)
            throw new Exception("Failed to reload the original profile.");
    }

#if OLD
    static void VerifyFailure(ProfileStore store, long elapsed, IOException reason)
    {
        bool timeout = File.Exists(Local("timeout.flag"));
        if (!File.Exists(Local(timeout ? "child-hung" : "child-failed"))) throw new Exception("Missing child evidence.", reason);
        File.WriteAllText(Local("rollback.txt"), elapsed + " ms\n" + reason);
        // Assert at the point Install returns, before the script can release the child.
        string[] identity = File.ReadAllLines(Local("child.id"));
        Process child = null;
        try { child = Process.GetProcessById(int.Parse(identity[0])); }
        catch (ArgumentException) { /* already exited */ }
        using (child)
        {
            if (child != null && !child.HasExited && child.StartTime.ToUniversalTime().Ticks == long.Parse(identity[1])
                && !child.WaitForExit(0))
                throw new Exception("Unconfirmed child still running at rollback after " + elapsed + " ms.", reason);
        }
        if (timeout && elapsed < 29900) throw new Exception("Startup timeout was not exercised.", reason);
        if (!reason.Message.StartsWith("已恢复原版本。", StringComparison.Ordinal))
            throw new Exception("Recovery was not confirmed.", reason);
        byte[] before = File.ReadAllBytes(Local("before.xml"));
        using (var check = File.Open(store.FilePath, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) { }
        if (!File.ReadAllBytes(store.FilePath).SequenceEqual(before)) throw new Exception("XML changed on rollback.");
        // Verify that the original instance can still save, then restore the exact original selection.
        foreach (int dpi in new[] { 6400, 3200 })
        {
            store.OutputDpi = dpi;
            store.Save();
            var reader = new ProfileStore(store.FilePath);
            reader.Load();
            VerifyRecord(reader, dpi);
        }
        if (!File.ReadAllBytes(store.FilePath).SequenceEqual(before)) throw new Exception("Save round trip changed XML.");
        File.WriteAllText(Local("recovered"), elapsed.ToString());
    }
#else
    static void WaitForRelease()
    {
        // Only the outer test can release this wait. A watchdog prevents orphans on an interrupted test.
        var clock = Stopwatch.StartNew();
        while (!File.Exists(Local("release-child")))
        {
            if (clock.ElapsedMilliseconds >= 75000) throw new Exception("Fixture watchdog expired.");
            Thread.Sleep(50);
        }
        File.WriteAllText(Local("child-released"), Release);
    }
#endif

    static int Main(string[] args)
    {
        try
        {
            var store = new ProfileStore(Local("profiles-v2.xml"));
            store.Load();
#if OLD
            if (args.Length == 1 && args[0] == "--verify-restored")
            {
                VerifyRecord(store, 3200);
                File.WriteAllText(Local("restored-started"), Release);
                return 0;
            }
            if (args.Length != 1 || UpdateInstaller.Restarting || File.Exists(store.FilePath))
                throw new Exception("Expected a fresh fixture.");
            string staged = Path.Combine(Folder, "next.tmp");
            var next = new UpdateRelease(new Version(1, 1, 0, 0), "v1.1.0", args[0], new FileInfo(staged).Length);
            store.Upsert(new GameProfile {
                Name = Game, Counts = 13456, Dpi = 1600, Sensitivity = 0.83m,
                MeasuredUtc = DateTime.UtcNow, ViewMode = 1, ViewKey = 2, Matches = new[] { 98, 96, 99 }
            });
            store.LastSource = Game;
            store.OutputDpi = 3200;
            store.Save();
            File.Copy(store.FilePath, Path.Combine(Folder, "before.xml"));
            var elapsed = Stopwatch.StartNew();
            try { UpdateInstaller.Install(next, staged, store); }
            catch (IOException error)
            {
                VerifyFailure(store, elapsed.ElapsedMilliseconds, error);
                return 0;
            }
            if (File.Exists(Local("rollback.flag")) || File.Exists(Local("timeout.flag")))
                throw new Exception("Installer accepted a failed restart.");
#else
            if (!UpdateInstaller.Restarting) throw new Exception("No restart session.");
            VerifyRecord(store, 3200);
            using (var self = Process.GetCurrentProcess())
                File.WriteAllLines(Local("child.id"), new[] { self.Id.ToString(), self.StartTime.ToUniversalTime().Ticks.ToString() });
            if (File.Exists(Local("timeout.flag")))
            {
                // Holding both files makes an early rollback observable, even if the process exits shortly afterwards.
                using (File.Open(store.FilePath, FileMode.Open, FileAccess.Read, FileShare.Read))
                using (File.Open(Assembly.GetExecutingAssembly().Location, FileMode.Open, FileAccess.Read, FileShare.Read))
                {
                    File.WriteAllText(Local("child-hung"), "No startup confirmation");
                    WaitForRelease();
                }
                return 43;
            }
            if (File.Exists(Path.Combine(Folder, "rollback.flag")))
            {
                File.WriteAllText(Path.Combine(Folder, "child-failed"), "exit before handshake");
                return 42;
            }
            if (!UpdateInstaller.ConfirmStartup()) throw new Exception("No startup confirmation.");
            // Keep the fixture running until its background cleanup can remove the previous image.
            if (!SpinWait.SpinUntil(() => Directory.GetFiles(Folder, "*.bak").Length == 0, 17000))
                throw new Exception("The old executable backup was not removed.");
            File.WriteAllText(Path.Combine(Folder, "child-ready"), Release);
            WaitForRelease();
#endif
            return 0;
        }
        catch (Exception ex) { File.WriteAllText(Local(Release + ".error"), ex.ToString()); return 1; }
    }
}
