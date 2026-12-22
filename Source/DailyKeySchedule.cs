using System;
using System.Collections.Generic;
using System.Text;

namespace EnigmaMod
{
    /// <summary>
    /// Deterministic daily key schedule (Schlüsseltafel). The same
    /// (year, month, day) always yields the same Walzenlage, thin rotor, UKW,
    /// Ringstellung, Grundstellung and Steckerbrett, so the key book and the
    /// cipher agree without any extra state.
    /// </summary>
    public sealed class DailyKey
    {
        public int Year;
        public int Month;
        public int Day;

        /// <summary>Three cipher rotors, left to right.</summary>
        public string[] Rotors;

        /// <summary>M4 thin (Greek) rotor: Beta or Gamma.</summary>
        public string ThinRotor;

        /// <summary>Thin reflector (UKW b/c).</summary>
        public string ThinReflector;

        /// <summary>Ring settings, left to right (thin rotor first): 4 letters.</summary>
        public string RingSettings;

        /// <summary>Daily rotor window positions (Grundstellung), thin rotor first: 4 letters.</summary>
        public string WindowPositions;

        /// <summary>Ten plugboard pairs, e.g. "AV BS CG DL FU HZ IN KM OW RX".</summary>
        public string Plugboard;

        private static readonly string[] RotorPool = { "I", "II", "III", "IV", "V", "VI", "VII", "VIII" };
        private static readonly string[] ThinRotors = { "Beta", "Gamma" };
        private static readonly string[] ThinReflectors = { "B", "C" };
        private static readonly DateTime TritonM4Start = new DateTime(1942, 2, 1);
        // Gamma and the thin reflector c entered service on 1 July 1943;
        // until then the M4 ran Beta with the thin b.
        private static readonly DateTime GammaThinCStart = new DateTime(1943, 7, 1);

        // Legacy is intentionally delegated unchanged. Month boundaries restart the pairs.
        internal static DailyKey ForSheet(Network net, DateTime day, bool m4)
        {
            if (net == Network.Legacy) return ForDate(day.Year,day.Month,day.Day);
            int code=NavalSchedule.Code(day);
            bool variant=net==Network.Front && code<19411228 || net==Network.Niobe && code<19440901;
            Network family=variant ? Network.Hydra : net;
            int seed=(int)family*100000000;
            int pair=code-(day.Day-1)%2;
            var inner=new Random(seed+pair);
            string[] wheels;
            do { wheels=DrawOrder(inner); } while(!Array.Exists(wheels,IsNaval));
            var key=new DailyKey {
                Year=day.Year,Month=day.Month,Day=day.Day,Rotors=wheels,
                RingSettings=RandomLetters(inner,3),ThinReflector="B",
                Plugboard=BuildPlugboard(new Random(seed+code+31000000),10),
                WindowPositions=RandomLetters(new Random((int)net*100000000+code+57000000),3)
            };
            if(m4)
            {
                bool four=NavalSchedule.Wheels(net,day)==4;
                var month=new Random(seed+code/100);
                key.ThinRotor=four && day>=GammaThinCStart ? ThinRotors[month.Next(2)] : "Beta";
                key.ThinReflector=four && day>=GammaThinCStart ? ThinReflectors[month.Next(2)] : "B";
                key.RingSettings="A"+key.RingSettings;
                key.WindowPositions=(four ? RandomLetters(new Random(seed+code+69000000),1) : "A")+key.WindowPositions;
            }
            return key;
        }

        public static DailyKey ForDate(int year, int month, int day)
        {
            var date = new DateTime(year, month, day);
            var key = BuildLegacyKey(date);
            key.Rotors = PickMonthOrder(date, key.Rotors);
            if (date < TritonM4Start)
            {
                key.ThinRotor = null;
                key.RingSettings = key.RingSettings.Substring(1);
                key.WindowPositions = key.WindowPositions.Substring(1);
            }
            else if (date < GammaThinCStart)
            {
                key.ThinRotor = "Beta";
                key.ThinReflector = "B";
            }
            return key;
        }

