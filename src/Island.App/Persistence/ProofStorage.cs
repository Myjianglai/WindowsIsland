using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace Island.App.Persistence;

internal static class ProofStorage
{
    static bool Managed(string name) => Regex.IsMatch(name, @"\A[A-F0-9]{64}\.(pdf|png|jpg|bmp)\z");
    static bool Month(string name) => Regex.IsMatch(name, @"\A[0-9]{4}(0[1-9]|1[0-2])\z");

    internal static string Location(string root, string key, string file)
    {
        var month = key.Length == 4 ? "20" + key : key;
        var name = Path.GetFileName(file);
        if (!Month(month) || !Managed(name)) throw new IOException("凭证月份或文件名异常。");
        return Path.Combine(root, month, name);
    }

    internal static void Verify(string file)
    {
        IslandStorage.CheckPath(Path.GetDirectoryName(file)!);
        if ((File.GetAttributes(file) & FileAttributes.ReparsePoint) != 0 ||
            IslandStorage.Digest(file) != Path.GetFileNameWithoutExtension(file))
            throw new IOException("凭证校验失败：" + file);
    }

    internal static string Resolve(string root, string key, string file)
    {
        var path = Location(root, key, file);
        IslandStorage.CheckPath(Path.GetDirectoryName(path)!);
        var flat = Path.Combine(root, Path.GetFileName(file));
        if (!File.Exists(path) && File.Exists(flat))
        {
            Verify(flat);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.Move(flat, path);
        }
        return path;
    }

    internal static IEnumerable<FileInfo> Files(string root)
    {
        if (!Directory.Exists(root)) yield break;
        IslandStorage.CheckPath(root);
        var folder = new DirectoryInfo(root);
        foreach (var dir in folder.EnumerateDirectories().Where(d => Month(d.Name)).Prepend(folder))
        {
            IslandStorage.CheckPath(dir.FullName);
            foreach (var file in dir.EnumerateFiles())
                if (Managed(file.Name) && (file.Attributes & FileAttributes.ReparsePoint) == 0)
                    yield return file;
        }
    }

    internal static void Validate(string target, params string[] roots)
    {
        if (!Path.IsPathFullyQualified(target) || new DriveInfo(Path.GetPathRoot(target)!).DriveType != DriveType.Fixed)
            throw new IOException("请选择本机固定磁盘。");
        if (roots.Any(root => root != "" && (IslandStorage.Inside(target, root) || IslandStorage.Inside(root, target))))
            throw new IOException("请选择与当前存储位置互不包含的文件夹。");
        IslandStorage.CheckPath(target);
    }

    internal static Dictionary<string,string> Copy(string source, string target, IEnumerable<string> required)
    {
        var copies = new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
        Directory.CreateDirectory(target);
        var files = Files(source).ToArray();
        var expected = files.Select(f => Path.GetRelativePath(source, f.FullName)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (Files(target).Any(f => !expected.Contains(Path.GetRelativePath(target, f.FullName))))
            throw new IOException("目标文件夹已有其他凭证，请选择空文件夹。");
        foreach (var file in files)
        {
            Verify(file.FullName);
            var dest = Path.Combine(target, Path.GetRelativePath(source, file.FullName));
            IslandStorage.CheckPath(Path.GetDirectoryName(dest)!);
            Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
            if (!File.Exists(dest)) file.CopyTo(dest);
            Verify(dest);
            copies.Add(file.FullName, dest);
        }
        if (required.Any(path => !copies.ContainsKey(path))) throw new IOException("存在缺失的凭证，已保留原目录。");
        return copies;
    }

    internal static int RemoveOriginals(Dictionary<string,string> copies)
    {
        int retained = 0;
        foreach (var (file, dest) in copies)
        {
            try { Verify(dest); Verify(file); File.Delete(file); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { retained++; }
        }
        return retained;
    }
}
