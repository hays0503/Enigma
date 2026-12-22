using System;

namespace EnigmaMod
{
    /// <summary>
    /// What a dispatch carries besides its text, all of it enciphered: the urgency word, the
    /// addressee, the signature and the lengthening. Der Schlüssel M, Verfahren M Allgemein
    /// (M.Dv. 32/1), Ziff. 13, 16-18, 21 and 29-32. These are signs of the procedure, so they are
    /// used in every language, like FORT.
    /// </summary>
    internal sealed class Heading
    {
        internal static readonly Heading None = new Heading();
        // Ziff. 30: any of these may stand for SSD, so that urgent messages do not all begin alike.
        private static readonly string[] Urgency = { "SSD", "BINE", "WESPE", "MUCKE" };
        // Ziff. 32: neutral words everybody knows. The first five are the manual's own.
        private static readonly string[] German = { "WASSEREIMER", "FERNSPRECHER", "EICHBAUM", "DACHFIRST", "KLEIDERSCHRANK" };
        private static readonly string[] Russian = { "ВЕДРО", "ТЕЛЕФОН", "ДУБ", "КРЫША", "ШКАФ" };
        private static readonly string[] English = { "BUCKET", "TELEPHONE", "OAKTREE", "ROOFTOP", "WARDROBE" };
        private static readonly string[] Pairs = { "KB", "GW", "PF", "HD", "BM", "WK", "FG" };

        internal bool Urgent;
        /// <summary>A report sent every day at the same hours: only its length is varied.</summary>
        internal bool Routine;
        internal string To = "", From = "";

        /// <summary>Before the text: urgency first, then "addressee VVV sender" or "addressee VON VON sender".</summary>
        internal string Opening(string id)
        {
            if (Routine) return "";
            int seed = Seed(id);
            string opening = Urgent ? Urgency[seed % Urgency.Length] + " " : "";
            if (To.Length > 0 && From.Length > 0)
                opening += Name(To) + (seed / 7 % 2 == 0 ? " VVV " : " VON VON ") + Name(From) + " ";
            return opening;
        }

        /// <summary>After the text: a signature that has no addressee, or the lengthening of a routine report.</summary>
        internal string Closing(string id)
        {
            if (!Routine) return To.Length == 0 && From.Length > 0 ? " " + Name(From) : "";
            int seed = Seed(id);
            string language = Localization.GetCurrentLanguage();
            string[] words = language == "german" ? German : language == "russian" ? Russian : English;
            string pair = Pairs[seed % Pairs.Length], closing = "";
            for (int n = 3 + seed / 11 % 2; n > 0; n--) closing += " " + pair;
            closing += " " + words[seed / 13 % words.Length];
            return seed / 17 % 2 == 0 ? closing : closing + " " + words[(seed / 13 + 1 + seed / 19 % (words.Length - 1)) % words.Length];
        }

        private static string Name(string unit) => MessagePreprocessor.UnitName(unit.Trim());

        // The same dispatch always gets the same words: radio and journal both compose it.
        private static int Seed(string id)
        {
            int seed = 17;
            foreach (char c in id) seed = unchecked(seed * 31 + c);
            return seed & int.MaxValue;
        }
    }
}
