using System;
using System.IO;
using EnigmaMod;
using EnigmaMod.UI;

// The radio-room desk workflow (DeskWorkflow + DeskRadiogram): the queue, the
// cipher sheet, the machine work and the filing gate, without the 3D desk.
internal static class DeskWorkflowTests
{
    private const string Plain = "FUNKTEST";

    private static EnigmaKey Key()
    {
        return DailyKey.ForDate(1941, 6, 1).ToEnigmaKey();
    }

    private static DeskRadiogram Job(string id)
    {
        EnigmaKey key = Key();
        string positions = new string('A', key.RotorCount);
        string cipher = EnigmaCipherEngine.Process(Plain, EnigmaCipherEngine.CreateState(key, positions));
        return DeskRadiogram.Create(id, cipher, Plain, Plain, key, positions);
    }

    /// <summary>Types the ciphertext at a correctly set machine.</summary>
    private static void DecodeAtMachine(DeskRadiogram job)
    {
        var state = EnigmaCipherEngine.CreateState(job.Key, job.Positions);
        foreach (char c in job.Ciphertext)
        {
            string before = state.GetPositions();
            state.Step();
            job.RecordAtMachine(c, state.Process(c), before);
        }
    }

    public static void Run()
    {
        MachineSetting();
        SetupChecks();
        PairHints();
        Queue();
        Sheet();
        MachineAndFiling();
        RadioPattern();
        ManualReceptionWorkflow();
        CrewReceptionWorkflow();
        NavalIndicatorAndRestore();
        HandwritingCorrectionAndFiling();
        LampsPencilledOntoSheet();
        SlipTurnedBack();
        DeskCompletionInRegistry();
    }

    /// <summary>Types keys at the desk (not straight into the job), as the 3D machine does.</summary>
    private static void TypeAtDesk(DeskWorkflow desk, EnigmaKey key, string windows, string keys)
    {
        TypeAtDesk(desk, EnigmaCipherEngine.CreateState(key, windows), keys);
    }

    private static void TypeAtDesk(DeskWorkflow desk, EnigmaState state, string keys)
    {
        foreach (char c in keys)
        {
            string before = state.GetPositions();
            state.Step();
            desk.RecordAtMachine(c, state.Process(c), before);
        }
    }

    private static DeskWorkflow TransferredDesk(DeskRadiogram job)
    {
        var desk = new DeskWorkflow();
        desk.Enqueue(job);
        desk.TrySelectNext(false);
        job.Copy.AcceptCaptured(job.Wire);
        desk.UpdateTransfer(job.Copy.Text, submitted: true);
        return desk;
    }

    private static char Wrong(char expected) { return expected == 'A' ? 'B' : 'A'; }

    private static string StepRightBack(string windows)
    {
        char last = (char)('A' + (windows[windows.Length - 1] - 'A' + 25) % 26);
        return windows.Substring(0, windows.Length - 1) + last;
    }

