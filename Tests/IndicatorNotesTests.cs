using System;
using EnigmaMod;
using EnigmaMod.UI;

// The operator's record of the header: Tafel ticks, group, column, network; and the
// cells of the paper form that a click has to be mapped to.
internal static class IndicatorNotesTests
{
    private static DeskRadiogram Job(string id, Network net, DateTime when)
    {
        var sent = Transmission.Read(id, when, net, "TEST", x => null);
        var job = DeskRadiogram.Create(id, sent.Ciphertext, sent.Raw, sent.Text, sent.Key, sent.Positions,
            sent.Indicator.Ground, net, sent.Indicator);
        return job;
    }

    public static void Run()
    {
        Record(Network.Triton, new DateTime(1944, 7, 25, 11, 0, 0), 4);
        Record(Network.Front, new DateTime(1941, 10, 10), 3);
        WithoutBook();
        Lamps();
        Guide();
        Cells();
        Ink();
    }

    private static void Record(Network net, DateTime when, int lamps)
    {
        string at = "notes " + net + ": ";
        var job = Job("NOTES" + net, net, when);
        var notes = job.Notes;
        string header = job.Indicator.Header, top = job.Indicator.Top;
        TestHarness.Eq(at + "pair count", job.PairCount, lamps);
        TestHarness.Eq(at + "nothing written before a lookup", notes.KeyLine + notes.ProcedureLine, "");
        TestHarness.Eq(at + "first pair wanted", notes.Next(4), 0);
        string absent = "AA";
        while (header.Substring(0, 2) == absent || header.Substring(2, 2) == absent ||
            header.Substring(4, 2) == absent || header.Substring(6, 2) == absent) absent = "A" + (char)(absent[1] + 1);
        TestHarness.Check(at + "a pair not in the header is refused", !notes.MarkCell(absent) && notes.Bits == 0);

        TestHarness.Check(at + "pairs may be found in any order", notes.MarkCell(header.Substring(4, 2)));
        TestHarness.Eq(at + "only found letters", notes.KeyGroup, "_" + top[2] + "_");
        TestHarness.Eq(at + "procedure letter of the same pair", notes.ProcedureGroup[2], job.Indicator.Procedure[2]);
        TestHarness.Eq(at + "no column from one letter", notes.Column, 0);
        TestHarness.Check(at + "no early column", !notes.ReadGroups(top[1] - 'A', (top[2] - 'A') / 7));
        notes.MarkCell(header.Substring(2, 2));
        notes.MarkCell(header.Substring(6, 2));
        TestHarness.Eq(at + "whole group", notes.KeyGroup, top.Substring(1));
        TestHarness.Eq(at + "first pair still open", notes.Next(4), 0);
        TestHarness.Check(at + "the network list says nothing without a column", !notes.ReadAllocations() && !notes.NetworkRead);
        TestHarness.Check(at + "wrong letter", !notes.ReadGroups((top[1] - 'A' + 1) % 26, (top[2] - 'A') / 7));
        TestHarness.Check(at + "wrong leaf", !notes.ReadGroups(top[1] - 'A', ((top[2] - 'A') / 7 + 1) % 4));
        TestHarness.Check(at + "right leaf", notes.ReadGroups(top[1] - 'A', (top[2] - 'A') / 7));
        TestHarness.Check(at + "noted once", !notes.ReadGroups(top[1] - 'A', (top[2] - 'A') / 7));
        TestHarness.Eq(at + "group and column", notes.KeyLine, top.Substring(1) + " > " + notes.Column.ToString("000"));
        TestHarness.Check(at + "network", notes.ReadAllocations() && !notes.ReadAllocations());
        TestHarness.Check(at + "full line", notes.KeyLine.EndsWith(" > " + NavalSchedule.Name(net)));
        TestHarness.Eq(at + "printed range agrees", Array.Find(NavalBook.Allocations,
            r => r.First <= notes.Column && notes.Column <= r.Last).Net, net);
        TestHarness.Check(at + "tick only its own network", notes.ReadNetwork(net) && !notes.ReadNetwork(Network.Hydra));

        job.Reset();
        TestHarness.Check(at + "a restarted decode keeps the pencil", notes.NetworkRead);
        var copy = job.FreshCopy();
        TestHarness.Eq(at + "a fresh copy is blank", (int)copy.Notes.Bits, 0);
        copy.Notes.Restore(notes.Bits);
        TestHarness.Eq(at + "draft round trip", copy.Notes.KeyLine + "/" + copy.Notes.ProcedureLine, notes.KeyLine + "/" + notes.ProcedureLine);
        copy.Notes.Restore(48);
        TestHarness.Check(at + "a damaged byte shows no network", !copy.Notes.NetworkRead && copy.Notes.KeyLine == "___");
    }

