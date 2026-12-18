using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Island.AgentHook;

internal record Host(string Key, string Path, int Pid)
{
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct Entry
    {
        internal uint Size, Usage, Id;
        internal nuint Heap;
        internal uint Module, Threads, Parent;
        internal int Priority;
        internal uint Flags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst=260)] internal string Name;
    }
    [DllImport("kernel32.dll")] private static extern IntPtr CreateToolhelp32Snapshot(uint flags, uint pid);
    [DllImport("kernel32.dll")] private static extern bool Process32FirstW(IntPtr snapshot, ref Entry entry);
    [DllImport("kernel32.dll")] private static extern bool Process32NextW(IntPtr snapshot, ref Entry entry);
    [DllImport("kernel32.dll")] private static extern bool CloseHandle(IntPtr handle);

    private static Dictionary<uint, Entry> Processes()
    {
        var tree = new Dictionary<uint,Entry>();
        var snapshot = CreateToolhelp32Snapshot(2,0);
        if (snapshot == -1) return tree;
        try
        {
            var entry = new Entry { Size = (uint)Marshal.SizeOf<Entry>() };
            if (Process32FirstW(snapshot,ref entry))
                do { tree[entry.Id] = entry; } while (Process32NextW(snapshot,ref entry));
            return tree;
        }
        finally { CloseHandle(snapshot); }
    }

    internal static Host Find(string source)
    {
        var pane = Environment.GetEnvironmentVariable("ORCA_PANE_KEY");
        if (string.IsNullOrEmpty(pane)) pane = Environment.GetEnvironmentVariable("ORCA_AGENT_PANE");
        string key = string.IsNullOrEmpty(pane) ? "" : "orca:" + pane;
        var paseo = Environment.GetEnvironmentVariable("PASEO_AGENT_ID");
        if (key.Length == 0 && !string.IsNullOrWhiteSpace(paseo)) return new("paseo:" + paseo, "", 0);
        int pid = 0, session = 0;
        string path = "";
        try
        {
            var tree = Processes();
            var current = (uint)Environment.ProcessId;
            bool orca = false;
            for (int depth=0;depth<15 && tree.TryGetValue(current,out var entry);depth++,current=entry.Parent)
            {
                var name = entry.Name.ToLowerInvariant();
                if (session == 0 && source == "Claude" && name is "claude.exe" or "node.exe") session = (int)current;
                if (name is "orca.exe" or "windowsterminal.exe" or "wezterm-gui.exe" or "code.exe" or "cursor.exe" or "windsurf.exe" or "trae.exe"
                    || (pid == 0 && name is "powershell.exe" or "pwsh.exe" or "cmd.exe")) pid = (int)current;
                if (name == "paseo.exe" && key.Length == 0) { pid = (int)current; break; }
                if (name == "orca.exe") { orca = true; break; }
            }
            if (key.Length > 0 && !orca)
            {
                pid = 0;
                foreach (var p in Process.GetProcessesByName("Orca"))
                    using (p) { if (pid == 0 && p.MainWindowHandle != IntPtr.Zero) pid = p.Id; }
                path = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Programs","orca","Orca.exe");
            }
            else if (key.Length == 0)
            {
                if (orca && session != 0) key = "orca:" + session;
                else if (!orca && pid != 0 && Environment.GetEnvironmentVariable("WT_SESSION") is {Length:>0} wt) key = "terminal:" + wt;
            }
            if (pid != 0)
            {
                using var host = Process.GetProcessById(pid);
                path = host.MainModule?.FileName ?? path;
            }
        }
        catch (Exception) { } // Preserve the pane key even if process enumeration is restricted.
        return new(key,path,pid);
    }
}
