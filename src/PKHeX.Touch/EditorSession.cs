using PKHeX.Core;

namespace PKHeX.Touch;

// Original bytes are never modified. Save exports are always explicit copies.
public sealed class EditorSession
{
    public SaveFile? Save { get; private set; }
    public PKM? Entity { get; private set; }
    public string FileName { get; private set; } = "";
    public int Box { get; private set; } = -1;
    public int Slot { get; private set; } = -1;
    public bool Changed { get; private set; }
    public bool IsPartySelection { get; private set; }
    public bool IsDraft { get; private set; }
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
        Save = save; Entity = entity; Box = Slot = -1; Changed = false; IsPartySelection = IsDraft = false;
    }

    public void Reset() { Save = null; Entity = null; FileName = ""; Box = Slot = -1; Changed = false; IsPartySelection = IsDraft = false; original = []; }

    public void Select(int box, int slot)
    {
        var save = Save ?? throw new InvalidOperationException("Open a save first.");
        if (box < 0 || box >= save.BoxCount || slot < 0 || slot >= save.BoxSlotCount)
            throw new ArgumentOutOfRangeException(nameof(slot));
        var pk = save.GetBoxSlotAtIndex(box, slot);
        Entity = pk.Species == 0 ? null : pk.Clone(); Box = box; Slot = slot; IsPartySelection = false;
    }

    public void SelectParty(int slot)
    {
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
        Reset(); Entity = pk; IsDraft = true; Changed = true; FileName = $"draft.{pk.Extension}";
    }

    public void Apply(PKM edited)
    {
        var old = Entity ?? throw new InvalidOperationException("Select a Pokémon first.");
        if (!CanEdit) throw new InvalidOperationException("This format, egg, or invalid entity is read-only in this preview.");
        if (edited.GetType() != old.GetType() || edited.Species != old.Species)
            throw new InvalidOperationException("Changing species or file format is not supported in this preview.");
        if (old is PK3 && (old.PID != edited.PID || old.Gender != edited.Gender || old.Nature != edited.Nature || old.Ability != edited.Ability))
            throw new InvalidOperationException("Gen III PID-dependent fields are read-only in this preview.");
        edited.RefreshChecksum();
        if (Save is not null)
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
        Entity = edited.Clone(); Changed = true;
    }

    public byte[] Export()
    {
        if (!Changed && !IsDraft) return original.ToArray();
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
