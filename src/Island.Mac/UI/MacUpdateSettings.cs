using Avalonia.Controls;
using Avalonia.Platform.Storage;
using static Island.Core.SettingsIconPaths;

namespace Island.Mac;

internal sealed partial class IslandWindow
{
    internal void OpenUpdateSettings() => OpenSettings("版本与更新");

    internal async Task<bool> HasMacUpdate()
    {
        try
        {
            var token = MacReleaseUpdates.Credential.Read<string>();
            return token is not null &&
                await MacReleaseUpdates.Check(token, _lifetime.Token) is { } update &&
                update.Version > MacReleaseUpdates.Current;
        }
        catch (Exception)
        {
            // Interactive checks provide details. A startup check must not disrupt the island.
            return false;
        }
    }

    private void RenderMacUpdateSettings()
    {
        var tokenBox = new TextBox { PasswordChar = '●', MaxLength = 512 };
        var status = Muted("");
        var credentialStatus = Muted("");
        var downloadProgress = new ProgressBar { Minimum = 0, Maximum = 100, Height = 6, IsVisible = false };
        string? token = null;
        MacReleaseUpdates.Update? asset = null;
        bool busy = false;

        var download = ActionButton("下载并校验 ZIP", async () =>
        {
            if (busy || asset is not { } selected || _settingsWindow is not { } window) return;
            busy = true;
            try
            {
                var file = await window.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
                {
                    SuggestedFileName = selected.FileName,
                    DefaultExtension = "zip",
                    FileTypeChoices = [new FilePickerFileType("ZIP 安装包") { Patterns = ["*.zip"] }]
                });
                if (file?.TryGetLocalPath() is not { } path) return;
                downloadProgress.Value = 0;
                downloadProgress.IsVisible = true;
                status.Text = "正在从 GitLab 下载…";
                await MacReleaseUpdates.Download(selected, path, token, percent => downloadProgress.Value = percent, _lifetime.Token);
                status.Text = "下载和校验完成。解压后退出当前应用，再用新版 Island.app 替换旧版。";
                try { await MacServices.Run("/usr/bin/open", "-R", "--", path); }
                catch (IOException) { }
            }
            catch (Exception ex) { status.Text = FriendlyError(ex); }
            finally { busy = false; }
        });
        download.IsEnabled = false;

        async Task Check(bool saveToken = false, bool forget = false)
        {
            if (busy || _previewMode) return;
            busy = true;
            asset = null;
            download.IsEnabled = false;
            downloadProgress.IsVisible = false;
            status.Text = "正在检查 GitLab 发布…";
            try
            {
                if (forget)
                {
                    MacReleaseUpdates.Credential.Delete();
                    tokenBox.Text = "";
                    credentialStatus.Text = "已移除令牌。";
                }
                if (saveToken)
                {
                    var candidate = tokenBox.Text?.Trim();
                    if (string.IsNullOrEmpty(candidate) || candidate.Length > 512 || candidate.Any(char.IsWhiteSpace))
                        throw new ArgumentException("请输入有效的 GitLab 访问令牌。");
                    asset = await MacReleaseUpdates.Check(candidate, _lifetime.Token);
                    MacReleaseUpdates.Credential.Save(candidate);
                    token = candidate;
                    tokenBox.Text = "";
                    credentialStatus.Text = "令牌已存入登录钥匙串。";
                }
                else
                {
                    token = MacReleaseUpdates.Credential.Read<string>();
                    if (!forget) credentialStatus.Text = token is null ? "尚未保存令牌。" : "令牌已存入登录钥匙串。";
                    asset = await MacReleaseUpdates.Check(token, _lifetime.Token);
                }

                status.Text = asset switch
                {
                    null => "GitLab 暂无包含校验清单的此架构 macOS 安装包。",
                    { Version: var version } when version > MacReleaseUpdates.Current => $"发现新版本 {version}。",
                    { Version: var version } when version == MacReleaseUpdates.Current => $"已是当前版本 {version}，也可重新下载。",
                    _ => $"当前运行版本高于 GitLab 预览包（{asset.Version}）。"
                };
                download.IsEnabled = asset is not null && asset.Version >= MacReleaseUpdates.Current;
            }
            catch (Exception ex)
            {
                status.Text = saveToken ? "更新检查未完成。" : FriendlyError(ex);
                if (saveToken || forget) credentialStatus.Text = FriendlyError(ex);
            }
            finally { busy = false; }
        }

        _settingsBody.Children.Add(SettingsCard(new StackPanel { Spacing = 11, Children =
        {
            SettingsCardHeader($"当前版本 v{MacReleaseUpdates.Current}",
                $"macOS · {MacReleaseUpdates.Architecture} · 通过 GitLab 检查并下载对应架构的 ZIP", RefreshIcon),
            Row(ActionButton("检查更新", () => Check()), download,
                ActionButton("打开 GitLab 发布页", () => MacServices.Open(MacReleaseUpdates.ReleasesPage))),
            downloadProgress, status
        } }));
        _settingsBody.Children.Add(SettingsCard(new StackPanel { Spacing = 11, Children =
        {
            SettingsCardHeader("GitLab 更新凭据", "私有项目需要具有读取权限的令牌，凭据保存在 macOS 登录钥匙串。", LockIcon),
            SettingsField("GitLab 访问令牌", tokenBox),
            Row(ActionButton("验证并保存", () => Check(saveToken: true)), ActionButton("移除令牌", () => Check(forget: true))),
            credentialStatus
        } }));
        _ = Check();
    }
}
