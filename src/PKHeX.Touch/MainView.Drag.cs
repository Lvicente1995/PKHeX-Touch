using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using PKHeX.Core;
namespace PKHeX.Touch;
public sealed partial class MainView
{
    readonly Dictionary<Button,(int Box,int Slot,bool Occupied)> dragSlots = new();
    readonly Dictionary<Button,int> dragArrows = new();
    readonly DispatcherTimer dragHover = new() { Interval = TimeSpan.FromMilliseconds(750) };
    bool dragMode;
    IPointer? dragPointer;
    SaveFile? dragSave;
    (int Box,int Slot,bool Occupied) dragSource;
    Point dragStart, dragPosition;
    bool dragMoved;
    int dragDirection;
    Button? highlighted;
    IBrush? previousBackground;
    string dragName = "";

    void InitDrag()
    {
        boxes.AddHandler(InputElement.PointerPressedEvent, DragPressed, RoutingStrategies.Tunnel);
        boxes.AddHandler(InputElement.PointerMovedEvent, DragMoved, RoutingStrategies.Tunnel | RoutingStrategies.Bubble, true);
        boxes.AddHandler(InputElement.PointerReleasedEvent, DragReleased, RoutingStrategies.Tunnel | RoutingStrategies.Bubble, true);
        boxes.PointerCaptureLost += (_,e) => { if (ReferenceEquals(e.Pointer,dragPointer)) CancelDrag(); };
        pages.SelectionChanged += (_,_) => { if (pages.SelectedIndex != 1 && dragPointer != null) CancelDrag(); };
        DetachedFromVisualTree += (_,_) => CancelDrag();
        dragHover.Tick += (_,_) => {
            if (dragPointer == null || !ReferenceEquals(dragSave,session.Save) || pending || busy || pages.SelectedIndex != 1) { CancelDrag(); return; }
            var hit = HitButton(dragPosition);
            if (hit == null || !dragArrows.TryGetValue(hit,out int direction) || direction != dragDirection) { dragHover.Stop(); return; }
            var sav = dragSave!;
            currentBox = (currentBox + direction + sav.BoxCount) % sav.BoxCount;
            RenderBoxes(); status.Text = $"Dragging {dragName} • Box {currentBox+1}. Drop on a slot.";
        };
    }
    void AddDragToggle(SaveFile sav)
    {
        if (!EditorSession.SupportsBoxMove(sav) || session.IsDraft) return;
        var toggle = new CheckBox { Content = "Drag mode", IsChecked = dragMode };
        toggle.Click += (_,_) => { CancelDrag(); dragMode = toggle.IsChecked == true; RenderBoxes(); };
        boxes.Children.Add(toggle);
        if (dragMode) boxes.Children.Add(new TextBlock { Text = "Drag occupied slots to move or swap. Hold over ‹ / › to switch boxes. Turn off drag mode to scroll or edit. Party transfers may reset battle stats.", TextWrapping = TextWrapping.Wrap });
    }
    Button DragSlot(Button b, PKM? pk, int box,int slot)
    {
        if (dragMode && !session.IsDraft && session.Save is { } sav && EditorSession.SupportsBoxMove(sav) && (box >= 0 || EditorSession.SupportsPartyManagement(sav)))
        {
            // Empty controls must be hit-testable. Their click is suppressed in drag mode.
            b.IsEnabled = true; dragSlots[b] = (box,slot,pk is { Species: > 0 });
        }
        return b;
    }
    Button DragArrow(Button b,int delta) { dragArrows[b]=delta; return b; }
    Button? HitButton(Point point)
    {
        if (this.InputHitTest(point) is not Visual v) return null;
        return v.GetSelfAndVisualAncestors().OfType<Button>().FirstOrDefault();
    }
    void DragPressed(object? sender, PointerPressedEventArgs e)
    {
        if (!dragMode || session.IsDraft || busy || pending || dragPointer != null || !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        if (e.Source is not Visual v) return;
        var b = v.GetSelfAndVisualAncestors().OfType<Button>().FirstOrDefault();
        if (b == null || !dragSlots.TryGetValue(b,out var location)) return;
        e.Handled = true;
        if (!location.Occupied || session.Save is not { } sav) return;
        var pk = location.Box < 0 ? sav.GetPartySlotAtIndex(location.Slot) : sav.GetBoxSlotAtIndex(location.Box,location.Slot);
        if (!pk.Valid || pk.IsEgg) { status.Text = "Invalid or egg Pokémon cannot be dragged in this preview."; return; }
        dragPointer = e.Pointer; dragSave = sav; dragSource = location; dragName = EditorSession.SpeciesName(pk);
        dragStart = dragPosition = e.GetPosition(this); dragMoved = false;
        e.Pointer.Capture(boxes); status.Text = $"Dragging {dragName}. Release outside a slot to cancel.";
    }
    void ClearHighlight()
    {
        if (highlighted != null) highlighted.Background = previousBackground;
        highlighted = null; previousBackground = null;
    }
    void DragMoved(object? sender,PointerEventArgs e)
    {
        if (!ReferenceEquals(e.Pointer,dragPointer)) return;
        e.Handled = true; dragPosition = e.GetPosition(this);
        if (Math.Abs(dragPosition.X-dragStart.X) > 8 || Math.Abs(dragPosition.Y-dragStart.Y) > 8) dragMoved = true;
        if (!dragMoved) return;
        var hit = HitButton(dragPosition);
        if (hit != null && dragArrows.TryGetValue(hit,out int delta))
        {
            if (!dragHover.IsEnabled || dragDirection != delta) { dragHover.Stop(); dragDirection = delta; dragHover.Start(); }
        }
        else dragHover.Stop();
        if (!ReferenceEquals(hit,highlighted))
        {
            ClearHighlight();
            if (hit != null && dragSlots.ContainsKey(hit)) { highlighted = hit; previousBackground = hit.Background; hit.Background = Brush.Parse("#F2D578"); }
        }
    }
    void DragReleased(object? sender,PointerReleasedEventArgs e)
    {
        if (!ReferenceEquals(e.Pointer,dragPointer)) return;
        e.Handled = true;
        var hit = HitButton(e.GetPosition(this));
        var src = dragSource; var sav = dragSave; bool moved = dragMoved;
        var dest = hit != null && dragSlots.TryGetValue(hit,out var target) ? target : ((int Box,int Slot,bool Occupied)?)null;
        CancelDrag();
        if (!moved || dest == null || (src.Box == dest.Value.Box && src.Slot == dest.Value.Slot)) { status.Text = "Drag cancelled. No changes."; return; }
        if (busy || pending || session.IsDraft || !ReferenceEquals(sav,session.Save)) { status.Text = "Session changed. Drag cancelled."; return; }
        try
        {
            var d = dest.Value;
            session.DragMove(src.Box,src.Slot,d.Box,d.Slot);
            if (d.Box >= 0) currentBox = d.Box;
            RenderEditor(); RenderBoxes(); status.Text = "Pokémon moved/swapped. Export save to keep changes.";
        }
        catch (Exception ex) { status.Text = ex.Message; }
    }
    void CancelDrag()
    {
        var p = dragPointer; dragPointer = null; dragSave = null; dragMoved = false;
        dragHover.Stop(); ClearHighlight();
        if (p != null && ReferenceEquals(p.Captured,boxes)) p.Capture(null);
    }
}
