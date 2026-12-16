using System.Text.Json;
using System.Text.RegularExpressions;

namespace Island.Core;

public sealed record IslandPalette(string Background, string Text, string Task, string Pulse, string Accent,
    bool AutoText = true, string AccentMode = "自选", int Brightness = 100)
{
    public string Ink => AutoText ? ContrastText(Background) : Text;
    public static bool Valid(string? value) => value is { Length: 7 } && Regex.IsMatch(value, "^#[a-fA-F0-9]{6}$");
    static double Luminance(string hex)
    {
        double Channel(int i)
        {
            double c = Convert.ToInt32(hex.Substring(i, 2), 16) / 255d;
            return c <= .04045 ? c / 12.92 : Math.Pow((c + .055) / 1.055, 2.4);
        }
        return .2126 * Channel(1) + .7152 * Channel(3) + .0722 * Channel(5);
    }
    public static string ContrastText(string hex) => Luminance(hex) > .18 ? "#15171C" : "#F6F7FA";
    public double Contrast => (Math.Max(Luminance(Background), Luminance(Ink)) + .05) /
                              (Math.Min(Luminance(Background), Luminance(Ink)) + .05);
    public string Glow
    {
        get
        {
            string Scale(int i) => Math.Clamp((int)Math.Round(Convert.ToInt32(Pulse.Substring(i, 2), 16) * Brightness / 100d), 0, 255).ToString("X2");
            return "#" + Scale(1) + Scale(3) + Scale(5);
        }
    }
    public bool IsValid() => new[] { Background, Text, Task, Pulse, Accent }.All(Valid) && Brightness is >= 50 and <= 160;
}

