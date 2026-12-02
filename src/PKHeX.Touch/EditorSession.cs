using PKHeX.Core;

namespace PKHeX.Touch;

// Original bytes are never modified. Save exports are always explicit copies.
public sealed partial class EditorSession
{
    public SaveFile? Save { get; private set; }
    public PKM? Entity { get; private set; }
    public string FileName { get; private set; } = "";
    public int Box { get; private set; } = -1;
    public int Slot { get; private set; } = -1;
    public bool Changed { get; private set; }
    bool HasAppliedChanges;
    public bool IsPartySelection { get; private set; }
    public bool IsDraft { get; private set; }
    public bool AdvancedEVs { get; set; }
    // Only formats with the ordinary EV system; Let's Go and Legends Arceus use other mechanics.
    public static bool UsesStandardEVs(PKM pk) => pk is PK3 or PK6 or PK7 or PK8 or PB8 or PK9 or PA9;
    public static int[] ReadEVs(PKM pk) => [pk.EV_HP, pk.EV_ATK, pk.EV_DEF, pk.EV_SPA, pk.EV_SPD, pk.EV_SPE];
    public static int EVCap(PKM pk, bool advanced) => advanced ? 255 : Math.Min(pk.MaxEV, pk.Format <= 5 ? 255 : 252);
    public static void ValidateEVs(PKM pk, IReadOnlyList<int> values, bool advanced = false)
    {
        if (!UsesStandardEVs(pk)) throw new InvalidOperationException("This format does not use the standard EV editor.");
        if (values.Count != 6 || values.Any(v => v < 0 || v > EVCap(pk, advanced)))
            throw new InvalidDataException($"EVs must be between 0 and {EVCap(pk, advanced)} per stat.");
        if (!advanced && values.Sum() > 510)
            throw new InvalidDataException($"EV total {values.Sum()} exceeds 510. Reduce it by {values.Sum() - 510}.");
    }
    void ValidateEntityEVs(PKM pk)
    {
        if (UsesStandardEVs(pk)) ValidateEVs(pk, ReadEVs(pk), AdvancedEVs);
    }
    public void MarkExported() { if (!IsDraft || Save == null) Changed = false; }
    public void DiscardDraft()
    {
        if (!IsDraft || Save == null) throw new InvalidOperationException("No in-save draft.");
        Entity = null; Box = Slot = -1; IsPartySelection = IsDraft = false;
    }
    public void CopySelectionToDraft()
    {
        if (Save == null || IsDraft || !CanEdit) throw new InvalidOperationException("Select an editable Pokémon in a save first.");
        Entity = Entity!.Clone(); IsDraft = true; Box = Slot = -1; IsPartySelection = false;
    }
    public void InsertDraft(int box, int slot)
    {
        var sav = Save ?? throw new InvalidOperationException("Open a save first.");
        var pk = Entity ?? throw new InvalidOperationException("No draft selected.");
        if (!IsDraft || !CanEdit || pk.GetType() != sav.BlankPKM.GetType()) throw new InvalidOperationException("Draft format does not match the save.");
        if (box < 0 || box >= sav.BoxCount || slot < 0 || slot >= sav.BoxSlotCount) throw new ArgumentOutOfRangeException(nameof(slot));
        if (sav.GetBoxSlotAtIndex(box, slot).Species != 0) throw new InvalidOperationException("Select an empty box slot; existing Pokémon will not be overwritten.");
        ValidateEntityEVs(pk);
        var copy = pk.Clone(); copy.RefreshChecksum();
        sav.SetBoxSlotAtIndex(copy, box, slot, EntityImportSettings.None);
        Changed = HasAppliedChanges = true; IsDraft = false; Select(box, slot);
    }
    // Conventional contiguous parties only. Other games may use linked storage slots.
    public static bool SupportsPartyManagement(SaveFile sav) => sav.HasParty && (sav.BlankPKM is PK3 or PK8 or PK9);
    static void CheckParty(SaveFile sav)
    {
        if (!SupportsPartyManagement(sav)) throw new InvalidOperationException("Party management is not enabled for this save format yet.");
        if (sav.PartyCount is < 0 or > 6) throw new InvalidDataException("Invalid party count.");
        for (int i = 0; i < sav.PartyCount; i++)
            if (sav.GetPartySlotAtIndex(i).Species == 0) throw new InvalidDataException("Party contains a gap; repair it before editing.");
    }
    public static void WritePartyPokemon(SaveFile sav, PKM pk, int slot, bool replace = false)
    {
        CheckParty(sav);
        if (pk.GetType() != sav.BlankPKM.GetType() || pk.Species == 0 || !pk.Valid || pk.IsEgg)
            throw new InvalidDataException("Unsupported or mismatched party Pokémon.");
        if (slot < 0 || slot >= 6 || (replace ? slot >= sav.PartyCount : slot != sav.PartyCount))
            throw new InvalidOperationException("Choose the next empty party slot, or explicitly confirm replacement.");
        var copy = pk.Clone(); copy.ResetPartyStats(); copy.RefreshChecksum();
        sav.SetPartySlotAtIndex(copy, slot, EntityImportSettings.None);
    }
    public void InsertDraftParty(int slot, bool replace = false)
    {
        var sav = Save ?? throw new InvalidOperationException("Open a save first.");
        var pk = Entity ?? throw new InvalidOperationException("No draft selected.");
        if (!IsDraft || !CanEdit) throw new InvalidOperationException("Select an editable draft first.");
        ValidateEntityEVs(pk);
        WritePartyPokemon(sav, pk, slot, replace);
        Changed = HasAppliedChanges = true; IsDraft = false; SelectParty(slot);
    }
    public void MoveSelectionToParty()
    {
        var sav = Save ?? throw new InvalidOperationException("Open a save first.");
        CheckParty(sav);
        if (IsDraft || IsPartySelection || !CanEdit || Box < 0 || Slot < 0) throw new InvalidOperationException("Select an editable box Pokémon first.");
        var pk = sav.GetBoxSlotAtIndex(Box, Slot); ValidateEntityEVs(pk);
        int target = sav.PartyCount;
        if (target >= 6) throw new InvalidOperationException("Party is full.");
        WritePartyPokemon(sav, pk, target);
        sav.SetBoxSlotAtIndex(sav.BlankPKM, Box, Slot, EntityImportSettings.None);
        Changed = HasAppliedChanges = true; SelectParty(target);
    }
    void CheckPartyRemoval(SaveFile sav)
    {
        CheckParty(sav);
        if (IsDraft || !IsPartySelection || !CanEdit || Slot < 0 || Slot >= sav.PartyCount)
            throw new InvalidOperationException("Select an editable party Pokémon first.");
        if (!Enumerable.Range(0, sav.PartyCount).Any(i => i != Slot && sav.GetPartySlotAtIndex(i) is { Species: > 0, IsEgg: false })) throw new InvalidOperationException("Keep at least one non-egg Pokémon in your party.");
    }
    public void MoveSelectionToBox(int preferredBox)
    {
        var sav = Save ?? throw new InvalidOperationException("Open a save first.");
        CheckPartyRemoval(sav);
        if (sav.BoxCount == 0) throw new InvalidOperationException("This save has no PC storage.");
        preferredBox = Math.Clamp(preferredBox, 0, sav.BoxCount - 1);
        for (int i = 0; i < sav.BoxCount; i++)
        {
            int box = (preferredBox + i) % sav.BoxCount;
            for (int slot = 0; slot < sav.BoxSlotCount; slot++)
            {
                if (sav.GetBoxSlotAtIndex(box, slot).Species != 0) continue;
                var pk = sav.GetPartySlotAtIndex(Slot); ValidateEntityEVs(pk);
                sav.SetBoxSlotAtIndex(pk.Clone(), box, slot, EntityImportSettings.None);
                sav.DeletePartySlot(Slot);
                Changed = HasAppliedChanges = true; Select(box, slot); return;
            }
        }
        throw new InvalidOperationException("No empty PC slots available.");
    }
    public void SwapPartySelection(int delta)
    {
        var sav = Save ?? throw new InvalidOperationException("Open a save first.");
        CheckParty(sav);
        if (IsDraft || !IsPartySelection || !CanEdit || Slot < 0 || Slot >= sav.PartyCount) throw new InvalidOperationException("Select a party Pokémon first.");
        int target = Slot + delta;
        if (Math.Abs(delta) != 1 || target < 0 || target >= sav.PartyCount) throw new InvalidOperationException("No adjacent party Pokémon in that direction.");
        var a = sav.GetPartySlotAtIndex(Slot); var b = sav.GetPartySlotAtIndex(target);
        sav.SetPartySlotAtIndex(b, Slot, EntityImportSettings.None);
        sav.SetPartySlotAtIndex(a, target, EntityImportSettings.None);
        Changed = HasAppliedChanges = true; SelectParty(target);
    }
    public void DeleteSelection()
    {
        var sav = Save ?? throw new InvalidOperationException("Open a save first.");
        if (IsDraft || !CanEdit) throw new InvalidOperationException("Select an editable Pokémon first.");
        if (IsPartySelection) { CheckPartyRemoval(sav); sav.DeletePartySlot(Slot); }
        else { if (Box < 0 || Slot < 0) throw new InvalidOperationException("No box selected."); sav.SetBoxSlotAtIndex(sav.BlankPKM, Box, Slot, EntityImportSettings.None); }
        Changed = HasAppliedChanges = true; Entity = null; Box = Slot = -1; IsPartySelection = false;
    }

