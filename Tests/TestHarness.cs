// Shared plumbing for the Enigma test suites.
//
// Compiles Source/DecryptionRegistry.cs and the cipher core against
// Tests/Stubs.cs so they can be exercised without Unity. See Tests/run-tests.ps1.
using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using EnigmaMod;
using UBOAT.Game.Core.Time;
using UBOAT.Game.Sandbox;

internal static class TestHarness
{
    public static int Passed;
    public static int Failed;

    public static string TempDir;
    /// <summary>The current career's decryption file (one file per career).</summary>
    public static string SavePath
    {
        get { return Path.Combine(TempDir, "EnigmaMod", DecryptionStore.FileNameFor(CampaignId())); }
    }

    public static string LegacySavePath
    {
        get { return Path.Combine(TempDir, "EnigmaMod", DecryptionStore.LegacyFileName); }
    }
    public static PlayerCareer Career;
    public static GameTime GameTime;

    public static void Check(string label, bool ok, string detail = "")
    {
        Console.WriteLine((ok ? "PASS " : "FAIL ") + label + (ok || detail.Length == 0 ? "" : "   (" + detail + ")"));
        if (ok) Passed++;
        else Failed++;
    }

    public static void Eq<T>(string label, T actual, T expected)
    {
        bool ok = EqualityComparer<T>.Default.Equals(actual, expected);
        Check(label, ok, ok ? "" : "expected '" + expected + "', got '" + actual + "'");
    }

    public static string ReadSave()
    {
        return File.Exists(SavePath) ? File.ReadAllText(SavePath) : "";
    }

    public static void WriteSave(string content)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(SavePath));
        File.WriteAllText(SavePath, content);
    }

    public static void DeleteSave()
    {
        if (File.Exists(SavePath)) File.Delete(SavePath);
        if (File.Exists(SavePath + ".tmp")) File.Delete(SavePath + ".tmp");
    }

    public static string CampaignId()
    {
        return Career.StartScenarioId + "_" + Career.StartDate.Ticks;
    }

    /// <summary>Resets the registry statics so each case starts from a clean slate.</summary>
    public static void ResetRegistry()
    {
        var t = typeof(DecryptionRegistry);
        const BindingFlags flags = BindingFlags.NonPublic | BindingFlags.Static;

        ((Dictionary<string, DecryptionState>)t.GetField("states", flags).GetValue(null)).Clear();

        t.GetField("initialized", flags).SetValue(null, false);
        t.GetField("loadedCampaignId", flags).SetValue(null, null);
        t.GetField("store", flags).SetValue(null, null);
        t.GetField("gameTime", flags).SetValue(null, null);

        // Deterministic speed: GetGameSpeed() falls back to cachedGameSpeed on its
        // first call after these are cleared, so estimates are reproducible.
        t.GetField("cachedGameSpeed", flags).SetValue(null, 1.0);
        t.GetField("lastSpeedRealTick", flags).SetValue(null, 0L);
        t.GetField("lastSpeedGameTick", flags).SetValue(null, 0L);
        t.GetField("lastSaveRealTick", flags).SetValue(null, 0L);
    }

    /// <summary>Clean registry with no save file on disk.</summary>
    public static void FreshRegistry()
    {
        ResetRegistry();
        DeleteSave();
    }

    public static void SetCampaign(string scenarioId, DateTime start)
    {
        Career.StartScenarioId = scenarioId;
        Career.StartDate = start;
        GameTime.CurrentDateTime = start.AddHours(1);
    }

    private static int Main()
    {
        TempDir = Path.Combine(Path.GetTempPath(), "enigma-savetest-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(TempDir);
        UnityEngine.Application.persistentDataPath = TempDir;

        Career = new PlayerCareer();
        GameTime = new GameTime();
        DWS.Common.InjectionFramework.InjectionFramework.Instance.Set(Career);
        DWS.Common.InjectionFramework.InjectionFramework.Instance.Set(GameTime);


        try
        {
            SaveFileTests.Run();
            RegistryTests.Run();
            CipherTests.Run();
            DeskWorkflowTests.Run();
            NavalScheduleTests.Run();
            DispatchTests.Run();
            KeyEnvelopeTests.Run();
            IndicatorNotesTests.Run();
        }
        catch (Exception e)
        {
            Check("unexpected exception", false, e.ToString());
        }
        finally
        {
            try { Directory.Delete(TempDir, true); } catch { }
        }

        Console.WriteLine();
        Console.WriteLine(Failed == 0
            ? "ALL TESTS PASSED (" + Passed + ")"
            : "TESTS FAILED: " + Failed + " of " + (Passed + Failed));
        return Failed == 0 ? 0 : 1;
    }
}
