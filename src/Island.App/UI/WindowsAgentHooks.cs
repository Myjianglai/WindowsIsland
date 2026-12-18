using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using Island.App.Persistence;

namespace Island.App.UI;

internal sealed class WindowsAgentHooks(string folder)
{
    internal const string Installed = "已安装钩子";
    internal const string Legacy = "旧版 PowerShell 钩子 · 需要迁移";
    private const string Missing = "钩子程序缺失 · 请修复";
    private const string Partial = "钩子配置不完整 · 请修复";
    private const string QuestionTools = "AskUserQuestion|request_user_input|ask_user_question";
    private string Executable => Path.Combine(folder, "Island.AgentHook.exe");
    private string Command(string source) => $"\"{Executable}\" {source}";
    private string OldCommand(string source) => $"powershell.exe -NoProfile -File \"{Path.Combine(folder,"agent-hook.ps1")}\" {source}";
    private static Stream Resource() => typeof(WindowsAgentHooks).Assembly.GetManifestResourceStream("Island.AgentHook")
        ?? throw new IOException("安装包缺少钩子程序。");
    private static readonly Lazy<byte[]> Digest = new(() => { using var stream = Resource(); return SHA256.HashData(stream); });

    private bool Current()
    {
        if (!File.Exists(Executable)) return false;
        using var file = File.OpenRead(Executable);
        return SHA256.HashData(file).AsSpan().SequenceEqual(Digest.Value);
    }

    internal void Deploy()
    {
        if (Current()) return;
        using var stream = Resource();
        using var bytes = new MemoryStream();
        stream.CopyTo(bytes);
        LocalDataStore.WriteAtomic(Executable, bytes.ToArray());
        if (!Current()) throw new IOException("钩子程序校验失败。");
    }

    private static JsonObject Parse(string contents) =>
        JsonNode.Parse(contents, documentOptions: new JsonDocumentOptions
        { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip }) as JsonObject
        ?? throw new JsonException("钩子配置根节点必须是对象。");

    private bool Owned(JsonObject entry, string source)
    {
        string? cmd = entry["command"]?.ToString();
        return cmd == Command(source) || cmd == OldCommand(source);
    }

    private static bool Flat(AgentTool tool) => tool.Id is "Cursor" or "Windsurf" or "Copilot";

    private JsonObject FlatEntry(AgentTool tool, string name) => tool.Id == "Copilot"
        ? new JsonObject { ["type"] = "command", ["exec"] = Executable, ["args"] = new JsonArray(tool.Id, name) }
        : new JsonObject { ["command"] = Command(tool.Id) };

    private bool FlatOwned(JsonObject item, AgentTool tool, string name) => tool.Id == "Copilot"
        ? item["exec"]?.ToString() == Executable && item["args"] is JsonArray { Count: 2 } args &&
            args[0]?.ToString() == tool.Id && args[1]?.ToString() == name
        : Owned(item, tool.Id);

    private static string? Blocked(AgentTool tool, JsonObject root)
    {
        if (root["disableAllHooks"]?.ToString() == "true" || root["hooks"]?["hooksDisabled"]?.ToString() == "true"
            || (tool.Id == "Gemini" && root["tools"]?["enableHooks"]?.ToString() == "false"))
            return "钩子已被禁用";
        if (tool.Id is "Cursor" or "Copilot" && root["version"] is { } version && version.ToString() != "1")
            return "钩子配置版本不兼容";
        if (tool.Id == "Droid")
        {
            var path = Path.Combine(tool.Directory, "hooks.json");
            if (!File.Exists(path)) path = Path.Combine(tool.Directory, "hooks", "hooks.json");
            if (File.Exists(path))
            {
                var overrides = Parse(File.ReadAllText(path));
                if (overrides["hooksDisabled"]?.ToString() == "true" || tool.Events!.Any(overrides.ContainsKey))
                    return "请先检查 Droid hooks.json 中的同名事件或禁用设置";
            }
        }
        return null;
    }

    internal bool HasInstallation(AgentTool tool) =>
        tool.HookFile is not null && Status(tool) is Legacy or Installed or Partial or Missing;

