using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Xml;
using System.Xml.Linq;

public sealed class GameProfile
{
    public string Name { get; set; }
    public long Counts { get; set; }
    public decimal Sensitivity { get; set; }
    public int Dpi { get; set; }
    public DateTime MeasuredUtc { get; set; }
    public int AutoScore { get; set; }
    public int ViewMode { get; set; } // 0 normal, 1 hold, 2 toggle
    public int ViewKey { get; set; }
    public bool UseCurrentStart { get; set; }
    public int[] Matches { get; set; }
    public string Samples { get; set; }

    internal const string ScopeSuffix = " · 开镜";
    public string GameName
    {
        get { return ViewMode != 0 && Name.EndsWith(ScopeSuffix, StringComparison.Ordinal)
            ? Name.Substring(0, Name.Length - ScopeSuffix.Length) : Name; }
    }
    public string MatchText
    {
        get { return Matches == null ? "" : string.Join(" / ", Matches.Select(v => v + "%")); }
    }

    internal GameProfile Copy()
    {
        var copy = (GameProfile)MemberwiseClone();
        if (Matches != null) copy.Matches = (int[])Matches.Clone();
        return copy;
    }
}

public sealed class ProfileStore
{
    const int MaxFileBytes = 4 * 1024 * 1024;
    Dictionary<string, GameProfile> games = new Dictionary<string, GameProfile>(StringComparer.OrdinalIgnoreCase);
    string loadedHash;
    bool loaded;
    readonly string previousFile;

    public string FilePath { get; private set; }
    public string LastSource { get; set; }
    public string LastTarget { get; set; }
    public int OutputDpi { get; set; }
    public int SpeedIndex { get; set; }
    public int SourcePlayDpi { get; set; }
    public decimal SourcePlaySensitivity { get; set; }