public sealed record IslandDesign
{
    public string Name { get; init; } = "曜石默认";
    public string Mode { get; init; } = "深色";
    public IslandPalette Dark { get; init; } = new("#101115", "#F6F7FA", "#F6F7FA", "#6FE4C5", "#75CEF3");
    public IslandPalette Light { get; init; } = new("#F4F7FB", "#15171C", "#192732", "#158865", "#246582");
    public string Font { get; init; } = "系统";
    public string Material { get; init; } = "纯色";
    public int WholeOpacity { get; init; } = 100;
    public int Opacity { get; init; } = 100;
    public int Radius { get; init; } = 23;
    public int CompactRadius { get; init; } = 18;
    public bool DarkCompact { get; init; }
    public bool DarkPanel { get; init; }
    public bool DarkWindows { get; init; }
    public bool Dim { get; init; }
    public int DimSeconds { get; init; } = 15;
    public int DimOpacity { get; init; } = 45;
    public int Glass { get; init; } = 45;
    public int Saturation { get; init; } = 100;
    public int Blur { get; init; } = 18;
    public int Noise { get; init; } = 3;
    public string Backdrop { get; init; } = "无";
    public string Tint { get; init; } = "底色";
    public string TintColor { get; init; } = "#70B8E4";
    public int TintAmount { get; init; } = 20;
    public int Flow { get; init; } = 50;
    public int Morph { get; init; } = 30;
    public int Blob { get; init; } = 100;
    public string Animate { get; init; } = "始终";
    public bool Rim { get; init; } = true;
    public int RimWidth { get; init; } = 1;
    public bool Sheen { get; init; } = true;
    public bool Specular { get; init; } = true;
    public bool Guard { get; init; } = true;
    public bool IsLight(bool systemLight, string surface) => (Mode == "浅色" || Mode == "跟随系统" && systemLight)
        && !(surface switch { "compact" => DarkCompact, "panel" => DarkPanel, "window" => DarkWindows, _ => false });
    public IslandPalette Palette(bool light) => light ? Light : Dark;
    public IslandDesign SetPalette(bool light, IslandPalette value) => light ? this with { Light = value } : this with { Dark = value };
    public IslandDesign Validate()
    {
        if (Dark?.IsValid() != true || Light?.IsValid() != true || !IslandPalette.Valid(TintColor) ||
            WholeOpacity is < 10 or > 100 || DimSeconds is < 1 or > 120 || Noise is < 0 or > 40 ||
            TintAmount is < 0 or > 100 || Blur is < 0 or > 60 || Saturation is < 0 or > 200 ||
            Radius is < 0 or > 48 || CompactRadius is < 0 or > 40 || Opacity is < 10 or > 100 ||
            !Materials.Contains(Material) || !Modes.Contains(Mode) || !Fonts.Contains(Font) || Glass is < 0 or > 100 ||
            RimWidth is < 0 or > 6 || DimOpacity is < 5 or > 100 || Flow is < 0 or > 100 || Blob is < 20 or > 250 ||
            Name is not { Length: > 0 and <= 40 }) throw new ArgumentException("主题文件内容不正确");
        return this;
    }
    public static readonly string[] Modes = ["深色", "浅色", "跟随系统"];
    public static readonly string[] Materials = ["纯色", "清透", "染色", "流光", "磨砂", "云母"];
    public static readonly string[] Fonts = ["系统", "圆体", "衬线", "等宽", "像素"];
    private static IslandDesign Style(string name, string dark, string light, string accent, string accentLight,
        int radius, int opacity, string font = "系统", string material = "纯色") => new()
        {
            Name = name,
            Radius = radius,
            CompactRadius = Math.Min(22, radius),
            Opacity = opacity,
            Font = font,
            Material = material,
            Dark = new(dark, "#F6F7FA", "#F6F7FA", accent, accent),
            Light = new(light, "#15171C", "#192732", accentLight, accentLight)
        };
    public static readonly IslandDesign[] Themes = [
        new(), Style("素灰陶瓷","#25262A","#EFEFEB","#FFA265","#A64512",10,100),
        Style("透冰磨砂","#112332","#E3F4FC","#7AD7FF","#006998",20,87,"系统","磨砂"),
        Style("暖纸书页","#2B211D","#FFF4DF","#EDBA87","#804421",14,100,"衬线"),
        Style("午夜星蓝","#111634","#EDF0FF","#A1AAFF","#4346A7",32,98,"圆体"),
        Style("复古像素","#151C19","#EBFFE8","#88FF86","#18743C",3,100,"像素"),
        Style("流彩极光","#142642","#EBF9FA","#6CEAD4","#076F76",26,83,"系统","流光"),
        Style("极客终端","#08130F","#EDF9F0","#50FF9A","#006A40",1,100,"等宽"),
        Style("黑胶琥珀","#281D14","#FFF2DA","#FFBC51","#894800",19,90,"衬线","磨砂") with { Tint = "封面", Noise = 12 },
        Style("樱雾云朵","#321C35","#FFF0F7","#FEB7D8","#AC386F",38,91,"圆体","流光") with { Flow = 20 },
        Style("松林苔藓","#172B22","#EEF4E4","#A4DD90","#38683A",17,98),
        Style("云母浅霜","#232A35","#EDF1F7","#ACCDF7","#315E89",18,93,"系统","云母") with { Blur = 36, Saturation = 65 }
    ];
}

