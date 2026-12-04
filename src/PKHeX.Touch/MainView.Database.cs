using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using PKHeX.Core;

namespace PKHeX.Touch;

public sealed partial class MainView
{
    readonly StackPanel database = new() { Spacing = 8, Margin = new Thickness(4, 8) };
    readonly StackPanel dbResults = new() { Spacing = 6 };
    readonly StackPanel dbPreview = new() { Spacing = 6 };
    readonly TextBlock dbCount = new() { TextWrapping = TextWrapping.Wrap };
    readonly ComboBox dbMode = new() { ItemsSource = new[] { "Encounters", "Mystery Gifts" }, SelectedIndex = 0, HorizontalAlignment = HorizontalAlignment.Stretch };
    readonly AutoCompleteBox dbSpecies = new() { MinimumPrefixLength = 1, FilterMode = AutoCompleteFilterMode.Contains, MinHeight = 42 };
    readonly ComboBox dbGame = new() { HorizontalAlignment = HorizontalAlignment.Stretch };
    readonly CheckBox dbShiny = new() { Content = "Request shiny when generating" };
    readonly CheckBox dbForward = new() { Content = "Allow supported forward transfers (experimental)" };
    readonly ComboBox dbNature = new() { HorizontalAlignment = HorizontalAlignment.Stretch };
    readonly ComboBox dbGiftGen = new() { ItemsSource = new[] { "All gift generations", "3", "4", "5", "6", "7", "8", "9" }, SelectedIndex = 0 };
    readonly NumericUpDown dbMin = new() { Minimum = 1, Maximum = 100, Value = 1, FormatString = "0", Width = 120 };
    readonly NumericUpDown dbMax = new() { Minimum = 1, Maximum = 100, Value = 100, FormatString = "0", Width = 120 };
    Choice[] dbSpeciesOptions = [];
    IEncounterInfo[] dbFound = [];
    SaveFile? dbTrainer, dbSessionSave;
    bool dbSearchGift;
    int dbFilterRevision, dbResultRevision;
    int dbPage;
    const int DbPageSize = 20;
    sealed record DbGame(GameVersion? Version, string Name) { public override string ToString() => Name; }

    void BuildDatabase()
    {
        var games = new DbGame[] { new(null, "Loaded save (if supported)"), new(GameVersion.E,"Emerald"), new(GameVersion.R,"Ruby"), new(GameVersion.S,"Sapphire"), new(GameVersion.FR,"FireRed"), new(GameVersion.LG,"LeafGreen"), new(GameVersion.SW,"Sword"), new(GameVersion.SH,"Shield"), new(GameVersion.SL,"Scarlet"), new(GameVersion.VL,"Violet") };
        dbGame.ItemsSource = games; dbGame.SelectedIndex = 0;
        dbSpeciesOptions = Enumerable.Range(1, GameInfo.Strings.specieslist.Length - 1).Where(i => !string.IsNullOrWhiteSpace(GameInfo.Strings.specieslist[i])).Select(i => new Choice(i,GameInfo.Strings.specieslist[i])).ToArray();
        dbSpecies.ItemsSource = dbSpeciesOptions;
        dbNature.ItemsSource = new[] { "Any nature" }.Concat(GameInfo.Strings.natures.Take(25)).ToArray(); dbNature.SelectedIndex = 0;
        database.Children.Add(new TextBlock { Text = "Pokémon databases", FontWeight = FontWeight.Bold, FontSize = 20 });
        database.Children.Add(new TextBlock { Text = "Offline official Core data. Search does not change your save. Generation creates a preview first.", TextWrapping = TextWrapping.Wrap });
        database.Children.Add(dbMode); Label(database,"Species"); database.Children.Add(dbSpecies);
        Label(database,"Game / recipient context"); database.Children.Add(dbGame);
        var giftOptions = new StackPanel { Spacing = 4, IsVisible = false };
        Label(giftOptions,"Gift generation (browse only if incompatible)"); giftOptions.Children.Add(dbGiftGen); database.Children.Add(giftOptions);
        dbMode.SelectionChanged += (_,_) => { giftOptions.IsVisible = dbMode.SelectedIndex == 1; };
        database.Children.Add(dbForward);
        database.Children.Add(new TextBlock { Text = "Same-generation format conversions are automatic. Forward transfers use Core only; not every Pokémon can enter every game. Backward transfers are disabled.", TextWrapping = TextWrapping.Wrap });
        Label(database,"Encounter level range (overlap)"); database.Children.Add(Row(dbMin,dbMax));
        database.Children.Add(dbShiny); Label(database,"Requested nature"); database.Children.Add(dbNature);
        database.Children.Add(Button("Search database", SearchDatabase)); database.Children.Add(dbCount);
        database.Children.Add(dbPreview); database.Children.Add(dbResults);
        void FiltersChanged()
        {
            dbFilterRevision++;
            dbFound = []; dbPreview.Children.Clear(); dbResults.Children.Clear();
            dbCount.Text = "Filters changed. Search again.";
        }
        dbSpecies.TextChanged += (_,_) => FiltersChanged();
        dbGame.SelectionChanged += (_,_) => FiltersChanged();
        dbMode.SelectionChanged += (_,_) => FiltersChanged();
        dbGiftGen.SelectionChanged += (_,_) => FiltersChanged();
        dbForward.IsCheckedChanged += (_,_) => FiltersChanged();
        dbMin.ValueChanged += (_,_) => FiltersChanged();
        dbMax.ValueChanged += (_,_) => FiltersChanged();
        dbShiny.IsCheckedChanged += (_,_) => dbPreview.Children.Clear();
        dbNature.SelectionChanged += (_,_) => dbPreview.Children.Clear();
    }

