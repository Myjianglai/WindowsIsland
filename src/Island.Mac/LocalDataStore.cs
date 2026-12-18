using System.Text.Json;

namespace Island.App.Persistence;

internal static class LocalDataStore
{
    public static string DirectoryPath { get; } = Environment.GetEnvironmentVariable("ISLAND_DATA_DIRECTORY") ?? MacStorage.Resolve();

    public static T? ReadProtected<T>(string name)
    {
        try { return JsonSerializer.Deserialize<T>(File.ReadAllBytes(Path.Combine(DirectoryPath, name))); }
        catch (FileNotFoundException) { return default; }
        catch (DirectoryNotFoundException) { return default; }
    }

    public static void WriteProtected<T>(string name, T value) =>
        WriteAtomic(Path.Combine(DirectoryPath, name), JsonSerializer.SerializeToUtf8Bytes(value));

    public static void WriteAtomic(string path, byte[] content)
    {
        var folder = Path.GetDirectoryName(path)!;
        if (OperatingSystem.IsMacOS())
            Directory.CreateDirectory(folder, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        else Directory.CreateDirectory(folder);
        var temp = path + "." + Guid.NewGuid().ToString("N");
        try
        {
            var options = new FileStreamOptions { Access = FileAccess.Write, Mode = FileMode.CreateNew };
            if (OperatingSystem.IsMacOS()) options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
            using (var writer = new FileStream(temp, options)) writer.Write(content);
            File.Move(temp, path, overwrite: true);
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }
}

internal static class MacStorage
{
    static readonly string Default=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),"Library","Application Support","IslandMac");
    internal static IEnumerable<string> Matches()
    {
        var source=Previous;
        if(source==""||!Directory.Exists(source)||!File.Exists(Pointer+".files"))yield break;
        var files=JsonSerializer.Deserialize<Dictionary<string,string>>(File.ReadAllText(Pointer+".files"))!;
        foreach(var (relative,hash) in files)
        {
            if(Path.IsPathRooted(relative)||relative.Split(Path.DirectorySeparatorChar).Contains(".."))continue;
            var copy=Path.Combine(source,relative);
            var active=Path.Combine(LocalDataStore.DirectoryPath,relative);
            if(copy==active||!File.Exists(copy)||!File.Exists(active))continue;
            if(new DirectoryInfo(source).LinkTarget!=null||new FileInfo(copy).LinkTarget!=null)continue;
            bool linked=false;
            for(var dir=Directory.GetParent(copy);dir!=null;dir=dir.Parent)if(dir.LinkTarget!=null)linked=true;
            if(!linked&&Hash(copy)==hash&&Hash(active)==hash)yield return copy;
        }
    }
    static string Pointer=>Default+".location";
    static string Read(string file)=>File.Exists(file)?File.ReadAllText(file):"";
    internal static string Pending=>Read(Pointer+".next");
    internal static string Previous=>Read(Pointer+".previous");
    static void Write(string file,string value)=>LocalDataStore.WriteAtomic(file,System.Text.Encoding.UTF8.GetBytes(value));
    internal static void Plan(string folder)
    {
        var target=Path.Combine(folder,"IslandMac");
        if(Directory.Exists(target)||target.StartsWith(LocalDataStore.DirectoryPath+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase))throw new IOException("请选择不含 IslandMac 的其他目录");
        Write(Pointer+".next",target);
    }
    internal static void Cancel()=>File.Delete(Pointer+".next");
    internal static string Resolve()
    {
        string source=Read(Pointer);
        if(source=="")source=Default;
        if(!OperatingSystem.IsMacOS()||Pending==""||Environment.GetCommandLineArgs().Contains("--agent-hook"))return source;
        var target=Pending;
        if(Directory.Exists(target)||!Directory.Exists(source))return source;
        try
        {
            Directory.CreateDirectory(target,UnixFileMode.UserRead|UnixFileMode.UserWrite|UnixFileMode.UserExecute);
            var verified=new Dictionary<string,string>();
            foreach(var file in Directory.EnumerateFiles(source,"*",new EnumerationOptions{RecurseSubdirectories=true,AttributesToSkip=FileAttributes.ReparsePoint,IgnoreInaccessible=false}))
            {
                var dest=Path.Combine(target,Path.GetRelativePath(source,file));
                Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
                File.Copy(file,dest);
                var hash=Hash(file);verified[Path.GetRelativePath(source,file)]=hash;
                if(hash!=Hash(dest))throw new IOException("迁移校验失败");
            }
            Write(Pointer,target);Write(Pointer+".previous",source);Write(Pointer+".files",JsonSerializer.Serialize(verified));Cancel();return target;
        }
        catch(IOException){return Read(Pointer)==target?target:source;}
        catch(UnauthorizedAccessException){return source;}
    }
    internal static string Hash(string file){using var input=File.OpenRead(file);return Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(input));}
}
