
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

// Synthetic tracker serialization test only; this does not establish HOME authenticity.
var trackerSession = new EditorSession(); trackerSession.Open(bytes, "tracker-test.pk8");
var trackerEdit = trackerSession.Entity!.Clone();
HomeTracker.Set(trackerEdit, "0xFEDCBA9876543210");
trackerSession.Apply(trackerEdit);
var trackerParsed = EntityFormat.GetFromBytes(trackerSession.Export(), EntityContext.Gen8);
if (trackerParsed is not IHomeTrack tracked || tracked.Tracker != 0xFEDCBA9876543210UL) throw new Exception("Tracker round trip failed.");
var trackerUnrelated = trackerSession.Entity!.Clone(); trackerUnrelated.IV_HP = 30;
trackerSession.Apply(trackerUnrelated);
if (trackerSession.Entity is not IHomeTrack kept || kept.Tracker != tracked.Tracker) throw new Exception("Unrelated edit lost tracker.");
foreach (var malformed in new[] { "", "XYZ", "10000000000000000", "-1" })
{
    bool rejected = false;
    try { HomeTracker.Parse(malformed); } catch (InvalidDataException) { rejected = true; }
    if (!rejected) throw new Exception("Accepted malformed tracker.");
}
if (HomeTracker.Parse("0") != 0 || HomeTracker.Format(ulong.MaxValue) != "FFFFFFFFFFFFFFFF") throw new Exception("Tracker boundary failed.");
Console.WriteLine("Tracker parsing, serialization and preservation passed.");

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

// Save-search tests use real encoded/decoded Gen III name fields, not mocked strings.
var searchFixture = generated.Clone();
searchFixture.Nickname = "Sky"; searchFixture.IsNicknamed = true;
searchFixture.OriginalTrainerName = "Abc"; searchFixture.RefreshChecksum();
var searchBytes = new byte[searchFixture.SIZE_STORED]; searchFixture.WriteDecryptedDataStored(searchBytes);
var searchEntity = EntityFormat.GetFromBytes(searchBytes, EntityContext.Gen3) ?? throw new Exception("Search fixture failed to parse.");
if (!SaveSearch.Matches(searchEntity, " skY ", SaveSearchField.Nickname) || !SaveSearch.Matches(searchEntity, "ＳＫＹ", SaveSearchField.Nickname)
    || !SaveSearch.Matches(searchEntity, "BC", SaveSearchField.OriginalTrainer) || !SaveSearch.Matches(searchEntity, "abc", SaveSearchField.Any)
    || !SaveSearch.Matches(searchEntity, "rayquaza", SaveSearchField.Species) || !SaveSearch.Matches(searchEntity, "#384", SaveSearchField.Species)
    || SaveSearch.Matches(searchEntity, "Sky", SaveSearchField.OriginalTrainer) || SaveSearch.Matches(searchEntity, "Abc", SaveSearchField.Nickname)
    || SaveSearch.Matches(new PK3(), "", SaveSearchField.Any)) throw new Exception("Save name search regression.");
Console.WriteLine("Save search: encoded names, partial/case/width matching, exact field selection passed.");

// Use the official GameCube conversions to exercise the same strict helper used by event generation.
var gba = (PK3)generated;
foreach (var side in new PKM[] { gba.ConvertToCK3(), gba.ConvertToXK3() })
{
    var restored = DatabaseService.ConvertForSave(side, emerald);
    if (restored is not PK3 || !restored.Valid || restored.Species != gba.Species || restored.PID != gba.PID
        || restored.TID16 != gba.TID16 || restored.SID16 != gba.SID16)
        throw new Exception("GameCube to GBA conversion lost identity.");
}
RejectSlot(() => DatabaseService.ConvertForSave(new PK8 { Species = 25 }, emerald, true));
var swordContext = BlankSaveFile.Get(GameVersion.SW, "Test");
RejectSlot(() => DatabaseService.ConvertForSave(gba, swordContext));
var platinumContext = BlankSaveFile.Get(GameVersion.Pt, "Test");
var migrated = DatabaseService.ConvertForSave(gba, platinumContext, true);
if (migrated is not PK4 || migrated.Species != gba.Species || !migrated.Valid || migrated.PID != gba.PID)
    throw new Exception("Forward conversion failed.");
