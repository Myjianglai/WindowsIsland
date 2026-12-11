using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.Json;


namespace Island.Mac;

internal static class MacWorkBuddySessions
{
    private static readonly string Home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
    internal static string[] Roots
    {
        get
        {
            string? custom = Environment.GetEnvironmentVariable("WORKBUDDY_CONFIG_DIR");
            string[] defaults = [Path.Combine(Home, ".workbuddy"), Path.Combine(Home, ".workbuddy-ai")];
            return custom is not null && Path.IsPathFullyQualified(custom)
                ? defaults.Prepend(custom).Distinct(StringComparer.OrdinalIgnoreCase).ToArray() : defaults;
        }
    }

    internal static readonly string[] ProcessNames = ["WorkBuddy", "WorkBuddy-app", "WorkBuddyAI", "WorkBuddy AI"];
    internal static bool Detected => Roots.Any(root => File.Exists(Path.Combine(root, "workbuddy.db")) ||
        Directory.Exists(Path.Combine(root, "projects")) || Directory.Exists(Path.Combine(root, "sessions")));

    internal static AgentSession[]? Read(DateTimeOffset cutoff,IEnumerable<string>? roots=null)
    {
        var sessions = new List<AgentSession>();
        foreach (var root in roots??Roots)
        {
            if (!Directory.Exists(root)) continue;
            var database = Path.Combine(root, "workbuddy.db");
            bool global = Path.GetFileName(Path.TrimEndingDirectorySeparator(root)).Equals(".workbuddy-ai", StringComparison.OrdinalIgnoreCase);
            bool running = (global ? ProcessNames[2..] : ProcessNames[..2]).Any(MacAgentPlatform.IsRunning);
            if (File.Exists(database))
            {
                var entries = ReadDatabase(database, cutoff, global, running);
                if (entries is { Length: > 0 })
                {
                    sessions.AddRange(entries);
                    continue;
                }
            }
            sessions.AddRange(ReadLogs(root, cutoff, global, running));
        }
        return sessions.OrderByDescending(item => item.Time).DistinctBy(item => item.Id).Take(50).ToArray();
    }

    private static IEnumerable<AgentSession> ReadLogs(string root, DateTimeOffset cutoff, bool global, bool running)
    {
        foreach (var file in RecentFiles(root, cutoff).OrderByDescending(file => file.LastWriteTimeUtc).Take(50))
        {
            AgentSession? item;
            try { item = ReadLog(file, global, running); }
            catch (IOException) { continue; }
            catch (UnauthorizedAccessException) { continue; }
            if (item is not null) yield return item;
        }
    }

