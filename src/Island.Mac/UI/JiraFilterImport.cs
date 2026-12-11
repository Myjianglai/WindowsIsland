using Avalonia.Controls;
using Island.App.Providers;

namespace Island.Mac;

internal sealed partial class IslandWindow
{
    private Control JiraFilterImporter(Func<Action<JiraSavedFilter>> captureTarget,Func<JiraClient>? clientFactory=null)
    {
        string? account=_jiraCredentials?.Username;
        int generation=_jiraLoginGeneration;
        var favorites=new ComboBox{PlaceholderText="选择 Jira 收藏过滤器",Width=300};
        var reference=new TextBox{Watermark="过滤器链接或 ID，例如 96003",Width=340};
        var feedback=Muted("支持 Jira 地址栏的 filter 链接、过滤器 ID。导入会保留原来的日期和状态条件。",11);
        bool busy=false;
        Button? load=null,importFavorite=null,importLink=null;

        void CheckAccount()
        {
            if(account is null||_jiraCredentials is null)throw new InvalidOperationException("请先登录 Jira，再导入过滤器。");
            if(_jiraCredentials.Username!=account||generation!=_jiraLoginGeneration)
                throw new InvalidOperationException("Jira 账号已切换，请重新打开此页面后导入。");
        }
        async Task Run(Func<JiraClient,Task> work)
        {
            if(busy)return;
            busy=true;
            load!.IsEnabled=importFavorite!.IsEnabled=importLink!.IsEnabled=favorites.IsEnabled=reference.IsEnabled=false;
            feedback.Text="正在读取 Jira 过滤器…";
            try{CheckAccount();await work(clientFactory?.Invoke()??Jira());}
            catch(Exception error){feedback.Text=FriendlyError(error);}
            finally
            {
                busy=false;
                load.IsEnabled=importFavorite.IsEnabled=importLink.IsEnabled=favorites.IsEnabled=reference.IsEnabled=true;
            }
        }
        async Task Import(JiraClient client,string value)
        {
            // Keep the destination chosen when the user clicked import, even if it changes while loading.
            var apply=captureTarget();
            var filter=await client.SavedFilter(value,_lifetime.Token);
            CheckAccount();apply(filter);
            feedback.Text=$"已导入「{filter.Name}」的当前条件，请确认后查询或保存。";
        }
        load=ActionButton("读取收藏过滤器",()=>Run(async client=>
        {
            var items=await client.FavouriteFilters(_lifetime.Token);
            CheckAccount();favorites.ItemsSource=items;favorites.SelectedIndex=items.Length>0?0:-1;
            feedback.Text=items.Length>0?$"已读取 {items.Length} 个过滤器，选择后点击导入。":"当前账号没有收藏过滤器，可以粘贴链接或 ID 导入有权限的过滤器。";
        }));
        importFavorite=ActionButton("导入选中项",()=>Run(async client=>
        {
            if(favorites.SelectedItem is not JiraSavedFilter selected)throw new ArgumentException("请先读取并选择收藏过滤器。");
            await Import(client,selected.Id);
        }));
        importLink=ActionButton("从链接 / ID 导入",()=>Run(client=>Import(client,reference.Text??"")));
        return Card(new StackPanel{Spacing=5,Children={Text("从 Jira 过滤器导入",14),
            Muted("选择已有过滤器，或复制 Jira 地址栏链接，无需手写 JQL。保留原日期和状态；在 Jira 修改后可再次导入更新。",12),
            Row(favorites,load,importFavorite),Row(reference,importLink),feedback}},outline:true);
    }
}
