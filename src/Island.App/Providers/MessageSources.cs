using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Island.App.Persistence;
using Island.App.UI;
using Island.Core.Events;
using MailKit;
using MailKit.Net.Imap;
using MailKit.Search;
using MailKit.Security;
using Windows.UI.Notifications;
using Windows.UI.Notifications.Management;

namespace Island.App.Providers;

internal sealed record MailAccount(string Address, string Secret, string Host, int Port);

internal sealed class MessageSources
{
    private readonly HashSet<uint> _seen = [];
    private readonly Dictionary<string, HashSet<UniqueId>> _mailSeen = new(StringComparer.OrdinalIgnoreCase);
    private bool _toastInitialized;
    private readonly Dictionary<string, (DateTimeOffset Time, bool Flash)> _lastChatAlert = new();

    public void PublishChatAlert(IslandEventBus events, string source, string title, string? preview, bool fromFlash)
    {
        var now = DateTimeOffset.UtcNow;
        if (_lastChatAlert.TryGetValue(source, out var previous) &&
            now - previous.Time < TimeSpan.FromSeconds(4) && (fromFlash || previous.Flash))
            return;
        if (events.TryPublish(new IslandEvent(source, IslandEventType.Notification, title, preview,
            timeout: TimeSpan.FromSeconds(ActivityPanel.Options.Seconds))))
            _lastChatAlert[source] = (now, fromFlash);
    }
    public static MailAccount[] Accounts { get; private set; } = Load();

    public static string MailBrand(string address) => address.Split('@')[^1].ToLowerInvariant() switch
    {
        "qq.com" or "foxmail.com" => "QQ 邮箱",
        "163.com" or "126.com" or "yeah.net" => "网易邮箱",
        "gmail.com" or "googlemail.com" => "Gmail",
        "outlook.com" or "hotmail.com" or "live.com" => "Outlook",
        _ => "邮箱"
    };

    private static MailAccount[] Load()
    {
        try { return LocalDataStore.ReadProtected<MailAccount[]>("mail-accounts.bin") ?? []; }
        catch (Exception) { return []; }
    }

    public static async Task ConnectAsync(MailAccount account)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        using var client = await OpenAsync(account, timeout.Token);
        var next = Accounts.Where(x => !x.Address.Equals(account.Address, StringComparison.OrdinalIgnoreCase)).Append(account).ToArray();
        Save(next);
    }

    public static void Remove(string address) => Save(Accounts.Where(x => x.Address != address).ToArray());

    private static void Save(MailAccount[] accounts)
    {
        LocalDataStore.WriteProtected("mail-accounts.bin", accounts);
        Accounts = accounts;
    }

    private static async Task<ImapClient> OpenAsync(MailAccount account, CancellationToken token)
    {
        var client = new ImapClient();
        try
        {
            await client.ConnectAsync(account.Host, account.Port, SecureSocketOptions.SslOnConnect, token);
            await client.AuthenticateAsync(account.Address, account.Secret, token);
            return client;
        }
        catch { client.Dispose(); throw; }
    }

    public async Task RunAsync(IslandEventBus events, CancellationToken token)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(3));
        int tick = 0;
        while (await timer.WaitForNextTickAsync(token))
        {
            var options = ActivityPanel.Options;
            if (options.Messages && ChatSources.All.Any(source => ActivityPanel.ChannelEnabled(source.Name)))
            {
                try
                {
                    var items = await UserNotificationListener.Current.GetNotificationsAsync(NotificationKinds.Toast);
                    _seen.IntersectWith(items.Select(item => item.Id));
                    foreach (var item in items)
                    {
                        if (!_seen.Add(item.Id) || !_toastInitialized) continue;
                        var source = ChatSources.FromToast(item.AppInfo.DisplayInfo.DisplayName)?.Name;
                        if (source is null || !ActivityPanel.ChannelEnabled(source)) continue;
                        var lines = item.Notification.Visual.GetBinding(KnownNotificationBindings.ToastGeneric)?.GetTextElements();
                        bool preview = ActivityPanel.ShowsMessageDetails(source);
                        var title = preview ? lines?.FirstOrDefault()?.Text : null;
                        PublishChatAlert(events, source,
                            string.IsNullOrWhiteSpace(title) ? "收到一条新消息" : title,
                            preview && lines is not null ? string.Join(" ", lines.Skip(1).Select(x => x.Text)) : null,
                            fromFlash: false);
                    }
                    _toastInitialized = true;
                }
                catch (Exception) when (!token.IsCancellationRequested) { _toastInitialized = false; }
            }
            else _toastInitialized = false;
            if (++tick % 10 != 1 || !options.Messages || !options.Mail) continue;
            foreach (var account in Accounts)
            {
                try
                {
                    using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
                    timeout.CancelAfter(TimeSpan.FromSeconds(15));
                    using var client = await OpenAsync(account, timeout.Token);
                    await client.Inbox.OpenAsync(FolderAccess.ReadOnly, timeout.Token);
                    var unread = (await client.Inbox.SearchAsync(SearchQuery.NotSeen, timeout.Token)).TakeLast(100).ToHashSet();
                    if (_mailSeen.TryGetValue(account.Address, out var previous))
                        foreach (var uid in unread.Except(previous).Take(10))
                        {
                            bool details = ActivityPanel.ShowsMessageDetails("邮箱");
                            string sender = "邮箱";
                            string? description = null;
                            if (details)
                            {
                                var fields = MessageSummaryItems.Envelope;
                                if (options.CopyVerificationCode) fields |= MessageSummaryItems.BodyStructure;
                                var summary = (await client.Inbox.FetchAsync(new[] { uid }, fields, timeout.Token)).FirstOrDefault();
                                var envelope = summary?.Envelope;
                                sender = envelope?.From.Mailboxes.FirstOrDefault() is { } mailbox
                                    ? string.IsNullOrWhiteSpace(mailbox.Name) ? mailbox.Address : mailbox.Name : account.Address;
                                description = string.IsNullOrWhiteSpace(envelope?.Subject) ? "收到新邮件" : envelope.Subject;
                                if (options.CopyVerificationCode && ActivityPanel.ExtractVerificationCode(description) is null &&
                                    (summary?.TextBody ?? summary?.HtmlBody) is { Octets: <= 65536 } part)
                                {
                                    try
                                    {
                                        if (await client.Inbox.GetBodyPartAsync(uid, part, timeout.Token) is MimeKit.TextPart content)
                                        {
                                            var body = content.IsHtml
                                                ? System.Net.WebUtility.HtmlDecode(System.Text.RegularExpressions.Regex.Replace(content.Text, "<[^>]*>", " "))
                                                : content.Text;
                                            if (ActivityPanel.ExtractVerificationCode(body) is { } code)
                                                description += $" · 验证码 {code}";
                                        }
                                    }
                                    catch (Exception) when (!token.IsCancellationRequested) { }
                                }
                            }
                            events.TryPublish(new IslandEvent("邮箱", IslandEventType.Mail, details ? sender : "有新提醒",
                                description, iconKey: MailBrand(account.Address), timeout: TimeSpan.FromSeconds(options.Seconds)));
                        }
                    _mailSeen[account.Address] = unread;
                }
                catch (Exception) when (!token.IsCancellationRequested) { }
            }
        }
    }
}
