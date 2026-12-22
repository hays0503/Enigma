using System.Collections.Generic;

namespace EnigmaMod
{
    public class LanguageRules
    {
        public IReadOnlyDictionary<char, string> Punct { get; }
        public IReadOnlyDictionary<char, string> Digits { get; }
        public string Zero2 { get; }
        public string Zero3 { get; }
        public string Zero4 { get; }
        public bool ReplaceChWithQ { get; }

        public LanguageRules(
            Dictionary<char, string> punct,
            Dictionary<char, string> digits,
            string zero2,
            string zero3,
            string zero4,
            bool replaceChWithQ)
        {
            Punct = punct;
            Digits = digits;
            Zero2 = zero2;
            Zero3 = zero3;
            Zero4 = zero4;
            ReplaceChWithQ = replaceChWithQ;
        }
    }

    public static class PreprocessRules
    {
        public static LanguageRules ForLanguage(string lang)
        {
            switch ((lang ?? "").Trim().ToLowerInvariant())
            {
                case "german":
                case "de": return German;
                case "russian":
                case "ru": return Russian;
                default: return English;
            }
        }

        private static readonly LanguageRules German = new LanguageRules(
            new Dictionary<char, string>
            {
                { '.', "X" },
                { ',', "Y" },
                { '?', "FRAGE" },
                { ':', "XX" },
                { '-', "YY" },
                { '\u2013', "YY" },
                { '\u2014', "YY" },
                { '/', "YY" },
                { '(', "KK" },
                { ')', "KK" },
            },
            new Dictionary<char, string>
            {
                { '0', "NULL" },
                { '1', "EINZ" },
                { '2', "ZWO" },
                { '3', "DREI" },
                { '4', "VIER" },
                { '5', "FUENF" },
                { '6', "SECHS" },
                { '7', "SIEBEN" },
                { '8', "ACHT" },
                { '9', "NEUN" },
            },
            "CENTA",
            "MILLE",
            "MYRIA",
            true
        );

        // Der Schlüssel M, Verfahren M Allgemein (M.Dv. 32/1): the wording of the navy. The set
        // above is kept for messages that earlier releases enciphered with it. Ziff. 6 also allows
        // C for CH and A, O, U for umlauts; the surviving Triton, Medusa and Aegir decrypts write
        // CH and AE, OE, UE, and so does the mod.
        private static readonly LanguageRules GermanNavy = new LanguageRules(
            new Dictionary<char, string>(German.Punct as Dictionary<char, string>) { ['?'] = "UD", ['°'] = "GRAD" },
            new Dictionary<char, string>
            {
                { '0', "NUL" },
                { '1', "EINS" },
                { '2', "ZWO" },
                { '3', "DREI" },
                { '4', "VIER" },
                { '5', "FUNF" },
                { '6', "SECHS" },
                { '7', "SIEBEN" },
                { '8', "ACHT" },
                { '9', "NEUN" },
            },
            "NULNUL",
            "NULNULNUL",
            "NULNULNULNUL",
            false
        );

        internal static LanguageRules ForNavy(string lang)
        {
            var rules = ForLanguage(lang);
            return ReferenceEquals(rules, German) ? GermanNavy : ReferenceEquals(rules, Russian) ? RussianNavy : EnglishNavy;
        }

        private static readonly LanguageRules English = new LanguageRules(
            new Dictionary<char, string>
            {
                { '.', "STOP" },
                { ',', "COMMA" },
                { '?', "QUERY" },
                { ':', "COLON" },
                { '-', "DASH" },
                { '\u2013', "DASH" },
                { '\u2014', "DASH" },
                { '/', "DASH" },
                { '(', "PAREN" },
                { ')', "PAREN" },
            },
            new Dictionary<char, string>
            {
                { '0', "ZERO" },
                { '1', "ONE" },
                { '2', "TWO" },
                { '3', "THREE" },
                { '4', "FOUR" },
                { '5', "FIVE" },
                { '6', "SIX" },
                { '7', "SEVEN" },
                { '8', "EIGHT" },
                { '9', "NINE" },
            },
            "CENTA",
            "MILLE",
            "MYRIA",
            false
        );

        private static readonly LanguageRules Russian = new LanguageRules(
            new Dictionary<char, string>
            {
                { '.', "ТЧК" },
                { ',', "ЗПТ" },
                { '?', "ВПРС" },
                { ':', "ДВТЧ" },
                { '-', "ТИРЕ" },
                { '\u2013', "ТИРЕ" },
                { '\u2014', "ТИРЕ" },
                { '/', "ТИРЕ" },
                { '(', "СКБ" },
                { ')', "СКБ" },
            },
            new Dictionary<char, string>
            {
                { '0', "НУЛЬ" },
                { '1', "ОДИН" },
                { '2', "ДВА" },
                { '3', "ТРИ" },
                { '4', "ЧЕТЫРЕ" },
                { '5', "ПЯТЬ" },
                { '6', "ШЕСТЬ" },
                { '7', "СЕМЬ" },
                { '8', "ВОСЕМЬ" },
                { '9', "ДЕВЯТЬ" },
            },
            "ДВАНУЛЯ",
            "ТРИНУЛЯ",
            "ЧЕТЫРЕНУЛЯ",
            false
        );

        // The same words, but a slash is no dash and a degree sign is not dropped.
        private static readonly LanguageRules EnglishNavy = With(English, "SLANT", "DEGREES");
        private static readonly LanguageRules RussianNavy = With(Russian, "ДРОБЬ", "ГРАД");

        private static LanguageRules With(LanguageRules rules, string slash, string degree) => new LanguageRules(
            new Dictionary<char, string>(rules.Punct as Dictionary<char, string>) { ['/'] = slash, ['°'] = degree },
            rules.Digits as Dictionary<char, string>, rules.Zero2, rules.Zero3, rules.Zero4, rules.ReplaceChWithQ);
    }
}
