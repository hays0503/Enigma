using System;

namespace EnigmaMod.UI
{
    // The daily assembly is independent of the windows, which move during typing.
    internal sealed class DeskSetup
    {
        internal bool Rotors { get; private set; }
        internal bool Reflector { get; private set; }
        internal bool Rings { get; private set; }
        internal bool Plugs { get; private set; }
        internal bool Inner => Rotors && Reflector && Rings;
        internal int PairCount { get; private set; }
        internal string ExtraPair { get; private set; }
        internal string MissingPair { get; private set; }
        private string lastActual, lastRequired;

        internal bool Check(EnigmaKey actual, EnigmaKey required)
        {
            if (actual == null || required == null)
            {
                Rotors = Reflector = Rings = Plugs = false;
                PairCount = 0;
                ExtraPair = MissingPair = lastActual = lastRequired = null;
                return false;
            }
            Rotors = actual.IsFourRotor == required.IsFourRotor && actual.ThinRotor == required.ThinRotor;
            for (int i = 0; i < 3; i++) Rotors &= actual.Rotors[i] == required.Rotors[i];
            Reflector = actual.Reflector == required.Reflector && actual.ThinReflector == required.ThinReflector;
            Rings = actual.RingSettings == required.RingSettings;

            // The guide repaints every frame. Only sort the cables when either layout changes.
            string a = actual.Plugboard ?? "", b = required.Plugboard ?? "";
            if (lastActual != a || lastRequired != b)
            {
                lastActual = a;
                lastRequired = b;
                a = CanonicalLeads(a);
                b = CanonicalLeads(b);
                PairCount = (a.Length + 1) / 3; // Canonical form: "AB CD ...".
                Plugs = a == b;
                ExtraPair = Plugs ? null : FirstDifference(a, b);
                MissingPair = Plugs ? null : FirstDifference(b, a);
            }
            return Inner && Plugs;
        }

        private static string FirstDifference(string pairs, string other)
        {
            foreach (string pair in pairs.Split(' '))
                if (pair.Length == 2 && other.IndexOf(pair, StringComparison.Ordinal) < 0) return pair;
            return null;
        }

        internal static string CanonicalLeads(string value)
        {
            string[] pairs=(value??"").Split((char[])null,StringSplitOptions.RemoveEmptyEntries);
            for(int i=0;i<pairs.Length;i++)
                if(pairs[i].Length==2 && pairs[i][0]>pairs[i][1])
                    pairs[i]=new string(new[]{pairs[i][1],pairs[i][0]});
            Array.Sort(pairs,StringComparer.Ordinal);
            return string.Join(" ",pairs);
        }
    }
}