Console.WriteLine("Same-generation conversion and transfer policy passed.");

// Showdown preview is transactional; no user files or authentic HOME records are used.
var sdSession = new EditorSession(); sdSession.CreateDraft(8,810);
var sdSource = sdSession.Entity!;
var sdBefore = sdSession.ExportEntity();
var sd = ShowdownText.Import(sdSource,"Grookey @ Master Ball\nAbility: Grassy Surge\nLevel: 50\nAdamant Nature\nEVs: 252 Atk / 252 Spe / 4 HP\nIVs: 0 SpA\n- Scratch");
if (sd.HeldItem != 1 || sd.CurrentLevel != 50 || sd.IV_SPA != 0 || sd.IV_HP != 31 || sd.EV_ATK != 252 || sd.EV_SPE != 252 || sd.EV_HP != 4 || sd.Move1 != 10 || sd.Nature != Nature.Adamant) throw new Exception("Showdown fields failed.");
if (!sdBefore.SequenceEqual(sdSession.ExportEntity())) throw new Exception("Showdown preview changed source.");
Reject(()=>ShowdownText.Import(sdSource,"Grookey\nEVs: 252 Atk / 252 Def / 252 Spe"));
Reject(()=>ShowdownText.Import(sdSource,"Pikachu\nLevel: 50"));
Reject(()=>ShowdownText.Import(sdSource,"Grookey\nUnknown: 1"));
sdSession.Apply(sd);
var sdRound = ShowdownText.Import(sdSession.Entity!,ShowdownText.Export(sdSession.Entity!));
if (sdRound.Species != sd.Species || sdRound.EV_ATK != sd.EV_ATK || sdRound.Move1 != sd.Move1 || sdRound.HeldItem != sd.HeldItem) throw new Exception("Showdown text round trip failed.");
Console.WriteLine("Showdown preview, limits and supported text round trip passed.");

// Box move/swap on a synthetic save, with original preserved until commit.
// Initialize a serialized Emerald save with all 14 active sectors.
// BlankSaveFile.Get creates an in-memory fixture that cannot be cloned
// through the normal Gen III save serialization path.
var boxTestData = new byte[0x20000];

for (int sector = 0; sector < 14; sector++)
{
    int offset = sector * 0x1000;

    System.Buffers.Binary.BinaryPrimitives
        .WriteUInt16LittleEndian(
            boxTestData.AsSpan(offset + 0xFF4, 2),
            (ushort)sector);

    System.Buffers.Binary.BinaryPrimitives
        .WriteUInt32LittleEndian(
            boxTestData.AsSpan(offset + 0xFF8, 4),
            0x08012025u);

    System.Buffers.Binary.BinaryPrimitives
        .WriteUInt32LittleEndian(
            boxTestData.AsSpan(offset + 0xFFC, 4),
            1u);
}

// Mark the trainer name as international rather than Japanese.
boxTestData[6] = 0xFF;
boxTestData[7] = 0xFF;

var boxTest = new SAV3E(boxTestData)
{
    OT = "Test",
    Language = 2
};

var boxA = new PK3 { Species=252 }; boxA.RefreshChecksum();
var boxB = new PK3 { Species=255 }; boxB.RefreshChecksum();

boxTest.SetBoxSlotAtIndex(boxA,0,0,EntityImportSettings.None);
boxTest.SetBoxSlotAtIndex(boxB,0,1,EntityImportSettings.None);

var boxMoved = EditorSession.PrepareBoxMove(boxTest,0,0,0,2);
if (boxTest.GetBoxSlotAtIndex(0,0).Species != 252 || boxMoved.GetBoxSlotAtIndex(0,0).Species != 0 || boxMoved.GetBoxSlotAtIndex(0,2).Species != 252) throw new Exception("Box move failed or changed source.");

