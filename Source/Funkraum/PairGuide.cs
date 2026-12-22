using static EnigmaMod.Localization;

namespace EnigmaMod.UI
{
    // Only the received header and the lamps already seen belong on the operator's note.
    internal static class PairGuide
    {
        private static string Split(string header, int index)
        {
            string result = "";
            for (int i = 0; i < 4; i++)
            {
                string pair = header.Substring(i * 2, 2);
                if (i != 0) result += " ";
                result += i == index ? "[" + pair + "]" : pair;
            }
            return result;
        }

        private static string Directions(string header, int index)
        {
            return Tr("Столбец ", "Spalte ", "Column ") + header[2 * index] +
                Tr(" · строка ", " · Zeile ", " · row ") + header[2 * index + 1];
        }

        internal static string AtMachine(string header, int count, string lamps, bool hasTable, bool compatible=false, char known='\0')
        {
            int index = lamps.Length;
            return Tr("Заголовок бланка", "Kopf des Blatts", "Form header") + "   " + Split(header, index) +
                (compatible ? Tr(" · M4: 3 пары, Beta на A"," · M4: 3 Paare, Beta auf A"," · M4: 3 pairs, Beta at A") : count == 3 ? Tr(" · M3 пропускает 4-ю пару", " · M3 ohne 4. Paar", " · M3 skips pair 4") :
                              Tr(" · M4 использует все 4", " · M4 alle 4 Paare", " · M4 uses all 4")) +
                "\n" + (hasTable ? Tr("Таблица пар", "Tauschtafel", "Pairs table") : Tr("Бланк", "Blatt", "Form")) +
                "   " + (index + 1) + "/" + count + " · " +
                (known != '\0' ? Tr("отмечена, клавиша ", "angestrichen, Taste ", "ticked, key ") + known :
                 hasTable ? Directions(header, index) : header.Substring(2 * index, 2)) +
                Tr(" · Лампы ", " · Lampen ", " · Lamps ") + (index == 0 ? "—" : lamps) +
                Tr("\nНажмите вторую букву после «=». Между парами окна не меняйте.",
                   "\nZweiten Buchstaben nach «=» tippen. Fenster nicht verstellen.",
                   "\nType the second letter after '='. Leave the windows alone between pairs.");
        }

        internal static string BeginBody(string group, string lamps, string windows)
        {
            string start = Tr("Группа 3 · ", "Gruppe 3 · ", "Group 3 · ") + group;
            if (windows == lamps)
                return start + Tr(" · Вводите текст напрямую, без таблицы пар.",
                    " · Text direkt ohne Tauschtafel tasten.", " · Type the text directly without the pairs table.");
            return Tr("Лампы ", "Lampen ", "Lamps ") + lamps +
                Tr(" · Выставьте эти буквы в окнах. Кольца оставьте как есть.",
                   " · Fenster danach einstellen. Ringe unverändert lassen.",
                   " · Set the windows to these letters. Leave the rings unchanged.") + "\n" + start;
        }

        internal static string OnTable(string header, int count, int index, int side)
        {
            string page = header[2 * index] < 'N'
                ? (side == 0 ? "A–M" : "← A–M")
                : (side == 1 ? "N–Z" : "N–Z →");
            return Tr("ПАРА ", "PAAR ", "PAIR ") + (index + 1) + "/" + count + "    " + page +
                "\n" + Split(header, index) + "\n\n" + Directions(header, index) +
                Tr("\n1-я буква вверху.\n2-я слева от «=».\nЛКМ — отметить пару.\n\nПосле «=» берите\nвторую букву.\nПример  =PQ → Q\nEsc — к клавишам",
                   "\n1. Buchstabe oben.\n2. links vom «=».\nLMT — anstreichen.\n\nNach «=» den zweiten\nBuchstaben tippen.\nBeispiel  =PQ → Q\nEsc — zur Tastatur",
                   "\n1st letter at top.\n2nd left of '='.\nLMB — tick the pair.\n\nAfter '=' take the\nsecond letter.\nExample  =PQ → Q\nEsc — back to keys");
        }

        // Every pair needed is ticked: read the two groups off and go on.
        internal static string TableDone(string header, IndicatorNotes notes)
        {
            return Tr("ПАРЫ НАЙДЕНЫ", "PAARE GEFUNDEN", "PAIRS FOUND") + "\n" + Split(header, -1) + "\n" +
                (notes.Named ? Tr("\nГруппа сети  ", "\nSchlüsselkgr. ", "\nNetwork grp. ") + notes.KeyGroup : "") +
                Tr("\nКлавиши      ", "\nTasten        ", "\nKeys         ") + notes.ProcedureGroup + "\n" +
                (notes.Named && !notes.NetworkRead && notes.Column != 0
                    ? Tr("\n«Группы» → столбец,\nзатем — чья это сеть.\n", "\n«Gruppen» → Spalte,\ndann der Bereich.\n", "\nGroups → column,\nthen whose network.\n")
                    : "") +
                Tr("\nEsc — к клавишам", "\nEsc — zur Tastatur", "\nEsc — back to keys");
        }

        internal static string OnForm(string header, int count, string lamps, string ground, string fallbackTable)
        {
            return Tr("Первые две группы", "Erste zwei Gruppen", "First two groups") + "   " +
                header.Substring(0, 4) + " " + header.Substring(4) + "\n" + Split(header, lamps.Length) +
                (count==3 && ground.Length==4 ? Tr("\nM4 · 3 пары, Beta на A.","\nM4 · 3 Paare, Beta auf A.","\nM4 · 3 pairs, Beta at A.") : count == 3 ? Tr("\nM3 — пропустите 4-ю пару.", "\nM3 — 4. Paar auslassen.", "\nM3 — skip pair 4.") :
                              Tr("\nM4 — нужны все 4 пары.", "\nM4 — alle 4 Paare.", "\nM4 — use all 4 pairs.")) +
                (fallbackTable == null
                    ? Tr("\nПоложите бланк, откройте таблицу пар.\nПервая буква задаёт столбец, вторая — строку.",
                         "\nBlatt ablegen, Tauschtafel öffnen.\nErster Buchstabe für die Spalte, zweiter für die Zeile.",
                         "\nPut the form down, open the pairs table.\nFirst letter selects the column, second the row.")
                    : "\n" + fallbackTable + Tr("\nEsc — положить бланк.", "\nEsc — Blatt ablegen.", "\nEsc — put the form down.")) +
                Tr("\nДля каждой пары нажмите вторую букву после «=».",
                   "\nJeweils den zweiten Buchstaben nach «=» tippen.",
                   "\nType the second letter after '=' for each pair.") +
                (lamps.Length == 0 ? Tr("\nНачальные окна ", "\nGrundstellung ", "\nStart windows ") + ground :
                    Tr("\nУже загорелись ", "\nBisherige Lampen ", "\nLamps so far ") + lamps) +
                Tr("\nПосле последней пары выставьте окна по лампам. Текст начинается с группы 3.",
                   "\nNach dem letzten Paar Fenster nach Lampen stellen. Text ab Gruppe 3.",
                   "\nAfter the last pair, set windows to the lamp letters. Text starts at group 3.");
        }
    }
}
