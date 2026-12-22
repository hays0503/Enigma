using System;
using System.Text;

namespace EnigmaMod
{
    /// <summary>Transcript of real key presses and lamp outputs from the 3D machine.</summary>
    internal sealed class DeskRadiogram
    {
        public readonly string Id, Ciphertext, FormattedPlaintext;
        public string Positions { get; private set; }
        public EnigmaKey Key { get; private set; }
        private readonly string expected;
        public string Wire { get; private set; }
        public MorseCopy Copy { get; private set; }
        public bool Filed { get; set; }
        public DateTime ReceivedAt { get; set; }
        /// <summary>When the first part of its dispatch was sent: parts wait and are taken together.</summary>
        internal DateTime DispatchedAt { get { return dispatchedAt == default(DateTime) ? ReceivedAt : dispatchedAt; } set { dispatchedAt = value; } }
        private DateTime dispatchedAt;
        public Network Net { get; private set; }
        public DateTime KeyDay => NavalSchedule.Day(Net,ReceivedAt);
        public int PairCount => Indicator==null ? 0 : Indicator.Procedure.Length;
        public bool Compatible => Key.IsFourRotor && PairCount==3;
        private string ExpectedLamps => Compatible ? Positions.Substring(1) : Positions;
        public string RecordedMorse;
        public bool Training => Id.StartsWith("FUNKSCHULE:", StringComparison.Ordinal);
        public NavalIndicator Indicator { get; private set; }
        /// <summary>The operator's own record of the header. Survives a restarted decode.</summary>
        internal IndicatorNotes Notes { get; private set; }
        private readonly StringBuilder indicatorLamps = new StringBuilder();
        private bool indicatorComplete;
        public string IndicatorLamps => indicatorLamps.ToString();
        public bool IndicatorReady => Indicator == null || indicatorComplete;
        public bool WrongLampOnSheet { get; private set; }
        private readonly StringBuilder transcript = new StringBuilder();
        public int Count => transcript.Length;
        public bool Failed { get; private set; }
        public bool Completed { get; private set; }
        public string Transcript => transcript.ToString();
        private int ValidIndicatorCount => indicatorLamps.Length - (!IndicatorReady && WrongLampOnSheet ? 1 : 0);
        private int ValidBodyCount => Count - (IndicatorReady && WrongLampOnSheet ? 1 : 0);

        private DeskRadiogram(string id, string ciphertext, string plain, EnigmaKey key, string positions, string decoded)
        {
            Id = id; Ciphertext = ciphertext; FormattedPlaintext = plain;
            Key = key; Positions = positions; expected = decoded;
        }

        // A three-wheel dispatch still on the desk when M4 enters service keeps its
        // wire and lamps. Beta at A/A with thin b acts as the original full-width B.
        internal void UseCompatibleM4()
        {
            if(Net==Network.Legacy || Key.IsFourRotor || Indicator==null) return;
            Key=new EnigmaKey { Rotors=Key.Rotors, ThinRotor="Beta", ThinReflector="B",
                Reflector="B", RingSettings="A"+Key.RingSettings, Plugboard=Key.Plugboard };
            Positions="A"+Positions;
            Indicator=Indicator.WithBeta();
        }

        private static bool LettersOnly(string value)
        {
            if (string.IsNullOrEmpty(value)) return false;
            foreach (char c in value) if (c < 'A' || c > 'Z') return false;
            return true;
        }

        public static DeskRadiogram Create(string id, string ciphertext, string plain, string normalized,
            EnigmaKey key, string positions, string ground = null, Network net = Network.Legacy, NavalIndicator issued = null)
        {
            if (string.IsNullOrEmpty(id) || key == null || !LettersOnly(ciphertext) || !LettersOnly(positions) ||
                positions.Length != key.RotorCount || normalized == null || normalized.Length != ciphertext.Length)
                return null;
            // Compare against the source message, independently of the player's moves. A stale key
            // or legacy save mismatch must fall back to the existing journal workflow.
            string decoded = EnigmaCipherEngine.Process(ciphertext, EnigmaCipherEngine.CreateState(key, positions));
            if (!string.Equals(decoded, normalized, StringComparison.Ordinal)) return null;
            var job = new DeskRadiogram(id, ciphertext, plain, key, positions, decoded) { Net=net };
            if (ground != null)
            {
                job.Indicator = issued ?? NavalIndicator.Create(job.Training ? "FUNKSCHULE" : id, key, positions, ground);
                if (job.Indicator == null) return null;
            }
            job.Notes = new IndicatorNotes(job.Indicator, net);
            string body=Radiotelegraph.Group(ciphertext);
            string header=job.Indicator==null?null:Radiotelegraph.Group(job.Indicator.Header);
            job.Wire=header==null?body:header+" "+body+" "+header;
            job.Copy=new MorseCopy(job.Wire);
            return job;
        }

        public bool RecordAtMachine(char input, char lamp, string windowsBefore)
        {
            if (Completed || Failed) return false;
            if (!IndicatorReady)
            {
                int i = indicatorLamps.Length;
                if (i == 0 && windowsBefore != Indicator.Ground)
                { Failed = true; WrongLampOnSheet = false; return false; }
                indicatorLamps.Append(lamp);
                if (input != Indicator.Procedure[i] || lamp != ExpectedLamps[i])
                { Failed = true; WrongLampOnSheet = true; return false; }
                Notes.Mark(i);
                if (indicatorLamps.Length == Indicator.Procedure.Length)
                    indicatorComplete = true;
                return false;
            }
            if (Count == 0 && windowsBefore != Positions)
            { Failed = true; WrongLampOnSheet = false; return false; }
            return Record(input, lamp);
        }

