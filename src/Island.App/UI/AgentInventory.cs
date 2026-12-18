using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using Island.App.Persistence;
using Island.App.Providers;

namespace Island.App.UI;

internal sealed record AgentTool(string Id, string Name, string Directory, string PromptFile, string Command,
    string? HookFile = null, string[]? Events = null)
{
    public bool Detected => (HookFile is not null && File.Exists(Path.Combine(Directory, HookFile))) ||
        DirectoryInfoExists() || AgentInventory.FindCommand(Command) is not null || AgentInventory.DetectOtherInstallations(Id);
    private bool DirectoryInfoExists() => System.IO.Directory.Exists(Directory);
    public string PromptPath => Path.Combine(Directory, PromptFile);
}

internal static class AgentInventory
{
    private static readonly string Home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
    private static string UnderHome(string path) => Path.Combine(Home, path);
    private static string FromEnvironment(string key, string fallback) =>
        Environment.GetEnvironmentVariable(key) is { Length: > 0 } path ? path : UnderHome(fallback);

    public static readonly AgentTool[] Tools =
    [
        new("Codex", "Codex", FromEnvironment("CODEX_HOME", ".codex"), "AGENTS.md", "codex", "hooks.json",
            ["UserPromptSubmit", "Stop", "Interrupt", "PermissionRequest", "PreCompact"]),
        new("Claude", "Claude Code", FromEnvironment("CLAUDE_CONFIG_DIR", ".claude"), "CLAUDE.md", "claude", "settings.json",
            ["UserPromptSubmit", "Stop", "StopFailure", "PermissionRequest", "PreCompact", "PreToolUse"]),
        new("Qwen", "Qwen Code", UnderHome(".qwen"), "QWEN.md", "qwen", "settings.json",
            ["UserPromptSubmit", "Stop", "StopFailure", "PermissionRequest", "PreCompact", "PreToolUse"]),
        new("Gemini", "Gemini CLI", UnderHome(".gemini"), "GEMINI.md", "gemini", "settings.json",
            ["BeforeAgent", "AfterAgent"]),
        new("Windsurf", "Windsurf", UnderHome(".codeium/windsurf"), "", "windsurf", "hooks.json",
            ["pre_user_prompt", "post_cascade_response"]),
        new("Cline", "Cline", UnderHome(".cline"), "", "cline"),
        new("OpenCode", "OpenCode", Path.Combine(FromEnvironment("XDG_CONFIG_HOME", ".config"), "opencode"), "AGENTS.md", "opencode"),
        new("Copilot", "GitHub Copilot CLI", FromEnvironment("COPILOT_HOME", ".copilot"), "copilot-instructions.md", "copilot", "hooks/island.json",
            ["userPromptSubmitted", "agentStop"]),
        new("WorkBuddy", "WorkBuddy", WorkBuddySessions.Roots.FirstOrDefault(Directory.Exists) ?? UnderHome(".workbuddy"), "CODEBUDDY.md", "workbuddy"),
        new("CodeBuddy", "CodeBuddy", UnderHome(".codebuddy"), "CODEBUDDY.md", "codebuddy"),
        new("Qoder", "Qoder", UnderHome(".qoder"), "AGENTS.md", "qoder"),
        new("Cursor", "Cursor", UnderHome(".cursor"), "", "cursor", "hooks.json", ["beforeSubmitPrompt", "stop"]),
        new("Trae", "Trae", Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Trae"), "", "trae"),
        new("TraeCN", "Trae CN", UnderHome(".trae-cn"), "", "trae-cn"),
        new("DeepSeek", "DeepSeek Harness", UnderHome(".dsh"), "", "dsh"),
        new("Antigravity", "Antigravity", UnderHome(".antigravity"), "", "antigravity"),
        new("ZCode", "ZCode", UnderHome(".zcode"), "", "zcode"),
        new("Kimi", "Kimi Code", UnderHome(".kimi-code"), "", "kimi"),
        new("MiMo", "MiMo Code", UnderHome(".mimo"), "", "mimo"),
        new("Grok", "Grok CLI", UnderHome(".grok"), "", "grok"),
        new("Droid", "Droid", UnderHome(".factory"), "", "droid", "settings.json", ["UserPromptSubmit", "Stop"]),
        new("Pi", "pi", UnderHome(".pi/agent"), "", "pi")
    ];

    internal static bool DetectOtherInstallations(string id)
    {
        var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        return id switch
        {
            "WorkBuddy" => WorkBuddySessions.Detected || WorkBuddySessions.ProcessNames.Any(LocalAiDiscovery.IsRunning),
            "Codex" => LocalAiDiscovery.IsRunning("Codex") || LocalAiDiscovery.FindCodex() is not null,
            "Claude" => LocalAiDiscovery.IsRunning("Claude"),
            "OpenCode" => Directory.Exists(Path.Combine(FromEnvironment("XDG_DATA_HOME", ".local/share"), "opencode"))
                || LocalAiDiscovery.IsRunning("OpenCode"),
            "Qoder" => Directory.Exists(Path.Combine(appData, "Qoder")) || Directory.Exists(Path.Combine(appData, "QoderCN"))
                || LocalAiDiscovery.IsRunning("Qoder") || LocalAiDiscovery.IsRunning("QoderCN"),
            "CodeBuddy" => Directory.Exists(Path.Combine(appData, "CodeBuddy"))
                || LocalAiDiscovery.IsRunning("CodeBuddy") || LocalAiDiscovery.IsRunning("CodeBuddyCN"),
            "Trae" => Directory.Exists(UnderHome(".trae")) || LocalAiDiscovery.IsRunning("Trae"),
            "TraeCN" => Directory.Exists(Path.Combine(appData, "Trae CN")) || LocalAiDiscovery.IsRunning("Trae CN"),
            "Windsurf" => LocalAiDiscovery.IsRunning("Windsurf") || Directory.Exists(Path.Combine(appData, "Windsurf")),
            "Cline" => Directory.Exists(Path.Combine(appData, "Code/User/globalStorage/saoudrizwan.claude-dev")),
            "Cursor" => LocalAiDiscovery.IsRunning("Cursor"),
            _ => false
        };
    }

    public static string? FindCommand(string name)
    {
        foreach (var directory in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            foreach (var suffix in new[] { ".exe", ".cmd", ".bat" })
            {
                var candidate = Path.Combine(directory.Trim('"'), name + suffix);
                if (File.Exists(candidate)) return candidate;
            }
        }
        return null;
    }

    public static readonly (string Name, string Directory, string Command, string Executable)[] Editors =
    [
        ("VS Code", UnderHome(".vscode/extensions"), "code", "Microsoft VS Code/Code.exe"),
        ("VS Code Insiders", UnderHome(".vscode-insiders/extensions"), "code-insiders", "Microsoft VS Code Insiders/Code - Insiders.exe"),
        ("Cursor", UnderHome(".cursor/extensions"), "cursor", "Cursor/Cursor.exe"),
        ("Windsurf", UnderHome(".windsurf/extensions"), "windsurf", "Windsurf/Windsurf.exe"),
        ("Trae", UnderHome(".trae/extensions"), "trae", "Trae/Trae.exe"),
        ("Trae CN", UnderHome(".trae-cn/extensions"), "trae-cn", "Trae CN/Trae CN.exe")
    ];

    public static string? FindEditorIcon(string command, string executable)
    {
        var path = FindCommand(command);
        if (path is not null && Path.GetExtension(path).Equals(".exe", StringComparison.OrdinalIgnoreCase)) return path;
        string[] roots = [Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs"),
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles)];
        return roots.Select(root => Path.Combine(root, executable)).FirstOrDefault(File.Exists);
    }

