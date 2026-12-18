using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text.Json;
using System.Threading;
using Microsoft.Win32;

namespace Island.App.Persistence;

internal static class IslandStorage
{
    const string Key = @"Software\WindowsIsland\Storage";
    static readonly string Local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
    internal static readonly string DefaultPath = Path.Combine(Local, "WindowsIsland");
    static readonly string Legacy = Path.Combine(Local, "Island", "Claims");
    internal static string Status = "";
    internal static string Claims(string root) => Same(root, DefaultPath) && !File.Exists(Path.Combine(root, "Claims", "data.json")) && File.Exists(Path.Combine(Legacy, "data.json")) ? Legacy : Path.Combine(root, "Claims");
    internal static bool Same(string a, string b) => string.Equals(Path.TrimEndingDirectorySeparator(a), Path.TrimEndingDirectorySeparator(b), StringComparison.OrdinalIgnoreCase);
    internal static bool Inside(string path, string parent) => Same(path, parent) || path.StartsWith(Path.TrimEndingDirectorySeparator(parent) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
    static string Read(string name) { using var k = Registry.CurrentUser.OpenSubKey(Key); return k?.GetValue(name) as string ?? ""; }
    static void Set(string name, string value) { using var k = Registry.CurrentUser.CreateSubKey(Key); k.SetValue(name, value); }
    internal static string Pending => Read("Next");
    internal static string Backup => Read("Previous");
    internal static string Resolve()
    {
        string active = Read("Root");
        if (active == "") active = DefaultPath;
        if (!Same(active, DefaultPath) && !Directory.Exists(active))
        {
            System.Windows.MessageBox.Show("灵动岛数据目录不可用，请恢复磁盘后再启动：" + active, "本地存储");
            Environment.Exit(1);
        }
        try
        {
            if (Pending == "") return active;
            using var identity = WindowsIdentity.GetCurrent();
            if (Mutex.TryOpenExisting($@"Local\WindowsIsland.{identity.User?.Value}", out var existing)) { existing.Dispose(); return active; }
            using var gate = new Mutex(false, @"Local\WindowsIsland.Storage." + identity.User?.Value);
            gate.WaitOne();
            try
            {
                var target = Pending;
                if (target == "") return Read("Root") is { Length: > 0 } current ? current : active;
                Validate(active, target);
                Copy(active, Claims(active), target);
                Set("Previous", active); Set("Next", ""); Set("Root", target);
                Status = "迁移完成。确认数据正常后可清理旧目录中的副本。";
                return target;
            }
            finally { gate.ReleaseMutex(); }
        }
        catch (Exception ex) { Status = "迁移未完成，仍使用原目录。" + ex.Message; return active; }
    }
    internal static void Schedule(string target)
    {
        if (target != "") Validate(LocalDataStore.DirectoryPath, target);
        Set("Next", target);
    }
    static void Validate(string source, string target)
    {
        if (!Path.IsPathFullyQualified(target) || new DriveInfo(Path.GetPathRoot(target)!).DriveType != DriveType.Fixed)
            throw new IOException("请选择本机固定磁盘。");
        if (Inside(target, source) || Inside(source, target) || Inside(target, Legacy) || Inside(Legacy, target))
            throw new IOException("新目录不能与原目录重叠。");
        if (Directory.Exists(target))
            throw new IOException("目标 WindowsIsland 目录已存在，请选择其他位置。");
        CheckPath(target); CheckPath(source);
    }
    internal static void CheckPath(string path)
    {
        for (var info = new DirectoryInfo(path); info != null; info = info.Parent)
            if (info.Exists && (info.Attributes & FileAttributes.ReparsePoint) != 0) throw new IOException("不支持链接目录：" + info.Name);
    }
    static IEnumerable<string> Files(string path)
    {
        if (!Directory.Exists(path)) yield break;
        CheckPath(path);
        foreach (var entry in new DirectoryInfo(path).EnumerateFileSystemInfos())
        {
            if ((entry.Attributes & FileAttributes.ReparsePoint) != 0) throw new IOException("目录包含链接：" + entry.Name);
            if (entry is DirectoryInfo) { foreach (var file in Files(entry.FullName)) yield return file; }
            else yield return entry.FullName;
        }
    }
    internal static string Digest(string file) { using var stream = File.OpenRead(file); return Convert.ToHexString(SHA256.HashData(stream)); }
    static IEnumerable<(string source, string relative)> Entries(string root, string claims)
    {
        foreach (var file in Files(root)) if (!Inside(file, Path.Combine(DefaultPath, "agent"))) yield return (file, Path.GetRelativePath(root, file));
        if (!Inside(claims, root)) foreach (var file in Files(claims)) yield return (file, Path.Combine("Claims", Path.GetRelativePath(claims, file)));
    }
    internal static void Copy(string source, string claims, string target)
    {
        Validate(source, target);
        Directory.CreateDirectory(target);
        using var user = WindowsIdentity.GetCurrent();
        var acl = new System.Security.AccessControl.DirectorySecurity();
        acl.SetAccessRuleProtection(true, false);
        acl.AddAccessRule(new System.Security.AccessControl.FileSystemAccessRule(user.User!, System.Security.AccessControl.FileSystemRights.FullControl, System.Security.AccessControl.InheritanceFlags.ContainerInherit | System.Security.AccessControl.InheritanceFlags.ObjectInherit, System.Security.AccessControl.PropagationFlags.None, System.Security.AccessControl.AccessControlType.Allow));
        new DirectoryInfo(target).SetAccessControl(acl);
        var hashes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (file, relative) in Entries(source, claims))
        {
            if (relative == ".migration.json") continue;
            var destination = Path.Combine(target, relative);
            Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
            File.Copy(file, destination, false);
            var hash = Digest(file);
            if (hash != Digest(destination)) throw new IOException("文件校验失败：" + relative);
            hashes.Add(relative, hash);
        }
        File.WriteAllText(Path.Combine(target, ".migration.json"), JsonSerializer.Serialize(hashes));
    }
    internal static long Usage() { var root = LocalDataStore.DirectoryPath; return Entries(root, Claims(root)).Sum(e => new FileInfo(e.source).Length); }
    internal static List<FileInfo> Duplicates()
    {
        var target = LocalDataStore.DirectoryPath;
        var path = Path.Combine(target, ".migration.json");
        var old = Backup;
        if (old == "" || Inside(target, old) || Inside(old, target) || !File.Exists(path)) return [];
        var hashes = JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(path))!;
        var result = new List<FileInfo>();
        foreach (var (file, relative) in Entries(old, Claims(old)))
        {
            if (!hashes.TryGetValue(relative, out var hash)) continue;
            var current = Path.Combine(target, relative);
            CheckPath(Path.GetDirectoryName(current)!);
            if (!File.Exists(current) || Inside(file, target) || Digest(file) != hash || Digest(current) != hash) continue;
            result.Add(new FileInfo(file));
        }
        return result;
    }
}
