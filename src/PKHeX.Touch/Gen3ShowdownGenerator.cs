using PKHeX.Core;
namespace PKHeX.Touch;

// Native Emerald preview. Never modify an existing Pokémon or bypass Core legality.
public static class Gen3ShowdownGenerator
{
    public static PKM Generate(SaveFile sav, PK3 probe, string text)
    {
        if (sav is not SAV3E) throw new InvalidOperationException("Gen III generation currently supports Emerald only.");
        var (criteria, level) = ShowdownText.ReadGen3Request(probe, text);
        var encounters = DatabaseService.FindEncounters(sav, sav.Version, probe.Species)
            .Where(e => e.Form == 0 && (e is EncounterEgg3 || e is EncounterStatic3 || e is EncounterSlot3) && (!level.HasValue || e.LevelMin <= level.Value))
            .OrderByDescending(e => e is EncounterEgg3).Take(48).ToArray();
        string last = "No supported native encounter found.";
        foreach (var enc in encounters)
        {
            try
            {
                // Core's static generator can search indefinitely with impossible exact IV criteria.
                // Use finite seed reversal for Method 1 instead. Wild exact-IV search is deferred.
                if (enc is EncounterSlot3 && criteria.IsSpecifiedIVsAll()) { last = "Exact wild IV search is not implemented yet."; continue; }
                if (enc is EncounterStatic3 { IsRoaming: true }) continue;
                // Generate valid metadata without imposing difficult RNG restrictions on Core's internal loops.
                var initialCriteria = enc is EncounterEgg3 && criteria.IsSpecifiedIVsAll()
                    ? EncounterCriteria.Unrestricted with { IV_HP = criteria.IV_HP, IV_ATK = criteria.IV_ATK, IV_DEF = criteria.IV_DEF, IV_SPA = criteria.IV_SPA, IV_SPD = criteria.IV_SPD, IV_SPE = criteria.IV_SPE }
                    : EncounterCriteria.Unrestricted;
                var original = enc.ConvertToPKM(sav, initialCriteria) as PK3;
                if (original == null || original.IsEgg || original.Species != probe.Species || original.Version != sav.Version || original.Form != 0) continue;
                IEnumerable<PK3> candidates = enc switch
                {
                    EncounterEgg3 => EggCandidates(original, criteria),
                    EncounterStatic3 => StaticCandidates(original, criteria),
                    _ => new[] { original }
                };
                foreach (var pk in candidates)
                {
                    if (!Matches(pk, criteria)) continue;
                    try
                    {
                        var result = ShowdownText.Import(pk, text);
                        result.RefreshChecksum();
                        var analysis = new LegalityAnalysis(result, sav.Personal);
                        if (analysis.Parsed && analysis.Valid && result.Valid) return result;
                        last = DatabaseService.Report(result, sav);
                    }
                    catch (Exception ex) when (ex is InvalidDataException or InvalidOperationException or ArgumentException or NotSupportedException) { last = ex.Message; }
                }
            }
            catch (Exception ex) when (ex is InvalidDataException or InvalidOperationException or ArgumentException or NotSupportedException) { last = ex.Message; }
        }
        throw new InvalidDataException("No passing Emerald encounter found in this limited search. No Pokémon created. Try omitting exact IVs or using a different set. A failed search is not proof of impossibility; no requested attributes were relaxed.\n\n" + last);
    }

    static bool Matches(PK3 pk, EncounterCriteria c)
    {
        return (c.Gender == Gender.Random || (Gender)pk.Gender == c.Gender)
            && (c.Nature == Nature.Random || pk.Nature == c.Nature)
            && (c.Shiny == Shiny.Random || pk.IsShiny == (c.Shiny == Shiny.Always))
            && c.IsSatisfiedAbility((int)(pk.PID & 1))
            && (!c.IsSpecifiedIVsAll() || (pk.IV_HP == c.IV_HP && pk.IV_ATK == c.IV_ATK && pk.IV_DEF == c.IV_DEF && pk.IV_SPA == c.IV_SPA && pk.IV_SPD == c.IV_SPD && pk.IV_SPE == c.IV_SPE));
    }

    static void SetPID(PK3 pk, uint pid)
    {
        pk.PID = pid;
        pk.RefreshAbility((int)(pid & 1));
    }

    // Core's egg encounter template already supplies hatched metadata. PID and IVs
    // are independently inherited/generated for these breeding encounters.
    static IEnumerable<PK3> EggCandidates(PK3 source, EncounterCriteria c)
    {
        var pk = source.Clone();
        // Keep the official egg encounter's trainer and met data. The new Core
        // checks the final trainer IDs and daycare PID constraints.
        if (c.IsSpecifiedIVsAll()) SetIVs(pk, c);
        int found = 0;
        int start = Random.Shared.Next(65536);
        int trials = c.Shiny == Shiny.Always ? 65536 * 8 : 250000;
        for (int i = 0; i < trials && found < 256; i++)
        {
            uint pid;
            if (c.Shiny == Shiny.Always)
            {
                // Enumerate the finite shiny PID space for the actual trainer,
                // rather than sampling the same candidates repeatedly.
                uint low = (uint)((start + (i >> 3)) & 0xFFFF);
                uint high = low ^ pk.TID16 ^ pk.SID16 ^ (uint)(i & 7);
                pid = (high << 16) | low;
            }
            else pid = (uint)Random.Shared.NextInt64(0, 1L << 32);
            if (pid == 0) continue;
            SetPID(pk, pid);
            if (!Matches(pk, c)) continue;
            found++;
            yield return pk.Clone();
        }
    }

    static void SetIVs(PK3 pk, EncounterCriteria c)
    {
        pk.IV_HP=c.IV_HP; pk.IV_ATK=c.IV_ATK; pk.IV_DEF=c.IV_DEF;
        pk.IV_SPA=c.IV_SPA; pk.IV_SPD=c.IV_SPD; pk.IV_SPE=c.IV_SPE;
    }

    static IEnumerable<PK3> StaticCandidates(PK3 source, EncounterCriteria c)
    {
        var pk = source.Clone();
        if (c.IsSpecifiedIVsAll())
        {
            var seeds = new uint[LCRNG.MaxCountSeedsIV];
            int count = LCRNGReversal.GetSeedsIVs(seeds, (uint)c.IV_HP, (uint)c.IV_ATK, (uint)c.IV_DEF, (uint)c.IV_SPA, (uint)c.IV_SPD, (uint)c.IV_SPE);
            SetIVs(pk,c);
            for (int i=0; i<count; i++)
            {
                uint hi = seeds[i] >> 16, lo = LCRNG.Prev(seeds[i]) >> 16;
                SetPID(pk, (hi << 16) | lo);
                if (Matches(pk,c)) yield return pk.Clone();
            }
            yield break;
        }
        int found = 0;
        for (int i=0; i<500000 && found<12; i++)
        {
            uint a = (uint)Random.Shared.NextInt64(0, 1L << 32), b = LCRNG.Next(a);
            uint iv1 = (LCRNG.Next(b) >> 16) & 0x7FFF, iv2 = (LCRNG.Next2(b) >> 16) & 0x7FFF;
            SetPID(pk, (b & 0xFFFF0000) | (a >> 16));
            pk.IV32 = (pk.IV32 & 0xC0000000u) | iv1 | (iv2 << 15);
            if (!Matches(pk,c)) continue;
            found++;
            yield return pk.Clone();
        }
    }
}
