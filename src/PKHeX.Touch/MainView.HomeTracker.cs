using Avalonia.Controls;
using Avalonia.Input.Platform;
using Avalonia.Media;
using PKHeX.Core;

namespace PKHeX.Touch;
public sealed partial class MainView
{
    const string HomeWarning = "Advanced data: a nonzero tracker does not prove a real Pokémon HOME transfer. Preserve the Pokémon's own tracker. Zero means missing; not every Pokémon requires one.";
    static TextBlock HomeNote(string text) => new() { Text = text, TextWrapping = TextWrapping.Wrap, FontSize = 13 };
    async Task CopyText(string text)
    {
        var clipboard = TopLevel.GetTopLevel(this)?.Clipboard ?? throw new InvalidOperationException("Clipboard unavailable.");
        await clipboard.SetTextAsync(text);
        status.Text = "Copied to clipboard.";
    }
    void AddHomeTrackerEditor(StackPanel panel, PKM pk)
    {
        if (pk is not IHomeTrack tracker) return;
        Label(panel, "Pokémon HOME Tracker (hexadecimal)");
        var original = HomeTracker.Format(tracker.Tracker);
        var field = new TextBox { Text = original, MinHeight = 42, Watermark = "16 hexadecimal digits" };
        var note = HomeNote(tracker.Tracker == 0 ? "Tracker missing." : "Tracker present (not server-verified).");
        panel.Children.Add(field); panel.Children.Add(note); panel.Children.Add(HomeNote(HomeWarning));
        panel.Children.Add(Button("Copy tracker", () => CopyText(HomeTracker.Format(HomeTracker.Parse(field.Text)))));
        field.TextChanged += (_, _) => {
            try { note.Text = HomeTracker.Parse(field.Text) == 0 ? "Tracker missing." : "Tracker present (not server-verified)."; note.Foreground = Brush.Parse("#52616B"); }
            catch (InvalidDataException e) { note.Text = e.Message; note.Foreground = Brush.Parse("#B42318"); }
        };
        fieldChanges.Add(() => (field.Text ?? "") != original);
        edits.Add(p => { if ((field.Text ?? "") != original) HomeTracker.Set(p, field.Text); });
    }
    void AddDatabaseTracker(PKM preview, SaveFile trainer, Button use, TextBlock report)
    {
        var summary = HomeNote("");
        dbPreview.Children.Add(summary);
        bool FormatSupported() => (preview.Format >= 6 || preview is PK3) && (session.Save == null || session.Save.BlankPKM.GetType() == preview.GetType());
        void RefreshResult()
        {
            var result = new LegalityAnalysis(preview, trainer.Personal);
            bool valid = result.Parsed && result.Valid;
            use.IsEnabled = valid && FormatSupported();
            summary.Text = valid ? "Core legality check passed (not server verification)." : "Core legality check did not pass — cannot adopt in normal mode.";
            summary.Foreground = Brush.Parse(valid ? "#216740" : "#B42318");
            if (report.IsVisible) report.Text = DatabaseService.Report(preview, trainer);
        }
        RefreshResult();
        if (preview is not IHomeTrack home) return;
        Label(dbPreview, "Pokémon HOME Tracker (hexadecimal)");
        var field = new TextBox { Text = HomeTracker.Format(home.Tracker), MinHeight = 42, Watermark = "16 hexadecimal digits" };
        dbPreview.Children.Add(field);
        dbPreview.Children.Add(HomeNote(HomeWarning));
        if (home.Tracker == 0) dbPreview.Children.Add(HomeNote("Generated preview has no tracker. If Core requires a transfer record, use an authentically transferred Pokémon."));
        field.TextChanged += (_, _) => {
            if (string.Equals(field.Text, HomeTracker.Format(home.Tracker), StringComparison.OrdinalIgnoreCase) && use.IsEnabled) return;
            use.IsEnabled = false;
            summary.Text = "Tracker text changed. Apply and recheck before adopting.";
            summary.Foreground = Brush.Parse("#9B6200");
            report.IsVisible = false; report.Text = "";
        };
        dbPreview.Children.Add(Row(Button("Copy tracker", () => CopyText(HomeTracker.Format(HomeTracker.Parse(field.Text)))), Button("Apply tracker & recheck", () => {
            use.IsEnabled = false;
            if (!ReferenceEquals(dbSessionSave, session.Save) || dbResultRevision != dbFilterRevision)
                throw new InvalidOperationException("Session or filters changed. Generate another preview.");
            HomeTracker.Set(preview, field.Text);
            preview.RefreshChecksum();
            report.IsVisible = true;
            RefreshResult();
            status.Text = "Preview rechecked. No save slot changed.";
            return Task.CompletedTask;
        })));
    }
}
