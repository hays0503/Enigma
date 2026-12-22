// Minimal stand-ins for the Unity / game types that the tested sources touch.
// They let the save-file logic and the cipher core be compiled and exercised
// without the game.
using System;
using System.Collections.Generic;

namespace UnityEngine
{
    public static class Debug
    {
        public static void Log(object message) { }
        public static void LogWarning(object message) { }
        public static void LogError(object message) { }
    }

    public static class Application
    {
        public static string persistentDataPath = ".";
    }
}

namespace DWS.Common.InjectionFramework
{
    public class InjectionFramework
    {
        public static InjectionFramework Instance = new InjectionFramework();

        private readonly Dictionary<Type, object> instances = new Dictionary<Type, object>();

        public void Set<T>(T value) where T : class
        {
            instances[typeof(T)] = value;
        }

        public T GetInstance<T>() where T : class
        {
            object value;
            return instances.TryGetValue(typeof(T), out value) ? (T)value : null;
        }
    }
}

namespace UBOAT.Game.Core.Time
{
    public class GameTime
    {
        public DateTime CurrentDateTime { get; set; }
    }
}

namespace UBOAT.Game.Sandbox
{
    public class PlayerCareer
    {
        public string StartScenarioId { get; set; }
        public DateTime StartDate { get; set; }
    }
}

namespace EnigmaMod
{
    // Stub for the real Localization (which reads the game's Locale); tests set
    // the language that MessagePreprocessor should use.
    public static class Localization
    {
        public static string Language = "english";

        public static string Tr(string ru, string de, string en)
        {
            return Language == "russian" ? ru : Language == "german" ? de : en;
        }

        public static string GetCurrentLanguage()
        {
            return Language;
        }
    }

    // Stub for the real EnigmaConfig (which needs Unity JsonUtility and ModManager).
    public class EnigmaConfig
    {
        public float DecryptSpeedMultiplier = 1f;
        public bool VerboseLog = false;

        private static EnigmaConfig current;

        public static EnigmaConfig Current
        {
            get { return current ?? (current = new EnigmaConfig()); }
        }
    }
}
