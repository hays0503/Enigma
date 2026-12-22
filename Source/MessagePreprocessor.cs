using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using UnityEngine;

namespace EnigmaMod
{
    public static class MessagePreprocessor
    {
        public static string Preprocess(string text)
        {
            return Preprocess(text, false, PreprocessRules.ForLanguage(Localization.GetCurrentLanguage()));
        }

        // The normal and legacy save readers can retain letters that have no
        // Morse key on this desk. Keep that behaviour out of new transmissions.
        internal static string PreprocessForWire(string text) => MachineLetters(Preprocess(text));

        // The abbreviations of the navy's list (Ziff. 8) that occur in the game's messages.
        private static readonly Regex GreatSquare = new Regex(@"\bGRO(SS|ß)QUADRAT\b", RegexOptions.IgnoreCase);
        private static readonly Regex Square = new Regex(@"\b(PLAN)?QUADRAT\b", RegexOptions.IgnoreCase);
        private static readonly Regex SeaMiles = new Regex(@"\bSEEMEILEN?\b", RegexOptions.IgnoreCase);

        // Ziff. 13: the letter that tells one name from another is written three times.
        private static readonly Regex BoatNumber = new Regex(@"\bU[ \-\u2011\u2013]?(?=[0-9]{1,4}\b)", RegexOptions.IgnoreCase);
        private static readonly Regex Command = new Regex(@"\b([BF])dU\b|\b([BF])\.\s?d\.\s?U\.", RegexOptions.IgnoreCase);
        private static readonly Regex Quotes = new Regex("[\"\u201C\u201D\u201E\u201F\u00AB\u00BB]");
        private static readonly Regex Tag = new Regex(@"</?[a-z]+(\s*=[^<>]*)?\s*/?>", RegexOptions.IgnoreCase);
        private static readonly Regex NumberGap = new Regex(@"(?<=[0-9])\s+(?=[0-9])");

        /// <summary>The letters of a new dispatch. Digits and signs are spelled in the words of the
        /// language; names between J and J (Ziff. 11), tripled letters and the sign that keeps two
        /// numbers apart (Ziff. 26) are the same in all of them.</summary>
        internal static string PreprocessNaval(string text)
        {
            if (string.IsNullOrEmpty(text)) return text;
            text = UnitName(SeaMiles.Replace(Square.Replace(GreatSquare.Replace(text, "GRQU"), "QU"), "SM"));
            // The quotation marks go last: a J against a word would hide where the word begins.
            text = Quotes.Replace(NumberGap.Replace(text, "-"), "J");
            return MachineLetters(Preprocess(text, false, PreprocessRules.ForNavy(Localization.GetCurrentLanguage())));
        }

        /// <summary>The game's dispatches carry italics and bold for the screen; nobody keys those.</summary>
        internal static string WithoutTags(string text) => text == null ? null : Tag.Replace(text, "");

        /// <summary>BdU as BDUUU, FdU as FDUUU and U 96 as UUU 96.</summary>
        internal static string UnitName(string text) =>
            BoatNumber.Replace(Command.Replace(text, "$1$2DUUU"), "UUU");

        /// <summary>Ziff. 22: the full stop that ends the text is not sent.</summary>
        internal static string WithoutFinalStop(string text) =>
            Localization.GetCurrentLanguage() == "german" ? text.TrimEnd('.', ' ', '\r', '\n', '\t') : text;

        private static string MachineLetters(string normalized)
        {
            if (string.IsNullOrEmpty(normalized)) return normalized;
            var wire = new StringBuilder(normalized.Length);
            foreach (char c in normalized)
            {
                if (c >= 'A' && c <= 'Z') wire.Append(c);
                else if (c == 'Ø' || c == 'Œ') wire.Append("OE");
                else if (c == 'Æ') wire.Append("AE");
                else if (c == 'Ł') wire.Append('L');
                else if (c == 'Đ') wire.Append('D');
                else if (char.IsLetter(c)) wire.Append('X');
            }
            return wire.ToString();
        }

        /// <summary>
        /// The rules of releases before umlauts were spelled out: only ß became SS
        /// (ahead of a pending digit run), Ä/Ö/Ü and accented letters were kept as
        /// is. Used only to recognise ciphertext kept by older saves.
        /// </summary>
        internal static string PreprocessLegacy(string text)
        {
            return Preprocess(text, true, PreprocessRules.ForLanguage(Localization.GetCurrentLanguage()));
        }

        private static string Preprocess(string text, bool legacy, LanguageRules rules)
        {
            if (string.IsNullOrEmpty(text))
            {
                EnigmaLog.Info("[EnigmaMod] Preprocess: input is null or empty");
                return text;
            }

            EnigmaLog.Info($"[EnigmaMod] Preprocess: inputLen={text.Length}, inputPreview='{Truncate(text, 60)}'");

            string processed = text.ToUpperInvariant();
            if (rules.ReplaceChWithQ)
            {
                processed = processed.Replace("CH", "Q");
                EnigmaLog.Info("[EnigmaMod] Preprocess: replaced CH→Q (German rule)");
            }

            StringBuilder sb = new StringBuilder(processed.Length);
            StringBuilder digitRun = new StringBuilder();

            foreach (char c in processed)
            {
                if (legacy && c == 'ß')
                {
                    sb.Append("SS");
                    continue;
                }

                if (c >= '0' && c <= '9')
                {
                    digitRun.Append(c);
                    continue;
                }

                if (digitRun.Length > 0)
                {
                    sb.Append(ProcessDigitRun(digitRun.ToString(), rules));
                    digitRun.Clear();
                }

                // The machine has no umlaut keys: operators spelled them out.
                string spelled = legacy ? null : SpellOutGermanLetter(c);
                if (spelled != null)
                {
                    sb.Append(spelled);
                    continue;
                }

                if (rules.Punct.TryGetValue(c, out string replacement))
                {
                    sb.Append(replacement);
                }
                else if (char.IsLetter(c))
                {
                    sb.Append(c);
                }
            }

            if (digitRun.Length > 0)
                sb.Append(ProcessDigitRun(digitRun.ToString(), rules));

            string result = sb.ToString();
            result = TransliterateCyrillic(result);
            if (!legacy)
                result = StripDiacritics(result);
            EnigmaLog.Info($"[EnigmaMod] Preprocess: outputLen={result.Length}, outputPreview='{Truncate(result, 60)}'");
            return result;
        }

