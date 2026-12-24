using Avalonia.Controls;
using Avalonia.Platform.Storage;
using Island.App.UI;
using Island.App.Persistence;
using R=Island.App.UI.Reimbursement;
namespace Island.Mac;
internal sealed partial class IslandWindow
{
    private void StoragePanel()
    {
        async Task<string?> Choose()=> (await _settingsWindow!.StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions())).FirstOrDefault()?.TryGetLocalPath();
        SettingsSection("配置与缓存");
        AddSettingsNote(LocalDataStore.DirectoryPath);
        _settingsBody.Children.Add(ActionButton("更换位置 · 重启后迁移",async()=>{
            if(await Choose() is {} folder){MacStorage.Plan(folder);RenderSettings("本地存储");}
        }));
        if(MacStorage.Pending!="")AddSettingsRow(MacStorage.Pending,Flat("取消迁移",()=>{MacStorage.Cancel();RenderSettings("本地存储");}));
        if(MacStorage.Previous!="")AddSettingsRow("旧目录备份："+MacStorage.Previous,ActionButton("清理已验证的旧副本",async()=>{
            var matches=MacStorage.Matches().ToArray();
            if(matches.Length==0){SettingsFeedback("没有可清理的副本");return;}
            if(!await ConfirmClaim(_settingsWindow!,"清理旧副本",Text($"共 {matches.Length} 个已迁移且内容一致的文件。"),"确认清理"))return;
            var current=MacStorage.Matches().ToHashSet();
            foreach(var path in matches.Where(current.Contains))File.Delete(path);
            SettingsFeedback("已保留未迁移或内容不同的文件");
        }));
        SettingsSection("报销凭证 · 按 yyyyMM 归档");
        AddSettingsNote(R.ProofRoot);
        _settingsBody.Children.Add(Row(ActionButton("打开目录",()=>MacServices.Open(R.ProofRoot)),ActionButton("更换并移动",async()=>{
            if(await Choose() is {} folder){await R.MoveProofs(Path.Combine(folder,"IslandClaims"));RenderSettings("本地存储");}
        })));
        if(R.StorageError!=""){AddSettingsNote(R.StorageError);return;}
        var plan=new ProofCleanup(R.D,R.ProofRoot);
        var keys=plan.Entries.Select(e=>e.Month).Distinct().ToArray();
        var list=new ComboBox{ItemsSource=keys.Concat(keys.Where(k=>k.Length==6).Select(k=>k[..4]).Distinct()).Append("全部").ToArray(),SelectedIndex=0};
        AddSettingsRow("按月份、年份或全部清理",Row(list,ActionButton("清理凭证与记录",async()=>{
            var key=(string)list.SelectedItem!;
            var months=keys.Where(k=>key=="全部"||k.StartsWith(key)).ToHashSet();
            var files=plan.Entries.Where(x=>months.Contains(x.Month)&&x.File!="").ToArray();
            if(months.Count==0||!await ConfirmClaim(_settingsWindow!,"永久删除报销记录",Text($"{key} · {files.Length} 个文件，{files.Sum(x=>x.Bytes)/1024} KB，包含已提交记录。"),"永久删除"))return;
            if(R.busy||plan.Root!=R.ProofRoot)throw new IOException("请刷新后重试");
            int kept=plan.Delete(months,R.Save);RenderSettings("本地存储");DrawClaims();UpdateClaimEntry();SettingsFeedback($"已清理，未能移除 {kept} 个文件");
        })));
    }
    private void ClaimSettings()
    {
        var d=R.D;
        _settingsBody.Children.Add(AgentTabs(["邮箱与提醒","报销平台","环境检测"],_claimSection,s=>{_claimSection=s;RenderSettings("AI 报销");}));
        TextBox Field(string title,string text,bool password=false)
        {
            var field=new TextBox{Width=300,Text=password?"":text,Watermark=password&&text!=""?"已保存 · 留空保持不变":"",PasswordChar=password?'●':'\0'};
            AddSettingsRow(title,field);return field;
        }
        if(_claimSection=="环境检测")
        {
            AddSettingsNote("使用 macOS 自带 Vision、PDFKit 和登录钥匙串。");
            _settingsBody.Children.Add(ActionButton("一键检测",async()=>{
                var result=await MacServices.Run("/usr/bin/osascript","-l","JavaScript","-e","ObjC.import('Vision'); ObjC.import('PDFKit'); $.VNRecognizeTextRequest.alloc.init && $.PDFDocument.alloc.init ? 'OCR 与 PDF 可用' : '请更新 macOS'");
                SettingsFeedback(result+(R.ScanReady?" · 已配置扫描":" · 请配置扫描邮箱"));
            }));return;
        }
        if(_claimSection=="报销平台")
        {
            var names=AgentInventory.Tools.Select(x=>x.Id).Concat(["Orca","Paseo"]).Distinct().ToArray();
            var filter=Field("搜索 Agent","");
            var grid=new WrapPanel();_settingsBody.Children.Add(new ScrollViewer{MaxHeight=210,Content=grid});
            var selected=Text("");_settingsBody.Children.Add(selected);
            string current=names.FirstOrDefault(n=>d.Agents.All(a=>a.Agent!=n))??names[0];
            var type=new ComboBox{ItemsSource=new[]{"发票","付款凭证"}};
            AddSettingsRow("默认附件类型",type);
            var sender=Field("发件地址（可选）","");var keywords=Field("主题关键词（可选）","");
            type.SelectionChanged+=(_,_)=>{((Control)sender.Parent!.Parent!).IsVisible=((Control)keywords.Parent!.Parent!).IsVisible=type.SelectedIndex==0;};
            void Select(string name)
            {
                current=name;var a=d.Agents.Find(x=>x.Agent==name);selected.Text="当前平台    "+name;
                type.SelectedIndex=(a?.PaymentProof??_payment)?1:0;sender.Text=a?.Sender??"";keywords.Text=a?.Keywords??"";
            }
            void Gallery()
            {
                grid.Children.Clear();
                foreach(var name in names.Where(n=>n.Contains(filter.Text??"",StringComparison.OrdinalIgnoreCase)))
                {
                    var b=Flat("",()=>Select(name));b.Content=Row(AgentBrand(name),Text(name));b.Width=164;grid.Children.Add(b);
                }
            }
            filter.TextChanged+=(_,_)=>Gallery();Gallery();Select(current);
            _settingsBody.Children.Add(ActionButton("添加 / 更新",()=>{
                if(R.busy)throw new IOException("正在处理报销");
                var a=d.Agents.Find(x=>x.Agent==current)??new Claim{Agent=current};
                a.PaymentProof=type.SelectedIndex==1;a.Sender=a.PaymentProof?"":sender.Text!.Trim();a.Keywords=a.PaymentProof?"":keywords.Text!.Trim();
                if(!d.Agents.Contains(a))d.Agents.Add(a);R.Save();DrawClaims();UpdateClaimEntry();RenderSettings("AI 报销");SettingsFeedback("已保存 "+current);return Task.CompletedTask;
            }));
            foreach(var a in d.Agents)AddSettingsRow(a.Agent+" · "+(a.PaymentProof?"付款凭证":"发票"),Row(Flat("编辑",()=>Select(a.Agent)),ActionButton("移除",()=>{
                if(R.busy||d.Files.Any(f=>f.Agent==a.Agent))throw new IOException("正在处理或存在关联凭证");
                d.Agents.Remove(a);R.Save();DrawClaims();UpdateClaimEntry();RenderSettings("AI 报销");return Task.CompletedTask;
            })));
            return;
        }
        var email=Field("扫描发票邮箱",d.Email);var secret=Field("扫描授权码",d.Secret,true);
        var recipient=Field("报销接收邮箱",d.Recipient);var from=Field("发送邮箱（默认同扫描邮箱）",d.From);
        var password=Field("发送授权码",d.Password,true);var host=Field("IMAP 主机",d.Host);var smtp=Field("SMTP 主机",d.Smtp);
        var links=Row(Text("获取授权码",12));
        foreach(var provider in Island.Core.MailAuthorization.Providers)
        {
            var logo=new Avalonia.Media.DrawingGroup();
            foreach(var (color,path) in provider.Icon)
                logo.Children.Add(new Avalonia.Media.GeometryDrawing
                {
                    Brush=Avalonia.Media.Brush.Parse(color),Geometry=Avalonia.Media.StreamGeometry.Parse(path)
                });
            var button=Flat(provider.Name,()=>_ = MacServices.Open(provider.Url));
            button.Content=new StackPanel
            {
                Orientation=Avalonia.Layout.Orientation.Horizontal,Spacing=5,
                Children={new Image{Source=new Avalonia.Media.DrawingImage(logo),Width=24,Height=17},Text(provider.Name,12)}
            };
            ToolTip.SetTip(button,provider.Hint);
            Avalonia.Automation.AutomationProperties.SetName(button,provider.Name+"获取授权码");
            links.Children.Add(button);
        }
        _settingsBody.Children.Add(links);
        var replyHost=Field("回复邮箱 IMAP（可选）",d.ReplyHost);
        var tax=Field("公司税号",d.Tax);
        var mode=new ComboBox{ItemsSource=new[]{"按小时","每天","每周"},SelectedIndex=d.Mode};
        var hours=new NumericUpDown{Minimum=1,Maximum=168,Value=d.Hours};var time=new TimePicker{ClockIdentifier="24HourClock",SelectedTime=d.Time};
        AddSettingsRow("扫描频率",Row(mode,hours,time));
        var days="日一二三四五六".Select((c,i)=>new CheckBox{Content=c.ToString(),IsChecked=(d.Day&(1<<i))!=0}).ToArray();
        var week=Row(days);_settingsBody.Children.Add(week);
        void Sync(){week.IsVisible=mode.SelectedIndex==2;hours.IsVisible=mode.SelectedIndex==0;time.IsVisible=!hours.IsVisible;}
        mode.SelectionChanged+=(_,_)=>Sync();Sync();
        var times=d.Reminders.Select(n=>new TimePicker{ClockIdentifier="24HourClock",SelectedTime=TimeSpan.FromMinutes(n)}).ToArray();
        AddSettingsRow("提前一天",Row(times[0],times[1]));AddSettingsRow("截止当天",Row(times[2],times[3]));
        _settingsBody.Children.Add(ActionButton("保存邮箱与提醒",()=>{
            if(R.busy)throw new IOException("请等待扫描结束");
            int mask=days.Select((x,i)=>x.IsChecked==true?1<<i:0).Sum();
            if(mode.SelectedIndex==2&&mask==0)throw new IOException("请选择星期");
            string scan=email.Text!.Trim(),send=string.IsNullOrWhiteSpace(from.Text)?scan:from.Text.Trim();
            string Secret(TextBox field,string address,string old,string key)
            {
                if(string.IsNullOrEmpty(field.Text))return old==address?key:"";
                R.Vault(address).Save(field.Text);return address;
            }
            if(!MimeKit.MailboxAddress.TryParse(recipient.Text??"",out _)||!MimeKit.MailboxAddress.TryParse(send,out _))throw new IOException("请检查收件和发件地址");
            if(scan!=""&&!MimeKit.MailboxAddress.TryParse(scan,out _))throw new IOException("请检查扫描邮箱");
            if(send==scan&&string.IsNullOrEmpty(secret.Text)&&!string.IsNullOrEmpty(password.Text))secret.Text=password.Text;
            d.Secret=Secret(secret,scan,d.Email,d.Secret);d.Password=send==scan?d.Secret:Secret(password,send,d.From,d.Password);
            d.Email=scan;d.From=send;d.Recipient=recipient.Text!.Trim();d.Tax=tax.Text!.Trim();
            string Server(string input,string account,string protocol)=>input.Trim()!=""?input.Trim():account.EndsWith("@hd123.com")?(protocol=="imap"?"imaphz":"smtphz")+".qiye.163.com":protocol+"."+account.Split('@').Last();
            d.Host=Server(host.Text!,scan,"imap");d.Smtp=Server(smtp.Text!,send,"smtp");d.ReplyHost=replyHost.Text!.Trim()!=""?replyHost.Text.Trim():send==scan?d.Host:"";
            d.Mode=mode.SelectedIndex;d.Hours=(int)(hours.Value??6);d.Day=mask;d.Time=time.SelectedTime??TimeSpan.FromHours(10);
            d.Reminders=times.Select((x,i)=>(int)(x.SelectedTime?.TotalMinutes??d.Reminders[i])).ToArray();
            R.Save();RenderSettings("AI 报销");SettingsFeedback("已保存到本机，授权码由登录钥匙串保管");return Task.CompletedTask;
        }));
    }
}
