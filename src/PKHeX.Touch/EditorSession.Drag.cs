using PKHeX.Core;
namespace PKHeX.Touch;
public sealed partial class EditorSession
{
    // -1 identifies the party. Validate before cloning/writing. Never mutate active save on failure.
    public static SaveFile PrepareDrag(SaveFile sav, int fromBox, int fromSlot, int toBox, int toSlot)
    {
        if (!SupportsBoxMove(sav)) throw new InvalidOperationException("Unsupported save format.");
        if (fromBox == toBox && fromSlot == toSlot) throw new InvalidDataException("Choose a different slot.");
        if (fromBox >= 0 && toBox >= 0)
        {
            var moved = PrepareBoxMove(sav, fromBox, fromSlot, toBox, toSlot);
            VerifyMovedEgg(sav.GetBoxSlotAtIndex(fromBox,fromSlot), moved.GetBoxSlotAtIndex(toBox,toSlot));
            VerifyMovedEgg(sav.GetBoxSlotAtIndex(toBox,toSlot), moved.GetBoxSlotAtIndex(fromBox,fromSlot));
            return moved;
        }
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
        if (a.Species == 0 || !a.Valid || (b.Species != 0 && !b.Valid)) throw new InvalidDataException("Invalid or empty Pokémon slot.");
        if (fromBox == -1 && toBox == -1 && b.Species == 0) throw new InvalidDataException("Reorder party by dropping on an occupied slot.");
        // For cross-storage operations, calculate the final non-egg count before writing.
        if (fromBox != toBox && (fromBox == -1 || toBox == -1))
        {
            static int Usable(PKM pk) => pk.Species != 0 && !pk.IsEgg ? 1 : 0;
            int count = Enumerable.Range(0,sav.PartyCount).Sum(i => Usable(sav.GetPartySlotAtIndex(i)));
            count += fromBox == -1 ? Usable(b)-Usable(a) : Usable(a)-Usable(b);
            if (count < 1) throw new InvalidDataException("Keep at least one non-egg party Pokémon.");
        }
        var work = sav.Clone();
        if (fromBox == -1 && toBox == -1)
        {
            if (!work.SwapPartySlots(fromSlot,toSlot))
                throw new InvalidDataException("Party swap failed; original save untouched.");
        }
        else if (fromBox == -1)
        {
            work.SetBoxSlotAtIndex(a.Clone(),toBox,toSlot,EntityImportSettings.None);
            if (b.Species == 0) work.DeletePartySlot(fromSlot);
            else WriteDragParty(work,b,fromSlot,true);
        }
        else
        {
            WriteDragParty(work,a,toSlot,b.Species != 0);
            work.SetBoxSlotAtIndex(b.Species == 0 ? work.BlankPKM : b.Clone(),fromBox,fromSlot,EntityImportSettings.None);
        }
        PKM At(int box,int slot) => box < 0 ? work.GetPartySlotAtIndex(slot) : work.GetBoxSlotAtIndex(box,slot);
        VerifyMovedEgg(a, At(toBox,toSlot), enteringParty: fromBox >= 0 && toBox == -1);
        if (b.Species != 0) VerifyMovedEgg(b, At(fromBox,fromSlot), enteringParty: toBox >= 0 && fromBox == -1);
        return work;
    }
    // Separate movement from the ordinary editable-draft party writer.
    static void WriteDragParty(SaveFile sav, PKM pk, int slot, bool replace)
    {
        if (!pk.IsEgg) { WritePartyPokemon(sav,pk,slot,replace); return; }
        CheckParty(sav);
        if (pk.GetType() != sav.BlankPKM.GetType() || pk.Species == 0 || !pk.Valid)
            throw new InvalidDataException("Invalid egg or mismatched save format.");
        if (slot < 0 || slot >= 6 || (replace ? slot >= sav.PartyCount : slot != sav.PartyCount))
            throw new InvalidDataException("Choose an occupied or next empty party slot.");
        var copy = pk.Clone();
        // Initialize missing party stats, without adapting the egg's trainer or hatch data.
        if (!copy.PartyStatsPresent) copy.ResetPartyStats();
        copy.RefreshChecksum();
        sav.SetPartySlotAtIndex(copy,slot,EntityImportSettings.Verbatim);
        VerifyMovedEgg(pk,sav.GetPartySlotAtIndex(slot), enteringParty: true);
    }
    static void VerifyMovedEgg(PKM before, PKM after, bool enteringParty = false)
    {
        if (!before.IsEgg || before.Species == 0) return;
        if (!after.Valid || !after.IsEgg || before.GetType() != after.GetType())
            throw new InvalidDataException("Egg state changed; original save untouched.");
        // Only allow the exact expected initialization when entering the party.
        // PK8/PK9 store current HP and status within the stored data, not only the party tail.
        var expected = before.Clone();
        if (enteringParty && !before.PartyStatsPresent)
        {
            expected.ResetPartyStats();
            if (!after.PartyStatsPresent || after.Stat_HPCurrent != expected.Stat_HPCurrent || after.Stat_HPMax != expected.Stat_HPMax || after.Status_Condition != expected.Status_Condition || after.Stat_Level != expected.Stat_Level || after.Stat_ATK != expected.Stat_ATK || after.Stat_DEF != expected.Stat_DEF || after.Stat_SPA != expected.Stat_SPA || after.Stat_SPD != expected.Stat_SPD || after.Stat_SPE != expected.Stat_SPE)
                throw new InvalidDataException("Egg party stats were not initialized as expected; original save untouched.");
        }
        var a = new byte[expected.SIZE_STORED]; var b = new byte[after.SIZE_STORED];
        expected.WriteDecryptedDataStored(a); after.Clone().WriteDecryptedDataStored(b);
        if (!a.AsSpan().SequenceEqual(b))
            throw new InvalidDataException("Egg data changed during movement; original save untouched.");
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
