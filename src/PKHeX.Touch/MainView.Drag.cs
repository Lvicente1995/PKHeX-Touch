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
    readonly DispatcherTimer holdTimer = new() { Interval = TimeSpan.FromMilliseconds(250) };
    readonly DispatcherTimer dragTick = new() { Interval = TimeSpan.FromMilliseconds(50) };
    readonly Canvas dragOverlay = new() { IsHitTestVisible = false, ClipToBounds = true };
    IPointer? dragPointer;
    SaveFile? dragSave;
    Button? heldButton;
    PKM? heldPokemon;
    (int Box,int Slot,bool Occupied) dragSource;
    Point dragStart, dragPosition;
    bool dragging;
    Button? highlighted, dimmed;
    IBrush? previousBackground;
    double previousOpacity;
    Control? floatingSprite;
    int hoverDirection;
    long hoverStart;
    string dragName = "";

    void InitDrag()
    {
        // Capture on MainView, not a slot or a container rebuilt when switching boxes.
        AddHandler(InputElement.PointerPressedEvent, DragPressed, RoutingStrategies.Tunnel, true);
        AddHandler(InputElement.PointerMovedEvent, DragMoved, RoutingStrategies.Tunnel, true);
        AddHandler(InputElement.PointerReleasedEvent, DragReleased, RoutingStrategies.Tunnel, true);
        PointerCaptureLost += (_,e) => {
            if (dragging && ReferenceEquals(e.Pointer,dragPointer) && !ReferenceEquals(e.Pointer.Captured,this))
            { CancelDrag(); status.Text = "Touch interrupted. No changes."; }
        };
        pages.SelectionChanged += (_,_) => { if (pages.SelectedIndex != 1 && dragPointer != null) CancelDrag(); };
        DetachedFromVisualTree += (_,_) => CancelDrag();
        holdTimer.Tick += (_,_) => BeginHeldDrag();
        dragTick.Tick += (_,_) => UpdateHeldDrag();
    }
    void AddDragHelp(SaveFile sav)
    {
        if (!EditorSession.SupportsBoxMove(sav) || session.IsDraft) return;
        boxes.Children.Add(new TextBlock { Text = "Tap to edit • Hold briefly to pick up • Drag to move or swap. Hold over ‹ / › to change boxes, or near the top/bottom edge to scroll. Party transfers may reset battle stats.", TextWrapping = TextWrapping.Wrap, FontSize = 12 });
    }
    Button DragSlot(Button b, PKM? pk, int box,int slot)
    {
        if (!session.IsDraft && session.Save is { } sav && EditorSession.SupportsBoxMove(sav) && (box >= 0 || EditorSession.SupportsPartyManagement(sav)))
        {
            // Register even disabled empty slots: geometric hit testing below handles them.
            // Their normal tap behavior remains unchanged.
            dragSlots[b] = (box,slot,pk is { Species: > 0 });
            b.PointerCaptureLost += (_,e) => {
                if (!dragging && ReferenceEquals(e.Pointer,dragPointer) && ReferenceEquals(b,heldButton)) CancelDrag();
            };
        }
        return b;
    }
    Button DragArrow(Button b,int delta) { dragArrows[b]=delta; return b; }
    ScrollViewer? BoxScroll() => boxes.GetVisualAncestors().OfType<ScrollViewer>().FirstOrDefault();
    bool ContainsPoint(Visual v, Point p)
    {
        var local = this.TranslatePoint(p,v);
        return v.IsVisible && local is Point q && new Rect(v.Bounds.Size).Contains(q);
    }
    Button? HitButton(Point p)
    {
        // Use layout bounds rather than InputHitTest: captured pointers and disabled empty
        // slots must not interfere with target detection. Reject off-viewport content.
        var scroll = BoxScroll();
        if (scroll == null || !ContainsPoint(scroll,p)) return null;
        foreach (var b in dragArrows.Keys) if (ContainsPoint(b,p)) return b;
        foreach (var b in dragSlots.Keys) if (ContainsPoint(b,p)) return b;
        return null;
    }
    bool CurrentDrag() => dragPointer != null && dragSave != null && ReferenceEquals(dragSave,session.Save) && !session.IsDraft && !busy && !pending && pages.SelectedIndex == 1;
    void DragPressed(object? sender, PointerPressedEventArgs e)
    {
        if (dragPointer != null)
        {
            if (!ReferenceEquals(e.Pointer,dragPointer)) { bool active = dragging; CancelDrag(); if (active) { e.PreventGestureRecognition(); e.Handled = true; status.Text = "Second touch cancelled movement. No changes."; } }
            return;
        }
        if (pages.SelectedIndex != 1 || session.IsDraft || busy || pending || session.Save is not { } sav) return;
        if (e.Pointer.Type != PointerType.Touch && !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        if (e.Source is not Visual v) return;
        var b = v.GetSelfAndVisualAncestors().OfType<Button>().FirstOrDefault();
        if (b == null || !dragSlots.TryGetValue(b,out var location) || !location.Occupied) return;
        var pk = location.Box < 0 ? sav.GetPartySlotAtIndex(location.Slot) : sav.GetBoxSlotAtIndex(location.Box,location.Slot);
        if (!pk.Valid) return;
        dragPointer = e.Pointer; dragSave = sav; dragSource = location;
        heldButton = b; heldPokemon = pk; dragName = pk.IsEgg ? "Egg" : EditorSession.SpeciesName(pk);
        dragStart = dragPosition = e.GetPosition(this);
        holdTimer.Stop(); holdTimer.Start();
        // Do not handle/capture the initial press: taps and ordinary scrolling stay native.
    }
    bool ExceedsHoldSlop(Point p)
    {
        double x = p.X-dragStart.X, y = p.Y-dragStart.Y;
        return x*x+y*y > 64;
    }
    void BeginHeldDrag()
    {
        holdTimer.Stop();
        if (!CurrentDrag() || heldButton == null || heldPokemon == null || ExceedsHoldSlop(dragPosition)) { CancelDrag(); return; }
        if (!dragSlots.TryGetValue(heldButton,out var location) || location != dragSource || !ReferenceEquals(HitButton(dragPosition),heldButton)) { CancelDrag(); return; }
        var pointer = dragPointer!;
        // The initial touch must still belong to the pressed button or its visual child.
        // If the ScrollViewer has taken capture, the user was scrolling instead.
        if (pointer.Captured is not Visual captured || !captured.GetSelfAndVisualAncestors().Any(x => ReferenceEquals(x,heldButton))) { CancelDrag(); return; }
        dragging = true; // ignore loss of the old button's capture during transfer
        pointer.Capture(this);
        if (!ReferenceEquals(pointer.Captured,this)) { CancelDrag(); status.Text = "Could not pick up Pokémon. Try holding again."; return; }
        floatingSprite = new Border { Background = Brush.Parse("#E7F0F6"), BorderBrush = Brush.Parse("#6889A0"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8), Padding = new Thickness(3), Opacity = .92, Child = SpriteCatalog.View(heldPokemon,64) };
        dragOverlay.Children.Add(floatingSprite);
        hoverDirection = 0; hoverStart = Environment.TickCount64;
        MarkSource(); UpdateFloatingSprite(); dragTick.Start();
        status.Text = $"Picked up {dragName}. Drag to a slot or hold over a box arrow.";
    }
    void UpdateFloatingSprite()
    {
        if (floatingSprite == null) return;
        if (this.TranslatePoint(dragPosition,dragOverlay) is not Point p) return;
        Canvas.SetLeft(floatingSprite,Math.Clamp(p.X-34,0,Math.Max(0,dragOverlay.Bounds.Width-70)));
        // Offset above the finger so the destination remains visible.
        Canvas.SetTop(floatingSprite,Math.Clamp(p.Y-82,0,Math.Max(0,dragOverlay.Bounds.Height-70)));
    }
    void MarkSource()
    {
        if (dimmed != null) dimmed.Opacity = previousOpacity;
        dimmed = null;
        if (!dragging) return;
        var source = dragSlots.FirstOrDefault(kv => kv.Value.Box == dragSource.Box && kv.Value.Slot == dragSource.Slot).Key;
        if (source != null) { dimmed = source; previousOpacity = source.Opacity; source.Opacity = .45; }
    }
    void ClearHighlight()
    {
        if (highlighted != null) highlighted.Background = previousBackground;
        highlighted = null; previousBackground = null;
    }
    void BeforeRenderDragBoxes()
    {
        ClearHighlight();
        if (dimmed != null) dimmed.Opacity = previousOpacity;
        dimmed = null;
        if (dragPointer != null && !dragging) CancelDrag();
        dragSlots.Clear(); dragArrows.Clear();
    }
    void DragMoved(object? sender,PointerEventArgs e)
    {
        if (!ReferenceEquals(e.Pointer,dragPointer)) return;
        dragPosition = e.GetPosition(this);
        if (!dragging)
        {
            if (ExceedsHoldSlop(dragPosition)) CancelDrag();
            return; // let native scroll gesture proceed
        }
        e.PreventGestureRecognition(); e.Handled = true;
        UpdateFloatingSprite(); UpdateTarget();
    }
    void UpdateTarget()
    {
        var hit = HitButton(dragPosition);
        if (ReferenceEquals(hit,highlighted)) return;
        ClearHighlight();
        if (hit != null && dragSlots.ContainsKey(hit)) { highlighted = hit; previousBackground = hit.Background; hit.Background = Brush.Parse("#F2D578"); }
    }
    void UpdateHeldDrag()
    {
        if (!dragging || !CurrentDrag() || !ReferenceEquals(dragPointer?.Captured,this)) { CancelDrag(); return; }
        var hit = HitButton(dragPosition);
        if (hit != null && dragArrows.TryGetValue(hit,out int direction))
        {
            long now = Environment.TickCount64;
            if (direction != hoverDirection) { hoverDirection = direction; hoverStart = now; }
            else if (now-hoverStart >= 750)
            {
                var sav = dragSave!;
                currentBox = (currentBox + direction + sav.BoxCount) % sav.BoxCount;
                hoverStart = now;
                RenderBoxes(); MarkSource();
                status.Text = $"Dragging {dragName} • Box {currentBox+1}.";
            }
            UpdateTarget(); return;
        }
        hoverDirection = 0;
        var scroll = BoxScroll();
        if (scroll != null && ContainsPoint(scroll,dragPosition) && this.TranslatePoint(dragPosition,scroll) is Point p)
        {
            double edge = Math.Min(36,scroll.Bounds.Height/4);
            double delta = p.Y < edge ? -14 : p.Y > scroll.Bounds.Height-edge ? 14 : 0;
            if (delta != 0)
            {
                double max = Math.Max(0,scroll.Extent.Height-scroll.Viewport.Height);
                scroll.Offset = new Vector(scroll.Offset.X,Math.Clamp(scroll.Offset.Y+delta,0,max));
            }
        }
        UpdateTarget();
    }
    void DragReleased(object? sender,PointerReleasedEventArgs e)
    {
        if (!ReferenceEquals(e.Pointer,dragPointer)) return;
        if (!dragging) { CancelDrag(); return; } // normal short tap
        e.PreventGestureRecognition(); e.Handled = true;
        var hit = HitButton(e.GetPosition(this));
        var src = dragSource; bool current = CurrentDrag();
        var dest = hit != null && dragSlots.TryGetValue(hit,out var target) ? target : ((int Box,int Slot,bool Occupied)?)null;
        CancelDrag();
        if (!current) { status.Text = "Session changed. No movement."; return; }
        if (dest == null) { status.Text = "Dropped outside a slot. No changes."; return; }
        var d = dest.Value;
        if (src.Box == d.Box && src.Slot == d.Slot) { status.Text = "Returned to original slot. No changes."; return; }
        try
        {
            session.DragMove(src.Box,src.Slot,d.Box,d.Slot);
            if (d.Box >= 0) currentBox = d.Box;
            RenderEditor(); RenderBoxes(); status.Text = "Pokémon moved/swapped. Export save to keep changes.";
        }
        catch (Exception ex) { status.Text = "Move rejected: " + ex.Message; }
    }
    void CancelDrag()
    {
        var pointer = dragPointer; bool wasDragging = dragging;
        dragPointer = null; dragSave = null; heldButton = null; heldPokemon = null; dragging = false;
        holdTimer.Stop(); dragTick.Stop(); hoverDirection = 0; ClearHighlight();
        if (dimmed != null) dimmed.Opacity = previousOpacity;
        dimmed = null; dragOverlay.Children.Clear(); floatingSprite = null;
        // Never release another control's capture when cancelling a pending hold.
        if (wasDragging && pointer != null && ReferenceEquals(pointer.Captured,this)) pointer.Capture(null);
    }
}