    private static void SlipTurnedBack()
    {
        // Order A: turn the windows back FIRST, then erase the wrong letter on the sheet.
        DeskRadiogram job = Job("UNDO-A");
        var desk = TransferredDesk(job);
        desk.StartMachineWork();
        var machine = EnigmaCipherEngine.CreateState(job.Key, job.Positions);
        TypeAtDesk(desk, machine, job.Ciphertext.Substring(0, 3));
        string beforeSlip = machine.GetPositions();
        TypeAtDesk(desk, machine, Wrong(job.Ciphertext[3]).ToString());
        TestHarness.Check("undo A: slip fails with wrong lamp on sheet",
            job.Failed && job.WrongLampOnSheet && job.FailedAt == 4 && desk.PlainLength == 4);
        TestHarness.Eq("undo A: resume windows are the ones before the slip", job.ResumeWindows, beforeSlip);
        TestHarness.Check("undo A: other windows do not resume", !desk.TryResume(machine.GetPositions()) && job.Failed);
        TestHarness.Check("undo A: windows alone do not resume while wrong lamp remains",
            !desk.TryResume(beforeSlip) && job.Failed && job.WrongLampOnSheet);
        bool resumedA;
        TestHarness.Check("undo A: erasing once windows match resumes immediately",
            desk.EraseWrongLamp(beforeSlip, out resumedA) && resumedA && !job.Failed && !job.WrongLampOnSheet &&
            desk.PlainLine == job.Transcript && desk.PlainLength == 3);
        TypeAtDesk(desk, EnigmaCipherEngine.CreateState(job.Key, beforeSlip), job.Ciphertext.Substring(3));
        TestHarness.Check("undo A: radiogram completes after correction",
            job.Completed && desk.PlainMatchesTranscript && desk.ReadyToFile);
        bool extraErase;
        TestHarness.Check("undo A: nothing to resume or erase without a slip",
            !desk.TryResume(job.Positions) && !desk.EraseWrongLamp(job.Positions, out extraErase) && job.ResumeWindows == null);

        // Order B: erase the wrong letter on the sheet FIRST, then turn the windows back.
        DeskRadiogram jobB = Job("UNDO-B");
        var deskB = TransferredDesk(jobB);
        deskB.StartMachineWork();
        var machineB = EnigmaCipherEngine.CreateState(jobB.Key, jobB.Positions);
        TypeAtDesk(deskB, machineB, jobB.Ciphertext.Substring(0, 3));
        string beforeSlipB = machineB.GetPositions();
        TypeAtDesk(deskB, machineB, Wrong(jobB.Ciphertext[3]).ToString());
        string afterSlipB = machineB.GetPositions();
        bool resumedB;
        TestHarness.Check("undo B: erasing while windows off stays failed",
            deskB.EraseWrongLamp(afterSlipB, out resumedB) && !resumedB && jobB.Failed &&
            !jobB.WrongLampOnSheet && deskB.PlainLength == 3 && jobB.FailedAt == 4 && jobB.ResumeWindows == beforeSlipB);
        TestHarness.Check("undo B: second erase does not touch valid letter",
            !deskB.EraseWrongLamp(afterSlipB, out resumedB) && deskB.PlainLength == 3 && jobB.Transcript.Length == 3);
        TestHarness.Check("undo B: turning windows back now resumes",
            deskB.TryResume(beforeSlipB) && !jobB.Failed && !jobB.WrongLampOnSheet);
        TypeAtDesk(deskB, EnigmaCipherEngine.CreateState(jobB.Key, beforeSlipB), jobB.Ciphertext.Substring(3));
        TestHarness.Check("undo B: radiogram completes after correction",
            jobB.Completed && deskB.PlainMatchesTranscript && deskB.ReadyToFile);

        // Carry / double-step: turning only the rightmost rotor back one step is insufficient.
        EnigmaKey carryKey = new EnigmaKey
        {
            Reflector = "B",
            Rotors = new[] { "I", "II", "III" },
            RingSettings = "AAA",
            Plugboard = ""
        };
        string carryPos = "ADV"; // Rotor III notch V steps middle II (ADV -> AEW).
        string carryCipher = EnigmaCipherEngine.Process(Plain, EnigmaCipherEngine.CreateState(carryKey, carryPos));
        DeskRadiogram carryJob = DeskRadiogram.Create("CARRY", carryCipher, Plain, Plain, carryKey, carryPos);
        var carryDesk = TransferredDesk(carryJob);
        carryDesk.StartMachineWork();
        var carryState = EnigmaCipherEngine.CreateState(carryKey, carryPos);
        TypeAtDesk(carryDesk, carryState, Wrong(carryCipher[0]).ToString());
        string afterCarry = carryState.GetPositions();
        string onlyRight = StepRightBack(afterCarry);
        TestHarness.Check("undo carry: middle rotor actually stepped", afterCarry[1] != carryPos[1]);
        TestHarness.Check("undo carry: turning only right rotor back does not resume",
            carryDesk.EraseWrongLamp(onlyRight, out bool carryResumed) && !carryResumed &&
            carryJob.Failed && onlyRight != carryJob.ResumeWindows && !carryDesk.TryResume(onlyRight));
        TestHarness.Check("undo carry: returning exact ResumeWindows resumes",
            carryDesk.TryResume(carryPos) && !carryJob.Failed);

        // Double-step: rotor II notch E steps left I as well (AEV -> BFW).
        string dblPos = "AEV";
        string dblCipher = EnigmaCipherEngine.Process(Plain, EnigmaCipherEngine.CreateState(carryKey, dblPos));
        DeskRadiogram dblJob = DeskRadiogram.Create("DBL", dblCipher, Plain, Plain, carryKey, dblPos);
        var dblDesk = TransferredDesk(dblJob);
        dblDesk.StartMachineWork();
        var dblState = EnigmaCipherEngine.CreateState(carryKey, dblPos);
        TypeAtDesk(dblDesk, dblState, Wrong(dblCipher[0]).ToString());
        string afterDbl = dblState.GetPositions();
        TestHarness.Check("undo double-step: all three rotors stepped",
            afterDbl[0] != dblPos[0] && afterDbl[1] != dblPos[1] && afterDbl[2] != dblPos[2]);
        TestHarness.Check("undo double-step: right rotor only does not resume",
            dblDesk.EraseWrongLamp(StepRightBack(afterDbl), out bool dblResumed) && !dblResumed && dblJob.Failed);
        TestHarness.Check("undo double-step: exact ResumeWindows resumes",
            dblDesk.TryResume(dblPos) && !dblJob.Failed);

        // A wrong pair: test both orders and preserve the first valid lamp.
        EnigmaKey key = Key();
        string cipher = EnigmaCipherEngine.Process(Plain, EnigmaCipherEngine.CreateState(key, "BCD"));
        DeskRadiogram ind = DeskRadiogram.Create("UNDO-IND", cipher, Plain, Plain, key, "BCD", "XYZ");
        var pairs = TransferredDesk(ind);
        pairs.StartMachineWork();
        var ground = EnigmaCipherEngine.CreateState(key, "XYZ");
        TypeAtDesk(pairs, ground, ind.Indicator.Procedure.Substring(0, 1));
        string pairTwo = ground.GetPositions();
        TypeAtDesk(pairs, ground, Wrong(ind.Indicator.Procedure[1]).ToString());
        TestHarness.Check("undo pair: wrong pair fails with wrong lamp on sheet",
            ind.Failed && ind.WrongLampOnSheet && ind.FailedAt == 2 && ind.IndicatorLamps.Length == 2);
        TestHarness.Eq("undo pair: pair resume windows", ind.ResumeWindows, pairTwo);
        TestHarness.Check("undo pair: windows alone do not resume before erase",
            !pairs.TryResume(pairTwo) && ind.Failed);
        TestHarness.Check("undo pair: erase with matching windows resumes keeping pair 1",
            pairs.EraseWrongLamp(pairTwo, out bool pairResumed) && pairResumed &&
            !ind.Failed && !ind.WrongLampOnSheet && ind.IndicatorLamps.Length == 1);
        TypeAtDesk(pairs, EnigmaCipherEngine.CreateState(key, pairTwo), ind.Indicator.Procedure.Substring(1, 1));
        string pairThree = EnigmaCipherEngine.CreateState(key, pairTwo).GetPositions();
        {
            var s3 = EnigmaCipherEngine.CreateState(key, pairTwo);
            s3.Step();
            pairThree = s3.GetPositions();
        }
        // Wrong LAST pair (pair 3 of 3): IndicatorLamps has length 3, yet IndicatorReady MUST stay false!
        TypeAtDesk(pairs, EnigmaCipherEngine.CreateState(key, pairThree), Wrong(ind.Indicator.Procedure[2]).ToString());
        TestHarness.Check("undo last pair: length 3 yet IndicatorReady is false",
            ind.Failed && ind.WrongLampOnSheet && ind.IndicatorLamps.Length == 3 && !ind.IndicatorReady &&
            ind.FailedAt == 3 && ind.ResumeWindows == pairThree);
        TestHarness.Check("undo last pair: erase first, then windows back completes key",
            pairs.EraseWrongLamp(StepRightBack(pairThree), out bool lastResumed) && !lastResumed &&
            ind.IndicatorLamps.Length == 2 && pairs.TryResume(pairThree) && !ind.Failed);
        TypeAtDesk(pairs, EnigmaCipherEngine.CreateState(key, pairThree), ind.Indicator.Procedure.Substring(2));
        TestHarness.Check("undo pair: message key completes", ind.IndicatorReady && ind.IndicatorLamps == "BCD");

        // Off-ground start (pair 1 wrong windows): nothing written, windows alone resume.
        DeskRadiogram offGround = DeskRadiogram.Create("OFF-G", cipher, Plain, Plain, key, "BCD", "XYZ");
        var ogDesk = TransferredDesk(offGround);
        ogDesk.StartMachineWork();
        TypeAtDesk(ogDesk, key, "XYA", offGround.Indicator.Procedure.Substring(0, 1));
        TestHarness.Check("undo: off-ground start fails without wrong lamp",
            offGround.Failed && !offGround.WrongLampOnSheet && offGround.IndicatorLamps.Length == 0 &&
            offGround.FailedAt == 1 && offGround.ResumeWindows == "XYZ");
        TestHarness.Check("undo: setting ground windows resumes immediately",
            ogDesk.TryResume("XYZ") && !offGround.Failed);

        // Off-key start before the first text letter: nothing written, windows alone resume.
        TypeAtDesk(pairs, key, "BCE", ind.Ciphertext.Substring(0, 1));
        TestHarness.Check("undo: off-key start fails without a lamp",
            ind.Failed && !ind.WrongLampOnSheet && ind.Count == 0 && pairs.PlainLength == 0);
        TestHarness.Eq("undo: off-key start resumes at the message key", ind.ResumeWindows, "BCD");
        TestHarness.Check("undo: setting the key resumes", pairs.TryResume("BCD") && !ind.Failed);

        // Restart («Заново»): preserves valid message key when IndicatorReady == true.
        TypeAtDesk(pairs, key, "BCD", ind.Ciphertext.Substring(0, 2));
        pairs.StartMachineWork();
        TestHarness.Check("restart: keeps valid message key and clears text",
            ind.IndicatorReady && ind.IndicatorLamps == "BCD" && ind.Count == 0 && pairs.PlainLength == 0 &&
            !ind.Failed && pairs.Mark == "Walzen einstellen");
        TypeAtDesk(pairs, key, "BCD", ind.Ciphertext);
        TestHarness.Check("restart: body decodes right from preserved message key",
            ind.Completed && pairs.ReadyToFile);

        // Restart («Заново») when indicator is NOT complete: clears partial pairs.
        DeskRadiogram halfInd = DeskRadiogram.Create("HALF-IND", cipher, Plain, Plain, key, "BCD", "XYZ");
        var hiDesk = TransferredDesk(halfInd);
        hiDesk.StartMachineWork();
        TypeAtDesk(hiDesk, key, "XYZ", halfInd.Indicator.Procedure.Substring(0, 1));
        hiDesk.StartMachineWork();
        TestHarness.Check("restart: clears incomplete message key",
            !halfInd.IndicatorReady && halfInd.IndicatorLamps == "" && hiDesk.Mark == "Kenngruppen pruefen");

        // Windows moved mid-text: the lamp is wrong although the key was right.
        DeskRadiogram moved = Job("MOVED");
        var sheet = TransferredDesk(moved);
        sheet.StartMachineWork();
        var run = EnigmaCipherEngine.CreateState(moved.Key, moved.Positions);
        TypeAtDesk(sheet, run, moved.Ciphertext.Substring(0, 2));
        string expected = run.GetPositions();
        string off = "QQQ";
        for (char c = 'B'; ; c++)
        {
            off = new string(c, moved.Key.RotorCount);
            var probe = EnigmaCipherEngine.CreateState(moved.Key, off);
            probe.Step();
            if (off != expected && probe.Process(moved.Ciphertext[2]) != Plain[2]) break;
        }
        TypeAtDesk(sheet, moved.Key, off, moved.Ciphertext.Substring(2, 1));
        TestHarness.Check("undo: moved windows fail on the right key", moved.Failed && moved.WrongLampOnSheet && moved.FailedAt == 3);
        TestHarness.Check("undo: moved windows resume after erase and exact windows",
            moved.ResumeWindows == expected && sheet.EraseWrongLamp(expected, out bool movedResumed) &&
            movedResumed && sheet.PlainLength == 2);

        // RestoreLamps compatibility for all 4 failed states.
        string expectedBody = Plain;
        string wrongLetter = Wrong(expectedBody[1]).ToString();
        DeskRadiogram r1 = ind.FreshCopy(); r1.Copy.AcceptCaptured(r1.Wire);
        TestHarness.Check("restore: pair failed pre-erase",
            r1.RestoreLamps("BZ", "", true) && r1.Failed && !r1.IndicatorReady && r1.WrongLampOnSheet && r1.FailedAt == 2);
        DeskRadiogram r2 = ind.FreshCopy(); r2.Copy.AcceptCaptured(r2.Wire);
        TestHarness.Check("restore: pair failed post-erase",
            r2.RestoreLamps("B", "", true) && r2.Failed && !r2.IndicatorReady && !r2.WrongLampOnSheet && r2.FailedAt == 2);
        DeskRadiogram r3 = ind.FreshCopy(); r3.Copy.AcceptCaptured(r3.Wire);
        TestHarness.Check("restore: body failed pre-erase",
            r3.RestoreLamps("BCD", expectedBody.Substring(0, 1) + wrongLetter, true) &&
            r3.Failed && r3.IndicatorReady && r3.WrongLampOnSheet && r3.FailedAt == 2);
        DeskRadiogram r4 = ind.FreshCopy(); r4.Copy.AcceptCaptured(r4.Wire);
        TestHarness.Check("restore: body failed post-erase",
            r4.RestoreLamps("BCD", expectedBody.Substring(0, 2), true) &&
            r4.Failed && r4.IndicatorReady && !r4.WrongLampOnSheet && r4.FailedAt == 3);
    }

