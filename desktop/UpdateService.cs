using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Reflection;
using System.Text.Json;

namespace SubGuardManager;

public sealed record UpdateReleaseInfo(
    string TagName,
    Version ParsedVersion,
    string HtmlUrl,
    string DownloadUrl,
    long AssetSize,
    string ReleaseNotes,
    DateTimeOffset? PublishedAt);

public sealed record UpdateCheckResult(
    bool Success,
    bool HasUpdate,
    Version CurrentVersion,
    UpdateReleaseInfo? LatestRelease,
    string Message);

public static class UpdateService
{
    private const string SetupAssetName = "SubGuardManager-Setup.exe";

    public static Version CurrentVersion
    {
        get
        {
            var v = Assembly.GetExecutingAssembly().GetName().Version;
            return v != null ? NormalizeVersion(v) : new Version(1, 0, 0, 0);
        }
    }

    public static string CurrentVersionTag => $"v{CurrentVersion}";

    public static Version NormalizeVersion(Version v)
    {
        return new Version(
            Math.Max(0, v.Major),
            Math.Max(0, v.Minor),
            Math.Max(0, v.Build),
            Math.Max(0, v.Revision));
    }

    public static bool TryParseTagVersion(string? tag, out Version version)
    {
        version = new Version(0, 0, 0, 0);
        if (string.IsNullOrWhiteSpace(tag))
            return false;

        var clean = tag.Trim().TrimStart('v', 'V');
        var dashIdx = clean.IndexOf('-');
        if (dashIdx >= 0)
            clean = clean[..dashIdx];

        if (!Version.TryParse(clean, out var parsed))
            return false;

        version = NormalizeVersion(parsed);
        return true;
    }

    public static async Task<UpdateCheckResult> CheckForUpdateAsync(CancellationToken ct = default)
    {
        var current = CurrentVersion;

        try
        {
            var release = await FetchLatestFromGitHubApiAsync(ct).ConfigureAwait(false);
            if (release == null)
                release = await FetchLatestViaRedirectFallbackAsync(ct).ConfigureAwait(false);

            if (release == null)
                return new UpdateCheckResult(false, false, current, null, "未能从 GitHub 解析到有效版本信息。");

            var hasUpdate = release.ParsedVersion > current;
            var msg = hasUpdate
                ? $"发现新版本 {release.TagName}（当前 {CurrentVersionTag}）"
                : $"当前已是最新版本（{CurrentVersionTag}）";

            return new UpdateCheckResult(true, hasUpdate, current, release, msg);
        }
        catch (OperationCanceledException)
        {
            return new UpdateCheckResult(false, false, current, null, "检查更新已取消。");
        }
        catch (Exception ex)
        {
            return new UpdateCheckResult(false, false, current, null, $"检查更新失败：{ex.Message}");
        }
    }

