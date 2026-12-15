using System;
using System.Runtime.InteropServices;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Threading;

namespace Island.App.UI;

internal static class JsonFormattingPage
{
    private static readonly JsonSerializerOptions PrettyPrint = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    public static FrameworkElement Build()
    {
        var codeFont = new FontFamily("Consolas, Microsoft YaHei UI");
        var editor = new TextBox
        {
            AcceptsReturn = true,
            TextWrapping = TextWrapping.Wrap,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            VerticalContentAlignment = VerticalAlignment.Top,
            FontFamily = codeFont
        };
        DailyToolsPage.StyleToolInput(editor);
        AutomationProperties.SetName(editor, "JSON 输入");

        var result = new TreeView { FontFamily = codeFont, Padding = new Thickness(5, 4, 4, 4), BorderThickness = new Thickness(0) };
        result.Resources.MergedDictionaries.Add(new ResourceDictionary
        {
            Source = new Uri("/Island;component/UI/JsonTree.xaml", UriKind.Relative)
        });
        result.ItemTemplate = (HierarchicalDataTemplate)result.Resources["JsonTreeNode"];
        result.ItemContainerStyle = (Style)result.Resources["JsonTreeItem"];
        result.SetResourceReference(Control.BackgroundProperty, IslandTheme.MessageCard);
        result.SetResourceReference(Control.ForegroundProperty, IslandTheme.Ink);
        VirtualizingPanel.SetIsVirtualizing(result, true);
        VirtualizingPanel.SetVirtualizationMode(result, VirtualizationMode.Recycling);
        ScrollViewer.SetCanContentScroll(result, true);
        AutomationProperties.SetName(result, "JSON 解析结果");
        result.AddHandler(TreeViewItem.ExpandedEvent, new RoutedEventHandler((_, e) =>
        {
            if (e.OriginalSource is TreeViewItem { Header: JsonTreeNode node }) node.LoadChildren();
        }));

        var parse = DailyToolsPage.ToolButton("解析");
        parse.SetResourceReference(Control.ForegroundProperty, IslandTheme.Accent);
        parse.IsEnabled = false;
        var copy = DailyToolsPage.ToolButton("复制格式化结果");
        copy.IsEnabled = false;
        var clear = DailyToolsPage.ToolButton("清空");
        clear.IsEnabled = false;
        var status = ExpandedTabs.Label("", 12, IslandTheme.Muted);
        status.VerticalAlignment = VerticalAlignment.Center;
        status.TextWrapping = TextWrapping.Wrap;
        AutomationProperties.SetLiveSetting(status, AutomationLiveSetting.Polite);

        var debounce = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(300) };
        JsonDocument? document = null;
        int revision = 0;

        void ShowStatus(string text, bool error = false)
        {
            status.Text = text;
            status.SetResourceReference(TextBlock.ForegroundProperty, error ? IslandTheme.Alert : IslandTheme.Muted);
        }

        void ClearResult()
        {
            result.ItemsSource = null;
            document?.Dispose();
            document = null;
            copy.IsEnabled = false;
        }

        async Task ParseInput()
        {
            debounce.Stop();
            string input = editor.Text;
            if (string.IsNullOrWhiteSpace(input)) return;
            int request = ++revision;
            var (next, error) = await Task.Run(() => ParseJson(input)).ConfigureAwait(false);
            try
            {
                await editor.Dispatcher.InvokeAsync(() =>
                {
                    if (request != revision) return;
                    if (error is not null)
                    {
                        string location = error.LineNumber is { } line && error.BytePositionInLine is { } position
                            ? $"第 {line + 1} 行，UTF-8 字节位置 {position + 1}"
                            : "请检查 JSON 语法";
                        ShowStatus($"JSON 解析失败。{location}。", error: true);
                        return;
                    }

                    ClearResult();
                    document = next;
                    next = null;
                    var root = new JsonTreeNode("", document!.RootElement) { IsExpanded = true };
                    root.LoadChildren();
                    result.ItemsSource = new[] { root };
                    copy.IsEnabled = true;
                    ShowStatus("");
                });
            }
            catch (TaskCanceledException) when (editor.Dispatcher.HasShutdownStarted) { }
            finally { next?.Dispose(); }
        }

