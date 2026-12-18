using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Island.App.Persistence;

namespace Island.App.UI;

internal sealed record QuotaBrand(string Id, string Title)
{
    public QuotaService Service => Enum.TryParse<QuotaService>(Id, out var service) ? service : QuotaService.Custom;
    public ImageSource Logo => (ImageSource)(Icons[Id == "TraeCN" ? "Trae" : Id] ?? Icons["Custom"]);
    public override string ToString() => Title;
    internal static readonly QuotaBrand[] All = AgentInventory.Tools
        .Select(t => new QuotaBrand(t.Id, t.Id == "DeepSeek" ? "DeepSeek" : t.Name))
        .Concat(new[] { "Gemini", "ChatGPT", "Windsurf", "Cline", "OpenRouter", "MiniMax", "Doubao", "Perplexity", "Mistral", "HuggingFace", "GLM" }
            .Select(id => new QuotaBrand(id, id == "Doubao" ? "豆包" : id)))
        .DistinctBy(item => item.Id).Append(new("Custom", "其他 · 自定义 Agent")).ToArray();

    private static readonly ResourceDictionary Icons = new() { Source = new Uri("/Island;component/UI/QuotaBrands.xaml", UriKind.Relative) };
    internal static FrameworkElement Icon(string id, double size)
    {
        var key = id switch { "TraeCN" => "Trae", "Claude Code" => "Claude", _ => id };
        var image = new Image { Source = (ImageSource)(Icons[key] ?? Icons["Custom"]), Stretch = Stretch.Uniform };
        return new Border { Width = size, Height = size, Background = SettingsRows.Brush("#F3F5FA"),
            Padding = new Thickness(size * .11), CornerRadius = new CornerRadius(size * .25), Child = image,
            VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0) };
    }
}