    private static HttpClient CreateShortLivedClient(bool allowRedirect = true, int timeoutSeconds = 20)
    {
        var handler = new HttpClientHandler
        {
            AllowAutoRedirect = allowRedirect,
            AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate
        };
        var client = new HttpClient(handler)
        {
            Timeout = TimeSpan.FromSeconds(timeoutSeconds)
        };
        client.DefaultRequestHeaders.UserAgent.Clear();
        client.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("SubGuardManager", CurrentVersion.ToString()));
        return client;
    }

    private static async Task<UpdateReleaseInfo?> FetchLatestFromGitHubApiAsync(CancellationToken ct)
    {
        using var client = CreateShortLivedClient(allowRedirect: true, timeoutSeconds: 15);
        client.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));

        using var resp = await client.GetAsync(AppLinks.ReleasesLatestApiUrl, ct).ConfigureAwait(false);
        if (resp.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.TooManyRequests)
            return null; // 触发限流时自动回退到无 API 限流的重定向解析

        if (!resp.IsSuccessStatusCode)
            throw new HttpRequestException($"GitHub API 返回状态码 {(int)resp.StatusCode}");

        await using var stream = await resp.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: ct).ConfigureAwait(false);
        var root = doc.RootElement;

        var tag = root.TryGetProperty("tag_name", out var tagEl) ? tagEl.GetString() ?? string.Empty : string.Empty;
        if (!TryParseTagVersion(tag, out var parsedVer))
            return null;

        var htmlUrl = root.TryGetProperty("html_url", out var htmlEl) && !string.IsNullOrWhiteSpace(htmlEl.GetString())
            ? htmlEl.GetString()!
            : AppLinks.ReleasesLatestUrl;
        var body = root.TryGetProperty("body", out var bodyEl) ? bodyEl.GetString() ?? string.Empty : string.Empty;

        DateTimeOffset? publishedAt = null;
        if (root.TryGetProperty("published_at", out var pubEl) &&
            DateTimeOffset.TryParse(pubEl.GetString(), out var parsedDate))
        {
            publishedAt = parsedDate;
        }

        var downloadUrl = string.Empty;
        long assetSize = 0;

        if (root.TryGetProperty("assets", out var assetsEl) && assetsEl.ValueKind == JsonValueKind.Array)
        {
            foreach (var asset in assetsEl.EnumerateArray())
            {
                var name = asset.TryGetProperty("name", out var nEl) ? nEl.GetString() ?? string.Empty : string.Empty;
                if (string.Equals(name, SetupAssetName, StringComparison.OrdinalIgnoreCase))
                {
                    downloadUrl = asset.TryGetProperty("browser_download_url", out var dEl) ? dEl.GetString() ?? string.Empty : string.Empty;
                    if (asset.TryGetProperty("size", out var sEl) && sEl.TryGetInt64(out var sz))
                        assetSize = sz;
                    break;
                }
            }
        }

        if (string.IsNullOrWhiteSpace(downloadUrl))
            downloadUrl = $"{AppLinks.GitHubRepoUrl}/releases/download/{tag}/{SetupAssetName}";

        return new UpdateReleaseInfo(tag, parsedVer, htmlUrl, downloadUrl, assetSize, body.Trim(), publishedAt);
    }

    private static async Task<UpdateReleaseInfo?> FetchLatestViaRedirectFallbackAsync(CancellationToken ct)
    {
        using var client = CreateShortLivedClient(allowRedirect: false, timeoutSeconds: 15);
        using var req = new HttpRequestMessage(HttpMethod.Head, AppLinks.ReleasesLatestUrl);
        using var resp = await client.SendAsync(req, ct).ConfigureAwait(false);

        var location = resp.Headers.Location?.ToString();
        if (string.IsNullOrWhiteSpace(location))
            return null;

        const string marker = "/releases/tag/";
        var idx = location.IndexOf(marker, StringComparison.OrdinalIgnoreCase);
        if (idx < 0)
            return null;

        var tag = location[(idx + marker.Length)..].Trim().Trim('/');
        if (!TryParseTagVersion(tag, out var parsedVer))
            return null;

        var htmlUrl = location.StartsWith("http", StringComparison.OrdinalIgnoreCase)
            ? location
            : $"https://github.com{location}";
        var downloadUrl = $"{AppLinks.GitHubRepoUrl}/releases/download/{tag}/{SetupAssetName}";
        return new UpdateReleaseInfo(tag, parsedVer, htmlUrl, downloadUrl, 0, string.Empty, null);
    }

    public static async Task<string> DownloadInstallerAsync(
        UpdateReleaseInfo release,
        Action<double, long, long>? onProgress,
        CancellationToken ct = default)
    {
        var updateDir = Path.Combine(Path.GetTempPath(), "SubGuardUpdate");
        Directory.CreateDirectory(updateDir);

        var safeTag = string.Concat(release.TagName.Where(c => char.IsLetterOrDigit(c) || c == '.' || c == '-' || c == '_'));
        if (string.IsNullOrWhiteSpace(safeTag))
            safeTag = "latest";

        var finalPath = Path.Combine(updateDir, $"SubGuardManager-Setup-{safeTag}.exe");
        var tempPath = finalPath + ".downloading";

        using var client = CreateShortLivedClient(allowRedirect: true, timeoutSeconds: 120);
        using var resp = await client.GetAsync(release.DownloadUrl, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
        resp.EnsureSuccessStatusCode();

        var totalBytes = resp.Content.Headers.ContentLength ?? release.AssetSize;
        await using (var remote = await resp.Content.ReadAsStreamAsync(ct).ConfigureAwait(false))
        await using (var local = File.Create(tempPath))
        {
            var buffer = new byte[65536];
            long received = 0;
            var lastReport = Environment.TickCount64;

            while (true)
            {
                var read = await remote.ReadAsync(buffer, ct).ConfigureAwait(false);
                if (read == 0)
                    break;

                await local.WriteAsync(buffer.AsMemory(0, read), ct).ConfigureAwait(false);
                received += read;

                var now = Environment.TickCount64;
                if (now - lastReport >= 120 || (totalBytes > 0 && received >= totalBytes))
                {
                    lastReport = now;
                    var pct = totalBytes > 0 ? Math.Clamp((double)received / totalBytes * 100.0, 0, 100) : -1;
                    onProgress?.Invoke(pct, received, totalBytes);
                }
            }
        }

        var fi = new FileInfo(tempPath);
        if (!fi.Exists || fi.Length < 100_000)
        {
            try { File.Delete(tempPath); } catch { }
            throw new IOException("下载的安装包文件不完整（体积异常偏小）。");
        }

        if (release.AssetSize > 0 && fi.Length != release.AssetSize)
        {
            try { File.Delete(tempPath); } catch { }
            throw new IOException($"下载校验失败（预期 {release.AssetSize} 字节，实际 {fi.Length} 字节）。");
        }

        // 校验 Windows PE 文件头 "MZ" 魔数，防止被网络代理/网关返回错误 HTML 页面
        var header = new byte[2];
        await using (var checkFs = File.OpenRead(tempPath))
        {
            var headerRead = await checkFs.ReadAsync(header.AsMemory(0, 2), ct).ConfigureAwait(false);
            if (headerRead < 2 || header[0] != 0x4D || header[1] != 0x5A)
            {
                checkFs.Close();
                try { File.Delete(tempPath); } catch { }
                throw new IOException("下载校验失败：文件不是有效的 Windows 安装程序（可能被网络代理拦截）。");
            }
        }

        File.Move(tempPath, finalPath, overwrite: true);
        onProgress?.Invoke(100, fi.Length, totalBytes > 0 ? totalBytes : fi.Length);
        return finalPath;
    }

    public static void LaunchSilentUpgrade(string installerPath, bool relaunchMinimized)
    {
        var currentExe = Environment.ProcessPath;
        var targetDir = !string.IsNullOrWhiteSpace(currentExe)
            ? Path.GetDirectoryName(currentExe)
            : null;
        if (string.IsNullOrWhiteSpace(targetDir))
        {
            targetDir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "SubGuardManager");
        }
        targetDir = targetDir.TrimEnd('\\', '/');

        var args = $"--silent --dir \"{targetDir}\" --wait-pid {Environment.ProcessId}";
        if (relaunchMinimized)
            args += " --minimized";

        var psi = new ProcessStartInfo
        {
            FileName = installerPath,
            Arguments = args,
            UseShellExecute = true
        };
        Process.Start(psi);
    }
}
