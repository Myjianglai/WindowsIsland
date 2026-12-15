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
            if (!_prefs.WheelPages || _navButtons.Count == 0 || e.Delta.Y == 0 || _expanded && !_navigation.IsPointerOver) return;
            Expand();
            var pages = _navButtons.Keys.ToList();
            SelectPage(pages[(pages.IndexOf(_page) + pages.Count - Math.Sign(e.Delta.Y)) % pages.Count]);
            e.Handled = true;
        };
        PointerEntered+=(_,_)=>{if (!_expanded && _movePointer is null && _prefs.HoverSeconds > 0)
        {
            _hoverExpand.Interval = TimeSpan.FromSeconds(_prefs.HoverSeconds);
            _hoverExpand.Start();
        }};
        PointerExited+=(_,_)=>_hoverExpand.Stop();
        _hoverExpand.Tick+=(_,_)=>
        {
            _hoverExpand.Stop();
            if(!_expanded&&_root.IsPointerOver&&_movePointer is null){Expand();Activate();}
        };
        AddHandler(PointerPressedEvent,OnIslandPointerPressed,RoutingStrategies.Bubble);
        AddHandler(PointerMovedEvent,OnIslandPointerMoved,RoutingStrategies.Bubble);
        AddHandler(PointerReleasedEvent,OnIslandPointerReleased,RoutingStrategies.Bubble);
        PointerCaptureLost+=(_,_)=>FinishWindowMove();
        Deactivated+=(_,_)=>{if(_expanded && _prefs.CollapseOnBlur)_focusCollapse.Start();};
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
