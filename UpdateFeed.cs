using System;
using System.IO;
using System.Net;
using System.Net.Cache;
using System.Reflection;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using System.Threading;

internal sealed class UpdateRelease
{
    internal readonly Version Version;
    internal readonly string Tag, Sha256;
    internal readonly long Size;

    internal UpdateRelease(Version version, string tag, string sha256, long size)
    {
        Version = version;
        Tag = tag;
        Sha256 = sha256;
        Size = size;
    }
}

internal static class UpdateFeed
{
    const string Repository = "bianshuicheng/game-sensitivity-converter";
    const string Latest = "https://api.github.com/repos/" + Repository + "/releases/latest";
    internal const string Releases = "https://github.com/" + Repository + "/releases/";
    const string FileName = "SensitivityConverter.exe";
    const long MaxPackageSize = 32 * 1024 * 1024;

    [DataContract]
    sealed class ReleaseInfo
    {
        [DataMember(Name = "draft", IsRequired = true)] public bool Draft { get; set; }
        [DataMember(Name = "prerelease", IsRequired = true)] public bool Preview { get; set; }
        [DataMember(Name = "tag_name")] public string Tag { get; set; }
        [DataMember(Name = "assets")] public Asset[] Assets { get; set; }
    }

    [DataContract]
    sealed class Asset
    {
        [DataMember(Name = "name")] public string Name { get; set; }
        [DataMember(Name = "state")] public string State { get; set; }
        [DataMember(Name = "size")] public long Size { get; set; }
        [DataMember(Name = "digest")] public string Digest { get; set; }
        [DataMember(Name = "browser_download_url")] public string Url { get; set; }
    }

    static Version Normalize(Version value)
    {
        return new Version(value.Major, value.Minor, Math.Max(0, value.Build), Math.Max(0, value.Revision));
    }

    static Version ReadTag(string tag)
    {
        Version value;
        if (!Regex.IsMatch(tag ?? "", @"\A[vV]?[0-9]{1,5}(\.[0-9]{1,5}){1,3}\z") ||
            !Version.TryParse(tag.TrimStart('v', 'V'), out value))
            throw new InvalidDataException("无法识别 GitHub 发布的版本号。");
        return Normalize(value);
    }

    static string PackageUrl(string tag)
    {
        return Releases + "download/" + tag + "/" + FileName;
    }

    internal static UpdateRelease Check(Version current, CancellationToken cancel)
    {
        using (var json = new MemoryStream())
        {
            try { Receive(new Uri(Latest), json, 1024 * 1024, RequestKind.Api, null, cancel); }
            catch (IOException) { return CheckPublicPage(current, cancel); }
            json.Position = 0;
            return Parse(json, current);
        }
    }

    // Shared networks can exhaust the anonymous REST quota. Check the same
    // repository's latest redirect and asset metadata, never user-written notes.
    internal static UpdateRelease CheckPublicPage(Version current, CancellationToken cancel)
    {
        var headers = Receive(new Uri(Releases + "latest"), null, 0, RequestKind.Tag, null, cancel);
        string location = headers["Location"] ?? "";
        if (!location.StartsWith(Releases + "tag/", StringComparison.Ordinal))
            throw new InvalidDataException("无法确认 GitHub 最新发布的地址。");
        string tag = location.Substring((Releases + "tag/").Length);
        Version next = ReadTag(tag);
        if (next <= Normalize(current)) return null;
        string digest;
        using (var html = new MemoryStream())
        {
            Receive(new Uri(Releases + "expanded_assets/" + tag), html, 1024 * 1024, RequestKind.Assets, null, cancel);
            digest = ReadAssetDigest(System.Text.Encoding.UTF8.GetString(html.ToArray()), tag);
        }
        // The HTML rounds file sizes. HEAD gives the precise byte count without downloading the EXE.
        headers = Receive(new Uri(PackageUrl(tag)), null, 0, RequestKind.Size, null, cancel);
        long size;
        if (!long.TryParse(headers["Content-Length"], out size) || size <= 0 || size > MaxPackageSize)
            throw new InvalidDataException("无法确认 GitHub 更新文件的大小。");
        return new UpdateRelease(next, tag, digest, size);
    }