    private static void LampsPencilledOntoSheet()
    {
        DeskRadiogram job = Job("AUTO");
        var desk = TransferredDesk(job);
        desk.StartMachineWork();
        var machine = EnigmaCipherEngine.CreateState(job.Key, job.Positions);
        TypeAtDesk(desk, machine, job.Ciphertext.Substring(0, 5));
        TestHarness.Eq("auto lamps: rotor note cleared at the first text lamp", desk.Mark, "");
        TestHarness.Eq("auto lamps: each lit lamp is on the sheet at once", desk.PlainLine, job.Transcript);
        TypeAtDesk(desk, machine, job.Ciphertext.Substring(5));
        TestHarness.Check("auto lamps: decode ends with a full sheet",
            job.Completed && desk.PlainMatchesTranscript && desk.ReadyToFile && desk.CheckHandwriting());
        job.RecordedMorse = EncodeMorse(job.Wire);
        TestHarness.Check("auto lamps: filing needs no handwriting", DeskWorkflow.CanFile(job, true, desk.PlainLine));

        // A slip writes the wrong lamp too; the retry starts a clean line.
        DeskRadiogram slip = Job("SLIP");
        var sheet = TransferredDesk(slip);
        sheet.StartMachineWork();
        char wrong = slip.Ciphertext[0] == 'A' ? 'B' : 'A';
        TypeAtDesk(sheet, slip.Key, slip.Positions, wrong.ToString());
        TestHarness.Check("auto lamps: the slip's lamp is written as shown", slip.Failed && sheet.PlainLine == slip.Transcript && sheet.PlainLength == 1);
        sheet.StartMachineWork();
        TestHarness.Eq("auto lamps: retry clears the line", sheet.PlainLine, "");

        DeskRadiogram half = Job("HALF");
        var halted = TransferredDesk(half);
        halted.StartMachineWork();
        TypeAtDesk(halted, half.Key, half.Positions, half.Ciphertext.Substring(0, 3));
        halted.AbortMachineWork();
        TestHarness.Eq("auto lamps: a disturbed decode clears the line", halted.PlainLine, "");

        // The message key goes to IndicatorLamps, never onto the text line.
        EnigmaKey key = Key();
        string cipher = EnigmaCipherEngine.Process(Plain, EnigmaCipherEngine.CreateState(key, "BCD"));
        DeskRadiogram indicated = DeskRadiogram.Create("AUTO-IND", cipher, Plain, Plain, key, "BCD", "XYZ");
        var desk2 = TransferredDesk(indicated);
        desk2.StartMachineWork();
        TypeAtDesk(desk2, key, "XYZ", indicated.Indicator.Procedure);
        TestHarness.Check("auto lamps: message key is kept apart from the text",
            indicated.IndicatorReady && indicated.IndicatorLamps == "BCD" && desk2.PlainLine == "");
        TestHarness.Eq("auto lamps: indicator note cleared once the key is complete", desk2.Mark, "");
        TypeAtDesk(desk2, key, "BCD", indicated.Ciphertext.Substring(0, 4));
        TestHarness.Eq("auto lamps: body lamps follow the message key", desk2.PlainLine, indicated.Transcript);

        // Nothing is written before the radiogram was copied onto the sheet.
        DeskRadiogram early = Job("EARLY");
        var blank = new DeskWorkflow();
        blank.Enqueue(early);
        blank.TrySelectNext(false);
        early.Copy.AcceptCaptured(early.Wire);
        blank.StartMachineWork();
        TypeAtDesk(blank, early.Key, early.Positions, early.Ciphertext.Substring(0, 2));
        TestHarness.Eq("auto lamps: no line before the transfer", blank.PlainLine, "");

        // An older draft wrote fewer lamps than the machine lit: restore completes it.
        DeskRadiogram saved = Job("OLD");
        var old = TransferredDesk(saved);
        old.StartMachineWork();
        TypeAtDesk(old, saved.Key, saved.Positions, saved.Ciphertext.Substring(0, 4));
        old.Restore(saved, saved.Copy.Text, true, saved.Transcript.Substring(0, 1), true);
        TestHarness.Eq("auto lamps: an old draft's short line is completed", old.PlainLine, saved.Transcript);
        old.Restore(saved, saved.Copy.Text, true, "Q", true);
        TestHarness.Eq("auto lamps: a differing handwritten line is kept for correction", old.PlainLine, "Q");
    }

