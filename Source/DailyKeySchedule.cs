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

        public static DailyKey ForDate(int year, int month, int day)
        {
            var rng = new System.Random(unchecked(year * 10000 + month * 100 + day));
            var key = new DailyKey { Year = year, Month = month, Day = day };

            var pool = new List<string>(RotorPool);
            key.Rotors = new string[3];
            for (int i = 0; i < 3; i++)
            {
                int idx = rng.Next(pool.Count);
                key.Rotors[i] = pool[idx];
                pool.RemoveAt(idx);
            }

            key.ThinRotor = ThinRotors[rng.Next(ThinRotors.Length)];
            key.ThinReflector = ThinReflectors[rng.Next(ThinReflectors.Length)];
            key.RingSettings = RandomLetters(rng, 4);
            key.WindowPositions = RandomLetters(rng, 4);
            key.Plugboard = BuildPlugboard(rng, 10);
            return key;
        }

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
                RingSettings = RingSettings,
                Plugboard = Plugboard,
            };
        }

        /// <summary>Walzenlage for display, e.g. "III II I  Beta".</summary>
        public string Walzenlage => string.Join(" ", Rotors) + "  " + ThinRotor;

        /// <summary>UKW for display, e.g. "b (thin)".</summary>
        public string Ukw => ThinReflector.ToLowerInvariant() + " (thin)";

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