    private static void WithoutBook()
    {
        var south = Job("NOTESSOUTH", Network.South, new DateTime(1941, 11, 25));
        south.Notes.Mark(0);
        south.Notes.Restore(63);
        TestHarness.Check("notes South: no table, nothing to tick",
            !south.Notes.HasTable && south.Notes.Bits == 0 && !south.Notes.MarkCell(south.Indicator.Header.Substring(0, 2)) && south.Notes.Ticked == "");

        var key = DailyKey.ForDate(1941, 6, 1);
        string ciphertext = EnigmaCipherEngine.Process("FUNKTEST", EnigmaCipherEngine.CreateState(key.ToEnigmaKey(), "QWE"));
        var old = DeskRadiogram.Create("OLD", ciphertext, "FUNKTEST", "FUNKTEST", key.ToEnigmaKey(), "QWE", key.WindowPositions);
        for (int i = 0; i < 4; i++) old.Notes.Mark(i);
        TestHarness.Check("notes Legacy: table but no book", old.Notes.HasTable && !old.Notes.Named && old.Notes.Column == 0);
        TestHarness.Eq("notes Legacy: keys to press", old.Notes.ProcedureLine, old.Indicator.Procedure);
        var bare = DeskRadiogram.Create("BARE", ciphertext, "FUNKTEST", "FUNKTEST", key.ToEnigmaKey(), "QWE");
        TestHarness.Check("notes without header", !bare.Notes.HasTable && bare.Notes.Ticked == "" && bare.Notes.Next(4) == 0);
    }

    private static void Lamps()
    {
        var job = Job("NOTESLAMPS", Network.Triton, new DateTime(1944, 7, 25, 11, 0, 0));
        job.Copy.AcceptCaptured(job.Wire);
        var state = EnigmaCipherEngine.CreateState(job.Key, job.Indicator.Ground);
        string before = state.GetPositions();
        state.Step();
        char pressed = job.Indicator.Procedure[0];
        job.RecordAtMachine(pressed, state.Process(pressed), before);
        TestHarness.Check("notes: a correctly typed pair counts as found", job.Notes.Found(0) && !job.Notes.Found(1));
        before = state.GetPositions();
        state.Step();
        char wrong = job.Indicator.Procedure[1] == 'A' ? 'B' : 'A';
        job.RecordAtMachine(wrong, state.Process(wrong), before);
        TestHarness.Check("notes: a slip does not", job.Failed && !job.Notes.Found(1));
        var copy = job.FreshCopy();
        copy.Copy.AcceptCaptured(copy.Wire);
        TestHarness.Check("notes: restored lamps count the same",
            copy.RestoreLamps(job.IndicatorLamps, "", true) && copy.Notes.Found(0) && !copy.Notes.Found(1));
    }

