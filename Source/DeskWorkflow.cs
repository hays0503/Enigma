using System;
using System.Collections.Generic;
using System.Text;

namespace EnigmaMod
{
    /// <summary>What a Return on the cipher sheet did.</summary>
    internal enum SheetSubmit
    {
        None,
        /// <summary>The copied groups were compared with the received wire.</summary>
        TransferChecked,
        /// <summary>The transfer was already done: the operator asks to file.</summary>
        FileRequested
    }

    /// <summary>
    /// The radio-room desk workflow without Unity (extracted from FunkraumEnigma):
    /// the queue of radiograms waiting for the desk, the one being worked, and the
    /// paper cipher sheet the operator copies it onto. The 3D desk owns input,
    /// the machine and rendering; this class owns the rules.
    ///
    /// Stages of the current radiogram: received over the radio (Copy.Accepted),
    /// copied onto the sheet and checked (<see cref="TransferDone"/>), worked at
    /// the machine (<see cref="MachineWork"/>), decoded (Current.Completed), its
    /// lamps written down and filed (Current.Filed).
    /// </summary>
    internal sealed class DeskWorkflow
    {
        internal const int LettersPerForm = 160;
        /// <summary>Silent units before the keying in the radio pattern; must equal
        /// RadioNavigation's RadioTelegramFeed.LeadInUnits (its gap window).</summary>
        internal const int RadioLeadInUnits = 72;
        /// <summary>Trailing silence, so the receiver sees the last letter end.</summary>
        internal const int RadioTailUnits = 13;
        /// <summary>The indicator header copied before the body (two 4-letter groups).</summary>
        internal const int IndicatorLetters = 8;

        private readonly Dictionary<string, DeskRadiogram> inbox = new Dictionary<string, DeskRadiogram>();
        private readonly List<DeskRadiogram> waiting = new List<DeskRadiogram>();
        private readonly StringBuilder cipherLine = new StringBuilder();
        private readonly StringBuilder plainLine = new StringBuilder();

        /// <summary>The radiogram on the desk, null when idle.</summary>
        internal DeskRadiogram Current { get; private set; }
        /// <summary>The copied groups matched the received wire.</summary>
        internal bool TransferDone { get; private set; }
        /// <summary>The machine work on <see cref="Current"/> has started (rotors
        /// and plugboard checked against its key).</summary>
        internal bool MachineWork { get; private set; }
        /// <summary>The short note on the sheet ("Uebertragen", "Klartext pruefen", ...).</summary>
        internal string Mark { get; set; }
        /// <summary>The sheet leaf being shown (a long radiogram spans several).</summary>
        internal int FormLeaf { get; set; }

        internal string CipherLine { get { return cipherLine.ToString(); } }
        internal string PlainLine { get { return plainLine.ToString(); } }
        internal int PlainLength { get { return plainLine.Length; } }

        internal bool HasOpenRadiogram { get { return Current != null && !Current.Filed; } }

        internal bool Contains(string id) { return inbox.ContainsKey(id); }

        internal bool TryGet(string id, out DeskRadiogram job) { return inbox.TryGetValue(id, out job); }

        internal bool IsCurrent(string id) { return HasOpenRadiogram && Current.Id == id; }

        /// <summary>Queues a radiogram; the radio and the journal may both offer
        /// the same one, the second offer is a no-op.</summary>
        internal void Enqueue(DeskRadiogram job)
        {
            if (job == null || inbox.ContainsKey(job.Id))
                return;
            inbox.Add(job.Id, job);
            // The journal can replay old traffic after newer live messages.
            int index = waiting.Count;
            while (index > 0 && ComesAfter(waiting[index - 1], job)) index--;
            waiting.Insert(index, job);
        }

        private static bool ComesAfter(DeskRadiogram a, DeskRadiogram b) =>
            a.DispatchedAt != b.DispatchedAt ? a.DispatchedAt > b.DispatchedAt :
            Transmission.Dispatch(a.Id) == Transmission.Dispatch(b.Id) && Transmission.Part(a.Id) > Transmission.Part(b.Id);