    public bool CanEdit => Entity is { Valid: true, IsEgg: false } pk && (pk.Format >= 6 || pk is PK3);
    private byte[] original = [];
    public static readonly string BackupDirectory = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "backups");

    public void Open(byte[] data, string name)
    {
        var ext = Path.GetExtension(name).ToLowerInvariant();
        bool entityExtension = ext.StartsWith(".pk") || ext is ".pb7" or ".pb8" or ".pa8" or ".pa9" or ".ek8" or ".ek9";
        var copy = data.ToArray();
        SaveFile? save = entityExtension ? null : SaveUtil.GetSaveFile(copy, name);
        PKM? entity = null;
        if (save is null && entityExtension)
        {
            var context = EntityFileExtension.GetContextFromExtension(ext);
            entity = EntityFormat.GetFromBytes(copy, context);
            if (entity is null || entity.Species == 0 || !entity.Valid)
                throw new InvalidDataException("Unrecognized or invalid Pokémon file.");
        }
        if (save is null && entity is null)
            throw new InvalidDataException("Unrecognized save. Select an exported game save or a supported Pokémon file.");
        Directory.CreateDirectory(BackupDirectory);
        File.WriteAllBytes(Path.Combine(BackupDirectory, $"{DateTime.UtcNow:yyyyMMdd-HHmmss}-{Guid.NewGuid():N}-{Path.GetFileName(name)}"), data);
        original = data.ToArray();
        FileName = Path.GetFileName(name);
        Save = save; Entity = entity; Box = Slot = -1; Changed = false; HasAppliedChanges = false; IsPartySelection = IsDraft = false; AdvancedEVs = false;
    }

    public void Reset() { Save = null; Entity = null; FileName = ""; Box = Slot = -1; Changed = false; HasAppliedChanges = false; IsPartySelection = IsDraft = false; original = []; AdvancedEVs = false; }

    public void Select(int box, int slot)
    {
        if (IsDraft) throw new InvalidOperationException("Insert or discard the draft first.");
        var save = Save ?? throw new InvalidOperationException("Open a save first.");
        if (box < 0 || box >= save.BoxCount || slot < 0 || slot >= save.BoxSlotCount)
            throw new ArgumentOutOfRangeException(nameof(slot));
        var pk = save.GetBoxSlotAtIndex(box, slot);
        Entity = pk.Species == 0 ? null : pk.Clone(); Box = box; Slot = slot; IsPartySelection = false;
    }

    public void SelectParty(int slot)
    {
        if (IsDraft) throw new InvalidOperationException("Insert or discard the draft first.");
        var save = Save ?? throw new InvalidOperationException("Open a save first.");
        if (!save.HasParty || slot < 0 || slot >= Math.Min(6, save.PartyCount)) throw new ArgumentOutOfRangeException(nameof(slot));
        var pk = save.GetPartySlotAtIndex(slot);
        Entity = pk.Species == 0 ? null : pk.Clone(); Box = -1; Slot = slot; IsPartySelection = true;
    }

    public void CreateDraft(int format, ushort species)
    {
        PKM pk = format switch { 3 => new PK3(), 8 => new PK8(), 9 => new PK9(), _ => throw new ArgumentOutOfRangeException(nameof(format)) };
        if (species == 0 || species > pk.MaxSpeciesID) throw new ArgumentOutOfRangeException(nameof(species));
        pk.Species = species;
        pk.Language = (int)LanguageID.English;
        pk.Version = format switch { 3 => GameVersion.E, 8 => GameVersion.SW, _ => GameVersion.SL };
        pk.Nickname = format == 3 ? SpeciesName(pk).ToUpperInvariant() : SpeciesName(pk);
        pk.OriginalTrainerName = "Trainer";
        pk.CurrentLevel = 1;
        pk.MetLevel = 1;
        pk.Ball = 4;
        pk.RefreshChecksum();
        if (Save is { } sav)
        {
            if (IsDraft) throw new InvalidOperationException("Insert or discard the existing draft first.");
            if (pk.GetType() != sav.BlankPKM.GetType()) throw new InvalidOperationException("Draft format does not match the open save.");
            pk.Version = sav.Version;
            pk.OriginalTrainerName = sav.OT;
            pk.TID16 = sav.TID16; pk.SID16 = sav.SID16;
            pk.RefreshChecksum();
            Entity = pk; IsDraft = true; Box = Slot = -1; IsPartySelection = false;
        }
        else { Reset(); Entity = pk; IsDraft = true; Changed = HasAppliedChanges = true; FileName = $"draft.{pk.Extension}"; }
    }

    // Database generation is staged in a draft; no box is written until InsertDraft.
    public void AdoptDatabaseDraft(PKM pk)
    {
        if (IsDraft && Save != null || Save == null && Changed)
            throw new InvalidOperationException("Finish the existing draft or export standalone changes first.");
        var copy = pk.Clone();
        copy.RefreshChecksum();
        if (!copy.Valid || copy.Species == 0 || copy.IsEgg || !(copy.Format >= 6 || copy is PK3))
            throw new InvalidDataException("This generated Pokémon is not editable in this preview.");
        if (Save is { } sav && copy.GetType() != sav.BlankPKM.GetType())
            throw new InvalidDataException("Generated Pokémon format does not match the open save.");
        ValidateEntityEVs(copy);
        if (Save == null)
        {
            Reset(); Changed = HasAppliedChanges = true; FileName = $"draft.{copy.Extension}";
        }
        Entity = copy; IsDraft = true; Box = Slot = -1; IsPartySelection = false;
    }

    public void ImportDraft(byte[] data, string name)
    {
        var sav = Save ?? throw new InvalidOperationException("Open a save first.");
        if (IsDraft) throw new InvalidOperationException("Insert or discard the existing draft first.");
        var ext = Path.GetExtension(name).ToLowerInvariant();
        if (!ext.StartsWith(".pk") && ext is not (".pb7" or ".pb8" or ".pa8" or ".pa9" or ".ek8" or ".ek9"))
            throw new InvalidDataException("Select an individual Pokémon file, not a save.");
        var pk = EntityFormat.GetFromBytes(data.ToArray(), EntityFileExtension.GetContextFromExtension(ext));
        if (pk is null || !pk.Valid || pk.Species == 0 || pk.IsEgg || pk.GetType() != sav.BlankPKM.GetType() || !(pk.Format >= 6 || pk is PK3))
            throw new InvalidDataException("Unsupported, invalid, or mismatched Pokémon file. Cross-generation conversion is not supported.");
        Entity = pk; IsDraft = true; Box = Slot = -1; IsPartySelection = false;
    }

    public void Apply(PKM edited)
    {
        var old = Entity ?? throw new InvalidOperationException("Select a Pokémon first.");
        if (!CanEdit) throw new InvalidOperationException("This format, egg, or invalid entity is read-only in this preview.");
        if (edited.GetType() != old.GetType() || edited.Species != old.Species)
            throw new InvalidOperationException("Changing species or file format is not supported in this preview.");
        if (old is PK3 && (old.PID != edited.PID || old.Gender != edited.Gender || old.Nature != edited.Nature || old.Ability != edited.Ability))
            throw new InvalidOperationException("Gen III PID-dependent fields are read-only in this preview.");
        ValidateEntityEVs(edited);
        edited.RefreshChecksum();
        if (Save is not null && !IsDraft)
        {
            if (Slot < 0) throw new InvalidOperationException("No slot selected.");
            if (IsPartySelection)
            {
                // Core recalculates stats; this also heals HP and clears status.
                edited.ResetPartyStats();
                Save.SetPartySlotAtIndex(edited.Clone(), Slot, EntityImportSettings.None);
            }
            else
            {
                if (Box < 0) throw new InvalidOperationException("No box selected.");
                Save.SetBoxSlotAtIndex(edited.Clone(), Box, Slot, EntityImportSettings.None);
            }
        }
        Entity = edited.Clone(); if (!IsDraft || Save == null) Changed = HasAppliedChanges = true;
    }

    public byte[] Export()
    {
        if (IsDraft && Save != null) throw new InvalidOperationException("Insert or discard the draft before exporting the save.");
        if (!HasAppliedChanges && !IsDraft) return original.ToArray();
        if (Save is { } sav)
        {
            var bytes = sav.Write().ToArray();
            var reloaded = SaveUtil.GetSaveFile(bytes.ToArray(), FileName);
            if (reloaded is null || reloaded.GetType() != sav.GetType() || !reloaded.ChecksumsValid)
                throw new InvalidDataException("Export failed the save reload/checksum check. Original remains untouched.");
            return bytes;
        }
        return ExportEntity();
    }

    public byte[] ExportEntity()
    {
        var pk = Entity?.Clone() ?? throw new InvalidOperationException("Select a Pokémon first.");
        var bytes = new byte[pk.SIZE_STORED];
        pk.WriteDecryptedDataStored(bytes);
        return bytes;
    }

    public static string SpeciesName(PKM pk) => NameAt(GameInfo.Strings.specieslist, pk.Species);
    public static string NameAt(IReadOnlyList<string> names, int id) => id >= 0 && id < names.Count ? names[id] : $"#{id}";
}
