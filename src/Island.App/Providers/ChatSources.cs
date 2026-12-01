using System;
using System.Linq;

namespace Island.App.Providers;

internal sealed record ChatSource(string Name, string[] Aliases, string[] Processes);

internal static class ChatSources
{
    public static readonly ChatSource[] All =
    [
        new("微信", ["WeChat", "Weixin"], ["WeChat", "Weixin"]),
        new("企业微信", ["WeCom", "WXWork", "WeChat Work"], ["WXWork", "WeCom"]),
        new("QQ", ["QQ NT"], ["QQ"]),
        new("钉钉", ["DingTalk", "DingTalk Lite"], ["DingTalk", "DingTalkLauncher"]),
        new("飞书", ["Feishu", "Lark"], ["Feishu", "Lark"]),
        new("TIM", ["Tencent TIM"], ["TIM"]),
        new("Telegram", ["Telegram Desktop"], ["Telegram"]),
        new("Discord", ["Discord PTB", "Discord Canary"], ["Discord", "DiscordPTB", "DiscordCanary"]),
        new("WhatsApp", ["WhatsApp Desktop", "WhatsApp Beta"], ["WhatsApp", "WhatsApp.Root"])
    ];

    public static ChatSource? ByName(string name) => All.FirstOrDefault(source => source.Name == name);
    public static ChatSource? FromToast(string name) => All.FirstOrDefault(source =>
        source.Name.Equals(name.Trim(), StringComparison.OrdinalIgnoreCase) ||
        source.Aliases.Contains(name.Trim(), StringComparer.OrdinalIgnoreCase));
    public static ChatSource? FromProcess(string name) =>
        All.FirstOrDefault(source => source.Processes.Contains(name, StringComparer.OrdinalIgnoreCase));
}
