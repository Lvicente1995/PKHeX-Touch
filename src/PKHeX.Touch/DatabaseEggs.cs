using PKHeX.Core;
namespace PKHeX.Touch;

// Native breeding templates only; event eggs and cross-game egg transfers are deferred.
public static class DatabaseEggs
{
    public static bool Supported(IEncounterInfo enc, SaveFile? sav) => sav != null &&
        enc.Version == sav.Version && enc.Context == sav.Context &&
        ((enc is EncounterEgg3 && sav.BlankPKM is PK3) ||
         (enc is EncounterEgg8 && sav.BlankPKM is PK8) ||
         (enc is EncounterEgg9 && sav.BlankPKM is PK9));
    public static bool SupportsUnhatched(IEncounterInfo enc, SaveFile? sav) =>
        Supported(enc, sav) && enc is EncounterEgg8 or EncounterEgg9;

    public static PKM Generate(IEncounterInfo enc, SaveFile sav, bool shiny, int nature, bool unhatched)
    {
        if (!Supported(enc, sav) || (unhatched && !SupportsUnhatched(enc, sav)))
            throw new InvalidOperationException("This native breeding template or egg state is not supported yet.");
        if (nature < -1 || nature > 24) throw new ArgumentOutOfRangeException(nameof(nature));
        var c = EncounterCriteria.Unrestricted with
        {
            Shiny = shiny ? Shiny.Always : Shiny.Never,
            Nature = nature < 0 ? Nature.Random : (Nature)nature,
        };
        // Gen III's upstream generator handles daycare PID rules and the final trainer IDs.
        // No gender/ability restrictions are passed here, so these criteria remain feasible.
        string last = "No candidate.";
        for (int i = 0; i < 8; i++)
        {
            var pk = enc.ConvertToPKM(sav, c);
            if (pk.GetType() != sav.BlankPKM.GetType() || pk.Species != enc.Species || pk.Version != sav.Version)
                throw new InvalidDataException("Core returned a different game, format or species.");
            if (unhatched)
            {
                pk.IsEgg = true;
                pk.Nickname = SpeciesName.GetEggName(pk.Language, pk.Format);
                pk.IsNicknamed = true;
                pk.MetLocation = 0;
                pk.MetDate = null;
                pk.OriginalTrainerFriendship = (byte)EggStateLegality.GetMaximumEggHatchCycles(pk);
                pk.HeldItem = 0;
            }
            else if (pk.IsEgg) pk.ForceHatchPKM(sav);
            pk.RefreshChecksum();
            var la = new LegalityAnalysis(pk, sav.Personal);
            if (pk.Valid && la.Parsed && la.Valid && pk.IsEgg == unhatched &&
                (!shiny || pk.IsShiny) && (nature < 0 || (int)pk.Nature == nature)) return pk;
            last = DatabaseService.Report(pk, sav);
        }
        throw new InvalidDataException("No passing egg preview found. No save changes made.\n\n" + last);
    }
}