    internal static string ReadAssetDigest(string html, string tag)
    {
        string link = "href=\"" + new Uri(PackageUrl(tag)).AbsolutePath + "\"";
        var digests = Regex.Matches(html,
            @"<clipboard-copy\s[^>]*?aria-label=""Copy to clipboard digest for SensitivityConverter\.exe""[^>]*?\bvalue=""sha256:([0-9a-fA-F]{64})""",
            RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(250));
        if (!html.Contains(link) || digests.Count != 1)
            throw new InvalidDataException("未找到可信的更新文件校验值，请稍后重试。");
        return digests[0].Groups[1].Value;
    }

    internal static UpdateRelease Parse(Stream json, Version current)
    {
        ReleaseInfo info;
        try { info = (ReleaseInfo)new DataContractJsonSerializer(typeof(ReleaseInfo)).ReadObject(json); }
        catch (SerializationException) { throw new InvalidDataException("无法读取 GitHub 的版本信息。"); }
        if (info == null) throw new InvalidDataException("GitHub 没有返回版本信息。");
        if (info.Draft || info.Preview) return null;
        Version next = ReadTag(info.Tag);
        if (next <= Normalize(current)) return null;

        Asset package = null;
        foreach (Asset asset in info.Assets ?? new Asset[0])
        {
            if (asset == null || asset.Name != FileName) continue;
            if (package != null) throw new InvalidDataException("发布页存在重复的更新文件。");
            package = asset;
        }
        if (package == null || package.State != "uploaded" || package.Url != PackageUrl(info.Tag) ||
            package.Size <= 0 || package.Size > MaxPackageSize ||
            !Regex.IsMatch(package.Digest ?? "", @"\Asha256:[a-fA-F0-9]{64}\z"))
            throw new InvalidDataException("新版本缺少可校验的 EXE，请查看发布页。");
        return new UpdateRelease(next, info.Tag, package.Digest.Substring(7), package.Size);
    }

