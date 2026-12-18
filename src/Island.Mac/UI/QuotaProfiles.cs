using System.Text.Json;
using Avalonia.Controls;
using Island.App.Persistence;

namespace Island.Mac;

internal sealed partial class IslandWindow
{
    private sealed record QuotaProfile(Guid Id, string Name, string Service, string Path, decimal Credits = 0);
    private QuotaProfile[] _quotaProfiles = Load<QuotaProfile[]>("quota-profiles.json") ?? [];

    private void RenderQuotaProfiles()
    {
        _body.Children.Add(Text("其他额度账号", 17));
        var name = new TextBox { Watermark = "账号名称" };
        var service = new ComboBox { ItemsSource = new[] { "Codex", "Claude", "WorkBuddy" }.Concat(Brands.Value.Keys).Distinct().ToArray(), SelectedIndex = 0 };
        var value = new TextBox { Watermark = "已登录的 Codex 配置目录", MinWidth = 240 };
        service.SelectionChanged += (_, _) =>
        {
            value.Text = "";
            value.Watermark = service.SelectedIndex switch
            {
                1 => "Claude 官方状态栏 JSON 路径",
                0 => "已登录的 Codex 配置目录",
                _ => "手动录入剩余额度"
            };
        };
        var profiles = new StackPanel { Spacing = 6 };
        void Save(QuotaProfile[] entries)
        {
            LocalDataStore.WriteProtected("quota-profiles.json", entries);
            foreach(var p in entries.Where(p=>p.Service is not ("Claude" or "Codex")))RecordQuota(p.Id.ToString(),(double)p.Credits);
            _quotaProfiles = entries;
            Render();RenderQuotaOverview();
        }

        void Render()
        {
            profiles.Children.Clear();
            foreach (var profile in _quotaProfiles)
            {
                var status = Muted("");
                var box = new StackPanel { Spacing = 6, Children = { Text($"{profile.Name} · {profile.Service}"), status } };
                if (profile.Service is not ("Codex" or "Claude"))
                {
                    var credits = new NumericUpDown { Minimum = 0, Maximum = decimal.MaxValue, Value = profile.Credits };
                    status.Text = $"剩余 {profile.Credits:0.##} 积分 · 手动记录";
                    box.Children.Add(Row(credits, Flat("保存积分", () =>
                        Save(_quotaProfiles.Select(item => item.Id == profile.Id ? item with { Credits = credits.Value ?? 0 } : item).ToArray()))));
                }
                else
                {
                    box.Children.Add(ActionButton("刷新额度", async () =>
                    {
                        status.Text = "正在读取…";
                        try
                        {
                            var slots = profile.Service == "Codex"
                                ? (await MacServices.ReadCodexQuotaSnapshot(profile.Path)).Slots
                                : await ReadClaudeProfile(profile.Path);
                            ObserveAgentQuota(profile.Service,slots.Select(s=>s with{Key=profile.Name+" · "+s.Key}));
                            status.Text = slots.Length == 0 ? "未返回额度数据" : "已更新";
                            foreach (var old in box.Children.Where(child => child is Grid or ProgressBar).ToArray()) box.Children.Remove(old);
                            foreach (var old in box.Children.OfType<TextBlock>().Skip(2).ToArray()) box.Children.Remove(old);
                            foreach (var slot in slots)
                            {
                                string reset = slot.Reset is long stamp && stamp is > 0 and <= 253402300799
                                    ? $" · {DateTimeOffset.FromUnixTimeSeconds(stamp).ToLocalTime():MM-dd HH:mm} 重置" : "";
                                box.Children.Add(Text($"{slot.Key} · {(_prefs.RemainingQuota ? "剩余" : "已用")} {(_prefs.RemainingQuota ? 100 - slot.Used : slot.Used):0.#}%{reset}", 12));
                                box.Children.Add(QuotaRing(slot.Used));
                            }
                        }
                        catch { status.Text = "读取失败，可重试"; throw; }
                    }));
                }
                box.Children.Add(Flat("移除账号", () => Save(_quotaProfiles.Where(item => item.Id != profile.Id).ToArray())));
                profiles.Children.Add(Card(box, outline: true));
            }
        }

        _body.Children.Add(Row(name, service, value, ActionButton("添加账号", () =>
        {
            var accountName = name.Text?.Trim() ?? "";
            var input = value.Text?.Trim() ?? "";
            var kind = (string?)service.SelectedItem ?? "Codex";
            if (accountName.Length is 0 or > 60) throw new ArgumentException("请输入 1–60 字的账号名称。");
            decimal credits = 0;
            if (kind is not ("Codex" or "Claude"))
            {
                if (!decimal.TryParse(input, out credits) || credits < 0) throw new ArgumentException("请输入非负积分。");
            }
            else if (!Path.IsPathFullyQualified(input) || !(kind == "Codex" ? Directory.Exists(input) : File.Exists(input)))
                throw new ArgumentException("请输入存在的绝对路径。");
            Save([.. _quotaProfiles, new(Guid.NewGuid(), accountName, kind, kind is "Codex" or "Claude" ? input : "", credits)]);
            name.Text = value.Text = "";
            return Task.CompletedTask;
        })));
        _body.Children.Add(profiles);
        Render();
        RenderDeepSeekBalance();
    }

