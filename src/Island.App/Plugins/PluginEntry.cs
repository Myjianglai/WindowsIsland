using System;
using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Jint;

namespace Island.App;

internal record PluginView(string Compact, string Title, string Metric, string[] Lines);
internal record RenderInput(string Script, string Choice, JsonElement Data,
    System.Collections.Generic.Dictionary<string,string>? Options = null);

internal static class PluginEntry
{
    [STAThread]
    public static void Main(string[] args)
    {
        if (args is not ["--island-render"])
        {
            App.Main();
            return;
        }
        try
        {
            using var input = Console.OpenStandardInput();
            var request = JsonSerializer.Deserialize<RenderInput>(input)!;
            using var engine = new Engine(options => options
                .LimitMemory(16_000_000).TimeoutInterval(TimeSpan.FromSeconds(2))
                .MaxStatements(50000).LimitRecursion(48));
            // Only JSON crosses this boundary. No CLR objects, network or file bindings.
            engine.SetValue("payload", JsonSerializer.Serialize(new { choice = request.Choice, data = request.Data, options = request.Options }));
            var json = engine.Execute(request.Script)
                .Evaluate("JSON.stringify(render(JSON.parse(payload)))").AsString();
            if (json.Length > 4096) throw new InvalidDataException();
            var view = JsonSerializer.Deserialize<PluginView>(json, JsonSerializerOptions.Web)!;
            Check(view.Compact, 16);
            Check(view.Title, 60);
            Check(view.Metric, 48);
            if (view.Lines is not { Length: <= 8 }) throw new InvalidDataException();
            foreach (var line in view.Lines) Check(line, 140);
            using var output = Console.OpenStandardOutput();
            JsonSerializer.Serialize(output, view);
        }
        catch { Environment.ExitCode = 1; }
    }

    private static void Check(string value, int max)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Length > max || System.Linq.Enumerable.Any(value, char.IsControl))
            throw new InvalidDataException();
    }

    internal static async Task<PluginView> Render(string executable, RenderInput input, CancellationToken token, Action<int>? started = null)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(token);
        limit.CancelAfter(TimeSpan.FromSeconds(8));
        using var process = Process.Start(new ProcessStartInfo(executable, "--island-render")
        {
            UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardInput = true, RedirectStandardOutput = true
        })!;
        started?.Invoke(process.Id);
        using var stop = limit.Token.Register(() =>
        {
            try { if (!process.HasExited) process.Kill(); }
            catch (InvalidOperationException) { }
            catch (System.ComponentModel.Win32Exception) { }
        });
        try
        {
            await JsonSerializer.SerializeAsync(process.StandardInput.BaseStream, input, cancellationToken: limit.Token);
            process.StandardInput.Close();
            var result = await JsonSerializer.DeserializeAsync<PluginView>(process.StandardOutput.BaseStream,
                cancellationToken: limit.Token);
            await process.WaitForExitAsync(limit.Token);
            return result ?? throw new InvalidDataException();
        }
        catch (Exception) when (!token.IsCancellationRequested)
        {
            throw new InvalidDataException("插件渲染失败或超时，请检查脚本与数据格式。");
        }
    }
}