        private static string ProcessDigitRun(string digits, LanguageRules rules)
        {
            StringBuilder sb = new StringBuilder();
            int i = 0;
            while (i < digits.Length)
            {
                if (digits[i] == '0')
                {
                    int start = i;
                    while (i < digits.Length && digits[i] == '0')
                        i++;
                    int zeroCount = i - start;

                    while (zeroCount >= 4) { sb.Append(rules.Zero4); zeroCount -= 4; }
                    while (zeroCount >= 3) { sb.Append(rules.Zero3); zeroCount -= 3; }
                    while (zeroCount >= 2) { sb.Append(rules.Zero2); zeroCount -= 2; }
                    while (zeroCount >= 1) { sb.Append(rules.Digits['0']); zeroCount--; }
                }
                else
                {
                    sb.Append(rules.Digits[digits[i]]);
                    i++;
                }
            }
            string result = sb.ToString();
            EnigmaLog.Info($"[EnigmaMod] Preprocess.ProcessDigitRun: digits='{digits}' → '{result}' (len={result.Length})");
            return result;
        }

        public static string FormatCiphertext(string text)
        {
            if (string.IsNullOrEmpty(text))
                return text;

            StringBuilder sb = new StringBuilder(text.Length + text.Length / 4);
            for (int i = 0; i < text.Length; i++)
            {
                if (i > 0 && i % 4 == 0)
                    sb.Append(' ');
                sb.Append(text[i]);
            }
            string result = sb.ToString();
            EnigmaLog.Info($"[EnigmaMod] FormatCiphertext: inputLen={text.Length}, outputLen={result.Length}, preview='{Truncate(result, 60)}'");
            return result;
        }

        private static string SpellOutGermanLetter(char c)
        {
            switch (c)
            {
                case 'Ä': return "AE";
                case 'Ö': return "OE";
                case 'Ü': return "UE";
                case 'ß':
                case 'ẞ': return "SS";
                default: return null;
            }
        }

        /// <summary>
        /// Reduces accented Latin letters to their base letter (É → E, Ç → C).
        /// Runs after Cyrillic transliteration so Й/Ё are not decomposed.
        /// Letters without a decomposition (Ł, Ø) are left for the cipher engine,
        /// which copies them without stepping the rotors.
        /// </summary>
        private static string StripDiacritics(string text)
        {
            if (string.IsNullOrEmpty(text))
                return text;

            string decomposed = text.Normalize(NormalizationForm.FormD);
            var sb = new StringBuilder(decomposed.Length);
            foreach (char c in decomposed)
            {
                if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark)
                    sb.Append(c);
            }
            return sb.ToString().Normalize(NormalizationForm.FormC);
        }

        private static string Truncate(string s, int max)
        {
            return s.Length <= max ? s : s.Substring(0, max) + "...";
        }

        private static string TransliterateCyrillic(string text)
        {
            if (string.IsNullOrEmpty(text))
                return text;

            var sb = new StringBuilder(text.Length);
            foreach (char c in text)
            {
                if (c == 'Ё')
                {
                    sb.Append("YO");
                }
                else if (c >= 'А' && c <= 'Я')
                {
                    switch (c)
                    {
                        case 'А': sb.Append('A'); break;
                        case 'Б': sb.Append('B'); break;
                        case 'В': sb.Append('V'); break;
                        case 'Г': sb.Append('G'); break;
                        case 'Д': sb.Append('D'); break;
                        case 'Е': sb.Append('E'); break;
                        case 'Ж': sb.Append("ZH"); break;
                        case 'З': sb.Append('Z'); break;
                        case 'И': sb.Append('I'); break;
                        case 'Й': sb.Append('Y'); break;
                        case 'К': sb.Append('K'); break;
                        case 'Л': sb.Append('L'); break;
                        case 'М': sb.Append('M'); break;
                        case 'Н': sb.Append('N'); break;
                        case 'О': sb.Append('O'); break;
                        case 'П': sb.Append('P'); break;
                        case 'Р': sb.Append('R'); break;
                        case 'С': sb.Append('S'); break;
                        case 'Т': sb.Append('T'); break;
                        case 'У': sb.Append('U'); break;
                        case 'Ф': sb.Append('F'); break;
                        case 'Х': sb.Append("KH"); break;
                        case 'Ц': sb.Append("TS"); break;
                        case 'Ч': sb.Append("CH"); break;
                        case 'Ш': sb.Append("SH"); break;
                        case 'Щ': sb.Append("SHCH"); break;
                        case 'Ъ': break;
                        case 'Ы': sb.Append('Y'); break;
                        case 'Ь': break;
                        case 'Э': sb.Append('E'); break;
                        case 'Ю': sb.Append("YU"); break;
                        case 'Я': sb.Append("YA"); break;
                        default: sb.Append(c); break;
                    }
                }
                else
                {
                    sb.Append(c);
                }
            }
            return sb.ToString();
        }
    }
}
