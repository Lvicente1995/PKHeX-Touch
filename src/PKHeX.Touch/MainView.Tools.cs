using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using PKHeX.Core;
namespace PKHeX.Touch;
public sealed partial class MainView
{
    void AddV034Tools(PKM pk)
    {
        if (ShowdownText.Supported(pk))
        {
            editor.Children.Add(Row(Button("Apply Showdown Attributes", ShowShowdownImport), Button("Copy Showdown Set", () => {
                if (pending) throw new InvalidOperationException("Apply or revert pending changes first.");
                return CopyText(ShowdownText.Export(pk));
            })));
        }
        if (!session.IsDraft && !session.IsPartySelection && session.Box >= 0 && session.CanEdit && session.Save is { } sav && EditorSession.SupportsBoxMove(sav))
            editor.Children.Add(Button("Move / swap PC slot…", ShowBoxMove));
    }
    Task ShowShowdownImport()
    {
        if (pending || !session.CanEdit) throw new InvalidOperationException("Select an editable Pokémon and apply or revert pending fields first.");
        var source = session.Entity!;
        var sav = session.Save;
        var panel = new StackPanel { Spacing = 8 };
        var text = new TextBox { AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, MinHeight = 160, Watermark = "Paste one Showdown set" };
        var result = new TextBlock { TextWrapping = TextWrapping.Wrap };
        PKM? preview = null;
        var apply = Button("Apply preview", () => {
            if (pending || !ReferenceEquals(source,session.Entity) || !ReferenceEquals(sav,session.Save) || preview == null) throw new InvalidOperationException("Preview is stale. Preview again.");
            session.Apply(preview.Clone()); RenderEditor(); RenderBoxes(); status.Text = "Set applied in memory. Export to keep changes."; return Task.CompletedTask;
        });
        apply.IsEnabled = false;
        text.TextChanged += (_,_) => { preview=null; apply.IsEnabled=false; result.Text=""; };
        panel.Children.Add(new TextBlock { Text = "Showdown single-set import • PK3/PK8/PK9 base forms", FontWeight = FontWeight.Bold });
        panel.Children.Add(new TextBlock { Text = "Use a matching Pokémon or create a matching draft first. The set changes battle data, not encounter/OT metadata or HOME tracker. Unspecified fields are retained except held item (none if omitted). In an EV or IV line, omitted stats default to 0 or 31 respectively. A move list replaces all four moves. Unsupported lines such as Tera Type are rejected. Gen III PID-linked fields and IVs must match the existing Pokémon; use Generate Legal Pokémon to generate different values. Legality is not guaranteed.", TextWrapping = TextWrapping.Wrap });
        panel.Children.Add(text);
        panel.Children.Add(Row(Button("Preview set", () => {
            preview=null; apply.IsEnabled=false;
            if (pending || !ReferenceEquals(source,session.Entity) || !ReferenceEquals(sav,session.Save)) throw new InvalidOperationException("Selection changed.");
            preview=ShowdownText.Import(source,text.Text ?? "");
            result.Text=DatabaseService.Report(preview,sav); apply.IsEnabled=true; return Task.CompletedTask;
        }), apply, Button("Cancel", () => { editor.Children.Remove(panel); return Task.CompletedTask; })));
        panel.Children.Add(result); editor.Children.Insert(0,panel); status.Text = "Paste your set at the top of Editor."; return Task.CompletedTask;
    }
    Task ShowBoxMove()
    {
        if (pending || session.IsDraft || session.IsPartySelection) throw new InvalidOperationException("Select a PC Pokémon and apply or revert changes first.");
        var sav=session.Save ?? throw new InvalidOperationException("Open a save first.");
        var entity=session.Entity;
        var panel=new StackPanel { Spacing=5 };
        var box=new ComboBox { ItemsSource=Enumerable.Range(1,sav.BoxCount).Select(i=>$"Box {i}").ToArray(), SelectedIndex=session.Box, HorizontalAlignment=HorizontalAlignment.Stretch };
        var slot=new ComboBox { ItemsSource=Enumerable.Range(1,sav.BoxSlotCount).Select(i=>$"Slot {i}").ToArray(), SelectedIndex=session.Slot, HorizontalAlignment=HorizontalAlignment.Stretch };
        var summary=new TextBlock { TextWrapping=TextWrapping.Wrap };
        void Refresh() {
            if (box.SelectedIndex<0 || slot.SelectedIndex<0) return;
            var target=sav.GetBoxSlotAtIndex(box.SelectedIndex,slot.SelectedIndex);
            summary.Text=target.Species==0 ? "Destination empty — move." : $"Destination contains {EditorSession.SpeciesName(target)} — swap both Pokémon.";
        }
        box.SelectionChanged+=(_,_)=>Refresh(); slot.SelectionChanged+=(_,_)=>Refresh(); Refresh();
        panel.Children.Add(new TextBlock { Text="Choose destination", FontWeight=FontWeight.Bold });
        panel.Children.Add(box); panel.Children.Add(slot); panel.Children.Add(summary);
        panel.Children.Add(Row(Button("Confirm move / swap", () => {
            if (pending || !ReferenceEquals(sav,session.Save) || !ReferenceEquals(entity,session.Entity)) throw new InvalidOperationException("Selection changed.");
            return SlotOperation(()=>session.MoveBoxSelection(box.SelectedIndex,slot.SelectedIndex),"PC slots updated.");
        }),Button("Cancel",()=>{editor.Children.Remove(panel);return Task.CompletedTask;})));
        editor.Children.Insert(0,panel); status.Text="Choose the destination at the top of Editor.";return Task.CompletedTask;
    }
}
