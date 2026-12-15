using System;
using System.Collections.ObjectModel;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace Island.App.UI;

internal sealed class JsonTreeNode
{
    private static readonly JsonSerializerOptions StringDisplay = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
    private static readonly JsonTreeNode Placeholder = new();
    private readonly JsonElement _value;
    private bool _needsChildren;

    private JsonTreeNode() { }

    public JsonTreeNode(string prefix, JsonElement value)
    {
        Prefix = prefix;
        _value = value;
        Kind = value.ValueKind;
        int count = Kind switch
        {
            JsonValueKind.Object => value.GetPropertyCount(),
            JsonValueKind.Array => value.GetArrayLength(),
            _ => -1
        };
        Preview = Kind switch
        {
            JsonValueKind.Object => count > 0 ? "{ … }" : "{}",
            JsonValueKind.Array => count > 0 ? "[ … ]" : "[]",
            _ => Shorten(value.GetRawText())
        };
        Count = count < 0 ? "" : $"  {count} 项";
        _needsChildren = count > 0;
        if (_needsChildren) Children.Add(Placeholder);
    }

    public string Prefix { get; } = "";
    public string Preview { get; } = "";
    public string Count { get; } = "";
    public JsonValueKind Kind { get; }
    public bool IsExpanded { get; set; }
    public ObservableCollection<JsonTreeNode> Children { get; } = [];

    public void LoadChildren()
    {
        if (!_needsChildren) return;
        _needsChildren = false;
        Children.Clear();
        if (Kind == JsonValueKind.Object)
        {
            foreach (var property in _value.EnumerateObject())
                Children.Add(new JsonTreeNode(PropertyLabel(property), property.Value));
        }
        else
        {
            int index = 0;
            foreach (var child in _value.EnumerateArray())
                Children.Add(new JsonTreeNode($"[{index++}]  ", child));
        }
    }

    private static string PropertyLabel(JsonProperty property)
    {
        try { return Shorten(JsonSerializer.Serialize(property.Name, StringDisplay)) + ": "; }
        catch (InvalidOperationException) { return "无效 Unicode 键: "; }
    }

    private static string Shorten(string text) => text.Length <= 240 ? text : text[..240] + "…";
}
