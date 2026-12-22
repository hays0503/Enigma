namespace EnigmaMod
{
    /// <summary>
    /// What the operator has worked out from the message header: pairs ticked on the
    /// Tafel, then the Kenngruppe looked up in the K-Buch (group, column, network).
    /// Fills in by itself as the lookups are made; nothing is shown ahead of them.
    /// </summary>
    internal sealed class IndicatorNotes
    {
        private const int ColumnBit = 16, NetworkBit = 32;
        internal const byte AllBits = 63;
        private readonly NavalIndicator indicator;
        private readonly Network net;
        private int bits;

        internal IndicatorNotes(NavalIndicator indicator, Network net)
        {
            this.indicator = indicator;
            this.net = net;
        }

        /// <summary>The header is enciphered with the bigram table (every network but Süd).</summary>
        internal bool HasTable => indicator != null && indicator.Top != null;
        /// <summary>The Kenngruppe belongs to the K-Buch, not to a message from before the networks.</summary>
        internal bool Named => HasTable && net != Network.Legacy;
        internal byte Bits => (byte)bits;
        internal void Restore(byte saved) { if (HasTable) bits = saved & AllBits; }

        internal bool Found(int pair) => (bits & 1 << pair) != 0;
        internal void Mark(int pair) { if (HasTable) bits |= 1 << pair; }

        private string Pair(int i) => indicator.Header.Substring(2 * i, 2);

        /// <summary>A cell of the table was ticked. False when the header has no such pair.</summary>
        internal bool MarkCell(string pair)
        {
            bool any = false;
            for (int i = 0; HasTable && i < 4; i++)
                if (Pair(i) == pair) { Mark(i); any = true; }
            return any;
        }

        /// <summary>The first of <paramref name="count"/> pairs still to be found, or -1.</summary>
        internal int Next(int count)
        {
            for (int i = 0; i < count; i++) if (!Found(i)) return i;
            return -1;
        }

        /// <summary>The ticked pairs, run together.</summary>
        internal string Ticked
        {
            get
            {
                string all = "";
                for (int i = 0; HasTable && i < 4; i++) if (Found(i)) all += Pair(i);
                return all;
            }
        }

        // Upper row: filler, then the Schlüsselkenngruppe. Lower row: the Verfahrenskenngruppe.
        internal string KeyGroup => Row(indicator.Top, 1, 4);
        internal string ProcedureGroup => Row(indicator.Procedure, 0, indicator.Procedure.Length);

        private string Row(string letters, int from, int to)
        {
            string row = "";
            for (int i = from; i < to; i++) row += Found(i) ? letters[i] : '_';
            return row;
        }

        internal int Column => Named && Found(1) && Found(2) && Found(3)
            ? NavalBook.Column(indicator.Top[1] - 'A', indicator.Top[2] - 'A', indicator.Top[3] - 'A') : 0;
        internal bool ColumnRead => (bits & ColumnBit) != 0 && Column != 0;
        /// <summary>Alphabetical number of the looked-up group, for its tick in the Gruppenliste; -1 before.</summary>
        internal int ReadGroup => !ColumnRead ? -1 :
            ((indicator.Top[1] - 'A') * 26 + indicator.Top[2] - 'A') * 26 + indicator.Top[3] - 'A';
        internal bool ReadNetwork(Network owner) => NetworkRead && net == owner;
        internal bool NetworkRead => (bits & NetworkBit) != 0 && ColumnRead;

        /// <summary>A leaf of the Gruppenliste (seven second letters) lies open.</summary>
        internal bool ReadGroups(int firstLetter, int leaf)
        {
            if (Column == 0 || ColumnRead || indicator.Top[1] - 'A' != firstLetter ||
                (indicator.Top[2] - 'A') / 7 != leaf) return false;
            bits |= ColumnBit;
            return true;
        }

        /// <summary>The Zuteilungsliste lies open.</summary>
        internal bool ReadAllocations()
        {
            if (!ColumnRead || NetworkRead) return false;
            bits |= NetworkBit;
            return true;
        }

        /// <summary>The two lines pencilled against the header on the form.</summary>
        internal string KeyLine => bits == 0 ? "" : KeyGroup +
            (ColumnRead ? " > " + Column.ToString("000") : "") + (NetworkRead ? " > " + NavalSchedule.Name(net) : "");
        internal string ProcedureLine => bits == 0 ? "" : ProcedureGroup;
    }
}
