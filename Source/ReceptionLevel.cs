namespace EnigmaMod
{
    /// <summary>Who copies the Morse at the radio desk.</summary>
    internal enum ReceptionLevel
    {
        /// <summary>A crew radio operator copies the signal; the player works the Enigma.</summary>
        Crew = 0,
        /// <summary>The player keys the Morse with a table and immediate error marks.</summary>
        Assisted = 1,
        /// <summary>The player copies by ear without help.</summary>
        Operator = 2,
    }
}
