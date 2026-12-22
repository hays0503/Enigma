using System;
using System.IO;
using System.Text;

namespace EnigmaMod.UI
{
    // The receiver and the operator keep separate records. Only the operator's
    // handwriting can reach MorseCopy, and only after both checks pass.
    internal sealed class ManualReception
    {
        private readonly DeskRadiogram job;
        private readonly string[] groups;
        private readonly int[] first;
        private readonly string[] marks;
        private readonly char[] letters;
        // 100 groups of four even at the longest Morse lengths fit in 7200 feed units.
        private const int GroupsPerTake = 100;
        private readonly string[] captured;
        private int cursor;

        public int Group { get; private set; }
        public int Groups => groups.Length;
        public int Column => cursor - first[Group];
        public int Width => groups[Group].Length;
        public int ReceivedGroups { get; private set; }
        public bool Heard => ReceivedGroups == Groups;
        public int TakeEnd => Math.Min(Groups, ReceivedGroups + GroupsPerTake);
        public string NextTake => string.Join(" ", groups, ReceivedGroups, TakeEnd - ReceivedGroups);
        public bool Translating { get; private set; }
        public bool Done => job.Copy.Accepted;
        public int Index => cursor;
        public bool Started { get; private set; }

        public ManualReception(DeskRadiogram message)
        {
            job = message;
            groups = message.Wire.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            first = new int[groups.Length];
            for (int i = 1; i < first.Length; ++i)
                first[i] = first[i - 1] + groups[i - 1].Length;
            marks = new string[message.Copy.Length];
            captured = new string[marks.Length];
            letters = new char[marks.Length];
        }

        public bool Receive(string text, string tones)
        {
            if (Heard || string.IsNullOrEmpty(tones) || string.IsNullOrEmpty(text)) return false;
            var symbols = tones.Split(new[] {' ', '/', '\r', '\n'}, StringSplitOptions.RemoveEmptyEntries);
            string received = Radiotelegraph.Flatten(text);
            if (received != Radiotelegraph.Flatten(NextTake) || symbols.Length != received.Length) return false;
            for (int i = 0; i < symbols.Length; i++)
                if (symbols[i] != Radiotelegraph.Morse[received[i]-'A']) return false;
            Array.Copy(symbols, 0, captured, first[ReceivedGroups], symbols.Length);
            Started = true;
            ReceivedGroups = TakeEnd;
            return true;
        }

        // Only replay a group from a complete, uninterrupted take.
        public float[] Replay(bool slow)
        {
            if (Group >= ReceivedGroups || Done) return null;
            return Radiotelegraph.Pcm(groups[Group], 12000, slow ? 5 : 20);
        }

        // Check one short audio window to include the waveform's zero crossings.
        internal static bool ToneAt(float[] samples, int index)
        {
            if (samples == null || index < 0 || index >= samples.Length) return false;
            int end = Math.Min(index + 18, samples.Length);
            for (int i=index; i<end; i++)
                if (Math.Abs(samples[i]) > .02f) return true;
            return false;
        }

        internal void GoTo(int index)
        {
            cursor = Math.Max(0, Math.Min(marks.Length - 1, index));
            while (Group > 0 && first[Group] > cursor) Group--;
            while (Group + 1 < Groups && first[Group + 1] <= cursor) Group++;
        }

        public void Move(int delta) => GoTo(cursor + delta);
        public void MoveGroup(int delta) => GoTo(first[Math.Max(0, Math.Min(Groups - 1, Group + delta))]);

        // Keep gaps and corrections. The receiver's copy never replaces the operator's marks.
        internal void WriteDraft(BinaryWriter writer)
        {
            writer.Write(ReceivedGroups);
            writer.Write(cursor);
            writer.Write(Translating);
            writer.Write(Done);
            writer.Write(string.Join(" ", marks));
            writer.Write(WrittenLetters());
        }

        internal bool ReadDraft(BinaryReader reader)
        {
            int received = reader.ReadInt32(), at = reader.ReadInt32();
            bool translated = reader.ReadBoolean(), done = reader.ReadBoolean();
            string[] copy = reader.ReadString().Split(' ');
            string text = reader.ReadString();
            if (received < 0 || received > Groups || (received != Groups && received % GroupsPerTake != 0) ||
                at < 0 || at >= marks.Length || copy.Length != marks.Length || text.Length > letters.Length ||
                (!translated && (done || text.Length != 0))) return false;
            for (int i = 0; i < copy.Length; i++)
            {
                if (copy[i].Length > 4) return false;
                foreach (char mark in copy[i]) if (mark != '.' && mark != '-') return false;
                marks[i] = copy[i];
                if (copy[i].Length > 0) Started = true;
            }
            for (int g = 0; g < received; g++)
                for (int i = 0; i < groups[g].Length; i++)
                    captured[first[g]+i] = Radiotelegraph.Morse[groups[g][i]-'A'];
            ReceivedGroups = received;
            Started |= received > 0;
            if (translated && !Submit()) return false;
            for (int i = 0; i < text.Length; i++)
            {
                if (text[i] == ' ') continue;
                if (text[i] < 'A' || text[i] > 'Z') return false;
                letters[i] = text[i];
            }
            if (done && !Submit()) return false;
            GoTo(at);
            return true;
        }

