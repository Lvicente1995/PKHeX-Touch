using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using PKHeX.Core;

namespace PKHeX.Touch;

public sealed class MainView : UserControl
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
    bool pending, busy, checkedOnce;
    int currentBox;
    static readonly IBrush Blue = Brush.Parse("#DCE8F3");
    static readonly IBrush Green = Brush.Parse("#DCE9D9");
    static readonly IBrush Ink = Brush.Parse("#24374A");
    public MainView()
    {
        var heading = new TextBlock { Text = "PKHeX Touch", FontSize = 25, FontWeight = FontWeight.Bold, Foreground = Ink };
        var header = new StackPanel { Spacing = 5, Children = { heading, new TextBlock { Text = $"Unofficial Android port • Core {UpdateService.CoreRelease}", FontSize = 12 },
            Row(Button("Open file", Open), Button("New Pokémon", NewPokemon), Button("Export copy", Export), Button("Export Pokémon", ExportPokemon)) } };
        var settings = new StackPanel { Spacing = 12, Margin = new Thickness(8), Children = { new TextBlock { Text = $"App {UpdateService.PortRelease} / Core {UpdateService.CoreRelease}" }, update,
            Button("Check for updates", CheckUpdates), official, download,
            new TextBlock { Text = "Updates use the official Core release. Android builds require a configured signed release channel. Downloads open in your browser; Android verifies the package signature.", TextWrapping = TextWrapping.Wrap },
            new TextBlock { Text = "Original files are backed up privately and never overwritten by this preview. Export a copy, then test it in your game.", TextWrapping = TextWrapping.Wrap }, Button("Export a backup", ExportBackup) } };
        official.Click += async (_, _) => await Run(async () => { if (officialUri != null) await TopLevel.GetTopLevel(this)!.Launcher.LaunchUriAsync(officialUri); });
        download.Click += async (_, _) => await Run(async () => { if (pending || session.Changed) throw new InvalidOperationException("Export your work before updating. Reopen the exported copy first to clear the editing session."); if (apkUri != null) await TopLevel.GetTopLevel(this)!.Launcher.LaunchUriAsync(apkUri); });
        pages = new TabControl { ItemsSource = new[] { new TabItem { Header = "Editor", Content = Scroll(editor) }, new TabItem { Header = "Boxes", Content = Scroll(boxes) }, new TabItem { Header = "Updates", Content = Scroll(settings) } } };
        var root = new DockPanel { Margin = new Thickness(12), LastChildFill = true };
        var top = new Border { Background = Blue, CornerRadius = new CornerRadius(8), Padding = new Thickness(10), Child = header };
        DockPanel.SetDock(top, Dock.Top); root.Children.Add(top);
        var bottom = new Border { Padding = new Thickness(8), Child = status, Background = Green, CornerRadius = new CornerRadius(6) };
        DockPanel.SetDock(bottom, Dock.Bottom); root.Children.Add(bottom); root.Children.Add(pages);
        Content = root; RenderEditor(); RenderBoxes();
        AttachedToVisualTree += async (_, _) => { if (!checkedOnce) { checkedOnce = true; await CheckUpdates(); } };
    }
    static ScrollViewer Scroll(Control c) => new() { Content = c, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
    static WrapPanel Row(params Control[] controls) { var r = new WrapPanel(); foreach (var c in controls) { c.Margin = new Thickness(0, 2, 6, 2); r.Children.Add(c); } return r; }
    Button Button(string text, Func<Task> action) { var b = new Button { Content = text, MinHeight = 42 }; b.Click += async (_, _) => await Run(action); return b; }
    async Task Run(Func<Task> action) { if (busy) return; busy = true; try { await action(); } catch (Exception e) { status.Text = e.Message; } finally { busy = false; } }
    IStorageProvider Storage => TopLevel.GetTopLevel(this)?.StorageProvider ?? throw new InvalidOperationException("File picker unavailable.");
    async Task Open()
    {
        if (pending || session.Changed) { status.Text = "Export your changes first, or use Discard session in the editor."; return; }
        var files = await Storage.OpenFilePickerAsync(new FilePickerOpenOptions { Title = "Open Pokémon save / entity", AllowMultiple = false });
        if (files.Count == 0) return;
        await using var stream = await files[0].OpenReadAsync();
        using var mem = new MemoryStream(); byte[] buf = new byte[65536]; int read;
        while ((read = await stream.ReadAsync(buf)) > 0) { if (mem.Length + read > 64 * 1024 * 1024) throw new InvalidDataException("File exceeds 64 MB."); mem.Write(buf, 0, read); }
        session.Open(mem.ToArray(), files[0].Name); currentBox = 0; pending = false;
        RenderEditor(); RenderBoxes(); pages.SelectedIndex = session.Save is null ? 0 : 1;
        status.Text = $"Opened {session.FileName}. Original backed up.";
    }
    async Task SaveBytes(byte[] data, string name)
    {
        var file = await Storage.SaveFilePickerAsync(new FilePickerSaveOptions { Title = "Export a separate copy", SuggestedFileName = name });
        if (file is null) return;
        if (string.Equals(file.Name, session.FileName, StringComparison.OrdinalIgnoreCase)) throw new InvalidOperationException("Choose a different file name to protect the original.");
        await using var stream = await file.OpenWriteAsync();
        if (stream.CanSeek) stream.SetLength(0);
        await stream.WriteAsync(data); await stream.FlushAsync();
        status.Text = $"Exported {file.Name}. Verify it before replacing any game save.";
    }
    Task Export() { if (pending) throw new InvalidOperationException("Apply or revert editor changes first."); if (session.FileName == "") throw new InvalidOperationException("Open a file first."); return SaveBytes(session.Export(), "edited-" + session.FileName); }
    Task ExportPokemon() { if (pending) throw new InvalidOperationException("Apply editor changes first."); var pk = session.Entity ?? throw new InvalidOperationException("Select a Pokémon first."); return SaveBytes(session.ExportEntity(), pk.FileName); }
    async Task ExportBackup() { var entries = Directory.Exists(EditorSession.BackupDirectory) ? Directory.GetFiles(EditorSession.BackupDirectory).OrderByDescending(File.GetLastWriteTimeUtc).ToArray() : []; if (entries.Length == 0) throw new InvalidOperationException("No backups yet."); await SaveBytes(await File.ReadAllBytesAsync(entries[0]), "backup-" + Path.GetFileName(entries[0])); }
    Task CheckUpdates() => DoCheck();
    async Task DoCheck() { update.Text = "Checking…"; official.IsEnabled = download.IsEnabled = false; try { var r = await UpdateService.CheckAsync(); update.Text = r.Message; officialUri = r.OfficialPage; apkUri = r.ApkPage; official.IsEnabled = officialUri != null; download.IsEnabled = apkUri != null; } catch (Exception e) { update.Text = "Update check failed; offline editing is available. " + e.Message; } }
    Task NewPokemon()
    {
        if (pending || session.Changed || session.Save != null || session.Entity != null) throw new InvalidOperationException("Export or close the current session before creating a Pokémon.");
        pages.SelectedIndex = 0;
        editor.Children.Clear(); edits.Clear();
        editor.Children.Add(new TextBlock { Text = "New standalone Pokémon", FontSize = 20, FontWeight = FontWeight.Bold });
        editor.Children.Add(new TextBlock { Text = "Choose a format and species. This creates an editable draft, not a guaranteed legal encounter. Export it as a separate Pokémon file.", TextWrapping = TextWrapping.Wrap });
        var format = new ComboBox { ItemsSource = new[] { "Gen III (.pk3)", "Gen VIII (.pk8)", "Gen IX (.pk9)" }, SelectedIndex = 0, HorizontalAlignment = HorizontalAlignment.Stretch };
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
            RenderEditor(); status.Text = "Draft created. Check legality and export the Pokémon file."; return Task.CompletedTask;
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
            boxes.Children.Clear(); boxes.Margin = new Thickness(2, 8);
            var sav = session.Save;
            if (sav == null) { boxes.Children.Add(new TextBlock { Text = "Open a save file to view PC boxes and party." }); return; }
            boxes.Children.Add(new TextBlock { Text = $"Pokémon {GameName(sav.Version)}", FontSize = 19, FontWeight = FontWeight.Bold });
            if (sav.BoxCount > 0)
            {
                currentBox = Math.Clamp(currentBox, 0, sav.BoxCount - 1);
                var selector = new ComboBox { ItemsSource = Enumerable.Range(0, sav.BoxCount).Select(i => $"{i+1}/{sav.BoxCount} · {(sav is IBoxDetailName named ? named.GetBoxName(i) : $"Box {i+1}")}").ToArray(), SelectedIndex = currentBox, MinWidth = 125 };
                selector.SelectionChanged += (_, _) => { if (renderingBoxes || selector.SelectedIndex < 0 || selector.SelectedIndex == currentBox) return; currentBox = selector.SelectedIndex; RenderBoxes(); };
                boxes.Children.Add(Row(Button("‹", () => Navigate(-1)), selector, Button("›", () => Navigate(1))));
                var grid = new UniformGrid { Columns = sav.BoxSlotCount == 30 ? 6 : 5, Background = Green };
                for (int i = 0; i < sav.BoxSlotCount; i++)
                {
                    int slot = i; var pk = sav.GetBoxSlotAtIndex(currentBox, slot);
                    grid.Children.Add(SlotButton(pk, slot, () => { session.Select(currentBox, slot); }));
                }
                boxes.Children.Add(grid);
            }
            if (sav.HasParty)
            {
                int count = Math.Clamp(sav.PartyCount, 0, 6);
                boxes.Children.Add(new TextBlock { Text = $"Party • {count}/6", FontSize = 18, FontWeight = FontWeight.Bold });
                var party = new UniformGrid { Columns = 6, Background = Blue };
                for (int i = 0; i < 6; i++) { int slot = i; party.Children.Add(SlotButton(i < count ? sav.GetPartySlotAtIndex(i) : null, slot, () => session.SelectParty(slot))); }
                boxes.Children.Add(party);
            }
            Task Navigate(int delta) { currentBox = (currentBox + delta + sav.BoxCount) % sav.BoxCount; RenderBoxes(); return Task.CompletedTask; }
        }
        finally { renderingBoxes = false; }
    }
    Button SlotButton(PKM? pk, int slot, Action select)
    {
        bool occupied = pk is { Species: > 0 };
        var b = Button("", () => { if (pending) throw new InvalidOperationException("Apply or revert pending changes first."); select(); RenderEditor(); pages.SelectedIndex = 0; return Task.CompletedTask; });
        b.HorizontalAlignment = HorizontalAlignment.Stretch; b.HorizontalContentAlignment = HorizontalAlignment.Center;
        b.Padding = new Thickness(0, 2); b.MinWidth = 0; b.MinHeight = 52; b.Margin = new Thickness(1); b.IsEnabled = occupied;
        var content = new StackPanel { Spacing = 0, HorizontalAlignment = HorizontalAlignment.Center };
        if (occupied) content.Children.Add(SpriteCatalog.View(pk!, 32));
        content.Children.Add(new TextBlock { Text = occupied ? $"{slot+1}{(pk!.IsShiny ? "★" : "")}" : $"{slot+1}", FontSize = 11, HorizontalAlignment = HorizontalAlignment.Center });
        if (occupied) ToolTip.SetTip(b, $"{EditorSession.SpeciesName(pk!)} • Lv. {pk!.CurrentLevel}");
        b.Content = content; return b;
    }
    void RenderEditor()
    {
        editor.Children.Clear(); edits.Clear(); editor.Margin = new Thickness(4, 12);
        editor.Children.Add(Button("Discard session (all unsaved changes)", () => { session.Reset(); pending = false; RenderEditor(); RenderBoxes(); status.Text = "Session closed. Original file unchanged."; return Task.CompletedTask; }));
        var pk = session.Entity;
        if (pk == null) { editor.Children.Add(new TextBlock { Text = "No Pokémon selected. Open a Pokémon file or select an occupied box slot.", TextWrapping = TextWrapping.Wrap }); return; }
        var title = new TextBlock { Text = $"{EditorSession.SpeciesName(pk)}{(pk.IsShiny ? " ★" : "")} · {pk.Extension.ToUpperInvariant()}", FontSize = 22, FontWeight = FontWeight.Bold };
        editor.Children.Add(Row(SpriteCatalog.View(pk, 64), title));
        if (session.IsDraft) editor.Children.Add(new TextBlock { Text = "Standalone draft — legality is not guaranteed.", TextWrapping = TextWrapping.Wrap });
        if (session.IsPartySelection) editor.Children.Add(new TextBlock { Text = "Party Pokémon: applying changes recalculates stats, restores HP and clears status.", TextWrapping = TextWrapping.Wrap });
        var legality = new TextBlock { TextWrapping = TextWrapping.Wrap }; editor.Children.Add(legality);
        try { legality.Text = new LegalityAnalysis(pk).Valid ? "✓ Legal according to Core" : "⚠ Core reports legality issues"; } catch { legality.Text = "Legality check unavailable for this entity."; }
        var main = new StackPanel { Spacing = 8 }; var met = new StackPanel { Spacing = 8 }; var stats = new StackPanel { Spacing = 8 }; var moves = new StackPanel { Spacing = 8 }; var ot = new StackPanel { Spacing = 8 };
        main.Children.Add(new TextBlock { Text = $"Species: {EditorSession.SpeciesName(pk)} • Gender: {new[] { "Male", "Female", "Genderless" }[Math.Min(2, (int)pk.Gender)]}" });
        if (!session.CanEdit) editor.Children.Add(new TextBlock { Text = "Read-only: unsupported format, egg, or invalid data.", TextWrapping = TextWrapping.Wrap });
        if (pk is PK3) main.Children.Add(new TextBlock { Text = "Gen III preview: PID, nature, ability, gender and shiny toggle are locked to avoid linked-field changes.", TextWrapping = TextWrapping.Wrap });
        AddText(main, "Nickname", pk.Nickname, pk.MaxStringLengthNickname, (p,v) => { p.Nickname = v; p.IsNicknamed = true; });
        AddNumber(main, "Level", pk.CurrentLevel, 1, 100, (p,v) => p.CurrentLevel = (byte)v);
        if (pk.Format >= 2) AddChoice(main, "Held item", GameInfo.Strings.GetItemStrings(pk.Context, pk.Version), pk.HeldItem, pk.MaxItemID, (p,v) => p.HeldItem = v);
        if (pk.Format >= 6) { AddChoice(main, "Gender", new[] { "Male", "Female", "Genderless" }, pk.Gender, 2, (p,v) => p.Gender = (byte)v); AddChoice(main, "Nature", GameInfo.Strings.natures, (int)pk.Nature, 24, (p,v) => p.Nature = (Nature)v); AddChoice(main, "Ability", GameInfo.Strings.abilitylist, pk.Ability, pk.MaxAbilityID, (p,v) => p.SetAbility(v)); }
        Action<PKM>? shinyEdit = null;
        if (pk.Format >= 6) { var shiny = new CheckBox { Content = "Shiny ★", IsChecked = pk.IsShiny }; main.Children.Add(shiny); shiny.IsCheckedChanged += (_, _) => pending = true; shinyEdit = p => { if (p.IsShiny != (shiny.IsChecked == true)) p.SetIsShiny(shiny.IsChecked == true); }; }
        if (pk is PK3) main.Children.Add(new TextBlock { Text = $"Nature: {pk.Nature} • Ability: {EditorSession.NameAt(GameInfo.Strings.abilitylist, pk.Ability)}" });
        met.Children.Add(new TextBlock { Text = $"Origin: {GameName(pk.Version)} • Location ID: {pk.MetLocation}", TextWrapping = TextWrapping.Wrap });
        if (pk.Format >= 3) AddNumber(met, "Met level", pk.MetLevel, 0, 100, (p,v) => p.MetLevel = (byte)v);
        if (pk.Format >= 3) AddNumber(met, "Ball ID", pk.Ball, 0, pk.MaxBallID, (p,v) => p.Ball = (byte)v);
        if (pk.Format >= 3) AddNumber(met, "Met location ID", pk.MetLocation, 0, pk.Format == 3 ? 255 : 65535, (p,v) => p.MetLocation = (ushort)v);
        var ivs = new[] { pk.IV_HP, pk.IV_ATK, pk.IV_DEF, pk.IV_SPA, pk.IV_SPD, pk.IV_SPE }; var evs = new[] { pk.EV_HP, pk.EV_ATK, pk.EV_DEF, pk.EV_SPA, pk.EV_SPD, pk.EV_SPE }; var names = new[] { "HP", "Attack", "Defense", "Sp. Atk", "Sp. Def", "Speed" };
        Action<PKM,int>[] setIV = [(p,v)=>p.IV_HP=v,(p,v)=>p.IV_ATK=v,(p,v)=>p.IV_DEF=v,(p,v)=>p.IV_SPA=v,(p,v)=>p.IV_SPD=v,(p,v)=>p.IV_SPE=v];
        Action<PKM,int>[] setEV = [(p,v)=>p.EV_HP=v,(p,v)=>p.EV_ATK=v,(p,v)=>p.EV_DEF=v,(p,v)=>p.EV_SPA=v,(p,v)=>p.EV_SPD=v,(p,v)=>p.EV_SPE=v];
        var ivControls = new List<NumericUpDown>();
        for (int i=0;i<6;i++) ivControls.Add(AddNumber(stats, names[i]+" IV", ivs[i], 0, pk.MaxIV, setIV[i]));
        stats.Children.Add(Button("Max all IVs", () => { foreach (var c in ivControls) c.Value=pk.MaxIV; return Task.CompletedTask; }));
        for (int i=0;i<6;i++) AddNumber(stats, names[i]+" EV", evs[i], 0, pk.MaxEV, setEV[i]);
        AddChoice(moves,"Move 1",GameInfo.Strings.movelist,pk.Move1,pk.MaxMoveID,(p,v)=>{p.Move1=(ushort)v;p.Move1_PPUps=0;p.Move1_PP=p.GetMovePP(p.Move1,0);});
        AddChoice(moves,"Move 2",GameInfo.Strings.movelist,pk.Move2,pk.MaxMoveID,(p,v)=>{p.Move2=(ushort)v;p.Move2_PPUps=0;p.Move2_PP=p.GetMovePP(p.Move2,0);});
        AddChoice(moves,"Move 3",GameInfo.Strings.movelist,pk.Move3,pk.MaxMoveID,(p,v)=>{p.Move3=(ushort)v;p.Move3_PPUps=0;p.Move3_PP=p.GetMovePP(p.Move3,0);});
        AddChoice(moves,"Move 4",GameInfo.Strings.movelist,pk.Move4,pk.MaxMoveID,(p,v)=>{p.Move4=(ushort)v;p.Move4_PPUps=0;p.Move4_PP=p.GetMovePP(p.Move4,0);});
        AddText(ot,"Original trainer",pk.OriginalTrainerName,pk.MaxStringLengthTrainer,(p,v)=>p.OriginalTrainerName=v);
        AddNumber(ot,"TID (raw 16-bit)",pk.TID16,0,65535,(p,v)=>p.TID16=(ushort)v);
        if(pk.Format>=3) AddNumber(ot,"SID (raw 16-bit)",pk.SID16,0,65535,(p,v)=>p.SID16=(ushort)v);
        ot.Children.Add(new TextBlock { Text = $"Displayed TID: {pk.DisplayTID} · Displayed SID: {pk.DisplaySID}\nRaw IDs are not the six-digit modern display IDs.", TextWrapping=TextWrapping.Wrap });
        foreach (var panel in new[] { main, met, stats, moves, ot }) panel.IsEnabled = session.CanEdit;
        editor.Children.Add(new TabControl { ItemsSource = new[] { new TabItem { Header="Main",Content=main },new TabItem {Header="Stats",Content=stats},new TabItem {Header="Moves",Content=moves},new TabItem {Header="OT",Content=ot} } });
        if (session.CanEdit) editor.Children.Add(Row(Button("Apply changes", () => { if (!pending) return Task.CompletedTask; var clone=pk.Clone(); foreach(var change in edits) change(clone); shinyEdit?.Invoke(clone); session.Apply(clone); pending=false; RenderEditor(); RenderBoxes(); status.Text="Applied in memory. Export a copy to save."; return Task.CompletedTask; }), Button("Revert fields", () => { pending=false; RenderEditor(); return Task.CompletedTask; })));
    }
    static void Label(StackPanel panel,string label) => panel.Children.Add(new TextBlock { Text=label, FontWeight=FontWeight.Medium });
    void AddText(StackPanel panel,string label,string value,int max,Action<PKM,string> setter) { Label(panel,label); var t=new TextBox {Text=value,MaxLength=max,MinHeight=42}; panel.Children.Add(t); t.TextChanged+=(_,_)=>{if(t.Text!=value)pending=true;}; edits.Add(p=>{var v=t.Text??"";if(v!=value)setter(p,v);}); }
    NumericUpDown AddNumber(StackPanel panel,string label,int value,int min,int max,Action<PKM,int> setter) { Label(panel,label); var n=new NumericUpDown {Minimum=Math.Min(min,value),Maximum=Math.Max(max,value),Value=value,Increment=1,FormatString="0",MinHeight=42}; panel.Children.Add(n); n.ValueChanged+=(_,_)=>pending=true; edits.Add(p=>{var v=(int)(n.Value??throw new InvalidDataException(label+" is required."));if(v!=value){if(v<min||v>max)throw new InvalidDataException(label+" is out of range.");setter(p,v);}}); return n; }
    void AddChoice(StackPanel panel,string label,IReadOnlyList<string> source,int value,int max,Action<PKM,int> setter) { Label(panel,label); var options=Enumerable.Range(0,Math.Min(source.Count,max+1)).Where(i=>i==value||!string.IsNullOrWhiteSpace(source[i])).Select(i=>new Choice(i,source[i])).ToArray(); var c=new AutoCompleteBox {ItemsSource=options,Text=options.FirstOrDefault(x=>x.Id==value)?.ToString()??"",MinHeight=42,FilterMode=AutoCompleteFilterMode.Contains}; panel.Children.Add(c); c.TextChanged+=(_,_)=>{if(c.Text!=options.FirstOrDefault(x=>x.Id==value)?.ToString())pending=true;}; edits.Add(p=>{var selected=options.FirstOrDefault(x=>x.ToString()==c.Text);if(selected==null)throw new InvalidDataException("Choose a valid "+label+" from the list.");if(selected.Id!=value)setter(p,selected.Id);}); }
    sealed record Choice(int Id,string Name) {public override string ToString()=>$"{Name} (#{Id})";}
}
