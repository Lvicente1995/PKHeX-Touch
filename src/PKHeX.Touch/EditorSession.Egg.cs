using PKHeX.Core;
namespace PKHeX.Touch;
public sealed partial class EditorSession
{
    public (int Box, int Slot) InsertGeneratedEgg(PKM pk)
    {
        var sav = Save ?? throw new InvalidOperationException("Open a matching save first.");
        if (IsDraft || !pk.IsEgg || !pk.Valid || pk.Species == 0 || pk.Version != sav.Version ||
            pk.GetType() != sav.BlankPKM.GetType() || pk is not (PK8 or PK9))
            throw new InvalidOperationException("Finish the draft and use a native valid egg for this save.");
        var la = new LegalityAnalysis(pk, sav.Personal);
        if (!la.Parsed || !la.Valid) throw new InvalidDataException("Egg failed Core legality.");
        for (int b = 0; b < sav.BoxCount; b++)
        {
            if (sav.BoxesUnlocked > 0 && b >= sav.BoxesUnlocked) break;
            for (int s = 0; s < sav.BoxSlotCount; s++)
            {
                if (sav.GetBoxSlotFlags(b,s) != StorageSlotSource.None || sav.GetBoxSlotAtIndex(b,s).Species != 0) continue;
                var work = sav.Clone();
                var copy = pk.Clone(); copy.RefreshChecksum();
                work.SetBoxSlotAtIndex(copy,b,s,EntityImportSettings.None);
                var stored = work.GetBoxSlotAtIndex(b,s);
                if (!stored.Valid || !stored.IsEgg || stored.Species != copy.Species || stored.PID != copy.PID || stored.ID32 != copy.ID32)
                    throw new InvalidDataException("Egg write verification failed; original save untouched.");
                Save = work; Changed = HasAppliedChanges = true;
                Select(b,s);
                return (b,s);
            }
        }
        throw new InvalidOperationException("No empty unlocked PC slot available.");
    }
}
