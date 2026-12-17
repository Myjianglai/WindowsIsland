using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Island.App.Persistence;

namespace Island.Mac;

internal sealed record MacWindowPlacement(int CenterX,int Top);

internal sealed partial class IslandWindow
{
    [System.Runtime.InteropServices.DllImport("/System/Library/Frameworks/CoreGraphics.framework/CoreGraphics")]
    private static extern ulong CGEventSourceFlagsState(int sourceState);

    private bool PreviewShortcutHeld()
    {
        if (!OperatingSystem.IsMacOS()) return false;
        ulong flags = CGEventSourceFlagsState(0);
        return (flags & (1UL << 20)) == 0 && Interaction.PreviewKeyDown(
            (flags & (1UL << 17)) != 0, (flags & (1UL << 18)) != 0, (flags & (1UL << 19)) != 0);
    }

    private MacWindowPlacement? _placement=Load<MacWindowPlacement>("window-position.json");
    private readonly DispatcherTimer _focusCollapse=new(){Interval=TimeSpan.FromMilliseconds(100)};
    private readonly DispatcherTimer _hoverExpand=new(){Interval=TimeSpan.FromSeconds(2)};
    private PixelPoint _pressScreen,_pressWindow;
    private IPointer? _movePointer;
    private bool _dragging;

    private static bool IsWindowBackground(object? source)
    {
        if(source is not Visual visual)return false;
        // Text, cards and layout gaps are backgrounds; controls and their template children keep their gestures.
        return !visual.GetVisualAncestors().Prepend(visual).Any(item=>item is Avalonia.Controls.Button or TextBox or SelectingItemsControl or ToggleSwitch or NumericUpDown
            or ToggleButton or Slider or ScrollBar or CalendarDatePicker or Calendar or MenuBase or Thumb
            or SelectableTextBlock);
    }

    private void ConfigureWindowInteraction()
    {
        PointerPressed += (_, e) =>
        {
            if (_prefs.RightClickSettings && e.GetCurrentPoint(this).Properties.IsRightButtonPressed && IsWindowBackground(e.Source))
            { OpenSettings(); e.Handled = true; }
        };
        PointerWheelChanged += (_, e) =>
        {
            var options=Interaction;
            var modified=options.Modifier switch
            {
                "Ctrl"=>e.KeyModifiers==KeyModifiers.Control, "Alt"=>e.KeyModifiers==KeyModifiers.Alt,
                "Shift"=>e.KeyModifiers==KeyModifiers.Shift, "直接滚动"=>true,_=>false
            };
            if(_navButtons.Count==0 || e.Delta.Y==0 || !(modified || options.Wheel && (!_expanded||_navigation.IsPointerOver)))return;
            Expand();
            var pages = _navButtons.Keys.ToList();
            SelectPage(pages[(pages.IndexOf(_page) + pages.Count - Math.Sign(e.Delta.Y)) % pages.Count]);
            e.Handled = true;
        };
        PointerEntered+=(_,_)=>{
            _leaveTimer.Stop();
            _lastInteraction=Environment.TickCount64;
            if(_expanded || _movePointer!=null)return;
            ApplyIslandPalette();
            var options=Interaction;
            if(!_macTucked && options.Trigger=="点击")return;
            _hoverExpand.Interval=TimeSpan.FromMilliseconds(Math.Max(1,_macTucked?options.RevealDelay:options.HoverDelay));
            _hoverExpand.Start();
        };
        PointerExited+=(_,_)=>{
            _hoverExpand.Stop();
            _lastInteraction=Environment.TickCount64;
            if(_peekCard){_peekCard=false;UpdateSummary();}
            if(_expanded && (Interaction.CollapseFor(_page)=="鼠标离开" || _hoverOpened && Interaction.CollapseFor(_page)=="点击岛外"))
            {
                _leaveTimer.Interval=TimeSpan.FromMilliseconds(Math.Max(10,Interaction.LeaveDelay));
                _leaveTimer.Start();
            }
        };
        PointerPressed+=(_,_)=>_hoverOpened=false;
        _leaveTimer.Tick+=(_,_)=>{
            if(_root.IsPointerOver||!_expanded){_leaveTimer.Stop();return;}
            if(_dialogOpen||_movePointer!=null||_todoEditing||HasOpenIslandPopup())return;
            _leaveTimer.Stop();
            ShowCompact();
        };
        _hoverExpand.Tick+=(_,_)=>
        {
            _hoverExpand.Stop();
            if(_expanded||!_root.IsPointerOver||_movePointer!=null)return;
            if(_macTucked)
            {
                _macTucked=false;_revealed=true;UpdateSummary();
                if(!Interaction.ExpandOnReveal)return;
            }
            else if(Interaction.RequiresPreviewKey()&&!_peekCard)
            {
                if (!PreviewShortcutHeld())
                {
                    _hoverExpand.Interval=TimeSpan.FromMilliseconds(45);
                    _hoverExpand.Start();
                    return;
                }
                _peekCard=true;UpdateSummary();
                if(Interaction.PreviewDelay>0 && _peekCard)
                {
                    _hoverExpand.Interval=TimeSpan.FromMilliseconds(Interaction.PreviewDelay);
                    _hoverExpand.Start();
                }
                return;
            }
            Expand();_hoverOpened=true;Activate();
        };
        KeyDown+=(_,e)=>{
            if(!_expanded || _dialogOpen || _todoEditing || e.Source is TextBox)return;
            if(e.Key==Key.Escape){MinimizeIsland();return;}
            var modifier=Interaction.PageKeys switch {"Alt"=>KeyModifiers.Alt,"Ctrl"=>KeyModifiers.Control,"Shift"=>KeyModifiers.Shift,_=>KeyModifiers.None};
            if(modifier==KeyModifiers.None || e.KeyModifiers!=modifier || _navButtons.Count==0)return;
            var pages=_navButtons.Keys.ToList();
            int index=e.Key switch {
                Key.Left=>(pages.IndexOf(_page)+pages.Count-1)%pages.Count,
                Key.Right=>(pages.IndexOf(_page)+1)%pages.Count,
                >=Key.D1 and <=Key.D9=>e.Key-Key.D1,_=>-1};
            if(index>=0 && index<pages.Count){SelectPage(pages[index]);e.Handled=true;}
        };
        Closed+=(_,_)=>_leaveTimer.Stop();
        AddHandler(PointerPressedEvent,OnIslandPointerPressed,RoutingStrategies.Bubble);
        AddHandler(PointerMovedEvent,OnIslandPointerMoved,RoutingStrategies.Bubble);
        AddHandler(PointerReleasedEvent,OnIslandPointerReleased,RoutingStrategies.Bubble);
        PointerCaptureLost+=(_,_)=>FinishWindowMove();
        Deactivated+=(_,_)=>{if(_expanded && Interaction.CollapseFor(_page)=="点击岛外")_focusCollapse.Start();};
        Activated+=(_,_)=>_focusCollapse.Stop();
        _focusCollapse.Tick+=(_,_)=>
        {
            CollapseAfterFocusLoss(IsActive);
        };
    }

