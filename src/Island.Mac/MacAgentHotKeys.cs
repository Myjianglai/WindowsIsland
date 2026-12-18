using System.Runtime.InteropServices;
using Avalonia.Threading;

namespace Island.Mac;

// Register individual shortcuts without monitoring general keyboard input.
internal sealed class MacAgentHotKeys : IDisposable
{
    [StructLayout(LayoutKind.Sequential)]private struct EventType { public uint Class,Kind; }
    [StructLayout(LayoutKind.Sequential)]private struct HotKeyId { public uint Signature,Id; }
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]private delegate int Handler(IntPtr next,IntPtr evt,IntPtr data);
    private readonly Handler _handler;
    private readonly List<IntPtr> _keys=[];
    private IntPtr _eventHandler;
    public bool WorkRegistered {get;private set;}
    public bool Registered => _keys.Count - (WorkRegistered?1:0) - (ClipboardRegistered ? 1 : 0) - (MeetingRegistered ? 1 : 0) == 3;
    public bool MeetingRegistered { get; private set; }
    internal sealed record Shortcut(string Key, uint Modifiers)
    {
        private const string Keys = "ASDFHGZXCV BQWERYT123465=97-80]OU[IP LJ'K;\\,/NM.";
        public uint Code => (uint)Keys.IndexOf(Key, StringComparison.Ordinal);
        public override string ToString() => ((Modifiers & 4096) != 0 ? "⌃" : "") + ((Modifiers & 2048) != 0 ? "⌥" : "") +
            ((Modifiers & 512) != 0 ? "⇧" : "") + ((Modifiers & 256) != 0 ? "⌘" : "") + Key;
    }
    public bool ClipboardRegistered { get; private set; }
    public MacAgentHotKeys(Action<string> decision, bool approvals = true, Action? clipboard = null,
        Shortcut? paste = null, Action? meeting = null, Shortcut? join = null, Action? work=null)
    {
        _handler=(_,evt,_) =>
        {
            if(GetEventParameter(evt,0x2D2D2D2D,0x686B6964,IntPtr.Zero,8,IntPtr.Zero,out var id)!=0||id.Signature!=0x49534C44)return -9874;
            if(id.Id==6 && work!=null){Dispatcher.UIThread.Post(work);return 0;}
            if (id.Id == 5 && meeting != null) { Dispatcher.UIThread.Post(meeting); return 0; }
            if (id.Id == 4 && clipboard is not null) { Dispatcher.UIThread.Post(clipboard); return 0; }
            var value=id.Id switch{1=>"allow",2=>"deny",3=>"terminal",_=>null};
            if(value is null)return -9874;
            Dispatcher.UIThread.Post(()=>decision(value));return 0;
        };
        if(!OperatingSystem.IsMacOS())return;
        var type=new EventType{Class=0x6B657962,Kind=6};
        if(InstallEventHandler(GetApplicationEventTarget(),_handler,1,ref type,IntPtr.Zero,out _eventHandler)!=0)return;
        var codes=new uint[]{16,45,17};
        for(uint i=0;approvals&&i<3;i++)
            if(RegisterEventHotKey(codes[i],4096|2048,new(){Signature=0x49534C44,Id=i+1},GetApplicationEventTarget(),0,out var key)==0)_keys.Add(key);
        if(work!=null && RegisterEventHotKey(3,4096|2048,new(){Signature=0x49534C44,Id=6},GetApplicationEventTarget(),0,out var workKey)==0)
        {WorkRegistered=true;_keys.Add(workKey);}
        if (meeting != null && join != null && RegisterEventHotKey(join.Code, join.Modifiers,
            new(){Signature=0x49534C44,Id=5}, GetApplicationEventTarget(), 0, out var meetingKey) == 0)
        {
            MeetingRegistered = true;
            _keys.Add(meetingKey);
        }
        if (clipboard is not null && RegisterEventHotKey(paste?.Code ?? 9, paste?.Modifiers ?? (4096 | 2048), new(){Signature=0x49534C44,Id=4},
            GetApplicationEventTarget(), 0, out var clipboardKey) == 0)
        {
            _keys.Add(clipboardKey);
            ClipboardRegistered = true;
        }
    }
    public void Dispose()
    {
        foreach(var key in _keys)UnregisterEventHotKey(key);_keys.Clear();
        if(_eventHandler!=IntPtr.Zero){RemoveEventHandler(_eventHandler);_eventHandler=IntPtr.Zero;}
    }
    private const string Carbon="/System/Library/Frameworks/Carbon.framework/Carbon";
    [DllImport(Carbon)]private static extern IntPtr GetApplicationEventTarget();
    [DllImport(Carbon)]private static extern int InstallEventHandler(IntPtr target,Handler handler,uint count,ref EventType types,IntPtr data,out IntPtr reference);
    [DllImport(Carbon)]private static extern int RegisterEventHotKey(uint code,uint modifiers,HotKeyId id,IntPtr target,uint options,out IntPtr reference);
    [DllImport(Carbon)]private static extern int GetEventParameter(IntPtr evt,uint name,uint type,IntPtr actual,uint size,IntPtr actualSize,out HotKeyId value);
    [DllImport(Carbon)]private static extern int UnregisterEventHotKey(IntPtr key);
    [DllImport(Carbon)]private static extern int RemoveEventHandler(IntPtr handler);
}