    async Task SearchDatabase()
    {
        dbPreview.Children.Clear(); dbResults.Children.Clear(); dbFound = []; dbTrainer = null; dbPage = 0;
        var query = (dbSpecies.Text ?? "").Trim();
        var chosen = dbSpeciesOptions.FirstOrDefault(x => string.Equals(x.ToString(), query, StringComparison.OrdinalIgnoreCase) || string.Equals(x.Name, query, StringComparison.OrdinalIgnoreCase));
        if (chosen == null) throw new InvalidOperationException("Choose a Pokémon species from the suggestions.");
        var game = (DbGame?)dbGame.SelectedItem ?? throw new InvalidOperationException("Select a game.");
        dbSearchGift = dbMode.SelectedIndex == 1;
        var selectedGiftGen = dbGiftGen.SelectedIndex > 0 ? dbGiftGen.SelectedIndex + 2 : 0;
        var min = (int)(dbMin.Value ?? 1); var max = (int)(dbMax.Value ?? 100);
        if (min > max) throw new InvalidOperationException("Minimum level cannot exceed maximum level.");
        var loaded = session.Save;
        if (game.Version == null && loaded == null && !dbSearchGift) throw new InvalidOperationException("Open a save or choose a game from the list.");
        // Use the actual save trainer when its game is selected; explicit other games use a temporary trainer.
        dbTrainer = game.Version is { } v && loaded?.Version != v ? BlankSaveFile.Get(v, "Trainer") : loaded;
        dbSessionSave = loaded;
        var trainer = dbTrainer;
        var isGift = dbSearchGift;
        dbCount.Text = "Searching Core…";
        int revision = dbFilterRevision;
        try
        {
            dbFound = await Task.Run(() => {
                IEnumerable<IEncounterInfo> rows = isGift ? DatabaseService.FindGiftEncounters((ushort)chosen.Id, selectedGiftGen)
                    : DatabaseService.FindEncounters(trainer!, game.Version ?? trainer!.Version, (ushort)chosen.Id);
                return rows.Where(e => e.LevelMin <= max && e.LevelMax >= min).ToArray();
            });
        }
        catch { dbCount.Text = "Search failed. See status below."; throw; }
        if (revision != dbFilterRevision) { dbFound = []; dbCount.Text = "Filters changed. Search again."; return; }
        dbResultRevision = revision;
        ShowDatabasePage();
    }