    public static Dictionary<string, string> ReadExtensionIcons(string directory)
    {
        var icons = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        string[] folders;
        try { folders = Directory.GetDirectories(directory); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return icons; }
        foreach (var folder in folders.OrderBy(Directory.GetLastWriteTimeUtc))
        {
            try
            {
                var manifest = Path.Combine(folder, "package.json");
                if (!File.Exists(manifest)) continue;
                var package = JsonNode.Parse(File.ReadAllText(manifest)) as JsonObject;
                if (package?["icon"] is not JsonValue value || !value.TryGetValue<string>(out var icon)) continue;
                var path = Path.GetFullPath(Path.Combine(folder, icon));
                if (!path.StartsWith(Path.GetFullPath(folder) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) ||
                    !File.Exists(path)) continue;
                if (package["publisher"]?.ToString() is { } publisher && package["name"]?.ToString() is { } name)
                    icons[publisher + "." + name] = path;
                icons[Path.GetFileName(folder)] = path;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException or ArgumentException) { }
        }
        return icons;
    }

    public static string[] ReadExtensions(string directory)
    {
        try
        {
            if (!Directory.Exists(directory)) return [];
            var index = Path.Combine(directory, "extensions.json");
            if (File.Exists(index) && JsonNode.Parse(File.ReadAllText(index)) is JsonArray entries)
                return entries.OfType<JsonObject>().Select(entry => (string?)entry["identifier"]?["id"])
                    .OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(x => x).ToArray();
            return Directory.EnumerateDirectories(directory).Where(path => File.Exists(Path.Combine(path, "package.json")))
                .Select(Path.GetFileName).OfType<string>().OrderBy(x => x).ToArray();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException)
        { return []; }
    }

    private const string Start = "<!-- Windows Island reply status -->";
    private const string End = "<!-- /Windows Island reply status -->";
    public const string Prompt = "在可见回复的最后一行添加一个状态标记：↩ 表示需要用户回复，… 表示等待已启动的后台任务，✓ 表示本轮已完成。";
    private static readonly string Block = "\n\n" + Start + "\n" + Prompt + "\n" + End + "\n";
    public static string PromptPreview => Block.Trim('\n');

    public static bool PromptInstalled(string path)
    {
        try { return File.Exists(path) && File.ReadAllText(path).Contains(Block, StringComparison.Ordinal); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; }
    }

    public static void SetPrompt(string path, bool enabled)
    {
        bool exists = File.Exists(path);
        if (!exists && !enabled) return;
        var content = exists ? File.ReadAllText(path) : "";
        var updated = content.Replace(Block, "", StringComparison.Ordinal) + (enabled ? Block : "");
        if (updated != content) LocalDataStore.WriteAtomic(path, System.Text.Encoding.UTF8.GetBytes(updated));
    }
}
