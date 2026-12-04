using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using PKHeX.Core;

namespace PKHeX.Touch;

public sealed partial class MainView : UserControl
{
    readonly EditorSession session = new();
    readonly StackPanel editor = new() { Spacing = 8 };
    readonly StackPanel boxes = new() { Spacing = 8 };
    readonly TextBlock status = new() { Text = "Open an exported save or Pokémon file.", TextWrapping = TextWrapping.Wrap };
    readonly TextBlock update = new() { Text = "Checking official releases…", TextWrapping = TextWrapping.Wrap };
    readonly Button official = new() { Content = "Official release notes", IsEnabled = false };
    readonly Button download = new() { Content = "Download Android update", IsEnabled = false };
    readonly List<Action<PKM>> edits = [];
    readonly TabControl pages;
    bool renderingBoxes;
    Uri? officialUri, apkUri;
    // Compare the current values with the last rendered entity instead of latching
    // UI events. Avalonia can raise change events as controls attach or rebuild.
    readonly List<Func<bool>> fieldChanges = [];
    bool pending => session.CanEdit && fieldChanges.Any(changed => changed());
    bool busy, checkedOnce;
    int currentBox;
    static readonly IBrush Blue = Brush.Parse("#DCE8F3");
    static readonly IBrush Green = Brush.Parse("#DCE9D9");
    static readonly IBrush Ink = Brush.Parse("#24374A");
    public MainView()
    {
        var heading = new TextBlock { Text = "PKHeX Touch", FontSize = 20, FontWeight = FontWeight.Bold, Foreground = Ink };
        var header = new StackPanel { Spacing = 2, Children = { heading, new TextBlock { Text = $"Unofficial Android port • Core {UpdateService.CoreRelease}", FontSize = 12 },
            Row(Button("Open", Open), Button("New Pokémon", NewPokemon), Button("Export save", Export)), Row(Button("Export PK", ExportPokemon), Button("Close", CloseSession), Button("Generate Legal Pokémon", ShowGenerateSet)) } };
        var settings = new StackPanel { Spacing = 12, Margin = new Thickness(8), Children = { new TextBlock { Text = $"App {UpdateService.PortRelease} / Core {UpdateService.CoreRelease}" }, update,
            Button("Check for updates", CheckUpdates), official, download,
            new TextBlock { Text = "Updates use the official Core release. Android builds require a configured signed release channel. Downloads open in your browser; Android verifies the package signature.", TextWrapping = TextWrapping.Wrap },
            new TextBlock { Text = "Original files are backed up privately and never overwritten by this preview. Export a copy, then test it in your game.", TextWrapping = TextWrapping.Wrap }, Button("Export a backup", ExportBackup) } };
        official.Click += async (_, _) => await Run(async () => { if (officialUri != null) await TopLevel.GetTopLevel(this)!.Launcher.LaunchUriAsync(officialUri); });
        download.Click += async (_, _) => await Run(async () => { if (pending || session.Changed || session.IsDraft) throw new InvalidOperationException("Export your work and close the session before updating."); if (apkUri != null) await TopLevel.GetTopLevel(this)!.Launcher.LaunchUriAsync(apkUri); });
        pages = new TabControl { ItemsSource = new[] { new TabItem { Header = "Editor", FontSize = 14, Content = Scroll(editor) }, new TabItem { Header = "Boxes", FontSize = 14, Content = Scroll(boxes) }, new TabItem { Header = "Updates", FontSize = 14, Content = Scroll(settings) }, new TabItem { Header = "Database", FontSize = 14, Content = Scroll(database) } } };
        var root = new DockPanel { Margin = new Thickness(12), LastChildFill = true };
        var top = new Border { Background = Blue, CornerRadius = new CornerRadius(8), Padding = new Thickness(6), Child = header };
        DockPanel.SetDock(top, Dock.Top); root.Children.Add(top);
        var bottom = new Border { Padding = new Thickness(8), Child = status, Background = Green, CornerRadius = new CornerRadius(6) };
        DockPanel.SetDock(bottom, Dock.Bottom); root.Children.Add(bottom); root.Children.Add(pages);
        Content = new Grid { Children = { root, dragOverlay } }; InitDrag(); RenderEditor(); RenderBoxes(); BuildDatabase();
        AttachedToVisualTree += async (_, _) => { if (!checkedOnce) { checkedOnce = true; await CheckUpdates(); } };
    }
    static ScrollViewer Scroll(Control c) => new() { Content = c, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
    static WrapPanel Row(params Control[] controls) { var r = new WrapPanel(); foreach (var c in controls) { c.Margin = new Thickness(0, 2, 6, 2); r.Children.Add(c); } return r; }
    Button Button(string text, Func<Task> action) { var b = new Button { Content = text, MinHeight = 36, Padding = new Thickness(8, 5) }; b.Click += async (_, _) => await Run(action); return b; }
    async Task Run(Func<Task> action) { if (busy) return; busy = true; try { await action(); } catch (Exception e) { status.Text = e.Message; } finally { busy = false; } }
    IStorageProvider Storage => TopLevel.GetTopLevel(this)?.StorageProvider ?? throw new InvalidOperationException("File picker unavailable.");
    async Task Open()
    {
        if (pending || session.Changed || (session.IsDraft && session.Save != null)) { status.Text = "Export your changes or close the current session first."; return; }
        var files = await Storage.OpenFilePickerAsync(new FilePickerOpenOptions { Title = "Open Pokémon save / entity", AllowMultiple = false });
        if (files.Count == 0) return;
        await using var stream = await files[0].OpenReadAsync();
        using var mem = new MemoryStream(); byte[] buf = new byte[65536]; int read;
        while ((read = await stream.ReadAsync(buf)) > 0) { if (mem.Length + read > 64 * 1024 * 1024) throw new InvalidDataException("File exceeds 64 MB."); mem.Write(buf, 0, read); }
        session.Open(mem.ToArray(), files[0].Name); currentBox = 0;
        RenderEditor(); RenderBoxes(); pages.SelectedIndex = session.Save is null ? 0 : 1;
        status.Text = $"Opened {session.FileName}. Original backed up.";
    }
    async Task<bool> SaveBytes(byte[] data, string name)
    {
        var file = await Storage.SaveFilePickerAsync(new FilePickerSaveOptions { Title = "Export a separate copy", SuggestedFileName = name });
        if (file is null) return false;
        if (string.Equals(file.Name, session.FileName, StringComparison.OrdinalIgnoreCase)) throw new InvalidOperationException("Choose a different file name to protect the original.");
        await using var stream = await file.OpenWriteAsync();
        if (stream.CanSeek) stream.SetLength(0);
        await stream.WriteAsync(data); await stream.FlushAsync();
        status.Text = $"Exported {file.Name}. Verify it before replacing any game save.";
        return true;
    }
    async Task Export() { if (pending) throw new InvalidOperationException("Apply or revert editor changes first."); if (session.FileName == "") throw new InvalidOperationException("Open a file first."); if (await SaveBytes(session.Export(), "edited-" + session.FileName)) session.MarkExported(); }
    async Task ExportPokemon() { if (pending) throw new InvalidOperationException("Apply editor changes first."); var pk = session.Entity ?? throw new InvalidOperationException("Select a Pokémon first."); if (await SaveBytes(session.ExportEntity(), pk.FileName) && session.Save == null) session.MarkExported(); }
    async Task ExportBackup() { var entries = Directory.Exists(EditorSession.BackupDirectory) ? Directory.GetFiles(EditorSession.BackupDirectory).OrderByDescending(File.GetLastWriteTimeUtc).ToArray() : []; if (entries.Length == 0) throw new InvalidOperationException("No backups yet."); await SaveBytes(await File.ReadAllBytesAsync(entries[0]), "backup-" + Path.GetFileName(entries[0])); }
    Task CheckUpdates() => DoCheck();
    async Task DoCheck() { update.Text = "Checking…"; official.IsEnabled = download.IsEnabled = false; try { var r = await UpdateService.CheckAsync(); update.Text = r.Message; officialUri = r.OfficialPage; apkUri = r.ApkPage; official.IsEnabled = officialUri != null; download.IsEnabled = apkUri != null; } catch (Exception e) { update.Text = "Update check failed; offline editing is available. " + e.Message; } }
    Task CloseSession()
    {
        if (!pending && !session.Changed && !(session.IsDraft && session.Save != null)) { CloseNow(); return Task.CompletedTask; }
        // Keep the existing field controls alive until the user explicitly confirms.
        pages.SelectedIndex = 0;
        var prompt = new StackPanel { Spacing = 5 };
        prompt.Children.Add(new TextBlock { Text = "Close and discard unexported changes? Your original file is unchanged.", TextWrapping = TextWrapping.Wrap });
        prompt.Children.Add(Row(Button("Discard and close", () => { CloseNow(); return Task.CompletedTask; }), Button("Cancel", () => { editor.Children.Remove(prompt); return Task.CompletedTask; })));
        editor.Children.Insert(0, prompt);
        status.Text = "Confirm closing at the top of Editor.";
        return Task.CompletedTask;
    }
    void CloseNow() { session.Reset(); RenderEditor(); RenderBoxes(); pages.SelectedIndex = 0; status.Text = "Session closed. Original file unchanged."; }
    async Task ImportPokemon()
    {
        if (pending || session.IsDraft) throw new InvalidOperationException("Apply or revert fields, or finish the existing draft first.");
        var files = await Storage.OpenFilePickerAsync(new FilePickerOpenOptions { Title = "Import individual Pokémon as draft", AllowMultiple = false });
        if (files.Count == 0) return;
        await using var stream = await files[0].OpenReadAsync();
        using var mem = new MemoryStream(); byte[] buffer = new byte[4096]; int read;
        while ((read = await stream.ReadAsync(buffer)) > 0) { if (mem.Length + read > 65536) throw new InvalidDataException("Pokémon file exceeds 64 KB."); mem.Write(buffer, 0, read); }
        session.ImportDraft(mem.ToArray(), files[0].Name); RenderEditor(); RenderBoxes(); pages.SelectedIndex = 0; status.Text = "Imported draft. Apply changes, then choose a party or PC destination.";
    }
    Task NewPokemon()
    {
        if (pending || (session.IsDraft && session.Save != null) || (session.Save == null && session.Changed)) throw new InvalidOperationException("Apply or revert pending fields, export standalone changes, or finish the existing draft first.");
        int fixedFormat = session.Save?.BlankPKM switch { PK3 => 0, PK8 => 1, PK9 => 2, null => -1, _ => -2 };
        if (fixedFormat == -2) throw new InvalidOperationException("New drafts in this save format are not supported yet.");
        pages.SelectedIndex = 0;
        fieldChanges.Clear(); edits.Clear(); editor.Children.Clear();
        editor.Children.Add(new TextBlock { Text = session.Save == null ? "New standalone Pokémon" : "New Pokémon in open save", FontSize = 20, FontWeight = FontWeight.Bold });
        editor.Children.Add(new TextBlock { Text = "Choose a species. This creates a draft, not a guaranteed legal encounter. Export it or insert it into an empty slot in the open save.", TextWrapping = TextWrapping.Wrap });
        var format = new ComboBox { ItemsSource = new[] { "Gen III (.pk3)", "Gen VIII (.pk8)", "Gen IX (.pk9)" }, SelectedIndex = Math.Max(0, fixedFormat), IsEnabled = fixedFormat < 0, HorizontalAlignment = HorizontalAlignment.Stretch };
        var species = new AutoCompleteBox { MinHeight = 42, FilterMode = AutoCompleteFilterMode.Contains, MinimumPrefixLength = 1 };
        Choice[] options = [];
        void Populate()
        {
            PKM template = format.SelectedIndex switch { 0 => new PK3(), 1 => new PK8(), _ => new PK9() };
            options = Enumerable.Range(1, Math.Min(GameInfo.Strings.specieslist.Length - 1, template.MaxSpeciesID)).Select(i => new Choice(i, GameInfo.Strings.specieslist[i])).ToArray();
            species.ItemsSource = options; species.Text = "";
        }
        format.SelectionChanged += (_, _) => Populate(); Populate();
        editor.Children.Add(format); Label(editor, "Search species"); editor.Children.Add(species);
        editor.Children.Add(Row(Button("Create draft", () => {
            var selected = options.FirstOrDefault(x => x.ToString() == species.Text);
            if (selected == null) throw new InvalidOperationException("Choose a species from the suggestions.");
            session.CreateDraft(format.SelectedIndex switch { 0 => 3, 1 => 8, _ => 9 }, (ushort)selected.Id);
            RenderEditor(); RenderBoxes(); status.Text = session.Save == null ? "Draft created. Check legality and export the Pokémon file." : "Draft created. Apply changes, then choose a party or PC destination."; return Task.CompletedTask;
        }), Button("Cancel", () => { RenderEditor(); return Task.CompletedTask; })));
        return Task.CompletedTask;
    }
    static string GameName(GameVersion v) => v.ToString() switch
    {
        "E" => "Emerald", "R" => "Ruby", "S" => "Sapphire", "FR" => "FireRed", "LG" => "LeafGreen",
        "D" => "Diamond", "P" => "Pearl", "Pt" => "Platinum", "HG" => "HeartGold", "SS" => "SoulSilver",
        "SW" => "Sword", "SH" => "Shield", "SL" => "Scarlet", "VL" => "Violet", _ => v.ToString()
    };
    void RenderBoxes()
    {
        renderingBoxes = true;
        try
        {
            BeforeRenderDragBoxes();
            boxes.Children.Clear(); boxes.Margin = new Thickness(2, 8);
            var sav = session.Save;
            if (sav == null) { boxes.Children.Add(new TextBlock { Text = "Open a save file to view PC boxes and party." }); return; }
            boxes.Children.Add(new TextBlock { Text = $"Pokémon {GameName(sav.Version)}", FontSize = 19, FontWeight = FontWeight.Bold });
            if (session.IsDraft) boxes.Children.Add(new TextBlock { Text = "Draft ready: tap the next empty party slot or an empty PC slot. Occupied PC slots are protected; party replacement requires confirmation.", TextWrapping = TextWrapping.Wrap });
            else boxes.Children.Add(Row(Button("Import Pokémon", ImportPokemon), Button("Search save", ShowSaveSearch)));
            AddDragHelp(sav);
            if (sav.HasParty)
            {
                int count = Math.Clamp(sav.PartyCount, 0, 6);
                bool canManage = EditorSession.SupportsPartyManagement(sav);
                boxes.Children.Add(new TextBlock { Text = $"Party • {count}/6", FontSize = 18, FontWeight = FontWeight.Bold });
                if (session.IsDraft && !canManage) boxes.Children.Add(new TextBlock { Text = "Party insertion is not enabled for this format yet.", TextWrapping = TextWrapping.Wrap });
                var party = new UniformGrid { Columns = 6, Background = Blue };
                for (int i = 0; i < 6; i++)
                {
                    int slot = i; var pk = i < count ? sav.GetPartySlotAtIndex(i) : null;
                    bool placing = session.IsDraft && canManage && slot <= count;
                    if (placing && slot < count)
                    {
                        var replace = Button("", () => ConfirmPartyReplace(slot));
                        replace.HorizontalAlignment = HorizontalAlignment.Stretch; replace.MinWidth = 0; replace.Height = 64; replace.VerticalAlignment = VerticalAlignment.Stretch; replace.Padding = new Thickness(0,2); replace.Margin = new Thickness(1);
                        replace.Content = new StackPanel { Children = { SpriteCatalog.View(pk!, 46), new TextBlock { Text = $"{slot+1}", HorizontalAlignment = HorizontalAlignment.Center } } };
                        party.Children.Add(replace);
                    }
                    else party.Children.Add(DragSlot(SlotButton(pk, slot, () => { if (placing) { session.InsertDraftParty(slot); status.Text = "Added to party. Export save to keep it."; } else session.SelectParty(slot); }, placing), pk, -1, slot));
                }
                boxes.Children.Add(party);
            }
            if (sav.BoxCount > 0)
            {
                currentBox = Math.Clamp(currentBox, 0, sav.BoxCount - 1);
                var selector = new ComboBox { ItemsSource = Enumerable.Range(0, sav.BoxCount).Select(i => $"{i+1}/{sav.BoxCount} · {(sav is IBoxDetailName named ? named.GetBoxName(i) : $"Box {i+1}")}").ToArray(), SelectedIndex = currentBox, MinWidth = 125 };
                selector.SelectionChanged += (_, _) => { if (renderingBoxes || selector.SelectedIndex < 0 || selector.SelectedIndex == currentBox) return; currentBox = selector.SelectedIndex; RenderBoxes(); };
                boxes.Children.Add(Row(DragArrow(Button("‹", () => Navigate(-1)), -1), selector, DragArrow(Button("›", () => Navigate(1)), 1)));
                var grid = new UniformGrid { Columns = sav.BoxSlotCount == 30 ? 6 : 5, Background = Green };
                for (int i = 0; i < sav.BoxSlotCount; i++)
                {
                    int slot = i; var pk = sav.GetBoxSlotAtIndex(currentBox, slot);
                    bool placing = session.IsDraft && pk.Species == 0;
                    grid.Children.Add(DragSlot(SlotButton(pk, slot, () => { if (placing) { session.InsertDraft(currentBox, slot); status.Text = "Draft inserted in memory. Export save to keep it."; } else session.Select(currentBox, slot); }, placing), pk, currentBox, slot));
                }
                boxes.Children.Add(grid);
            }
            Task Navigate(int delta) { currentBox = (currentBox + delta + sav.BoxCount) % sav.BoxCount; RenderBoxes(); return Task.CompletedTask; }
        }
        finally { renderingBoxes = false; }
    }
    Task ShowSaveSearch()
    {
        if (pending || session.IsDraft) throw new InvalidOperationException("Finish the draft or apply/revert fields first.");
        var sav = session.Save ?? throw new InvalidOperationException("Open a save first.");
        var panel = new StackPanel { Spacing = 5 };
        var query = new TextBox { Watermark = "Enter all or part of a name" };
        var field = new ComboBox { ItemsSource = new[] { "Any name", "Species", "Nickname", "Original trainer (OT)" }, SelectedIndex = 0, HorizontalAlignment = HorizontalAlignment.Stretch };
        var shiny = new CheckBox { Content = "Shiny only" };
        var results = new StackPanel { Spacing = 3 };
        var summary = new TextBlock { TextWrapping = TextWrapping.Wrap };
        panel.Children.Add(new TextBlock { Text = "Search all boxes and party", FontWeight = FontWeight.Bold });
        Label(panel, "Search field"); panel.Children.Add(field); panel.Children.Add(query); panel.Children.Add(shiny);
        panel.Children.Add(new TextBlock { Text = "OT means the Pokémon’s own original trainer, not necessarily the current save’s trainer. Clear Shiny only to include non-shiny Pokémon.", TextWrapping = TextWrapping.Wrap });
        panel.Children.Add(Row(Button("Search", () => {
            if (pending || session.IsDraft || !ReferenceEquals(sav, session.Save)) throw new InvalidOperationException("Session changed. Open search again.");
            var text = (query.Text ?? "").Trim();
            results.Children.Clear(); int count = 0;
            void Add(PKM pk, int box, int slot)
            {
                if (!SaveSearch.Matches(pk, text, (SaveSearchField)Math.Max(0, field.SelectedIndex), shiny.IsChecked == true)) return;
                var name = EditorSession.SpeciesName(pk);
                count++; if (count > 100) return;
                var location = box < 0 ? $"Party {slot+1}" : $"Box {box+1}, slot {slot+1}";
                var match = Button($"{name} • Lv. {pk.CurrentLevel} • {location}", () => {
                    if (pending || session.IsDraft || !ReferenceEquals(sav, session.Save)) throw new InvalidOperationException("Session changed. Search again.");
                    if (box < 0) session.SelectParty(slot); else { currentBox = box; session.Select(box, slot); }
                    RenderEditor(); RenderBoxes(); pages.SelectedIndex = 0; status.Text = $"Selected {location}."; return Task.CompletedTask;
                });
                match.Content = new TextBlock { Text = $"{name} • Lv. {pk.CurrentLevel} • {location}\nNickname: {pk.Nickname}\nOT: {pk.OriginalTrainerName}{(pk.IsShiny ? " • ★" : "")}", TextWrapping = TextWrapping.Wrap };
                match.HorizontalAlignment = HorizontalAlignment.Stretch;
                results.Children.Add(match);
            }
            if (sav.HasParty) for (int i = 0; i < Math.Clamp(sav.PartyCount,0,6); i++) Add(sav.GetPartySlotAtIndex(i), -1, i);
            for (int box = 0; box < sav.BoxCount; box++) for (int slot = 0; slot < sav.BoxSlotCount; slot++) Add(sav.GetBoxSlotAtIndex(box,slot),box,slot);
            summary.Text = count > 100 ? $"{count} matches. Showing first 100; narrow the search." : $"{count} matches.";
            return Task.CompletedTask;
        }), Button("Close search", () => { RenderBoxes(); return Task.CompletedTask; })));
        panel.Children.Add(summary); panel.Children.Add(results);
        boxes.Children.Clear(); boxes.Children.Add(panel); return Task.CompletedTask;
    }

    Task ConfirmPartyReplace(int slot)
    {
        if (pending) throw new InvalidOperationException("Apply or revert pending changes first.");
        var sav = session.Save ?? throw new InvalidOperationException("Open a save first.");
        var draft = session.Entity;
        var existing = sav.GetPartySlotAtIndex(slot);
        var prompt = new StackPanel { Spacing = 4 };
        prompt.Children.Add(new TextBlock { Text = $"Replace {EditorSession.SpeciesName(existing)} in party slot {slot+1}? The old Pokémon will be removed from this save copy.", TextWrapping = TextWrapping.Wrap });
        prompt.Children.Add(Row(Button("Replace", () => {
            if (pending || !session.IsDraft || !ReferenceEquals(draft, session.Entity) || !ReferenceEquals(sav, session.Save)) throw new InvalidOperationException("Draft changed. Select a destination again.");
            session.InsertDraftParty(slot, true); RenderEditor(); RenderBoxes(); pages.SelectedIndex = 0; status.Text = "Party Pokémon replaced. Export save to keep changes."; return Task.CompletedTask;
        }), Button("Cancel", () => { boxes.Children.Remove(prompt); return Task.CompletedTask; })));
        boxes.Children.Insert(0, prompt); status.Text = "Confirm replacement above the party."; return Task.CompletedTask;
    }
    Task SlotOperation(Action action, string message)
    {
        if (pending) throw new InvalidOperationException("Apply or revert pending changes first.");
        action(); if (session.Box >= 0) currentBox = session.Box;
        RenderEditor(); RenderBoxes(); status.Text = message + " Export save to keep changes."; return Task.CompletedTask;
    }
    Task ConfirmDeleteSelection()
    {
        if (pending) throw new InvalidOperationException("Apply or revert pending changes first.");
        var pk = session.Entity ?? throw new InvalidOperationException("Select a Pokémon first.");
        var prompt = new StackPanel { Spacing = 4 };
        prompt.Children.Add(new TextBlock { Text = $"Remove {EditorSession.SpeciesName(pk)} from this save copy?", TextWrapping = TextWrapping.Wrap });
        prompt.Children.Add(Row(Button("Delete Pokémon", () => {
            if (!ReferenceEquals(pk, session.Entity)) throw new InvalidOperationException("Selection changed.");
            return SlotOperation(session.DeleteSelection, "Pokémon removed.");
        }), Button("Cancel", () => { editor.Children.Remove(prompt); return Task.CompletedTask; })));
        editor.Children.Insert(0, prompt); status.Text = "Confirm deletion at the top of Editor."; return Task.CompletedTask;
    }

    Button SlotButton(PKM? pk, int slot, Action select, bool placing = false)
    {
        bool occupied = pk is { Species: > 0 };
        var b = Button("", () => { if (pending) throw new InvalidOperationException("Apply or revert pending changes first."); select(); RenderEditor(); RenderBoxes(); pages.SelectedIndex = 0; return Task.CompletedTask; });
        b.HorizontalAlignment = HorizontalAlignment.Stretch; b.HorizontalContentAlignment = HorizontalAlignment.Center;
        b.Padding = new Thickness(0, 2); b.MinWidth = 0; b.MinHeight = 0; b.Height = 64; b.VerticalAlignment = VerticalAlignment.Stretch; b.Margin = new Thickness(1); b.IsEnabled = placing || (occupied && !session.IsDraft);
        var content = new StackPanel { Spacing = 0, HorizontalAlignment = HorizontalAlignment.Center };
        if (occupied) content.Children.Add(SpriteCatalog.View(pk!, 46));
        else content.Children.Add(new Border { Height = 46 });
        content.Children.Add(new TextBlock { Text = occupied ? $"{slot+1}{(pk!.IsShiny ? "★" : "")}" : $"{slot+1}", FontSize = 11, HorizontalAlignment = HorizontalAlignment.Center });
        if (occupied) ToolTip.SetTip(b, $"{EditorSession.SpeciesName(pk!)} • Lv. {pk!.CurrentLevel}");
        b.Content = content; return b;
    }
    void RenderEditor()
    {
        fieldChanges.Clear(); edits.Clear(); editor.Children.Clear(); editor.Margin = new Thickness(4, 12);

        var pk = session.Entity;
        if (pk == null) { editor.Children.Add(new TextBlock { Text = "No Pokémon selected. Open a Pokémon file or select an occupied box slot.", TextWrapping = TextWrapping.Wrap }); return; }
        var title = new TextBlock { Text = $"{EditorSession.SpeciesName(pk)}{(pk.IsShiny ? " ★" : "")} · {pk.Extension.ToUpperInvariant()}", FontSize = 22, FontWeight = FontWeight.Bold };
        editor.Children.Add(Row(SpriteCatalog.View(pk, 104), title));
        if (session.IsDraft)
        {
            editor.Children.Add(new TextBlock { Text = session.Save == null ? "Standalone draft — legality is not guaranteed." : "Draft — apply fields, then select a party or PC destination.", TextWrapping = TextWrapping.Wrap });
            if (session.Save != null) editor.Children.Add(Row(Button("Choose destination", () => { if (pending) throw new InvalidOperationException("Apply or revert fields first."); pages.SelectedIndex = 1; status.Text = "Tap the next empty party slot or an empty PC slot to insert the draft."; return Task.CompletedTask; }), Button("Discard draft…", ConfirmDiscardDraft)));
        }
        else if (session.Save != null && session.CanEdit) editor.Children.Add(Button("Clone to draft", () => { if (pending) throw new InvalidOperationException("Apply or revert fields first."); session.CopySelectionToDraft(); RenderEditor(); RenderBoxes(); status.Text = "Clone ready. Choose a party or PC destination."; return Task.CompletedTask; }));
        if (!session.IsDraft && session.Save is { } sav && session.CanEdit)
        {
            if (EditorSession.SupportsPartyManagement(sav))
            {
                if (session.IsPartySelection)
                {
                    var up = Button("Move left", () => SlotOperation(() => session.SwapPartySelection(-1), "Party reordered.")); up.IsEnabled = session.Slot > 0;
                    var down = Button("Move right", () => SlotOperation(() => session.SwapPartySelection(1), "Party reordered.")); down.IsEnabled = session.Slot < sav.PartyCount-1;
                    editor.Children.Add(Row(up, down));
                    editor.Children.Add(Button("Move to first empty PC slot", () => SlotOperation(() => session.MoveSelectionToBox(currentBox), "Moved to PC.")));
                }
                else if (session.Box >= 0) editor.Children.Add(Button("Move to party", () => SlotOperation(session.MoveSelectionToParty, "Moved to party.")));
            }
            if (!session.IsPartySelection || EditorSession.SupportsPartyManagement(sav)) editor.Children.Add(Button("Delete Pokémon…", ConfirmDeleteSelection));
        }
        if (session.IsPartySelection) editor.Children.Add(new TextBlock { Text = "Party Pokémon: applying changes recalculates stats, restores HP and clears status.", TextWrapping = TextWrapping.Wrap });
        var legality = new TextBlock { TextWrapping = TextWrapping.Wrap }; editor.Children.Add(legality);
        try { legality.Text = new LegalityAnalysis(pk).Valid ? "✓ Legal according to Core" : "⚠ Core reports legality issues"; } catch { legality.Text = "Legality check unavailable for this entity."; }
        var report = new TextBlock { TextWrapping = TextWrapping.Wrap, IsVisible = false, FontSize = 13 };
        editor.Children.Add(Button("Legality report", () => {
            if (pending) throw new InvalidOperationException("Apply or revert fields before checking legality.");
            report.IsVisible = !report.IsVisible;
            if (report.IsVisible) report.Text = DatabaseService.Report(pk, session.Save);
            return Task.CompletedTask;
        }));
        editor.Children.Add(report);
        editor.Children.Add(Button("Copy legality report", () => { if (pending) throw new InvalidOperationException("Apply or revert fields first."); return CopyText(DatabaseService.Report(pk, session.Save)); }));
        AddV034Tools(pk);
        var main = new StackPanel { Spacing = 8 }; var met = new StackPanel { Spacing = 8 }; var stats = new StackPanel { Spacing = 8 }; var moves = new StackPanel { Spacing = 8 }; var ot = new StackPanel { Spacing = 8 };
        main.Children.Add(new TextBlock { Text = $"Species: {EditorSession.SpeciesName(pk)} • Gender: {new[] { "Male", "Female", "Genderless" }[Math.Min(2, (int)pk.Gender)]}" });
        if (!session.CanEdit) editor.Children.Add(new TextBlock { Text = "Read-only: unsupported format, egg, or invalid data.", TextWrapping = TextWrapping.Wrap });
        if (pk is PK3) main.Children.Add(new TextBlock { Text = "Gen III preview: PID, nature, ability, gender and shiny toggle are locked to avoid linked-field changes.", TextWrapping = TextWrapping.Wrap });
        AddText(main, "Nickname", pk.Nickname, pk.MaxStringLengthNickname, (p,v) => { p.Nickname = v; p.IsNicknamed = true; });
        AddNumber(main, "Level", pk.CurrentLevel, 1, 100, (p,v) => p.CurrentLevel = (byte)v);
        if (pk.Format >= 2) AddChoice(main, "Held item", GameInfo.Strings.GetItemStrings(pk.Context, pk.Version), pk.HeldItem, pk.MaxItemID, (p,v) => p.HeldItem = v);
        if (pk.Format >= 6) { AddChoice(main, "Gender", new[] { "Male", "Female", "Genderless" }, pk.Gender, 2, (p,v) => p.Gender = (byte)v); AddNatureDropdown(main, pk); AddChoice(main, "Ability", GameInfo.Strings.abilitylist, pk.Ability, pk.MaxAbilityID, (p,v) => p.SetAbility(v)); }
        Action<PKM>? shinyEdit = null;
        if (pk.Format >= 6) { var shiny = new CheckBox { Content = "Shiny ★", IsChecked = pk.IsShiny }; main.Children.Add(shiny); fieldChanges.Add(() => (shiny.IsChecked == true) != pk.IsShiny); shinyEdit = p => { if (p.IsShiny != (shiny.IsChecked == true)) p.SetIsShiny(shiny.IsChecked == true); }; }
        if (pk is PK3) main.Children.Add(new TextBlock { Text = $"Nature: {pk.Nature} • Ability: {EditorSession.NameAt(GameInfo.Strings.abilitylist, pk.Ability)}" });
        met.Children.Add(new TextBlock { Text = $"Origin: {GameName(pk.Version)} • Location ID: {pk.MetLocation}", TextWrapping = TextWrapping.Wrap });
        if (pk.Format >= 3) AddNumber(met, "Met level", pk.MetLevel, 0, 100, (p,v) => p.MetLevel = (byte)v);
        if (pk.Format >= 3) AddNumber(met, "Ball ID", pk.Ball, 0, pk.MaxBallID, (p,v) => p.Ball = (byte)v);
        if (pk.Format >= 3) AddNumber(met, "Met location ID", pk.MetLocation, 0, pk.Format == 3 ? 255 : 65535, (p,v) => p.MetLocation = (ushort)v);
        var ivs = new[] { pk.IV_HP, pk.IV_ATK, pk.IV_DEF, pk.IV_SPA, pk.IV_SPD, pk.IV_SPE }; var evs = new[] { pk.EV_HP, pk.EV_ATK, pk.EV_DEF, pk.EV_SPA, pk.EV_SPD, pk.EV_SPE }; var names = new[] { "HP", "Attack", "Defense", "Sp. Atk", "Sp. Def", "Speed" };
        Action<PKM,int>[] setIV = [(p,v)=>p.IV_HP=v,(p,v)=>p.IV_ATK=v,(p,v)=>p.IV_DEF=v,(p,v)=>p.IV_SPA=v,(p,v)=>p.IV_SPD=v,(p,v)=>p.IV_SPE=v];
        Action<PKM,int>[] setEV = [(p,v)=>p.EV_HP=v,(p,v)=>p.EV_ATK=v,(p,v)=>p.EV_DEF=v,(p,v)=>p.EV_SPA=v,(p,v)=>p.EV_SPD=v,(p,v)=>p.EV_SPE=v];
        bool standard = EditorSession.UsesStandardEVs(pk);
        var ivControls = new List<TextBox>(); var evControls = new List<TextBox>();
        var counter = new TextBlock { TextWrapping = TextWrapping.Wrap, FontWeight = FontWeight.Medium };
        var advanced = new CheckBox { Content = "Advanced EV mode (may be illegal)", IsChecked = session.AdvancedEVs };
        var table = new Grid { ColumnDefinitions = new ColumnDefinitions("1.3*,*,*"), RowDefinitions = new RowDefinitions("Auto,Auto,Auto,Auto,Auto,Auto,Auto"), Margin = new Thickness(0, 4) };
        void Cell(Control c, int r, int col) { Grid.SetRow(c, r); Grid.SetColumn(c, col); c.Margin = new Thickness(2); table.Children.Add(c); }
        Cell(new TextBlock { Text = "Stat" },0,0); Cell(new TextBlock { Text = "IV" },0,1); Cell(new TextBlock { Text = standard ? "EV" : "—" },0,2);
        for (int i = 0; i < 6; i++)
        {
            Cell(new TextBlock { Text = names[i], VerticalAlignment = VerticalAlignment.Center }, i+1, 0);
            var iv = new TextBox { Text = ivs[i].ToString(), MaxLength = 2, MinHeight = 38 };
            ivControls.Add(iv); Cell(iv,i+1,1);
            if (!standard) continue;
            var ev = new TextBox { Text = evs[i].ToString(), MaxLength = 3, MinHeight = 38 };
            evControls.Add(ev); Cell(ev,i+1,2); ev.TextChanged += (_,_) => RefreshCounter();
        }
        void RefreshCounter()
        {
            if (!standard) return;
            var values = evControls.Select(c => int.TryParse(c.Text, out int v) ? v : -1).ToArray();
            int total = values.Sum();
            try { EditorSession.ValidateEVs(pk, values, session.AdvancedEVs); counter.Text = session.AdvancedEVs ? $"EVs: {total} / 510 • Advanced mode (legality not enforced)" : $"EVs: {total} / 510 • {510-total} remaining"; counter.Foreground = session.AdvancedEVs ? Brush.Parse("#9B6200") : Brush.Parse("#216740"); }
            catch (InvalidDataException e) { counter.Text = e.Message; counter.Foreground = Brush.Parse("#B3261E"); }
        }
        if (standard) { stats.Children.Add(counter); stats.Children.Add(advanced); advanced.IsCheckedChanged += (_,_) => { session.AdvancedEVs = advanced.IsChecked == true; RefreshCounter(); }; }
        else stats.Children.Add(new TextBlock { Text = "This format's alternate training system is not editable in this preview.", TextWrapping = TextWrapping.Wrap });
        stats.Children.Add(table);
        stats.Children.Add(Row(Button("Max IVs", () => { foreach (var c in ivControls) c.Text = pk.MaxIV.ToString(); return Task.CompletedTask; }), Button("Reset EVs", () => { foreach (var c in evControls) c.Text = "0"; return Task.CompletedTask; })));
        RefreshCounter();
        fieldChanges.Add(() => ivControls.Where((c,i) => !int.TryParse(c.Text, out int v) || v != ivs[i]).Any());
        if (standard) fieldChanges.Add(() => evControls.Where((c,i) => !int.TryParse(c.Text, out int v) || v != evs[i]).Any());
        edits.Add(p => {
            var ivValues = ivControls.Select(c => int.TryParse(c.Text, out int v) ? v : -1).ToArray();
            if (ivValues.Any(v => v < 0 || v > pk.MaxIV)) throw new InvalidDataException($"IVs must be between 0 and {pk.MaxIV}.");
            if (standard) { var evValues = evControls.Select(c => int.TryParse(c.Text, out int v) ? v : -1).ToArray(); EditorSession.ValidateEVs(pk, evValues, session.AdvancedEVs); for (int i=0;i<6;i++) setEV[i](p,evValues[i]); }
            for (int i=0;i<6;i++) setIV[i](p,ivValues[i]);
        });
        AddChoice(moves,"Move 1",GameInfo.Strings.movelist,pk.Move1,pk.MaxMoveID,(p,v)=>{p.Move1=(ushort)v;p.Move1_PPUps=0;p.Move1_PP=p.GetMovePP(p.Move1,0);});
        AddChoice(moves,"Move 2",GameInfo.Strings.movelist,pk.Move2,pk.MaxMoveID,(p,v)=>{p.Move2=(ushort)v;p.Move2_PPUps=0;p.Move2_PP=p.GetMovePP(p.Move2,0);});
        AddChoice(moves,"Move 3",GameInfo.Strings.movelist,pk.Move3,pk.MaxMoveID,(p,v)=>{p.Move3=(ushort)v;p.Move3_PPUps=0;p.Move3_PP=p.GetMovePP(p.Move3,0);});
        AddChoice(moves,"Move 4",GameInfo.Strings.movelist,pk.Move4,pk.MaxMoveID,(p,v)=>{p.Move4=(ushort)v;p.Move4_PPUps=0;p.Move4_PP=p.GetMovePP(p.Move4,0);});
        AddText(ot,"Original trainer",pk.OriginalTrainerName,pk.MaxStringLengthTrainer,(p,v)=>p.OriginalTrainerName=v);
        AddNumber(ot,"TID (raw 16-bit)",pk.TID16,0,65535,(p,v)=>p.TID16=(ushort)v);
        if(pk.Format>=3) AddNumber(ot,"SID (raw 16-bit)",pk.SID16,0,65535,(p,v)=>p.SID16=(ushort)v);
        ot.Children.Add(new TextBlock { Text = $"Displayed TID: {pk.DisplayTID} · Displayed SID: {pk.DisplaySID}\nRaw IDs are not the six-digit modern display IDs.", TextWrapping=TextWrapping.Wrap });
        AddHomeTrackerEditor(ot, pk);
        foreach (var panel in new[] { main, met, stats, moves, ot }) panel.IsEnabled = session.CanEdit;
        if (session.CanEdit) editor.Children.Add(Row(Button("Apply changes", () => { if (!pending) { status.Text = session.IsDraft && session.Save != null ? "No pending fields. Choose a party or PC destination." : "No pending field changes."; return Task.CompletedTask; } var clone=pk.Clone(); foreach(var change in edits) change(clone); shinyEdit?.Invoke(clone); session.Apply(clone); RenderEditor(); RenderBoxes(); status.Text=session.IsDraft && session.Save != null ? "Draft changes applied. Choose a party or PC destination." : "Applied in memory. Export a copy to save."; return Task.CompletedTask; }), Button("Revert fields", () => { RenderEditor(); status.Text="Fields reverted to last applied values."; return Task.CompletedTask; })));
        editor.Children.Add(new TabControl { ItemsSource = new[] { new TabItem { Header="Main",Content=main,FontSize=14 },new TabItem {Header="Met",Content=met,FontSize=14},new TabItem {Header="Stats",Content=stats,FontSize=14},new TabItem {Header="Moves",Content=moves,FontSize=14},new TabItem {Header="OT",Content=ot,FontSize=14} } });
    }
    Task ConfirmDiscardDraft()
    {
        var prompt = new StackPanel { Spacing = 5 };
        prompt.Children.Add(new TextBlock { Text = "Discard the draft? Existing save changes are retained.", TextWrapping = TextWrapping.Wrap });
        prompt.Children.Add(Row(Button("Discard draft", () => { session.DiscardDraft(); RenderEditor(); RenderBoxes(); status.Text = "Draft discarded. Save retained."; return Task.CompletedTask; }), Button("Cancel", () => { editor.Children.Remove(prompt); return Task.CompletedTask; })));
        editor.Children.Insert(0, prompt); status.Text = "Confirm at the top of Editor."; return Task.CompletedTask;
    }
    static void Label(StackPanel panel,string label) => panel.Children.Add(new TextBlock { Text=label, FontWeight=FontWeight.Medium });
    void AddText(StackPanel panel,string label,string value,int max,Action<PKM,string> setter) { Label(panel,label); var t=new TextBox {Text=value,MaxLength=max,MinHeight=42}; panel.Children.Add(t); fieldChanges.Add(() => (t.Text ?? "") != value); edits.Add(p=>{var v=t.Text??"";if(v!=value)setter(p,v);}); }
    NumericUpDown AddNumber(StackPanel panel,string label,int value,int min,int max,Action<PKM,int> setter) { Label(panel,label); var n=new NumericUpDown {Minimum=Math.Min(min,value),Maximum=Math.Max(max,value),Value=value,Increment=1,FormatString="0",MinHeight=42}; panel.Children.Add(n); fieldChanges.Add(() => n.Value != value); edits.Add(p=>{var v=(int)(n.Value??throw new InvalidDataException(label+" is required."));if(v!=value){if(v<min||v>max)throw new InvalidDataException(label+" is out of range.");setter(p,v);}}); return n; }
    void AddChoice(StackPanel panel,string label,IReadOnlyList<string> source,int value,int max,Action<PKM,int> setter) { Label(panel,label); var options=Enumerable.Range(0,Math.Min(source.Count,max+1)).Where(i=>i==value||!string.IsNullOrWhiteSpace(source[i])).Select(i=>new Choice(i,source[i])).ToArray(); var initial=options.FirstOrDefault(x=>x.Id==value)?.ToString()??""; var c=new AutoCompleteBox {ItemsSource=options,Text=initial,MinHeight=42,FilterMode=AutoCompleteFilterMode.Contains}; panel.Children.Add(c); fieldChanges.Add(() => (c.Text ?? "") != initial); edits.Add(p=>{var selected=options.FirstOrDefault(x=>x.ToString()==c.Text);if(selected==null)throw new InvalidDataException("Choose a valid "+label+" from the list.");if(selected.Id!=value)setter(p,selected.Id);}); }
    void AddNatureDropdown(StackPanel panel, PKM pk)
    {
        Label(panel,"Nature");
        int initial = (int)pk.Nature;
        var names = GameInfo.Strings.natures.Take(25).ToArray();
        var selector = new ComboBox { ItemsSource = names, SelectedIndex = initial >= 0 && initial < names.Length ? initial : -1,
            HorizontalAlignment = HorizontalAlignment.Stretch, MinHeight = 42, MaxDropDownHeight = 320 };
        var effect = new TextBlock { FontSize = 12, TextWrapping = TextWrapping.Wrap };
        void RefreshNature()
        {
            int n = selector.SelectedIndex;
            string[] stats = ["Attack","Defense","Speed","Sp. Atk","Sp. Def"];
            effect.Text = n < 0 || n >= 25 ? "Choose a nature." : n/5 == n%5 ? "Neutral nature" : $"+10% {stats[n/5]} / −10% {stats[n%5]}";
            if (pk.Format >= 8) effect.Text += " (nature effect; stat-nature mints are separate)";
        }
        selector.SelectionChanged += (_,_) => RefreshNature(); RefreshNature();
        panel.Children.Add(selector); panel.Children.Add(effect);
        fieldChanges.Add(() => selector.SelectedIndex != initial);
        edits.Add(p => {
            int n = selector.SelectedIndex;
            if (n == initial) return;
            if (n < 0 || n >= 25) throw new InvalidDataException("Choose a valid nature.");
            p.Nature = (Nature)n;
        });
    }
    sealed record Choice(int Id,string Name) {public override string ToString()=>$"{Name} (#{Id})";}
}
