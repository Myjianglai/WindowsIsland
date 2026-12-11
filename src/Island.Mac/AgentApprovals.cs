using System.Text;
using System.Text.Json;
using Island.App.Persistence;

namespace Island.Mac;

internal static class AgentApprovals
{
    internal static string Folder=>Path.Combine(LocalDataStore.DirectoryPath,"AgentApprovals");
    internal static bool EnabledFor(AgentOptions options,string source)=>options.SourceEnabled(source)&&options.Approval&&
        (options.ApprovalAgents?.Contains(source)??true)&&AgentReminders.Rule(Island.Core.Events.AgentNoticeKind.Approval).Island;
    internal static bool Alive(string source)
    {
        try
        {
            var age=DateTime.UtcNow-File.GetLastWriteTimeUtc(Path.Combine(Folder,"heartbeat"));
            return age>=TimeSpan.Zero&&age<TimeSpan.FromSeconds(5)&&EnabledFor(AgentOptions.Read(),source);
        }
        catch{return false;}
    }
    public static void Heartbeat()=>LocalDataStore.WriteAtomic(Path.Combine(Folder,"heartbeat"),[]);
    internal static bool Valid(AgentSession item,DateTimeOffset now)=>item.State=="待确认"&&
        Guid.TryParseExact(item.Request,"N",out _)&&now>=item.Time&&now-item.Time<TimeSpan.FromSeconds(55)&&
        File.Exists(Path.Combine(Folder,item.Request+".pending"));
    public static bool Reply(AgentSession item,string decision)
    {
        if(!Alive(item.Source)||!Valid(item,DateTimeOffset.UtcNow)||decision is not ("allow" or "deny" or "terminal")||
            decision=="allow"&&item.DetailOmitted)return false;
        try {LocalDataStore.WriteAtomic(Path.Combine(Folder,item.Request+".reply"),Encoding.ASCII.GetBytes(decision));return true;}
        catch(IOException){return false;}catch(UnauthorizedAccessException){return false;}
    }
    internal static void Wait(AgentSession item,TextWriter output)
    {
        if(item.Request is null)return;
        var pending=Path.Combine(Folder,item.Request+".pending");
        var reply=Path.Combine(Folder,item.Request+".reply");
        var timer=System.Diagnostics.Stopwatch.StartNew();
        try
        {
            while(timer.Elapsed<TimeSpan.FromSeconds(55)&&Alive(item.Source))
            {
                if(File.Exists(reply))
                {
                    var decision=File.ReadAllText(reply);
                    if(decision=="deny"||decision=="allow"&&!item.DetailOmitted)
                    {
                        var result=new Dictionary<string,object>{["behavior"]=decision};
                        if(decision=="deny")result["message"]="User denied the operation in Island.";
                        output.Write(JsonSerializer.Serialize(new{hookSpecificOutput=new{hookEventName="PermissionRequest",decision=result}}));
                    }
                    break;
                }
                Thread.Sleep(100);
            }
        }
        finally
        {
            foreach(var path in new[]{pending,reply})
                try{File.Delete(path);}catch(IOException){}catch(UnauthorizedAccessException){}
        }
    }
}