    private static void PairHints()
    {
        string previous = Localization.Language;
        try
        {
            Localization.Language = "russian";
            const string header = "JZVPPSMC";
            string first = PairGuide.AtMachine(header, 3, "", true);
            TestHarness.Check("pairs: M3 header order and first pair", first.Contains("[JZ] VP PS MC") &&
                first.Contains("Столбец J · строка Z") && first.Contains("4-ю") && first.Contains("Лампы —"));
            string second = PairGuide.AtMachine(header, 3, "F", true);
            TestHarness.Check("pairs: next pair and recorded lamp", second.Contains("JZ [VP] PS MC") &&
                second.Contains("Лампы F") && second.Contains("2/3"));
            TestHarness.Check("pairs: turn right for V", PairGuide.OnTable(header, 3, 1, 0).Contains("N–Z →"));
            TestHarness.Check("pairs: no turn required for V on second page", !PairGuide.OnTable(header, 3, 1, 1).Contains("N–Z →"));
            TestHarness.Check("pairs: turn left for M", PairGuide.OnTable(header, 4, 3, 1).Contains("← A–M"));
            TestHarness.Check("pairs: N starts second page", PairGuide.OnTable("NAJZVPPS", 4, 0, 0).Contains("N–Z →"));
            TestHarness.Check("pairs: repeated pairs retain order", PairGuide.OnTable("MMMMMMMM", 3, 2, 0).Contains("MM MM [MM] MM"));
            string fourth = PairGuide.OnForm(header, 4, "FGH", "AZBY", null);
            TestHarness.Check("pairs: M4 fourth pair, no ground reset", fourth.Contains("JZ VP PS [MC]") &&
                fourth.Contains("M4") && fourth.Contains("FGH") && !fourth.Contains("AZBY"));
            string fallback = PairGuide.OnForm(header, 3, "", "AZB", "JZ=LU");
            TestHarness.Check("pairs: printed row when booklet is missing", fallback.Contains("JZ=LU") && !fallback.Contains("таблицу"));
            string lamps = PairGuide.BeginBody("NIJI", "XYZ", "AZB");
            TestHarness.Check("pairs: set lamp windows before body", lamps.Contains("XYZ") && lamps.Contains("окнах") &&
                lamps.Contains("Кольца") && !lamps.Contains("напрямую"));
            string body = PairGuide.BeginBody("NIJI", "XYZ", "XYZ");
            TestHarness.Check("pairs: start at group three", body.Contains("Группа 3") && body.Contains("NIJI") &&
                body.Contains("напрямую"));
            foreach (string language in new[] { "russian", "german", "english" })
            {
                Localization.Language = language;
                string table = PairGuide.OnTable(header, 3, 0, 1);
                TestHarness.Check("pairs: compact pocket note " + language, table.Split('\n').Length <= 12 &&
                    Array.TrueForAll(table.Split('\n'), line => line.Length <= 21) &&
                    table.Contains("=PQ → Q") && table.Contains("Esc"));
                string names = Localization.Tr("Таблица пар", "Tauschtafel", "Pairs table");
                TestHarness.Check("pairs: table named only when it is there " + language,
                    PairGuide.AtMachine(header, 3, "", true).Contains(names) &&
                    !PairGuide.AtMachine(header, 3, "", false).Contains(names));
            }
        }
        finally { Localization.Language = previous; }
    }

