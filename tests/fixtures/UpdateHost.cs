// Build twice and run from an isolated fixture folder. No UI or network calls.
using System;
using System.IO;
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

    static int Main(string[] args)
    {
        try
        {
            var store = new ProfileStore(Path.Combine(Folder, "profiles-v2.xml"));
            store.Load();
#if OLD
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
            try { UpdateInstaller.Install(next, staged, store); }
            catch (IOException)
            {
                if (!File.Exists(Path.Combine(Folder, "child-failed"))) throw;
                return 0;
            }
            if (File.Exists(Path.Combine(Folder, "rollback.flag")))
                throw new Exception("Installer accepted a failed restart.");
#else
            if (!UpdateInstaller.Restarting) throw new Exception("No restart session.");
            GameProfile profile = store.Find(Game);
            if (profile == null || profile.Counts != 13456 || profile.Dpi != 1600 || profile.Sensitivity != 0.83m ||
                profile.ViewMode != 1 || profile.ViewKey != 2 || profile.Matches[2] != 99 ||
                store.LastSource != Game || store.OutputDpi != 3200)
                throw new Exception("Failed to reload the original profile.");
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
#endif
            return 0;
        }
        catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
    }
}
