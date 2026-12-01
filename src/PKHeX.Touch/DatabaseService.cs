using PKHeX.Core;
using PKHeX.Core.Searching;

namespace PKHeX.Touch;

// All searches use the embedded data from the pinned upstream Core, never a web service.
public static class DatabaseService
{
    public static IEncounterInfo[] FindEncounters(SaveFile context, GameVersion version, ushort species)
    {
        var probe = context.BlankPKM;
        if (species == 0 || species > probe.MaxSpeciesID)
            throw new ArgumentOutOfRangeException(nameof(species), "Species outside the selected game's range.");
        var forms = context.Personal.GetFormEntry(species, 0).FormCount;
        var results = new List<IEncounterInfo>();
        EncounterMovesetGenerator.ResetFilters();
        try
        {
            for (byte form = 0; form < forms; form++)
            {
                if (FormInfo.IsBattleOnlyForm(species, form, probe.Format)) continue;
                probe.Species = species;
                probe.Form = form;
                probe.SetGender(probe.GetSaneGender());
                EncounterMovesetGenerator.OptimizeCriteria(probe, context);
                // Materialize before changing the probe for the next form.
                results.AddRange(EncounterMovesetGenerator.GenerateEncounters(probe, ReadOnlyMemory<ushort>.Empty, new GameVersion[] { version })
                    .Where(e => e.Species == species));
            }
            return results.Distinct().ToArray();
        }
        finally { EncounterMovesetGenerator.ResetFilters(); }
    }

    public static MysteryGift[] FindGifts(ushort species) => EncounterEvent.GetAllEvents()
        .Where(g => g.Species == species && g.IsEntity && !g.IsItem).ToArray();

    // Gen III distributions are encounter templates, not Wonder Cards.
    public static IEncounterInfo[] FindGiftEncounters(ushort species, int generation)
    {
        var results = new List<IEncounterInfo>();
        if ((generation == 0 || generation == 3) && species is > 0 and <= 386)
        {
            foreach (var version in new[] { GameVersion.E, GameVersion.R, GameVersion.S, GameVersion.FR, GameVersion.LG })
            {
                var probe = new PK3 { Species = species, Version = version, CurrentLevel = 100, MetLevel = 1 };
                probe.SetGender(probe.GetSaneGender());
                var chain = EncounterOrigin.GetOriginChain(probe, 3, EntityContext.Gen3);
                results.AddRange(EncounterGenerator3.Instance.GetPossible(probe, chain, version, EncounterTypeGroup.Mystery).Where(e => e.Species == species));
            }
        }
        if (generation != 3) results.AddRange(FindGifts(species).Where(g => generation == 0 || g.Generation == generation));
        return results.Distinct().ToArray();
    }

    public static PKM Generate(IEncounterInfo encounter, SaveFile trainer, bool shiny, int nature, bool allowForwardTransfer = false)
    {
        if (encounter.IsEgg) throw new InvalidOperationException("Egg generation is not supported in this preview.");
        var criteria = EncounterCriteria.Unrestricted with
        {
            Shiny = shiny ? Shiny.Always : Shiny.Random,
            Nature = nature < 0 ? Nature.Random : (Nature)nature,
        };
        var pk = encounter.ConvertToPKM(trainer, criteria);
        pk = ConvertForSave(pk, trainer, allowForwardTransfer);
        pk.RefreshChecksum();
        if (!pk.Valid || pk.IsEgg || pk.Species != encounter.Species)
            throw new InvalidDataException("Core did not generate a supported non-egg Pokémon of the selected species.");
        if (shiny && !pk.IsShiny) throw new InvalidOperationException("Core could not satisfy the shiny request for this encounter. Try another encounter or turn off the request.");
        if (nature >= 0 && (int)pk.Nature != nature) throw new InvalidOperationException("Core could not satisfy the requested nature. Choose Any nature or another encounter.");
        return pk;
    }

    // The only permitted conversions are Core-supported routes. Never enable its
    // reflection-based incompatible conversion fallback. Same-generation GameCube
    // formats are legitimate even when their runtime classes differ from PK3.
    public static PKM ConvertForSave(PKM pk, SaveFile target, bool allowForwardTransfer = false)
    {
        var blank = target.BlankPKM;
        if (pk.Species == 0 || pk.IsEgg || pk.Species > blank.MaxSpeciesID)
            throw new InvalidDataException("This Pokémon is an egg, empty, or outside the recipient game's species range.");
        if (pk.GetType() == blank.GetType()) return pk;
        if (pk.Format > blank.Format)
            throw new InvalidOperationException($"Backward transfer from {pk.GetType().Name} to {blank.GetType().Name} is disabled.");
        if (pk.Format != blank.Format && !allowForwardTransfer)
            throw new InvalidOperationException($"Transfer from {pk.GetType().Name} to {blank.GetType().Name} requires enabling supported forward transfers.");
        var previous = EntityConverter.AllowIncompatibleConversion;
        PKM? converted;
        EntityConverterResult result;
        try
        {
            EntityConverter.AllowIncompatibleConversion = EntityCompatibilitySetting.DisallowIncompatible;
            converted = EntityConverter.ConvertToType(pk.Clone(), blank.GetType(), out result);
        }
        finally { EntityConverter.AllowIncompatibleConversion = previous; }
        if (converted is null || result != EntityConverterResult.Success || converted.GetType() != blank.GetType() || converted.Species != pk.Species || converted.IsEgg)
            throw new InvalidOperationException($"No supported transfer from {pk.GetType().Name} to {blank.GetType().Name}: {result}.");
        converted.RefreshChecksum();
        if (!converted.Valid) throw new InvalidDataException("Converted Pokémon failed format validation.");
        return converted;
    }

    public static string Report(PKM pk, SaveFile? save = null)
    {
        var analysis = save == null ? new LegalityAnalysis(pk) : new LegalityAnalysis(pk, save.Personal);
        var report = LegalityLocalizationContext.Create(analysis, "en").Report(true);
        return (analysis.Parsed ? analysis.Valid ? "Legal according to Core" : "Core reports legality issues" : "Analysis incomplete") + "\n\n" + report;
    }
}
