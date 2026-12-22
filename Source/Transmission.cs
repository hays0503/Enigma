using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace EnigmaMod
{
    // Single source for the radio, replayed journal entries and the desk.
    internal sealed class Transmission
    {
        /// <summary>Der Schlüssel M, Ziff. 36: a part has at most 80 groups, the four Kenngruppen among
        /// them. FORT stands in the last third of every part but the last (here at its end); in the first
        /// third of every following part stand FORT and the time group of the one before (here at its start).</summary>
        internal const int PartLetters = (80 - 4) * 4;
        private const string Continued = "FORT";
        private const string Fillers = "BCDFGHLMPVWZ";

        internal Network Net;
        internal DateTime Sent;
        internal string Id, Raw, Text, Ciphertext, Positions, Ground;
        internal EnigmaKey Key;
        internal NavalIndicator Indicator;
        /// <summary>The following part of a long dispatch, enciphered with its own message key.</summary>
        internal Transmission Next;

        internal static string PartId(string dispatch, int number) =>
            number == 1 ? dispatch : dispatch + "/" + number.ToString(CultureInfo.InvariantCulture);

        /// <summary>The dispatch a part belongs to. Its own id is "sender|time".</summary>
        internal static string Dispatch(string id)
        {
            int cut = id.LastIndexOf('/');
            return cut > id.LastIndexOf('|') ? id.Substring(0, cut) : id;
        }

        internal static int Part(string id)
        {
            string dispatch = Dispatch(id);
            int number;
            return dispatch.Length < id.Length && int.TryParse(id.Substring(dispatch.Length + 1), NumberStyles.None,
                CultureInfo.InvariantCulture, out number) ? number : 1;
        }

        /// <param name="saved">What the registry keeps for an id, or null. Kept traffic stays
        /// exactly as it was sent, also when an earlier release worded it.</param>
        internal static Transmission Read(string id, DateTime sent, Network net, string raw, Func<string, DecryptionState> saved,
            Heading heading = null)
        {
            var kept = saved(id);
            if (kept != null) net = kept.Net;
            if (net == Network.Legacy)
                return Encipher(id, sent, net, raw, MessagePreprocessor.PreprocessForWire(raw), kept);

            Transmission first = null, last = null;
            Action<Transmission> add = part =>
            {
                if (last == null) first = part;
                else last.Next = part;
                last = part;
            };
            if (kept != null)
            {
                for (int n = 2; kept != null; n++)
                {
                    add(Encipher(kept.MessageId, new DateTime(kept.SentTicks), net, kept.Plaintext, kept.WireText, kept));
                    kept = saved(PartId(id, n));
                }
                return first;
            }

            heading = heading ?? Heading.None;
            string closing = heading.Closing(id);
            raw = MessagePreprocessor.WithoutTags(raw);
            var pieces = new Queue<string>();
            foreach (Match piece in Regex.Matches(raw, @"\s*\S{1,40}\s*")) pieces.Enqueue(piece.Value);
            for (int n = 1; pieces.Count > 0 || first == null; n++)
            {
                DateTime at = n == 1 ? sent : PartTime(last.Sent);
                string opening = n == 1 ? heading.Opening(id) :
                    Continued + " " + last.Sent.ToString("HHmm", CultureInfo.InvariantCulture) + " ";
                var body = new StringBuilder();
                string text = "";
                while (pieces.Count > 0)
                {
                    string more = body + pieces.Peek();
                    string letters = MessagePreprocessor.PreprocessNaval(opening +
                        (pieces.Count > 1 ? more : MessagePreprocessor.WithoutFinalStop(more) + closing));
                    if (body.Length > 0 && letters.Length + (pieces.Count > 1 ? Continued.Length : 0) > PartLetters) break;
                    body.Append(pieces.Dequeue());
                    text = letters;
                }
                if (pieces.Count > 0) text += Continued;
                string part = PartId(id, n);
                add(Encipher(part, at, net, body.ToString(), FillGroup(part, text), null));
            }
            return first;
        }

        // Ten minutes for a part. Just before the key day or the calendar date changes they follow
        // minute by minute, and the last minute is shared rather than left.
        private static DateTime PartTime(DateTime before)
        {
            foreach (int minutes in new[] { 10, 1 })
            {
                var at = before.AddMinutes(minutes);
                if (at.Date == before.Date && at.Hour / 12 == before.Hour / 12) return at;
            }
            return before;
        }

        // Ziff. 35: the last group is filled with any consonants that cannot be read as text.
        private static string FillGroup(string id, string text)
        {
            int seed = text.Length;
            foreach (char c in id) seed = unchecked(seed * 31 + c);
            for (; text.Length % 4 != 0; seed = unchecked(seed * 31 + 7))
                text += Fillers[(seed & int.MaxValue) % Fillers.Length];
            return text;
        }

        private static Transmission Encipher(string id, DateTime sent, Network net, string raw, string text, DecryptionState saved)
        {
            var t = new Transmission { Id = id, Sent = sent, Net = net, Raw = raw, Text = text };
            var day = DailyKey.ForSheet(net, NavalSchedule.Day(net, sent), sent >= new DateTime(1942, 2, 1));
            t.Key = day.ToEnigmaKey();
            t.Ground = day.WindowPositions;
            if (net != Network.Legacy)
                t.Indicator = NavalIndicator.Issue(id, net, sent, t.Key, t.Ground, out t.Positions);
            else if (saved?.Ciphertext != null)
                t.Key = day.KeyForStoredCiphertext(string.IsNullOrEmpty(saved.Plaintext) ? raw : saved.Plaintext,
                    id, saved.Ciphertext, out t.Positions);
            else
                t.Positions = DailyKey.PositionsForMessage(id, t.Key.RotorCount);
            t.Ciphertext = saved?.Ciphertext ?? EnigmaCipherEngine.Process(text, EnigmaCipherEngine.CreateState(t.Key, t.Positions));
            return t;
        }

        internal DecryptionState Snapshot() => new DecryptionState
        {
            MessageId = Id,
            Net = Net,
            SentTicks = Sent.Ticks,
            Ciphertext = Ciphertext,
            Plaintext = Raw,
            WireText = Text,
            TotalChars = Ciphertext.Length
        };
    }
}
