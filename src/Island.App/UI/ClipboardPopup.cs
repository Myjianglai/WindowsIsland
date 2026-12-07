using System;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Island.App.Persistence;

namespace Island.App.UI;

internal sealed class ClipboardPopup : Window
{
    private const int PanelHeight = 176;
    private IntPtr _pasteTarget;
    private bool _keepOpen;
    private bool _closing;

    public ClipboardHistoryView History { get; }

    public ClipboardPopup(IntPtr pasteTarget, IslandPreferences preferences)
    {
        _pasteTarget = pasteTarget;
        Title = "Island 剪贴板";
        Width = 432;
        MaxHeight = SystemParameters.WorkArea.Height;
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        Topmost = true;
        UseLayoutRounding = true;
        FontFamily = new FontFamily("Segoe UI, Microsoft YaHei UI");
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Resources.MergedDictionaries.Add(new ResourceDictionary
        {
            Source = new Uri("/Island;component/UI/IslandChrome.xaml", UriKind.Relative)
        });
        IslandTheme.Apply(Resources, preferences);

        History = new ClipboardHistoryView(limitVisibleRows: true) { AfterChoose = PasteAsync };
        var content = new DockPanel();
        var titleBar = CreateTitleBar();
        DockPanel.SetDock(titleBar, Dock.Top);
        content.Children.Add(titleBar);
        content.Children.Add(History);

        var frame = new Border
        {
            CornerRadius = new CornerRadius(16), BorderThickness = new Thickness(1),
            Padding = new Thickness(12, 8, 12, 0), Child = content
        };
        frame.SetResourceReference(Border.BackgroundProperty, IslandTheme.BackgroundColor);
        frame.SetResourceReference(Border.BorderBrushProperty, IslandTheme.Edge);
        Content = frame;

        RefreshOptions();
        Loaded += (_, _) =>
        {
            if (ClipboardSettings.Options.NearCursor) ClipboardPaste.OpenNearPointer(this);
            History.FocusSearch();
        };
        Closing += (_, _) => _closing = true;
        Deactivated += (_, _) =>
        {
            // WPF can raise Deactivated from inside Close. Let that message finish first.
            Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() =>
            {
                if (!_closing && IsVisible && !IsActive && !_keepOpen && !History.IsChoosing) Close();
            }));
        };
    }

    public void RefreshOptions()
    {
        Height = PanelHeight + ClipboardSettings.Options.Visible * ClipboardHistoryView.PopupRowHeight;
        History.Render();
    }

    public void Reopen(IntPtr pasteTarget)
    {
        if (!IsActive) _pasteTarget = pasteTarget;
        Activate();
        History.FocusSearch();
    }

    private DockPanel CreateTitleBar()
    {
        var bar = new DockPanel { Height = 36, Margin = new Thickness(0, 0, 0, 7), Background = Brushes.Transparent };
        var ink = (Brush)Resources[IslandTheme.Muted];
        var accent = (Brush)Resources[IslandTheme.Accent];
        var close = ClipboardHistoryView.IconButton("x", "关闭剪贴板", ink);
        close.Click += (_, _) => Close();
        var pin = ClipboardHistoryView.IconButton("pin", "保持窗口打开", ink);
        pin.Click += (_, _) =>
        {
            _keepOpen = !_keepOpen;
            string label = _keepOpen ? "取消保持窗口打开" : "保持窗口打开";
            pin.ToolTip = label;
            AutomationProperties.SetName(pin, label);
            if (_keepOpen) pin.SetResourceReference(Control.BackgroundProperty, IslandTheme.Tile);
            else pin.ClearValue(Control.BackgroundProperty);
            pin.Content = SettingsIcons.Create(_keepOpen ? "pin-off" : "pin", _keepOpen ? accent : ink, size: 15);
        };
        DockPanel.SetDock(close, Dock.Right);
        DockPanel.SetDock(pin, Dock.Right);
        bar.Children.Add(close);
        bar.Children.Add(pin);

        var symbol = SettingsIcons.Create("clipboard-list", ink);
        symbol.Margin = new Thickness(4, 0, 9, 0);
        DockPanel.SetDock(symbol, Dock.Left);
        bar.Children.Add(symbol);
        var title = ExpandedTabs.Label("剪贴板历史", 16);
        title.FontWeight = FontWeights.SemiBold;
        title.VerticalAlignment = VerticalAlignment.Center;
        bar.Children.Add(title);
        bar.MouseLeftButtonDown += (_, e) =>
        {
            if (e.ButtonState == MouseButtonState.Pressed) DragMove();
        };
        return bar;
    }

    private async Task<bool> PasteAsync()
    {
        if (!IsActive) return false;
        bool autoPaste = ClipboardSettings.Options.AutoPaste;
        bool restored = await ClipboardPaste.ReturnAndPasteAsync(_pasteTarget, autoPaste);
        if (IsVisible && (restored || !autoPaste)) Close();
        return restored || !autoPaste;
    }
}
