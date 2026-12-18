using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Island.App.Persistence;

namespace Island.Mac;

internal sealed record AgentSession(string Id, string Source, string Title, string State,
    DateTimeOffset Time, string? Model, string? Workspace, bool Orca,
    string? TranscriptPath = null, string? LastEvent = null, string? Permission = null,
    string? Request = null,string? Detail = null,bool DetailOmitted=false,string? Tool=null,
    string? Answer=null,string? ReplyMarker=null,int HostPid=0,string? HostApp=null,
    string? Effort=null,bool WorkBuddyGlobal=false,string? Prompt=null);

internal static partial class AgentHooks
{
    private static readonly string Home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
    private static readonly string Events = Path.Combine(LocalDataStore.DirectoryPath, "AgentEvents");
    internal static string CodexHome => Environment.GetEnvironmentVariable("CODEX_HOME") ?? Path.Combine(Home, ".codex");
    internal static string ClaudeHome => Environment.GetEnvironmentVariable("CLAUDE_CONFIG_DIR") ?? Path.Combine(Home, ".claude");

    public static void Receive(string source)
    {
        if(source is not ("Codex" or "Claude" or "Qwen" or "Gemini" or "Cursor" or "Windsurf" or "Droid" or "CopilotStart" or "CopilotStop"))return;
        if(source is "Gemini" or "Cursor")Console.WriteLine("{}");
        try
        {
            // Bound input to keep malformed hooks from exhausting the helper process.
            var buffer=new char[1024*1024+1];int count=0;
            while(count<buffer.Length){int read=Console.In.Read(buffer,count,buffer.Length-count);if(read==0)break;count+=read;}
            if(count>1024*1024)return;
            using var doc=JsonDocument.Parse(new string(buffer,0,count));
            var item=FromPayload(source,doc.RootElement);
            if(item is null)return;
            if(item.Request is not null)LocalDataStore.WriteAtomic(Path.Combine(AgentApprovals.Folder,item.Request+".pending"),[]);
            LocalDataStore.WriteAtomic(Path.Combine(Events,Guid.NewGuid().ToString("N")+".json"),JsonSerializer.SerializeToUtf8Bytes(item));
            AgentApprovals.Wait(item,Console.Out);
        }
        catch(Exception error)when(error is IOException or JsonException or UnauthorizedAccessException or InvalidOperationException){}
    }

