using System.Text;

namespace EnigmaMod
{
    /// <summary>
    /// Formats the machine key for the journal/radio/workspace readouts.
    /// Split out of <see cref="EnigmaCipherEngine"/> so the cipher core stays
    /// free of Unity/localization dependencies (and can be unit-tested).
    /// </summary>
    public static class EnigmaKeyDescription
    {
        public static string Get(EnigmaKey key, string positions, string dateLabel = null)
        {
            if (key == null)
                return string.Empty;

            var sb = new StringBuilder();
            sb.Append("<color=#888888><size=60%>");
            sb.Append("=== ").Append(Localization.GetKeyHeaderLabel()).Append(" ===\n");
            if (!string.IsNullOrEmpty(dateLabel))
                sb.Append(dateLabel).Append('\n');
            sb.Append(Localization.GetRotorsLabel()).Append(": ").Append(key.WalzenlageText()).Append('\n');
            sb.Append(Localization.GetReflectorLabel()).Append(": ").Append(key.UkwText()).Append('\n');
            sb.Append(Localization.GetRingLabel()).Append(": ").Append(key.RingSettings).Append('\n');
            sb.Append(Localization.GetPlugboardLabel()).Append(": ").Append(key.Plugboard).Append('\n');
            sb.Append(Localization.GetPositionsLabel()).Append(": ").Append(positions);
            sb.Append("</size></color>\n");
            return sb.ToString();
        }
    }

    internal static class EnigmaKeyDisplay
    {
        public static string WalzenlageText(this EnigmaKey key)
        {
            string rotors = string.Join(" ", key.Rotors);
            return key.IsFourRotor ? rotors + "  " + key.ThinRotor : rotors;
        }

        public static string UkwText(this EnigmaKey key)
        {
            return key.IsFourRotor
                ? key.ThinReflector.ToLowerInvariant() + " (thin)"
                : key.Reflector;
        }
    }
}
