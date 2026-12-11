using System.Net;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Island.Mac;

internal static partial class MacReleaseUpdates
{
    public const string ReleasesPage = "https://gitlab.hd123.com/jianglai/island/-/releases";
    private const string Host = "https://gitlab.hd123.com";
    private const string Api = Host + "/api/v4/projects/4345";
    private const string Uploads = Host + "/-/project/4345/uploads/";
    private static readonly HttpClient Http = new(new HttpClientHandler { AllowAutoRedirect = false });
    public static readonly KeychainValue Credential = new("com.myjianglai.windowsisland.updates", Host);
    public static readonly Version Current = new(typeof(MacReleaseUpdates).Assembly.GetName().Version!.ToString(3));
    public static string Architecture => RuntimeInformation.OSArchitecture == System.Runtime.InteropServices.Architecture.Arm64 ? "arm64" : "x64";

    internal sealed record Update(Version Version, int Preview, string FileName, string FileUrl, string ChecksumUrl);

    public static async Task<Update?> Check(string? token, CancellationToken cancellation)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        timeout.CancelAfter(TimeSpan.FromSeconds(20));
        Update? latest = null;
        for (int page = 1; page <= 20; page++)
        {
            using var response = await Get($"{Api}/releases?per_page=50&page={page}", token, timeout.Token);
            using var json = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(timeout.Token), cancellationToken: timeout.Token);
            foreach (var release in json.RootElement.EnumerateArray())
            {
                var tag = MacTag().Match(release.GetProperty("tag_name").GetString() ?? "");
                if (!tag.Success || !Version.TryParse(tag.Groups[1].Value, out var version) ||
                    !int.TryParse(tag.Groups[2].Value, out int preview)) continue;
                var name = $"Island-Mac-{version}-osx-{Architecture}.zip";
                var links = release.GetProperty("assets").GetProperty("links").EnumerateArray().ToArray();
                var file = FindAsset(links, name);
                var checksum = FindAsset(links, "SHA256SUMS.txt");
                if (file is null || checksum is null) continue;
                if (latest is null || version > latest.Version || (version == latest.Version && preview > latest.Preview))
                    latest = new(version, preview, name, file, checksum);
            }
            if (!response.Headers.TryGetValues("X-Next-Page", out var next) || string.IsNullOrWhiteSpace(next.FirstOrDefault()))
                return latest;
        }
        throw new IOException("发布记录过多，无法确认最新 macOS 版本。");
    }

    private static string? FindAsset(JsonElement[] links, string name)
    {
        foreach (var link in links)
        {
            if (link.GetProperty("name").GetString() != name) continue;
            var url = link.GetProperty("url").GetString() ?? "";
            if (!url.StartsWith(Uploads, StringComparison.Ordinal)) continue;
            var parts = url[Uploads.Length..].Split('/');
            if (parts.Length == 2 && parts[0].Length == 32 && parts[0].All(Uri.IsHexDigit) && parts[1] == name)
                return $"{Api}/uploads/{parts[0]}/{name}";
        }
        return null;
    }

    private static async Task<HttpResponseMessage> Get(string url, string? accessToken, CancellationToken cancellation)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        if (accessToken is not null) request.Headers.Add("PRIVATE-TOKEN", accessToken);
        var response = await Http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellation);
        if (response.IsSuccessStatusCode) return response;
        var status = response.StatusCode;
        response.Dispose();
        if (status is HttpStatusCode.NotFound or HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
            throw new IOException("无法访问 GitLab 发布。请填写有该项目读取权限的 GitLab 令牌，或打开发布页手动下载。");
        throw new IOException($"GitLab 返回 HTTP {(int)status}。");
    }

    public static async Task Download(Update update, string path, string? token, Action<int> progress, CancellationToken cancellation)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        timeout.CancelAfter(TimeSpan.FromMinutes(5));
        var ct = timeout.Token;
        using var checksum = await Get(update.ChecksumUrl, token, ct);
        await using var manifest = await checksum.Content.ReadAsStreamAsync(ct);
        var bytes = new byte[8193];
        int read = await manifest.ReadAtLeastAsync(bytes, bytes.Length, false, ct);
        if (read == bytes.Length) throw new IOException("校验清单过大。");
        string? expected = null;
        foreach (var line in System.Text.Encoding.UTF8.GetString(bytes, 0, read).Split('\n'))
        {
            var fields = line.Trim().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            if (fields.Length == 2 && fields[1] == update.FileName && fields[0].Length == 64 && fields[0].All(Uri.IsHexDigit))
                expected = fields[0];
        }
        if (expected is null) throw new IOException("校验清单未包含该安装包。");

        using var response = await Get(update.FileUrl, token, ct);
        long? size = response.Content.Headers.ContentLength;
        const long maxSize = 500_000_000;
        if (size is <= 0 or > maxSize) throw new IOException("安装包大小无效。");
        string temporary = path + "." + Guid.NewGuid().ToString("N") + ".part";
        try
        {
            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            await using var input = await response.Content.ReadAsStreamAsync(ct);
            await using (var output = File.Open(temporary, FileMode.CreateNew, FileAccess.Write))
            {
                var buffer = new byte[81920];
                long total = 0;
                int reported = 0;
                while ((read = await input.ReadAsync(buffer, ct)) > 0)
                {
                    total += read;
                    if (total > maxSize) throw new IOException("安装包超过大小限制。");
                    hash.AppendData(buffer.AsSpan(0, read));
                    await output.WriteAsync(buffer.AsMemory(0, read), ct);
                    if (size is long length)
                    {
                        int percent = (int)Math.Min(99, total * 100 / length);
                        if (percent != reported) progress(reported = percent);
                    }
                }
                if (size is long expectedSize && total != expectedSize) throw new IOException("安装包下载不完整。");
            }
            if (!Convert.ToHexString(hash.GetHashAndReset()).Equals(expected, StringComparison.OrdinalIgnoreCase))
                throw new IOException("安装包 SHA-256 校验失败。");
            File.Move(temporary, path, overwrite: true);
            progress(100);
        }
        finally
        {
            File.Delete(temporary);
        }
    }

    [GeneratedRegex(@"^v(\d+\.\d+\.\d+)-macos-preview\.(\d+)$")]
    private static partial Regex MacTag();
}