    private static void SetupChecks()
    {
        var check = new DeskSetup();
        var actual = new EnigmaKey { RingSettings = "AAA", Plugboard = "DC BA" };
        var required = new EnigmaKey { RingSettings = "ZAG", Plugboard = "AB CD" };
        TestHarness.Check("M3: distinguish rings from windows", !check.Check(actual, required) &&
            check.Rotors && check.Reflector && !check.Rings && check.Plugs);
        actual.RingSettings = "ZAG";
        TestHarness.Check("M3: shuffled and reversed cables", check.Check(actual, required));
        actual.Plugboard = "AB CE";
        TestHarness.Check("same pair count, different wiring", !check.Check(actual, required) && check.Inner &&
            check.ExtraPair == "CE" && check.MissingPair == "CD");
        required.Plugboard = "AB";
        TestHarness.Check("remove one cable", !check.Check(actual, required) && check.MissingPair == null && check.ExtraPair == "CE");
        actual.Plugboard = "";
        TestHarness.Check("add one cable", !check.Check(actual, required) && check.ExtraPair == null && check.MissingPair == "AB");
        actual.Plugboard = required.Plugboard;
        required.ThinRotor = "Beta";
        TestHarness.Check("wrong model", !check.Check(actual, required) && !check.Rotors);
        actual.ThinRotor = "Gamma";
        actual.RingSettings = required.RingSettings = "AZAG";
        TestHarness.Check("M4: wrong thin rotor", !check.Check(actual, required) && !check.Rotors);
        actual.ThinRotor = required.ThinRotor;
        actual.ThinReflector = "C";
        TestHarness.Check("M4: thin reflector", !check.Check(actual, required) && !check.Reflector && check.Rotors);
        actual.ThinReflector = required.ThinReflector;
        actual.Rotors[2] = "IV";
        TestHarness.Check("M4: rotor order", !check.Check(actual, required) && !check.Rotors);
        actual.Rotors[2] = required.Rotors[2];
        TestHarness.Check("M4: complete match", check.Check(actual, required) && check.ExtraPair == null && check.MissingPair == null);
        TestHarness.Check("no key", !check.Check(null, required) && !check.Check(actual, null));
    }