    private void CollapseAfterFocusLoss(bool active)
    {
        if(active||!_expanded){_focusCollapse.Stop();return;}
        if(_movePointer is not null||_dialogOpen||HasOpenIslandPopup())return;
        _focusCollapse.Stop();ShowCompact();
    }

    private bool HasOpenIslandPopup()=>_root.GetVisualDescendants().Any(control=>
        control is ComboBox{IsDropDownOpen:true} or CalendarDatePicker{IsDropDownOpen:true}||
        control is Control{ContextMenu.IsOpen:true});

    private void OnIslandPointerPressed(object? sender,PointerPressedEventArgs e)
    {
        _hoverExpand.Stop();
        if(!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed||(_expanded&&!IsWindowBackground(e.Source)))return;
        if(e.ClickCount==2)
        {
            if(_expanded)ShowCompact();else{Expand();Activate();}
            e.Handled=true;return;
        }
        _pressScreen=this.PointToScreen(e.GetPosition(this));_pressWindow=Position;
        _movePointer=e.Pointer;e.Pointer.Capture(this);e.Handled=true;
    }

    private void OnIslandPointerMoved(object? sender,PointerEventArgs e)
    {
        if(_movePointer!=e.Pointer)return;
        var screen=this.PointToScreen(e.GetPosition(this));
        int dx=screen.X-_pressScreen.X,dy=screen.Y-_pressScreen.Y;
        if(!_dragging&&Math.Abs(dx)<4*DesktopScaling&&Math.Abs(dy)<4*DesktopScaling)return;
        _dragging=true;Position=new PixelPoint(_pressWindow.X+dx,_pressWindow.Y+dy);e.Handled=true;
    }

    private void OnIslandPointerReleased(object? sender,PointerReleasedEventArgs e)
    {
        if(_movePointer!=e.Pointer)return;
        FinishWindowMove();e.Pointer.Capture(null);e.Handled=true;
        if(!_expanded&&_root.IsPointerOver)_hoverExpand.Start();
    }

    private void FinishWindowMove()
    {
        _movePointer=null;
        if(!_dragging)return;
        _dragging=false;
        // Window.Position uses desktop coordinates. Retina render pixels are a separate coordinate space.
        _placement=new(Position.X+(int)Math.Round(Width*DesktopScaling)/2,Position.Y);
        LocalDataStore.WriteProtected("window-position.json",_placement);
    }

    private void ClearWindowPlacement()
    {
        _placement=null;LocalDataStore.WriteProtected<MacWindowPlacement?>("window-position.json",null);
    }
}
