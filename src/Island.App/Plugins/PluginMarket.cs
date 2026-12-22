using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace Island.App;

internal record MarketEntry(string Id, string Name, string Version, string Author, string Description,
    string Category, bool Featured, int Size, string Sha256, int ApiVersion, string Runtime,
    string[] Platforms, string[] Permissions, string[] Network, string? Icon = null)
{
    internal bool CanUpdate(PluginItem? item) =>
        item != null && System.Version.Parse(Version) > System.Version.Parse(item.Info.Version);

    internal PluginPackage Verify(byte[] bytes)
    {
        if (bytes.Length != Size || !Convert.ToHexString(SHA256.HashData(bytes)).Equals(Sha256, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("下载的文件与市场摘要不符，已停止安装。");
        var package = PluginPackage.Read(bytes);
        var m = package.Info;
        if (m.Id != Id || m.Version != Version || m.Name != Name || m.Author != Author || m.Description != Description ||
            m.ApiVersion != ApiVersion || m.Runtime != Runtime || !m.Platforms.SequenceEqual(Platforms) ||
            !m.Network.SequenceEqual(Network) || !m.Permissions.SequenceEqual(Permissions))
            throw new InvalidDataException("安装包信息或权限与市场记录不一致。");
        return package;
    }
}

internal record MarketIndex(int SchemaVersion, int Revision, MarketEntry[] Plugins, string[] Revoked)
{
    internal static MarketIndex Parse(byte[] bytes)
    {
        var index = JsonSerializer.Deserialize<MarketIndex>(bytes, JsonSerializerOptions.Web);
        if (index is not { SchemaVersion: 1, Revision: > 0, Plugins.Length: <= 500, Revoked: not null })
            throw new InvalidDataException("市场索引格式不兼容。");
        foreach (var p in index.Plugins)
        {
            if (p == null || p.Id is not { Length: <= 80 } || !Regex.IsMatch(p.Id, @"\A[a-z][a-z0-9-]*(\.[a-z][a-z0-9-]*){2,}\z") ||
                !Version.TryParse(p.Version, out var v) || v.Build < 0 || v.Revision >= 0 || v.ToString() != p.Version ||
                p.Size is <= 0 or > 262144 || p.Sha256 is not { Length: 64 } || !p.Sha256.All(Uri.IsHexDigit) ||
                p.Name is not { Length: > 0 and <= 20 } || p.Description is not { Length: <= 300 } ||
                p.Category is not { Length: > 0 and <= 16 } || p.Author is not { Length: <= 80 } ||
                p.Network == null || p.Permissions == null || p.Platforms == null)
                throw new InvalidDataException("市场条目不完整或无效。");
        }
        if (index.Plugins.DistinctBy(p => p.Id).Count() != index.Plugins.Length)
            throw new InvalidDataException("市场存在重复的插件 ID。");
        return index with { Plugins = index.Plugins.Where(p => p.Platforms.Contains("windows") &&
            p.ApiVersion == 1 && p.Runtime == "island-card/1" && !index.Revoked.Contains(p.Sha256, StringComparer.OrdinalIgnoreCase)).ToArray() };
    }
}

internal sealed class PluginMarket(Func<string?> credential)
{
    private static readonly HttpClient Http = new(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false })
    {
        BaseAddress = new Uri("https://gitlab.hd123.com/api/v4/projects/4371/"),
        Timeout = TimeSpan.FromSeconds(20), MaxResponseContentBufferSize = 524288
    };

    private async Task<byte[]> Read(string path, CancellationToken cancellation)
    {
        string? token = credential();
        const string hint = "请在「版本与更新」配置可读取插件项目和软件包的 GitLab 令牌。";
        if (string.IsNullOrWhiteSpace(token)) throw new InvalidOperationException(hint);
        using var request = new HttpRequestMessage(HttpMethod.Get, path);
        request.Headers.Add("PRIVATE-TOKEN", token);
        request.Headers.CacheControl = new() { NoCache = true };
        using var response = await Http.SendAsync(request, cancellation);
        if (response.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.Unauthorized or HttpStatusCode.NotFound)
            throw new InvalidDataException($"GitLab 资源不可用（{(int)response.StatusCode}）。{hint}");
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadAsByteArrayAsync(cancellation);
    }

    internal async Task<MarketIndex> Fetch(CancellationToken cancellation = default) =>
        MarketIndex.Parse(await Read("repository/files/registry.json/raw?ref=main", cancellation));

    internal async Task<string> Document(MarketEntry entry, bool changes, CancellationToken cancellation)
    {
        string file = changes ? "CHANGELOG.md" : "README.md";
        string path = Uri.EscapeDataString($"plugins/{entry.Id}/{file}");
        var bytes = await Read($"repository/files/{path}/raw?ref=main", cancellation);
        if (bytes.Length > 65536) throw new InvalidDataException("插件文档过长。");
        return System.Text.Encoding.UTF8.GetString(bytes);
    }

    internal async Task<PluginPackage> Download(MarketEntry entry, CancellationToken cancellation = default)
    {
        // Recheck availability and revocation before accepting even an already displayed offer.
        var latest = (await Fetch(cancellation)).Plugins.SingleOrDefault(p => p.Id == entry.Id);
        if (latest == null || latest.Version != entry.Version || latest.Sha256 != entry.Sha256)
            throw new InvalidDataException("市场条目已变更，请刷新后重试。");
        string file = $"{latest.Id}-{latest.Version}.island";
        return latest.Verify(await Read($"packages/generic/{latest.Id}/{latest.Version}/{file}", cancellation));
    }
}
