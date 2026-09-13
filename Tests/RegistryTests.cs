// Tests for DecryptionRegistry core logic: registering entries, duplicate
// protection, progress/completion, unknown lookups and speed handling.
using System;
using EnigmaMod;

internal static class RegistryTests
{
    private static readonly DateTime CampaignStart = new DateTime(1941, 11, 4, 11, 0, 0);

    public static void Run()
    {
        Registration();
        DuplicateProtection();
        ProgressAndCompletion();
        UnknownMessage();
        SpeedMultiplier();
        Estimate();
        DuplicateAfterReload();
    }

    // StartDecryption creates a state with the supplied fields and a start tick
    // taken from the current game time.
    private static void Registration()
    {
        TestHarness.FreshRegistry();
        TestHarness.SetCampaign("U-48", CampaignStart);
        EnigmaConfig.Current.DecryptSpeedMultiplier = 1f;

        long startTicks = TestHarness.GameTime.CurrentDateTime.Ticks;
        DecryptionRegistry.StartDecryption("m1", 10, "CIPHER", "PLAIN");

        var s = DecryptionRegistry.GetState("m1");
        TestHarness.Check("register: state created", s != null);
        if (s == null) return;

        TestHarness.Eq("register: messageId", s.MessageId, "m1");
        TestHarness.Eq("register: totalChars", s.TotalChars, 10);
        TestHarness.Eq("register: ciphertext", s.Ciphertext, "CIPHER");
        TestHarness.Eq("register: plaintext", s.Plaintext, "PLAIN");
        TestHarness.Eq("register: not decrypted", s.IsDecrypted, false);
        TestHarness.Eq("register: revealed 0", s.RevealedCount, 0);
        TestHarness.Eq("register: startTick", s.StartTick, startTicks);
        TestHarness.Eq("register: speed multiplier", s.SpeedMultiplier, 1f);
    }

    // Registering the same message twice must not reset the existing entry.
    private static void DuplicateProtection()
    {
        TestHarness.FreshRegistry();
        TestHarness.SetCampaign("U-48", CampaignStart);
        EnigmaConfig.Current.DecryptSpeedMultiplier = 1f;

        DecryptionRegistry.StartDecryption("m1", 10, "CIPHER", "PLAIN");
        long startTicks = DecryptionRegistry.GetState("m1").StartTick;

        TestHarness.GameTime.CurrentDateTime = TestHarness.GameTime.CurrentDateTime.AddSeconds(5);
        DecryptionRegistry.StartDecryption("m1", 99, "OTHER", "OTHER2");

        var s = DecryptionRegistry.GetState("m1");
        TestHarness.Eq("duplicate: totalChars kept", s.TotalChars, 10);
        TestHarness.Eq("duplicate: ciphertext kept", s.Ciphertext, "CIPHER");
        TestHarness.Eq("duplicate: plaintext kept", s.Plaintext, "PLAIN");
        TestHarness.Eq("duplicate: startTick kept", s.StartTick, startTicks);
        TestHarness.Eq("duplicate: still running", s.IsDecrypted, false);
    }

    // Progress grows with game time, is clamped to TotalChars and flips the
    // state to decrypted exactly once complete.
    private static void ProgressAndCompletion()
    {
        TestHarness.FreshRegistry();
        TestHarness.SetCampaign("U-48", CampaignStart);
        EnigmaConfig.Current.DecryptSpeedMultiplier = 1f; // 1 char per game second

        long startTicks = TestHarness.GameTime.CurrentDateTime.Ticks;
        DecryptionRegistry.StartDecryption("m1", 5, "ABCDE", "HELLO");

        TestHarness.Eq("progress: 0 at start", DecryptionRegistry.GetProgress("m1"), 0);
        TestHarness.Eq("progress: not decrypted at start", DecryptionRegistry.IsDecrypted("m1"), false);

        TestHarness.GameTime.CurrentDateTime = new DateTime(startTicks).AddSeconds(3);
        TestHarness.Eq("progress: 3 after 3s", DecryptionRegistry.GetProgress("m1"), 3);
        TestHarness.Eq("progress: still running at 3s", DecryptionRegistry.IsDecrypted("m1"), false);

        TestHarness.GameTime.CurrentDateTime = new DateTime(startTicks).AddSeconds(5);
        TestHarness.Eq("progress: complete at 5s", DecryptionRegistry.GetProgress("m1"), 5);
        TestHarness.Eq("progress: decrypted at 5s", DecryptionRegistry.IsDecrypted("m1"), true);
        TestHarness.Eq("progress: revealed clamped", DecryptionRegistry.GetState("m1").RevealedCount, 5);

        TestHarness.GameTime.CurrentDateTime = new DateTime(startTicks).AddSeconds(120);
        TestHarness.Eq("progress: stays complete", DecryptionRegistry.GetProgress("m1"), 5);
    }

