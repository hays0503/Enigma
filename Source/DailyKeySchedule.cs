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
            return key;
        }

        internal EnigmaKey KeyForStoredCiphertext(string savedPlaintext, string messageId, string ciphertext, out string positions)
        {
            var current = ToEnigmaKey();
            positions = PositionsForMessage(messageId, current.RotorCount);

            // Before the transition was modelled, both releases used four rotors for all dates.
            var date = new DateTime(Year, Month, Day);
            var original = BuildLegacyKey(date);
            var legacy = original.ToEnigmaKey();
            if (current.IsFourRotor && OrdersEqual(current.Rotors, legacy.Rotors))
                return current;
            if (MatchesCiphertext(current, positions, savedPlaintext, ciphertext))
                return current;

            string legacyPositions = PositionsForMessage(messageId, legacy.RotorCount);
            if (!current.IsFourRotor)
            {
                original.Rotors = PickMonthOrder(date, original.Rotors);
                var previous = original.ToEnigmaKey();
                if (!OrdersEqual(previous.Rotors, legacy.Rotors) &&
                    MatchesCiphertext(previous, legacyPositions, savedPlaintext, ciphertext))
                {
                    positions = legacyPositions;
                    return previous;
                }
            }

            if (MatchesCiphertext(legacy, legacyPositions, savedPlaintext, ciphertext))
            {
                positions = legacyPositions;
                return legacy;
            }
            return current;
        }

        private static bool OrdersEqual(string[] a, string[] b) =>
            a[0] == b[0] && a[1] == b[1] && a[2] == b[2];

        private static bool MatchesCiphertext(EnigmaKey key, string positions, string plaintext, string ciphertext) =>
            string.Equals(EnigmaCipherEngine.Process(plaintext, EnigmaCipherEngine.CreateState(key, positions)),
                ciphertext, StringComparison.Ordinal);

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

        /// <summary>Walzenlage for display, e.g. "III II I  Beta".</summary>
        public string Walzenlage => string.Join(" ", Rotors) + (ThinRotor == null ? string.Empty : "  " + ThinRotor);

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
