using System;
using System.Reflection;
using DWS.Common.InjectionFramework;
using UBOAT.Game.Core.Data;
using UnityEngine;

namespace EnigmaMod
{
    public static class Localization
    {
        private static bool loggedLanguage;
        private static string cachedDetected;
        private static string lastOverride;
        private static string cachedResolved;

        public static string NormalizeLanguage(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return "english";
            string s = raw.Trim().ToLowerInvariant();
            if (s.StartsWith("ru", StringComparison.Ordinal)) return "russian";
            if (s.StartsWith("de", StringComparison.Ordinal) || s.StartsWith("ger", StringComparison.Ordinal)) return "german";
            return "english";
        }

        public static string GetCurrentLanguage()
        {
            string ov = EnigmaConfig.Current.LanguageOverride ?? "";
            if (!string.IsNullOrEmpty(ov))
            {
                if (!string.Equals(ov, lastOverride, StringComparison.Ordinal) || cachedResolved == null)
                {
                    lastOverride = ov;
                    cachedResolved = NormalizeLanguage(ov);
                }
                return cachedResolved;
            }
            lastOverride = "";

            if (cachedDetected != null)
                return cachedDetected;

            var locale = ScriptableObjectSingleton.LoadSingleton<Locale>();
            string lang = "english";
            if (locale is ILocale ilocale)
            {
                lang = NormalizeLanguage(ilocale.Language);
            }
            else if (locale != null)
            {
                var langField = locale.GetType().GetProperty("Language") ?? locale.GetType().GetField("Language") as MemberInfo;
                if (langField != null)
                {
                    var val = langField is PropertyInfo pi ? pi.GetValue(locale) : (langField as FieldInfo)?.GetValue(locale);
                    lang = NormalizeLanguage(val?.ToString());
                }
            }
            if (locale != null)
                cachedDetected = lang;
            if (!loggedLanguage)
            {
                Debug.Log($"[EnigmaMod] Localization.GetCurrentLanguage: detected '{lang}' (locale={locale?.GetType()?.Name ?? "null"})");
                loggedLanguage = true;
            }
            return lang;
        }

        public static bool IsRussian => GetCurrentLanguage() == "russian";
        public static bool IsGerman => GetCurrentLanguage() == "german";

        public static string Tr(string ru, string de, string en)
        {
            switch (GetCurrentLanguage())
            {
                case "russian": return ru;
                case "german": return de;
                default: return en;
            }
        }

        public static string GetDecryptingLabel() => Tr("Расшифровка", "Entschlüssle", "Decrypting");
        public static string GetDecryptedLabel() => Tr("РАСШИФРОВАНО", "ENTSCHLÜSSELT", "DECRYPTED");
        public static string GetUndecryptedLabel() => Tr("Не расшифровано", "Nicht entschlüsselt", "Not decrypted");
        public static string GetDecryptionCompleteMessage() => Tr("Радиограмма расшифрована", "Funkspruch entschlüsselt", "Radio message decoded");
        public static string GetPausedLabel() => Tr("[ПАУЗА]", "[PAUSE]", "[PAUSED]");
        public static string GetHoursLabel() => Tr("ч", "Std", "h");
        public static string GetMinutesLabel() => Tr("м", "Min", "m");
        public static string GetSecondsLabel() => Tr("с", "Sek", "s");
        public static string GetKeyHeaderLabel() => Tr("КЛЮЧ", "SCHLÜSSEL", "KEY");
        public static string GetRotorsLabel() => Tr("Роторы", "Walzen", "Rotors");
        public static string GetReflectorLabel() => Tr("Отражатель", "Reflektor", "Reflector");
        public static string GetThinReflectorLabel() => Tr("тонкий", "dünn", "thin");
        public static string GetRingLabel() => Tr("Кольца", "Ringstellung", "Rings");
        public static string GetPlugboardLabel() => Tr("Коммутатор", "Steckerbrett", "Plugboard");
        public static string GetPositionsLabel() => Tr("Окна", "Stellungen", "Positions");
        public static string GetRadioOperatorFallback() => Tr("Радист", "Funker", "Radio Operator");
    }
}
