using System.Text.Json;
using Avalonia.Controls;
using Avalonia.Platform.Storage;
using Island.App.Providers;

namespace Island.Mac;

internal sealed partial class IslandWindow
{
    private void RenderWorkspaceFavorites(StackPanel body,string account,Action<JiraSavedQuery> use)
    {
        var category=new ComboBox { MinWidth=145 };
        var sort=new ComboBox { ItemsSource=new[]{"最近收藏","使用最多","按名称"},SelectedIndex=0,MinWidth=140 };
        var search=new TextBox { Watermark="搜索收藏名称、分类或 JQL",MinWidth=250 };
        var feedback=Muted("");var list=new StackPanel { Spacing=8 };
        JiraSavedQuery[] Read()=>JiraQueryStore.List(account).Saved??[];
        void Save(JiraSavedQuery[] items)
        {
            if(_jiraCredentials?.Username!=account)throw new InvalidOperationException("账号已变更，请刷新工作区。");
            JiraQueryStore.SaveList(account,JiraQueryStore.List(account) with { Saved=items });
        }
        void Reload()
        {
            var selected=category.SelectedItem as string;
            var names=Read().Select(q=>q.Category).Distinct().Order().Prepend("全部收藏").ToArray();
            category.ItemsSource=names;category.SelectedItem=names.Contains(selected??"")?selected:names[0];Render();
        }
        void Render()
        {
            list.Children.Clear();
            var entries=Read().Where(q=>(category.SelectedIndex<=0||q.Category==(string?)category.SelectedItem)&&
                (q.Name+" "+q.Category+" "+q.Jql).Contains(search.Text?.Trim()??"",StringComparison.OrdinalIgnoreCase));
            var ordered=sort.SelectedIndex switch{1=>entries.OrderByDescending(q=>q.Uses),2=>entries.OrderBy(q=>q.Name),_=>entries.Reverse()};
            foreach(var entry in ordered)
            {
                var group=new TextBox { Text=entry.Category,MaxLength=32,Width=150,Watermark="分类" };
                list.Children.Add(Card(new StackPanel { Spacing=7,Children={Text("★ "+entry.Name,16),Muted(entry.Jql),
                    Row(group,Flat("保存分类",()=>
                    {
                        try{Save(Read().Select(q=>q.Name==entry.Name?q with{Category=string.IsNullOrWhiteSpace(group.Text)?"未分类":group.Text.Trim()}:q).ToArray());Reload();}
                        catch(Exception error){feedback.Text=FriendlyError(error);}
                    }),Muted($"运行 {entry.Uses} 次",11)),
                    Row(Flat("运行查询",()=>
                    {
                        try{Save(Read().Select(q=>q.Name==entry.Name?q with{Uses=q.Uses+1}:q).ToArray());use(entry);}
                        catch(Exception error){feedback.Text=FriendlyError(error);}
                    }),ActionButton("复制 JQL",async()=>{if(Clipboard is {}clipboard)await clipboard.SetTextAsync(entry.Jql);}),
                    Flat("取消收藏",()=>{try{Save(Read().Where(q=>q.Name!=entry.Name).ToArray());Reload();}catch(Exception error){feedback.Text=FriendlyError(error);}})) } },true));
            }
            if(list.Children.Count==0)list.Children.Add(Empty("没有匹配收藏","在全部任务中保存常用查询，或导入本地 JQL 配置。"));
        }
        body.Children.Add(Row(category,sort,search));
        body.Children.Add(Row(ActionButton("导入 JQL",async()=>
        {
            var files=await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions { AllowMultiple=false,
                FileTypeFilter=[new FilePickerFileType("JQL 收藏 JSON"){Patterns=["*.json"]}] });
            if(files.FirstOrDefault()?.TryGetLocalPath() is not {}path)return;
            if(new FileInfo(path).Length>2_000_000)throw new IOException("配置文件过大。");
            var imported=JsonSerializer.Deserialize<JiraSavedQuery[]>(await File.ReadAllTextAsync(path))??throw new IOException("配置为空。");
            Save(JiraQueryStore.MergeFavorites(Read(),imported));Reload();feedback.Text="已合并导入，同名项保留本机配置。";
        }),ActionButton("导出配置",async()=>
        {
            var file=await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions { SuggestedFileName="Jira-JQL.json" });
            if(file?.TryGetLocalPath() is {}path){await File.WriteAllTextAsync(path,JsonSerializer.Serialize(Read(),new JsonSerializerOptions{WriteIndented=true}));feedback.Text="本机收藏已导出。";}
        })));
        body.Children.Add(feedback);body.Children.Add(list);
        category.SelectionChanged+=(_,_)=>Render();sort.SelectionChanged+=(_,_)=>Render();search.TextChanged+=(_,_)=>Render();Reload();
    }
}
