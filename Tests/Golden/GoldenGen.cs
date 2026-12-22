// Generator of the golden ciphertexts in Tests/CipherTests.cs (Golden array).
//
// Not part of the mod or of run-tests.ps1: make-golden.ps1 compiles it together
// with the cipher sources of an older commit (git show <commit>:Source/...) and
// prints one "new GoldenMessage(...)" line per message, made by that release's
// own code. Paste the lines into the Golden array.
//
// Texts must stay identical to CipherTests.GoldenTexts (same order). They are
// written with \u escapes so the result does not depend on the source encoding
// mcs assumes.
using System;
using EnigmaMod;

namespace UnityEngine
{
    public static class Debug
    {
        public static void Log(object message) { }
        public static void LogWarning(object message) { }
        public static void LogError(object message) { }
    }
}

namespace EnigmaMod
{
    // The fixtures are German messages: CH -> Q and German numerals.
    public static class Localization
    {
        public static string GetCurrentLanguage() { return "german"; }
    }
}

internal static class GoldenGen
{
    private static readonly string[] Texts =
    {
        "Feindlicher Geleitzug gesichtet, Kurs 270, Fahrt 9 Knoten. Übernehmen Sie Fühlung!",
        "An alle Boote: Wetterlage verschlechtert sich, Böen bis Stärke 8 aus Südwest.",
        "Größte Vorsicht, Zerstörer östlich Quadrat 4512. Tauchen und abwarten.",
        "Treffpunkt mit Versorger um 0400 Uhr, Rückmarsch über Lorient.",
    };

    // Covers M3 days, the Triton start and the Gamma/thin c period of 1942-43.
    private static readonly int[][] Dates =
    {
        new[] { 1940, 5, 10 }, new[] { 1941, 11, 4 }, new[] { 1942, 2, 3 }, new[] { 1942, 3, 15 }, new[] { 1942, 9, 1 },
        new[] { 1942, 12, 24 }, new[] { 1943, 2, 20 }, new[] { 1943, 6, 28 }, new[] { 1943, 8, 10 }, new[] { 1944, 4, 1 },
    };

    private static string Escape(string s)
    {
        var sb = new System.Text.StringBuilder();
        foreach (char c in s)
            sb.Append(c < 128 ? c.ToString() : "\\u" + ((int)c).ToString("X4"));
        return sb.ToString();
    }

    private static int Main(string[] args)
    {
        string release = args.Length > 0 ? args[0] : "unknown";
        for (int d = 0; d < Dates.Length; d++)
        {
            var day = DailyKey.ForDate(Dates[d][0], Dates[d][1], Dates[d][2]);
            var key = day.ToEnigmaKey();
            int t = d % Texts.Length;
            string id = "golden-" + d;
            string positions = DailyKey.PositionsForMessage(id, key.RotorCount);
            string cipher = EnigmaCipherEngine.Process(MessagePreprocessor.Preprocess(Texts[t]), EnigmaCipherEngine.CreateState(key, positions));
            string keyName = (key.ThinRotor ?? "-") + " " + (key.ThinReflector ?? key.Reflector) + " " + string.Join(" ", key.Rotors);
            Console.WriteLine("new GoldenMessage(\"" + release + "\", " + Dates[d][0] + ", " + Dates[d][1] + ", " + Dates[d][2]
                + ", \"" + id + "\", " + t + ", \"" + keyName + "\", \"" + positions + "\", \"" + Escape(cipher) + "\"),");
        }
        return 0;
    }
}