    // Lookups for an unknown message id are safe and return the "nothing" value.
    private static void UnknownMessage()
    {
        TestHarness.FreshRegistry();
        TestHarness.SetCampaign("U-48", CampaignStart);

        TestHarness.Eq("unknown: GetProgress -1", DecryptionRegistry.GetProgress("nope"), -1);
        TestHarness.Eq("unknown: IsDecrypted false", DecryptionRegistry.IsDecrypted("nope"), false);
        TestHarness.Check("unknown: GetState null", DecryptionRegistry.GetState("nope") == null);
        TestHarness.Check("unknown: GetCiphertext null", DecryptionRegistry.GetCiphertext("nope") == null);
        TestHarness.Check("unknown: GetPlaintext null", DecryptionRegistry.GetPlaintext("nope") == null);
        TestHarness.Eq("unknown: estimate zero", DecryptionRegistry.GetEstimatedTimeRemaining("nope"), TimeSpan.Zero);
    }

    // The configured DecryptSpeedMultiplier sets how fast characters appear.
    private static void SpeedMultiplier()
    {
        TestHarness.FreshRegistry();
        TestHarness.SetCampaign("U-48", CampaignStart);
        EnigmaConfig.Current.DecryptSpeedMultiplier = 2f; // 2 chars per game second

        long startTicks = TestHarness.GameTime.CurrentDateTime.Ticks;
        DecryptionRegistry.StartDecryption("m1", 10, "C", "P");
        TestHarness.Eq("speed: stored multiplier", DecryptionRegistry.GetState("m1").SpeedMultiplier, 2f);

        TestHarness.GameTime.CurrentDateTime = new DateTime(startTicks).AddSeconds(1);
        TestHarness.Eq("speed: 2 chars after 1s", DecryptionRegistry.GetProgress("m1"), 2);
    }

    // Estimated time remaining: proportional to the outstanding characters, and
    // zero once there is nothing left to reveal.
    private static void Estimate()
    {
        TestHarness.FreshRegistry();
        TestHarness.SetCampaign("U-48", CampaignStart);
        EnigmaConfig.Current.DecryptSpeedMultiplier = 1f;

        DecryptionRegistry.StartDecryption("m1", 10, "C", "P");

        // FreshRegistry zeroes the speed cache, so the first estimate runs at 1x.
        TestHarness.Eq("estimate: 10 chars at 1x = 10s",
            DecryptionRegistry.GetEstimatedTimeRemaining("m1"), TimeSpan.FromSeconds(10));

        DecryptionRegistry.GetState("m1").IsDecrypted = true;
        TestHarness.Eq("estimate: zero when decrypted",
            DecryptionRegistry.GetEstimatedTimeRemaining("m1"), TimeSpan.Zero);
    }

    // A message loaded from disk must be treated as already registered, so a
    // re-run of the radio story cannot reset it.
    private static void DuplicateAfterReload()
    {
        TestHarness.FreshRegistry();
        TestHarness.SetCampaign("U-48", CampaignStart);
        EnigmaConfig.Current.DecryptSpeedMultiplier = 1f;

        long startTicks = TestHarness.GameTime.CurrentDateTime.Ticks;
        DecryptionRegistry.StartDecryption("m1", 4, "CIPH", "PLAI");

        TestHarness.GameTime.CurrentDateTime = new DateTime(startTicks).AddSeconds(2);
        TestHarness.Eq("reload: progress before restart", DecryptionRegistry.GetProgress("m1"), 2);

        // Simulate a game restart: fresh statics, same save file on disk.
        TestHarness.ResetRegistry();

        var loaded = DecryptionRegistry.GetState("m1");
        TestHarness.Check("reload: state loaded", loaded != null);
        if (loaded == null) return;

        TestHarness.Eq("reload: revealed persisted", loaded.RevealedCount, 2);
        TestHarness.Eq("reload: ciphertext persisted", loaded.Ciphertext, "CIPH");

        DecryptionRegistry.StartDecryption("m1", 4, "XXXX", "YYYY");

        var after = DecryptionRegistry.GetState("m1");
        TestHarness.Eq("reload: duplicate ignored (ciphertext)", after.Ciphertext, "CIPH");
        TestHarness.Eq("reload: duplicate ignored (plaintext)", after.Plaintext, "PLAI");
        TestHarness.Eq("reload: duplicate ignored (revealed)", after.RevealedCount, 2);
        TestHarness.Eq("reload: duplicate ignored (totalChars)", after.TotalChars, 4);
    }
}
