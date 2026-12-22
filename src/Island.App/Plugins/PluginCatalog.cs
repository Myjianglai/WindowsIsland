using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace Island.App;

internal record PluginManifest(string Id, string Name, string Version, int ApiVersion, string Main,
    string[] Platforms, string[] Permissions, string[] Network, string Runtime, string Setting,
    Dictionary<string,string> Choices, int RefreshMinutes, string? Description = null, string? Author = null,
    Dictionary<string,string[]>? Options = null, string? Icon = null);

internal record PluginPackage(PluginManifest Info, string Script, JsonElement Sample, byte[] Bytes)
{
    internal static PluginPackage Read(byte[] bytes)
    {
        if (bytes.Length > 262144) throw new InvalidDataException("安装包超过 256 KB。");
        using var zip = new ZipArchive(new MemoryStream(bytes));
        if (zip.Entries.Count != 3) throw new InvalidDataException("安装包须包含清单、脚本和测试数据。");
        string ReadEntry(string name)
        {
            var entry = zip.GetEntry(name) ?? throw new InvalidDataException("缺少 " + name);
            using var stream = entry.Open();
            var buffer = new byte[65537];
            int size = stream.ReadAtLeast(buffer, buffer.Length, false);
            if (size == 0 || size == buffer.Length) throw new InvalidDataException("文件为空或超过 64 KB。");
            return new UTF8Encoding(false, true).GetString(buffer, 0, size);
        }
        var m = JsonSerializer.Deserialize<PluginManifest>(ReadEntry("plugin.json"), JsonSerializerOptions.Web);
        static bool Label(string? s) => !string.IsNullOrWhiteSpace(s) && s.Length <= 20 && !s.Any(char.IsControl);
        if (m == null || m.Id is not { Length: <= 80 } ||
            !Regex.IsMatch(m.Id, @"\A[a-z][a-z0-9-]*(\.[a-z][a-z0-9-]*){2,}\z") ||
            !Label(m.Name) || !Label(m.Setting) ||
            m.Description is { } description && (description.Length > 300 || description.Any(char.IsControl)) ||
            m.Author is { } author && (author.Length > 80 || author.Any(char.IsControl)) ||
            !Version.TryParse(m.Version, out var v) ||
            v.Build < 0 || v.Revision >= 0 || v.ToString() != m.Version ||
            m.ApiVersion != 1 || m.Runtime != "island-card/1" || m.Main != "dist/index.js" ||
            m.Platforms is not ["windows"] || m.RefreshMinutes is < 10 or > 1440 ||
            m.Choices is not { Count: > 0 and <= 100 } || !m.Choices.Keys.All(Label) ||
            m.Options is { } options && (options.Count > 12 || options.Any(o => !Label(o.Key) ||
                o.Value is not { Length: >= 2 and <= 8 } || !o.Value.All(Label) || o.Value.Distinct().Count() != o.Value.Length)))
            throw new InvalidDataException("插件清单不完整或与当前 Windows 卡片协议不兼容。");
        // Pilot supports only reviewed providers. Never follow a redirect outside this policy.
        bool local = m.Permissions is [] && m.Network is [] && m.Choices.Values.All(value => value == "");
        if (!local && (m.Permissions is not ["network"] || m.Network is not ["api.open-meteo.com"] ||
            m.Choices.Values.Any(url => url == null || url.Length > 1024 ||
                !url.StartsWith("https://api.open-meteo.com/v1/forecast?", StringComparison.Ordinal) ||
                !Uri.IsWellFormedUriString(url, UriKind.Absolute))))
            throw new InvalidDataException("插件请求了未开放的权限或地址。");
        return new(m, ReadEntry(m.Main), JsonSerializer.Deserialize<JsonElement>(ReadEntry("sample.json")), bytes);
    }
}

internal record PluginState(byte[] Package, bool Enabled, bool Compact, string Choice,
    PluginView? View = null, DateTimeOffset? Updated = null, bool FromMarket = false,
    Dictionary<string,string>? Options = null, int? Interval = null,
    WeatherCity[]? Cities = null, string? ClockFormat = null, WeatherHour[]? Hours = null,
    int ForecastDays = 3, WeatherDay[]? ExtraDays = null, double? WindKmh = null, double? WindDirection = null)
{
    internal string DisplayChoice => Cities == null ? Choice : Cities.FirstOrDefault()?.Name ?? "请添加城市";
}

