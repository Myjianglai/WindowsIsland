using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Layout;
using Avalonia.Media;

namespace Island.Mac;

internal sealed partial class IslandWindow
{
    private Window? _macUpdateOffer;
    private bool _macUpdateBusy;
    private PreparedMacUpdate? _preparedMacUpdate;

    private static Window UpdateWindow(string title,Control content)
    {
        var window=new Window { Title=title,Width=510,SizeToContent=SizeToContent.Height,CanResize=false,ShowInTaskbar=false,Topmost=true,
            WindowStartupLocation=WindowStartupLocation.CenterScreen };
        window.Content=new Border { Padding=new Thickness(22),Background=SolidColorBrush.Parse("#111217"),
            BorderBrush=SolidColorBrush.Parse("#31323C"),BorderThickness=new Thickness(1),CornerRadius=new CornerRadius(12),
            Child=new StackPanel { Spacing=14,Children={Text(title,21),content} } };
        return window;
    }

    private void OfferMacUpdate(MacReleaseUpdates.Update selected)
    {
        if(_macUpdateOffer is not null||_macUpdateBusy||_preparedMacUpdate is not null)return;
        bool decided=false;
        var notes=new TextBox { Text=selected.Notes,IsReadOnly=true,AcceptsReturn=true,TextWrapping=TextWrapping.Wrap,MinHeight=90,MaxHeight=260 };
        var panel=new StackPanel { Spacing=10,Children={Text($"v{MacReleaseUpdates.Current} → v{selected.Version}",16),
            Muted("GitLab · macOS "+MacReleaseUpdates.Architecture),notes} };
        var offer=UpdateWindow("灵动岛有新版本",panel);
        void Defer(bool skip)
        {
            try { _updates.Decide(selected.Version,skip?null:DateTimeOffset.UtcNow.AddHours(6));decided=true;offer.Close(); }
            catch(Exception error){SettingsFeedback(FriendlyError(error));}
        }
        panel.Children.Add(Row(ActionButton("下载更新",async()=>
        {
            decided=true;offer.Close();await DownloadMacUpdate(selected,MacReleaseUpdates.Credential.Read<string>());
        }),Flat("稍后提醒",()=>Defer(false)),Flat("跳过此版",()=>Defer(true))));
        _macUpdateOffer=offer;
        offer.Closed+=(_,_)=>
        {
            _macUpdateOffer=null;
            if(!decided){try{_updates.Decide(selected.Version,DateTimeOffset.UtcNow.AddHours(6));}catch{}}
        };
        offer.Show();
    }

    private async Task DownloadMacUpdate(MacReleaseUpdates.Update selected,string? credential)
    {
        if(_macUpdateBusy)return;
        _macUpdateBusy=true;
        try
        {
            if(_preparedMacUpdate?.Version!=selected.Version)
            {
                var directory=Path.Combine(Island.App.Persistence.LocalDataStore.DirectoryPath,"Updates");Directory.CreateDirectory(directory);
                string archive=Path.Combine(directory,selected.FileName);
                using var cancellation=CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token);
                var progress=new ProgressBar { Minimum=0,Maximum=100,Height=7 };
                var state=Muted("正在从 GitLab 下载…");
                var panel=new StackPanel { Spacing=12,Children={Muted($"v{selected.Version} · 下载后校验 SHA-256 和应用签名"),progress,state} };
                var window=UpdateWindow("正在下载灵动岛更新",panel);
                panel.Children.Add(Flat("取消下载",cancellation.Cancel));
                bool finished=false;
                window.Closed+=(_,_)=>{if(!finished)cancellation.Cancel();};
                window.Show();
                try
                {
                    await MacReleaseUpdates.Download(selected,archive,credential,percent=>{progress.Value=percent;state.Text=$"已下载 {percent}%";},cancellation.Token);
                    cancellation.Token.ThrowIfCancellationRequested();state.Text="正在验证应用签名和架构…";
                    _preparedMacUpdate=await MacUpdateInstaller.Prepare(archive,selected.Version);
                    cancellation.Token.ThrowIfCancellationRequested();
                }
                finally {finished=true;window.Close();}
            }
            var prepared=_preparedMacUpdate!;
            var decision=new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            var errorText=Muted("");
            var readyBody=new StackPanel { Spacing=12,Children={Text($"v{selected.Version} 已下载并通过校验",16),
                Muted("安装会退出灵动岛、替换当前应用并重新启动。旧版应用保留为备份。"),errorText} };
            var ready=UpdateWindow("更新已就绪",readyBody);
            readyBody.Children.Add(Row(Flat("安装并重启",()=>
            {
                try { MacUpdateInstaller.Start(prepared);decision.TrySetResult(true);ready.Close();
                    (Application.Current?.ApplicationLifetime as IClassicDesktopStyleApplicationLifetime)?.Shutdown(); }
                catch(Exception error){errorText.Text=FriendlyError(error);}
            }),Flat("稍后安装",()=>ready.Close())));
            ready.Closed+=(_,_)=>decision.TrySetResult(false);ready.Show();await decision.Task;
        }
        finally {_macUpdateBusy=false;}
    }
}
