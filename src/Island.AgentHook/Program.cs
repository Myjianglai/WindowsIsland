using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Island.AgentHook;

internal static class Program
{
    private static readonly string Folder = AppContext.BaseDirectory;

    static int Main(string[] args)
    {
        if (args.Length is < 1 or > 2 || args[0] is not ("Claude" or "Codex" or "Qwen" or "Gemini" or "Cursor" or "Windsurf" or "Droid" or "Copilot")) return 0;
        bool probe = args.Length == 2 && args[1] == "--probe";
        string? copilotEvent = args is ["Copilot", "userPromptSubmitted" or "agentStop"] ? args[1] : null;
        string? pending = null, reply = null;
        try
        {
            if (!Console.IsInputRedirected || (args.Length == 2 && !probe && copilotEvent == null)) return 1;
            using var input = Console.OpenStandardInput();
            using var bytes = new MemoryStream();
            var chunk = new byte[16384];
            int read;
            while ((read = input.Read(chunk)) > 0)
            {
                if (bytes.Length + read > 8 * 1024 * 1024) return probe ? 1 : 0;
                bytes.Write(chunk, 0, read);
            }
            bytes.Position = 0;
            using var doc = JsonDocument.Parse(bytes, new JsonDocumentOptions { MaxDepth = 128 });
            var data = Parse(args[0], doc.RootElement, !probe, copilotEvent);
            if (data is null) return probe ? 1 : 0;
            if (!probe && args[0] is "Gemini" or "Cursor") Console.WriteLine("{}");
            var request = data["Request"]!.ToString();
            if (request.Length > 0)
            {
                if (!Alive(args[0])) return 0;
                pending = Path.Combine(Folder, request + ".pending");
                reply = Path.Combine(Folder, request + ".reply");
                File.WriteAllBytes(pending, []);
            }
            string temp = Path.Combine(Folder, Guid.NewGuid().ToString("N") + ".tmp");
            string path = Path.ChangeExtension(temp, probe ? ".probe" : ".event");
            try
            {
                File.WriteAllText(temp, data.ToJsonString());
                File.Move(temp, path);
                if (probe) Console.Write(File.ReadAllText(path));
            }
            finally { File.Delete(temp); if (probe) File.Delete(path); }

            if (reply is not null)
            {
                var timer = Stopwatch.StartNew();
                while (timer.Elapsed < TimeSpan.FromSeconds(60) && Alive(args[0]))
                {
                    if (!File.Exists(reply)) { Thread.Sleep(200); continue; }
                    var decision = File.ReadAllText(reply);
                    if (decision == "deny" || (decision == "allow" && !data["ApprovalDetailOmitted"]!.GetValue<bool>()))
                    {
                        var result = new JsonObject { ["behavior"] = decision };
                        if (decision == "deny") result["message"] = "User denied the command in Windows Island.";
                        Console.WriteLine(new JsonObject { ["hookSpecificOutput"] = new JsonObject
                            { ["hookEventName"] = "PermissionRequest", ["decision"] = result } }.ToJsonString());
                    }
                    break;
                }
            }
        }
        catch (Exception) { return probe ? 1 : 0; } // Leave decisions to the original client on any failure.
        finally
        {
            try { if (pending != null) File.Delete(pending); if (reply != null) File.Delete(reply); }
            catch (Exception) { }
        }
        return 0;
    }

    private static bool Alive(string source)
    {
        var age = DateTime.UtcNow - File.GetLastWriteTimeUtc(Path.Combine(Folder, "heartbeat"));
        string file = Path.Combine(Folder, "approval");
        return age.TotalSeconds is >= 0 and < 5 && File.Exists(file) &&
            File.ReadAllText(file).Split(',').Contains(source);
    }

    private static string Text(JsonElement obj, string key) =>
        obj.ValueKind == JsonValueKind.Object && obj.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.String
            ? v.GetString() ?? "" : "";

    private static string Limit(string text, int n) => text.Length <= n ? text :
        text[..(char.IsHighSurrogate(text[n-1]) ? n-1 : n)];

