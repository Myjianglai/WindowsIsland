#if DEBUG
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;
using Island.App.Providers;

namespace Island.Mac;

internal sealed partial class IslandWindow
{
    private async Task CheckCompactDockContent(string directory,bool native=false)
    {
        var prefs=_prefs;var credentials=_jiraCredentials;var settlement=_settlement;var snapshot=_settlementSnapshot;
        var rest=_settlementRest;var restKey=_settlementRestKey;var placement=_placement;var error=_jiraSyncError;
        var period=JiraSettlementPeriod.At(DateTime.Now);
        Directory.CreateDirectory(directory);
        try
        {
            _jiraCredentials=new("dock-content-preview","fixture-only");
            _settlement=new(Role:JiraSettlementRole.Development);
            _settlementRest=0;_settlementRestKey=_jiraCredentials.Username+"|"+period.Key;
            _settlementSnapshot=new(_jiraCredentials.Username,_settlement.Key(period),9,60,DateTimeOffset.Now);
            _jiraSyncError=null;
            _prefs=prefs with{Shape="刘海",Scale=100,CompactWidth=0,CompactHeight=38,Clock=true,Minimal=false,Design=null,Interaction=null,CompactJiraSettlement=true};
            var screens=native?Screens.All:Screens.All.Take(1).ToArray();
            foreach(var screen in screens)
            foreach(bool composed in new[]{false,true})
            {
                _prefs=_prefs with{CompactOrder=composed?new[]{"时间",JiraWidget}:null,CompactWidgets=composed?new[]{JiraWidget}:null};
                var area=screen.WorkingArea;
                for(int turn=0;turn<12;turn++)
                {
                    string edge=new[]{"左侧","顶部","右侧","顶部","底部","顶部"}[turn%6];
                    ShowCompact();
                    var point=edge switch
                    {
                        "左侧"=>new PixelPoint(area.X+2,area.Y+area.Height/2),
                        "右侧"=>new PixelPoint(area.Right-2,area.Y+area.Height/2),
                        "底部"=>new PixelPoint(area.X+area.Width/2,area.Bottom-2),
                        _=>new PixelPoint(area.X+area.Width/2,area.Y+2)
                    };
                    SnapWindowToEdge(point);await Task.Delay(50);UpdateLayout();
                    AssertHours(screen,edge);
                    var corners=_root.CornerRadius;var border=_root.BorderThickness;
                    _prefs=_prefs with{UseQuotaRing=!_prefs.UseQuotaRing,RingInitial=!_prefs.RingInitial};
                    SavePreferences();UpdateSummary();await Task.Delay(20);UpdateLayout();
                    AssertHours(screen,edge);
                    if(_root.CornerRadius!=corners||_root.BorderThickness!=border)throw new Exception("Quota settings changed island corners/border");
                    if(turn<2)
                    {
                        using var image=new RenderTargetBitmap(new PixelSize((int)Width,(int)Height),new Vector(96,96));
                        string name=$"compact-{(edge=="顶部"?"top":"side")}-{(native?"native":"headless")}-{(composed?"widgets":"hours")}-screen{Screens.All.ToList().IndexOf(screen)}.png";
                        image.Render(_root);image.Save(Path.Combine(directory,name));
                        using var pixels=SkiaSharp.SKBitmap.Decode(Path.Combine(directory,name));
                        var radius=_root.CornerRadius;
                        if(radius.BottomLeft>0 && pixels.GetPixel(0,pixels.Height-1).Alpha!=0 ||
                            radius.BottomRight>0 && pixels.GetPixel(pixels.Width-1,pixels.Height-1).Alpha!=0)
                            throw new Exception("Rounded corners contain opaque square pixels");
                    }
                    Expand();ShowCompact();await Task.Delay(30);UpdateLayout();AssertHours(screen,edge);
                }
                foreach(int scale in new[]{80,140})
                {
                    _prefs=_prefs with{Scale=scale};
                    SnapWindowToEdge(new PixelPoint(area.X+2,area.Y+area.Height/2));await Task.Delay(40);UpdateLayout();AssertHours(screen,"左侧");
                    SnapWindowToEdge(new PixelPoint(area.X+area.Width/2,area.Y+2));await Task.Delay(40);UpdateLayout();AssertHours(screen,"顶部");
                }
                _prefs=_prefs with{Scale=100};
                foreach(string material in new[]{"纯色","磨砂","流光"})
                foreach(string shape in new[]{"刘海","胶囊"})
                {
                    _prefs=_prefs with{Shape=shape,Design=new Island.Core.IslandDesign{Material=material,CompactRadius=12,RimWidth=2}};
                    SavePreferences();await Task.Delay(25);UpdateLayout();AssertHours(screen,"顶部");
                    var frame=_root.CornerRadius;var line=_root.BorderThickness;
                    _prefs=_prefs with{UseQuotaRing=!_prefs.UseQuotaRing};SavePreferences();UpdateSummary();await Task.Delay(25);UpdateLayout();
                    if(_root.CornerRadius!=frame||_root.BorderThickness!=line)throw new Exception("Quota chart settings changed themed shape");
                }
                _prefs=_prefs with{Shape="刘海",Design=null,Interaction=new Island.Core.IslandInteraction()};
                bool preview=_previewMode;
                _previewMode=false;AnimateMac(_root,"弹开");_previewMode=preview;
                ShowCompact();await Task.Delay(25);UpdateLayout();AssertHours(screen,"顶部");
                if(_root.RenderTransform is not null||_root.OpacityMask is not null)throw new Exception("Compact island retained an opening animation transform/mask");
                _prefs=_prefs with{Interaction=null};
                Console.WriteLine($"PASS visible upright Jira metrics, safe notch area, quota-setting corners and 12 dock/expand round trips: {screen.DisplayName}, widgets={composed}");
            }
        }
        finally
        {
            _prefs=prefs;_jiraCredentials=credentials;_settlement=settlement;_settlementSnapshot=snapshot;
            _settlementRest=rest;_settlementRestKey=restKey;_placement=placement;_jiraSyncError=error;ShowCompact();
        }

        void AssertHours(Avalonia.Platform.Screen screen,string edge)
        {
            string[] values=["9h","60h",JiraSettlementSnapshot.Format(period.DueHours(0))+"h"];
            var texts=_root.GetVisualDescendants().OfType<TextBlock>().ToArray();
            foreach(string value in values)
            {
                var text=texts.SingleOrDefault(t=>t.Text==value)??throw new Exception("Rendered Jira metric missing: "+value);
                var origin=text.TranslatePoint(default,_root)??throw new Exception("Metric detached from island");
                var end=text.TranslatePoint(new Point(text.Bounds.Width,text.Bounds.Height),_root)!.Value;
                if(!text.IsVisible||text.Bounds.Width<=0||text.Bounds.Height<=0||origin.X<0||origin.Y<0||end.X>_root.Bounds.Width+.5||end.Y>_root.Bounds.Height+.5)
                    throw new Exception($"Metric clipped at {edge}: {value} {origin}..{end} in {_root.Bounds.Size}");
                if(native&&edge=="顶部"&&_prefs.Shape=="刘海"&&Position.Y+origin.Y*DesktopScaling<screen.Bounds.Y+MacDockWindow.TopInset(this,screen))
                    throw new Exception("Jira text is hidden inside the physical camera notch");
            }
            if(edge is "左侧" or "右侧")
            {
                if(texts.Any(t=>t.Text is "已完成" or "已分配计划" or "应结算"))throw new Exception("Side summary should only show icons and numbers");
                if(_sideContent.RenderTransform is not null)throw new Exception("Side text was rotated");
            }
        }
    }
}
#endif
