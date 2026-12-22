using System;
using System.IO;

namespace EnigmaMod.UI
{
    /// <summary>What the player has set on the machine, as a save keeps it. Wheels are the numbers of
    /// the rotor types from the right-hand slot to the left; 8 and 9 are the thin ones.</summary>
    internal sealed class MachineSetup
    {
        private const int WheelTypes = 10, FirstThin = 8;
        internal string Windows, Reflector, Rings, Plugs;
        internal byte[] Wheels, SpareRings;

        internal void Write(BinaryWriter writer)
        {
            writer.Write(Windows);
            writer.Write(Reflector);
            writer.Write(Rings);
            writer.Write(Plugs);
            writer.Write(Wheels);
            writer.Write(SpareRings);
        }

        /// <summary>Null when the record does not fit a machine with that many wheels.</summary>
        internal static MachineSetup Read(BinaryReader reader, int wheels, int spares)
        {
            var setup = new MachineSetup
            {
                Windows = reader.ReadString(), Reflector = reader.ReadString(),
                Rings = reader.ReadString(), Plugs = reader.ReadString()
            };
            if (setup.Windows.Length != wheels || setup.Rings.Length != wheels || setup.Plugs.Length > 29 ||
                (setup.Reflector != "B" && setup.Reflector != "C")) return null;
            foreach (char c in setup.Windows + setup.Rings) if (c < 'A' || c > 'Z') return null;
            setup.Wheels = reader.ReadBytes(wheels);
            setup.SpareRings = reader.ReadBytes(spares);
            if (setup.Wheels.Length != wheels || setup.SpareRings.Length != spares) return null;
            for (int i = 0; i < wheels; i++)
                if (setup.Wheels[i] >= WheelTypes || (i == 3) != (setup.Wheels[i] >= FirstThin) ||
                    Array.IndexOf(setup.Wheels, setup.Wheels[i], 0, i) >= 0) return null;
            foreach (byte ring in setup.SpareRings) if (ring >= 26) return null;
            return setup;
        }
    }
}
