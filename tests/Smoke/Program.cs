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


// EV regression: reject before modifying the session, including the user's 1009-EV case.
static void Reject(Action action)
{
    try { action(); }
    catch (InvalidDataException) { return; }
    throw new Exception("Expected EV validation failure.");
}
foreach (var (format, species) in new (int, ushort)[] { (3, 255), (8, 810), (9, 906) })
{
    var evSession = new EditorSession(); evSession.CreateDraft(format, species);
    var before = evSession.ExportEntity();
    var excessive = evSession.Entity!.Clone();
    excessive.EV_ATK = 252; excessive.EV_DEF = 252; excessive.EV_SPA = 252; excessive.EV_SPE = 253;
    Reject(() => evSession.Apply(excessive));
    if (!before.SequenceEqual(evSession.ExportEntity())) throw new Exception("Rejected apply mutated the session.");
    var limit = evSession.Entity.Clone(); limit.EV_ATK = 252; limit.EV_SPE = 252; limit.EV_HP = 6;
    evSession.Apply(limit);
    if (EditorSession.ReadEVs(evSession.Entity!).Sum() != 510) throw new Exception("510 EV boundary failed.");
    var above = limit.Clone(); above.EV_HP = 7;
    Reject(() => evSession.Apply(above));
    Reject(() => EditorSession.ValidateEVs(limit, [256,0,0,0,0,0]));
    if (format == 3) EditorSession.ValidateEVs(limit, [255,255,0,0,0,0]);
    else Reject(() => EditorSession.ValidateEVs(limit, [253,0,0,0,0,0]));
    evSession.AdvancedEVs = true; evSession.Apply(excessive);
    if (EditorSession.ReadEVs(evSession.Entity!).Sum() != 1009) throw new Exception("Advanced EV round trip failed.");
    evSession.AdvancedEVs = false; Reject(() => evSession.Apply(excessive.Clone()));
    evSession.Apply(limit);
    var exported = evSession.Export(); evSession.MarkExported();
    if (evSession.Changed || !exported.SequenceEqual(evSession.Export())) throw new Exception("Repeated export lost edits.");
}
Console.WriteLine("EV limits, explicit override, rejected-apply integrity and repeat export passed.");

// Database integration regression against the same pinned Core used on Android.
var emerald = BlankSaveFile.Get(GameVersion.E, "Test");
var rayquaza = DatabaseService.FindEncounters(emerald, GameVersion.E, 384);
var skyPillar = rayquaza.FirstOrDefault(e => !e.IsEgg && e.LevelMin == 70 && e.LevelMax == 70);
if (skyPillar == null) throw new Exception("Emerald Rayquaza encounter missing.");
var generated = DatabaseService.Generate(skyPillar, emerald, false, -1);
if (generated is not PK3 || generated.Species != 384 || !generated.Valid)
    throw new Exception("Database encounter generation failed.");
var report = DatabaseService.Report(generated, emerald);
if (string.IsNullOrWhiteSpace(report)) throw new Exception("Missing legality report.");
var databaseDraft = new EditorSession(); databaseDraft.AdoptDatabaseDraft(generated);
var databaseRoundTrip = EntityFormat.GetFromBytes(databaseDraft.ExportEntity(), EntityContext.Gen3);
if (databaseRoundTrip is not PK3 || databaseRoundTrip.Species != 384 || !databaseRoundTrip.Valid)
    throw new Exception("Database draft round trip failed.");
var gifts = DatabaseService.FindGifts(25);
if (gifts.Length == 0 || gifts.Any(g => g.Species != 25 || !g.IsEntity || g.IsItem))
    throw new Exception("Pikachu gift search failed.");
Console.WriteLine("Database encounter, gift search, legality report and draft round trip passed.");

// Party API tests with synthetic data. Verify the same writes used by the editor.
var partySave = BlankSaveFile.Get(GameVersion.E, "Test");
var member = generated.Clone();
var initialCount = partySave.PartyCount;
if (initialCount != 0) throw new Exception("Expected a blank party fixture.");
static void RejectSlot(Action action)
{
    try { action(); } catch (InvalidOperationException) { return; }
    throw new Exception("Expected party slot rejection.");
}
RejectSlot(() => EditorSession.WritePartyPokemon(partySave, member, 1));
if (partySave.PartyCount != 0) throw new Exception("Rejected gap changed party count.");
EditorSession.WritePartyPokemon(partySave, member, 0);
if (partySave.PartyCount != 1 || partySave.GetPartySlotAtIndex(0).Species != member.Species || !partySave.GetPartySlotAtIndex(0).Valid) throw new Exception("Party append failed.");
RejectSlot(() => EditorSession.WritePartyPokemon(partySave, member, 0));
for (int i = 1; i < 6; i++) EditorSession.WritePartyPokemon(partySave, member, i);
RejectSlot(() => EditorSession.WritePartyPokemon(partySave, member, 6));
if (partySave.PartyCount != 6) throw new Exception("Party capacity failed.");
EditorSession.WritePartyPokemon(partySave, member, 2, true);
if (partySave.PartyCount != 6) throw new Exception("Replacement changed party count.");
partySave.DeletePartySlot(2);
if (partySave.PartyCount != 5 || partySave.GetPartySlotAtIndex(5).Species != 0) throw new Exception("Party compact failed.");
var earlyGifts = DatabaseService.FindGiftEncounters(25, 3);
if (earlyGifts.Length == 0 || earlyGifts.Any(e => e.Species != 25)) throw new Exception("Gen III Pikachu gift search failed.");
Console.WriteLine("Party append, gap/capacity protection, replacement, compaction and Gen III gift search passed.");