    private static readonly HttpClient DeepSeekHttp = new(new HttpClientHandler { AllowAutoRedirect = false })
    {
        Timeout = TimeSpan.FromSeconds(12),
        MaxResponseContentBufferSize = 64 * 1024
    };

    private void RenderDeepSeekBalance()
    {
        var vault=new KeychainValue("com.myjianglai.island.quota","DeepSeek");
        bool saved=Load<bool>("deepseek-key-saved.json");
        var remember=new CheckBox{Content="验证后存入钥匙串",IsChecked=saved};
        var apiKey = new TextBox { Watermark = saved?"已保存 · 留空使用原密钥":"DeepSeek API Key", PasswordChar = '●', MinWidth = 240 };
        var status = Muted("");
        var query = ActionButton("查询余额", async () =>
        {
            var key = apiKey.Text?.Trim();
            if(saved&&string.IsNullOrEmpty(key)&&!_previewMode)key=vault.Read<string>();
            if (string.IsNullOrEmpty(key) || key.Any(char.IsWhiteSpace))
                throw new ArgumentException("请输入有效的 DeepSeek API Key。");
            apiKey.Text = "";
            status.Text = "正在查询…";
            try
            {
                using var request = new HttpRequestMessage(HttpMethod.Get, "https://api.deepseek.com/user/balance");
                request.Headers.Authorization = new("Bearer", key);
                using var response = await DeepSeekHttp.SendAsync(request, _lifetime.Token);
                if (!response.IsSuccessStatusCode)
                {
                    status.Text = $"查询失败（HTTP {(int)response.StatusCode}）";
                    return;
                }
                using var json = JsonDocument.Parse(await response.Content.ReadAsByteArrayAsync(_lifetime.Token));
                if(remember.IsChecked==true&&!_previewMode)
                {
                    vault.Save(key);saved=true;LocalDataStore.WriteProtected("deepseek-key-saved.json",true);
                    apiKey.Watermark="已保存 · 留空使用原密钥";
                }
                foreach(var info in json.RootElement.GetProperty("balance_infos").EnumerateArray())
                    if(decimal.TryParse(info.GetProperty("total_balance").ToString(),System.Globalization.NumberStyles.Float,System.Globalization.CultureInfo.InvariantCulture,out var balance))
                        RecordQuota("DeepSeek/"+info.GetProperty("currency").ToString(),(double)balance);
                RenderQuotaOverview();
                var rows = json.RootElement.GetProperty("balance_infos").EnumerateArray()
                    .Select(row => $"{row.GetProperty("currency")} · 总余额 {row.GetProperty("total_balance")} · 充值 {row.GetProperty("topped_up_balance")} · 赠金 {row.GetProperty("granted_balance")}")
                    .ToArray();
                status.Text = rows.Length == 0 ? "未返回余额" : string.Join(Environment.NewLine, rows);
            }
            catch
            {
                status.Text = "无法读取余额，请稍后重试";
            }
        });
        _body.Children.Add(Card(new StackPanel { Spacing = 6, Children = { Text("DeepSeek"), Row(apiKey, remember, query, ActionButton("移除密钥",()=>{
            if(!_previewMode)vault.Delete();saved=false;remember.IsChecked=false;
            LocalDataStore.WriteProtected("deepseek-key-saved.json",false);apiKey.Watermark="DeepSeek API Key";return Task.CompletedTask;
        })), status } }));
    }

    private static async Task<MacQuotaSlot[]> ReadClaudeProfile(string path)
    {
        using var file = File.OpenRead(path);
        if (file.Length > 1024 * 1024) throw new IOException("状态文件过大。");
        using var document = await JsonDocument.ParseAsync(file);
        if (!document.RootElement.TryGetProperty("rate_limits", out var limits) || limits.ValueKind != JsonValueKind.Object)
            return [];
        var slots = new List<MacQuotaSlot>();
        foreach (var (key, label) in new[] { ("five_hour", "5 小时"), ("seven_day", "7 天") })
        {
            if (!limits.TryGetProperty(key, out var slot) || slot.ValueKind != JsonValueKind.Object ||
                !slot.TryGetProperty("used_percentage", out var usage) || usage.ValueKind != JsonValueKind.Number ||
                !usage.TryGetDouble(out var used) || !double.IsFinite(used) || used is < 0 or > 100) continue;
            long? reset = slot.TryGetProperty("resets_at", out var stamp) && DateTimeOffset.TryParse(stamp.ToString(), out var time)
                ? time.ToUnixTimeSeconds() : null;
            slots.Add(new(label, used, reset));
        }
        return slots.ToArray();
    }
}
