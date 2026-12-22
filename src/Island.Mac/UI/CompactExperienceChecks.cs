#if DEBUG
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;
using Island.App.Providers;
using System.Runtime.InteropServices;

namespace Island.Mac;

internal sealed partial class IslandWindow
{
    private async Task CheckCompactExperience(string directory)
    {
        var prefs=_prefs;
        try
        {
            _prefs=prefs with{IdleAutoFold=true,IdleSeconds=8,Design=null,Interaction=null};
            _macTucked=false;Expand();_lastInteraction=Environment.TickCount64;
            UpdateIdleFold(_lastInteraction+7_999,false);
            if(!_expanded||_macTucked)throw new Exception("Idle fold happened before configured interval");
            _dialogOpen=true;UpdateIdleFold(_lastInteraction+9_000,false);
            if(!_expanded)throw new Exception("Idle fold closed an active dialog");
            _dialogOpen=false;_pendingActions=1;UpdateIdleFold(_lastInteraction+9_000,false);
            if(!_expanded)throw new Exception("Idle fold interrupted an operation");
            _pendingActions=0;UpdateIdleFold(_lastInteraction+9_000,false);
            if(_expanded||!_macTucked||Height>10&&Width>10)throw new Exception("Idle did not collapse the panel to an edge lip");
            _prefs=_prefs with{IdleAutoFold=false};_macTucked=false;Expand();_lastInteraction=Environment.TickCount64;
            UpdateIdleFold(_lastInteraction+120_000,false);
            if(!_expanded)throw new Exception("Disabled idle fold still collapsed the panel");
            ShowCompact();
            OpenSettings("消息");await Task.Delay(80);_settingsWindow!.UpdateLayout();
            _settingsScroll!.ScrollToEnd();await Task.Delay(80);_settingsWindow.UpdateLayout();
            var disconnect=_settingsBody.GetVisualDescendants().OfType<Button>().Single(b=>Equals(b.Content,"断开邮箱"));
            var origin=disconnect.TranslatePoint(default,_settingsScroll)!.Value;
            var end=disconnect.TranslatePoint(new Point(disconnect.Bounds.Width,disconnect.Bounds.Height),_settingsScroll)!.Value;
            if(origin.Y<0||end.Y>_settingsScroll.Bounds.Height+.5)throw new Exception("Mailbox actions are clipped at the end of the settings page");
            using(var image=new RenderTargetBitmap(new PixelSize((int)_settingsWindow.Width,(int)_settingsWindow.Height),new Vector(96,96)))
            {image.Render((Visual)_settingsWindow.Content!);image.Save(Path.Combine(directory,"settings-messages-complete.png"));}
            _settingsWindow.Close();
            Console.WriteLine("PASS configurable 8-second idle fold, dialog/operation protection, disable switch, and fully reachable mailbox actions");
        }
        finally{_prefs=prefs;_dialogOpen=false;_pendingActions=0;_macTucked=false;ShowCompact();}
    }

    [StructLayout(LayoutKind.Sequential)]private struct TestPoint{public double X,Y;}
    [DllImport("/System/Library/Frameworks/CoreGraphics.framework/CoreGraphics")]private static extern IntPtr CGEventCreate(IntPtr source);
    [DllImport("/System/Library/Frameworks/CoreGraphics.framework/CoreGraphics")]private static extern TestPoint CGEventGetLocation(IntPtr evt);
    [DllImport("/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation")]private static extern void CFRelease(IntPtr obj);