        internal DeskRadiogram Training => waiting.Find(item => item.Training);
        internal int Count => waiting.Count;
        internal int Index => waiting.IndexOf(Current);
        internal DeskRadiogram At(int index) => waiting[index];

        /// <summary>What the desk takes next: the latest dispatch, from its first unread part.</summary>
        internal DeskRadiogram Latest
        {
            get
            {
                if (waiting.Count == 0) return null;
                string dispatch = Transmission.Dispatch(waiting[waiting.Count - 1].Id);
                return waiting.Find(job => Transmission.Dispatch(job.Id) == dispatch);
            }
        }

        internal void RemoveFiled()
        {
            if (Current == null || !Current.Filed) return;
            inbox.Remove(Current.Id);
            waiting.Remove(Current);
            MachineWork = false;
            Mark = "Abgelegt";
        }

        /// <summary>Default FIFO order. The 3D desk also allows a date selection.</summary>
        internal bool TrySelectNext(bool sheetHeld)
        {
            if (sheetHeld || HasOpenRadiogram) return false;
            RemoveFiled();
            if (waiting.Count == 0) return false;
            Select(waiting[0]);
            return true;
        }

        internal void Select(DeskRadiogram job)
        {
            if (job == null || !inbox.ContainsKey(job.Id)) throw new ArgumentException(nameof(job));
            Current = job;
            MachineWork = false;
            TransferDone = false;
            Mark = "";
            cipherLine.Clear();
            plainLine.Clear();
            FormLeaf = 0;
            Correction = -1;
        }

        internal void UpdateTransfer(string letters, bool submitted)
        {
            cipherLine.Clear().Append(letters);
            if (submitted) Submit();
        }

        internal void Restore(DeskRadiogram job, string letters, bool done, string ink, bool active)
        {
            int index = Index;
            if (index < 0 || Current.Id != job.Id) throw new InvalidOperationException("Draft identity mismatch");
            waiting[index] = inbox[job.Id] = Current = job;
            TransferDone = false;
            UpdateTransfer(letters, done);
            if (done && !TransferDone) throw new InvalidOperationException("Incomplete translation");
            plainLine.Clear().Append(ink);
            // Drafts saved before lamps were pencilled automatically may lag the
            // machine: complete a matching prefix instead of making the operator
            // copy the rest by hand. Different ink stays for CheckHandwriting.
            if (job.Count > plainLine.Length && job.Transcript.StartsWith(plainLine.ToString(), StringComparison.Ordinal))
                plainLine.Clear().Append(job.Transcript);
            MachineWork = active;
            Correction = -1;
            if (active && !job.Failed) CheckHandwriting();
        }

        /// <summary>Forgets every radiogram (save loaded, interior left).</summary>
        internal void Clear()
        {
            Correction = -1;
            Current = null;
            inbox.Clear();
            waiting.Clear();
            MachineWork = false;
            TransferDone = false;
            cipherLine.Clear();
            plainLine.Clear();
            Mark = "";
            FormLeaf = 0;
        }

        // ---- the paper sheet ------------------------------------------------

        /// <summary>The sheet takes letters: received, not yet filed.</summary>
        internal bool SheetEditable { get { return Current != null && Current.Copy.Accepted && !Current.Filed; } }

        private StringBuilder ActiveLine { get { return TransferDone ? plainLine : cipherLine; } }
        private int ActiveMax { get { return TransferDone ? Current.Count : Current.Copy.Length; } }

        internal bool Backspace()
        {
            if (!SheetEditable || ActiveLine.Length == 0)
                return false;
            ActiveLine.Length--;
            Correction = -1;
            Mark = "";
            return true;
        }

        /// <summary>Writes one letter on the active line (wire groups before the
        /// transfer, lamp letters after it) and turns to the leaf it landed on.
        /// False when there is no cell for it.</summary>
        internal bool Type(char letter)
        {
            if (!SheetEditable)
                return false;
            char a = char.ToUpperInvariant(letter);
            StringBuilder line = ActiveLine;
            int at = TransferDone && Correction >= 0 ? Correction : line.Length;
            if (a < 'A' || a > 'Z' || at >= ActiveMax) return false;
            if (at < line.Length) line[at] = a;
            else line.Append(a);
            Correction = -1;
            Mark = "";
            int codedOffset = TransferDone && Current.Indicator != null ? IndicatorLetters : 0;
            FormLeaf = (at + codedOffset) / LettersPerForm;
            return true;
        }

