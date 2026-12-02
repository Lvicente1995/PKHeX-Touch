using PKHeX.Core;
namespace PKHeX.Touch;
public sealed partial class EditorSession
{
    public static bool SupportsBoxMove(SaveFile sav) => sav.BlankPKM is PK3 or PK8 or PK9;
    public static SaveFile PrepareBoxMove(SaveFile sav, int sourceBox, int sourceSlot, int targetBox, int targetSlot)
    {
        if (!SupportsBoxMove(sav)) throw new InvalidOperationException("Box moves are not enabled for this save format.");
        foreach (var (box, slot) in new[] {(sourceBox,sourceSlot),(targetBox,targetSlot)})
        {
            if (box < 0 || box >= sav.BoxCount || slot < 0 || slot >= sav.BoxSlotCount || (sav.BoxesUnlocked > 0 && box >= sav.BoxesUnlocked)) throw new InvalidDataException("Choose an unlocked box and valid slot.");
            if (sav.GetBoxSlotFlags(box,slot) != StorageSlotSource.None) throw new InvalidDataException("Protected or referenced slot. Remove it from teams/favorites as applicable in-game first.");
        }
        if (sourceBox == targetBox && sourceSlot == targetSlot) throw new InvalidDataException("Choose a different slot.");
        var a = sav.GetBoxSlotAtIndex(sourceBox,sourceSlot);
        var b = sav.GetBoxSlotAtIndex(targetBox,targetSlot);
        if (a.Species == 0 || !a.Valid || (b.Species != 0 && !b.Valid)) throw new InvalidDataException("Empty source or invalid Pokémon data.");
        // Stage both writes on a separate save. The active save is unchanged if either fails.
        var work = sav.Clone();
        work.SetBoxSlotAtIndex(a.Clone(),targetBox,targetSlot,EntityImportSettings.None);
        work.SetBoxSlotAtIndex(b.Species == 0 ? work.BlankPKM : b.Clone(),sourceBox,sourceSlot,EntityImportSettings.None);
        return work;
    }
    public void MoveBoxSelection(int targetBox, int targetSlot)
    {
        var sav = Save ?? throw new InvalidOperationException("Open a save first.");
        if (IsDraft || IsPartySelection || !CanEdit || Box < 0 || Slot < 0) throw new InvalidOperationException("Select an editable PC Pokémon first.");
        Save = PrepareBoxMove(sav,Box,Slot,targetBox,targetSlot);
        Changed = HasAppliedChanges = true;
        Select(targetBox,targetSlot);
    }
}
