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
