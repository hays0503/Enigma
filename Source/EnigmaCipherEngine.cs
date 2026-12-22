using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace EnigmaMod
{
    /// <summary>One cipher rotor (or thin rotor): wiring plus turnover notches.</summary>
    public sealed class RotorSpec
    {
        public readonly string Name;
        public readonly string Wiring;
        public readonly char[] Notches;

        public RotorSpec(string name, string wiring, params char[] notches)
        {
            Name = name;
            Wiring = wiring;
            Notches = notches ?? new char[0];
        }
    }

    /// <summary>
    /// Historical Enigma wiring. Rotors I..VIII (VI..VIII have two notches),
    /// the M4 thin rotors Beta/Gamma (no notches) and both reflector families:
    /// full-width B/C (Enigma I / M3) and thin b/c (M4).
    /// </summary>
    public static class EnigmaCatalog
    {
        public static readonly Dictionary<string, RotorSpec> Rotors = new Dictionary<string, RotorSpec>
        {
            { "I",    new RotorSpec("I",    "EKMFLGDQVZNTOWYHXUSPAIBRCJ", 'Q') },
            { "II",   new RotorSpec("II",   "AJDKSIRUXBLHWTMCQGZNPYFVOE", 'E') },
            { "III",  new RotorSpec("III",  "BDFHJLCPRTXVZNYEIWGAKMUSQO", 'V') },
            { "IV",   new RotorSpec("IV",   "ESOVPZJAYQUIRHXLNFTGKDCMWB", 'J') },
            { "V",    new RotorSpec("V",    "VZBRGITYUPSDNHLXAWMJQOFECK", 'Z') },
            { "VI",   new RotorSpec("VI",   "JPGVOUMFYQBENHZRDKASXLICTW", 'Z', 'M') },
            { "VII",  new RotorSpec("VII",  "NZJHGRCXMYSWBOUFAIVLPEKQDT", 'Z', 'M') },
            { "VIII", new RotorSpec("VIII", "FKQHTLXOCBJSPDZRAMEWNIUYGV", 'Z', 'M') },
        };

        /// <summary>M4 thin rotors (Greek wheels). They never step.</summary>
        public static readonly Dictionary<string, RotorSpec> ThinRotors = new Dictionary<string, RotorSpec>
        {
            { "Beta",  new RotorSpec("Beta",  "LEYJVCNIXWPBQMDRTAKZGFUHOS") },
            { "Gamma", new RotorSpec("Gamma", "FSOKANUERHMBTIYCWLQPZXVGJD") },
        };

        /// <summary>Full-width reflectors (Enigma I / M3).</summary>
        public static readonly Dictionary<string, string> Reflectors = new Dictionary<string, string>
        {
            { "B", "YRUHQSLDPXNGOKMIEBFZCWVJAT" },
            { "C", "FVPJIAOYEDRZXWGCTKUQSBNMHL" },
        };

        /// <summary>Thin reflectors (M4, used with Beta/Gamma).</summary>
        public static readonly Dictionary<string, string> ThinReflectors = new Dictionary<string, string>
        {
            { "B", "ENKQAUYWJICOPBLMDXZVFTHRGS" },
            { "C", "RDOBJNTKVEHMLFCWZAXGYIPSUQ" },
        };
    }

    /// <summary>
    /// A full Enigma key: rotor order (left to right), optional M4 thin rotor,
    /// the matching reflector, ring settings (left to right, thin first when
    /// present) and plugboard pairs.
    /// </summary>
    public sealed class EnigmaKey
    {
        public string[] Rotors = { "I", "II", "III" };
        public string ThinRotor;          // null => 3-rotor machine
        public string Reflector = "B";    // full-width UKW, used when ThinRotor == null
        public string ThinReflector = "B"; // thin UKW, used when ThinRotor != null
        public string RingSettings = "AAAA";
        public string Plugboard = "";

        public bool IsFourRotor => !string.IsNullOrEmpty(ThinRotor);
        public int RotorCount => IsFourRotor ? 4 : 3;
    }

    /// <summary>
    /// Stateful Enigma machine. Rotors are stored left to right; the optional
    /// thin rotor sits leftmost and never steps. Implements the correct
    /// notched stepping including the middle-rotor double-step.
    /// </summary>
    public sealed class EnigmaState
    {
        private const int AlphabetSize = 26;

        public int RotorCount;
        public int[] Positions;        // window letters, left -> right
        public int[] Rings;            // ring settings, left -> right
        public char[][] Notches;       // per rotor, empty for thin rotors
        public int[][] ForwardMaps;
        public int[][] BackwardMaps;
        public int[] ReflectorMap;
        public int[] PlugboardMap;

        /// <summary>Steps the moving rotors for the next key press (Enigma double-step).</summary>
        public void Step()
        {
            int iLeft = RotorCount - 3;
            int iMiddle = RotorCount - 2;
            int iRight = RotorCount - 1;

            if (AtNotch(iMiddle))
            {
                // Double step: the middle rotor sits on its notch, so both the
                // middle and the left rotor advance.
                Advance(iMiddle);
                Advance(iLeft);
            }
            else if (AtNotch(iRight))
            {
                Advance(iMiddle);
            }

            Advance(iRight);
        }

        private bool AtNotch(int index)
        {
            var notches = Notches[index];
            if (notches == null || notches.Length == 0)
                return false;
            int pos = Positions[index];
            for (int i = 0; i < notches.Length; i++)
            {
                if (notches[i] - 'A' == pos)
                    return true;
            }
            return false;
        }

        private void Advance(int index)
        {
            Positions[index] = (Positions[index] + 1) % AlphabetSize;
        }

        /// <summary>Encodes one letter through the current rotor positions (no stepping).</summary>
        public char Process(char c)
        {
            if (c < 'A' || c > 'Z')
                return c;

            int idx = c - 'A';
            idx = PlugboardMap[idx];

            for (int i = RotorCount - 1; i >= 0; i--)
                idx = ThroughRotor(i, idx, forward: true);

            idx = ReflectorMap[idx];

            for (int i = 0; i < RotorCount; i++)
                idx = ThroughRotor(i, idx, forward: false);

            idx = PlugboardMap[idx];
            return (char)('A' + idx);
        }

        private int ThroughRotor(int i, int signal, bool forward)
        {
            int shift = (Positions[i] - Rings[i] + AlphabetSize) % AlphabetSize;
            int[] map = forward ? ForwardMaps[i] : BackwardMaps[i];
            int value = map[(signal + shift) % AlphabetSize];
            return ((value - shift) % AlphabetSize + AlphabetSize) % AlphabetSize;
        }

        public void SetPositions(string positions)
        {
            for (int i = 0; i < RotorCount && i < positions.Length; i++)
            {
                char c = char.ToUpperInvariant(positions[i]);
                if (c >= 'A' && c <= 'Z')
                    Positions[i] = c - 'A';
            }
        }

        public string GetPositions()
        {
            var sb = new StringBuilder(RotorCount);
            for (int i = 0; i < RotorCount; i++)
                sb.Append((char)('A' + Positions[i]));
            return sb.ToString();
        }
    }

    /// <summary>Builds Enigma machines from a key and runs text through them.</summary>
    public static class EnigmaCipherEngine
    {
        private static int AlphabetIndex(char c) => c - 'A';

        private static int[] BuildForwardMap(RotorSpec rotor)
        {
            int[] map = new int[26];
            for (int i = 0; i < 26; i++)
                map[i] = AlphabetIndex(rotor.Wiring[i]);
            return map;
        }

        private static int[] BuildBackwardMap(RotorSpec rotor)
        {
            int[] map = new int[26];
            for (int i = 0; i < 26; i++)
                map[AlphabetIndex(rotor.Wiring[i])] = i;
            return map;
        }

        private static int[] BuildReflectorMap(string wiring)
        {
            int[] map = new int[26];
            for (int i = 0; i < 26; i++)
                map[i] = AlphabetIndex(wiring[i]);
            return map;
        }

        private static int[] BuildPlugboard(string pairs)
        {
            int[] map = Enumerable.Range(0, 26).ToArray();
            if (string.IsNullOrEmpty(pairs))
                return map;

            string[] parts = pairs.Split(new[] { ' ', ',', ';' }, StringSplitOptions.RemoveEmptyEntries);
            foreach (var part in parts)
            {
                string p = part.Trim().ToUpperInvariant();
                if (p.Length != 2)
                    continue;
                int a = p[0] - 'A';
                int b = p[1] - 'A';
                if (a < 0 || a > 25 || b < 0 || b > 25 || a == b)
                    continue;
                // A socket holds one cable: a pair reusing an already plugged
                // letter (e.g. "AB AC") is rejected so the board stays an involution.
                if (map[a] != a || map[b] != b)
                    continue;
                map[a] = b;
                map[b] = a;
            }
            return map;
        }

        /// <summary>
        /// Creates a machine for the given key. <paramref name="positions"/> is the
        /// window setting, left to right (thin rotor first when the key is 4-rotor);
        /// when shorter than the rotor count the remaining rotors stay at A.
        /// </summary>
        public static EnigmaState CreateState(EnigmaKey key, string positions)
        {
            if (key == null)
                throw new ArgumentNullException(nameof(key));

            var state = new EnigmaState();
            int n = key.RotorCount;
            state.RotorCount = n;

            var specs = new RotorSpec[n];
            if (key.IsFourRotor)
            {
                specs[0] = EnigmaCatalog.ThinRotors.TryGetValue(key.ThinRotor, out var thin)
                    ? thin
                    : EnigmaCatalog.ThinRotors["Beta"];
                for (int i = 0; i < 3; i++)
                    specs[i + 1] = ResolveRotor(key.Rotors, i);
            }
            else
            {
                for (int i = 0; i < 3; i++)
                    specs[i] = ResolveRotor(key.Rotors, i);
            }

            state.Positions = new int[n];
            state.Rings = new int[n];
            state.Notches = new char[n][];
            state.ForwardMaps = new int[n][];
            state.BackwardMaps = new int[n][];

            string rings = key.RingSettings ?? "";
            for (int i = 0; i < n; i++)
            {
                state.Positions[i] = 0;
                char rc = i < rings.Length ? char.ToUpperInvariant(rings[i]) : 'A';
                state.Rings[i] = (rc >= 'A' && rc <= 'Z') ? rc - 'A' : 0;
                state.Notches[i] = specs[i].Notches;
                state.ForwardMaps[i] = BuildForwardMap(specs[i]);
                state.BackwardMaps[i] = BuildBackwardMap(specs[i]);
            }

            string reflectorWiring = key.IsFourRotor
                ? (EnigmaCatalog.ThinReflectors.TryGetValue(key.ThinReflector, out var tr) ? tr : EnigmaCatalog.ThinReflectors["B"])
                : (EnigmaCatalog.Reflectors.TryGetValue(key.Reflector, out var r) ? r : EnigmaCatalog.Reflectors["B"]);
            state.ReflectorMap = BuildReflectorMap(reflectorWiring);
            state.PlugboardMap = BuildPlugboard(key.Plugboard);
            state.SetPositions(positions ?? "");
            return state;
        }

        private static RotorSpec ResolveRotor(string[] names, int index)
        {
            string name = names != null && index < names.Length ? names[index] : null;
            if (!string.IsNullOrEmpty(name) && EnigmaCatalog.Rotors.TryGetValue(name, out var spec))
                return spec;
            return EnigmaCatalog.Rotors["I"];
        }

        /// <summary>
        /// Steps and encodes each letter A-Z of <paramref name="text"/>. Any other
        /// character has no key on the machine: it is copied as is and does not
        /// step the rotors.
        /// </summary>
        public static string Process(string text, EnigmaState state)
        {
            if (string.IsNullOrEmpty(text) || state == null)
                return text;

            var sb = new StringBuilder(text.Length);
            foreach (char c in text)
            {
                if (c < 'A' || c > 'Z')
                {
                    sb.Append(c);
                    continue;
                }
                state.Step();
                sb.Append(state.Process(c));
            }
            return sb.ToString();
        }

        /// <summary>
        /// The stepping of releases before non-letters were skipped: the rotors
        /// stepped on every character and non-letters were copied as is. Used
        /// only to recognise ciphertext kept by older saves.
        /// </summary>
        internal static string ProcessLegacy(string text, EnigmaState state)
        {
            if (string.IsNullOrEmpty(text) || state == null)
                return text;

            var sb = new StringBuilder(text.Length);
            foreach (char c in text)
            {
                state.Step();
                sb.Append(state.Process(c));
            }
            return sb.ToString();
        }
    }
}