        /// <summary>The 1-based number of the key that failed: a pair (before the
        /// message key is complete) or a text letter. 0 when nothing failed.</summary>
        public int FailedAt => !Failed ? 0 : !IndicatorReady ? ValidIndicatorCount + 1 : ValidBodyCount + 1;

        /// <summary>After a failed key: the windows the machine must show to take the
        /// next correct key, i.e. the start windows (ground for the pairs, message key
        /// for the text) stepped once per correct key. Computed, not remembered, so it
        /// also covers windows moved mid-text and a wrong start position.</summary>
        public string ResumeWindows
        {
            get
            {
                if (!Failed || Completed) return null;
                if (!IndicatorReady) return Stepped(Indicator.Ground, ValidIndicatorCount);
                return Stepped(Positions, ValidBodyCount);
            }
        }

        private string Stepped(string start, int keys)
        {
            var state = EnigmaCipherEngine.CreateState(Key, start);
            for (int i = 0; i < keys; i++) state.Step();
            return state.GetPositions();
        }

        /// <summary>Erases the wrong lamp from the sheet (body transcript or message key)
        /// without clearing <see cref="Failed"/> until windows also match
        /// <see cref="ResumeWindows"/>.</summary>
        public bool EraseWrongLamp()
        {
            if (!Failed || Completed || !WrongLampOnSheet) return false;
            if (!IndicatorReady)
            {
                if (indicatorLamps.Length == 0) return false;
                indicatorLamps.Length--;
            }
            else
            {
                if (transcript.Length == 0) return false;
                transcript.Length--;
            }
            WrongLampOnSheet = false;
            return true;
        }

        /// <summary>The operator turned the windows back to <see cref="ResumeWindows"/>:
        /// work continues once any wrong lamp on the sheet has also been erased.</summary>
        public bool TryResume(string windows)
        {
            string resume = ResumeWindows;
            if (resume == null || WrongLampOnSheet || !string.Equals(windows, resume, StringComparison.Ordinal)) return false;
            Failed = false;
            return true;
        }

        internal DeskRadiogram FreshCopy()
        {
            return new DeskRadiogram(Id, Ciphertext, FormattedPlaintext, Key, Positions, expected)
            {
                Net = Net, Indicator = Indicator, Wire = Wire, Copy = new MorseCopy(Wire), ReceivedAt = ReceivedAt, DispatchedAt = DispatchedAt,
                Notes = new IndicatorNotes(Indicator, Net)
            };
        }

        public bool Record(char input, char lamp)
        {
            if (Completed || Failed) return false;
            int i = Count;
            transcript.Append(lamp);
            Failed = input != Ciphertext[i] || lamp != expected[i];
            WrongLampOnSheet = Failed;
            Completed = !Failed && Count == Ciphertext.Length;
            return Completed;
        }

        internal bool RestoreLamps(string header, string body, bool failed)
        {
            // Keep DraftVersion 2 compatible: handle both pre-erase (wrong lamp still on sheet)
            // and post-erase (wrong lamp already erased while waiting for rotor windows) drafts.
            if (!Copy.Accepted || Indicator == null || body.Length > expected.Length || header.Length > ExpectedLamps.Length)
                return false;
            if ((header.Length > 0 && !LettersOnly(header)) || (body.Length > 0 && !LettersOnly(body)))
                return false;
            bool complete;
            bool wrongLamp = false;
            if (!failed)
            {
                if (!ExpectedLamps.StartsWith(header, StringComparison.Ordinal) ||
                    (body.Length > 0 && header != ExpectedLamps) ||
                    string.CompareOrdinal(expected, 0, body, 0, body.Length) != 0)
                    return false;
                complete = header == ExpectedLamps;
            }
            else if (body.Length > 0)
            {
                if (header != ExpectedLamps || string.CompareOrdinal(expected, 0, body, 0, body.Length - 1) != 0)
                    return false;
                complete = true;
                wrongLamp = body[body.Length - 1] != expected[body.Length - 1];
            }
            else if (header == ExpectedLamps)
            {
                complete = true;
                wrongLamp = false;
            }
            else if (header.Length > 0 && !ExpectedLamps.StartsWith(header, StringComparison.Ordinal))
            {
                if (!ExpectedLamps.StartsWith(header.Substring(0, header.Length - 1), StringComparison.Ordinal))
                    return false;
                complete = false;
                wrongLamp = true;
            }
            else
            {
                complete = false;
                wrongLamp = false;
            }
            indicatorLamps.Append(header);
            for (int i = 0; i < header.Length - (wrongLamp && !complete ? 1 : 0); i++) Notes.Mark(i);
            indicatorComplete = complete;
            transcript.Append(body);
            WrongLampOnSheet = wrongLamp;
            Completed = !failed && Count == Ciphertext.Length;
            Failed = failed;
            return true;
        }

        public void Reset(bool preserveValidIndicator = false)
        {
            transcript.Clear();
            if (!preserveValidIndicator || !IndicatorReady)
            {
                indicatorLamps.Clear();
                indicatorComplete = false;
            }
            Failed = false;
            WrongLampOnSheet = false;
            Completed = false;
        }
    }
}