public sealed record IslandInteraction
{
    public const string ShortcutPreview = "悬停＋快捷键";
    public string PreviewKey { get; init; } = "Shift";
    public bool RequiresPreviewKey() => Trigger is ShortcutPreview or "悬停预览";
    public bool PreviewKeyDown(bool shift, bool control, bool alt) => PreviewKey switch
    {
        "Ctrl" => control && !shift && !alt,
        "Alt" => alt && !shift && !control,
        _ => shift && !control && !alt
    };
    public string Trigger { get; init; } = "鼠标悬停";
    public int HoverDelay { get; init; } = 100;
    public string Collapse { get; init; } = "鼠标离开";
    public int LeaveDelay { get; init; } = 135;
    public Dictionary<string, string> PageModes { get; init; } = new();
    public bool HoverSwitch { get; init; }
    public int SwitchDelay { get; init; } = 250;
    public bool Wheel { get; init; }
    public string PageKeys { get; init; } = "关闭";
    public string Modifier { get; init; } = "关闭";
    public string Start { get; init; } = "首页";
    public string Fixed { get; init; } = "首页";
    public int PreviewDelay { get; init; }
    public string[] Sources { get; init; } = ["AI 代理", "正在播放", "日程与会议", "待办任务", "未读消息", "计时器", "时间与日期"];
    public string[] Disabled { get; init; } = [];
    public string Empty { get; init; } = "今日概览";
    public bool Dual { get; init; }
    public bool Rotate { get; init; } = true;
    public bool Context { get; init; } = true;
    public string Animation { get; init; } = "弹性";
    public string HintMode { get; init; } = "自选";
    public int Speed { get; init; } = 100;
    public int Bounce { get; init; } = 100;
    public string Hover { get; init; } = "无";
    public string Entrance { get; init; } = "淡入";
    public bool DataMotion { get; init; } = true;
    public string PageEffect { get; init; } = "淡入";
    public string SettingsEffect { get; init; } = "淡入";
    public string Indicator { get; init; } = "滑动";
    public string TransitionSpeed { get; init; } = "标准";
    public bool Directional { get; init; } = true;
    public bool Pulse { get; init; } = true;
    public bool Tuck { get; init; }
    public int Idle { get; init; } = 8;
    public string Lip { get; init; } = "标准露边";
    public int LipHeight { get; init; } = 6;
    public int LipWidth { get; init; } = 72;
    public string Hint { get; init; } = "圆点";
    public string HintColor { get; init; } = "#72CEFF";
    public bool Breathe { get; init; }
    public bool HoldTodo { get; init; }
    public bool HoldAgent { get; init; }
    public bool HoldMusic { get; init; }
    public bool HoldMessage { get; init; }
    public bool Retract { get; init; }
    public int RetractDelay { get; init; } = 500;
    public bool Reveal { get; init; } = true;
    public bool ExpandOnReveal { get; init; }
    public int RevealDelay { get; init; } = 150;
    public string Minimize { get; init; } = "收起";
    public bool GameQuiet { get; init; }
    public bool GameTuck { get; init; }
    public bool MaxTuck { get; init; }
    public bool BrowserTuck { get; init; }
    public string Games { get; init; } = "";
    public string Power { get; init; } = "自动";
    public string CollapseFor(string page) => PageModes.GetValueOrDefault(page, Collapse);
    public bool Hold(bool todo, bool agent, bool music, bool message) =>
        HoldTodo && todo || HoldAgent && agent || HoldMusic && music || HoldMessage && message;
    public bool Game(string? name) => !string.IsNullOrWhiteSpace(name) && Games.Split([',', '，', ';', '；', '\n'],
        StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).Any(x =>
            string.Equals(Path.GetFileNameWithoutExtension(x), Path.GetFileNameWithoutExtension(name), StringComparison.OrdinalIgnoreCase));
    public static bool Browser(string? name) => name?.ToLowerInvariant() is "chrome" or "msedge" or "firefox" or "brave" or "opera" or "safari" or "google chrome" or "microsoft edge";
}

public interface IDesignRows
{
    void Section(string label);
    void Note(string text);
    void Pick(string label, string current, string[] choices, Action<string> set);
    void Toggle(string label, bool current, Action<bool> set);
    void Number(string label, int current, int min, int max, Action<int> set);
    void Color(string label, string hex, Action<string> set);
    void Entry(string label, string text, Action<string> set);
    void Source(string label, bool enabled, Action<bool> set, Action<int> move);
}