        /// <summary>The lamp letter the operator writes next, or -1 when the line is up to date.</summary>
        internal int NextLampCell => !SheetEditable || !TransferDone ? -1 :
            Correction >= 0 ? Correction : plainLine.Length < Current.Count ? plainLine.Length : -1;

        // A short last body group leaves blank squares, so that the closing indicator
        // starts its own row. These are cells of the paper, not letters of the wire.
        internal static int PaperPad(DeskRadiogram job) =>
            job.Indicator == null ? 0 : (4 - job.Ciphertext.Length % 4) % 4;

        /// <summary>The paper cell a letter of the wire is written in.</summary>
        internal static int PaperCell(DeskRadiogram job, int letter) =>
            job.Indicator != null && letter >= IndicatorLetters + job.Ciphertext.Length ? letter + PaperPad(job) : letter;

        /// <summary>The letter of the wire in a paper cell, or -1 for a blank one.</summary>
        internal static int WireLetter(DeskRadiogram job, int cell)
        {
            int bodyEnd = job.Indicator == null ? int.MaxValue : IndicatorLetters + job.Ciphertext.Length;
            int letter = cell < bodyEnd ? cell : cell < bodyEnd + PaperPad(job) ? -1 : cell - PaperPad(job);
            return letter < job.Copy.Length ? letter : -1;
        }

        /// <summary>Return on the sheet: first checks the copied groups against
        /// the wire, afterwards asks to file.</summary>
        internal SheetSubmit Submit()
        {
            if (!SheetEditable)
                return SheetSubmit.None;
            if (TransferDone)
                return SheetSubmit.FileRequested;
            TransferDone = string.Equals(cipherLine.ToString(), Current.Copy.Text, StringComparison.Ordinal);
            Mark = TransferDone ? "Uebertragen" : "Funkgruppen pruefen";
            return SheetSubmit.TransferChecked;
        }

        internal int Correction { get; private set; } = -1;

        internal static int NextLamp(DeskRadiogram job, StringBuilder handwriting)
        {
            string lit = job.Transcript;
            int i = 0;
            while (i < lit.Length && i < handwriting.Length && handwriting[i] == lit[i]) i++;
            return i;
        }

        internal bool CheckHandwriting()
        {
            int at = NextLamp(Current, plainLine);
            Correction = at < Math.Min(Current.Count, plainLine.Length) ? at : -1;
            if (Correction < 0) return true;
            FormLeaf = (at + (Current.Indicator == null ? 0 : IndicatorLetters)) / LettersPerForm;
            Mark = "Klartext pruefen";
            return false;
        }

        // ---- the machine and filing ---------------------------------------------

        /// <summary>Starts (or, after a wrong setting, restarts) the machine work:
        /// the machine transcript and the lamp letters on the sheet restart together.</summary>
        internal void StartMachineWork()
        {
            if (Current == null)
                return;
            // Restarting clears the text line and any unfinished indicator attempt,
            // while keeping a message key that was already decoded cleanly.
            Current.Reset(preserveValidIndicator: true);
            plainLine.Clear();
            Correction = -1;
            FormLeaf = 0;
            Mark = Current.Indicator == null || Current.IndicatorReady ? "Walzen einstellen" : "Kenngruppen pruefen";
            MachineWork = true;
        }