    private static void Queue()
    {
        var desk = new DeskWorkflow();
        DeskRadiogram a = Job("A"), b = Job("B");
        TestHarness.Check("desk: test radiogram is valid", a != null && b != null);
        desk.Enqueue(a);
        desk.Enqueue(a); // radio and journal offer the same message
        desk.Enqueue(b);
        TestHarness.Check("desk: idle until a radiogram is selected", desk.Current == null);
        TestHarness.Check("desk: held sheet blocks the next radiogram", !desk.TrySelectNext(sheetHeld: true));
        TestHarness.Check("desk: first radiogram selected", desk.TrySelectNext(false) && desk.Current == a);
        TestHarness.Check("desk: open radiogram blocks the next", !desk.TrySelectNext(false) && desk.Current == a);
        TestHarness.Check("desk: current is reported", desk.IsCurrent("A") && !desk.IsCurrent("B"));
        a.Filed = true;
        TestHarness.Check("desk: filed radiogram frees the desk", desk.TrySelectNext(false) && desk.Current == b);
        b.Filed = true;
        TestHarness.Check("desk: duplicate offer was queued once", !desk.TrySelectNext(false) && desk.Current == b);
        desk.Clear();
        TestHarness.Check("desk: clear forgets everything", desk.Current == null && !desk.Contains("A") && !desk.TrySelectNext(false));
    }

    private static void Sheet()
    {
        var desk = new DeskWorkflow();
        DeskRadiogram job = Job("S");
        desk.Enqueue(job);
        desk.TrySelectNext(false);
        desk.Type('Q');
        TestHarness.Eq("sheet: nothing to copy before reception", desk.CipherLine, "");

        TestHarness.Check("sheet: radio copy accepted", job.Copy.AcceptCaptured(job.Wire));
        foreach (char c in job.Copy.Text.Substring(0, job.Copy.Length - 1)) desk.Type(c);
        desk.Type('Q'); // a wrong last letter
        TestHarness.Eq("sheet: wrong copy is not transferred", desk.Submit(), SheetSubmit.TransferChecked);
        TestHarness.Check("sheet: wrong copy marked", !desk.TransferDone && desk.Mark == "Funkgruppen pruefen");

        desk.Backspace();
        desk.Type(job.Copy.Text[job.Copy.Length - 1]);
        desk.Type('Z'); // beyond the wire: ignored
        TestHarness.Eq("sheet: copy limited to the wire", desk.CipherLine, job.Copy.Text);
        desk.Submit();
        TestHarness.Check("sheet: correct copy transferred", desk.TransferDone && desk.Mark == "Uebertragen");
        TestHarness.Eq("sheet: second Return asks to file", desk.Submit(), SheetSubmit.FileRequested);
        desk.Type('X');
        TestHarness.Eq("sheet: no plain letter before a lamp was lit", desk.PlainLine, "");
    }

    private static void MachineAndFiling()
    {
        var desk = new DeskWorkflow();
        DeskRadiogram job = Job("M");
        desk.Enqueue(job);
        desk.TrySelectNext(false);
        job.Copy.AcceptCaptured(job.Wire);
        foreach (char c in job.Copy.Text) desk.Type(c);
        desk.Submit();

        desk.StartMachineWork();
        TestHarness.Check("machine: work started", desk.MachineWork && desk.Mark == "Walzen einstellen");
        DecodeAtMachine(job);
        TestHarness.Check("machine: decoded at the machine", job.Completed);
        TestHarness.Check("filing: lamps not written yet", desk.ReadyToFile && !desk.PlainMatchesTranscript);
        foreach (char c in job.Transcript) desk.Type(char.ToLowerInvariant(c));
        TestHarness.Check("filing: written lamps (any case) match the decode", desk.PlainMatchesTranscript);

        desk.AbortMachineWork();
        TestHarness.Check("machine: a finished decode survives a disturbance", job.Completed && desk.MachineWork);

        var other = new DeskWorkflow();
        DeskRadiogram half = Job("H");
        other.Enqueue(half);
        other.TrySelectNext(false);
        half.Copy.AcceptCaptured(half.Wire);
        other.StartMachineWork();
        var state = EnigmaCipherEngine.CreateState(half.Key, half.Positions);
        string before = state.GetPositions();
        state.Step();
        half.RecordAtMachine(half.Ciphertext[0], state.Process(half.Ciphertext[0]), before);
        other.AbortMachineWork();
        TestHarness.Check("machine: an unfinished decode starts over", !other.MachineWork && half.Count == 0);
    }

    private static void RadioPattern()
    {
        byte[] pattern = DeskWorkflow.RadioPattern("E T");
        // E = dit (1), group gap (7), T = dah (3)
        TestHarness.Eq("radio: pattern length", pattern.Length,
            DeskWorkflow.RadioLeadInUnits + 1 + 7 + 3 + DeskWorkflow.RadioTailUnits);
        TestHarness.Check("radio: lead-in is silent", Array.IndexOf(pattern, (byte)1) == DeskWorkflow.RadioLeadInUnits);
        int t = DeskWorkflow.RadioLeadInUnits + 1 + 7;
        TestHarness.Check("radio: dah keyed for three units", pattern[t] == 1 && pattern[t + 2] == 1 && pattern[t + 3] == 0);
    }

    private static string EncodeMorse(string wire)
    {
        var parts = wire.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
        var sb = new System.Text.StringBuilder();
        for (int g = 0; g < parts.Length; g++)
        {
            if (g > 0) sb.Append(" / ");
            for (int i = 0; i < parts[g].Length; i++)
            {
                if (i > 0) sb.Append(' ');
                sb.Append(Radiotelegraph.Morse[parts[g][i] - 'A']);
            }
        }
        return sb.ToString();
    }