    internal static AgentSession? FromPayload(string source,JsonElement input)
    {
        var id=Read(input,"session_id");var kind=Read(input,"hook_event_name");
        if(source=="Cursor")id=Read(input,"conversation_id");
        if(source=="Windsurf"){id=Read(input,"trajectory_id");kind=Read(input,"agent_action_name");}
        if(source is "CopilotStart" or "CopilotStop")
        {
            id=Read(input,"sessionId");kind=source=="CopilotStart"?"UserPromptSubmit":"Stop";source="Copilot";
        }
        kind=kind switch
        {
            "BeforeAgent" or "beforeSubmitPrompt" or "pre_user_prompt"=>"UserPromptSubmit",
            "AfterAgent" or "post_cascade_response"=>"Stop",
            "stop"=>Read(input,"status") switch{"error"=>"StopFailure","aborted"=>"Interrupt",_=>"Stop"},
            _=>kind
        };
        if(string.IsNullOrWhiteSpace(id))return null;
        var tool=Read(input,"tool_name");
        bool question=tool is "AskUserQuestion" or "request_user_input" or "ask_user_question";
        var state=kind switch
        {
            "SessionStart"=>"已就绪","UserPromptSubmit" or "PostToolUse"=>"运行中",
            "PreToolUse"=>question?"等待回答":"运行中","PermissionRequest"=>question?"等待回答":"待确认",
            "Stop"=>"已完成","SessionEnd"=>"已结束","StopFailure"=>"出错","Interrupt"=>"已中断",
            "PreCompact"=>"压缩上下文",_=>null
        };
        if(state is null)return null;
        var workspace=Read(input,"cwd");var title=source=="Codex"?ThreadTitle(id):null;
        var prompt=source=="Windsurf"&&input.TryGetProperty("tool_info",out var info)?Read(info,"user_prompt"):Read(input,"prompt");
        if(prompt is not null)
        {
            prompt=System.Text.RegularExpressions.Regex.Replace(prompt,@"\s+"," ").Trim();
            prompt=prompt[..Math.Min(240,prompt.Length)];
        }
        if(title is null&&kind=="UserPromptSubmit"&&prompt is {Length:>0})
            title=(workspace is null?source:Path.GetFileName(workspace.TrimEnd('/')))+" · "+prompt[..Math.Min(32,prompt.Length)];
        var detail="";string? request=null;bool omitted=false;
        if(kind=="PermissionRequest"&&!question&&tool is not null&&input.TryGetProperty("tool_input",out var args)&&AgentApprovals.Alive(source))
        {
            detail=tool+" · "+workspace+"\n"+args.GetRawText();
            if(detail.Length>32768){omitted=true;detail=tool+" · 参数过长，请在原应用查看完整请求。";}
            request=Guid.NewGuid().ToString("N");
        }
        if (question)
        {
            detail = "请在原会话回答。";
            if (input.TryGetProperty("tool_input", out var questionInput) && questionInput.ValueKind == JsonValueKind.Object &&
                questionInput.TryGetProperty("questions", out var questions) && questions.ValueKind == JsonValueKind.Array)
            {
                var prompts = questions.EnumerateArray().Where(entry => entry.ValueKind == JsonValueKind.Object)
                    .Select(entry => Read(entry, "question")).OfType<string>().Take(8);
                detail = string.Join("\n", prompts.Append(detail));
            }
        }
        var host=MacAgentPlatform.Host();
        var rawAnswer=Read(input,"last_assistant_message")?.TrimEnd();
        string? marker=rawAnswer?.Split('\n').LastOrDefault()?.Trim();
        if (rawAnswer is { Length: > 16384 })
        {
            int limit = char.IsHighSurrogate(rawAnswer[16383]) ? 16383 : 16384;
            rawAnswer = rawAnswer[..limit] + "\n…";
        }
        return new(id,source,title??(workspace is null?source:Path.GetFileName(workspace.TrimEnd('/'))),
            state,DateTimeOffset.UtcNow,Read(input,"model"),workspace,
            !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("ORCA_PANE_KEY")),
            Read(input,"transcript_path"),kind,Read(input,"permission_mode"),request,detail,omitted,tool,
            rawAnswer,marker is "↩" or "…" or "✓"?marker:null,
            host.Pid,host.App,Read(input,"effort"),Prompt:prompt);
    }

    public static bool ReadEvents(Dictionary<(string, string), AgentSession> sessions,Action<AgentSession>? received=null)
    {
        var cutoff = DateTimeOffset.UtcNow.AddHours(-24);
        bool changed = false;
        foreach (var key in sessions.Where(row => row.Value.Time < cutoff).Select(row => row.Key).ToArray())
            changed |= sessions.Remove(key);
        if (!Directory.Exists(Events))
        {
            changed |= RefreshModels(sessions);
            if (changed) LocalDataStore.WriteProtected("agent-sessions.json", sessions.Values.Select(item=>item with{Request=null,Detail=null,Answer=null,Prompt=null}).ToArray());
            return changed;
        }
        var consumed = new List<string>();
        foreach (string file in Directory.EnumerateFiles(Events, "*.json").OrderBy(File.GetLastWriteTimeUtc).Take(500))
        {
            AgentSession? item;
            try { item = JsonSerializer.Deserialize<AgentSession>(File.ReadAllBytes(file)); }
            catch (IOException) { continue; }
            catch (UnauthorizedAccessException) { continue; }
            catch (JsonException) { item = null; }
            if (item is not null && item.Time >= cutoff)
            {
                received?.Invoke(item);
                var key = (item.Source, item.Id);
                if (!sessions.TryGetValue(key, out var previous) || previous.Time < item.Time)
                {
                    sessions[key] = item with { Title = item.LastEvent is not ("SessionStart" or "UserPromptSubmit") && previous is not null ? previous.Title : item.Title, Model = item.Model ?? previous?.Model, Orca = item.Orca || previous?.Orca == true,
                        TranscriptPath = item.TranscriptPath ?? previous?.TranscriptPath,
                        Workspace = item.Workspace ?? previous?.Workspace, Permission = item.Permission ?? previous?.Permission,
                        HostApp = item.HostApp ?? previous?.HostApp, HostPid = item.HostPid>0?item.HostPid:previous?.HostPid??0, Effort=item.Effort??previous?.Effort, Prompt=item.Prompt??previous?.Prompt };
                    changed = true;
                }
            }
            consumed.Add(file);
        }
        changed |= RefreshModels(sessions);
        if (changed) LocalDataStore.WriteProtected("agent-sessions.json", sessions.Values.Select(item=>item with{Request=null,Detail=null,Answer=null,Prompt=null}).ToArray());
        foreach (var file in consumed)
            try { File.Delete(file); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        return changed;
    }

    internal static string QwenHome => Environment.GetEnvironmentVariable("QWEN_CONFIG_DIR") ?? Path.Combine(Home,".qwen");
    internal static string ConfigPath(string source)=>source switch
    { "Codex"=>Path.Combine(CodexHome,"hooks.json"),"Claude"=>Path.Combine(ClaudeHome,"settings.json"),"Qwen"=>Path.Combine(QwenHome,"settings.json"),_=>ToolPath(source) };
    private static string ToolPath(string source)
    {
        var tool=AgentInventory.Tools.First(t=>t.Id==source&&t.HookFile!=null);
        return Path.Combine(tool.Directory,tool.HookFile!);
    }
    internal static string[] LifecycleEvents(string source)=>source switch
    {
        "Codex"=>["SessionStart","UserPromptSubmit","PreToolUse","PostToolUse","PermissionRequest","Stop","Interrupt","PreCompact"],
        "Claude"=>["SessionStart","UserPromptSubmit","PreToolUse","PostToolUse","PermissionRequest","Stop","StopFailure","SessionEnd","PreCompact"],
        "Qwen"=>["UserPromptSubmit","Stop","StopFailure","PermissionRequest","PreCompact","PreToolUse"],
        _=>AgentInventory.Tools.First(t=>t.Id==source).Events ?? throw new ArgumentException("未知 Agent")
    };
    public static void Install(IEnumerable<string>? sources=null)
    {
        if(!OperatingSystem.IsMacOS())throw new PlatformNotSupportedException("请在 macOS 上安装钩子。");
        var executable=Environment.ProcessPath??throw new IOException("找不到程序路径。");
        var shellPath = "'" + executable.Replace("'", "'\\''", StringComparison.Ordinal) + "'";
        foreach(var source in sources??new[]{"Codex","Claude","Qwen"})
            InstallFor(ConfigPath(source),shellPath,source,LifecycleEvents(source));
    }

    private static void InstallFor(string file, string executable, string source, string[] events)
    {
        var root = File.Exists(file) ? JsonNode.Parse(File.ReadAllText(file))!.AsObject() : new JsonObject();
        if(source=="Droid")
        {
            var dir=Path.GetDirectoryName(file)!;
            var standalone=Path.Combine(dir,"hooks.json");
            if(!File.Exists(standalone))standalone=Path.Combine(dir,"hooks","hooks.json");
            if(File.Exists(standalone)&&JsonNode.Parse(File.ReadAllText(standalone)) is JsonObject other&&
                (events.Any(other.ContainsKey)||other["hooksDisabled"]?.ToString()=="true"))
                throw new IOException("Droid hooks.json 存在同名事件或已禁用钩子");
        }
        if(root["disableAllHooks"]?.ToString()=="true" || root["hooks"]?["hooksDisabled"]?.ToString()=="true")
            throw new IOException("钩子已禁用，请检查 "+source);
        if(source is "Cursor" or "Copilot")
        {
            root["version"] ??= 1;
            if(root["version"]!.ToString()!="1")throw new IOException("不兼容的钩子版本");
        }
        root["hooks"] ??= new JsonObject();
        var hooks = root["hooks"]!.AsObject();
        bool flat=source is "Cursor" or "Windsurf" or "Copilot";
        if(!flat)foreach(var pair in hooks.ToArray())
        {
            if(pair.Value is not JsonArray groups)continue;
            foreach(var group in groups.OfType<JsonObject>().ToArray())
                if(group["hooks"] is JsonArray entries)
                {
                    for(int i=entries.Count-1;i>=0;i--)
                        if(entries[i]?["command"]?.ToString().Contains(" --agent-hook "+source,StringComparison.Ordinal)==true)entries.RemoveAt(i);
                    if(entries.Count==0)groups.Remove(group);
                }
            if(groups.Count==0)hooks.Remove(pair.Key);
        }
        foreach (var name in events)
        {
            hooks[name] ??= new JsonArray();
            var groups = hooks[name]!.AsArray();
            var command = $"{executable} --agent-hook {source}";
            if(flat)
            {
                if(source=="Copilot")command+=name=="agentStop"?"Stop":"Start";
                var key=source=="Copilot"?"bash":"command";
                if(groups.OfType<JsonObject>().Any(x=>x[key]?.ToString()==command))continue;
                var entry=new JsonObject{[key]=command};
                if(source=="Copilot")entry["type"]="command";
                groups.Add(entry);continue;
            }
            if (groups.OfType<JsonObject>().Any(group => group["hooks"] is JsonArray entries &&
                entries.OfType<JsonObject>().Any(entry => (string?)entry["command"] == command))) continue;
            groups.Add(new JsonObject { ["hooks"] = new JsonArray(new JsonObject { ["type"] = "command", ["command"] = command, ["timeout"] = source=="Gemini"?10000:60 }) });
        }
        if (File.Exists(file)) File.Copy(file, file + ".island-" + Guid.NewGuid().ToString("N") + ".bak");
        LocalDataStore.WriteAtomic(file, Encoding.UTF8.GetBytes(root.ToJsonString(new JsonSerializerOptions { WriteIndented = true })));
    }

    public static string? Read(JsonElement input, string key) =>
        input.ValueKind == JsonValueKind.Object && input.TryGetProperty(key, out var property) &&
        property.ValueKind == JsonValueKind.String ? property.GetString() : null;

    private static string? ThreadTitle(string id)
    {
        var index = Path.Combine(CodexHome, "session_index.jsonl");
        if (!File.Exists(index)) return null;
        foreach (var line in File.ReadLines(index))
        {
            try
            {
                using var json = JsonDocument.Parse(line);
                if (Read(json.RootElement, "id") == id) return Read(json.RootElement, "thread_name");
            }
            catch (JsonException) { }
        }
        return null;
    }
}