    private static AgentSession? ReadLog(FileInfo file, bool global, bool running)
    {
        using var stream = File.Open(file.FullName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        stream.Position = Math.Max(0, stream.Length - 96 * 1024);
        using var reader = new StreamReader(stream);
        string? title = null, workspace = null, state = null, id = null;
        while (reader.ReadLine() is { } line)
        {
            try
            {
                using var doc = JsonDocument.Parse(line);
                var record = doc.RootElement;
                id ??= ReadString(record, "sessionId");
                workspace ??= ReadString(record, "cwd");
                switch (ReadString(record, "type"))
                {
                    case "ai-title":
                        title = ReadString(record, "aiTitle") ?? title;
                        break;
                    case "message" when ReadString(record, "role") == "assistant":
                        state = ReadString(record, "status") == "incomplete" ? "已中断" : "已完成";
                        break;
                    case "message" or "function_call" or "function_call_result" or "reasoning":
                        state = running ? "运行中" : "空闲";
                        break;
                }
            }
            catch (JsonException) { }
        }
        if (id is null && state is null) return null;
        return new AgentSession(id ?? Path.GetFileNameWithoutExtension(file.Name), "WorkBuddy", title ?? "WorkBuddy",
            state ?? "空闲", file.LastWriteTimeUtc, null, workspace, false, WorkBuddyGlobal: global);
    }

    internal static FileInfo[] RecentFiles(string root,DateTimeOffset cutoff)
    {
        try
        {
            var folder=new DirectoryInfo(Path.Combine(root,"projects"));
            return !folder.Exists?[]:folder.EnumerateFiles("*.jsonl",new EnumerationOptions{RecurseSubdirectories=true,MaxRecursionDepth=1,IgnoreInaccessible=true,AttributesToSkip=FileAttributes.ReparsePoint})
                .Where(file=>file.LastWriteTimeUtc>=cutoff.UtcDateTime).OrderByDescending(file=>file.LastWriteTimeUtc).Take(256).ToArray();
        }catch(IOException){return [];}catch(UnauthorizedAccessException){return [];}
    }
    private static string? ReadString(JsonElement record, string key) =>
        record.ValueKind == JsonValueKind.Object && record.TryGetProperty(key, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString() : null;

    private static AgentSession[]? ReadDatabase(string database, DateTimeOffset cutoff, bool global, bool running)
    {
        const int readOnly = 1;
        if (sqlite3_open_v2(database, out var db, readOnly, IntPtr.Zero) != 0)
        {
            sqlite3_close(db);
            return null;
        }
        try
        {
            string sql = $"""
                SELECT id, coalesce(nullif(custom_title,''),nullif(title,''),'WorkBuddy'), status,
                       coalesce(last_activity_at,updated_at), cwd, model, thought_level, permission_mode
                FROM sessions
                WHERE deleted_at IS NULL AND coalesce(last_activity_at,updated_at) >= {cutoff.ToUnixTimeMilliseconds()}
                ORDER BY coalesce(last_activity_at,updated_at) DESC LIMIT 50
                """;
            if (sqlite3_prepare_v2(db, sql, -1, out var statement, IntPtr.Zero) != 0) return null;
            try
            {
                var sessions = new List<AgentSession>();
                int result;
                while ((result = sqlite3_step(statement)) == 100)
                {
                    var id = Column(statement, 0);
                    long time = sqlite3_column_int64(statement, 3);
                    if (string.IsNullOrWhiteSpace(id) || time < 0 || time > 253402300799999L) continue;
                    string state = Column(statement, 2) switch
                    {
                        "working" when running => "运行中",
                        "working" => "已中断",
                        "completed" => "已完成",
                        "error" => "出错",
                        "cancelled" or "canceled" or "interrupted" => "已中断",
                        _ => "空闲"
                    };
                    sessions.Add(new AgentSession(id, "WorkBuddy", Column(statement, 1) ?? "WorkBuddy", state, DateTimeOffset.FromUnixTimeMilliseconds(time), Column(statement, 5), Column(statement, 4), false,
                        Effort: Column(statement, 6), Permission: Column(statement, 7), WorkBuddyGlobal: global));
                }
                return result == 101 ? sessions.ToArray() : null;
            }
            finally { sqlite3_finalize(statement); }
        }
        finally { sqlite3_close(db); }
    }

    private static string? Column(IntPtr statement, int index) =>
        Marshal.PtrToStringUTF8(sqlite3_column_text(statement, index));

    [DllImport("/usr/lib/libsqlite3.dylib", ExactSpelling = true, CallingConvention = CallingConvention.Cdecl)]
    private static extern int sqlite3_open_v2([MarshalAs(UnmanagedType.LPUTF8Str)] string filename,
        out IntPtr db, int flags, IntPtr vfs);
    [DllImport("/usr/lib/libsqlite3.dylib", CallingConvention = CallingConvention.Cdecl)]
    private static extern int sqlite3_prepare_v2(IntPtr db, [MarshalAs(UnmanagedType.LPUTF8Str)] string sql,
        int bytes, out IntPtr statement, IntPtr tail);
    [DllImport("/usr/lib/libsqlite3.dylib", CallingConvention = CallingConvention.Cdecl)]
    private static extern int sqlite3_step(IntPtr statement);
    [DllImport("/usr/lib/libsqlite3.dylib", CallingConvention = CallingConvention.Cdecl)]
    private static extern IntPtr sqlite3_column_text(IntPtr statement, int index);
    [DllImport("/usr/lib/libsqlite3.dylib", CallingConvention = CallingConvention.Cdecl)]
    private static extern long sqlite3_column_int64(IntPtr statement, int index);
    [DllImport("/usr/lib/libsqlite3.dylib", CallingConvention = CallingConvention.Cdecl)]
    private static extern int sqlite3_finalize(IntPtr statement);
    [DllImport("/usr/lib/libsqlite3.dylib", CallingConvention = CallingConvention.Cdecl)]
    private static extern int sqlite3_close(IntPtr db);
}
