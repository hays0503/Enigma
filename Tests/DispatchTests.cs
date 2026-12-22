using System;
using System.Text;
using EnigmaMod;

// A new dispatch: the navy's wording, full four-letter groups, parts of at most 80 groups.
internal static class DispatchTests
{
    private const string Id = "BdU|637000000000000000";
    private static readonly DateTime Sent = new DateTime(1944, 7, 25, 14, 27, 0);

    public static void Run()
    {
        string language = Localization.Language;
        try
        {
            Wording();
            FinalStop();
            LastGroup();
            Localization.Language = "english";
            Headings();
            Parts();
            PartOrder();
            KeyDay();
            OldTraffic();
        }
        finally { Localization.Language = language; }
    }

    private static void Wording()
    {
        Localization.Language = "german";
        TestHarness.Eq("navy digits", MessagePreprocessor.PreprocessNaval("1500 5"), "EINSFUNFNULNULYYFUNF");
        TestHarness.Eq("the staff before BdU", MessagePreprocessor.UnitName("FdU / B. d. U."), "FDUUU / BDUUU");
        TestHarness.Eq("navy boat, command, degrees", MessagePreprocessor.PreprocessNaval("U-96 an BdU. Kurs 310° Planquadrat AK"),
            "UUUNEUNSECHSANBDUUUXKURSDREIEINSNULGRADQUAK");
        TestHarness.Eq("navy U-Boote are no number", MessagePreprocessor.PreprocessNaval("U-Boote"), "UYYBOOTE");
        TestHarness.Eq("names stand out", MessagePreprocessor.PreprocessNaval("Dampfer \"Falcon\" „Köln“"), "DAMPFERJFALCONJJKOELNJ");
        TestHarness.Eq("names inside quotes", MessagePreprocessor.PreprocessNaval("\"B.d.U. Bitte\" „U 96“"),
            "JBDUUUBITTEJJUUUNEUNSECHSJ");
        TestHarness.Eq("navy question mark, CH kept", MessagePreprocessor.PreprocessNaval("Nacht?"), "NACHTUD");
        TestHarness.Eq("navy abbreviations", MessagePreprocessor.PreprocessNaval("Quadrat, Großquadrat 2 Seemeilen Quadratmeter"),
            "QUYGRQUZWOSMQUADRATMETER");
        TestHarness.Eq("kept rules stay", MessagePreprocessor.PreprocessForWire("Nacht? 15"), "NAQTFRAGEEINZFUENF");
        Localization.Language = "russian";
        TestHarness.Eq("russian quotation marks", MessagePreprocessor.PreprocessNaval("«Кёльн»"), "JKYOLNJ");
        TestHarness.Eq("russian unchanged", MessagePreprocessor.PreprocessNaval("Лодка. 5"), MessagePreprocessor.PreprocessForWire("Лодка. 5"));
        TestHarness.Eq("russian slash and degree", MessagePreprocessor.PreprocessNaval("м/с 270°"), "MDROBSDVASEMNULGRAD");
        Localization.Language = "english";
        TestHarness.Eq("english slash and degree", MessagePreprocessor.PreprocessNaval("m/s 270°"), "MSLANTSTWOSEVENZERODEGREES");
        TestHarness.Eq("english unchanged", MessagePreprocessor.PreprocessNaval("Square? 100"), MessagePreprocessor.PreprocessForWire("Square? 100"));
    }

    private static Transmission Read(string raw, DateTime sent, Network net = Network.Triton) =>
        Transmission.Read(Id, sent, net, raw, x => null);

    private static void FinalStop()
    {
        Localization.Language = "german";
        TestHarness.Check("no full stop at the end", Read("Kurs West. Warten.", Sent).Text.StartsWith("KURSWESTXWARTEN") &&
            Read("Kurs West. Warten.", Sent).Text.IndexOf("WARTENX") < 0);
        TestHarness.Eq("tags are not sent", Read("<b>Kurs</b> <I >West.</i> <color=#fff>Warten</color>.</i>", Sent).Text,
            Read("Kurs West. Warten.", Sent).Text);
        TestHarness.Eq("tags are not shown", Read("<i>AM</i> 5 < 6", Sent).Raw, "AM 5 < 6");
    }

