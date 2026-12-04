using Avalonia.Controls;
using Avalonia.Media;
using PKHeX.Core;
namespace PKHeX.Touch;
public sealed partial class MainView
{
    Task ShowGenerateSet()
    {
        if (pending || session.IsDraft) throw new InvalidOperationException("Apply or revert fields and finish the existing draft first.");
        var sav = session.Save ?? throw new InvalidOperationException("Open an Emerald, Sword/Shield or Scarlet/Violet save first.");
        if (!ShowdownGenerator.Supported(sav)) throw new InvalidOperationException("Native generation currently supports Emerald, Sword/Shield and Scarlet/Violet.");
        var selected = session.Entity;
        var panel = new StackPanel { Spacing = 6 };
        var input = new TextBox { AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, MinHeight = 160, Watermark = "Paste one Showdown set" };
        var report = new TextBlock { TextWrapping = TextWrapping.Wrap };
        PKM? candidate = null;
        bool Current() => ReferenceEquals(sav, session.Save) && ReferenceEquals(selected, session.Entity) && !session.IsDraft && !pending;
        var use = Button("Use generated draft", () => {
            if (!Current() || candidate == null || !new LegalityAnalysis(candidate, sav.Personal).Valid) throw new InvalidOperationException("Preview is stale or invalid. Generate again.");
            session.AdoptDatabaseDraft(candidate); RenderEditor(); RenderBoxes(); pages.SelectedIndex = 0;
            status.Text = "Generated draft. Choose an empty destination; export save to keep it."; return Task.CompletedTask;
        });
        use.IsEnabled = false;
        input.TextChanged += (_,_) => { candidate = null; use.IsEnabled = false; report.Text = ""; };
        panel.Children.Add(new TextBlock { Text = "Generate Legal Pokémon", FontWeight = FontWeight.Bold });
        panel.Children.Add(new TextBlock { Text = "Search native encounters and hatched eggs in the loaded game. Only passing Core results are offered. Emerald: breeding, static and limited wild encounters; correlated IVs are never overwritten. No transfers, teams or alternate forms. Local legality is not online verification.", TextWrapping = TextWrapping.Wrap });
        panel.Children.Add(input);
        panel.Children.Add(Row(Button("Generate preview", async () => {
            if (!Current()) throw new InvalidOperationException("Session changed. Open generator again.");
            string text = input.Text ?? ""; candidate = null; use.IsEnabled = false; report.Text = "Searching encounters…"; input.IsEnabled = false;
            try {
                var result = await Task.Run(() => ShowdownGenerator.Generate(sav, text));
                if (!Current() || input.Text != text) throw new InvalidOperationException("Session changed. Generate again.");
                candidate = result; report.Text = ShowdownText.Export(result) + "\n\n" + DatabaseService.Report(result, sav); use.IsEnabled = true;
            } catch (Exception ex) { report.Text = ex.Message; }
            finally { input.IsEnabled = true; }
        }), use, Button("Cancel", () => { editor.Children.Remove(panel); return Task.CompletedTask; })));
        panel.Children.Add(report); editor.Children.Insert(0,panel); pages.SelectedIndex = 0; status.Text = "Paste a set at the top of Editor.";
        return Task.CompletedTask;
    }
}
