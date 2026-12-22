using UnityEngine;

namespace EnigmaMod
{
    /// <summary>
    /// Gate for the mod's informational logs. Debug.Log captures a stack trace,
    /// and the decryption views refresh many times a second, so these lines are
    /// written only with "VerboseLog": true in config.json. Warnings and errors
    /// go to Debug.LogWarning / Debug.LogError directly and are never gated.
    /// </summary>
    internal static class EnigmaLog
    {
        internal static bool Enabled => EnigmaConfig.Current.VerboseLog;

        internal static void Info(string message)
        {
            if (Enabled)
                Debug.Log(message);
        }
    }
}
