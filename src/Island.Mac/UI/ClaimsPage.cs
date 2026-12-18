using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Platform.Storage;
using Avalonia.Media;
using Island.App.UI;
using Island.App.Persistence;
using R=Island.App.UI.Reimbursement;
namespace Island.Mac;

internal sealed partial class IslandWindow
{
    private Window? _claimWindow;
    private DateTime _claimMonth=DateTime.Today;
    private readonly StackPanel _proofs=new(){Spacing=10};
    private readonly StackPanel _claimActions=new(){Spacing=8};
    private readonly TextBlock _claimStatus=Muted("");
    private Button? _claimEntry;
    private string? _expandedClaim;
    private string _claimSection="邮箱与提醒";
    private bool _payment;
    private bool _claimEdited;

    private Button ClaimEntry()
    {
        _claimEntry=Flat("",()=>OpenClaims(R.Reminder()!=""));
        UpdateClaimEntry();
        return _claimEntry;
    }
    private void UpdateClaimEntry()
    {
        if(_claimEntry==null)return;
        string reminder=R.Reminder();
        string m=R.Key(reminder!=""?DateTime.Today.AddMonths(-1):DateTime.Today);
        var count=R.Missing(m);
        var state=reminder!=""?reminder:R.Reimbursed(m)?"已报销":R.D.Sent.ContainsKey(m)?"已提交":count>0?$"{count} 笔待确认":R.D.Agents.Count==0?"":"已确认";
        var label=Text("AI 报销",14);label.Foreground=Brushes.CornflowerBlue;
        var status=Text(state+"  ›",12);status.Foreground=reminder!=""||count>0?Brushes.IndianRed:Brushes.MediumSeaGreen;
        _claimEntry.Content=Row(label,status);
    }
    private void OpenClaims(bool previous=false)
    {
        if(_claimWindow!=null){_claimWindow.Activate();return;}
        _claimMonth=previous?DateTime.Today.AddMonths(-1):DateTime.Today;
        var frame=new DockPanel{Margin=new Thickness(20)};
        DockPanel.SetDock(_claimActions,Dock.Bottom);frame.Children.Add(_claimActions);
        var scroll=new ScrollViewer{Content=_proofs};
        frame.Children.Add(scroll);
        var w=_claimWindow=new Window{Title="AI 报销",Width=690,Height=760,MinWidth=570,MinHeight=470,Content=frame};
        w.Closed+=(_,_)=>{frame.Children.Clear();scroll.Content=null;_claimWindow=null;};
        DrawClaims();w.Show();
    }
    private async Task ClaimRun(Func<Task> operation)
    {
        if(R.busy)return;
        R.busy=true;_claimStatus.Text="正在处理…";
        _proofs.IsEnabled=_claimActions.IsEnabled=false;
        try{await operation();R.Save();}
        catch(Exception e){R.D.Status=e.Message;}
        finally{R.busy=false;_proofs.IsEnabled=_claimActions.IsEnabled=true;DrawClaims();UpdateClaimEntry();}
    }
    private static async Task<bool> ConfirmClaim(Window owner,string title,Control content,string action)
    {
        var dialog=new Window{Title=title,Width=550,SizeToContent=SizeToContent.Height,MaxHeight=650,WindowStartupLocation=WindowStartupLocation.CenterOwner};
        var stack=new StackPanel{Spacing=14,Margin=new Thickness(22),Children={Text(title,18),content}};
        var actions=Row(Button("关闭",()=>dialog.Close(false)));
        if(action!="")actions.Children.Add(Button(action,()=>dialog.Close(true)));
        stack.Children.Add(actions);dialog.Content=new ScrollViewer{Content=stack};
        return await dialog.ShowDialog<bool>(owner);
    }
    private void ReviewMail(bool send)
    {
        if(_claimEdited){_claimStatus.Text="请先确认修改的附件";return;}
        _=ClaimRun(()=>ClaimMail(send));
    }
    private async Task ClaimMail(bool send)
    {
        if(_claimEdited){_claimStatus.Text="请先确认修改的附件";R.D.Status=_claimStatus.Text;return;}
        var m=R.Key(_claimMonth);
        var files=R.D.Files.Where(x=>x.Month==m).ToList();
        var (body,names)=R.Describe(m,files);
        var panel=new StackPanel{Spacing=9,Children={Text(R.MailSubject,22),Muted("发件人    "+R.D.From),Muted("收件人    "+R.D.Recipient),Text($"附件（{files.Count}）")}};
        foreach(var name in names)panel.Children.Add(Card(Text(name),true));
        panel.Children.Add(Text(body,15));
        if(await ConfirmClaim(_claimWindow!,send?"确认发送整月报销邮件":"报销邮件预览",panel,send?"确认发送":"")&&send)await R.Send(m,files);
    }
    private async Task Upload(Claim a,string m,bool paste)
    {
        if(paste)
        {
            using var img=await _claimWindow!.Clipboard!.TryGetBitmapAsync()??throw new IOException("请先复制图片");
            using var data=new MemoryStream();img.Save(data);await R.Import(a,m,data.ToArray());return;
        }
        var files=await _claimWindow!.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions{AllowMultiple=true,
            FileTypeFilter=[new FilePickerFileType("PDF / 图片"){Patterns=["*.pdf","*.jpg","*.jpeg","*.png","*.bmp"]}]});
        foreach(var file in files)if(file.TryGetLocalPath() is {} path)await R.Import(a,m,await File.ReadAllBytesAsync(path));
    }
    private void DrawClaims()
    {
        if(_claimWindow==null)return;
        var d=R.D;var m=R.Key(_claimMonth);
        bool future=_claimMonth.Year*12+_claimMonth.Month>DateTime.Today.Year*12+DateTime.Today.Month;
        bool past=!future&&m!=R.Key(DateTime.Today)&&!(DateTime.Today.Day<=3&&m==R.Key(DateTime.Today.AddMonths(-1)));
        var files=d.Files.Where(f=>f.Month==m).ToList();
        _claimEdited=false;
        _proofs.Children.Clear();_claimActions.Children.Clear();
        void Change(int n){if(R.busy||future&&n>0)return;_claimMonth=_claimMonth.AddMonths(n);_expandedClaim=null;DrawClaims();}
        _proofs.Children.Add(SettingRow("AI 报销",Row(Flat("‹",()=>Change(-1)),Text(_claimMonth.ToString("yyyy年MM月"),18),Flat("›",()=>Change(1)),Flat("设置",()=>OpenSettings("AI 报销")))));
        decimal total=files.Sum(f=>f.Effective);
        _proofs.Children.Add(Text($"¥ {total:N2}     ·    "+(past?"历史记录":future?"下月暂存，暂不可提交":R.Reminder()!=""&&m!=R.Key(DateTime.Today)?R.Reminder():$"{R.Missing(m)} 项待补充"),20));
        if(past&&files.Count==0)_proofs.Children.Add(Muted("这个月没有保存的凭证。"));
        var billable=files.Where(f=>f.Kind!="其他").ToList();
        if(!past&&billable.Count>0)
        {
            var amount=new TextBox{Text=total.ToString("F2"),Width=112};
            var allocation=new ComboBox{ItemsSource=billable.Select((f,i)=>$"{i+1} · {f.Description}").ToArray(),SelectedIndex=0,MaxWidth=260};
            _proofs.Children.Add(Row(amount,Muted("差额计入"),allocation,Button("修改总额",()=>_=ClaimRun(()=>
            {
                var item=billable[allocation.SelectedIndex];item.Amount=R.Adjusted(item.Amount,total,R.Money(amount.Text??""));item.Approved=false;return Task.CompletedTask;
            }))));
        }
        foreach(bool payment in new[]{false,true})
        {
            if(!past)_proofs.Children.Add(SettingRow(payment?"付款凭证":"发票",Flat("＋ 添加平台",()=>{_payment=payment;_claimSection="报销平台";OpenSettings("AI 报销");})));
            foreach(var a in d.Agents.Where(a=>a.PaymentProof==payment))
            {
                var list=files.Where(f=>f.Agent==a.Agent).ToList();
                if(past&&list.Count==0)continue;
                bool expanded=past||a.Agent==_expandedClaim;
                var state=a.Skip==m?"无费用":list.Count==0?"待补充":list.All(f=>f.Approved)?"已确认":"待核对";
                var box=new StackPanel{Spacing=10};
                box.Children.Add(Row(AgentBrand(a.Agent),Text($"{a.Agent}    ¥{list.Sum(f=>f.Effective):N2}    ·    {list.Count} 份    {state}",15),
                    Flat(expanded?"收起":"查看",()=>{_expandedClaim=expanded?null:a.Agent;DrawClaims();})));
                if(expanded&&!past)
                {
                    var tools=Row();
                    if(a.Skip!=m)
                    {
                        tools.Children.Add(Button("上传 PDF / 图片",()=>_=ClaimRun(()=>Upload(a,m,false))));
                        tools.Children.Add(Button("粘贴截图",()=>_=ClaimRun(()=>Upload(a,m,true))));
                        if(!payment)tools.Children.Add(ActionButton("复制开票资料",()=>_claimWindow.Clipboard!.SetTextAsync("上海海鼎信息工程股份有限公司\n"+d.Tax+"\n"+d.Email)));
                        DragDrop.SetAllowDrop(box,true);
                        box.AddHandler(DragDrop.DropEvent,(_,e)=>{
                            var paths=e.DataTransfer.TryGetFiles()?.Select(f=>f.TryGetLocalPath()).OfType<string>().ToArray()??[];
                            _=ClaimRun(async()=>{foreach(var path in paths)await R.Import(a,m,await File.ReadAllBytesAsync(path));});
                        });
                    }
                    if(list.Count==0)tools.Children.Add(Flat(a.Skip==m?"恢复":"本月无费用",()=>_=ClaimRun(()=>{a.Skip=a.Skip==m?"":m;return Task.CompletedTask;})));
                    box.Children.Add(tools);
                }
                if(expanded)foreach(var f in list)box.Children.Add(MacProof(f,list.IndexOf(f)+1,past));
                _proofs.Children.Add(Card(box,true));
            }
        }
        if(!past)
        {
            var actions=Row();
            if(!future&&!(DateTime.Today.Day==3&&m!=R.Key(DateTime.Today)))
                actions.Children.Add(Button("立即扫描邮箱",()=>_=ClaimRun(()=>R.Scan(_claimMonth))));
            actions.Children.Add(Button("预览邮件",()=>ReviewMail(false)));
            if(!future)
            {
                var send=Button("一键报销",()=>ReviewMail(true));
                send.IsEnabled=R.Missing(m)==0&&billable.Count>0&&files.All(f=>f.Approved&&!f.TestOnly);actions.Children.Add(send);
            }
            _claimActions.Children.Add(actions);
        }
        if(d.Sent.ContainsKey(m))_claimActions.Children.Add(Button("检查报销回复",()=>_=ClaimRun(R.Replies)));
        _claimStatus.Text=d.Replies.GetValueOrDefault(m,d.Status);
        _claimActions.Children.Add(_claimStatus);
    }
    private Control MacProof(Proof f,int index,bool past)
    {
        var format=Path.GetExtension(f.File).TrimStart('.').ToUpperInvariant();
        var badge=Text(format);badge.Foreground=format=="PDF"?Brushes.IndianRed:Brushes.CornflowerBlue;
        var box=new StackPanel{Spacing=9,Children={Row(badge,Text($"附件 {index:00} · {f.Kind} · {f.Description}"),ActionButton("查看",()=>MacServices.Open(f.File))),Muted(f.Note)}};
        if(past){box.Children.Add(Text($"¥{f.Effective:N2}"));return Card(box,true);}
        var kind=new ComboBox{ItemsSource=new[]{"发票","付款凭证","其他"},SelectedItem=f.Kind};
        var desc=new TextBox{Text=f.Description,Width=190,MaxLength=60};
        var amount=new TextBox{Text=f.Amount.ToString("F2"),Width=98};
        if(f.Foreign>0)
        {
            var fx=new TextBox{Watermark="汇率",Width=100};
            box.Children.Add(Row(Text($"原币 {f.Foreign}"),fx,Flat("折算人民币",()=>{if(decimal.TryParse(fx.Text,out var rate))amount.Text=(rate*f.Foreign).ToString("F2");})));
        }
        var confirm=Button(f.Approved?"已确认":"确认附件",()=>_=ClaimRun(()=>
        {
            var value=desc.Text?.Trim()??"";
            if(value==""||value.IndexOfAny(['【','】','/','\\',':','*','?','"','<','>','|'])>=0)throw new IOException("请填写有效附件说明");
            var type=(string)kind.SelectedItem!;
            f.Amount=type=="其他"?0:R.Money(amount.Text??"");f.Description=value;f.Kind=type;f.Approved=true;return Task.CompletedTask;
        }));
        void Edited(){_claimEdited=true;confirm.Content="确认修改";}
        amount.TextChanged+=(_,_)=>{if(amount.Text!=f.Amount.ToString("F2"))Edited();};
        desc.TextChanged+=(_,_)=>{if(desc.Text!=f.Description)Edited();};
        kind.SelectionChanged+=(_,_)=>{if(kind.SelectedItem?.ToString()!=f.Kind)Edited();};
        box.Children.Add(Row(kind,desc,amount,confirm));
        var line=Row(Flat("移除",()=>_=ClaimRun(async()=>{if(await ConfirmClaim(_claimWindow!,"移除附件",Text(f.Description),"确认移除"))R.D.Files.Remove(f);})));
        if(!f.Approved&&f.Amount==0)line.Children.Add(Flat("重新识别金额",()=>_=ClaimRun(()=>R.RetryAmount(f))));
        box.Children.Add(line);return Card(box,true);
    }
}