var boxSwapped = EditorSession.PrepareBoxMove(boxMoved,0,2,0,1);
if (boxSwapped.GetBoxSlotAtIndex(0,1).Species != 252 || boxSwapped.GetBoxSlotAtIndex(0,2).Species != 255 || boxMoved.GetBoxSlotAtIndex(0,1).Species != 255) throw new Exception("Box swap failed or changed source.");

Reject(()=>EditorSession.PrepareBoxMove(boxTest,0,0,0,0));
Reject(()=>EditorSession.PrepareBoxMove(boxTest,0,0,boxTest.BoxCount,0));

Console.WriteLine("Box move, swap, invalid destination and source preservation passed.");

// v0.3.5 drag engine regression: reuse serialized Emerald fixture above.
var dragTest = boxTest.Clone();
EditorSession.WritePartyPokemon(dragTest, boxA, 0);
EditorSession.WritePartyPokemon(dragTest, boxB, 1);

var dragOut = EditorSession.PrepareDrag(dragTest,-1,0,0,3);
if (dragTest.PartyCount != 2 || dragTest.GetBoxSlotAtIndex(0,3).Species != 0 || dragOut.PartyCount != 1 || dragOut.GetBoxSlotAtIndex(0,3).Species != boxA.Species) throw new Exception("Drag deposit mutated source or lost Pokémon.");

var dragBack = EditorSession.PrepareDrag(dragOut,0,3,-1,1);
if (dragBack.PartyCount != 2 || dragBack.GetPartySlotAtIndex(1).Species != boxA.Species || dragBack.GetBoxSlotAtIndex(0,3).Species != 0) throw new Exception("Drag withdrawal failed.");

var dragSwap = EditorSession.PrepareDrag(dragBack,-1,1,0,1);
if (dragSwap.GetPartySlotAtIndex(1).Species != boxB.Species || dragSwap.GetBoxSlotAtIndex(0,1).Species != boxA.Species || dragBack.GetPartySlotAtIndex(1).Species != boxA.Species) throw new Exception("Drag party/PC swap failed.");

Reject(()=>EditorSession.PrepareDrag(dragOut,-1,0,0,4));
Reject(()=>EditorSession.PrepareDrag(dragTest,0,0,-1,4));

Console.WriteLine("Drag PC/party transactional moves, swaps and safety checks passed.");

// Generator must reject malformed sets before searching; do not treat a failed search as a legal result.
Reject(()=>ShowdownGenerator.Generate(swordContext,"Grookey\nEVs: 252 Atk / 252 Def / 252 Spe"));
Reject(()=>ShowdownGenerator.Generate(swordContext,"Not a Pokemon\nLevel: 1"));

Console.WriteLine("Showdown generator invalid input checks passed. Test exact legal encounter generation on device.");

// v0.3.6: exercise the destination coordinates used by hold-to-drag.
var holdAcross = EditorSession.PrepareDrag(dragTest,0,0,1,5);
if (holdAcross.GetBoxSlotAtIndex(0,0).Species != 0 || holdAcross.GetBoxSlotAtIndex(1,5).Species != boxA.Species || dragTest.GetBoxSlotAtIndex(0,0).Species != boxA.Species)
    throw new Exception("Cross-box drag lost data or changed source.");

var holdSwapBack = EditorSession.PrepareDrag(holdAcross,1,5,0,1);
if (holdSwapBack.GetBoxSlotAtIndex(0,1).Species != boxA.Species || holdSwapBack.GetBoxSlotAtIndex(1,5).Species != boxB.Species || holdAcross.GetBoxSlotAtIndex(0,1).Species != boxB.Species)
    throw new Exception("Cross-box swap failed.");

var holdPartySwap = EditorSession.PrepareDrag(dragTest,0,0,-1,1);
if (holdPartySwap.PartyCount != 2 || holdPartySwap.GetPartySlotAtIndex(1).Species != boxA.Species || holdPartySwap.GetBoxSlotAtIndex(0,0).Species != boxB.Species || dragTest.GetPartySlotAtIndex(1).Species != boxB.Species)
    throw new Exception("PC to occupied party swap failed.");

