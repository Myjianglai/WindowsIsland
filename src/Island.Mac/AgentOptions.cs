using Island.App.Persistence;

namespace Island.Mac;

internal sealed record AgentOptions(bool Enabled=true,bool Compact=true,bool Approval=false,
    bool ApprovalInForeground=true,bool ReplyMarkers=false,Dictionary<string,bool>? Sources=null,string[]? ApprovalAgents=null)
{
    public bool SourceEnabled(string source)=>Enabled&&(Sources?.GetValueOrDefault(source,true)??true);
    public AgentOptions WithSource(string source,bool enabled)
    {var values=new Dictionary<string,bool>(Sources??new());values[source]=enabled;return this with{Sources=values};}
    public static AgentOptions Read()
    {
        try{return LocalDataStore.ReadProtected<AgentOptions>("agent-options.json")??new();}
        catch(Exception error)when(error is IOException or UnauthorizedAccessException or System.Text.Json.JsonException){return new();}
    }
    public void Save()=>LocalDataStore.WriteProtected("agent-options.json",this);
}
