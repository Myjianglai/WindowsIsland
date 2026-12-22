using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Island.App.Persistence;
using static Island.App.UI.SettingsCards;
using static Island.Core.SettingsIconPaths;

namespace Island.App.UI;

internal sealed class ReleaseSettings : StackPanel
{
    private const string ReleasesPage = "https://gitlab.hd123.com/jianglai/island/-/releases";
    private const string GitLabApi = "https://gitlab.hd123.com/api/v4/projects/4345";
    private const string GitLabTokenFile = "gitlab-update-token.bin";
    internal static string? ReadGitLabToken() => LocalDataStore.ReadProtected<string>(GitLabTokenFile);
    private const string LegacyReleasesPage = "https://github.com/Myjianglai/WindowsIsland/releases";
    private static readonly Version Current = new(typeof(ReleaseSettings).Assembly.GetName().Version!.ToString(3));
    private static readonly HttpClient Http = new(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false });
    private static readonly SemaphoreSlim InstallGate = new(1, 1);
    private sealed record ReleaseAsset(Version Version, long Size, string Sha256, bool FromGitLab, string? PackageUrl = null, string Notes = "");
    private sealed record PreparedUpdate(ReleaseAsset Asset, string Path);
    private static PreparedUpdate? _prepared;
    private static ReleaseAsset? _latest;
    private static readonly Island.Core.ReleaseReminder Reminder = new(
        LocalDataStore.ReadProtected<Island.Core.ReleaseReminderSettings>, LocalDataStore.WriteProtected);

    private static UpdateCard? _offer;
    private static UpdateCard? _active;
    internal static bool HasUpdate => _latest is not null || _prepared is not null;
    internal static event Action? BadgeChanged;
    internal Action BeginDownload { get; }

    internal static Task WatchAsync(Window host, Action download, CancellationToken cancellation) =>
        Reminder.RunAsync(async token =>
        {
            string? credential;
            try { credential = LocalDataStore.ReadProtected<string>(GitLabTokenFile); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or CryptographicException or JsonException)
            {
                credential = null;
            }
            var result = await CheckAsync(credential, token);
            if (token.IsCancellationRequested || !Reminder.Enabled || result.Asset is not { } asset) return;
            _latest = asset;
            PreparedChanged?.Invoke();
            BadgeChanged?.Invoke();
            if (_prepared is not null || InstallGate.CurrentCount == 0 || _offer is not null ||
                !Reminder.ShouldPrompt(Current, asset.Version, DateTimeOffset.UtcNow)) return;
            var notes = asset.FromGitLab ? asset.Notes : await GitHubNotesAsync(asset.Version, token);
            if (WorkMode.Active || token.IsCancellationRequested || !Reminder.Enabled || _latest != asset || _prepared is not null ||
                InstallGate.CurrentCount == 0) return;
            void Decide(bool skip)
            {
                try { Reminder.Decide(asset.Version, skip ? null : DateTimeOffset.UtcNow.AddHours(6)); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or CryptographicException)
                {
                    MessageBox.Show("无法保存提醒偏好，下次检查时可能再次提醒。","版本与更新");
                }
                _offer?.Close();
            }
            _offer = UpdateCard.Offer(host, Current, asset.Version, asset.FromGitLab ? "GitLab" : "GitHub",
                asset.Size / 1048576d, notes, () => { _offer?.Close(); download(); }, Decide);
            _offer.Closed += (_, _) => _offer = null;
            _offer.Show();
        }, cancellation);

    private static async Task<string> GitHubNotesAsync(Version version, CancellationToken cancellation)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        timeout.CancelAfter(TimeSpan.FromSeconds(4));
        try
        {
            using var response = await OpenDownloadAsync(
                $"https://api.github.com/repos/Myjianglai/WindowsIsland/releases/tags/v{version}", null, timeout.Token);
            if (!response.IsSuccessStatusCode) return "";
            using var doc = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(timeout.Token),
                cancellationToken: timeout.Token);
            return Description(doc.RootElement, "body");
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or JsonException or OperationCanceledException)
        { return ""; }
    }

    private static string Description(JsonElement release, string field) =>
        release.ValueKind == JsonValueKind.Object && release.TryGetProperty(field, out var value) &&
        value.ValueKind == JsonValueKind.String && value.GetString() is string text ? text[..Math.Min(6000, text.Length)] : "";

    private static event Action? PreparedChanged;

    public ReleaseSettings(Action restart)
    {
        var automatic = new CheckBox { IsChecked = Reminder.Enabled };
        var check = PrimaryButton("检查更新");
        var install = new Button { Content = "下载更新", IsEnabled = false };
        var open = new Button { Content = "打开 GitLab 发布页" };
        var tokenInput = new PasswordBox { MaxLength = 512 };
        var maskedToken = new SavedSecret(tokenInput);
        var saveToken = PrimaryButton("保存令牌");
        var clearToken = new Button { Content = "移除令牌" };
        var status = Note("");
        var tokenStatus = Note("尚未保存令牌。");
        AutomationProperties.SetLiveSetting(status, AutomationLiveSetting.Polite);
        AutomationProperties.SetLiveSetting(tokenStatus, AutomationLiveSetting.Polite);
        var downloadBar = new ProgressBar
        {
            Height = 6, Maximum = 100, Margin = new Thickness(0, 8, 0, 4), Visibility = Visibility.Collapsed,
            Foreground = SettingsRows.Accent, Background = SettingsRows.Rule
        };
        AutomationProperties.SetName(downloadBar, "更新下载进度");
        static DockPanel WithActions(FrameworkElement content, FrameworkElement actions, double breakpoint)
        {
            var row = new DockPanel { Children = { actions, content } };
            DockPanel.SetDock(actions, Dock.Right);
            actions.VerticalAlignment = VerticalAlignment.Center;
            row.SizeChanged += (_, e) =>
            {
                bool narrow = e.NewSize.Width < breakpoint;
                DockPanel.SetDock(actions, narrow ? Dock.Bottom : Dock.Right);
                actions.Margin = narrow ? new Thickness(0, 12, 0, 0) : new Thickness(16, 0, 0, 0);
            };
            return row;
        }

        static WrapPanel Actions(params Button[] buttons)
        {
            var panel = new WrapPanel();
            foreach (var button in buttons)
            {
                button.Margin = new Thickness(0, 2, 8, 2);
                button.Padding = new Thickness(14, 6, 14, 6);
                button.MinHeight = 34;
                panel.Children.Add(button);
            }
            return panel;
        }

        var version = SectionHeader($"当前版本 v{Current}", "优先使用 GitLab，仅在无法获取版本信息时检查 GitHub。", RefreshIcon);
        version.Margin = new Thickness(0);
        var versionRow = WithActions(version, Actions(check, install, open), 665);
        var statusStyle = new Style(typeof(TextBlock));
        var empty = new Trigger { Property = TextBlock.TextProperty, Value = "" };
        empty.Setters.Add(new Setter(VisibilityProperty, Visibility.Collapsed));
        statusStyle.Triggers.Add(empty);
        status.Style = statusStyle;
        status.Margin = new Thickness(0, 12, 0, 0);
        status.FontSize = 13;
        status.Foreground = SettingsRows.Ink;
        SettingsRows.StyleToggle(automatic, "自动检查并提醒新版本");
        automatic.VerticalAlignment = VerticalAlignment.Center;
        DockPanel.SetDock(automatic, Dock.Right);
        var help = Note("启动后检查，之后每 6 小时检查一次。稍后提醒将延后 6 小时，跳过只对当前新版生效。");
        help.Margin = new Thickness(0, 5, 14, 0);
        var reminder = new DockPanel { Children = { automatic, new StackPanel { Children =
        {
            new TextBlock { Text = "自动检查并提醒新版本", FontSize = 14, FontWeight = FontWeights.SemiBold, Foreground = SettingsRows.Ink },
            help
        } } } };
        var separator = new Border { Height = 1, Background = SettingsRows.Rule, Margin = new Thickness(0, 18, 0, 16) };
        Children.Add(Card(new StackPanel { Children = { versionRow, downloadBar, status, separator, reminder } }));

        var credentials = SectionHeader("GitLab 更新凭据", "访问私有项目需要具有 read_api 权限的令牌。令牌仅在当前 Windows 账户下加密保存。", LockIcon);
        AutomationProperties.SetName(tokenInput, "GitLab 访问令牌");
        tokenInput.MinHeight = 36;
        tokenInput.VerticalContentAlignment = VerticalAlignment.Center;
        tokenInput.Padding = new Thickness(10, 5, 10, 5);
        var tokenLabel = new TextBlock { Text = "访问令牌", FontSize = 14, FontWeight = FontWeights.SemiBold,
            Foreground = SettingsRows.Ink, Margin = new Thickness(0, 0, 12, 0) };
        tokenStatus.VerticalAlignment = VerticalAlignment.Center;
        var labelRow = new DockPanel { Margin = new Thickness(0, 0, 0, 7), Children = { tokenLabel, tokenStatus } };
        Children.Add(Card(new StackPanel { Children =
        {
            credentials, labelRow, WithActions(maskedToken, Actions(saveToken, clearToken), 480)
        } }));
        ReleaseAsset? available = null;
        bool busy = false;
        string? token = null;
        try
        {
            token = LocalDataStore.ReadProtected<string>(GitLabTokenFile);
            maskedToken.SetSaved(!string.IsNullOrEmpty(token));
            if (token is not null) tokenStatus.Text = "令牌已加密保存。";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or CryptographicException or JsonException)
        {
            tokenStatus.Text = "无法读取已保存的 GitLab 令牌，请重新填写。";
        }

        automatic.Click += (_, _) =>
        {
            try { Reminder.SetEnabled(automatic.IsChecked == true); if (!Reminder.Enabled) _offer?.Close(); }
            catch (Exception) { automatic.IsChecked = Reminder.Enabled; status.Text = "无法保存自动检查设置。"; }
        };

        void RefreshActions()
        {
            check.IsEnabled = !busy && _active is null;
            tokenInput.IsEnabled = saveToken.IsEnabled = !busy;
            clearToken.IsEnabled = !busy && token is not null;
            install.IsEnabled = _active is not null || (!busy && (available is not null || _prepared is not null));
            install.Content = _active is not null ? "查看更新" : _prepared is null ? "下载更新" : "安装并重启";
        }
        void ShowPrepared()
        {
            if (!busy && _prepared is { } update)
            {
                downloadBar.Visibility = Visibility.Visible;
                downloadBar.Value = 100;
                status.Text = $"v{update.Asset.Version} 已下载并校验，可以安装并重启。";
            }
            else if (!busy && _latest is { } latest)
            {
                available = latest;
                status.Text = $"发现新版本 v{latest.Version}（{(latest.FromGitLab ? "GitLab" : "GitHub")}）。";
            }
            RefreshActions();
        }
        Loaded += (_, _) => { PreparedChanged += ShowPrepared; ShowPrepared(); };
        Unloaded += (_, _) => PreparedChanged -= ShowPrepared;

        void StoreToken(string? value)
        {
            try
            {
                if (value is null) File.Delete(Path.Combine(LocalDataStore.DirectoryPath, GitLabTokenFile));
                else LocalDataStore.WriteProtected(GitLabTokenFile, value);
                token = value;
                maskedToken.SetSaved(!string.IsNullOrEmpty(value));
                tokenInput.Clear();
                available = null;
                tokenStatus.Text = value is null ? "已移除 GitLab 令牌。" : "令牌已加密保存。点击「检查更新」验证访问权限。";
                RefreshActions();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or CryptographicException)
            {
                tokenStatus.Text = "无法修改本机保存的 GitLab 令牌。";
            }
        }

        saveToken.Click += (_, _) =>
        {
            var value = tokenInput.Password.Trim();
            if (value.Length == 0 && !string.IsNullOrEmpty(token)) { tokenStatus.Text = "已保留原令牌。"; return; }
            if (value.Length == 0 || value.Any(c => c < '!' || c > '~'))
            {
                tokenStatus.Text = "请输入有效的 GitLab 访问令牌。";
                return;
            }
            StoreToken(value);
        };
        clearToken.Click += (_, _) => StoreToken(null);

        open.Click += (_, _) =>
        {
            try { Process.Start(new ProcessStartInfo(ReleasesPage) { UseShellExecute = true }); }
            catch (Win32Exception) { status.Text = "无法打开浏览器。"; }
        };
        check.Click += async (_, _) =>
        {
            _offer?.Close();
            busy = true;
            RefreshActions();
            available = null;
            status.Text = "正在检查发布版本…";
            try
            {
                var result = await CheckAsync(token);
                _latest = available = result.Asset;
                BadgeChanged?.Invoke();
                status.Text = result.Message;
            }
            catch (OperationCanceledException) { status.Text = "检查超时。可重试或打开发布页。"; }
            catch (Exception ex) when (ex is HttpRequestException or JsonException or IOException or InvalidDataException or FormatException)
            {
                status.Text = "GitLab 和 GitHub 均无法获取版本信息，请稍后重试。";
            }
            finally
            {
                busy = false;
                RefreshActions();
            }
        };
        BeginDownload = () =>
        {
            ShowPrepared();
            if (install.IsEnabled) install.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        };
        install.Click += async (_, _) =>
        {
            if (_active is not null)
            {
                _active.Show();
                _active.Activate();
                return;
            }
            if ((_prepared?.Asset ?? available) is not { } asset || !InstallGate.Wait(0)) return;
            busy = true;
            RefreshActions();
            string? path = null;
            _offer?.Close();
            bool started = false;
            bool cancelled = false;
            UpdateCard? progressWindow = null;
            try
            {
                if (_prepared is null)
                {
                    using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(16));
                    path = ReleaseInstaller.PrepareDownload();
                    progressWindow = UpdateCard.Download(asset.Version, asset.Size / 1048576d,
                        () => { cancelled = true; timeout.Cancel(); });
                    _active = progressWindow;
                    progressWindow.Closed += (_,_) => { _active = null; RefreshActions(); };
                    progressWindow.Show();
                    RefreshActions();
                    downloadBar.Value = 0;
                    downloadBar.Visibility = Visibility.Visible;
                    status.Text = $"正在下载 v{asset.Version} · 0%";
                    bool downloading = true;
                    var totalMiB = asset.Size / 1048576d;
                    var progress = new Progress<int>(percent =>
                    {
                        if (!downloading) return;
                        progressWindow?.Progress(percent);
                        downloadBar.Value = percent;
                        status.Text = $"正在下载 v{asset.Version} · {percent}%（{totalMiB * percent / 100:0.0} / {totalMiB:0.0} MB）";
                    });
                    try { await DownloadAsync(asset, path, token, progress, timeout.Token); }
                    finally { downloading = false; }
                    timeout.Token.ThrowIfCancellationRequested();
                    var fileVersion = FileVersionInfo.GetVersionInfo(path).ProductVersion?.Split('+', 2)[0];
                    if (!Version.TryParse(fileVersion, out var actual) || actual != asset.Version)
                        throw new InvalidDataException("Unexpected executable version.");
                    _prepared = new PreparedUpdate(asset, path);
                    path = null;
                    downloadBar.Value = 100;
                    status.Text = $"v{asset.Version} 已下载并校验，可以安装并重启。";
                    progressWindow.Close();
                    progressWindow = null;
                }
                var decision = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                bool confirmed = false;
                var ready = UpdateCard.Ready(asset.Version, asset.Size / 1048576d, () =>
                {
                    confirmed = true;
                    _active?.Close();
                });
                ready.Closed += (_,_) => { _active = null; decision.TrySetResult(confirmed); };
                _active = ready;
                ready.Show();
                RefreshActions();
                if (!await decision.Task) return;
                if (!File.Exists(_prepared.Path))
                {
                    _prepared = null;
                    downloadBar.Visibility = Visibility.Collapsed;
                    status.Text = "更新文件已不存在，请重新下载。";
                    return;
                }
                status.Text = "正在安装并重启…";
                ReleaseInstaller.Start(asset.Sha256);
                started = true;
                restart();
            }
            catch (UnauthorizedAccessException)
            {
                status.Text = "当前 EXE 所在文件夹无法写入。可从发布页下载并替换。";
            }
            catch (OperationCanceledException)
            {
                status.Text = cancelled ? "已取消下载。" : "下载超时，可以重试。";
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or HttpRequestException or Win32Exception or CryptographicException or FormatException)
            {
                status.Text = _prepared is null ? "下载或校验失败，当前版本仍可使用。" : "无法启动安装，可以重试。";
            }
            finally
            {
                if (!started && path is not null)
                {
                    try { File.Delete(path); }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
                }
                progressWindow?.Close();
                _active = null;
                InstallGate.Release();
                if (!started)
                {
                    PreparedChanged?.Invoke();
                    busy = false;
                    if (_prepared is null) downloadBar.Visibility = Visibility.Collapsed;
                    RefreshActions();
                }
            }
        };
    }

    private static async Task<(string Message, ReleaseAsset? Asset)> CheckAsync(string? token, CancellationToken cancellation = default)
    {
        cancellation.ThrowIfCancellationRequested();
        ReleaseAsset? asset = null;
        try
        {
            asset = await ReadGitLabReleaseAsync(token, cancellation);
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or InvalidDataException or JsonException
            or OperationCanceledException or FormatException)
        {
            cancellation.ThrowIfCancellationRequested();
        }

        if (asset is null)
        {
            cancellation.ThrowIfCancellationRequested();
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
            timeout.CancelAfter(TimeSpan.FromSeconds(15));
            asset = await ReadReleaseAsync($"{LegacyReleasesPage}/latest/download/update.json", false, null, timeout.Token);
        }
        if (asset is null) return ("GitLab 和 GitHub 均无法获取版本信息，请稍后重试。", null);
        var source = asset.FromGitLab ? "GitLab" : "GitHub";
        if (asset.Version > Current) return ($"发现新版本 v{asset.Version}（{source}）。", asset);
        return ($"当前已是最新版本（{source}）。", null);
    }

    private static async Task<ReleaseAsset?> ReadGitLabReleaseAsync(string? token, CancellationToken cancellation)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        timeout.CancelAfter(TimeSpan.FromSeconds(20));
        var cancellationToken = timeout.Token;
        Version? latest = null;
        string? manifest = null, package = null;
        string notes = "";
        for (int page = 1; ; page++)
        {
            using var response = await OpenDownloadAsync($"{GitLabApi}/releases?per_page=50&page={page}", token, cancellationToken);
            response.EnsureSuccessStatusCode();
            using var document = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(cancellationToken),
                cancellationToken: cancellationToken);
            if (document.RootElement.ValueKind != JsonValueKind.Array) throw new JsonException("Invalid GitLab release list.");
            foreach (var release in document.RootElement.EnumerateArray())
            {
                if (release.ValueKind == JsonValueKind.Object && release.TryGetProperty("tag_name", out var tag) &&
                    tag.ValueKind == JsonValueKind.String && tag.GetString() is { Length: > 1 } name && name[0] == 'v' &&
                    Version.TryParse(name.AsSpan(1), out var version) && version.Build >= 0 && version.Revision < 0 &&
                    name == $"v{version}")
                {
                    if (latest is not null && latest >= version) continue;
                    latest = version;
                    notes = Description(release, "description");
                    manifest = UploadUrl(release, "update.json");
                    package = UploadUrl(release, "Island.exe");
                }
            }
            if (!response.Headers.TryGetValues("X-Next-Page", out var next) || string.IsNullOrWhiteSpace(next.FirstOrDefault()))
                break;
            if (page == 20) throw new IOException("Too many GitLab releases to determine the latest Windows version.");
        }

        if (latest is null) return null;
        // Web-created releases may only have project uploads, without direct asset paths.
        var asset = await ReadReleaseAsync($"{GitLabApi}/releases/v{latest}/downloads/update.json", true, token, cancellationToken);
        if (asset is null && manifest is not null)
            asset = await ReadReleaseAsync(manifest, true, token, cancellationToken);
        return asset?.Version == latest ? asset with { PackageUrl = package, Notes = notes } : null;
    }

    private static string? UploadUrl(JsonElement release, string file)
    {
        if (!release.TryGetProperty("assets", out var assets) || assets.ValueKind != JsonValueKind.Object ||
            !assets.TryGetProperty("links", out var links) || links.ValueKind != JsonValueKind.Array) return null;
        foreach (var link in links.EnumerateArray())
        {
            if (link.ValueKind != JsonValueKind.Object || !link.TryGetProperty("url", out var url) ||
                url.ValueKind != JsonValueKind.String || !Uri.TryCreate(url.GetString(), UriKind.Absolute, out var uri) ||
                uri.GetLeftPart(UriPartial.Authority) != "https://gitlab.hd123.com") continue;
            var parts = uri.AbsolutePath.Split('/');
            if (parts.Length == 6 && parts[1] == "jianglai" && parts[2] == "island" && parts[3] == "uploads" &&
                parts[4].Length == 32 && parts[4].All(Uri.IsHexDigit) && parts[5] == file)
                return $"{GitLabApi}/uploads/{parts[4]}/{file}";
        }
        return null;
    }

    private static async Task<ReleaseAsset?> ReadReleaseAsync(string url, bool fromGitLab, string? token, CancellationToken cancellationToken)
    {
        using var response = await OpenDownloadAsync(url, token, cancellationToken);
        if (response.StatusCode == HttpStatusCode.NotFound) return null;
        response.EnsureSuccessStatusCode();
        var manifest = new byte[4097];
        await using var source = await response.Content.ReadAsStreamAsync(cancellationToken);
        int length = await source.ReadAtLeastAsync(manifest, manifest.Length, throwOnEndOfStream: false, cancellationToken);
        if (length == manifest.Length) throw new InvalidDataException("Update manifest is too large.");
        using var document = JsonDocument.Parse(manifest.AsMemory(0, length));
        return ReadAsset(document.RootElement, fromGitLab);
    }

    private static ReleaseAsset? ReadAsset(JsonElement manifest, bool fromGitLab)
    {
        if (manifest.ValueKind != JsonValueKind.Object ||
            !manifest.TryGetProperty("version", out var tag) || tag.ValueKind != JsonValueKind.String ||
            !Version.TryParse(tag.GetString(), out var version) || version.Build < 0 || version.Revision >= 0 ||
            !manifest.TryGetProperty("size", out var size) || size.ValueKind != JsonValueKind.Number ||
            !size.TryGetInt64(out long length) || length is <= 0 or > 500_000_000 ||
            !manifest.TryGetProperty("sha256", out var hash) || hash.ValueKind != JsonValueKind.String ||
            hash.GetString() is not { Length: 64 } digest || !digest.All(Uri.IsHexDigit))
            return null;
        return new ReleaseAsset(version, length, digest, fromGitLab);
    }

    private static async Task DownloadAsync(ReleaseAsset asset, string path, string? token, IProgress<int> progress,
        CancellationToken cancellationToken)
    {
        string url = asset.FromGitLab
            ? asset.PackageUrl ?? $"{GitLabApi}/releases/v{asset.Version}/downloads/Island.exe"
            : $"{LegacyReleasesPage}/download/v{asset.Version}/Island.exe";
        try
        {
            using var attempt = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            attempt.CancelAfter(TimeSpan.FromMinutes(8));
            using var response = await OpenDownloadAsync(url, asset.FromGitLab ? token : null, attempt.Token);
            await SaveAssetAsync(response, asset, path, progress, attempt.Token);
        }
        catch (Exception ex) when (asset.FromGitLab && !cancellationToken.IsCancellationRequested &&
            ex is HttpRequestException or OperationCanceledException or InvalidDataException or IOException or FormatException)
        {
            // Keep the selected version and its trusted size and digest when switching mirrors.
            File.Delete(path);
            progress.Report(0);
            await DownloadAsync(asset with { FromGitLab = false, PackageUrl = null }, path, null, progress, cancellationToken);
        }
    }

    private static async Task<HttpResponseMessage> OpenDownloadAsync(string url, string? token, CancellationToken cancellationToken)
    {
        var uri = new Uri(url);
        bool gitLab = uri.Host == "gitlab.hd123.com";
        for (int hop = 0; hop < 5; hop++)
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, uri);
            request.Headers.UserAgent.ParseAdd("WindowsIsland/" + Current.ToString(3));
            if (gitLab && token is not null)
                request.Headers.Add("PRIVATE-TOKEN", token);
            var response = await Http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
            var redirect = (int)response.StatusCode is 301 or 302 or 303 or 307 or 308;
            if (!redirect) return response;
            var location = response.Headers.Location;
            response.Dispose();
            if (location is null) break;
            uri = new Uri(uri, location);
            if (gitLab && uri.AbsolutePath == "/users/sign_in")
                throw new HttpRequestException("GitLab release requires sign-in.");
            if (uri.Scheme != Uri.UriSchemeHttps || uri.Port != 443 || uri.UserInfo.Length != 0 ||
                (gitLab ? uri.Host != "gitlab.hd123.com" :
                    uri.Host is not ("github.com" or "release-assets.githubusercontent.com" or "objects.githubusercontent.com")))
                break;
            // The project upload web route can require a browser session. Use its authenticated API equivalent.
            const string uploads = "/-/project/4345/uploads/";
            const string legacyUploads = "/jianglai/island/uploads/";
            if (gitLab && (uri.AbsolutePath.StartsWith(uploads, StringComparison.Ordinal) ||
                uri.AbsolutePath.StartsWith(legacyUploads, StringComparison.Ordinal)))
            {
                var file = uri.AbsolutePath[(uri.AbsolutePath.LastIndexOf("/uploads/", StringComparison.Ordinal) + 9)..].Split('/');
                if (file.Length != 2 || file[0].Length != 32 || !file[0].All(Uri.IsHexDigit) ||
                    file[1].Length == 0 || !file[1].All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '-' or '_') ||
                    file[1] is "." or "..") break;
                uri = new Uri($"{GitLabApi}/uploads/{file[0]}/{file[1]}");
            }
            if (gitLab && !uri.AbsoluteUri.StartsWith(GitLabApi + "/", StringComparison.Ordinal) &&
                !uri.AbsoluteUri.StartsWith(ReleasesPage + "/", StringComparison.Ordinal)) break;
        }
        throw new IOException("Unexpected release download redirect.");
    }

    private static async Task SaveAssetAsync(HttpResponseMessage response, ReleaseAsset asset, string path, IProgress<int> progress,
        CancellationToken cancellationToken)
    {
        response.EnsureSuccessStatusCode();
        await using var source = await response.Content.ReadAsStreamAsync(cancellationToken);
        await using var output = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, useAsync: true);
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var buffer = new byte[81920];
        long total = 0;
        int previous = -1;
        int read;
        while ((read = await source.ReadAsync(buffer, cancellationToken)) != 0)
        {
            total += read;
            if (total > asset.Size) throw new InvalidDataException("Update package is larger than expected.");
            hash.AppendData(buffer, 0, read);
            await output.WriteAsync(buffer.AsMemory(0, read), cancellationToken);
            int percent = (int)(total * 100 / asset.Size);
            if (percent != previous) progress.Report(percent);
            previous = percent;
        }
        if (total != asset.Size ||
            !CryptographicOperations.FixedTimeEquals(hash.GetHashAndReset(), Convert.FromHexString(asset.Sha256)))
            throw new InvalidDataException("Update package did not match the release manifest digest.");
    }

}