public static class DesignEditor
{
    public static int DefaultNumber(string label, int min, int max) => Math.Clamp(label switch
    {
        "亮点亮度" or "背景不透明度" or "整体不透明度" or "动画速度" or "回弹幅度" or "饱和度" or "色块大小" or "悬停延迟" => 100,
        "收起圆角" or "模糊半径" => 18,
        "展开圆角" => 23,
        "闲置时长" => 15,
        "闲置不透明度" or "玻璃强度" => 45,
        "着色强度" => 20,
        "颗粒感" => 3,
        "流动速度" => 50,
        "形变幅度" => 30,
        "移开后延迟" => 135,
        "切换延迟" => 250,
        "露出高度" => 6,
        "露出宽度" => 72,
        "等待时间" => 8,
        "缩回延迟" => 500,
        "露出延迟" => 150,
        _ => min
    }, min, max);
    public static readonly string[] Look = ["主题", "样式与材质"];
    public static readonly string[] Behavior = ["展开", "动效", "贴边隐藏", "游戏与节能"];
    public static readonly string[] Motions = ["一体弹", "弹开", "灵动", "弹性", "利落", "柔弹", "先横后竖", "生长", "平滑", "快速", "Q 弹", "无动画"];
    public static readonly string[] Entrances = ["轮播", "淡入", "跟随撑开", "幕布", "光波", "涟漪", "骨架扫光", "描边点亮", "逐个通电", "落位", "水母吐泡泡", "对焦", "翻牌", "无"];
    public static readonly string[] CollapseModes = ["鼠标离开", "点击岛外", "手动收起"];
    public static string Export(IslandDesign d) => JsonSerializer.Serialize(d.Validate(), new JsonSerializerOptions { WriteIndented = true });
    public static IslandDesign Import(string json)
    {
        if (json.Length > 65536 || !json.Contains(nameof(IslandDesign.Dark)) || !json.Contains(nameof(IslandDesign.Light)))
            throw new ArgumentException("请选择本应用导出的主题文件。");
        return (JsonSerializer.Deserialize<IslandDesign>(json) ?? throw new ArgumentException("主题文件为空")).Validate();
    }

    public static void Theme(IDesignRows ui, Func<IslandDesign> get, Action<IslandDesign> save, bool light, bool details)
    {
        var d = get();
        if (!details)
        {
            ui.Section("浅色和深色");
            ui.Pick("深浅模式", d.Mode, IslandDesign.Modes, x => save(get() with { Mode = x }));
            ui.Note("保持深色 · 浅色模式下，以下区域仍使用深色配色。");
            ui.Toggle("收起的岛", d.DarkCompact, x => save(get() with { DarkCompact = x }));
            ui.Toggle("展开面板", d.DarkPanel, x => save(get() with { DarkPanel = x }));
            ui.Toggle("独立窗口", d.DarkWindows, x => save(get() with { DarkWindows = x }));
            return;
        }
        var p = d.Palette(light);
        IslandPalette Current() => get().Palette(light);
        void Apply(IslandPalette palette) => save(get().SetPalette(light, palette));
        ui.Color("岛的底色", p.Background, x => Apply(Current() with { Background = x }));
        ui.Color("任务与待办文字", p.Task, x => Apply(Current() with { Task = x }));
        ui.Color("亮点颜色", p.Pulse, x => Apply(Current() with { Pulse = x }));
        ui.Number("亮点亮度（%）", p.Brightness, 50, 160, x => Apply(Current() with { Brightness = x }));
        ui.Pick("岛上文字", p.AutoText ? "自动" : "自选", ["自动", "自选"], x => Apply(Current() with { AutoText = x == "自动" }));
        if (!p.AutoText) ui.Color("文字颜色", p.Text, x => Apply(Current() with { Text = x }));
        if (p.Contrast < 4.5) ui.Note($"当前文字与底色的对比度为 {p.Contrast:0.0}:1，小字可能难以辨认。");
        ui.Pick("强调色", p.AccentMode, ["默认", "跟随系统", "自选"], x => Apply(Current() with { AccentMode = x }));
        if (p.AccentMode == "自选") ui.Color("强调色颜色", p.Accent, x => Apply(Current() with { Accent = x }));
    }