    private async Task CheckNativeHoverCorners(string directory)
    {
        var prefs=_prefs;var credentials=_jiraCredentials;var options=_settlement;var snapshot=_settlementSnapshot;
        var evt=CGEventCreate(IntPtr.Zero);var cursor=CGEventGetLocation(evt);CFRelease(evt);
        string script=Path.Combine(directory,"move-pointer.swift");
        await File.WriteAllTextAsync(script,"""
            import Foundation
            import CoreGraphics
            guard CGPreflightPostEventAccess() else { exit(2) }
            let point=CGPoint(x:Double(CommandLine.arguments[1])!, y:Double(CommandLine.arguments[2])!)
            CGEvent(mouseEventSource:nil, mouseType:.mouseMoved, mouseCursorPosition:point, mouseButton:.left)!.post(tap:.cghidEventTap)
            """);
        bool pointerOwned=true;
        async Task Move(double x,double y)
        {
            _ = await MacServices.Run("/usr/bin/swift",script,x.ToString(System.Globalization.CultureInfo.InvariantCulture),y.ToString(System.Globalization.CultureInfo.InvariantCulture));
            var probe=CGEventCreate(IntPtr.Zero);var actual=CGEventGetLocation(probe);CFRelease(probe);
            if(Math.Abs(actual.X-x)>2||Math.Abs(actual.Y-y)>2)
            {
                pointerOwned=false;
                throw new IOException("BLOCKED: native pointer moved away from the injected target; stop input automation and recheck in an idle desktop session");
            }
        }
        var screen=Screens.Primary!;var area=screen.WorkingArea;
        var backing=new Window{Title="Island rendering backdrop",Width=450,Height=450,Background=SolidColorBrush.Parse("#448B66"),
            SystemDecorations=SystemDecorations.None,Topmost=true,ShowInTaskbar=false};
        try
        {
            _prefs=prefs with{IdleAutoFold=false,Clock=false,Scale=100,CompactWidth=0,CompactOrder=null,CompactWidgets=null,CompactJiraSettlement=true,
                Material="磨砂",Shape="刘海",Interaction=new Island.Core.IslandInteraction{Trigger="点击",Tuck=false},
                Design=new Island.Core.IslandDesign{Material="磨砂",CompactRadius=18}};
            _jiraCredentials=new("native-corners-preview","fixture-only");_settlement=new(Role:JiraSettlementRole.Development);
            var period=JiraSettlementPeriod.At(DateTime.Now);_settlementRestKey=null;
            _settlementSnapshot=new(_jiraCredentials.Username,_settlement.Key(period),9,60,DateTimeOffset.Now);
            backing.Show();
            foreach(string material in new[]{"纯色","磨砂"})
            foreach(string edge in new[]{"左侧","顶部"})
            {
                _prefs=_prefs with{Material=material,Design=_prefs.Design! with{Material=material}};
                var point=edge=="左侧"?new PixelPoint(area.X+2,area.Y+220):new PixelPoint(area.X+area.Width/2,area.Y+2);
                ShowCompact();SnapWindowToEdge(point);Activate();await Task.Delay(100);UpdateLayout();
                backing.Position=new PixelPoint(Position.X,Position.Y);Activate();
                for(int turn=0;turn<3;turn++)
                foreach(bool inside in new[]{false,true,false})
                {
                    await Move(inside?Position.X+Width*DesktopScaling/2:area.X+700,inside?Position.Y+Height*DesktopScaling/2:area.Y+500);
                    for(int wait=0;wait<10&&_root.IsPointerOver!=inside;wait++)await Task.Delay(50);
                    UpdateLayout();
                    if(_root.IsPointerOver!=inside)
                    {
                        var probe=CGEventCreate(IntPtr.Zero);var actual=CGEventGetLocation(probe);CFRelease(probe);
                        throw new Exception($"Native hover injection did not reach the test window: {material}/{edge}, expected={inside}, expanded={_expanded}, pointer={actual.X},{actual.Y}, window={Position} {Width}x{Height}, scale={DesktopScaling}");
                    }
                    string file=Path.Combine(directory,$"native-{(material=="纯色"?"solid":"blur")}-{(edge=="顶部"?"top":"side")}-{(inside?"hover":"outside")}.png");
                    await MacServices.Run("/usr/sbin/screencapture","-x","-o","-l",MacDockWindow.WindowNumber(this).ToString(),file);
                    using var pixels=SkiaSharp.SKBitmap.Decode(file);
                    int x=pixels.Width-1,y=pixels.Height-1;
                    if(pixels.GetPixel(x,y).Alpha>8 || edge=="左侧"&&pixels.GetPixel(x,0).Alpha>8)
                        throw new Exception($"Native blur is visible outside rounded corners: {edge}, hover={inside}");
                }
            }
            _prefs=_prefs with{IdleAutoFold=true,IdleSeconds=1,Interaction=null};
            await Move(area.X+700,area.Y+500);_lastInteraction=Environment.TickCount64;_idleFold.Start();
            await Task.Delay(1_300);
            if(!_macTucked||_expanded)throw new Exception("Native idle timer did not fold the island");
            await Move(Position.X+Width*DesktopScaling/2,Position.Y+Height*DesktopScaling/2);await Task.Delay(250);
            if(_macTucked)throw new Exception("Native mouse hover did not restore idle-folded metrics");
            _idleFold.Stop();
            Console.WriteLine("PASS real native idle timer and mouse-hover recovery");
            Console.WriteLine("PASS real macOS solid/blur window screenshots: three mouse-enter/exit cycles on side and top, transparent outer corners");
        }
        finally
        {
            _idleFold.Stop();backing.Close();
            if(pointerOwned)await Move(cursor.X,cursor.Y);
            _prefs=prefs;_jiraCredentials=credentials;_settlement=options;_settlementSnapshot=snapshot;_macTucked=false;ShowCompact();
        }
    }
}
#endif
