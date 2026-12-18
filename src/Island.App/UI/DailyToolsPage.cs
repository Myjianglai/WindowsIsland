using System;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Shapes;

namespace Island.App.UI;

internal sealed class DailyToolsPage : DockPanel
{
    private readonly Border _content = new();
    private readonly WrapPanel _catalog = new();
    private readonly TextBlock _heading = ExpandedTabs.Label("日常工具", 18);
    private readonly Button _back = ExpandedTabs.MakeButton("全部工具");

    public bool HoldsKeyboard { get; private set; }
    public event Action<bool>? EditingChanged;

    public DailyToolsPage()
    {
        _heading.FontWeight = FontWeights.SemiBold;
        _heading.VerticalAlignment = VerticalAlignment.Center;
        _back.Focusable = true;
        _back.Margin = new Thickness(0, 0, 10, 0);
        _back.Click += (_, _) => ShowCatalog();
        var header = new DockPanel { Margin = new Thickness(2, 2, 0, 12), Children = { _back, _heading } };
        SetDock(header, Dock.Top);
        Children.Add(header);
        Children.Add(_content);

        AddTool("AI 报销", "扫描邮箱、上传凭证并提交报销",
            PanelIcons.Reimbursement(), Reimbursement.OpenFromSummary);
        AddPageTool("Basic 认证生成器", "生成 HTTP Authorization 请求头值",
            PanelIcons.AuthenticationKey(), BasicAuthenticationPage.Build);
        AddPageTool("JSON 格式化", "缩进排版并检查 JSON 语法",
            PanelIcons.JsonBrackets(), JsonFormattingPage.Build);
        PreviewMouseDown += (_, _) =>
        {
            if (ReferenceEquals(_content.Child, _catalog) || HoldsKeyboard) return;
            HoldsKeyboard = true;
            EditingChanged?.Invoke(true);
        };
        Unloaded += (_, _) => ShowCatalog();
        ShowCatalog();
    }

    private void AddPageTool(string name, string description, Path icon, Func<FrameworkElement> build)
    {
        AddTool(name, description, icon, () =>
        {
            _heading.Text = name;
            _back.Visibility = Visibility.Visible;
            _content.Child = build();
        });
    }

    private void AddTool(string name, string description, Path icon, Action open)
    {
        icon.Width = icon.Height = 20;
        icon.SetResourceReference(Shape.StrokeProperty, IslandTheme.Accent);
        var badge = new Border
        {
            Width = 36, Height = 36, CornerRadius = new CornerRadius(8), Child = icon,
            Margin = new Thickness(0, 0, 12, 0), VerticalAlignment = VerticalAlignment.Center
        };
        badge.SetResourceReference(Border.BackgroundProperty, IslandTheme.MessageCard);
        var title = ExpandedTabs.Label(name, 14);
        title.FontWeight = FontWeights.SemiBold;
        var subtitle = ExpandedTabs.Label(description, 12, IslandTheme.Muted);
        subtitle.Margin = new Thickness(0, 3, 0, 0);
        subtitle.TextWrapping = TextWrapping.Wrap;
        var tile = ExpandedTabs.MakeButton("");
        tile.Focusable = true;
        tile.HorizontalContentAlignment = HorizontalAlignment.Stretch;
        tile.Padding = new Thickness(12);
        tile.MinHeight = 68;
        tile.Margin = new Thickness(0, 0, 10, 10);
        tile.Width = 288;
        tile.Content = new DockPanel { Children = { badge, new StackPanel { Children = { title, subtitle } } } };
        AutomationProperties.SetName(tile, name);
        _catalog.SizeChanged += (_, e) => tile.Width = Math.Clamp(e.NewSize.Width - 10, 0, 288);
        tile.Click += (_, _) => open();
        _catalog.Children.Add(tile);
    }

    public void ReleaseKeyboard()
    {
        if (!HoldsKeyboard) return;
        HoldsKeyboard = false;
        EditingChanged?.Invoke(false);
    }

    internal static Button ToolButton(string text)
    {
        var button = ExpandedTabs.MakeButton(text);
        button.Focusable = true;
        button.MinHeight = 30;
        button.Margin = new Thickness(0, 0, 8, 5);
        return button;
    }

    internal static void StyleToolInput(Control input)
    {
        input.Padding = new Thickness(8, 5, 8, 5);
        input.SetResourceReference(Control.ForegroundProperty, IslandTheme.Ink);
        input.SetResourceReference(Control.BackgroundProperty, IslandTheme.MessageCard);
        input.SetResourceReference(Control.BorderBrushProperty, IslandTheme.Edge);
    }

    private void ShowCatalog()
    {
        ReleaseKeyboard();
        _heading.Text = "日常工具";
        _back.Visibility = Visibility.Collapsed;
        _content.Child = _catalog;
    }
}
