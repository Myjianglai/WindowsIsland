using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using Island.App.Providers;
using Island.Core.Providers;

namespace Island.App.UI;

internal static class BasicAuthenticationPage
{
    public static FrameworkElement Build()
    {
        var username = new TextBox();
        var password = new PasswordBox();
        var result = new TextBox
        {
            IsReadOnly = true, TextWrapping = TextWrapping.Wrap, MinHeight = 76, MaxHeight = 184,
            VerticalContentAlignment = VerticalAlignment.Top, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            FontFamily = new FontFamily("Consolas, Segoe UI")
        };
        var generate = DailyToolsPage.ToolButton("生成");
        generate.SetResourceReference(Control.ForegroundProperty, IslandTheme.Accent);
        generate.IsDefault = true;
        var copy = DailyToolsPage.ToolButton("复制结果");
        copy.IsEnabled = false;
        var clear = DailyToolsPage.ToolButton("清空");
        var status = ExpandedTabs.Label("", 12, IslandTheme.Muted);
        status.TextWrapping = TextWrapping.Wrap;
        AutomationProperties.SetLiveSetting(status, AutomationLiveSetting.Polite);

        void ClearResult()
        {
            result.Clear();
            copy.IsEnabled = false;
            status.Text = "";
        }

        void ClearForm()
        {
            username.Clear();
            password.Clear();
            ClearResult();
        }

        void Copy(string text)
        {
            try
            {
                var data = ClipboardFormats.Create(new ClipboardFormats.Payload(text));
                data.SetData("ExcludeClipboardContentFromMonitorProcessing", new MemoryStream(new byte[4]), false);
                Clipboard.SetDataObject(data, copy: true);
                status.Text = "已复制到剪贴板。";
            }
            catch (ExternalException)
            {
                status.Text = "剪贴板暂时被占用，请重试。";
            }
        }

        username.TextChanged += (_, _) => ClearResult();
        password.PasswordChanged += (_, _) => ClearResult();
        generate.Click += (_, _) =>
        {
            string user = username.Text;
            string secret = password.Password;
            if (user.Length == 0 || user.Contains(':') || HasControlCharacters(user))
            {
                status.Text = user.Length == 0 ? "请输入用户名。" : "用户名不能包含冒号或控制字符。";
                username.Focus();
                return;
            }
            if (HasControlCharacters(secret))
            {
                status.Text = "密码不能包含控制字符。";
                password.Focus();
                return;
            }
            result.Text = BasicAuthentication.Create(user, secret).ToString();
            copy.IsEnabled = true;
            status.Text = "";
        };
        copy.Click += (_, _) => Copy(result.Text);
        clear.Click += (_, _) => { ClearForm(); username.Focus(); };
        result.CommandBindings.Add(new CommandBinding(ApplicationCommands.Copy,
            (_, e) => { Copy(result.SelectedText); e.Handled = true; },
            (_, e) => { e.CanExecute = result.SelectionLength > 0; e.Handled = true; }));

        var note = ExpandedTabs.Label("在本机以 UTF-8 生成可解码的 Base64 凭据，结果请按密码保管。", 12, IslandTheme.Muted);
        note.TextWrapping = TextWrapping.Wrap;
        note.Margin = new Thickness(0, 0, 0, 12);
        var actions = new WrapPanel { Children = { generate, copy, clear } };
        var userField = ToolField("用户名", username);
        var passwordField = ToolField("密码", password);
        var inputs = new UniformGrid { Columns = 2, Children = { userField, passwordField } };
        inputs.SizeChanged += (_, e) =>
        {
            inputs.Columns = e.NewSize.Width >= 400 ? 2 : 1;
            userField.Margin = new Thickness(0, 0, inputs.Columns == 2 ? 12 : 0, 10);
        };
        var form = new StackPanel { Children = {
            inputs, ToolField("Authorization 请求头值", result), note, actions, status
        } };
        var card = new Border { Padding = new Thickness(14), BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(10), Child = form, VerticalAlignment = VerticalAlignment.Top };
        card.SetResourceReference(Border.BackgroundProperty, IslandTheme.MessagePanel);
        card.SetResourceReference(Border.BorderBrushProperty, IslandTheme.Edge);
        var layout = new Grid { Children = { card } };
        layout.ColumnDefinitions.Add(new ColumnDefinition { MaxWidth = 640 });
        var page = new ScrollViewer { Content = layout, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
        page.Unloaded += (_, _) => ClearForm();
        return page;
    }

    private static StackPanel ToolField(string label, Control input)
    {
        AutomationProperties.SetName(input, label);
        input.MinHeight = Math.Max(32, input.MinHeight);
        DailyToolsPage.StyleToolInput(input);
        var caption = ExpandedTabs.Label(label, 12, IslandTheme.Muted);
        caption.Margin = new Thickness(0, 0, 0, 4);
        return new StackPanel { Margin = new Thickness(0, 0, 0, 10), Children = { caption, input } };
    }

    private static bool HasControlCharacters(string text) =>
        text.AsSpan().IndexOfAnyInRange('\u0000', '\u001F') >= 0 || text.Contains('\u007F');
}
