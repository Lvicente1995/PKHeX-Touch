using System.Text;
using PKHeX.Core;

namespace PKHeX.Touch;

public enum SaveSearchField { Any, Species, Nickname, OriginalTrainer }

public static class SaveSearch
{
    static string Normalize(string? value) => (value ?? string.Empty).Replace("\0", string.Empty).Trim().Normalize(NormalizationForm.FormKC);
    public static bool Matches(PKM pk, string? query, SaveSearchField field, bool shinyOnly = false)
    {
        if (pk.Species == 0 || (shinyOnly && !pk.IsShiny)) return false;
        var text = Normalize(query);
        if (text.Length == 0) return true;
        bool Has(string? name) => Normalize(name).Contains(text, StringComparison.OrdinalIgnoreCase);
        return field switch
        {
            SaveSearchField.Species => Has(EditorSession.SpeciesName(pk)) || pk.Species.ToString() == text.TrimStart('#'),
            SaveSearchField.Nickname => Has(pk.Nickname),
            SaveSearchField.OriginalTrainer => Has(pk.OriginalTrainerName),
            _ => Has(EditorSession.SpeciesName(pk)) || Has(pk.Nickname) || Has(pk.OriginalTrainerName) || pk.Species.ToString() == text.TrimStart('#'),
        };
    }
}
