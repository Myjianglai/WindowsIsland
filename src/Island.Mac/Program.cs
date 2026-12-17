using Avalonia;
#if DEBUG
using Avalonia.Headless;
#endif
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Platform;
using Avalonia.Styling;
using Avalonia.Themes.Fluent;

namespace Island.Mac;

internal static class Program
{
    [STAThread]
    public static void Main(string[] args)
    {
        if (args is ["--agent-hook", var source])
        {
            AgentHooks.Receive(source);
            return;
        }
        #if DEBUG
        if (args is ["--ui-smoke" or "--position-smoke", var output])
            Environment.SetEnvironmentVariable("ISLAND_DATA_DIRECTORY", Path.Combine(Path.GetFullPath(output), "data"));
        #endif
        bool smokeRun = false;
#if DEBUG
        smokeRun = args is ["--ui-smoke" or "--position-smoke", _];
#endif
        using var instance = smokeRun ? null : new Mutex(false, "IslandMac-" + Environment.UserName, out _);
        if (instance is not null && !instance.WaitOne(0)) return;
        var builder = AppBuilder.Configure<IslandApplication>();
#if DEBUG
        if (args is ["--ui-smoke", _])
            builder.UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false }).UseSkia();
        else
#endif
            builder.UsePlatformDetect();
        builder.LogToTrace().StartWithClassicDesktopLifetime(args);
    }
}

internal sealed class IslandApplication : Application
{
    public override void Initialize()
    {
        Styles.Add(new FluentTheme());
        Styles.Add(new Avalonia.Markup.Xaml.Styling.StyleInclude(new Uri("avares://IslandMac/"))
        { Source = new Uri("avares://IslandMac/UI/IslandStyles.axaml") });
        RequestedThemeVariant = ThemeVariant.Dark;
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var arguments = Environment.GetCommandLineArgs();
            int smokeIndex = -1;
            int positionIndex = -1;
#if DEBUG
            smokeIndex = Array.IndexOf(arguments, "--ui-smoke");
            positionIndex = Array.IndexOf(arguments, "--position-smoke");
#endif
            var window = new IslandWindow(smokeIndex >= 0||positionIndex>=0);
#if DEBUG
            if(positionIndex>=0)
                window.Opened+=async(_,_)=>
                {
                    try{await window.CheckNativePlacement();desktop.Shutdown(0);}
                    catch(Exception error){Console.Error.WriteLine(error);desktop.Shutdown(1);}
                };
#endif
            if (smokeIndex >= 0 && smokeIndex + 1 < arguments.Length)
                window.Opened += async (_, _) =>
                {
                    try { await window.CapturePreviews(Path.GetFullPath(arguments[smokeIndex + 1])); desktop.Shutdown(0); }
                    catch (Exception ex) { Console.Error.WriteLine(ex); desktop.Shutdown(1); }
                };
            int pageIndex = Array.IndexOf(arguments, "--page");
            if (pageIndex >= 0 && pageIndex + 1 < arguments.Length)
                window.Opened += (_, _) => window.Reveal(arguments[pageIndex + 1]);
            desktop.MainWindow = window;
            using var iconStream = AssetLoader.Open(new Uri("avares://IslandMac/Island.png"));
            var icon = new WindowIcon(iconStream);
            window.Icon = icon;
            var menu = new NativeMenu();
            var show = new NativeMenuItem("显示灵动岛");
            show.Click += (_, _) => window.Reveal();
            var settings = new NativeMenuItem("设置");
            settings.Click += (_, _) => window.Reveal("设置");
            var updates = new NativeMenuItem("版本与更新");
            updates.Click += (_, _) => window.OpenUpdateSettings();
            if (smokeIndex < 0 && positionIndex < 0)
                window.Opened += (_, _) =>
                {
                    _ = window.WatchMacUpdates(version => updates.Header = $"版本与更新 · v{version} 可用");
                };
            var quit = new NativeMenuItem("退出");
            quit.Click += (_, _) => desktop.Shutdown();
            menu.Items.Add(show);
            menu.Items.Add(settings);
            menu.Items.Add(updates);
            menu.Items.Add(quit);
            TrayIcon.SetIcons(this, new TrayIcons { new TrayIcon { Icon = icon, ToolTipText = "灵动岛", Menu = menu } });
        }
        base.OnFrameworkInitializationCompleted();
    }
}