    void ShowDatabasePage()
    {
        dbResults.Children.Clear();
        int pageCount = Math.Max(1,(dbFound.Length + DbPageSize - 1)/DbPageSize);
        dbCount.Text = $"{dbFound.Length} result(s) • Page {dbPage+1}/{pageCount}\n{(dbTrainer == null ? "Browse only: select a recipient game to generate." : ReferenceEquals(dbTrainer, session.Save) ? "Using loaded save's trainer." : "Using a temporary trainer for the selected game.")}";
        if (dbFound.Length == 0) { dbResults.Children.Add(new TextBlock { Text = "No matches. Try another species, game or level range.", TextWrapping = TextWrapping.Wrap }); return; }
        if (pageCount > 1) dbResults.Children.Add(Row(Button("Previous", () => { dbPage = Math.Max(0, dbPage-1); ShowDatabasePage(); return Task.CompletedTask; }), Button("Next", () => { dbPage = Math.Min(pageCount-1, dbPage+1); ShowDatabasePage(); return Task.CompletedTask; })));
        foreach (var enc in dbFound.Skip(dbPage*DbPageSize).Take(DbPageSize))
        {
            var row = new StackPanel { Spacing = 3 };
            var title = EditorSession.NameAt(GameInfo.Strings.specieslist, enc.Species);
            row.Children.Add(new TextBlock { Text = $"{title} • Lv. {enc.LevelMin}–{enc.LevelMax} • Form {enc.Form}", FontWeight = FontWeight.Bold, TextWrapping = TextWrapping.Wrap });
            var detail = enc is MysteryGift gift ? $"Gen {gift.Generation} • {gift.CardHeader}" : $"{(dbSearchGift ? "Gen 3 event • " : "")}{GameName(enc.Version)} • {enc.GetType().Name}";
            row.Children.Add(new TextBlock { Text = detail + (enc.IsEgg ? " • Egg" : "") + (enc.IsShiny ? " • Shiny template" : ""), TextWrapping = TextWrapping.Wrap });
            var make = Button(enc.IsEgg ? "Generate hatched preview" : "Generate preview", () => GeneratePreview(enc));
            // Incompatible rows remain browsable. The strict converter and legality
            // gate decide whether a preview can be adopted, never the row alone.
            make.IsEnabled = dbTrainer != null && (!enc.IsEgg || (!dbSearchGift && DatabaseEggs.Supported(enc, dbTrainer))) && (!dbSearchGift || (enc is MysteryGift mg
                ? mg.Context == dbTrainer.Context || (dbForward.IsChecked == true && mg.Generation <= dbTrainer.BlankPKM.Format)
                : dbTrainer.BlankPKM.Format == 3 || (dbForward.IsChecked == true && dbTrainer.BlankPKM.Format > 3)));
            if (dbSearchGift && dbTrainer != null)
            {
                bool sameContext = enc is MysteryGift originGift ? originGift.Context == dbTrainer.Context : dbTrainer.BlankPKM.Format == 3;
                row.Children.Add(HomeNote(sameContext ? "Recipient context matches gift." : "Different origin context — transfer may be required. Check preview legality."));
            }
            row.Children.Add(make);
            if (!dbSearchGift && DatabaseEggs.SupportsUnhatched(enc, dbTrainer))
                row.Children.Add(Button("Generate as Egg", () => GeneratePreview(enc, true)));
            dbResults.Children.Add(new Border { Background = Green, CornerRadius = new CornerRadius(6), Padding = new Thickness(6), Child = row });
        }
    }

