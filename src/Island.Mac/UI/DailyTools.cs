using System.Text.Json;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Island.Core.Providers;

namespace Island.Mac;

internal sealed partial class IslandWindow
{
    private void ShowTools()
    {
        _body.Children.Clear();
        var body = new StackPanel { Spacing = 8 };
        body.Children.Add(ClaimEntry());

        var user = new TextBox { Watermark = "用户名" };
        var password = new TextBox { Watermark = "密码", PasswordChar = '●' };
        var result = new TextBox { IsReadOnly = true, TextWrapping = TextWrapping.Wrap };
        var input = new TextBox { Watermark = "输入 JSON", AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, Height = 260 };
        var parsed = new StackPanel();
        string output = "";
        Button Copy(Func<string> value) => ActionButton("复制结果", async () =>
        {
            if (Clipboard is { } clipboard && value().Length > 0)
            {
                await clipboard.SetTextAsync(value());
                _status.Text = "已复制";
            }
        });
        void Generate()
        {
            if (string.IsNullOrEmpty(user.Text) && string.IsNullOrEmpty(password.Text)) { result.Clear(); return; }
            result.Text = user.Text?.Contains(':') == true ? "" : BasicAuthentication.Create(user.Text ?? "", password.Text ?? "").ToString();
            _status.Text = result.Text == "" ? "用户名不能包含冒号" : "";
        }
        user.TextChanged += (_, _) => Generate();
        password.TextChanged += (_, _) => Generate();
        void Basic()
        {
            body.Children.Clear();
            body.Children.Add(user);
            body.Children.Add(password);
            body.Children.Add(result);
            body.Children.Add(Row(Copy(() => result.Text ?? ""), Flat("清空", () => { user.Clear(); password.Clear(); result.Clear(); })));
        }
        Control Node(JsonElement value, string name, int depth)
        {
            if (value.ValueKind is not (JsonValueKind.Object or JsonValueKind.Array))
                return Text(name + value.GetRawText());
            var children = new StackPanel { Margin = new Avalonia.Thickness(12, 0, 0, 0) };
            bool array = value.ValueKind == JsonValueKind.Array;
            int count = array ? value.GetArrayLength() : value.EnumerateObject().Count();
            var group = new Expander { Header = name + (array ? "[ ]" : "{ }") + $"  {count} 项", Content = children };
            group.Expanding += (_, _) =>
            {
                if (children.Children.Count != 0) return;
                int index = 0;
                if (array) foreach (var child in value.EnumerateArray()) children.Children.Add(Node(child, $"{index++}  ", depth + 1));
                else foreach (var child in value.EnumerateObject()) children.Children.Add(Node(child.Value, child.Name + "  ", depth + 1));
            };
            group.IsExpanded = depth == 0;
            return group;
        }
        void Parse(bool pretty)
        {
            output = "";
            parsed.Children.Clear();
            if (string.IsNullOrWhiteSpace(input.Text)) return;
            try
            {
                using var doc = JsonDocument.Parse(input.Text);
                output = JsonSerializer.Serialize(doc.RootElement, new JsonSerializerOptions { WriteIndented = pretty,
                    Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping });
                parsed.Children.Add(Node(doc.RootElement.Clone(), "", 0));
            }
            catch (JsonException error) { parsed.Children.Add(Text($"第 {error.LineNumber + 1} 行，第 {error.BytePositionInLine + 1} 字节格式错误")); }
        }
        bool prettyOutput = true;
        input.TextChanged += (_, _) => Parse(prettyOutput);
        void Format(bool pretty) { prettyOutput = pretty; Parse(pretty); if (output.Length > 0) input.Text = output; }
        void Json()
        {
            body.Children.Clear();
            body.Children.Add(Row(Flat("格式化", () => Format(true)), Flat("压缩", () => Format(false)), Copy(() => output), Flat("清空", input.Clear)));
            var columns = new Grid { ColumnDefinitions = new ColumnDefinitions("*,12,*") };
            columns.Children.Add(input);
            var tree = new ScrollViewer { Content = parsed, Height = 260 };
            Grid.SetColumn(tree, 2);
            columns.Children.Add(tree);
            body.Children.Add(columns);
        }
        _body.Children.Add(Row(Flat("Basic 认证", Basic), Flat("JSON 格式化", Json)));
        _body.Children.Add(body);
        Basic();
    }
}
