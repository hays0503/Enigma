using System.Reflection;
using System.Linq;
using DWS.Common.InjectionFramework;
using UBOAT.Game.Core.Data;
using UnityEngine;

namespace EnigmaMod
{
    public static class Localization
    {
        private static bool loggedLanguage;

        public static string GetCurrentLanguage()
        {
            if (!string.IsNullOrEmpty(EnigmaConfig.Current.LanguageOverride))
                return EnigmaConfig.Current.LanguageOverride;

            var locale = ScriptableObjectSingleton.LoadSingleton<Locale>();
            string lang = "english";
            if (locale is ILocale ilocale)
            {
                lang = ilocale.Language?.ToLower() ?? "english";
            }
            else
            {
                var langField = locale?.GetType().GetProperty("Language") ?? locale?.GetType().GetField("Language") as MemberInfo;
                if (langField != null)
                {
                    var val = langField is PropertyInfo pi ? pi.GetValue(locale) : (langField as FieldInfo)?.GetValue(locale);
                    lang = val?.ToString()?.ToLower() ?? "english";
                }
            }
            if (!loggedLanguage)
            {
                Debug.Log($"[EnigmaMod] Localization.GetCurrentLanguage: detected '{lang}' (locale={locale?.GetType()?.Name ?? "null"})");
                loggedLanguage = true;
            }
            return lang;
        }

        public static string GetCiphertextLabel()
        {
            switch (GetCurrentLanguage())
            {
                case "german": return "CHIFFRAT";
                case "russian": return "ШИФРОГРАММА";
                default: return "CIPHERTEXT";
            }
        }

        public static string GetPressSpaceLabel()
        {
            switch (GetCurrentLanguage())
            {
                case "german": return "Drücken Sie LEERTASTE zum Entschlüsseln";
                case "russian": return "Нажмите ПРОБЕЛ для расшифровки";
                default: return "Press SPACE to decrypt";
            }
        }

        public static string GetDecryptingLabel()
        {
            switch (GetCurrentLanguage())
            {
                case "german": return "Entschlüssle";
                case "russian": return "Расшифровка";
                default: return "Decrypting";
            }
        }

        public static string GetDecryptedLabel()
        {
            switch (GetCurrentLanguage())
            {
                case "german": return "ENTSCHLÜSSELT";
                case "russian": return "РАСШИФРОВАНО";
                default: return "DECRYPTED";
            }
        }

        public static string GetUndecryptedLabel()
        {
            switch (GetCurrentLanguage())
            {
                case "german": return "Nicht entschlüsselt";
                case "russian": return "Не расшифровано";
                default: return "Not decrypted";
            }
        }

        public static string GetDecryptionCompleteMessage()
        {
            switch (GetCurrentLanguage())
            {
                case "german": return "Funknachricht entschlüsselt";
                case "russian": return "Радиограмма расшифрована";
                default: return "Radio message decoded";
            }
        }

        public static string GetPausedLabel()
        {
            switch (GetCurrentLanguage())
            {
                case "german": return "[PAUSE]";
                case "russian": return "[ПАУЗА]";
                default: return "[PAUSED]";
            }
        }

        public static string GetHoursLabel()
        {
            switch (GetCurrentLanguage())
            {
                case "german": return "Std";
                case "russian": return "ч";
                default: return "h";
            }
        }

        public static string GetMinutesLabel()
        {
            switch (GetCurrentLanguage())
            {
                case "german": return "Min";
                case "russian": return "м";
                default: return "m";
            }
        }

        public static string GetSecondsLabel()
        {
            switch (GetCurrentLanguage())
            {
                case "german": return "Sek";
                case "russian": return "с";
                default: return "s";
            }
        }

        public static string GetKeyHeaderLabel()
        {
            switch (GetCurrentLanguage())
            {
                case "german": return "SCHLÜSSEL";
                case "russian": return "КЛЮЧ";
                default: return "KEY";
            }
        }

        public static string GetRotorsLabel()
        {
            switch (GetCurrentLanguage())
            {
                case "german": return "Walzen";
                case "russian": return "Роторы";
                default: return "Rotors";
            }
        }

        public static string GetReflectorLabel()
        {
            switch (GetCurrentLanguage())
            {
                case "german": return "Reflektor";
                case "russian": return "Рефлектор";
                default: return "Reflector";
            }
        }

        public static string GetThinReflectorLabel()
        {
            switch (GetCurrentLanguage())
            {
                case "german": return "Dünnreflektor";
                case "russian": return "Тонкий";
                default: return "Thin";
            }
        }

        public static string GetRingLabel()
        {
            switch (GetCurrentLanguage())
            {
                case "german": return "Ringstellung";
                case "russian": return "Кольца";
                default: return "Rings";
            }
        }

        public static string GetPlugboardLabel()
        {
            switch (GetCurrentLanguage())
            {
                case "german": return "Steckerbrett";
                case "russian": return "Коммутатор";
                default: return "Plugboard";
            }
        }

        public static string GetPositionsLabel()
        {
            switch (GetCurrentLanguage())
            {
                case "german": return "Stellungen";
                case "russian": return "Позиции";
                default: return "Positions";
            }
        }

        /// <summary>Label of the "Энигма" entry in the radio-room station menu.</summary>
        public static string GetEnigmaStationLabel()
        {
            switch (GetCurrentLanguage())
            {
                case "german": return "Enigma";
                case "russian": return "Энигма";
                default: return "Enigma";
            }
        }
    }
}
