// Regression tests for DecryptionRegistry save-file handling.
//
// Covers the behaviour added while hardening persistence:
//   * a corrupt save file must not crash and must not be overwritten by a read
//   * an empty (0 byte) save file behaves the same way
//   * a legacy file (no Version / no States) migrates instead of being rejected
//   * a saved state survives a reload
//   * Save() refuses to overwrite a non-empty file with an empty in-memory set
//   * a different campaign does not inherit the previous campaign's states
//   * a parse failure while switching campaigns keeps the in-memory state
using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using EnigmaMod;

internal static class SaveFileTests
{
    public static void Run()
    {
        CorruptFile();
        EmptyFile();
        LegacyFile();
        RoundTrip();
        RefusesToWipeNonEmptySave();
        DifferentCampaign();
        KeepsStateOnParseError();
    }

    // 1) Corrupt file: read must not throw, must not modify the file, and a later
    //    save must recreate a valid Version 2 file.
    private static void CorruptFile()
    {
        TestHarness.ResetRegistry();
        TestHarness.SetCampaign("U-48", new DateTime(1941, 11, 4, 11, 0, 0));

        const string garbage = "{ this is NOT json @@";
        TestHarness.WriteSave(garbage);

        var state = DecryptionRegistry.GetState("msg");
        TestHarness.Check("corrupt: GetState returns null", state == null);
        TestHarness.Eq("corrupt: file left untouched", TestHarness.ReadSave(), garbage);

        DecryptionRegistry.StartDecryption("msg", 4, "ABCD", "WORD");
        string txt = TestHarness.ReadSave();
        TestHarness.Check("corrupt: new save has Version 2", txt.Contains("\"Version\": 2"), txt);
        TestHarness.Check("corrupt: new save holds the state", txt.Contains("\"MessageId\": \"msg\""), txt);
        TestHarness.Check("corrupt: no temp file left", !File.Exists(TestHarness.SavePath + ".tmp"));
    }

    // 2) Empty file (0 bytes): same expectations as corrupt.
    private static void EmptyFile()
    {
        TestHarness.ResetRegistry();
        TestHarness.SetCampaign("U-48", new DateTime(1941, 11, 4, 11, 0, 0));

        TestHarness.WriteSave("");

        var cipher = DecryptionRegistry.GetCiphertext("msg");
        TestHarness.Check("empty: GetCiphertext returns null", cipher == null);
        TestHarness.Eq("empty: file left at 0 bytes", new FileInfo(TestHarness.SavePath).Length, 0L);

        DecryptionRegistry.StartDecryption("msg", 4, "EFGH", "TEXT");
        string txt = TestHarness.ReadSave();
        TestHarness.Check("empty: new save has Version 2", txt.Contains("\"Version\": 2"), txt);
        TestHarness.Check("empty: new save holds the state", txt.Contains("\"MessageId\": \"msg\""), txt);
    }

    // 3) Legacy file (CampaignId only, no Version / States) migrates instead of
    //    being rejected as corrupt.
    private static void LegacyFile()
    {
        TestHarness.ResetRegistry();
        TestHarness.SetCampaign("U-48", new DateTime(1941, 11, 4, 11, 0, 0));

        TestHarness.WriteSave("{ \"CampaignId\": \"" + TestHarness.CampaignId() + "\" }");

        var state = DecryptionRegistry.GetState("msg");
        TestHarness.Check("legacy: loads without error", state == null);

        DecryptionRegistry.StartDecryption("msg", 2, "AB", "HI");
        string txt = TestHarness.ReadSave();
        TestHarness.Check("legacy: rewritten as Version 2", txt.Contains("\"Version\": 2"), txt);
        TestHarness.Check("legacy: keeps the campaign", txt.Contains(TestHarness.CampaignId()), txt);
    }

    // 4) A saved state survives a registry reload.
    private static void RoundTrip()
    {
        TestHarness.ResetRegistry();
        TestHarness.SetCampaign("U-48", new DateTime(1941, 11, 4, 11, 0, 0));

        var state = DecryptionRegistry.GetState("msg");
        TestHarness.Check("round trip: state restored after reload", state != null);
        TestHarness.Eq("round trip: ciphertext restored", DecryptionRegistry.GetCiphertext("msg"), "AB");
        TestHarness.Eq("round trip: plaintext restored", DecryptionRegistry.GetPlaintext("msg"), "HI");
    }

    // 5) F1 guard: an empty in-memory set must not overwrite a file that already
    //    holds states for the same campaign.
    private static void RefusesToWipeNonEmptySave()
    {
        TestHarness.ResetRegistry();
        TestHarness.SetCampaign("U-48", new DateTime(1941, 11, 4, 11, 0, 0));

        // Load so loadedCampaignId is set, then empty the in-memory states.
        TestHarness.Check("guard: preload finds the state", DecryptionRegistry.GetState("msg") != null);

        const BindingFlags flags = BindingFlags.NonPublic | BindingFlags.Static;
        var t = typeof(DecryptionRegistry);
        ((Dictionary<string, DecryptionState>)t.GetField("states", flags).GetValue(null)).Clear();

        string before = TestHarness.ReadSave();
        t.GetMethod("Save", flags).Invoke(null, null);

        TestHarness.Eq("guard: file unchanged", TestHarness.ReadSave(), before);
        TestHarness.Check("guard: state still on disk", TestHarness.ReadSave().Contains("\"MessageId\": \"msg\""), TestHarness.ReadSave());
    }

    // 6) A different campaign must not inherit the previous campaign's states,
    //    and the new save must be keyed to the new campaign.
    private static void DifferentCampaign()
    {
        TestHarness.ResetRegistry();
        TestHarness.SetCampaign("U-99", new DateTime(1942, 1, 1, 8, 0, 0));

        var state = DecryptionRegistry.GetState("msg");
        TestHarness.Check("other campaign: no state leak", state == null);

        DecryptionRegistry.StartDecryption("msg2", 1, "Z", "Q");
        string txt = TestHarness.ReadSave();
        TestHarness.Check("other campaign: file keyed to new campaign", txt.Contains(TestHarness.CampaignId()), txt);
        TestHarness.Check("other campaign: new state written", txt.Contains("\"MessageId\": \"msg2\""), txt);
    }

    // 7) A parse failure while switching campaigns must not wipe the in-memory
    //    state (F2: keep current states when the read fails).
    private static void KeepsStateOnParseError()
    {
        TestHarness.ResetRegistry();
        TestHarness.SetCampaign("U-48", new DateTime(1941, 11, 4, 11, 0, 0));

        DecryptionRegistry.StartDecryption("keep", 3, "XYZ", "ABC");
        TestHarness.Check("keep: state created", DecryptionRegistry.GetState("keep") != null);

        // Corrupt the file, then switch campaign so EnsureLoadedForCampaign reloads.
        TestHarness.WriteSave("{ broken");
        TestHarness.SetCampaign("U-99", new DateTime(1942, 1, 1, 8, 0, 0));
        DecryptionRegistry.GetState("other");

        TestHarness.Check("keep: in-memory state survives a parse error", DecryptionRegistry.GetState("keep") != null);
    }
}
