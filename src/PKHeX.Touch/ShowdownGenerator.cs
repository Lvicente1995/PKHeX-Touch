using System.Text.RegularExpressions;
using PKHeX.Core;
namespace PKHeX.Touch;

// Bounded, native-game-only search. Never creates a HOME tracker or suppresses a check.
public static class ShowdownGenerator
{
    public static bool Supported(SaveFile sav) => sav.BlankPKM is PK8 or PK9 || sav is SAV3E;
    public static PKM Generate(SaveFile sav, string text)
    {
        if (!Supported(sav)) throw new InvalidOperationException("Open an Emerald, Sword/Shield or Scarlet/Violet save first.");
        if (text.Length > 8192) throw new InvalidDataException("Paste one set (8192 characters maximum).");
        string header = text.Replace("\r", "").Split('\n').FirstOrDefault(x => !string.IsNullOrWhiteSpace(x))?.Split('@')[0].Trim() ?? "";
        header = Regex.Replace(header, @"\s+\([MF]\)$", "", RegexOptions.IgnoreCase);
        var nick = Regex.Match(header, @"^(.+)\s+\(([^()]+)\)$");
        string name = nick.Success ? nick.Groups[2].Value.Trim() : header;
        var probe = sav.BlankPKM;
        int species = Array.FindIndex(GameInfo.Strings.specieslist.ToArray(), x => string.Equals(x, name, StringComparison.OrdinalIgnoreCase));
        if (species <= 0 || species > probe.MaxSpeciesID) throw new InvalidDataException("Unknown species or unsupported form. Use an English base-form species name.");
        probe.Species = (ushort)species; probe.Version = sav.Version; probe.Language = sav.Language;
        probe.SetGender(probe.GetSaneGender()); probe.CurrentLevel = 100;
        probe.ClearNickname();
        // Reuse strict parser for validation; this probe is NEVER inserted or returned.
        if (probe is PK3 gen3) return Gen3ShowdownGenerator.Generate(sav, gen3, text);
        var requested = ShowdownText.Import(probe, text);
        var lines = text.Replace("\r", "").Split('\n').Select(x => x.Trim()).ToArray();
        bool Has(string key) => lines.Any(x => x.StartsWith(key + ":", StringComparison.OrdinalIgnoreCase));
        bool hasNature = lines.Any(x => x.EndsWith(" Nature", StringComparison.OrdinalIgnoreCase));
        var criteria = EncounterCriteria.Unrestricted with
        {
            Shiny = Has("Shiny") ? (requested.IsShiny ? Shiny.Always : Shiny.Never) : Shiny.Random,
            Gender = Regex.IsMatch(text.Replace("\r", "").Split('\n').First(x => !string.IsNullOrWhiteSpace(x)).Split('@')[0].Trim(), @"\s+\([MF]\)$", RegexOptions.IgnoreCase) ? (Gender)requested.Gender : Gender.Random,
            Ability = Has("Ability") ? requested.AbilityNumber switch { 1 => AbilityPermission.OnlyFirst, 2 => AbilityPermission.OnlySecond, 4 => AbilityPermission.OnlyHidden, _ => AbilityPermission.Any12H } : AbilityPermission.Any12H,
            Nature = hasNature ? requested.Nature : Nature.Random,
        };
        var encounters = DatabaseService.FindEncounters(sav, sav.Version, (ushort)species)
            .Where(e => e.Form == 0 && (!Has("Level") || e.LevelMin <= requested.CurrentLevel))
            .OrderByDescending(e => e.IsEgg && requested.CurrentLevel == 1).Take(48).ToArray();
        string? last = null; int attempts = 0;
        foreach (var enc in encounters)
        {
            for (int i = 0; i < 2; i++)
            {
                attempts++;
                try
                {
                    var ec = enc.IsEgg && Has("IVs") ? criteria with { IV_HP = (sbyte)requested.IV_HP, IV_ATK = (sbyte)requested.IV_ATK, IV_DEF = (sbyte)requested.IV_DEF, IV_SPA = (sbyte)requested.IV_SPA, IV_SPD = (sbyte)requested.IV_SPD, IV_SPE = (sbyte)requested.IV_SPE } : criteria;
                    var pk = enc.ConvertToPKM(sav, ec);
                    if (pk.IsEgg) pk.ForceHatchPKM(sav);
                    if (pk.IsEgg || pk.GetType() != probe.GetType() || pk.Species != species || pk.Form != 0 || pk.Version != sav.Version) continue;
                    // Keep encounter metadata; only apply fields explicitly supplied by the set.
                    var candidate = ShowdownText.Import(pk, text);
                    candidate.RefreshChecksum();
                    var la = new LegalityAnalysis(candidate, sav.Personal);
                    if (la.Parsed && la.Valid && candidate.Valid) return candidate;
                    last = DatabaseService.Report(candidate, sav);
                }
                catch (Exception ex) when (ex is InvalidDataException or InvalidOperationException or ArgumentException or NotSupportedException)
                { last = ex.Message; }
            }
        }
        throw new InvalidDataException($"No passing native encounter found in {attempts} attempts. No Pokémon created. This search is limited, so this does not prove the set is impossible. Try another set or use manual import.\n\n{last}");
    }
}