    internal static void Download(UpdateRelease release, string destination, Action<int> progress, CancellationToken cancel)
    {
        cancel.ThrowIfCancellationRequested();
        if (ReadTag(release.Tag) != Normalize(release.Version) || release.Size <= 0 || release.Size > MaxPackageSize)
            throw new InvalidDataException("更新文件信息不完整。");
        bool created = false;
        try
        {
            using (var file = new FileStream(destination, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                created = true;
                Receive(new Uri(PackageUrl(release.Tag)), file, release.Size, RequestKind.Download, progress, cancel);
                file.Flush(true);
            }
            Verify(release, destination);
            cancel.ThrowIfCancellationRequested();
            if (progress != null) progress(100);
        }
        catch
        {
            if (created)
            {
                try { File.Delete(destination); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
            throw;
        }
    }

    internal static void Verify(UpdateRelease release, string path)
    {
        using (var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
        using (var sha = SHA256.Create())
        {
            if (file.Length != release.Size || file.Length <= 0 || file.Length > MaxPackageSize)
                throw new InvalidDataException("更新文件大小不符，请重新下载。");
            string actual = BitConverter.ToString(sha.ComputeHash(file)).Replace("-", "");
            if (!String.Equals(actual, release.Sha256, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("更新文件 SHA-256 校验失败，请重新下载。");
            Version version;
            try { version = AssemblyName.GetAssemblyName(path).Version; }
            catch (BadImageFormatException) { throw new InvalidDataException("下载的文件不是有效的程序。"); }
            if (version != Normalize(release.Version))
                throw new InvalidDataException("下载的程序与发布版本不符。");
        }
    }

    // Metadata is never redirected. Only the canonical EXE URL may redirect to a GitHub asset host.
    internal static bool IsAssetHost(Uri uri)
    {
        return uri != null && uri.IsAbsoluteUri && uri.Scheme == Uri.UriSchemeHttps && uri.IsDefaultPort &&
            uri.UserInfo.Length == 0 && (uri.Host == "release-assets.githubusercontent.com" ||
                uri.Host == "objects.githubusercontent.com" || uri.Host == "github-releases.githubusercontent.com");
    }

    enum RequestKind { Api, Tag, Assets, Size, Download }

    static WebHeaderCollection Receive(Uri uri, Stream output, long limit, RequestKind kind, Action<int> progress, CancellationToken cancel)
    {
        bool package = kind == RequestKind.Download || kind == RequestKind.Size;
        cancel.ThrowIfCancellationRequested();
        // Standalone Framework executables can inherit a legacy TLS 1.0 default.
        if (ServicePointManager.SecurityProtocol != 0 && (ServicePointManager.SecurityProtocol & SecurityProtocolType.Tls12) == 0)
            ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12;
        using (var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancel))
        {
            deadline.CancelAfter(kind == RequestKind.Download ? 120000 : 15000);
            try
            {
                for (int hop = 0; ; hop++)
                {
                    deadline.Token.ThrowIfCancellationRequested();
                    var request = (HttpWebRequest)WebRequest.Create(uri);
                    request.AllowAutoRedirect = false;
                    request.CachePolicy = new RequestCachePolicy(RequestCacheLevel.NoCacheNoStore);
                    request.UserAgent = "Game-Sensitivity-Converter/" + Converter.Release;
                    request.Accept = package ? "application/octet-stream" :
                        kind == RequestKind.Api ? "application/vnd.github+json" : "text/html";
                    if (kind == RequestKind.Size || kind == RequestKind.Tag) request.Method = "HEAD";
                    request.Timeout = request.ReadWriteTimeout = 15000;
                    using (deadline.Token.Register(request.Abort))
                    using (var response = (HttpWebResponse)request.GetResponse())
                    {
                        int status = (int)response.StatusCode;
                        if (status == 301 || status == 302 || status == 303 || status == 307 || status == 308)
                        {
                            if (kind == RequestKind.Tag) return response.Headers;
                            Uri target;
                            if (!package || hop >= 3 || !Uri.TryCreate(response.Headers["Location"], UriKind.Absolute, out target) ||
                                !IsAssetHost(target))
                                throw new InvalidDataException("已拒绝非预期的 GitHub 下载地址。");
                            uri = target;
                            continue;
                        }
                        if (kind == RequestKind.Size && status == 200) return response.Headers;
                        if (output == null || status != 200 || response.ContentLength > limit ||
                            (package && response.ContentLength >= 0 && response.ContentLength != limit))
                            throw new InvalidDataException("GitHub 返回的文件大小或状态异常。");
                        using (var body = response.GetResponseStream())
                            CopyBounded(body, output, limit, progress, deadline.Token);
                        return response.Headers;
                    }
                }
            }
            catch (WebException ex)
            {
                using (var response = ex.Response as HttpWebResponse)
                {
                    cancel.ThrowIfCancellationRequested();
                    if (response != null && (response.StatusCode == HttpStatusCode.Forbidden || (int)response.StatusCode == 429))
                        throw new IOException("GitHub 暂时限制了请求，请稍后重试。");
                    if (deadline.IsCancellationRequested || ex.Status == WebExceptionStatus.Timeout)
                        throw new IOException("连接 GitHub 超时，请稍后重试。");
                    throw new IOException("无法访问 GitHub，请检查网络后重试。");
                }
            }
            catch (Exception)
            {
                if (!deadline.IsCancellationRequested) throw;
                cancel.ThrowIfCancellationRequested();
                throw new IOException("连接 GitHub 超时，请稍后重试。");
            }
        }
    }

    internal static void CopyBounded(Stream input, Stream output, long limit, Action<int> progress, CancellationToken cancel)
    {
        var buffer = new byte[32768];
        long total = 0;
        int reported = -1;
        while (true)
        {
            cancel.ThrowIfCancellationRequested();
            int count = input.Read(buffer, 0, buffer.Length);
            cancel.ThrowIfCancellationRequested();
            if (count == 0) return;
            total += count;
            if (total > limit) throw new InvalidDataException("下载的内容超过预期大小。");
            output.Write(buffer, 0, count);
            int percent = (int)Math.Min(99, total * 100 / limit);
            if (progress != null && percent != reported)
            {
                reported = percent;
                progress(percent);
            }
        }
    }
}