    internal static JsonObject? Parse(string source, JsonElement input, bool allowApproval, string? copilotEvent = null)
    {
        string id = Text(input,"session_id"), kind = Text(input,"hook_event_name"), tool = Text(input,"tool_name");
        var payload = input;
        if (source == "Cursor") id = Text(input, "conversation_id");
        if (source == "Copilot")
        {
            id = Text(input, "sessionId");
            kind = copilotEvent ?? Text(input, "hookEventName");
        }
        if (source == "Windsurf")
        {
            id = Text(input, "trajectory_id");
            kind = Text(input, "agent_action_name");
            input.TryGetProperty("tool_info", out payload);
        }
        kind = (source, kind) switch
        {
            ("Gemini", "BeforeAgent") or ("Cursor", "beforeSubmitPrompt") or ("Windsurf", "pre_user_prompt")
                or ("Copilot", "userPromptSubmitted") => "UserPromptSubmit",
            ("Cursor", "stop") => Text(input, "status") switch { "error" => "StopFailure", "aborted" => "Interrupt", _ => "Stop" },
            ("Gemini", "AfterAgent") or ("Windsurf", "post_cascade_response") or ("Copilot", "agentStop") => "Stop",
            _ => kind
        };
        if (id.Length == 0) return null;
        bool question = tool is "AskUserQuestion" or "request_user_input" or "ask_user_question";
        var state = kind switch
        {
            "UserPromptSubmit" => "运行中", "Stop" => "已完成", "StopFailure" => "出错",
            "Interrupt" => "已中断", "PreCompact" => "压缩上下文",
            "PreToolUse" or "PermissionRequest" when question => "等待回答",
            "PermissionRequest" => "待确认", _ => null
        };
        if (state == null) return null;
        string cwd = Text(input,"cwd"), transcript = Text(input,"transcript_path");
        string name = Path.GetFileNameWithoutExtension(transcript);
        int split = name.LastIndexOf('_');
        if (source == "Codex" && split >= 36 && Guid.TryParseExact(name.AsSpan(split - 36,36),"D",out var thread))
            id = thread.ToString();
        else if (name.Length >= 36 && Guid.TryParseExact(name[^36..],"D",out _)) id = name[^36..];
        string title = "", prompt = "", detail = "", request = "";
        bool omitted = false;
        if (kind == "UserPromptSubmit")
        {
            prompt = Text(payload, source == "Windsurf" ? "user_prompt" : "prompt").Trim();
            const string markerText = "## My request:";
            int start = prompt.IndexOf(markerText,StringComparison.Ordinal);
            if (start >= 0 && prompt.StartsWith("# Files mentioned by the user:",StringComparison.Ordinal))
                prompt = prompt[(start + markerText.Length)..];
            prompt = Limit(Regex.Replace(prompt, @"\s+", " ").Trim(),240);
            title = (cwd == "" ? source : Path.GetFileName(Path.TrimEndingDirectorySeparator(cwd))) + " · " + Limit(prompt,32);
        }
        bool hasArgs = input.TryGetProperty("tool_input",out var args);
        if (state == "等待回答")
        {
            detail = "请在原会话查看并回答 Agent 的问题。";
            if (args.ValueKind == JsonValueKind.Object && args.TryGetProperty("questions",out var q) && q.ValueKind == JsonValueKind.Array)
            {
                var lines = string.Join("\n",q.EnumerateArray().Select(x => Text(x,"question")).Where(x=>x.Length>0).Take(8));
                if (lines.Length > 0) detail = Limit(lines,4096) + (lines.Length > 4096 ? "…" : "");
            }
        }
        else if (allowApproval && kind == "PermissionRequest" && hasArgs && tool.Length > 0 && Alive(source))
        {
            request = Guid.NewGuid().ToString("N");
            detail = $"{tool} · {cwd}\n{args.GetRawText()}";
            omitted = detail.Length > 32768;
            if (omitted) detail = $"{tool} · {cwd}\n参数过长。请在原应用查看完整请求。";
        }
        var answer = Text(payload, source switch { "Gemini" => "prompt_response", "Windsurf" => "response", _ => "last_assistant_message" }).Trim();
        string marker = answer[(answer.LastIndexOf('\n')+1)..].Trim();
        string model = Text(input,"model"), effort = Text(input,"effort"), permission = Text(input,"permission_mode");
        if (input.TryGetProperty("model",out var m) && m.ValueKind == JsonValueKind.Object)
            model = Text(m,"id") is {Length:>0} key ? key : Text(m,"display_name");
        if (source == "Codex") ReadContext(transcript,ref model,ref effort,ref permission);
        var host = Host.Find(source);
        return new JsonObject
        {
            ["Id"]=id, ["Source"]=source, ["Title"]=title, ["State"]=state, ["Time"]=DateTimeOffset.UtcNow.ToString("O"),
            ["Detail"]=detail, ["Request"]=request, ["ApprovalVersion"]=1, ["ApprovalDetailOmitted"]=omitted,
            ["HookEvent"]=kind, ["Model"]=model, ["Effort"]=effort, ["Permission"]=permission, ["TranscriptPath"]=transcript,
            ["Tool"]=tool, ["Prompt"]=prompt, ["Workspace"]=cwd, ["WindowKey"]=host.Key, ["HostPath"]=host.Path,
            ["HostPid"]=host.Pid, ["Answer"]=Limit(answer,16384)+(answer.Length>16384 ? "\n…" : ""),
            ["ReplyMarker"]=marker is "↩" or "…" or "✓" ? marker : ""
        };
    }

    private static void ReadContext(string path, ref string model, ref string effort, ref string permission)
    {
        if (!path.EndsWith(".jsonl",StringComparison.OrdinalIgnoreCase) || !Path.IsPathFullyQualified(path)) return;
        try
        {
            var home = Environment.GetEnvironmentVariable("CODEX_HOME") ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),".codex");
            if (!Path.GetFullPath(path).StartsWith(Path.GetFullPath(home) + Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase)) return;
            using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            file.Position = Math.Max(0,file.Length - 1024*1024);
            using var reader = new StreamReader(file,Encoding.UTF8);
            foreach (var line in reader.ReadToEnd().Split('\n').TakeLast(200).Reverse())
            {
                if (!line.Contains("turn_context")) continue;
                using var doc = JsonDocument.Parse(line);
                if (Text(doc.RootElement,"type") != "turn_context" || !doc.RootElement.TryGetProperty("payload",out var obj)) continue;
                if (model == "") model = Text(obj,"model");
                if (effort == "") effort = Text(obj,"effort");
                if (Text(obj,"approval_policy") is {Length:>0} policy) permission = policy;
                break;
            }
        }
        catch (Exception) { } // Optional metadata must not suppress the event.
    }
}
