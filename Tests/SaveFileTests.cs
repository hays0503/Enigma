// Regression tests for DecryptionRegistry save-file handling.
//
// Covers the behaviour added while hardening persistence:
//   * a corrupt save file must not crash and must not be overwritten by a read
//   * an empty (0 byte) save file behaves the same way
//   * a legacy file (no Version / no States) migrates instead of being rejected
//   * a saved state survives a reload
//   * Save() refuses to overwrite a non-empty file with an empty in-memory set
//   * a different campaign does not inherit the previous campaign's states
//
// Runs without Unity: DecryptionRegistry.cs is compiled against Tests/Stubs.cs.
// See Tests/run-tests.ps1.
using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using EnigmaMod;
using UBOAT.Game.Core.Time;
using UBOAT.Game.Sandbox;

internal static class SaveFileTests
{
    private static int passed;
    private static int failed;

    private static string tempDir;
    private static string savePath;
    private static PlayerCareer career;
    private static GameTime gameTime;

    private static void Check(string label, bool ok, string detail = "")
    {
        Console.WriteLine((ok ? "PASS " : "FAIL ") + label + (ok || detail.Length == 0 ? "" : "   (" + detail + ")"));
        if (ok) passed++;
        else failed++;
    }

    private static void Eq<T>(string label, T actual, T expected)
    {
        bool ok = EqualityComparer<T>.Default.Equals(actual, expected);
        Check(label, ok, ok ? "" : "expected '" + expected + "', got '" + actual + "'");
    }

    private static string ReadSave()
    {
        return File.Exists(savePath) ? File.ReadAllText(savePath) : "";
    }