internal sealed class PluginItem(PluginPackage package, PluginState state)
{
    internal PluginPackage Package => package;
    internal PluginManifest Info => package.Info;
    internal PluginState State { get; set; } = state;
    internal WeatherCity[] Cities => State.Cities ?? WeatherCity.Presets(Info).Where(c => c.Name == State.Choice).ToArray();
    internal CancellationTokenSource? Request;
    internal string? Error;
    internal DateTimeOffset Next;
    internal int Errors;
    internal int? Worker;
    internal Queue<string> Log { get; } = new();
    internal void Record(string text)
    {
        if (Log.Count >= 30) Log.Dequeue();
        Log.Enqueue($"{DateTime.Now:HH:mm:ss}  {text}");
    }
}

internal sealed class PluginCatalog(string root, string executable)
{
    internal static readonly PluginCatalog Current = new(Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Island", "CardPlugins"),
        Environment.ProcessPath!);
    private static readonly HttpClient Client = new(new HttpClientHandler { AllowAutoRedirect = false })
        { Timeout = TimeSpan.FromSeconds(18), MaxResponseContentBufferSize = 131072 };
    private readonly Dictionary<string, PluginItem> _items = new();
    internal IEnumerable<PluginItem> All => _items.Values;
    internal IEnumerable<PluginItem> Active => All.Where(p => p.State.Enabled);
    internal PluginItem? CompactItem => Active.FirstOrDefault(p => p.State.Compact && p.State.View != null);
    internal string Folder => root;
    internal event Action? Changed;
    internal string? Warning;
    private string FileName(string id) => Path.Combine(root, id + ".json");

    internal void Load()
    {
        if (!Directory.Exists(root)) return;
        try
        {
            foreach (var file in Directory.GetFiles(root, "*.json"))
            {
                try
                {
                    var state = JsonSerializer.Deserialize<PluginState>(File.ReadAllBytes(file))!;
                    var pkg = PluginPackage.Read(state.Package);
                    if (FileName(pkg.Info.Id) != file || !pkg.Info.Choices.ContainsKey(state.Choice) ||
                        state.Cities is { } cities && (!WeatherCity.Supports(pkg.Info) || cities.Any(c => c is not { Valid: true })))
                        throw new InvalidDataException();
                    if (state.ForecastDays is not (3 or 7 or 14)) state = state with { ForecastDays = 3 };
                    _items.Add(pkg.Info.Id, new(pkg, state));
                }
                catch { Warning = "已跳过损坏的插件记录，请重新安装。"; }
            }
        }
        catch (IOException) { Warning = "插件目录读取失败。"; }
        catch (UnauthorizedAccessException) { Warning = "无权读取插件目录。"; }
    }

    private void Save(PluginItem item, PluginState state)
    {
        Directory.CreateDirectory(root);
        string file = FileName(item.Info.Id);
        File.WriteAllBytes(file + ".tmp", JsonSerializer.SerializeToUtf8Bytes(state));
        File.Move(file + ".tmp", file, true);
        item.State = state;
    }

    internal PluginItem? Find(string id) => _items.GetValueOrDefault(id);

    internal async Task Install(PluginPackage pkg, PluginItem? previous, bool fromMarket = false)
    {
        var m = pkg.Info;
        if (previous != null && Version.Parse(m.Version) <= Version.Parse(previous.Info.Version))
            throw new InvalidDataException("已安装相同或更新版本。");
        string choice = previous != null && m.Choices.ContainsKey(previous.State.Choice)
            ? previous.State.Choice : m.Choices.Keys.First();
        // Validate offline before replacing a working installation. Never show fixture data.
        var options = m.Options?.ToDictionary(pair => pair.Key, pair =>
            previous?.State.Options?.GetValueOrDefault(pair.Key) is string saved && pair.Value.Contains(saved)
                ? saved : pair.Value[0]);
        var snapshot = previous?.State;
        await PluginEntry.Render(executable, new(pkg.Script, choice, pkg.Sample, options), CancellationToken.None);
        if (Find(m.Id) != previous || previous?.State != snapshot) throw new InvalidOperationException("安装状态已变化，请重试。");
        var item = new PluginItem(pkg, new(pkg.Bytes, previous?.State.Enabled ?? true,
            previous?.State.Compact ?? true, choice, FromMarket: fromMarket, Options: options, Interval: snapshot?.Interval,
            Cities: WeatherCity.Supports(m) ? snapshot?.Cities : null, ClockFormat: snapshot?.ClockFormat,
            ForecastDays: snapshot?.ForecastDays ?? 3));
        item.Record(previous == null ? "安装完成" : $"从 {previous.Info.Version} 更新至 {m.Version}");
        Save(item, item.State);
        previous?.Request?.Cancel();
        _items[m.Id] = item;
        Changed?.Invoke();
        Tick();
    }

