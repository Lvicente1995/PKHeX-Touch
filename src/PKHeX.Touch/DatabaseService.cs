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

    public static PKM Generate(IEncounterInfo encounter, SaveFile trainer, bool shiny, int nature)
    {
        if (encounter.IsEgg) throw new InvalidOperationException("Egg generation is not supported in this preview.");
        var criteria = EncounterCriteria.Unrestricted with
        {
            Shiny = shiny ? Shiny.Always : Shiny.Random,
            Nature = nature < 0 ? Nature.Random : (Nature)nature,
        };
        var pk = encounter.ConvertToPKM(trainer, criteria);
        if (pk.GetType() != trainer.BlankPKM.GetType())
            throw new InvalidOperationException("This encounter produces a different Pokémon format. Cross-generation conversion is not enabled.");
        pk.RefreshChecksum();
        if (!pk.Valid || pk.IsEgg || pk.Species != encounter.Species)
            throw new InvalidDataException("Core did not generate a supported non-egg Pokémon of the selected species.");
        if (shiny && !pk.IsShiny) throw new InvalidOperationException("Core could not satisfy the shiny request for this encounter. Try another encounter or turn off the request.");
        if (nature >= 0 && (int)pk.Nature != nature) throw new InvalidOperationException("Core could not satisfy the requested nature. Choose Any nature or another encounter.");
        return pk;
    }

    public static string Report(PKM pk, SaveFile? save = null)
    {
        var analysis = save == null ? new LegalityAnalysis(pk) : new LegalityAnalysis(pk, save.Personal);
        var report = LegalityLocalizationContext.Create(analysis, "en").Report(true);
        return (analysis.Parsed ? analysis.Valid ? "Legal according to Core" : "Core reports legality issues" : "Analysis incomplete") + "\n\n" + report;
    }
}