        /// <summary>
        /// Finds the key and start positions that reproduce <paramref name="ciphertext"/>
        /// from the message text (<paramref name="messageText"/>, not yet preprocessed).
        /// Falls back to today's key when no release's rules reproduce it.
        /// </summary>
        internal EnigmaKey KeyForStoredCiphertext(string messageText, string messageId, string ciphertext, out string positions)
        {
            var current = ToEnigmaKey();
            positions = PositionsForMessage(messageId, current.RotorCount);

            // Saves from earlier releases hold ciphertext made with the keys those
            // releases generated for this date, newest first:
            //  - month-ordered rotors with the thin rotor/UKW drawn freely
            //    (before Gamma/c were limited to July 1943 onwards);
            //  - the same on four rotors for every date (before the Triton transition);
            //  - the unordered draw (before the monthly naval-wheel rule).
            var date = new DateTime(Year, Month, Day);
            var raw = BuildLegacyKey(date);
            var ordered = BuildLegacyKey(date);
            ordered.Rotors = PickMonthOrder(date, ordered.Rotors);

            var candidates = new List<EnigmaKey> { current };
            foreach (var candidate in new[] { ordered.ToEnigmaKey(), raw.ToEnigmaKey() })
            {
                if (!candidates.Exists(k => SameKey(k, candidate)))
                    candidates.Add(candidate);
            }

            // Text rules, newest first: wire preprocessing, standard preprocessing,
            // then legacy rules before umlauts were spelled out.
            string wireText = MessagePreprocessor.PreprocessForWire(messageText);
            string currentText = MessagePreprocessor.Preprocess(messageText);
            string legacyText = MessagePreprocessor.PreprocessLegacy(messageText);
            var modes = new[]
            {
                new { Text = wireText, Legacy = false },
                new { Text = currentText, Legacy = false },
                new { Text = legacyText, Legacy = true },
            };
            foreach (var mode in modes)
            {
                foreach (var candidate in candidates)
                {
                    string candidatePositions = PositionsForMessage(messageId, candidate.RotorCount);
                    if (MatchesCiphertext(candidate, candidatePositions, mode.Text, ciphertext, mode.Legacy))
                    {
                        positions = candidatePositions;
                        return candidate;
                    }
                }
            }
            return current;
        }

        private static bool SameKey(EnigmaKey a, EnigmaKey b) =>
            a.ThinRotor == b.ThinRotor && a.ThinReflector == b.ThinReflector &&
            a.Rotors[0] == b.Rotors[0] && a.Rotors[1] == b.Rotors[1] && a.Rotors[2] == b.Rotors[2];

        private static bool MatchesCiphertext(EnigmaKey key, string positions, string plaintext, string ciphertext, bool legacy)
        {
            var state = EnigmaCipherEngine.CreateState(key, positions);
            string produced = legacy
                ? EnigmaCipherEngine.ProcessLegacy(plaintext, state)
                : EnigmaCipherEngine.Process(plaintext, state);
            return string.Equals(produced, ciphertext, StringComparison.Ordinal);
        }

        private static int DateSeed(DateTime date) => date.Year * 10000 + date.Month * 100 + date.Day;

        private static string[] DrawOrder(Random rng)
        {
            var pool = new List<string>(RotorPool);
            var order = new string[3];
            for (int i = 0; i < order.Length; i++)
            {
                int index = rng.Next(pool.Count);
                order[i] = pool[index];
                pool.RemoveAt(index);
            }
            return order;
        }

        private static DailyKey BuildLegacyKey(DateTime date)
        {
            var rng = new Random(DateSeed(date));
            var key = new DailyKey { Year = date.Year, Month = date.Month, Day = date.Day, Rotors = DrawOrder(rng) };
            key.ThinRotor = ThinRotors[rng.Next(ThinRotors.Length)];
            key.ThinReflector = ThinReflectors[rng.Next(ThinReflectors.Length)];
            key.RingSettings = RandomLetters(rng, 4);
            key.WindowPositions = RandomLetters(rng, 4);
            key.Plugboard = BuildPlugboard(rng, 10);
            return key;
        }

