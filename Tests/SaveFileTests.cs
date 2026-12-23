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
        RefusesToWipeUnreadableSave();
        CareersKeepTheirOwnFiles();
        MigratesLegacyFile();
        BackupCreatedOnSecondWrite();
        RecoversFromBackupWhenPrimaryCorrupt();
        FailsWhenPrimaryAndBackupCorrupt();
    }

    // 8) One file per career: playing another career must not touch this
    //    career's progress (the single decryption.json was rewritten with the
    //    current career's states, so switching careers lost the other one).
    private static void CareersKeepTheirOwnFiles()
    {
        TestHarness.ResetRegistry();
        TestHarness.SetCampaign("U-47", new DateTime(1939, 9, 1, 8, 0, 0));
        TestHarness.DeleteSave();
        DecryptionRegistry.StartDecryption("a-msg", 2, "AB", "HI");
        string first = TestHarness.SavePath;

        TestHarness.SetCampaign("U-552", new DateTime(1941, 3, 1, 8, 0, 0));
        TestHarness.DeleteSave();
        DecryptionRegistry.StartDecryption("b-msg", 2, "CD", "OK");
        TestHarness.Check("careers: the second career has its own file",
            TestHarness.SavePath != first && File.Exists(TestHarness.SavePath));
        string firstText = File.ReadAllText(first);
        TestHarness.Check("careers: the first career's file is untouched",
            firstText.Contains("a-msg") && !firstText.Contains("b-msg"), firstText);

        TestHarness.SetCampaign("U-47", new DateTime(1939, 9, 1, 8, 0, 0));
        TestHarness.Check("careers: back in the first career its message is there",
            DecryptionRegistry.GetState("a-msg") != null);
        TestHarness.Check("careers: and the other career's is not",
            DecryptionRegistry.GetState("b-msg") == null);
    }

    // 9) The pre-split decryption.json moves into its career's file once and is
    //    kept as decryption.json.migrated (never deleted).
    private static void MigratesLegacyFile()
    {
        TestHarness.ResetRegistry();
        TestHarness.SetCampaign("U-99", new DateTime(1940, 6, 1, 8, 0, 0));
        TestHarness.DeleteSave();
        DecryptionRegistry.StartDecryption("old-msg", 2, "XY", "NO");
        string legacyJson = TestHarness.ReadSave();
        File.Delete(TestHarness.SavePath);
        File.WriteAllText(TestHarness.LegacySavePath, legacyJson);

        TestHarness.ResetRegistry(); // next game start
        TestHarness.Check("migration: the old career's message is found",
            DecryptionRegistry.GetState("old-msg") != null);
        TestHarness.Check("migration: moved into the career's file", File.Exists(TestHarness.SavePath));
        TestHarness.Check("migration: old file renamed, not deleted",
            !File.Exists(TestHarness.LegacySavePath)
            && File.Exists(TestHarness.LegacySavePath + DecryptionStore.MigratedSuffix));
    }

    // 1) Corrupt file: read must not throw, must not modify the file, and a later
    //    save must recreate a valid Version 3 file.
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
        TestHarness.Check("corrupt: new save has Version 3", txt.Contains("\"Version\": 3"), txt);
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
        TestHarness.Check("empty: new save has Version 3", txt.Contains("\"Version\": 3"), txt);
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
        TestHarness.Check("legacy: rewritten as Version 3", txt.Contains("\"Version\": 3"), txt);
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

    // 5b) The guard must also hold when the file on disk cannot be read: an
    //     unreadable file may still hold decryptions, an empty set must not
    //     replace it (the guard used to read "unreadable" as "nothing to lose").
    private static void RefusesToWipeUnreadableSave()
    {
        TestHarness.ResetRegistry();
        TestHarness.SetCampaign("U-48", new DateTime(1941, 11, 4, 11, 0, 0));

        const string garbage = "{ \"CampaignId\": broken @@";
        TestHarness.WriteSave(garbage);
        DecryptionRegistry.GetState("msg"); // load attempt on the unreadable file

        const BindingFlags flags = BindingFlags.NonPublic | BindingFlags.Static;
        var t = typeof(DecryptionRegistry);
        ((Dictionary<string, DecryptionState>)t.GetField("states", flags).GetValue(null)).Clear();
        t.GetMethod("Save", flags).Invoke(null, null);

        TestHarness.Eq("guard: unreadable file not replaced by an empty set", TestHarness.ReadSave(), garbage);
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

        // Switch to a career whose own file is unreadable. With one file per
        // career the in-memory states belong to the previous career: they must
        // not be carried over (a save would put them into the wrong career's
        // file), and the unreadable file must stay as it is.
        TestHarness.SetCampaign("U-77", new DateTime(1942, 2, 1, 8, 0, 0));
        TestHarness.WriteSave("{ broken");
        DecryptionRegistry.GetState("other");
        TestHarness.Check("switch: another career's states are not carried over", DecryptionRegistry.GetState("keep") == null);
        DecryptionRegistry.StartDecryption("new", 1, "Q", "A");
        TestHarness.Check("switch: the unreadable file is not replaced by a wrong set",
            !TestHarness.ReadSave().Contains("\"keep\""), TestHarness.ReadSave());

        TestHarness.SetCampaign("U-48", new DateTime(1941, 11, 4, 11, 0, 0));
        TestHarness.Check("switch: the first career still has its message", DecryptionRegistry.GetState("keep") != null);
    }

    // 10) Overwriting a valid save stores the previous valid snapshot in .bak.
    private static void BackupCreatedOnSecondWrite()
    {
        TestHarness.ResetRegistry();
        TestHarness.SetCampaign("U-505", new DateTime(1942, 5, 1, 8, 0, 0));
        TestHarness.DeleteSave();
        string bakPath = TestHarness.SavePath + ".bak";
        if (File.Exists(bakPath)) File.Delete(bakPath);

        DecryptionRegistry.StartDecryption("first", 2, "AB", "HI");
        TestHarness.Check("backup: no .bak on very first write", !File.Exists(bakPath));

        DecryptionRegistry.StartDecryption("second", 2, "CD", "OK");
        TestHarness.Check("backup: .bak created on second write", File.Exists(bakPath));
        string bakText = File.ReadAllText(bakPath);
        TestHarness.Check("backup: contains previous state", bakText.Contains("\"MessageId\": \"first\""), bakText);
        TestHarness.Check("backup: excludes newer state", !bakText.Contains("\"MessageId\": \"second\""), bakText);
    }

    // 11) Corrupt primary JSON transparently recovers from a valid .bak without
    //     deleting or overwriting the broken primary file.
    private static void RecoversFromBackupWhenPrimaryCorrupt()
    {
        TestHarness.ResetRegistry();
        TestHarness.SetCampaign("U-505", new DateTime(1942, 5, 1, 8, 0, 0));
        const string broken = "{ primary corrupted !!!";
        TestHarness.WriteSave(broken);

        var recovered = DecryptionRegistry.GetState("first");
        TestHarness.Check("backup recovery: state loaded from .bak", recovered != null);
        TestHarness.Eq("backup recovery: primary left untouched", TestHarness.ReadSave(), broken);
        TestHarness.Eq("backup recovery: plaintext intact", DecryptionRegistry.GetPlaintext("first"), "HI");

        // Writing a new valid state must NOT clobber the good .bak with broken primary bytes.
        DecryptionRegistry.StartDecryption("third", 2, "EF", "GO");
        string bakAfter = File.ReadAllText(TestHarness.SavePath + ".bak");
        TestHarness.Check("backup recovery: corrupt primary did not overwrite good .bak",
            bakAfter.Contains("\"MessageId\": \"first\""), bakAfter);
    }

    // 12) If both primary and .bak are corrupt, load fails safely and Save() refuses to wipe.
    private static void FailsWhenPrimaryAndBackupCorrupt()
    {
        TestHarness.ResetRegistry();
        TestHarness.SetCampaign("U-505", new DateTime(1942, 5, 1, 8, 0, 0));
        const string brokenPrimary = "{ bad primary";
        const string brokenBak = "{ bad bak";
        TestHarness.WriteSave(brokenPrimary);
        File.WriteAllText(TestHarness.SavePath + ".bak", brokenBak);

        TestHarness.Check("both corrupt: GetState returns null", DecryptionRegistry.GetState("first") == null);
        const BindingFlags flags = BindingFlags.NonPublic | BindingFlags.Static;
        var t = typeof(DecryptionRegistry);
        ((Dictionary<string, DecryptionState>)t.GetField("states", flags).GetValue(null)).Clear();
        t.GetMethod("Save", flags).Invoke(null, null);
        TestHarness.Eq("both corrupt: primary not wiped", TestHarness.ReadSave(), brokenPrimary);
    }
}
