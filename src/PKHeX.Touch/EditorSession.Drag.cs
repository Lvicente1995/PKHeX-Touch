using PKHeX.Core;
namespace PKHeX.Touch;
public sealed partial class EditorSession
{
    // -1 identifies the party. Validate before cloning/writing. Never mutate active save on failure.
    public static SaveFile PrepareDrag(SaveFile sav, int fromBox, int fromSlot, int toBox, int toSlot)
    {
        if (!SupportsBoxMove(sav)) throw new InvalidOperationException("Unsupported save format.");
        if (fromBox == toBox && fromSlot == toSlot) throw new InvalidDataException("Choose a different slot.");
        if (fromBox >= 0 && toBox >= 0) return PrepareBoxMove(sav, fromBox, fromSlot, toBox, toSlot);
        CheckParty(sav);
        void BoxCheck(int box, int slot)
        {
            if (box < 0 || box >= sav.BoxCount || slot < 0 || slot >= sav.BoxSlotCount || (sav.BoxesUnlocked > 0 && box >= sav.BoxesUnlocked) || sav.GetBoxSlotFlags(box,slot) != StorageSlotSource.None)
                throw new InvalidDataException("Invalid, locked or referenced PC slot.");
        }
        if (fromBox < -1 || toBox < -1) throw new InvalidDataException("Invalid location.");
        if (fromBox == -1 && (fromSlot < 0 || fromSlot >= sav.PartyCount)) throw new InvalidDataException("Empty party source.");
        if (toBox == -1 && (toSlot < 0 || toSlot >= 6 || toSlot > sav.PartyCount)) throw new InvalidDataException("Choose an occupied party slot or the next empty slot.");
        if (fromBox >= 0) BoxCheck(fromBox,fromSlot);
        if (toBox >= 0) BoxCheck(toBox,toSlot);
        PKM a = fromBox == -1 ? sav.GetPartySlotAtIndex(fromSlot) : sav.GetBoxSlotAtIndex(fromBox,fromSlot);
        PKM b = toBox == -1 ? (toSlot == sav.PartyCount ? sav.BlankPKM : sav.GetPartySlotAtIndex(toSlot)) : sav.GetBoxSlotAtIndex(toBox,toSlot);
        if (a.Species == 0 || !a.Valid || a.IsEgg || (b.Species != 0 && (!b.Valid || b.IsEgg))) throw new InvalidDataException("Invalid or egg Pokémon; use supported non-egg slots.");
        if (fromBox == -1 && toBox == -1 && b.Species == 0) throw new InvalidDataException("Reorder party by dropping on an occupied slot.");
        if (fromBox == -1 && toBox >= 0 && b.Species == 0 && !Enumerable.Range(0,sav.PartyCount).Any(i=>i!=fromSlot && sav.GetPartySlotAtIndex(i) is { Species: > 0, IsEgg: false }))
            throw new InvalidDataException("Keep at least one non-egg party Pokémon.");
        var work = sav.Clone();
        if (fromBox == -1 && toBox == -1)
        {
            work.SetPartySlotAtIndex(b.Clone(),fromSlot,EntityImportSettings.None);
            work.SetPartySlotAtIndex(a.Clone(),toSlot,EntityImportSettings.None);
        }
        else if (fromBox == -1)
        {
            work.SetBoxSlotAtIndex(a.Clone(),toBox,toSlot,EntityImportSettings.None);
            if (b.Species == 0) work.DeletePartySlot(fromSlot);
            else WritePartyPokemon(work,b,fromSlot,true);
        }
        else
        {
            WritePartyPokemon(work,a,toSlot,b.Species != 0);
            work.SetBoxSlotAtIndex(b.Species == 0 ? work.BlankPKM : b.Clone(),fromBox,fromSlot,EntityImportSettings.None);
        }
        return work;
    }
    public void DragMove(int fromBox,int fromSlot,int toBox,int toSlot)
    {
        if (IsDraft) throw new InvalidOperationException("Finish draft first.");
        var sav = Save ?? throw new InvalidOperationException("Open a save first.");
        Save = PrepareDrag(sav,fromBox,fromSlot,toBox,toSlot);
        Changed = HasAppliedChanges = true;
        if (toBox == -1) SelectParty(toSlot); else Select(toBox,toSlot);
    }
}