        editor.TextChanged += (_, _) =>
        {
            revision++;
            debounce.Stop();
            ClearResult();
            parse.IsEnabled = !string.IsNullOrWhiteSpace(editor.Text);
            clear.IsEnabled = editor.Text.Length > 0;
            ShowStatus(parse.IsEnabled ? "正在解析…" : "");
            if (parse.IsEnabled) debounce.Start();
        };
        debounce.Tick += async (_, _) => await ParseInput();
        parse.Click += async (_, _) => await ParseInput();
        copy.Click += (_, _) =>
        {
            if (document is null) return;
            try
            {
                Clipboard.SetText(JsonSerializer.Serialize(document.RootElement, PrettyPrint));
                ShowStatus("已复制格式化结果。");
            }
            catch (ExternalException)
            {
                ShowStatus("剪贴板暂时被占用，请重试。", error: true);
            }
        };
        clear.Click += (_, _) => { editor.Clear(); editor.Focus(); };

        var lineNumbers = new JsonLineNumbers(editor);
        var inputBody = new DockPanel { ClipToBounds = true, Children = { lineNumbers, editor } };
        var inputPane = Pane("输入", inputBody);
        var resultPane = Pane("解析结果", result);
        var splitter = new GridSplitter
        {
            HorizontalAlignment = HorizontalAlignment.Stretch, VerticalAlignment = VerticalAlignment.Stretch,
            ResizeBehavior = GridResizeBehavior.PreviousAndNext, ShowsPreview = true
        };
        splitter.SetResourceReference(Control.BackgroundProperty, IslandTheme.Edge);
        AutomationProperties.SetName(splitter, "调整输入和结果区域大小");
        var panes = new Grid { Margin = new Thickness(0, 0, 0, 8), Children = { inputPane, splitter, resultPane } };
        for (int index = 0; index < 3; index++)
        {
            panes.ColumnDefinitions.Add(new ColumnDefinition());
            panes.RowDefinitions.Add(new RowDefinition());
        }
        bool? sideBySide = null;
        void ArrangePanes(bool horizontal)
        {
            if (sideBySide == horizontal) return;
            sideBySide = horizontal;
            panes.ColumnDefinitions[0].Width = horizontal ? Relative(55) : Relative(1);
            panes.ColumnDefinitions[1].Width = new GridLength(horizontal ? 6 : 0);
            panes.ColumnDefinitions[2].Width = horizontal ? Relative(45) : new GridLength(0);
            panes.RowDefinitions[0].Height = horizontal ? Relative(1) : Relative(44);
            panes.RowDefinitions[1].Height = new GridLength(horizontal ? 0 : 6);
            panes.RowDefinitions[2].Height = horizontal ? new GridLength(0) : Relative(56);
            Grid.SetColumn(splitter, horizontal ? 1 : 0);
            Grid.SetColumn(resultPane, horizontal ? 2 : 0);
            Grid.SetRow(splitter, horizontal ? 0 : 1);
            Grid.SetRow(resultPane, horizontal ? 0 : 2);
            splitter.ResizeDirection = horizontal ? GridResizeDirection.Columns : GridResizeDirection.Rows;
        }
        ArrangePanes(true);
        panes.SizeChanged += (_, e) => ArrangePanes(e.NewSize.Width >= 600);

        var toolbar = new WrapPanel { Children = { parse, copy, clear, status } };
        DockPanel.SetDock(toolbar, Dock.Bottom);
        var page = new DockPanel { Children = { toolbar, panes } };
        page.Unloaded += (_, _) =>
        {
            debounce.Stop();
            revision++;
            ClearResult();
        };
        return page;
    }

    private static GridLength Relative(double value) => new(value, GridUnitType.Star);

    private static (JsonDocument? Document, JsonException? Error) ParseJson(string input)
    {
        try { return (JsonDocument.Parse(input), null); }
        catch (JsonException error) { return (null, error); }
    }

    private static FrameworkElement Pane(string label, FrameworkElement control)
    {
        var heading = ExpandedTabs.Label(label, 13);
        heading.FontWeight = FontWeights.SemiBold;
        heading.Margin = new Thickness(8, 4, 8, 6);
        DockPanel.SetDock(heading, Dock.Top);
        var border = new Border
        {
            CornerRadius = new CornerRadius(7), BorderThickness = new Thickness(1),
            Child = new DockPanel { Children = { heading, control } }
        };
        border.SetResourceReference(Border.BackgroundProperty, IslandTheme.MessagePanel);
        border.SetResourceReference(Border.BorderBrushProperty, IslandTheme.Edge);
        return border;
    }
}