    private static void WriteSave(string content)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(savePath));
        File.WriteAllText(savePath, content);
    }

    private static string CampaignId()
    {
        return career.StartScenarioId + "_" + career.StartDate.Ticks;
    }

    /// <summary>Resets the static state so each case starts from a clean registry.</summary>
    private static void ResetRegistry()
    {
        var t = typeof(DecryptionRegistry);
        const BindingFlags flags = BindingFlags.NonPublic | BindingFlags.Static;

        var states = (Dictionary<string, DecryptionState>)t.GetField("states", flags).GetValue(null);
        states.Clear();

        t.GetField("initialized", flags).SetValue(null, false);
        t.GetField("loadedCampaignId", flags).SetValue(null, null);
        t.GetField("savePath", flags).SetValue(null, null);
        t.GetField("gameTime", flags).SetValue(null, null);
    }

    private static void SetCampaign(string scenarioId, DateTime start)
    {
        career.StartScenarioId = scenarioId;
        career.StartDate = start;
        gameTime.CurrentDateTime = start.AddHours(1);
    }

    private static int Main()
    {
        tempDir = Path.Combine(Path.GetTempPath(), "enigma-savetest-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        UnityEngine.Application.persistentDataPath = tempDir;

        career = new PlayerCareer();
        gameTime = new GameTime();
        DWS.Common.InjectionFramework.InjectionFramework.Instance.Set(career);
        DWS.Common.InjectionFramework.InjectionFramework.Instance.Set(gameTime);

        savePath = Path.Combine(tempDir, "EnigmaMod", "decryption.json");

        try
        {
            CorruptFile();
            EmptyFile();
            LegacyFile();
            RoundTrip();
            RefusesToWipeNonEmptySave();
            DifferentCampaign();
            KeepsStateOnParseError();
        }
        catch (Exception e)
        {
            Check("unexpected exception", false, e.ToString());
        }
        finally
        {
            try { Directory.Delete(tempDir, true); } catch { }
        }

        Console.WriteLine();
        Console.WriteLine(failed == 0
            ? "ALL TESTS PASSED (" + passed + ")"
            : "TESTS FAILED: " + failed + " of " + (passed + failed));
        return failed == 0 ? 0 : 1;
    }

    // 1) Corrupt file: read must not throw, must not modify the file, and a later
    //    save must recreate a valid Version 2 file.
    private static void CorruptFile()
    {
        ResetRegistry();
        SetCampaign("U-48", new DateTime(1941, 11, 4, 11, 0, 0));

        const string garbage = "{ this is NOT json @@";
        WriteSave(garbage);

        var state = DecryptionRegistry.GetState("msg");
        Check("corrupt: GetState returns null", state == null);
        Eq("corrupt: file left untouched", ReadSave(), garbage);

        DecryptionRegistry.StartDecryption("msg", 4, "ABCD", "WORD");
        string txt = ReadSave();
        Check("corrupt: new save has Version 2", txt.Contains("\"Version\": 2"), txt);
        Check("corrupt: new save holds the state", txt.Contains("\"MessageId\": \"msg\""), txt);
        Check("corrupt: no temp file left", !File.Exists(savePath + ".tmp"));
    }

    // 2) Empty file (0 bytes): same expectations as corrupt.
    private static void EmptyFile()
    {
        ResetRegistry();
        SetCampaign("U-48", new DateTime(1941, 11, 4, 11, 0, 0));

        WriteSave("");

        var cipher = DecryptionRegistry.GetCiphertext("msg");
        Check("empty: GetCiphertext returns null", cipher == null);
        Eq("empty: file left at 0 bytes", new FileInfo(savePath).Length, 0L);

        DecryptionRegistry.StartDecryption("msg", 4, "EFGH", "TEXT");
        string txt = ReadSave();
        Check("empty: new save has Version 2", txt.Contains("\"Version\": 2"), txt);
        Check("empty: new save holds the state", txt.Contains("\"MessageId\": \"msg\""), txt);
    }

    // 3) Legacy file (CampaignId only, no Version / States) migrates instead of
    //    being rejected as corrupt.
    private static void LegacyFile()
    {
        ResetRegistry();
        SetCampaign("U-48", new DateTime(1941, 11, 4, 11, 0, 0));

        WriteSave("{ \"CampaignId\": \"" + CampaignId() + "\" }");

        var state = DecryptionRegistry.GetState("msg");
        Check("legacy: loads without error", state == null);

        DecryptionRegistry.StartDecryption("msg", 2, "AB", "HI");
        string txt = ReadSave();
        Check("legacy: rewritten as Version 2", txt.Contains("\"Version\": 2"), txt);
        Check("legacy: keeps the campaign", txt.Contains(CampaignId()), txt);
    }

    // 4) A saved state survives a registry reload.
    private static void RoundTrip()
    {
        ResetRegistry();
        SetCampaign("U-48", new DateTime(1941, 11, 4, 11, 0, 0));

        var state = DecryptionRegistry.GetState("msg");
        Check("round trip: state restored after reload", state != null);
        Eq("round trip: ciphertext restored", DecryptionRegistry.GetCiphertext("msg"), "AB");
        Eq("round trip: plaintext restored", DecryptionRegistry.GetPlaintext("msg"), "HI");
    }

    // 5) F1 guard: an empty in-memory set must not overwrite a file that already
    //    holds states for the same campaign.
    private static void RefusesToWipeNonEmptySave()
    {
        ResetRegistry();
        SetCampaign("U-48", new DateTime(1941, 11, 4, 11, 0, 0));

        // Load so loadedCampaignId is set, then empty the in-memory states.
        Check("guard: preload finds the state", DecryptionRegistry.GetState("msg") != null);

        const BindingFlags flags = BindingFlags.NonPublic | BindingFlags.Static;
        var t = typeof(DecryptionRegistry);
        ((Dictionary<string, DecryptionState>)t.GetField("states", flags).GetValue(null)).Clear();

        string before = ReadSave();
        t.GetMethod("Save", flags).Invoke(null, null);

        Eq("guard: file unchanged", ReadSave(), before);
        Check("guard: state still on disk", ReadSave().Contains("\"MessageId\": \"msg\""), ReadSave());
    }

    // 6) A different campaign must not inherit the previous campaign's states,
    //    and the new save must be keyed to the new campaign.
    private static void DifferentCampaign()
    {
        ResetRegistry();
        SetCampaign("U-99", new DateTime(1942, 1, 1, 8, 0, 0));

        var state = DecryptionRegistry.GetState("msg");
        Check("other campaign: no state leak", state == null);

        DecryptionRegistry.StartDecryption("msg2", 1, "Z", "Q");
        string txt = ReadSave();
        Check("other campaign: file keyed to new campaign", txt.Contains(CampaignId()), txt);
        Check("other campaign: new state written", txt.Contains("\"MessageId\": \"msg2\""), txt);
    }

    // 7) A parse failure while switching campaigns must not wipe the in-memory
    //    state (F2: keep current states when the read fails).
    private static void KeepsStateOnParseError()
    {
        ResetRegistry();
        SetCampaign("U-48", new DateTime(1941, 11, 4, 11, 0, 0));

        DecryptionRegistry.StartDecryption("keep", 3, "XYZ", "ABC");
        Check("keep: state created", DecryptionRegistry.GetState("keep") != null);

        // Corrupt the file, then switch campaign so EnsureLoadedForCampaign reloads.
        WriteSave("{ broken");
        SetCampaign("U-99", new DateTime(1942, 1, 1, 8, 0, 0));
        DecryptionRegistry.GetState("other");

        Check("keep: in-memory state survives a parse error", DecryptionRegistry.GetState("keep") != null);
    }
}