var holdPartyReturn = EditorSession.PrepareDrag(holdPartySwap,-1,1,0,0);
if (holdPartyReturn.PartyCount != 2 || holdPartyReturn.GetPartySlotAtIndex(1).Species != boxB.Species || holdPartyReturn.GetBoxSlotAtIndex(0,0).Species != boxA.Species)
    throw new Exception("Party to occupied PC swap failed.");

Console.WriteLine("Hold-to-drag cross-box and bidirectional party/PC engine checks passed.");

// v0.3.9: native breeding previews, state and requested attributes.
var egg39Sav = BlankSaveFile.Get(GameVersion.SW, "Test");

var sobble39 = DatabaseService.FindEncounters(egg39Sav, GameVersion.SW, 816).FirstOrDefault(e => e is EncounterEgg8)
    ?? throw new Exception("Sobble breeding encounter missing.");

var hatch39 = DatabaseService.Generate(sobble39, egg39Sav, false, (int)Nature.Adamant);
if (hatch39.IsEgg || hatch39.Species != 816 || hatch39.Nature != Nature.Adamant || !new LegalityAnalysis(hatch39, egg39Sav.Personal).Valid)
    throw new Exception("Hatched Sobble preview failed.");

var egg39 = DatabaseEggs.Generate(sobble39, egg39Sav, false, (int)Nature.Adamant, true);
if (!egg39.IsEgg || egg39.Species != 816 || egg39.Nature != Nature.Adamant || !new LegalityAnalysis(egg39, egg39Sav.Personal).Valid)
    throw new Exception("Unhatched Sobble preview failed.");

var egg39Bytes = new byte[egg39.SIZE_STORED]; egg39.WriteDecryptedDataStored(egg39Bytes);
var egg39Parsed = EntityFormat.GetFromBytes(egg39Bytes, EntityContext.Gen8);

if (egg39Parsed is not PK8 { IsEgg: true, Species: 816 } || !egg39Parsed.Valid || egg39Parsed.PID != egg39.PID)
    throw new Exception("Egg serialization failed.");

var torch39Sav = BlankSaveFile.Get(GameVersion.E, "Test");
var torch39 = ShowdownGenerator.Generate(torch39Sav, "Torchic (F)\nAbility: Blaze\nLevel: 5\nAdamant Nature\nShiny: Yes\nIVs: 31 HP / 31 Atk / 31 Def / 31 SpA / 31 SpD / 31 Spe\n- Scratch\n- Growl");

if (torch39 is not PK3 || !torch39.IsShiny || torch39.Gender != 1 || torch39.Nature != Nature.Adamant || torch39.CurrentLevel != 5 || torch39.IV_HP != 31 || torch39.IV_ATK != 31 || torch39.IV_DEF != 31 || torch39.IV_SPA != 31 || torch39.IV_SPD != 31 || torch39.IV_SPE != 31 || !new LegalityAnalysis(torch39, torch39Sav.Personal).Valid)
    throw new Exception("Shiny Gen III request was not preserved or failed legality.");

Console.WriteLine("Native egg previews, egg serialization and exact shiny Torchic attributes passed.");

// v0.4.0: moving eggs is distinct from editing them.
// Reuse the native Sword fixtures above.
static byte[] EggBytes40(PKM pk)
{
    var data = new byte[pk.SIZE_STORED];
    pk.Clone().WriteDecryptedDataStored(data);
    return data;
}

// FIX: Initialize the synthetic Sword save's storage metadata.
// Blank saves do not initialize the unlocked-box block's type.
var move40 = (SAV8SWSH)egg39Sav.Clone();

var unlocked40 = move40.Blocks.GetBlock(
    SaveBlockAccessor8SWSH.KBoxesUnlocked);

unlocked40.ChangeStoredType(SCTypeCode.Byte);
move40.BoxesUnlocked = move40.BoxCount;