    private static void CrewReceptionWorkflow()
    {
        DeskRadiogram job = Job("CR");
        var rx = new ManualReception(job);
        TestHarness.Check("crew: nothing to write before the signal", !rx.CrewWriteGroup() && !rx.CrewHear(0));
        string flat = Radiotelegraph.Flatten(job.Wire);
        TestHarness.Check("crew: writes letters while the signal plays", rx.CrewHear(5) && rx.Started && !rx.Heard);
        TestHarness.Check("crew: live marks match the signal",
            rx.Index == 5 && rx.Group == 1 && rx.MarkAt(0) == Radiotelegraph.Morse[flat[4] - 'A'] && rx.MarkAt(1) == "");
        TestHarness.Check("crew: same letters are not rewritten", !rx.CrewHear(5));
        TestHarness.Check("crew: take accepted", rx.Receive(job.Wire, EncodeMorse(job.Wire)));
        int groups = 0;
        while (rx.CrewWriteGroup()) groups++;
        TestHarness.Check("crew: only unwritten groups remain after the take", groups == rx.Groups - 1);
        TestHarness.Check("crew: marks pass the Morse check", rx.Submit() && rx.Translating);
        TestHarness.Check("crew: translation completes the copy", rx.CrewTranslate() && rx.Done && job.Copy.Accepted);

        var assisted = new ManualReception(Job("AS"));
        assisted.Receive(Job("AS").Wire, EncodeMorse(Job("AS").Wire));
        string first = Radiotelegraph.Morse[Radiotelegraph.Flatten(Job("AS").Wire)[0] - 'A'];
        assisted.Add(first[0]);
        TestHarness.Check("assisted: correct prefix not flagged", !assisted.MarkWrongAt(0));
        assisted.Add(first[0] == '.' ? '-' : '.');
        assisted.Add('-'); assisted.Add('-'); assisted.Add('-');
        TestHarness.Check("assisted: wrong mark flagged", assisted.MarkWrongAt(0));
    }

    private static void ManualReceptionWorkflow()
    {
        DeskRadiogram job = Job("MR");
        var rx = new ManualReception(job);
        TestHarness.Check("reception: starts unheard", !rx.Heard && !rx.Started && !rx.Done);
        TestHarness.Check("reception: rejects empty take", !rx.Receive("", ""));

        string tones = EncodeMorse(job.Wire);
        TestHarness.Check("reception: accepts matching Morse take", rx.Receive(job.Wire, tones));
        TestHarness.Check("reception: heard after full take", rx.Heard && rx.Started && !rx.Translating);

        float[] pcm = rx.Replay(false);
        TestHarness.Check("reception: replay generates PCM", pcm != null && pcm.Length > 100);
        float[] slowPcm = rx.Replay(true);
        // Slow replay is 5 wpm against 20: four times the duration, give or take the fixed tail.
        TestHarness.Check("reception: slow replay runs at 5 wpm",
            slowPcm != null && slowPcm.Length > pcm.Length * 3.9f && slowPcm.Length < pcm.Length * 4.1f);
        TestHarness.Check("reception: ToneAt detects signal", ManualReception.ToneAt(pcm, 0) || ManualReception.ToneAt(pcm, 200));
        TestHarness.Check("reception: ToneAt silent on zero buffer", !ManualReception.ToneAt(new float[64], 0));

        // Type Morse marks with a mistake + erase recovery
        string flat = Radiotelegraph.Flatten(job.Wire);
        for (int i = 0; i < flat.Length; i++)
        {
            string code = Radiotelegraph.Morse[flat[i] - 'A'];
            foreach (char sym in code)
                TestHarness.Check("reception: add mark", rx.Add(sym));
            if (i == 0)
            {
                rx.Erase();
                TestHarness.Check("reception: restore erased mark", rx.Add(code[code.Length - 1]));
            }
            if (i + 1 < flat.Length)
                TestHarness.Check("reception: space advances cursor", rx.Add(' '));
        }

        // Round-trip draft before translation
        byte[] draftBytes;
        using (var ms = new MemoryStream())
        using (var bw = new BinaryWriter(ms))
        {
            rx.WriteDraft(bw);
            draftBytes = ms.ToArray();
        }
        var copy = job.FreshCopy();
        var restored = new ManualReception(copy);
        using (var ms = new MemoryStream(draftBytes))
        using (var br = new BinaryReader(ms))
            TestHarness.Check("reception: draft round-trip", restored.ReadDraft(br));
        TestHarness.Check("reception: restored marks submit to translation", restored.Submit() && restored.Translating);

        TestHarness.Check("reception: marks submit starts translation", rx.Submit() && rx.Translating);
        TestHarness.Check("reception: RecordedMorse captured", !string.IsNullOrEmpty(job.RecordedMorse));

        foreach (char c in flat)
            TestHarness.Check("reception: translate letter", rx.Add(c));
        TestHarness.Check("reception: translation submits copy", rx.Submit() && rx.Done && job.Copy.Accepted);
    }