    private static Transmission Read(string raw, Heading heading, DateTime sent, string id = Id) =>
        Transmission.Read(id, sent, Network.Triton, raw, x => null, heading);

    private static void Headings()
    {
        bool ssd = false, cover = false, vvv = false, von = false, varied = false, tail = true, urgentFirst = true, signed = true, same = true, whole = true;
        int length = 0;
        for (int n = 0; n < 60; n++)
        {
            string id = "BdU|" + (637000000000000000 + n * 600000000L);
            string order = Read("Hello", new Heading { Urgent = true, To = "U-96", From = "BdU" }, Sent, id).Text;
            ssd |= order.StartsWith("SSD");
            cover |= order.StartsWith("BINE") || order.StartsWith("WESPE") || order.StartsWith("MUCKE");
            urgentFirst &= order.StartsWith("SSD") || order.StartsWith("BINE") || order.StartsWith("WESPE") || order.StartsWith("MUCKE");
            vvv |= order.Contains("UUUNINESIXVVVBDUUUHELLO");
            von |= order.Contains("UUUNINESIXVONVONBDUUUHELLO");
            signed &= Read("Hello", new Heading { From = "BdU" }, Sent, id).Text.StartsWith("HELLOBDUUU");
            string report = Read("Hello", new Heading { Routine = true, From = "BdU" }, Sent, id).Text;
            tail &= report.StartsWith("HELLO") && report.IndexOf("BDUUU") < 0 && report.Substring(5, 2) == report.Substring(7, 2) &&
                report.Substring(7, 2) == report.Substring(9, 2) && report.Length > 16;
            varied |= length != 0 && length != report.Length;
            length = report.Length;
            same &= report == Read("Hello", new Heading { Routine = true, From = "BdU" }, Sent, id).Text;
            // The closing never pushes the last part over the limit and never loses a word.
            string raw = Long(20 + n), joined = "";
            for (var t = Read(raw, new Heading { Routine = true }, Sent, id); t != null; t = t.Next)
            {
                joined += t.Raw;
                whole &= t.Text.Length <= Transmission.PartLetters;
            }
            whole &= joined == raw;
        }
        TestHarness.Check("urgent: SSD or a cover word", ssd && cover && urgentFirst);
        TestHarness.Check("addressee VVV or VON VON sender", vvv && von);
        TestHarness.Check("without an addressee only a signature at the end", signed);
        TestHarness.Check("routine report is lengthened, not signed", tail && varied && same);
        TestHarness.Check("lengthening stays within the parts", whole);
    }

    private static void PartOrder()
    {
        foreach (var at in new[] { new DateTime(1944, 7, 25, 11, 45, 0), new DateTime(1944, 7, 25, 23, 35, 0), new DateTime(1944, 7, 25, 23, 58, 0) })
        {
            var desk = new DeskWorkflow();
            var first = Read(Long(160), at);
            string order = "", expected = "";
            bool rising = true;
            for (var t = first; t != null; t = t.Next)
            {
                rising &= t.Next == null || t.Next.Sent >= t.Sent;
                expected += Transmission.Part(t.Id);
                desk.Enqueue(Job(t, at));
            }
            for (int i = 0; i < desk.Count; i++) order += Transmission.Part(desk.At(i).Id);
            TestHarness.Check("parts in order from " + at.ToString("HH:mm"), rising && expected.Length > 3 && order == expected);
        }
        var queue = new DeskWorkflow();
        for (var t = Read(Long(100), Sent); t != null; t = t.Next) queue.Enqueue(Job(t, Sent));
        var later = Transmission.Read("U 47|9", Sent.AddMinutes(5), Network.Triton, "Hello", x => null);
        queue.Enqueue(Job(later, later.Sent));
        TestHarness.Eq("a later dispatch comes after all parts", queue.Latest.Id, "U 47|9");
        TestHarness.Eq("part of an id with a slash", Transmission.Part("A/2|77"), 1);
    }

