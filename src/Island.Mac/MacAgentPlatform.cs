using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Island.Mac;

internal static class MacAgentPlatform
{
    public static bool IsRunning(string name)
    {
        try
        {
            var processes=Process.GetProcessesByName(name);
            try{return processes.Length>0;}finally{foreach(var process in processes)process.Dispose();}
        }
        catch {return false;}
    }
    public static int ForegroundPid()
    {
        if(!OperatingSystem.IsMacOS())return 0;
        try
        {
            var workspace=Send(objc_getClass("NSWorkspace"),sel_registerName("sharedWorkspace"));
            var app=Send(workspace,sel_registerName("frontmostApplication"));
            return SendInt(app,sel_registerName("processIdentifier"));
        }
        catch{return 0;}
    }
    public static (int Pid,string? App) Host()
    {
        if(!OperatingSystem.IsMacOS())return default;
        int pid=Environment.ProcessId;
        for(int n=0;n<14&&pid>1;n++)
        {
            try
            {
                var result=MacServices.Run("/bin/ps","-p",pid.ToString(),"-o","ppid=,comm=").GetAwaiter().GetResult().Trim();
                var pair=result.Split(' ',2,StringSplitOptions.RemoveEmptyEntries);
                if(pair.Length<2||!int.TryParse(pair[0],out var parent))break;
                var path=pair[1];var end=path.IndexOf(".app/",StringComparison.Ordinal);
                if(end>=0&&pid!=Environment.ProcessId)return (pid,path[..(end+4)]);
                pid=parent;
            }
            catch{break;}
        }
        return default;
    }
    public static Task Open(AgentSession session)
    {
        if(session.Source=="WorkBuddy"&&!string.IsNullOrWhiteSpace(session.Id))
            return MacServices.Open($"{(session.WorkBuddyGlobal?"workbuddy-ai":"workbuddy")}://chat/{Uri.EscapeDataString(session.Id)}");
        if(session.Orca)return MacServices.OpenApp("Orca");
        if(session.Source=="Codex"&&Guid.TryParse(session.Id,out var id))return MacServices.Open($"codex://threads/{id:D}");
        if(session.HostApp is {}app&&Directory.Exists(app))return MacServices.Open(app);
        if(session.Workspace is {}path&&Directory.Exists(path))return MacServices.Open(path);
        return Task.FromException(new IOException("没有找到可打开的会话或项目。"));
    }
    [DllImport("/usr/lib/libobjc.A.dylib")]static extern IntPtr objc_getClass(string name);
    [DllImport("/usr/lib/libobjc.A.dylib")]static extern IntPtr sel_registerName(string name);
    [DllImport("/usr/lib/libobjc.A.dylib",EntryPoint="objc_msgSend")]static extern IntPtr Send(IntPtr receiver,IntPtr selector);
    [DllImport("/usr/lib/libobjc.A.dylib",EntryPoint="objc_msgSend")]static extern int SendInt(IntPtr receiver,IntPtr selector);
}