    internal void Configure(PluginItem item, PluginState next)
    {
        if (Find(item.Info.Id) != item) return;
        bool changed = next.Choice != item.State.Choice || next.Options != item.State.Options ||
            next.Cities?.FirstOrDefault() != item.State.Cities?.FirstOrDefault() ||
            (next.Cities is []) != (item.State.Cities is []);
        bool reset = changed || next.ForecastDays != item.State.ForecastDays || next.Enabled != item.State.Enabled || next.Interval != item.State.Interval;
        if (changed) next = next with { View = null, Updated = null, Hours = null, ExtraDays = null, WindKmh = null, WindDirection = null };
        var before = item.State;
        Save(item, next);
        item.Record(before.Enabled == next.Enabled ? "设置已保存" : next.Enabled ? "已启用" : "已停用");
        if (reset)
        {
            item.Request?.Cancel();
            item.Request = null;
            item.Next = default;
            item.Error = null;
        }
        Changed?.Invoke();
        Tick();
    }

    internal void Remove(PluginItem item)
    {
        if (Find(item.Info.Id) != item) return;
        File.Delete(FileName(item.Info.Id));
        _items.Remove(item.Info.Id);
        item.Request?.Cancel();
        Changed?.Invoke();
    }

    internal void Stop()
    {
        foreach (var item in All) item.Request?.Cancel();
    }

    internal void Tick()
    {
        foreach (var item in Active.ToArray())
            if (item.State.Cities is not [] && item.Next <= DateTimeOffset.UtcNow) _ = Refresh(item);
    }

    internal Task Restart(PluginItem item)
    {
        item.Request?.Cancel();
        item.Request = null;
        item.Record("重新启动");
        return Refresh(item);
    }

    internal async Task Refresh(PluginItem item)
    {
        if (Find(item.Info.Id) != item || !item.State.Enabled || item.Request != null || item.State.Cities is []) return;
        using var request = new CancellationTokenSource();
        item.Request = request;
        item.Error = null;
        item.Record("开始刷新");
        Changed?.Invoke();
        try
        {
            var url = item.State.Cities?.FirstOrDefault()?.Forecast ?? item.Info.Choices[item.State.Choice];
            bool weather = WeatherCity.Supports(item.Info);
            if (weather) url = WeatherDay.RequestUrl(url, item.State.ForecastDays);
            var data = item.Package.Sample;
            if (url.Length > 0)
            {
                using var response = await Client.GetAsync(url, request.Token);
                response.EnsureSuccessStatusCode();
                data = JsonSerializer.Deserialize<JsonElement>(await response.Content.ReadAsByteArrayAsync(request.Token));
            }
            request.Token.ThrowIfCancellationRequested();
            var view = await PluginEntry.Render(executable, new(item.Package.Script, item.State.DisplayChoice, data, item.State.Options),
                request.Token, id => item.Worker = id);
            request.Token.ThrowIfCancellationRequested();
            var extra = weather ? WeatherDay.ReadExtra(data, item.State.ForecastDays) : null;
            if (weather) view = view with { Title = $"{item.State.DisplayChoice}  ·  {3 + extra!.Length} 日天气" };
            Save(item, item.State with { View = view, Updated = DateTimeOffset.Now,
                Hours = weather ? WeatherHour.Read(data) : null, ExtraDays = extra,
                WindKmh = weather ? WeatherCard.ReadWind(data) : null,
                WindDirection = weather ? WeatherCard.ReadWind(data, "wind_direction_10m") : null });
            item.Record("刷新成功");
        }
        catch (Exception) when (request.IsCancellationRequested) { }
        catch (Exception e)
        {
            item.Error = e is InvalidDataException ? e.Message : "更新失败，请检查网络和本地存储后重试。";
            item.Errors++;
            item.Record(item.Error);
        }
        finally
        {
            if (item.Request == request)
            {
                item.Request = null;
                item.Next = DateTimeOffset.UtcNow.AddMinutes(item.Error == null ? item.State.Interval ?? item.Info.RefreshMinutes : 10);
                if (!request.IsCancellationRequested) Changed?.Invoke();
            }
            if (item.Request == null) item.Worker = null;
        }
    }
}
