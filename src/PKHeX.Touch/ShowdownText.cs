using System.Text.RegularExpressions;
using PKHeX.Core;

namespace PKHeX.Touch;

// A deliberately limited, explicit single-set adapter. Unrecognized lines are errors,
// not silently ignored. The selected entity supplies encounter/OT data.
public static class ShowdownText
{
    public static bool Supported(PKM pk) => (pk is PK8 or PK9) && pk.Form == 0 && !pk.IsEgg && pk.Species != 0;
    static readonly string[] Stats = ["HP", "Atk", "Def", "SpA", "SpD", "Spe"];
    static int Find(IReadOnlyList<string> names, string value, int max)
    {
        for (int i = 1; i < names.Count && i <= max; i++)
            if (string.Equals(names[i], value.Trim(), StringComparison.OrdinalIgnoreCase)) return i;
        throw new InvalidDataException($"Unknown or unsupported value: {value}");
    }
    static int Number(string value, int min, int max)
    {
        if (!int.TryParse(value.Trim(), out int n) || n < min || n > max)
            throw new InvalidDataException($"Expected a number from {min} to {max}: {value}");
        return n;
    }
    static int[] ParseStats(string text, int initial, int max)
    {
        var result = Enumerable.Repeat(initial, 6).ToArray();
        var seen = new HashSet<int>();
        foreach (var part in text.Split('/'))
        {
            var m = Regex.Match(part.Trim(), @"^(\d+)\s+(HP|Atk|Def|SpA|SpD|Spe)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
            if (!m.Success) throw new InvalidDataException($"Invalid stat entry: {part}");
            int i = Array.FindIndex(Stats, s => string.Equals(s, m.Groups[2].Value, StringComparison.OrdinalIgnoreCase));
            if (!seen.Add(i)) throw new InvalidDataException($"Duplicate stat: {Stats[i]}");
            result[i] = Number(m.Groups[1].Value, 0, max);
        }
        return result;
    }
    public static PKM Import(PKM source, string text)
    {
        if (!Supported(source)) throw new InvalidOperationException("Select a non-egg, base-form PK8 or PK9 Pokémon first.");
        if (text.Length > 8192) throw new InvalidDataException("Paste one Showdown set (maximum 8192 characters).");
        var lines = text.Replace("\r", "").Split('\n').Select(s => s.Trim()).Where(s => s.Length != 0).ToArray();
        if (lines.Length == 0) throw new InvalidDataException("Paste a Showdown set first.");
        var pk = source.Clone();
        var header = lines[0].Split('@');
        if (header.Length > 2) throw new InvalidDataException("Invalid held item header.");
        string name = header[0].Trim();
        byte? gender = null;
        var g = Regex.Match(name, @"\s+\(([MF])\)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        if (g.Success) { gender = g.Groups[1].Value.Equals("M", StringComparison.OrdinalIgnoreCase) ? (byte)0 : (byte)1; name = name[..g.Index].Trim(); }
        var nick = Regex.Match(name, @"^(.+)\s+\(([^()]+)\)$");
        string species = nick.Success ? nick.Groups[2].Value.Trim() : name;
        if (!string.Equals(species, EditorSession.SpeciesName(source), StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Set species must match the selected Pokémon. Create or select the matching species first. Alternate forms are not supported yet.");
        if (nick.Success)
        {
            string nickname = nick.Groups[1].Value.Trim();
            if (nickname.Length > pk.MaxStringLengthNickname) throw new InvalidDataException("Nickname too long.");
            pk.SetNickname(nickname);
        }
        if (gender.HasValue) pk.Gender = gender.Value;
        pk.HeldItem = header.Length == 2 ? Find(GameInfo.Strings.GetItemStrings(pk.Context, pk.Version), header[1], pk.MaxItemID) : 0;
        var moves = new List<ushort>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        bool? shiny = null;
        foreach (var line in lines.Skip(1))
        {
            if (line.StartsWith("- ", StringComparison.Ordinal))
            {
                if (moves.Count == 4) throw new InvalidDataException("At most four moves are supported. Paste only one set.");
                ushort move = (ushort)Find(GameInfo.Strings.movelist, line[2..], pk.MaxMoveID);
                if (moves.Contains(move)) throw new InvalidDataException("Duplicate move.");
                moves.Add(move); continue;
            }
            if (line.EndsWith(" Nature", StringComparison.OrdinalIgnoreCase))
            {
                if (!seen.Add("Nature")) throw new InvalidDataException("Duplicate nature.");
                int n = Array.FindIndex(GameInfo.Strings.natures.ToArray(), s => s.Equals(line[..^7].Trim(), StringComparison.OrdinalIgnoreCase));
                if (n is < 0 or > 24) throw new InvalidDataException("Unknown nature.");
                pk.Nature = pk.StatAlignment = (Nature)n; continue;
            }
            int colon = line.IndexOf(':');
            if (colon < 1) throw new InvalidDataException($"Unsupported line: {line}");
            string key = line[..colon].Trim().ToUpperInvariant(), value = line[(colon+1)..].Trim();
            if (!seen.Add(key)) throw new InvalidDataException($"Duplicate field: {key}");
            switch (key)
            {
                case "ABILITY":
                    int ability = Find(GameInfo.Strings.abilitylist, value, pk.MaxAbilityID);
                    pk.SetAbility(ability);
                    if (pk.Ability != ability) throw new InvalidDataException("Ability is not available for this species.");
                    break;
                case "LEVEL": pk.CurrentLevel = (byte)Number(value, 1, 100); break;
                case "HAPPINESS": pk.CurrentFriendship = (byte)Number(value, 0, 255); break;
                case "SHINY":
                    shiny = value.Equals("Yes", StringComparison.OrdinalIgnoreCase) ? true : value.Equals("No", StringComparison.OrdinalIgnoreCase) ? false : throw new InvalidDataException("Shiny must be Yes or No."); break;
                case "EVS":
                    var ev = ParseStats(value, 0, 252); EditorSession.ValidateEVs(pk, ev);
                    pk.EV_HP=ev[0]; pk.EV_ATK=ev[1]; pk.EV_DEF=ev[2]; pk.EV_SPA=ev[3]; pk.EV_SPD=ev[4]; pk.EV_SPE=ev[5]; break;
                case "IVS":
                    var iv = ParseStats(value, 31, 31);
                    pk.IV_HP=iv[0]; pk.IV_ATK=iv[1]; pk.IV_DEF=iv[2]; pk.IV_SPA=iv[3]; pk.IV_SPD=iv[4]; pk.IV_SPE=iv[5]; break;
                default: throw new InvalidDataException($"Unsupported Showdown field: {key}. Remove it and edit that property separately.");
            }
        }
        if (moves.Count > 0)
        {
            while (moves.Count < 4) moves.Add(0);
            pk.Move1=moves[0]; pk.Move2=moves[1]; pk.Move3=moves[2]; pk.Move4=moves[3];
            pk.Move1_PPUps=pk.Move2_PPUps=pk.Move3_PPUps=pk.Move4_PPUps=0;
            pk.Move1_PP=pk.GetMovePP(pk.Move1,0); pk.Move2_PP=pk.GetMovePP(pk.Move2,0); pk.Move3_PP=pk.GetMovePP(pk.Move3,0); pk.Move4_PP=pk.GetMovePP(pk.Move4,0);
        }
        if (shiny.HasValue && pk.IsShiny != shiny.Value) pk.SetIsShiny(shiny.Value);
        EditorSession.ValidateEVs(pk, EditorSession.ReadEVs(pk));
        if (pk.TID16 != source.TID16 || pk.SID16 != source.SID16 || pk.OriginalTrainerName != source.OriginalTrainerName ||
            (pk is IHomeTrack changed && source is IHomeTrack original && changed.Tracker != original.Tracker))
            throw new InvalidDataException("Import would modify trainer or transfer identity. Changes rejected.");
        pk.RefreshChecksum(); return pk;
    }
    public static string Export(PKM pk)
    {
        if (!Supported(pk)) throw new InvalidOperationException("Showdown preview supports base-form PK8 and PK9 only.");
        string species = EditorSession.SpeciesName(pk);
        string name = pk.IsNicknamed && pk.Nickname != species ? $"{pk.Nickname} ({species})" : species;
        if (pk.Gender < 2) name += pk.Gender == 0 ? " (M)" : " (F)";
        if (pk.HeldItem != 0) name += " @ " + EditorSession.NameAt(GameInfo.Strings.GetItemStrings(pk.Context,pk.Version),pk.HeldItem);
        var result = new List<string> { name, $"Level: {pk.CurrentLevel}", $"Shiny: {(pk.IsShiny ? "Yes" : "No")}", $"Happiness: {pk.CurrentFriendship}", "EVs: " + Spread(EditorSession.ReadEVs(pk)), $"{pk.Nature} Nature", "IVs: " + Spread([pk.IV_HP,pk.IV_ATK,pk.IV_DEF,pk.IV_SPA,pk.IV_SPD,pk.IV_SPE]) };
        if (pk.Ability != 0) result.Insert(1, "Ability: " + EditorSession.NameAt(GameInfo.Strings.abilitylist,pk.Ability));
        foreach (var move in new[] {pk.Move1,pk.Move2,pk.Move3,pk.Move4}) if (move != 0) result.Add("- " + EditorSession.NameAt(GameInfo.Strings.movelist,move));
        return string.Join("\n", result);
    }
    static string Spread(int[] values) => string.Join(" / ", values.Select((v,i) => $"{v} {Stats[i]}"));
}