        public bool Add(char symbol)
        {
            if (Done) return false;
            if (Translating)
            {
                if (symbol < 'A' || symbol > 'Z') return false;
                letters[cursor] = symbol;
                Move(1);
                return true;
            }
            if (symbol == ' ' && !string.IsNullOrEmpty(marks[cursor]))
            {
                Move(1);
                return true;
            }
            if ((symbol != '.' && symbol != '-') || (marks[cursor] ?? "").Length >= 4) return false;
            marks[cursor] += symbol;
            Started = true;
            return true;
        }

        public void Erase()
        {
            if (Done) return;
            if (Translating)
            {
                if (letters[cursor] == '\0') Move(-1);
                letters[cursor] = '\0';
                return;
            }
            if (string.IsNullOrEmpty(marks[cursor])) Move(-1);
            string code = marks[cursor];
            if (!string.IsNullOrEmpty(code)) marks[cursor] = code.Substring(0, code.Length - 1);
        }

        public string MarkAt(int column) => marks[first[Group] + column] ?? "";

        /// <summary>Assisted level: the mark at <paramref name="column"/> of the current group cannot
        /// be the transmitted letter (a finished character differs, the one being keyed is no prefix).</summary>
        public bool MarkWrongAt(int column)
        {
            int index = first[Group] + column;
            string mark = marks[index];
            if (string.IsNullOrEmpty(mark)) return false;
            string expected = Radiotelegraph.Morse[groups[Group][column] - 'A'];
            return index == cursor ? !expected.StartsWith(mark, StringComparison.Ordinal) : mark != expected;
        }

        /// <summary>Crew level, live: the operator writes down every letter of the current take
        /// already heard (<paramref name="heard"/> letters from the start of the take). Returns
        /// whether new letters went on paper.</summary>
        public bool CrewHear(int heard)
        {
            if (Translating || Done || Heard || heard <= 0) return false;
            int start = first[ReceivedGroups];
            int end = Math.Min(marks.Length, start + heard);
            if (TakeEnd < Groups) end = Math.Min(end, first[TakeEnd]);
            bool wrote = false;
            for (int i = start; i < end; i++)
            {
                if (!string.IsNullOrEmpty(marks[i])) continue;
                int g = GroupOf(i);
                marks[i] = Radiotelegraph.Morse[groups[g][i - first[g]] - 'A'];
                wrote = true;
            }
            if (!wrote) return false;
            Started = true;
            GoTo(Math.Min(marks.Length - 1, end));
            return true;
        }

        private int GroupOf(int index)
        {
            int g = Array.BinarySearch(first, index);
            return g >= 0 ? g : ~g - 1;
        }

        /// <summary>Crew level: the operator writes the next received group as heard.
        /// False when every received group is already on paper.</summary>
        public bool CrewWriteGroup()
        {
            if (Translating || Done) return false;
            for (int g = 0; g < ReceivedGroups; g++)
            {
                bool written = true;
                for (int i = 0; i < groups[g].Length; i++)
                    written &= marks[first[g] + i] == captured[first[g] + i];
                if (written) continue;
                for (int i = 0; i < groups[g].Length; i++)
                    marks[first[g] + i] = captured[first[g] + i];
                Started = true;
                GoTo(first[g]);
                return true;
            }
            return false;
        }

        /// <summary>Crew level: the operator reads his marks back into letters, completing the copy.</summary>
        public bool CrewTranslate()
        {
            if (!Translating || Done) return false;
            for (int g = 0; g < groups.Length; g++)
                for (int i = 0; i < groups[g].Length; i++)
                    letters[first[g] + i] = groups[g][i];
            return Submit();
        }
        public char LetterAt(int column) => letters[first[Group] + column];

        public string WrittenLetters()
        {
            int length = letters.Length;
            while (length > 0 && letters[length - 1] == '\0') length--;
            return new string(letters, 0, length).Replace('\0', ' ');
        }

        public bool Submit()
        {
            if (!Heard || Done) return false;
            for (int i = 0; i < marks.Length; i++)
            {
                if (marks[i] != captured[i] || (Translating &&
                    (letters[i] == '\0' || Radiotelegraph.Morse[letters[i] - 'A'] != marks[i])))
                {
                    GoTo(i);
                    return false;
                }
            }
            if (!Translating)
            {
                job.RecordedMorse = WrittenMarks();
                Translating = true;
                GoTo(0);
                return true;
            }
            job.Copy.Tune();
            return job.Copy.Write(new string(letters)) && job.Copy.Submit();
        }

        // Only the operator's ink can reach the live radio-pad texture.
        public string WrittenGroup(int group)
        {
            return string.Join(" ", marks, first[group], groups[group].Length);
        }

        public int PenColumn
        {
            get
            {
                int column = Column;
                for (int i = first[Group]; i <= cursor; i++) column += marks[i]?.Length ?? 0;
                return column;
            }
        }

        private string WrittenMarks()
        {
            var line = new StringBuilder();
            for (int g = 0; g < groups.Length; g++)
            {
                if (g > 0) line.Append("/ ");
                line.Append(WrittenGroup(g));
            }
            return line.ToString();
        }
    }
}