    private static void NavalIndicatorAndRestore()
    {
        EnigmaKey key = Key();
        string positions = "BCD";
        string ground = "XYZ";
        string cipher = EnigmaCipherEngine.Process(Plain, EnigmaCipherEngine.CreateState(key, positions));
        DeskRadiogram job = DeskRadiogram.Create("IND", cipher, Plain, Plain, key, positions, ground);
        TestHarness.Check("indicator: job created", job != null && job.Indicator != null);
        if (job == null || job.Indicator == null) return;

        // Bigram display table must be a reciprocal involution without fixed points.
        string[] table = NavalIndicator.BuildDisplayTable(key, ground);
        TestHarness.Eq("indicator: bigram table has 676 entries", table.Length, 676);
        bool reciprocal = true;
        for (int i = 0; i < table.Length; i++)
        {
            int j = (table[i][0] - 'A') * 26 + (table[i][1] - 'A');
            int back = (table[j][0] - 'A') * 26 + (table[j][1] - 'A');
            if (j == i || back != i) { reciprocal = false; break; }
        }
        TestHarness.Check("indicator: bigram table is reciprocal", reciprocal);

        // Indicator phase requires Grundstellung then procedure letters.
        var gState = EnigmaCipherEngine.CreateState(key, ground);
        foreach (char p in job.Indicator.Procedure)
        {
            string before = gState.GetPositions();
            gState.Step();
            job.RecordAtMachine(p, gState.Process(p), before);
        }
        TestHarness.Check("indicator: indicator lamps match positions", job.IndicatorReady && job.IndicatorLamps == positions);

        // Now decode body at message key positions.
        DecodeAtMachine(job);
        TestHarness.Check("indicator: body decoded after indicator", job.Completed);

        // RestoreLamps restores indicator + body on a fresh copy.
        DeskRadiogram clone = job.FreshCopy();
        clone.Copy.AcceptCaptured(clone.Wire);
        TestHarness.Check("indicator: RestoreLamps succeeds", clone.RestoreLamps(positions, job.Transcript, false));
        TestHarness.Check("indicator: restored clone completed", clone.Completed && clone.IndicatorReady);
    }

    private static void HandwritingCorrectionAndFiling()
    {
        var desk = new DeskWorkflow();
        DeskRadiogram job = Job("HC");
        desk.Enqueue(job);
        desk.TrySelectNext(false);
        job.Copy.AcceptCaptured(job.Wire);
        desk.UpdateTransfer(job.Copy.Text, submitted: true);
        TestHarness.Check("correction: UpdateTransfer completes transfer", desk.TransferDone);

        desk.StartMachineWork();
        DecodeAtMachine(job);

        // Write a typo at index 2 and verify CheckHandwriting catches it.
        char wrong = job.Transcript[2] == 'A' ? 'B' : 'A';
        for (int i = 0; i < job.Transcript.Length; i++)
            desk.Type(i == 2 ? wrong : job.Transcript[i]);
        TestHarness.Check("correction: mismatch flagged", !desk.CheckHandwriting() && desk.Correction == 2);

        // Typing overwrites the flagged correction index.
        desk.Type(job.Transcript[2]);
        TestHarness.Check("correction: fixed typo clears mismatch", desk.CheckHandwriting() && desk.Correction == -1);
        TestHarness.Check("correction: CanFile requires RecordedMorse", !DeskWorkflow.CanFile(job, true, desk.PlainLine));
        job.RecordedMorse = EncodeMorse(job.Wire);
        TestHarness.Check("correction: CanFile passes once Morse recorded", DeskWorkflow.CanFile(job, true, desk.PlainLine));

        // Restore replaces desk job with a fresh copy cleanly.
        var fresh = job.FreshCopy();
        fresh.Copy.AcceptCaptured(fresh.Wire);
        desk.Restore(fresh, fresh.Copy.Text, true, "", false);
        TestHarness.Check("correction: Restore swaps active job", desk.Current == fresh && desk.TransferDone && !desk.MachineWork);
    }

    private static void DeskCompletionInRegistry()
    {
        TestHarness.FreshRegistry();
        TestHarness.SetCampaign("U-96", new DateTime(1941, 6, 1, 12, 0, 0));

        DeskRadiogram job = Job("DESK-1");
        job.Copy.AcceptCaptured(job.Wire);
        DecodeAtMachine(job);
        DecryptionRegistry.CompleteAtDesk(job, "01.06.1941");

        TestHarness.Check("desk-registry: marked decrypted", DecryptionRegistry.IsDecrypted("DESK-1"));
        TestHarness.Eq("desk-registry: plaintext stored", DecryptionRegistry.GetPlaintext("DESK-1"), Plain);
    }

    // The machine stays set over a save, also when no radiogram is on the desk.
    private static void MachineSetting()
    {
        Func<string, string, byte[], byte[], MachineSetup> copy = (rings, reflector, wheels, spares) =>
        {
            var stream = new System.IO.MemoryStream();
            var writer = new System.IO.BinaryWriter(stream);
            new MachineSetup { Windows = "YWDA", Rings = rings, Reflector = reflector,
                Plugs = "MP ZF SI RU DY NQ XT AL GC EV", Wheels = wheels, SpareRings = spares }.Write(writer);
            writer.Flush();
            stream.Position = 0;
            return MachineSetup.Read(new System.IO.BinaryReader(stream), 4, 10);
        };
        byte[] set = { 1, 5, 4, 8 }, box = { 0, 1, 2, 3, 4, 5, 6, 7, 8, 25 };
        var kept = copy("AJYQ", "B", set, box);
        TestHarness.Check("machine setting: kept whole", kept != null && kept.Windows == "YWDA" && kept.Rings == "AJYQ" &&
            kept.Reflector == "B" && kept.Plugs == "MP ZF SI RU DY NQ XT AL GC EV" && kept.Wheels[3] == 8 && kept.SpareRings[9] == 25);
        TestHarness.Check("machine setting: three rings do not fit an M4", copy("AJY", "B", set, box) == null);
        TestHarness.Check("machine setting: unknown reflector", copy("AJYQ", "D", set, box) == null);
        TestHarness.Check("machine setting: a wheel cannot be in two slots", copy("AJYQ", "B", new byte[] { 1, 5, 1, 8 }, box) == null);
        TestHarness.Check("machine setting: only the left slot takes a thin wheel", copy("AJYQ", "B", new byte[] { 8, 5, 4, 1 }, box) == null);
        TestHarness.Check("machine setting: cut off record", copy("AJYQ", "B", set, new byte[] { 0, 1 }) == null);
    }
}