    private static void Guide()
    {
        string previous = Localization.Language;
        try
        {
            var job = Job("NOTESGUIDE", Network.Triton, new DateTime(1944, 7, 25, 11, 0, 0));
            for (int i = 0; i < 4; i++) job.Notes.Mark(i);
            foreach (string language in new[] { "russian", "german", "english" })
            {
                Localization.Language = language;
                string done = PairGuide.TableDone(job.Indicator.Header, job.Notes);
                TestHarness.Check("notes: finished table note fits " + language, done.Split('\n').Length <= 12 &&
                    Array.TrueForAll(done.Split('\n'), line => line.Length <= 21) &&
                    done.Contains(job.Notes.KeyGroup) && done.Contains(job.Notes.ProcedureGroup));
                TestHarness.Check("notes: ticked pair names its key " + language,
                    PairGuide.AtMachine(job.Indicator.Header, 4, "", true, false, 'Q').Contains("Q ") ||
                    PairGuide.AtMachine(job.Indicator.Header, 4, "", true, false, 'Q').Contains("Q\u00a0"));
            }
        }
        finally { Localization.Language = previous; }
    }

    private static void Cells()
    {
        var key = DailyKey.ForDate(1941, 6, 1);
        foreach (int length in new[] { 1, 4, 146, 152, 153, 200 })
        {
            string text = new string('A', length);
            string wire = EnigmaCipherEngine.Process(text, EnigmaCipherEngine.CreateState(key.ToEnigmaKey(), "QWE"));
            var job = DeskRadiogram.Create("CELLS" + length, wire, text, text, key.ToEnigmaKey(), "QWE", key.WindowPositions);
            bool ok = true;
            int blank = 0;
            for (int letter = 0; letter < job.Copy.Length; letter++)
                ok &= DeskWorkflow.WireLetter(job, DeskWorkflow.PaperCell(job, letter)) == letter;
            int cells = job.Copy.Length + DeskWorkflow.PaperPad(job);
            for (int cell = 0; cell < cells; cell++) if (DeskWorkflow.WireLetter(job, cell) < 0) blank++;
            TestHarness.Check("form cells: every letter finds its cell, " + length, ok);
            TestHarness.Check("form cells: blanks and end, " + length, blank == DeskWorkflow.PaperPad(job) &&
                cells % 4 == 0 && DeskWorkflow.WireLetter(job, cells) == -1 &&
                DeskWorkflow.PaperCell(job, job.Copy.Length - 8) % 4 == 0);
        }
        var old = DeskRadiogram.Create("CELLSOLD", EnigmaCipherEngine.Process("FUNKT",
            EnigmaCipherEngine.CreateState(key.ToEnigmaKey(), "QWE")), "FUNKT", "FUNKT", key.ToEnigmaKey(), "QWE");
        TestHarness.Check("form cells: no header, no blanks", DeskWorkflow.PaperPad(old) == 0 && DeskWorkflow.WireLetter(old, 4) == 4);
    }

    private static void Ink()
    {
        var key = DailyKey.ForDate(1941, 6, 1).ToEnigmaKey();
        var job = DeskRadiogram.Create("INK", EnigmaCipherEngine.Process("FUNK",
            EnigmaCipherEngine.CreateState(key, "QWE")), "FUNK", "FUNK", key, "QWE");
        var desk = new DeskWorkflow();
        TestHarness.Check("ink: no sheet", !desk.Type('A') && !desk.Backspace() && desk.NextLampCell == -1);
        desk.Enqueue(job);
        desk.TrySelectNext(false);
        job.Copy.AcceptCaptured(job.Wire);
        desk.UpdateTransfer(job.Copy.Text, true);
        TestHarness.Check("ink: no lamps to write", desk.TransferDone && !desk.Type('A') && desk.NextLampCell == -1);
        desk.StartMachineWork();
        var state = EnigmaCipherEngine.CreateState(key, "QWE");
        string before = state.GetPositions();
        state.Step();
        desk.RecordAtMachine(job.Ciphertext[0], state.Process(job.Ciphertext[0]), before);
        TestHarness.Eq("ink: the machine writes its own lamps", desk.NextLampCell, -1);
        TestHarness.Check("ink: a rubbed-out lamp is open again", desk.Backspace() && desk.NextLampCell == 0);
        TestHarness.Check("ink: and can be written", desk.Type(job.Transcript[0]) && desk.NextLampCell == -1 && !desk.Type('A'));
    }
}
