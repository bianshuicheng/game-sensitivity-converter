using System;
using System.IO;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Threading;

public sealed partial class Converter
{
    static UpdateRelease ReadFeed(string json, string current)
    {
        using (var stream = new MemoryStream(Encoding.UTF8.GetBytes(json)))
            return UpdateFeed.Parse(stream, new Version(current));
    }

    static void RejectFeed(Action operation, string name)
    {
        try { operation(); }
        catch (InvalidDataException) { return; }
        throw new Exception("Update must reject " + name);
    }

    static void CheckFeed(string dir)
    {
        string hash = new string('a', 64);
        string asset = "{\"name\":\"SensitivityConverter.exe\",\"state\":\"uploaded\",\"size\":180000," +
            "\"digest\":\"sha256:" + hash + "\",\"browser_download_url\":\"https://github.com/" +
            "bianshuicheng/game-sensitivity-converter/releases/download/v0.10.0/SensitivityConverter.exe\"}";
        string json = "{\"draft\":false,\"prerelease\":false,\"tag_name\":\"v0.10.0\"," +
            "\"assets\":[{\"name\":\"notes.txt\"}," + asset + "]}";
        var item = ReadFeed(json, "0.9");
        Check(item.Version == new Version(0, 10, 0, 0) && item.Tag == "v0.10.0" &&
            item.Size == 180000 && item.Sha256 == hash, "numeric comparison, metadata");
        string html = "<a href=\"/bianshuicheng/game-sensitivity-converter/releases/download/v0.10.0/SensitivityConverter.exe\">" +
            "</a><clipboard-copy aria-label=\"Copy to clipboard digest for SensitivityConverter.exe\" " +
            "type=\"button\" value=\"sha256:" + hash + "\"></clipboard-copy>";
        Check(UpdateFeed.ReadAssetDigest(html, item.Tag) == hash, "public asset digest");
        RejectFeed(() => UpdateFeed.ReadAssetDigest(html, "v0.11.0"), "asset for wrong tag");
        RejectFeed(() => UpdateFeed.ReadAssetDigest(html.Replace("digest for Sensitivity", "digest for Another"), item.Tag),
            "digest for wrong asset");
        RejectFeed(() => UpdateFeed.ReadAssetDigest(html + html, item.Tag), "ambiguous public digest");
        RejectFeed(() => UpdateFeed.ReadAssetDigest(html.Replace(hash, ""), item.Tag), "missing public digest");
        Check(ReadFeed(json, "0.10") == null && ReadFeed(json, "0.10.0.0") == null &&
            ReadFeed(json, "0.10.1") == null, "same or older releases");
        Check(ReadFeed(json.Replace("v0.10.0", "v0.10.0.1"), "0.10.0") != null, "revision update");
        Check(ReadFeed(json.Replace("draft\":false", "draft\":true"), "0.9") == null &&
            ReadFeed(json.Replace("prerelease\":false", "prerelease\":true"), "0.9") == null, "stable channel");
        foreach (string bad in new[] {
            json.Replace("v0.10.0", "../v0.10.0"), json.Replace("v0.10.0", "v0.10.0-rc1"),
            json.Replace("github.com/", "example.com/"), json.Replace("https:", "http:"),
            json.Replace("uploaded", "starter"), json.Replace(asset, asset + "," + asset),
            json.Replace("SensitivityConverter.exe", "Other.exe"), json.Replace("180000", "0"),
            json.Replace("180000", "100000000"), json.Replace("sha256:", "sha1:"),
            json.Replace(hash, new string('g', 64)), json.Replace(hash, ""), "{}" })
            RejectFeed(() => ReadFeed(bad, "0.9"), "invalid release metadata");

        const string cdn = "https://release-assets.githubusercontent.com";
        Check(UpdateFeed.IsAssetHost(new Uri(cdn + "/asset?token=example")) &&
            !UpdateFeed.IsAssetHost(new Uri(cdn + ".example.com/file")) &&
            !UpdateFeed.IsAssetHost(new Uri(cdn + ":444/asset")) &&
            !UpdateFeed.IsAssetHost(new Uri(cdn.Replace("https:", "http:"))) &&
            !UpdateFeed.IsAssetHost(new Uri("https://name@objects.githubusercontent.com")), "asset redirects");
        RejectFeed(() => UpdateFeed.CopyBounded(new MemoryStream(new byte[11]), Stream.Null, 10, null,
            CancellationToken.None), "oversized response without Content-Length");
        using (var source = new CancellationTokenSource())
        using (var data = new MemoryStream(new byte[100000]))
        {
            bool cancelled = false;
            try
            {
                UpdateFeed.CopyBounded(data, Stream.Null, data.Length, p => source.Cancel(), source.Token);
            }
            catch (OperationCanceledException) { cancelled = true; }
            Check(cancelled && data.Position < data.Length, "cancel during download");
        }

        string temp = Path.Combine(dir, Guid.NewGuid() + ".tmp");
        var assembly = Assembly.GetExecutingAssembly();
        Version version = assembly.GetName().Version;
        string tag = "v" + version;
        File.Copy(assembly.Location, temp);
        try
        {
            long size = new FileInfo(temp).Length;
            using (var stream = File.Open(temp, FileMode.Open, FileAccess.Read, FileShare.Read))
            using (var sha = SHA256.Create())
            {
                string actual = BitConverter.ToString(sha.ComputeHash(stream)).Replace("-", "").ToLowerInvariant();
                UpdateFeed.Verify(new UpdateRelease(version, tag, actual, size), temp);
                RejectFeed(() => UpdateFeed.Verify(new UpdateRelease(version, tag, actual, size - 1), temp), "size");
                RejectFeed(() => UpdateFeed.Verify(new UpdateRelease(version, tag, hash, size), temp), "digest");
                RejectFeed(() => UpdateFeed.Verify(new UpdateRelease(new Version(55, 0), "v55.0", actual, size), temp),
                    "assembly version");
            }
            bool refused = false;
            try { UpdateFeed.Download(item, temp, null, CancellationToken.None); }
            catch (IOException) { refused = true; }
            Check(refused && new FileInfo(temp).Length == size, "never overwrite an existing destination");
        }
        finally { File.Delete(temp); }
    }
}
