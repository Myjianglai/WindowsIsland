#if DEBUG
using Avalonia;
using Island.App.Persistence;

namespace Island.Mac;

internal sealed partial class IslandWindow
{
    // Native regression: headless rendering has scale 1 and cannot reproduce the Retina coordinate mismatch.
    internal async Task CheckNativePlacement()
    {
        using(var shortcuts=new MacAgentHotKeys(_=>{}))
            Console.WriteLine($"Native AI shortcuts registered: {shortcuts.Registered}");
        Console.WriteLine($"Native foreground app PID available: {MacAgentPlatform.ForegroundPid()>0}");
        foreach(var screen in Screens.All)
        {
            ClearWindowPlacement();ShowCompact();
            Position=new PixelPoint(screen.WorkingArea.X+80,screen.WorkingArea.Y+100);
            await Task.Delay(300);
            Console.WriteLine($"Screen {screen.DisplayName}: render={RenderScaling}, desktop={DesktopScaling}, bounds={screen.WorkingArea}");
            for(int i=0;i<6;i++)
            {
                // Exercise the same release/save path as dragging, including odd window widths and user scale.
                _prefs=_prefs with{Scale=i%2==0?100:120};
                _placement=null;ResizeIsland(211+i,35);
                Position=new PixelPoint(screen.WorkingArea.X+80+i*13,screen.WorkingArea.Y+100+i*7);
                await Task.Delay(30);
                var moved=Position;_dragging=true;FinishWindowMove();
                for(int refresh=0;refresh<8;refresh++){ResizeIsland(211+i,35);await Task.Delay(15);}
                if(Position!=moved)throw new Exception($"Position drift after drag/save on {screen.DisplayName}: {moved} -> {Position}");
                var persisted=Load<MacWindowPlacement>("window-position.json");
                _placement=persisted;ResizeIsland(211+i,35);await Task.Delay(30);
                if(Position!=moved)throw new Exception("Restoring saved position caused drift");
            }
            // Expanded/compact round trips must not accumulate displacement of the compact anchor.
            _prefs=_prefs with{Scale=100};_placement=null;ResizeIsland(350,34);
            Position=new PixelPoint(screen.WorkingArea.X+120,screen.WorkingArea.Y+140);await Task.Delay(30);
            var compact=Position;_dragging=true;FinishWindowMove();
            for(int i=0;i<5;i++){ResizeIsland(720,460);await Task.Delay(30);ResizeIsland(350,34);await Task.Delay(30);}
            if(Position!=compact)throw new Exception("Expand/collapse accumulated position drift");
            Console.WriteLine($"PASS native drag, refresh, saved anchor, scale and resize cycles on {screen.DisplayName}");
        }
        Console.WriteLine("Native position checks passed; isolated test data, no Jira or user settings accessed.");
    }
}
#endif
