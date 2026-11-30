using PKHeX.Core;
using PKHeX.Touch;

// Synthetic data, no copyrighted ROMs or personal save files.
var p = new PK8 { Species = 810, TID16 = 12345, SID16 = 43210, OriginalTrainerName = "Test", IV_HP = 12 };
p.RefreshChecksum();
var bytes = new byte[p.SIZE_STORED]; p.WriteDecryptedDataStored(bytes);
var session = new EditorSession(); session.Open(bytes, "test.pk8");
if (session.Entity?.Species != 810 || !session.Export().SequenceEqual(bytes)) throw new Exception("Input round trip failed");
var changed = session.Entity.Clone(); changed.IV_HP = 31; changed.HeldItem = 1;
session.Apply(changed);
var result = EntityFormat.GetFromBytes(session.Export(), EntityContext.Gen8);
if (result is null || result.IV_HP != 31 || result.HeldItem != 1 || !result.Valid) throw new Exception("Edited round trip failed");
if (bytes.SequenceEqual(session.Export())) throw new Exception("Expected edited bytes");
Console.WriteLine("Synthetic PK8 import/edit/export smoke test passed.");

// Draft creation and Gen III stored-data round trip; not a legality fixture.
foreach (var (format, species, context) in new (int, ushort, EntityContext)[] { (3, 252, EntityContext.Gen3), (8, 810, EntityContext.Gen8), (9, 906, EntityContext.Gen9) })
{
    var draft = new EditorSession(); draft.CreateDraft(format, species);
    if (!draft.IsDraft || !draft.CanEdit || draft.Entity?.Species != species) throw new Exception("Draft creation failed: " + format);
    var edited = draft.Entity.Clone(); edited.IV_HP = 31; edited.HeldItem = 1;
    draft.Apply(edited);
    var parsed = EntityFormat.GetFromBytes(draft.Export(), context);
    if (parsed is null || !parsed.Valid || parsed.Species != species || parsed.IV_HP != 31 || parsed.HeldItem != 1)
        throw new Exception("Draft round trip failed: " + format);
    var reopened = new EditorSession(); reopened.Open(draft.Export(), $"draft.pk{format}");
    if (reopened.Entity?.Species != species) throw new Exception("Reopen failed: " + format);
}
Console.WriteLine("Synthetic PK3, PK8 and PK9 draft round trips passed.");