        /// <summary>One key pressed at the machine during the work. Every lamp that
        /// lights for the message body is pencilled onto the sheet at once, so the
        /// operator no longer copies the lamps by hand: the sheet line always reads
        /// exactly what the machine showed, including a wrong letter after a slip.
        /// The indicator lamps (the message key) are shown on the sheet as
        /// <see cref="DeskRadiogram.IndicatorLamps"/>.</summary>
        internal void RecordAtMachine(char input, char lamp, string windowsBefore)
        {
            if (!MachineWork || Current == null || Current.Filed)
                return;
            int before = Current.Count;
            Current.RecordAtMachine(input, lamp, windowsBefore);
            // The setup notes are done once the message key is complete (or,
            // without an indicator, at the first text lamp): don't leave
            // "check indicator" on the sheet for the whole body.
            if (!Current.Failed && Current.IndicatorReady && (Mark == "Kenngruppen pruefen" || Mark == "Walzen einstellen"))
                Mark = "";
            if (!Current.IndicatorReady && Current.Failed && Current.WrongLampOnSheet)
                FormLeaf = 0;
            if (Current.Count == before || !TransferDone)
                return;
            plainLine.Clear().Append(Current.Transcript);
            Correction = -1;
            FormLeaf = (before + (Current.Indicator == null ? 0 : IndicatorLetters)) / LettersPerForm;
        }

        /// <summary>Erases the wrong lamp written on the sheet (key or body). If the
        /// windows already match <see cref="DeskRadiogram.ResumeWindows"/>, work
        /// resumes immediately.</summary>
        internal bool EraseWrongLamp(string currentWindows, out bool resumed)
        {
            resumed = false;
            if (!MachineWork || Current == null || Current.Filed || !Current.EraseWrongLamp())
                return false;
            if (TransferDone)
                plainLine.Clear().Append(Current.Transcript);
            Correction = -1;
            resumed = TryResume(currentWindows);
            return true;
        }

        /// <summary>The windows were turned by hand. After a failed key, bringing them
        /// back to <see cref="DeskRadiogram.ResumeWindows"/> resumes work once any wrong
        /// lamp on the sheet has also been erased.</summary>
        internal bool TryResume(string windows)
        {
            if (!MachineWork || Current == null || Current.Filed || !Current.TryResume(windows))
                return false;
            if (TransferDone)
                plainLine.Clear().Append(Current.Transcript);
            Correction = -1;
            Mark = "";
            return true;
        }

        /// <summary>The machine was disturbed (rotor moved, lid closed...): an
        /// unfinished decode starts over.</summary>
        internal void AbortMachineWork()
        {
            if (!MachineWork || Current == null || Current.Completed)
                return;
            MachineWork = false;
            Correction = -1;
            Current.Reset();
            plainLine.Clear();
        }

        /// <summary>The machine was set up again for a new day's key.</summary>
        internal void EndMachineWork()
        {
            MachineWork = false;
        }

        /// <summary>Filing is allowed: transferred, decoded, not filed yet.</summary>
        internal bool ReadyToFile
        {
            get { return Current != null && Current.Copy.Accepted && TransferDone && Current.Completed && !Current.Filed; }
        }

        /// <summary>The lamp letters written on the sheet are exactly the decode.</summary>
        internal bool PlainMatchesTranscript
        {
            get { return Current != null && string.Equals(plainLine.ToString(), Current.Transcript, StringComparison.Ordinal); }
        }

        internal static bool CanFile(DeskRadiogram job, bool transferred, string handwriting)
        {
            return job != null && job.Copy.Accepted && transferred && job.Completed && !job.Filed &&
                !string.IsNullOrEmpty(job.RecordedMorse) &&
                string.Equals(handwriting, job.Transcript, StringComparison.Ordinal);
        }

        // ---- radio ------------------------------------------------------------

        /// <summary>The finite Morse unit pattern (1 = key down) of
        /// <paramref name="wire"/> as offered to RadioNavigation's receiver.</summary>
        internal static byte[] RadioPattern(string wire)
        {
            int[] pulses = Radiotelegraph.Pulses(wire);
            int count = RadioLeadInUnits + RadioTailUnits;
            foreach (int t in pulses)
                count += Math.Abs(t);
            var pattern = new byte[count];
            int i = RadioLeadInUnits;
            foreach (int t in pulses)
                for (int n = 0; n < Math.Abs(t); n++)
                    pattern[i++] = (byte)(t > 0 ? 1 : 0);
            return pattern;
        }
    }
}
