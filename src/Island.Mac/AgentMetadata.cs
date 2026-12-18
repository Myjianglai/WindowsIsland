using System.Text.Json;
using System.Text.Json.Nodes;
using Island.App.Persistence;

namespace Island.Mac;

internal static partial class AgentHooks
{
    private static DateTimeOffset _lastModelRefresh;
    private static bool RefreshModels(Dictionary<(string, string), AgentSession> sessions)
    {
        if (DateTimeOffset.UtcNow - _lastModelRefresh < TimeSpan.FromSeconds(3)) return false;
        _lastModelRefresh = DateTimeOffset.UtcNow;
        bool changed = false;
        foreach (var (key, session) in sessions.ToArray())
        {
            if (!string.IsNullOrWhiteSpace(session.Model) || session.Time < DateTimeOffset.UtcNow.AddHours(-24)) continue;
            var transcript = session.TranscriptPath;
            if (transcript is null && (session.Source is "Claude" or "Qwen") && Guid.TryParse(session.Id, out _) && session.Workspace is { } workspace)
                transcript = Path.Combine(session.Source=="Qwen"?QwenHome:ClaudeHome, "projects", workspace.Replace('/', '-'), session.Id + ".jsonl");
            var model = ReadSessionModel(transcript, session.Source);
            if (model is null || model == session.Model) continue;
            sessions[key] = session with { Model = model, TranscriptPath = transcript };
            changed = true;
        }
        return changed;
    }

    internal static string? ReadSessionModel(string? path, string source)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(path) || !Path.IsPathFullyQualified(path) || Path.GetExtension(path) != ".jsonl") return null;
            var allowed = Path.GetFullPath(Path.Combine(source == "Qwen" ? QwenHome : source == "Claude" ? ClaudeHome : CodexHome, source is "Claude" or "Qwen" ? "projects" : "sessions")) + Path.DirectorySeparatorChar;
            if (!Path.GetFullPath(path).StartsWith(allowed, StringComparison.Ordinal)) return null;
            var info = new FileInfo(path);
            if (info.LinkTarget is not null) return null;
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            stream.Position = Math.Max(0, stream.Length - 256 * 1024);
            using var reader = new StreamReader(stream);
            var lines = reader.ReadToEnd().Split('\n');
            for (int i = lines.Length - 1; i >= 0; i--)
            {
                try
                {
                    using var json = JsonDocument.Parse(lines[i]);
                    var root = json.RootElement;
                    var type = Read(root, "type");
                    string? model = null;
                    if (source is "Claude" or "Qwen" && type == "assistant" && root.TryGetProperty("message", out var message)) model = Read(message, "model");
                    if (source == "Codex" && type == "turn_context" && root.TryGetProperty("payload", out var payload)) model = Read(payload, "model");
                    if (!string.IsNullOrWhiteSpace(model) && model.Length <= 160 && !model.StartsWith('<')) return model;
                }
                catch (JsonException) { }
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException) { }
        return null;
    }

    internal static (bool Installed, bool ExecutableExists) HookStatus(string source)
    {
        try
        {
            var path = ConfigPath(source);
            using var json = JsonDocument.Parse(File.ReadAllText(path));
            if(json.RootElement.TryGetProperty("disableAllHooks",out var disabled)&&disabled.ValueKind==JsonValueKind.True)return (false,false);
            bool installed = false, executableExists = true;var found=new HashSet<string>();
            if (!json.RootElement.TryGetProperty("hooks", out var hooks)) return (false, false);
            foreach (var group in hooks.EnumerateObject())
                foreach (var matcher in group.Value.ValueKind==JsonValueKind.Array ? group.Value.EnumerateArray().ToArray() : [])
                    foreach(var entry in matcher.TryGetProperty("hooks",out var entries)?entries.EnumerateArray().ToArray():new[]{matcher})
                    {
                        var command = Read(entry, source=="Copilot"?"bash":"command");
                        if (command is null || !command.Contains("--agent-hook " + source, StringComparison.Ordinal)) continue;
                        installed = true;found.Add(group.Name);
                        // Installer quotes the executable. This check is informational; never execute a config command.
                        var marker = command.LastIndexOf(" --agent-hook", StringComparison.Ordinal);
                        var executable = command[..marker].Trim().Trim('\'', '"');
                        executableExists &= File.Exists(executable);
                    }
            return (installed && LifecycleEvents(source).All(found.Contains), installed && executableExists);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException) { return (false, false); }
    }
}