    public ProfileStore() : this(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "鼠标灵敏度转换", "profiles-v2.xml"), "profiles.xml") { }

    internal ProfileStore(string filePath, string legacyFile) : this(filePath)
    {
        previousFile = Path.Combine(Path.GetDirectoryName(FilePath), legacyFile);
    }

    public ProfileStore(string filePath)
    {
        FilePath = Path.GetFullPath(filePath);
        LastSource = LastTarget = "";
        OutputDpi = 800;
        SpeedIndex = 1;
    }

    public GameProfile[] Profiles
    {
        get { return games.Values.OrderBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase).Select(p => p.Copy()).ToArray(); }
    }

    public GameProfile Find(string name)
    {
        GameProfile profile;
        return name != null && games.TryGetValue(name.Trim(), out profile) ? profile.Copy() : null;
    }

    // Find and Profiles only expose copies, and Upsert replaces an entry rather
    // than mutating it. Stage the selection and the index together until Save
    // has successfully compared and replaced the on-disk XML.
    internal void Commit(Action<ProfileStore> change)
    {
        if (!loaded) throw new InvalidOperationException("配置未成功载入，无法保存。");
        var next = (ProfileStore)MemberwiseClone();
        next.games = new Dictionary<string, GameProfile>(games, games.Comparer);
        change(next);
        next.Save();
        Apply(next);
    }

    void Apply(ProfileStore next)
    {
        games = next.games;
        LastSource = next.LastSource;
        LastTarget = next.LastTarget;
        OutputDpi = next.OutputDpi;
        SpeedIndex = next.SpeedIndex;
        SourcePlayDpi = next.SourcePlayDpi;
        SourcePlaySensitivity = next.SourcePlaySensitivity;
        loadedHash = next.loadedHash;
    }

    internal void Remove(string name)
    {
        if (name == null || !games.Remove(name.Trim()))
            throw new InvalidOperationException("未找到要删除的游戏记录。");
        if (String.Equals(LastSource, name.Trim(), StringComparison.OrdinalIgnoreCase))
        {
            LastSource = "";
            SourcePlayDpi = 0;
            SourcePlaySensitivity = 0;
        }
        if (String.Equals(LastTarget, name.Trim(), StringComparison.OrdinalIgnoreCase))
        {
            LastTarget = "";
            OutputDpi = 800;
        }
    }

    public void Upsert(GameProfile profile)
    {
        if (profile == null || String.IsNullOrWhiteSpace(profile.Name))
            throw new ArgumentException("请输入游戏名。");
        XmlConvert.VerifyXmlChars(profile.Name);
        if (profile.Counts <= 0 || profile.Dpi <= 0 || profile.Sensitivity <= 0 || profile.MeasuredUtc == DateTime.MinValue ||
            profile.AutoScore < 0 || profile.AutoScore > 100)
            throw new ArgumentException("测量记录需要有效的转身计数、灵敏度、DPI 和时间。");
        if (profile.ViewMode < 0 || profile.ViewMode > 2 ||
            (profile.ViewMode != 0 && (profile.ViewKey < 1 || profile.ViewKey > 255)))
            throw new ArgumentException("开镜方式或按键无效。");
        if (profile.Matches != null && (profile.Matches.Length != 3 || profile.Matches.Any(x => x < 0 || x > 100)))
            throw new ArgumentException("三圈匹配度数据无效。");
        GameProfile copy = profile.Copy();
        copy.Name = copy.Name.Trim();
        copy.MeasuredUtc = copy.MeasuredUtc.ToUniversalTime();
        games[copy.Name] = copy;
    }

    static string Hash(byte[] data)
    {
        using (SHA256 sha = SHA256.Create())
            return Convert.ToBase64String(sha.ComputeHash(data));
    }

    byte[] ReadCurrent(string path)
    {
        try
        {
            using (FileStream stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete))
            {
                if (stream.Length > MaxFileBytes)
                    throw new InvalidDataException("配置文件超过 4 MB。");
                using (BinaryReader reader = new BinaryReader(stream))
                    return reader.ReadBytes((int)stream.Length);
            }
        }
        catch (FileNotFoundException) { return null; }
        catch (DirectoryNotFoundException) { return null; }
    }

    public void Load()
    {
        loaded = false;
        var incoming = new ProfileStore(FilePath);
        try
        {
            byte[] data = ReadCurrent(FilePath);
            // Import once. Older builds rewrite the complete XML and cannot preserve
            // the view key, mode and per-turn matches, so keep their file intact.
            bool migrating = false;
            if (data == null && previousFile != null)
            {
                data = ReadCurrent(previousFile);
                migrating = data != null;
            }
            if (data != null)
            {
                XmlReaderSettings settings = new XmlReaderSettings {
                    DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = MaxFileBytes };
                using (var stream = new MemoryStream(data))
                using (var reader = XmlReader.Create(stream, settings))
                {
                    XElement root = XElement.Load(reader);
                    string version = (string)root.Attribute("version");
                    if (root.Name != "profiles" || (version != "1" && version != "2"))
                        throw new InvalidDataException("无法识别配置格式或版本。");
                    XElement selection = root.Element("selection");
                    if (selection == null) throw new InvalidDataException("缺少上次选择。");
                    incoming.LastSource = (string)selection.Attribute("source") ?? "";
                    incoming.LastTarget = (string)selection.Attribute("target") ?? "";
                    incoming.OutputDpi = (int)selection.Attribute("outputDpi");
                    incoming.SpeedIndex = (int)selection.Attribute("speed");
                    incoming.SourcePlayDpi = (int?)selection.Attribute("sourcePlayDpi") ?? 0;
                    incoming.SourcePlaySensitivity = (decimal?)selection.Attribute("sourcePlaySensitivity") ?? 0;
                    incoming.CheckSelection();
                    foreach (var item in root.Elements("game"))
                    {
                        string name = (string)item.Attribute("name");
                        if (incoming.Find(name) != null) throw new InvalidDataException("配置中存在重复游戏名。");
                        incoming.Upsert(new GameProfile {
                            Name = name, Counts = (long)item.Attribute("counts"), Dpi = (int)item.Attribute("dpi"),
                            Sensitivity = (decimal)item.Attribute("sensitivity"),
                            AutoScore = (int?)item.Attribute("autoScore") ?? 0,
                            ViewMode = (int?)item.Attribute("viewMode") ?? 0,
                            ViewKey = (int?)item.Attribute("viewKey") ?? 0,
                            UseCurrentStart = (bool?)item.Attribute("useCurrentStart") ?? false,
                            Samples = (string)item.Attribute("samples"),
                            Matches = item.Attribute("matches") == null ? null :
                                item.Attribute("matches").Value.Split(',').Select(XmlConvert.ToInt32).ToArray(),
                            MeasuredUtc = XmlConvert.ToDateTime((string)item.Attribute("measuredUtc"), XmlDateTimeSerializationMode.Utc)
                        });
                    }
                }
            }
            incoming.loadedHash = data == null || migrating ? null : Hash(data);
            Apply(incoming);
            loaded = true;
            if (migrating) Save();
        }
        catch (Exception ex)
        {
            throw new IOException("配置读取失败。原文件已保留。请检查配置文件后重新打开程序。 " + ex.Message, ex);
        }
    }

    void CheckSelection()
    {
        if (OutputDpi <= 0 || SpeedIndex < 0 || SpeedIndex > 2)
            throw new InvalidDataException("配置中的输出 DPI 或连续转速无效。");
        if (SourcePlayDpi < 0 || SourcePlaySensitivity < 0)
            throw new InvalidDataException("原游戏游玩 DPI 和灵敏度不能为负数。");
    }

    public void Save()
    {
        if (!loaded) throw new InvalidOperationException("配置未成功载入，无法保存。");
        CheckSelection();
        // All program instances serialize the compare-and-replace operation for the same path.
        string mutexName = @"Local\MouseSensitivityProfiles-" +
            Hash(Encoding.UTF8.GetBytes(FilePath.ToUpperInvariant())).Replace('/', '_');
        using (var mutex = new Mutex(false, mutexName))
        {
            try
            {
                if (!mutex.WaitOne(3000)) throw new IOException("配置正在被其他实例使用，请稍后再试。");
            }
            catch (AbandonedMutexException) { /* The previous writer exited. The disk version is checked below. */ }
            try { SaveWithLock(); }
            finally { mutex.ReleaseMutex(); }
        }
    }

    // Snapshot the exact bytes that were loaded/saved, never a partial reserialization.
    // A concurrent writer wins: do not restart with a stale in-memory selection.
    internal void BackupForUpdate()
    {
        if (!loaded) throw new IOException("配置未成功载入，已暂停更新。");
        byte[] data = ReadCurrent(FilePath);
        if ((data == null ? null : Hash(data)) != loadedHash)
            throw new IOException("游戏记录已在其他窗口更改，请重新打开程序后再更新。");
        if (data == null) return;
        string folder = Path.Combine(Path.GetDirectoryName(FilePath), "Backups");
        Directory.CreateDirectory(folder);
        string file = Path.Combine(folder, "profiles-v2-" + DateTime.Now.ToString("yyyyMMdd-HHmmss-fff",
            System.Globalization.CultureInfo.InvariantCulture) + ".xml");
        using (var stream = new FileStream(file, FileMode.CreateNew, FileAccess.Write, FileShare.None))
        {
            stream.Write(data, 0, data.Length);
            stream.Flush(true);
        }
    }

    void SaveWithLock()
    {
        byte[] current = ReadCurrent(FilePath);
        if ((current == null ? null : Hash(current)) != loadedHash)
            throw new IOException("配置文件已被其他实例或编辑器修改，请重新打开程序载入最新记录后再保存。");
        var root = new XElement("profiles", new XAttribute("version", 2),
            new XElement("selection", new XAttribute("source", LastSource ?? ""), new XAttribute("target", LastTarget ?? ""),
                new XAttribute("outputDpi", OutputDpi), new XAttribute("speed", SpeedIndex),
                new XAttribute("sourcePlayDpi", SourcePlayDpi), new XAttribute("sourcePlaySensitivity", SourcePlaySensitivity)));
        foreach (var profile in Profiles)
            root.Add(new XElement("game", new XAttribute("name", profile.Name), new XAttribute("counts", profile.Counts),
                profile.AutoScore > 0 ? new XAttribute("autoScore", profile.AutoScore) : null,
                profile.ViewMode != 0 ? new XAttribute("viewMode", profile.ViewMode) : null,
                profile.ViewMode != 0 ? new XAttribute("viewKey", profile.ViewKey) : null,
                profile.UseCurrentStart ? new XAttribute("useCurrentStart", true) : null,
                profile.Matches != null ? new XAttribute("matches", string.Join(",", profile.Matches)) : null,
                profile.Samples != null ? new XAttribute("samples", profile.Samples) : null,
                new XAttribute("sensitivity", profile.Sensitivity), new XAttribute("dpi", profile.Dpi),
                new XAttribute("measuredUtc", XmlConvert.ToString(profile.MeasuredUtc, XmlDateTimeSerializationMode.Utc))));
        string directory = Path.GetDirectoryName(FilePath);
        Directory.CreateDirectory(directory);
        string temp = Path.Combine(directory, Guid.NewGuid().ToString("N") + ".tmp");
        try
        {
            string nextHash;
            using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None))
            {
                new XDocument(root).Save(stream);
                if (stream.Length > MaxFileBytes) throw new InvalidDataException("配置文件超过 4 MB。");
                stream.Flush(true);
                stream.Position = 0;
                using (SHA256 sha = SHA256.Create()) nextHash = Convert.ToBase64String(sha.ComputeHash(stream));
            }
            if (current == null) File.Move(temp, FilePath);
            else File.Replace(temp, FilePath, null);
            loadedHash = nextHash;
        }
        finally
        {
            if (File.Exists(temp)) File.Delete(temp);
        }
    }
}