    internal string Status(AgentTool tool)
    {
        try
        {
            var path = Path.Combine(tool.Directory, tool.HookFile!);
            if (!File.Exists(path)) return "未安装钩子";
            var root = Parse(File.ReadAllText(path));
            if (Blocked(tool, root) is { } reason) return reason;
            var hooks = root["hooks"]?.AsObject();
            if (hooks is null) return "未安装钩子";
            int complete = 0;
            foreach (string name in tool.Events!)
            {
                if (hooks[name] is not JsonArray groups) continue;
                if (Flat(tool))
                {
                    var mine = groups.OfType<JsonObject>().Where(e => FlatOwned(e, tool, name)).ToArray();
                    if (mine.Length == 0) continue;
                    if (mine.Length != 1 || (tool.Id == "Copilot" && mine[0]["type"]?.ToString() != "command")
                        || (tool.Id is "Copilot" or "Cursor" && root["version"] is null)) return Partial;
                    complete++;
                    continue;
                }
                var entries = groups.OfType<JsonObject>().SelectMany(g => g["hooks"] is JsonArray a
                    ? a.OfType<JsonObject>() : Enumerable.Empty<JsonObject>()).Where(e => Owned(e,tool.Id)).ToArray();
                if (entries.Any(e => e["command"]?.ToString() == OldCommand(tool.Id))) return Legacy;
                if (entries.Length > 0 && (entries.Length != 1 || entries[0]["type"]?.ToString() != "command")) return Partial;
                if (entries.Length == 1) complete++;
            }
            if (complete == 0) return "未安装钩子";
            if (!File.Exists(Executable)) return Missing;
            return complete == tool.Events.Length ? Installed : Partial;
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or ArgumentException)
        { return "配置格式异常 · 请检查 " + tool.HookFile; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        { return "配置文件不可读 · 请检查权限"; }
    }

    // Automatic upgrades only replace exact Island commands. Never opt in missing events.
    internal void Configure(AgentTool tool, bool repair)
    {
        var path = Path.Combine(tool.Directory, tool.HookFile!);
        if (!repair && !File.Exists(path)) return;
        var original = File.Exists(path) ? File.ReadAllText(path) : null;
        var root = original is null ? new JsonObject() : Parse(original);
        if (Blocked(tool, root) is { } reason) throw new InvalidOperationException(reason);
        var hooks = (root["hooks"] ??= new JsonObject()).AsObject();
        bool changed = false;
        foreach (var name in tool.Events!)
        {
            if (hooks[name] is null && !repair) continue;
            var groups = (hooks[name] ??= new JsonArray()).AsArray();
            if (Flat(tool))
            {
                var mine = groups.OfType<JsonObject>().Where(e => FlatOwned(e, tool, name)).ToArray();
                if (!repair) continue;
                if (tool.Id is "Cursor" or "Copilot" && root["version"] is null)
                {
                    root["version"] = 1;
                    changed = true;
                }
                if (mine.Length == 0) { groups.Add(FlatEntry(tool, name)); changed = true; }
                foreach (var duplicate in mine.Skip(1)) { groups.Remove(duplicate); changed = true; }
                if (tool.Id == "Copilot" && mine.Length > 0 && mine[0]["type"]?.ToString() != "command")
                {
                    mine[0]["type"] = "command";
                    changed = true;
                }
                continue;
            }
            bool found = false;
            foreach (var group in groups.OfType<JsonObject>().ToArray())
            {
                if (group["hooks"] is not JsonArray entries) continue;
                bool removed = false;
                foreach (var entry in entries.OfType<JsonObject>().Where(e => Owned(e, tool.Id)).ToArray())
                {
                    if (found) { entries.Remove(entry); removed = changed = true; continue; }
                    found = true;
                    if (entry["command"]?.ToString() != Command(tool.Id) || (repair && entry["type"]?.ToString() != "command"))
                    {
                        entry["command"] = Command(tool.Id);
                        entry["type"] = "command";
                        changed = true;
                    }
                }
                if (removed && entries.Count == 0) groups.Remove(group);
            }
            if (found || !repair) continue;
            var added = new JsonObject { ["hooks"] = new JsonArray(new JsonObject
                { ["type"]="command", ["command"]=Command(tool.Id), ["timeout"]=tool.Id == "Gemini" ? 10000 : 70 }) };
            if (name == "PreToolUse") added["matcher"] = QuestionTools;
            groups.Add(added);
            changed = true;
        }
        if (!changed) return;
        if ((File.Exists(path) ? File.ReadAllText(path) : null) != original)
            throw new IOException("配置正在被其他程序修改，请稍后重试。");
        if (original is not null) File.Copy(path,path+".island-"+Guid.NewGuid().ToString("N")+".bak");
        LocalDataStore.WriteAtomic(path, JsonSerializer.SerializeToUtf8Bytes(root,new JsonSerializerOptions { WriteIndented = true }));
    }

    internal async Task<string?> ProbeAsync()
    {
        try
        {
            if (!await Task.Run(Current)) return "钩子程序缺失或版本不匹配，请安装 / 修复。";
            using var process = Process.Start(new ProcessStartInfo(Executable, "Claude --probe")
            {
                UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = folder,
                RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true
            }) ?? throw new IOException();
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            try
            {
                var output = process.StandardOutput.ReadToEndAsync(timeout.Token);
                var errors = process.StandardError.ReadToEndAsync(timeout.Token);
                var id = Guid.NewGuid().ToString("N");
                await process.StandardInput.WriteLineAsync($"{{\"session_id\":\"{id}\",\"hook_event_name\":\"UserPromptSubmit\"}}");
                process.StandardInput.Close();
                await process.WaitForExitAsync(timeout.Token);
                await errors;
                var item = process.ExitCode == 0 ? JsonSerializer.Deserialize<AgentActivity>(await output) : null;
                return item?.Id == id && item.State == "运行中" ? null : "事件读写失败，请检查钩子目录权限。";
            }
            catch (OperationCanceledException)
            {
                if (!process.HasExited) process.Kill();
                return "钩子启动超时，请检查应用管控或重试。";
            }
        }
        catch (System.ComponentModel.Win32Exception ex)
        { return $"无法启动钩子（{ex.NativeErrorCode}）· {ex.Message}"; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or JsonException)
        { return "钩子诊断失败 · " + ex.Message; }
    }
}