// Clear and persist empty battle-team references so that
// synthetic storage slots are not mistakenly marked as reserved.
move40.TeamIndexes.ClearBattleTeams();
move40.TeamIndexes.SaveBattleTeams();

if (move40.BoxesUnlocked != move40.BoxCount)
    throw new Exception("Sword test fixture box initialization failed.");

move40.SetBoxSlotAtIndex(egg39.Clone(),0,0,EntityImportSettings.None);
move40.SetBoxSlotAtIndex(hatch39.Clone(),0,1,EntityImportSettings.None);
EditorSession.WritePartyPokemon(move40,hatch39,0);

var bytes40 = EggBytes40(move40.GetBoxSlotAtIndex(0,0));

// Egg and regular Pokémon swap.
var swapped40 = EditorSession.PrepareDrag(move40,0,0,0,1);

if (!EggBytes40(swapped40.GetBoxSlotAtIndex(0,1)).SequenceEqual(bytes40) || swapped40.GetBoxSlotAtIndex(0,0).IsEgg || !move40.GetBoxSlotAtIndex(0,0).IsEgg)
    throw new Exception("Egg/PC swap failed or mutated original.");

// Egg withdrawal from PC to party.
// Calculate the expected party initialization independently.
var expectedPartyEgg40 = swapped40.GetBoxSlotAtIndex(0,1).Clone();

if (!expectedPartyEgg40.PartyStatsPresent)
    expectedPartyEgg40.ResetPartyStats();

expectedPartyEgg40.RefreshChecksum();
var expectedPartyBytes40 = EggBytes40(expectedPartyEgg40);

var party40 = EditorSession.PrepareDrag(swapped40,0,1,-1,1);

if (party40.PartyCount != 2 ||
    !EggBytes40(party40.GetPartySlotAtIndex(1)).SequenceEqual(expectedPartyBytes40) ||
    !party40.GetPartySlotAtIndex(1).PartyStatsPresent ||
    party40.GetBoxSlotAtIndex(0,1).Species != 0 ||
    !EggBytes40(swapped40.GetBoxSlotAtIndex(0,1)).SequenceEqual(bytes40))
{
    throw new Exception("Egg PC-to-party failed.");
}

// Subsequent moves must preserve the initialized egg data.
bytes40 = expectedPartyBytes40;

// Reorder egg and regular Pokémon in the party.
var reorder40 = EditorSession.PrepareDrag(party40,-1,1,-1,0);

if (!EggBytes40(reorder40.GetPartySlotAtIndex(0)).SequenceEqual(bytes40) || reorder40.GetPartySlotAtIndex(1).IsEgg)
    throw new Exception("Egg party swap failed.");

// Deposit the egg back into the PC.
var deposit40 = EditorSession.PrepareDrag(reorder40,-1,0,0,2);

if (deposit40.PartyCount != 1 || !EggBytes40(deposit40.GetBoxSlotAtIndex(0,2)).SequenceEqual(bytes40) || deposit40.GetPartySlotAtIndex(0).IsEgg)
    throw new Exception("Egg party-to-PC failed.");

// Protect the final non-egg party member.
Reject(()=>EditorSession.PrepareDrag(deposit40,0,2,-1,0));
Reject(()=>EditorSession.PrepareDrag(deposit40,-1,0,0,2));

if (!EggBytes40(deposit40.GetBoxSlotAtIndex(0,2)).SequenceEqual(bytes40) || deposit40.GetPartySlotAtIndex(0).IsEgg)
    throw new Exception("Rejected last-member swap mutated save.");

// Move an egg between different PC boxes.
var nextBox40 = EditorSession.PrepareDrag(deposit40,0,2,1,0);

if (!EggBytes40(nextBox40.GetBoxSlotAtIndex(1,0)).SequenceEqual(bytes40) || nextBox40.GetBoxSlotAtIndex(0,2).Species != 0)
    throw new Exception("Egg cross-box move failed.");

Console.WriteLine("Egg PC swaps, cross-box moves, party transfers, stored bytes and last-member guard passed.");