    private static void LastGroup()
    {
        bool full = true, consonants = true;
        for (int n = 1; n < 9; n++)
        {
            string raw = new string('A', n);
            var t = Read(raw, Sent);
            full &= t.Text.Length % 4 == 0 && t.Text.StartsWith(raw) && t.Text.Length - n < 4 && t.Text == Read(raw, Sent).Text;
            foreach (char c in t.Text.Substring(n)) consonants &= "AEIOUXYQKJ".IndexOf(c) < 0;
        }
        TestHarness.Check("last group is filled, the same every time", full);
        TestHarness.Check("fillers are plain consonants", consonants);
        TestHarness.Eq("legacy text is not filled", Read("AAAAA", Sent, Network.Legacy).Text, "AAAAA");
    }

    private static string Long(int words)
    {
        var text = new StringBuilder("Convoy sighted.");
        for (int i = 0; i < words; i++) text.Append(i % 7 == 0 ? "\n" : " ").Append("steamer").Append((char)('a' + i % 26));
        return text.ToString();
    }

    private static void Parts()
    {
        string raw = Long(100);
        var first = Read(raw, Sent);
        TestHarness.Eq("short dispatch is whole", Read("Hello", Sent).Next, null);
        string joined = "", opening = "";
        bool sizes = true, words = true, keys = true;
        int count = 0;
        for (var t = first; t != null; t = t.Next)
        {
            count++;
            joined += t.Raw;
            sizes &= t.Text.Length <= Transmission.PartLetters && t.Text.Length % 4 == 0;
            words &= t.Text.StartsWith(opening) && (t.Next == null || t.Text.Contains("FORT") && t.Text.LastIndexOf("FORT") >= t.Text.Length - 7);
            opening = "FORT" + MessagePreprocessor.PreprocessNaval(t.Sent.ToString("HHmm"));
            keys &= t.Id == Transmission.PartId(Id, count) && Transmission.Dispatch(t.Id) == Id &&
                (t.Next == null || t.Indicator.Header != t.Next.Indicator.Header);
        }
        TestHarness.Eq("long dispatch parts", count, 3);
        TestHarness.Check("parts within 80 groups", sizes);
        TestHarness.Check("parts joined by FORT and the time group", words);
        TestHarness.Check("every part has its own key", keys);
        TestHarness.Eq("no text lost", joined, raw);
        TestHarness.Check("one endless word still ends", Read(new string('A', 900), Sent).Next != null);

        TestHarness.SetCampaign("Dispatch", Sent);
        TestHarness.FreshRegistry();
        DecryptionRegistry.RememberTransmission(first);
        TestHarness.ResetRegistry();
        var again = Transmission.Read(Id, DateTime.MinValue, Network.Legacy, "other", DecryptionRegistry.GetState);
        bool same = true;
        for (var t = first; t != null; t = t.Next, again = again.Next)
            same &= again != null && again.Id == t.Id && again.Ciphertext == t.Ciphertext && again.Sent == t.Sent &&
                again.Indicator.Header == t.Indicator.Header && again.Raw == t.Raw;
        TestHarness.Check("parts reload", same && again == null);

        var desk = new DeskWorkflow();
        for (var t = first; t != null; t = t.Next) desk.Enqueue(Job(t));
        TestHarness.Eq("desk starts with part 1", desk.Latest.Id, Id);
        for (var t = first; t != null; t = t.Next)
        {
            TestHarness.Check("dispatch unread before " + t.Id, !DecryptionRegistry.IsDecrypted(Id));
            var job = desk.Latest;
            TestHarness.Eq("next part", job.Id, t.Id);
            desk.Select(job);
            File(job);
            desk.RemoveFiled();
        }
        TestHarness.Check("dispatch read after the last part", DecryptionRegistry.IsDecrypted(Id));
        TestHarness.Eq("journal shows the whole text", DecryptionRegistry.GetPlaintext(Id), raw);
        TestHarness.Eq("every part has its form in the log", DecryptionRegistry.DeskNotebook().Count, 3);
        TestHarness.Eq("nothing left", desk.Latest, null);
    }

    private static DeskRadiogram Job(Transmission t, DateTime dispatched = default(DateTime))
    {
        var job = DeskRadiogram.Create(t.Id, t.Ciphertext, t.Raw, t.Text, t.Key, t.Positions, t.Ground, t.Net, t.Indicator);
        job.ReceivedAt = t.Sent;
        job.DispatchedAt = dispatched;
        return job;
    }

