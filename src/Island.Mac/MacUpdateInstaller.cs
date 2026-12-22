using System.Diagnostics;
using System.IO.Compression;
using System.Runtime.InteropServices;

namespace Island.Mac;

internal sealed record PreparedMacUpdate(string Directory,string Application,string Target,Version Version);

internal static class MacUpdateInstaller
{
    internal static string CurrentBundle()
    {
        string path=Environment.ProcessPath??"";
        int index=path.IndexOf(".app/Contents/MacOS/",StringComparison.Ordinal);
        return index<0?throw new IOException("请从打包的 Island.app 启动后安装更新。可使用下载 ZIP 手动安装。"):path[..(index+4)];
    }

    internal static async Task<PreparedMacUpdate> Prepare(string archive,Version version,string? target=null)
    {
        target??=CurrentBundle();
        // Validate paths and sizes before invoking the system extractor.
        using(var zip=ZipFile.OpenRead(archive))
        {
            long total=0;
            foreach(var entry in zip.Entries)
            {
                string path=entry.FullName;
                if(path.StartsWith('/')||path.Contains('\\')||path.Split('/').Any(p=>p=="..")||
                    !(path.StartsWith("Island.app/",StringComparison.Ordinal)||path.StartsWith("__MACOSX/",StringComparison.Ordinal)))
                    throw new IOException("安装包包含无效路径。");
                if(((entry.ExternalAttributes>>16)&0xF000)==0xA000)throw new IOException("安装包包含不支持的符号链接。");
                total=checked(total+entry.Length);if(total>1_500_000_000)throw new IOException("安装包展开后超过大小限制。");
            }
        }
        var stage=Path.Combine(Path.GetDirectoryName(archive)!,"staged-"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(stage);
        try
        {
            await MacServices.Run("/usr/bin/ditto","-x","-k",archive,stage);
            var app=Path.Combine(stage,"Island.app");
            await MacServices.Run("/usr/bin/codesign","--verify","--deep","--strict",app);
            var plist=Path.Combine(app,"Contents","Info.plist");
            var name=await MacServices.Run("/usr/libexec/PlistBuddy","-c","Print :CFBundleExecutable",plist);
            var foundVersion=await MacServices.Run("/usr/libexec/PlistBuddy","-c","Print :CFBundleShortVersionString",plist);
            if(name!="IslandMac"||!Version.TryParse(foundVersion,out var parsed)||parsed!=version)throw new IOException("安装包版本或程序入口不匹配。");
            await using var executable=File.OpenRead(Path.Combine(app,"Contents","MacOS","IslandMac"));
            var bytes=new byte[8];await executable.ReadExactlyAsync(bytes);
            int cpu=BitConverter.ToInt32(bytes,4);
            if(BitConverter.ToUInt32(bytes)!=0xFEEDFACF||cpu!=(RuntimeInformation.OSArchitecture==Architecture.Arm64?0x0100000C:0x01000007))
                throw new IOException("安装包架构与当前 Mac 不匹配。");
            return new(stage,app,target,version);
        }
        catch { Directory.Delete(stage,true);throw; }
    }

    internal static void Start(PreparedMacUpdate prepared)
    {
        if(!Directory.Exists(prepared.Application))throw new IOException("已下载的更新已被移除，请重新下载。");
        string parent=Path.GetDirectoryName(prepared.Target)??throw new IOException("应用安装路径无效。");
        string probe=Path.Combine(parent,".island-write-"+Guid.NewGuid().ToString("N"));
        try { using(File.Create(probe)){} } catch(UnauthorizedAccessException){throw new IOException("没有替换应用的权限，请将 Island.app 安装到个人 Applications 文件夹后重试。");}
        finally { if(File.Exists(probe))File.Delete(probe); }
        var script=Path.Combine(prepared.Directory,"install.sh");
        File.WriteAllText(script,Script);
        var start=new ProcessStartInfo("/bin/sh"){UseShellExecute=false};
        foreach(string argument in new[]{script,Environment.ProcessId.ToString(),prepared.Application,prepared.Target,prepared.Directory})start.ArgumentList.Add(argument);
        using var process=Process.Start(start)??throw new IOException("无法启动更新安装程序。");
    }

    // Arguments, including paths containing spaces and shell syntax, are never interpolated into code.
    internal const string Script = """
        #!/bin/sh
        old_pid=$1
        source_app=$2
        target_app=$3
        stage=$4
        exec >> "$stage/install.log" 2>&1
        incoming="${target_app}.island-incoming-$$"
        backup="${target_app}.island-backup-$$"
        attempts=0
        while kill -0 "$old_pid" 2>/dev/null; do
            attempts=$((attempts+1))
            if [ "$attempts" -ge 300 ]; then echo '应用未退出，更新已取消。'; exit 1; fi
            sleep 0.2
        done
        if ! /usr/bin/ditto "$source_app" "$incoming"; then rm -rf "$incoming"; exit 1; fi
        if ! /usr/bin/codesign --verify --deep --strict "$incoming"; then rm -rf "$incoming"; exit 1; fi
        if ! mv "$target_app" "$backup"; then rm -rf "$incoming"; exit 1; fi
        if ! mv "$incoming" "$target_app"; then mv "$backup" "$target_app"; exit 1; fi
        if [ "${5:-launch}" = "verify-only" ]; then echo '校验安装完成（测试不启动应用）。'; exit 0; fi
        if ! /usr/bin/open -n -- "$target_app"; then
            mv "$target_app" "$stage/failed.app"
            mv "$backup" "$target_app"
            /usr/bin/open -n -- "$target_app"
            exit 1
        fi
        echo '更新完成。保留旧版备份：' "$backup"
        """;
}