    async Task GeneratePreview(IEncounterInfo enc, bool unhatched = false)
    {
        dbPreview.Children.Clear();
        var trainer = dbTrainer ?? throw new InvalidOperationException("Choose a recipient game and search again.");
        if (!ReferenceEquals(dbSessionSave, session.Save)) throw new InvalidOperationException("The save session changed. Search again.");
        if (dbResultRevision != dbFilterRevision) throw new InvalidOperationException("Filters changed. Search again.");
        bool shiny = dbShiny.IsChecked == true; int nature = dbNature.SelectedIndex - 1;
        bool forward = dbForward.IsChecked == true;
        int revision = dbFilterRevision;
        dbCount.Text = "Generating with official encounter criteria…";
        try
        {
            var preview = await Task.Run(() => unhatched ? DatabaseEggs.Generate(enc, trainer, shiny, nature, true) : DatabaseService.Generate(enc, trainer, shiny, nature, forward));
            if (revision != dbFilterRevision || shiny != (dbShiny.IsChecked == true) || nature != dbNature.SelectedIndex - 1)
            { dbCount.Text = "Settings changed. Generate another preview."; return; }
            var analysis = new LegalityAnalysis(preview, trainer.Personal);
            dbCount.Text = "Preview ready above the result list.";
            dbPreview.Children.Add(new TextBlock { Text = $"{EditorSession.SpeciesName(preview)} • Lv. {preview.CurrentLevel} • {preview.Nature}{(preview.IsShiny ? " ★" : "")}", FontSize = 18, FontWeight = FontWeight.Bold, TextWrapping = TextWrapping.Wrap });
            dbPreview.Children.Add(SpriteCatalog.View(preview, 88));
            dbPreview.Children.Add(new TextBlock { Text = $"Origin: {GameName(preview.Version)} • Format: {preview.GetType().Name} • Met location ID: {preview.MetLocation}\nOT: {preview.OriginalTrainerName} • TID: {preview.DisplayTID}", TextWrapping = TextWrapping.Wrap });
            var report = new TextBlock { TextWrapping = TextWrapping.Wrap, IsVisible = false };
            dbPreview.Children.Add(Button("Show / hide report", () => { report.IsVisible = !report.IsVisible; if (report.IsVisible) report.Text = DatabaseService.Report(preview, trainer); return Task.CompletedTask; }));
            dbPreview.Children.Add(report);
            if (preview.IsEgg)
            {
                dbPreview.Children.Add(new TextBlock { Text = "Unhatched egg — read-only. Insert into the first empty unlocked PC slot of the loaded matching save, then export the save. Move to party in-game to hatch.", TextWrapping = TextWrapping.Wrap });
                var insertEgg = Button("Insert egg into first empty PC slot", () => {
                    if (!ReferenceEquals(trainer, session.Save) || !ReferenceEquals(dbSessionSave, session.Save) || revision != dbFilterRevision || pending || session.IsDraft || shiny != (dbShiny.IsChecked == true) || nature != dbNature.SelectedIndex - 1)
                        throw new InvalidOperationException("Session or settings changed. Finish drafts and generate a new preview.");
                    var dest = session.InsertGeneratedEgg(preview);
                    RenderEditor(); RenderBoxes(); dbPreview.Children.Clear(); pages.SelectedIndex = 1;
                    status.Text = $"Egg inserted into Box {dest.Box+1}, slot {dest.Slot+1}. Export save to keep it.";
                    return Task.CompletedTask;
                });
                insertEgg.IsEnabled = analysis.Parsed && analysis.Valid && ReferenceEquals(trainer, session.Save) && !session.IsDraft && !pending;
                dbPreview.Children.Add(Button("Copy legality report", () => CopyText(DatabaseService.Report(preview, trainer))));
                dbPreview.Children.Add(insertEgg);
                return;
            }
            var use = Button("Use as editable draft", () => {
                if (!ReferenceEquals(dbSessionSave, session.Save)) throw new InvalidOperationException("The save session changed. Search again.");
                if (pending) throw new InvalidOperationException("Apply or revert editor fields before loading a draft.");
                session.AdoptDatabaseDraft(preview); RenderEditor(); RenderBoxes(); pages.SelectedIndex = 0;
                dbPreview.Children.Clear(); status.Text = "Database Pokémon loaded as a draft. Export Pokémon or choose a party or PC destination."; return Task.CompletedTask;
            });
            use.IsEnabled = analysis.Parsed && analysis.Valid && (preview.Format >= 6 || preview is PK3) && (session.Save == null || session.Save.BlankPKM.GetType() == preview.GetType());
            AddDatabaseTracker(preview, trainer, use, report);
            dbPreview.Children.Add(Button("Copy legality report", () => { return CopyText(DatabaseService.Report(preview, trainer)); }));
            dbPreview.Children.Add(use);
        }
        catch { dbCount.Text = "Generation failed. See status below."; throw; }
    }
}