    private static void File(DeskRadiogram job)
    {
        job.Copy.AcceptCaptured(job.Wire);
        var state = EnigmaCipherEngine.CreateState(job.Key, job.Indicator.Ground);
        foreach (char c in job.Indicator.Procedure)
        {
            string before = state.GetPositions();
            state.Step();
            job.RecordAtMachine(c, state.Process(c), before);
        }
        state = EnigmaCipherEngine.CreateState(job.Key, job.Positions);
        foreach (char c in job.Ciphertext)
        {
            string before = state.GetPositions();
            state.Step();
            job.RecordAtMachine(c, state.Process(c), before);
        }
        DecryptionRegistry.CompleteAtDesk(job);
        job.Filed = true;
    }

    private static void KeyDay()
    {
        bool same = true;
        foreach (var at in new[] { new DateTime(1944, 7, 25, 11, 55, 0), new DateTime(1944, 7, 25, 23, 55, 0) })
            for (var t = Read(Long(100), at); t != null; t = t.Next)
                same &= t.Sent.Date == at.Date && NavalSchedule.Day(t.Net, t.Sent) == NavalSchedule.Day(t.Net, at);
        TestHarness.Check("parts stay in one key day", same);

        const string brest = "Port of Brest";
        TestHarness.Eq("Atlantic wave 1939", NavalSchedule.Wave(brest, new DateTime(1939, 9, 1)), 23.08f);
        TestHarness.Eq("Atlantic wave 1942", NavalSchedule.Wave(brest, new DateTime(1942, 6, 1)), 23.08f);
        TestHarness.Eq("Arctic wave 1942", NavalSchedule.Wave("Port of Narvik", new DateTime(1942, 6, 1)), 16.8f);
        TestHarness.Eq("Marseille is a Mediterranean port", NavalSchedule.Resolve("Port of Marseille", new DateTime(1943, 7, 1)), Network.Medusa);
        TestHarness.Eq("wave 09.02.1944 11:00", NavalSchedule.Wave(brest, new DateTime(1944, 2, 9, 11, 0, 0)), 21.05f);
        TestHarness.Eq("wave 09.02.1944 12:00", NavalSchedule.Wave(brest, new DateTime(1944, 2, 9, 12, 0, 0)), 23.08f);
        TestHarness.Eq("wave 18.02.1944 08:00", NavalSchedule.Wave(brest, new DateTime(1944, 2, 18, 8, 0, 0)), 15.22f);
        TestHarness.Eq("Mediterranean wave", NavalSchedule.Wave("La Spezia Port", new DateTime(1944, 2, 18, 8, 0, 0)), 16.55f);
        TestHarness.Eq("Penang wave", NavalSchedule.Wave("Port of Penang", new DateTime(1943, 6, 1)), 15.22f);
        TestHarness.Eq("Tokyo wave", NavalSchedule.Wave("Port of Penang", new DateTime(1943, 6, 1), true), 16.55f);
        bool tunable = true, rising = true;
        for (int i = 0; i < NavalSchedule.Channels.Length; i++)
        {
            var c = NavalSchedule.Channels[i];
            tunable &= c.KHz >= 15f && c.KHz <= 33f;
            rising &= i == 0 || NavalSchedule.Channels[i - 1].Area != c.Area || NavalSchedule.Channels[i - 1].From < c.From;
        }
        TestHarness.Check("waves within the receiver's band, in order", tunable && rising);
    }

    // Traffic an earlier release stored whole keeps its text, also over 80 groups.
    private static void OldTraffic()
    {
        TestHarness.SetCampaign("DispatchOld", Sent);
        TestHarness.FreshRegistry();
        string wire = new string('E', 401);
        var old = new DecryptionState { MessageId = Id, Net = Network.Triton, SentTicks = Sent.Ticks, Plaintext = "old", WireText = wire };
        var t = Transmission.Read(Id, Sent, Network.Triton, "new", x => x == Id ? old : null);
        TestHarness.Check("old traffic stays whole", t.Next == null && t.Text == wire && t.Ciphertext.Length == 401);
    }
}