    public static void Style(IDesignRows ui, Func<IslandDesign> get, Action<IslandDesign> save)
    {
        var d = get();
        ui.Section("外观样式");
        ui.Pick("背景材质", d.Material, IslandDesign.Materials, x => save(get() with { Material = x }));
        ui.Pick("字体", d.Font, IslandDesign.Fonts, x => save(get() with { Font = x }));
        ui.Number("背景不透明度（%）", d.Opacity, 10, 100, x => save(get() with { Opacity = x }));
        ui.Number("整体不透明度（%）", d.WholeOpacity, 10, 100, x => save(get() with { WholeOpacity = x }));
        ui.Number("收起圆角", d.CompactRadius, 0, 40, x => save(get() with { CompactRadius = x }));
        ui.Number("展开圆角", d.Radius, 0, 48, x => save(get() with { Radius = x }));
        ui.Section("闲置淡化");
        ui.Toggle("闲置时降低不透明度", d.Dim, x => save(get() with { Dim = x }));
        if (d.Dim)
        {
            ui.Number("闲置时长（秒）", d.DimSeconds, 1, 120, x => save(get() with { DimSeconds = x }));
            ui.Number("闲置不透明度（%）", d.DimOpacity, 5, 100, x => save(get() with { DimOpacity = x }));
        }
        if (d.Material == "纯色") return;
        ui.Section("玻璃与折射");
        ui.Number("玻璃强度", d.Glass, 0, 100, x => save(get() with { Glass = x }));
        ui.Pick("背景来源", d.Backdrop, ["无", "壁纸", "原生"], x => save(get() with { Backdrop = x }));
        ui.Pick("着色来源", d.Tint, ["底色", "强调色", "封面", "自选"], x => save(get() with { Tint = x }));
        if (d.Tint == "自选") ui.Color("自选颜色", d.TintColor, x => save(get() with { TintColor = x }));
        ui.Number("着色强度", d.TintAmount, 0, 100, x => save(get() with { TintAmount = x }));
        ui.Number("模糊半径", d.Blur, 0, 60, x => save(get() with { Blur = x }));
        ui.Number("饱和度", d.Saturation, 0, 200, x => save(get() with { Saturation = x }));
        ui.Number("颗粒感", d.Noise, 0, 40, x => save(get() with { Noise = x }));
        if (d.Material == "流光")
        {
            ui.Section("流动效果");
            ui.Pick("流动时机", d.Animate, ["始终", "悬停时", "展开时", "关闭"], x => save(get() with { Animate = x }));
            ui.Number("流动速度", d.Flow, 0, 100, x => save(get() with { Flow = x }));
            ui.Number("形变幅度", d.Morph, 0, 100, x => save(get() with { Morph = x }));
            ui.Number("色块大小", d.Blob, 20, 250, x => save(get() with { Blob = x }));
        }
        ui.Section("边缘与高光");
        ui.Toggle("玻璃描边", d.Rim, x => save(get() with { Rim = x }));
        if (d.Rim) ui.Number("描边宽度", d.RimWidth, 1, 6, x => save(get() with { RimWidth = x }));
        ui.Toggle("扫光", d.Sheen, x => save(get() with { Sheen = x }));
        ui.Toggle("镜面高光", d.Specular, x => save(get() with { Specular = x }));
        ui.Toggle("保护文字对比度", d.Guard, x => save(get() with { Guard = x }));
    }
    public static void Actions(IDesignRows ui, Func<IslandInteraction> get, Action<IslandInteraction> save,
        int tab, string[] pages, bool overrides)
    {
        var d = get();
        if (tab == 0)
        {
            ui.Section("展开");
            ui.Pick("展开方式", d.RequiresPreviewKey() ? IslandInteraction.ShortcutPreview : d.Trigger, ["点击", "鼠标悬停", IslandInteraction.ShortcutPreview], x => save(get() with
            {
                Trigger = x,
                Collapse = x == "点击" && get().Collapse == "鼠标离开" ? "点击岛外" : get().Collapse
            }));
            if (d.Trigger != "点击") ui.Number("悬停延迟（毫秒）", d.HoverDelay, 0, 3000, x => save(get() with { HoverDelay = x }));
            if (d.RequiresPreviewKey())
            {
                ui.Pick("预览快捷键", d.PreviewKey, ["Shift", "Ctrl", "Alt"], x => save(get() with { PreviewKey = x }));
                ui.Note("鼠标停在岛上时按快捷键打开预览，移开鼠标关闭。Mac 上 Alt 对应 Option。");
                ui.Number("继续停留自动展开（毫秒，0 关闭）", d.PreviewDelay, 0, 5000, x => save(get() with { PreviewDelay = x }));
                ui.Section("预览显示内容");
                foreach (var source in d.Sources)
                    ui.Source(source, !d.Disabled.Contains(source), on => save(get() with
                    { Disabled = on ? get().Disabled.Except([source]).ToArray() : get().Disabled.Append(source).ToArray() }), delta =>
                    {
                        var order = get().Sources.ToArray();
                        int from = Array.IndexOf(order, source), to = from + delta;
                        if (from < 0 || to < 0 || to >= order.Length) return;
                        (order[from], order[to]) = (order[to], order[from]);
                        save(get() with { Sources = order });
                    });
                ui.Pick("没有活跃内容时", d.Empty, ["今日概览", "显示时间", "不弹出预览"], x => save(get() with { Empty = x }));
                ui.Pick("预览布局", d.Dual ? "双卡并排" : "单卡", ["单卡", "双卡并排"], x => save(get() with { Dual = x == "双卡并排" }));
                ui.Toggle("多卡自动轮播", d.Rotate, x => save(get() with { Rotate = x }));
                ui.Toggle("悬停芯片显示详情", d.Context, x => save(get() with { Context = x }));
            }
            ui.Section("收起");
            ui.Pick("收起方式", d.Collapse, CollapseModes, x => save(get() with { Collapse = x }));
            if (d.Collapse == "鼠标离开" || d.PageModes.ContainsValue("鼠标离开"))
                ui.Number("移开后延迟（毫秒）", d.LeaveDelay, 0, 5000, x => save(get() with { LeaveDelay = x }));
            if (overrides) foreach (var page in pages)
                ui.Pick(page, d.PageModes.GetValueOrDefault(page, "跟随全局"), ["跟随全局", .. CollapseModes], x =>
                {
                    var modes = new Dictionary<string, string>(get().PageModes);
                    if (x == "跟随全局") modes.Remove(page); else modes[page] = x;
                    save(get() with { PageModes = modes });
                });
            ui.Section("页面切换");
            ui.Toggle("悬停标签切换页面", d.HoverSwitch, x => save(get() with { HoverSwitch = x }));
            if (d.HoverSwitch) ui.Number("切换延迟（毫秒）", d.SwitchDelay, 0, 2000, x => save(get() with { SwitchDelay = x }));
            ui.Toggle("在标签栏滚动切换页面", d.Wheel, x => save(get() with { Wheel = x }));
            ui.Pick("面板内滚轮切页", d.Modifier, ["关闭", "Alt", "Ctrl", "Shift", "直接滚动"], x => save(get() with { Modifier = x }));
            ui.Pick("快捷切页（1–9、← / →）", d.PageKeys, ["关闭", "Alt", "Ctrl", "Shift"], x => save(get() with { PageKeys = x }));
            ui.Pick("每次展开时显示", d.Start, ["首页", "上次停留的页面", "指定页面", "当前活动"], x => save(get() with { Start = x }));
            if (d.Start == "指定页面") ui.Pick("指定的页面", d.Fixed, pages, x => save(get() with { Fixed = x }));
        }
        if (tab == 1)
        {
            ui.Section("开合动画");
            ui.Pick("动画曲线", d.Animation, Motions, x => save(get() with { Animation = x }));
            ui.Number("动画速度（%）", d.Speed, 40, 200, x => save(get() with { Speed = x }));
            ui.Number("回弹幅度（%）", d.Bounce, 0, 200, x => save(get() with { Bounce = x }));
            ui.Pick("悬停效果", d.Hover, ["无", "轻微放大", "碰到弹一下", "高亮", "向下鼓起", "触碰鼓起"], x => save(get() with { Hover = x }));
            ui.Section("面板动效");
            ui.Pick("小组件出场动效", d.Entrance, Entrances, x => save(get() with { Entrance = x }));
            ui.Toggle("数据更新动画", d.DataMotion, x => save(get() with { DataMotion = x }));
            ui.Toggle("新通知光效", d.Pulse, x => save(get() with { Pulse = x }));
            ui.Section("切换动效");
            string[] effects = ["轮播", "淡入", "涟漪", "幕布", "光扫", "像素溶解", "无"];
            ui.Pick("面板换页", d.PageEffect, effects, x => save(get() with { PageEffect = x }));
            ui.Pick("设置窗口换页", d.SettingsEffect, effects, x => save(get() with { SettingsEffect = x }));
            ui.Pick("标签和侧栏的高亮", d.Indicator, ["伸缩", "滑动", "直接跳"], x => save(get() with { Indicator = x }));
            ui.Pick("速度", d.TransitionSpeed, ["快", "标准", "慢"], x => save(get() with { TransitionSpeed = x }));
            ui.Toggle("跟着方向", d.Directional, x => save(get() with { Directional = x }));
        }
        if (tab == 2)
        {
            ui.Section("贴边隐藏");
            ui.Pick("露出样式", d.Lip, ["标准露边", "极简细线", "贴边隐身"], x => save(get() with { Lip = x, LipHeight = x == "极简细线" ? 2 : 6 }));
            if (d.Lip != "贴边隐身") ui.Number("露出高度", d.LipHeight, 1, 18, x => save(get() with { LipHeight = x }));
            ui.Number("露出宽度（0 为原宽）", d.LipWidth, 0, 480, x => save(get() with { LipWidth = x }));
            if (d.Lip == "贴边隐身")
            {
                ui.Pick("隐身记号", d.Hint, ["无", "圆点", "光晕"], x => save(get() with { Hint = x }));
                ui.Pick("记号颜色", d.HintMode, ["白色描边", "跟随岛色", "自选"], x => save(get() with { HintMode = x }));
                if (d.HintMode == "自选") ui.Color("自选颜色", d.HintColor, x => save(get() with { HintColor = x }));
                ui.Toggle("记号呼吸", d.Breathe, x => save(get() with { Breathe = x }));
            }
            ui.Section("何时隐藏");
            ui.Toggle("闲置后自动贴边", d.Tuck, x => save(get() with { Tuck = x }));
            if (d.Tuck)
            {
                ui.Number("等待时间（秒）", d.Idle, 1, 120, x => save(get() with { Idle = x }));
                ui.Note("以下活动进行时保持显示");
                ui.Toggle("待办计时", d.HoldTodo, x => save(get() with { HoldTodo = x }));
                ui.Toggle("AI 代理运行中", d.HoldAgent, x => save(get() with { HoldAgent = x }));
                ui.Toggle("音乐播放中", d.HoldMusic, x => save(get() with { HoldMusic = x }));
                ui.Toggle("有未读消息", d.HoldMessage, x => save(get() with { HoldMessage = x }));
                ui.Toggle("露出后移开立即缩回", d.Retract, x => save(get() with { Retract = x }));
                if (d.Retract) ui.Number("缩回延迟（毫秒）", d.RetractDelay, 0, 3000, x => save(get() with { RetractDelay = x }));
            }
            ui.Section("露出");
            ui.Pick("鼠标移到隐藏的岛上", d.ExpandOnReveal ? "展开面板" : "只露出岛", ["只露出岛", "展开面板"], x => save(get() with { ExpandOnReveal = x == "展开面板" }));
            ui.Number("露出延迟（毫秒）", d.RevealDelay, 0, 2000, x => save(get() with { RevealDelay = x }));
            ui.Toggle("有新消息时露出", d.Reveal, x => save(get() with { Reveal = x }));
            ui.Pick("最小化按钮", d.Minimize, ["收起", "贴边隐藏"], x => save(get() with { Minimize = x }));
        }
        if (tab == 3)
        {
            ui.Section("游戏模式");
            ui.Note("全屏或指定应用位于前台时生效。应用名用逗号分隔。");
            ui.Entry("游戏应用", d.Games, x => save(get() with { Games = x }));
            ui.Toggle("游戏时免打扰", d.GameQuiet, x => save(get() with { GameQuiet = x }));
            ui.Toggle("游戏时自动贴边", d.GameTuck, x => save(get() with { GameTuck = x }));
            ui.Section("窗口贴边");
            ui.Toggle("最大化时自动贴边", d.MaxTuck, x => save(get() with { MaxTuck = x }));
            ui.Toggle("浏览器前台时自动贴边", d.BrowserTuck, x => save(get() with { BrowserTuck = x }));
            ui.Section("节能");
            ui.Pick("运行模式", d.Power, ["自动", "正常", "节能"], x => save(get() with { Power = x }));
            ui.Note("节能时降低刷新频率，停用持续动画。");
        }
    }
}
