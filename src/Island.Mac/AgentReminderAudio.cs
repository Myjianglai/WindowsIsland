using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Diagnostics;
using Island.App.Persistence;
using Island.Core.Events;

namespace Island.Mac;

internal static class AgentReminderAudio
{
    private static Process? _player;
    private static readonly string Root = Path.Combine(LocalDataStore.DirectoryPath, "agent-reminder-sounds");
    private static readonly Dictionary<AgentNoticeKind, string> Files = new()
    {
        [AgentNoticeKind.Approval] = "approval", [AgentNoticeKind.Question] = "question", [AgentNoticeKind.YourTurn] = "question",
        [AgentNoticeKind.Done] = "complete", [AgentNoticeKind.Error] = "error", [AgentNoticeKind.Started] = "start",
        [AgentNoticeKind.Ack] = "ack", [AgentNoticeKind.Compact] = "compact", [AgentNoticeKind.Idle] = "idle",
        [AgentNoticeKind.QuotaLow] = "quotaLow", [AgentNoticeKind.QuotaReset] = "quotaReset"
    };
    private static readonly string[] Formats = [".wav", ".mp3", ".m4a"];

    public static string[] Packs() => Directory.Exists(Root)
        ? Directory.EnumerateDirectories(Root).Select(Path.GetFileName).OfType<string>()
            .Where(name => !name.StartsWith('.')).Order(StringComparer.CurrentCultureIgnoreCase).ToArray() : [];

    public static string Import(string path)
    {
        using var zip = ZipFile.OpenRead(path);
        var selected = zip.Entries.Where(entry => Allowed(entry.Name) && entry.Length is > 0 and <= 4_194_304)
            .DistinctBy(entry => entry.Name, StringComparer.OrdinalIgnoreCase).ToArray();
        var clips = selected.Select(entry =>
        {
            using var source = entry.Open();
            var bytes = new byte[checked((int)entry.Length)];
            source.ReadExactly(bytes);
            return (entry.Name, bytes);
        }).ToArray();
        return SavePack(Path.GetFileNameWithoutExtension(path), clips);
    }

    public static string ImportFolder(string path)
    {
        var folder = new DirectoryInfo(path);
        var clips = folder.EnumerateFiles().Where(file => Allowed(file.Name) && file.Length is > 0 and <= 4_194_304)
            .Select(file => (file.Name, File.ReadAllBytes(file.FullName))).ToArray();
        return SavePack(folder.Name, clips);
    }

    private static bool Allowed(string name) => Formats.Contains(Path.GetExtension(name), StringComparer.OrdinalIgnoreCase) &&
        Files.Values.Contains(Path.GetFileNameWithoutExtension(name), StringComparer.OrdinalIgnoreCase);

    private static string SavePack(string name, (string File, byte[] Bytes)[] clips)
    {
        name = name.Trim().Trim('.');
        if (name.Length is 0 or > 80 || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || clips.Length == 0)
            throw new InvalidDataException("声音包名称或音频无效");
        Directory.CreateDirectory(Root);
        string pack = name;
        for (int suffix = 2; Directory.Exists(Path.Combine(Root, pack)); suffix++) pack = $"{name} ({suffix})";
        string directory = Path.Combine(Root, pack);
        Directory.CreateDirectory(directory);
        foreach (var (file, bytes) in clips) LocalDataStore.WriteAtomic(Path.Combine(directory, file), bytes);
        return pack;
    }

    public static void OpenPack(string name)
    {
        Directory.CreateDirectory(Root);
        string folder = Packs().Contains(name) ? Path.Combine(Root, name) : Root;
        using var opened = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(folder) { UseShellExecute = true });
    }

    public static void RemovePack(string name)
    {
        if (!Packs().Contains(name)) return;
        var folder = new DirectoryInfo(Path.Combine(Root, name));
        if (folder.Attributes.HasFlag(FileAttributes.ReparsePoint)) return;
        if(_player is {HasExited:false})_player.Kill();
        foreach (var file in folder.EnumerateFiles().Where(file => Allowed(file.Name))) file.Delete();
        if (!folder.EnumerateFileSystemInfos().Any()) folder.Delete();
    }

    public static void Play(AgentNoticeKind kind, bool preview = false, bool foreground = false)
    {
        var options = AgentReminders.Options.Audio;
        if (!preview && (!options.Enabled || !AgentReminders.Rule(kind).Sound ||
            options.QuietInForeground && foreground || AgentReminders.InQuietHours(options, DateTimeOffset.Now))) return;
        if (!Files.TryGetValue(kind, out string? key)) return;
        try
        {
            string? audio = string.IsNullOrEmpty(options.Pack) ? null : Packs()
                .Where(name => name == options.Pack).SelectMany(name => Formats.Select(format => Path.Combine(Root, name, key + format)))
                .FirstOrDefault(File.Exists);
            if (audio is null)
            {
                audio = Path.Combine(Root, key + ".wav");
                if (!File.Exists(audio)) LocalDataStore.WriteAtomic(audio, BuiltInTone(kind));
            }
            if(_player is {HasExited:false})_player.Kill();
            _player?.Dispose();
            var start=new ProcessStartInfo("/usr/bin/afplay"){UseShellExecute=false};
            start.ArgumentList.Add("-v");start.ArgumentList.Add((Math.Clamp(options.Volume,0,100)/100d).ToString(System.Globalization.CultureInfo.InvariantCulture));
            start.ArgumentList.Add(audio);
            _player=Process.Start(start);

        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidOperationException or System.ComponentModel.Win32Exception)
        { System.Diagnostics.Trace.TraceWarning("Agent reminder audio failed ({0}).", error.GetType().Name); }
    }

    private static byte[] BuiltInTone(AgentNoticeKind kind)
    {
        int[] notes = kind switch
        {
            AgentNoticeKind.Approval => [660, 880, 660], AgentNoticeKind.Question or AgentNoticeKind.YourTurn => [660, 880],
            AgentNoticeKind.Done or AgentNoticeKind.QuotaReset => [523, 659, 784],
            AgentNoticeKind.Error => [480, 360], AgentNoticeKind.QuotaLow => [620, 500],
            AgentNoticeKind.Started => [392, 523], AgentNoticeKind.Ack => [700],
            AgentNoticeKind.Compact => [470, 470], _ => [440, 550]
        };
        const int rate = 16000, duration = 1500;
        int size = notes.Length * duration * 2;
        using var buffer = new MemoryStream();
        using var writer = new BinaryWriter(buffer);
        writer.Write("RIFF"u8); writer.Write(size + 36); writer.Write("WAVEfmt "u8);
        writer.Write(16); writer.Write((short)1); writer.Write((short)1);
        writer.Write(rate); writer.Write(rate * 2); writer.Write((short)2); writer.Write((short)16);
        writer.Write("data"u8); writer.Write(size);
        foreach (int frequency in notes)
            for (int i = 0; i < duration; i++)
            {
                double envelope = Math.Min(1, i / 110d) * Math.Max(0, 1 - i / (double)duration);
                writer.Write((short)(9500 * envelope * Math.Sin(2 * Math.PI * frequency * i / rate)));
            }
        return buffer.ToArray();
    }
}