        private static string[] PickMonthOrder(DateTime date, string[] preferred)
        {
            // Fix a monthly boundary in advance so random access needs at most one month's draws.
            var first = new DateTime(date.Year, date.Month, 1);
            int days = DateTime.DaysInMonth(date.Year, date.Month);
            var last = first.AddDays(days - 1);
            string[] end = PickAllowedOrder(last, date == last ? preferred : null, null, null);
            if (date == last)
                return end;

            string[] previous = first == DateTime.MinValue
                ? null : PickAllowedOrder(first.AddDays(-1), null, null, null);
            for (int day = 1; day <= date.Day; day++)
            {
                var current = first.AddDays(day - 1);
                previous = PickAllowedOrder(current, day == date.Day ? preferred : null,
                    previous, day == days - 1 ? end : null);
            }
            return previous;
        }

        private static string[] PickAllowedOrder(DateTime date, string[] preferred, string[] previous, string[] next)
        {
            string[] drawn = preferred ?? DrawOrder(new Random(DateSeed(date)));
            if ((IsNaval(drawn[0]) || IsNaval(drawn[1]) || IsNaval(drawn[2])) &&
                CanPlace(drawn[0], 0, previous, next) && CanPlace(drawn[1], 1, previous, next) &&
                CanPlace(drawn[2], 2, previous, next))
                return drawn;

            var candidates = new List<string[]>();
            foreach (string left in RotorPool)
            foreach (string middle in RotorPool)
            foreach (string right in RotorPool)
            {
                if (left != middle && left != right && middle != right &&
                    (IsNaval(left) || IsNaval(middle) || IsNaval(right)) &&
                    CanPlace(left, 0, previous, next) && CanPlace(middle, 1, previous, next) &&
                    CanPlace(right, 2, previous, next))
                    candidates.Add(new[] { left, middle, right });
            }
            // Even with two adjacent orders, each slot excludes at most two of the three naval wheels.
            return candidates[new Random(DateSeed(date) ^ 0x4E415641).Next(candidates.Count)];
        }

        private static bool IsNaval(string wheel) => wheel == "VI" || wheel == "VII" || wheel == "VIII";

        private static bool CanPlace(string wheel, int slot, string[] previous, string[] next) =>
            !IsNaval(wheel) || ((previous == null || previous[slot] != wheel) && (next == null || next[slot] != wheel));

        private static string RandomLetters(System.Random rng, int count)
        {
            var sb = new StringBuilder(count);
            for (int i = 0; i < count; i++)
                sb.Append((char)('A' + rng.Next(26)));
            return sb.ToString();
        }

        private static string BuildPlugboard(System.Random rng, int pairs)
        {
            var letters = new List<char>();
            for (char c = 'A'; c <= 'Z'; c++)
                letters.Add(c);

            for (int i = letters.Count - 1; i > 0; i--)
            {
                int j = rng.Next(i + 1);
                char t = letters[i];
                letters[i] = letters[j];
                letters[j] = t;
            }

            var sb = new StringBuilder();
            for (int i = 0; i < pairs; i++)
            {
                if (i > 0)
                    sb.Append(' ');
                sb.Append(letters[i * 2]).Append(letters[i * 2 + 1]);
            }
            return sb.ToString();
        }

        public EnigmaKey ToEnigmaKey()
        {
            return new EnigmaKey
            {
                Rotors = (string[])Rotors.Clone(),
                ThinRotor = ThinRotor,
                ThinReflector = ThinReflector,
                Reflector = ThinReflector,
                RingSettings = RingSettings,
                Plugboard = Plugboard,
            };
        }

        /// <summary>UKW for display, e.g. "b (thin)".</summary>
        public string Ukw => ThinRotor == null ? ThinReflector : ThinReflector.ToLowerInvariant() + " (thin)";

        /// <summary>
        /// Deterministic per-message rotor positions (Spruchschlüssel), left to
        /// right (thin rotor first when the machine is 4-rotor). Same message
        /// always yields the same key, so the journal and the machine agree.
        /// </summary>
        public static string PositionsForMessage(string messageId, int count)
        {
            if (count <= 0)
                return string.Empty;

            var rng = new System.Random(StableHash(messageId ?? string.Empty));
            var sb = new StringBuilder(count);
            for (int i = 0; i < count; i++)
                sb.Append((char)('A' + rng.Next(26)));
            return sb.ToString();
        }

        private static int StableHash(string s)
        {
            unchecked
            {
                int h = 17;
                for (int i = 0; i < s.Length; i++)
                    h = h * 31 + s[i];
                return h;
            }
        }
    }
}
