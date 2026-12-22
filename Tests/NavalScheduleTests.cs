using System;
using System.Text;
using EnigmaMod;
internal static class NavalScheduleTests
{
    public static string Fingerprint()
    {
        var rows = new StringBuilder();
        for (DateTime day = new DateTime(1939, 1, 1); day.Year <= 1945; day = day.AddDays(1))
        {
            var k = DailyKey.ForDate(day.Year, day.Month, day.Day);
            rows.Append(string.Join("|", day.ToString("yyyyMMdd", System.Globalization.CultureInfo.InvariantCulture), string.Join(",", k.Rotors), k.ThinRotor, k.ThinReflector, k.RingSettings, k.WindowPositions, k.Plugboard)).Append('\n');
        }
        using (var sha = System.Security.Cryptography.SHA256.Create())
            return BitConverter.ToString(sha.ComputeHash(Encoding.ASCII.GetBytes(rows.ToString()))).Replace("-", "");
    }
    public static void Run()
    {
        TestHarness.Eq("Legacy 1939-1945", Fingerprint(), "549ECF9CE625BB5D6109E17599FA9D7FECA68D1BC5B67B9EDD5005B1897038D7");
        var noon = new DateTime(1942, 2, 1, 12, 0, 0);
        TestHarness.Eq("DGZ January sheet", NavalSchedule.Day(Network.Front, noon.AddTicks(-1)), new DateTime(1942, 1, 31));
        TestHarness.Eq("Legacy calendar", NavalSchedule.Day(Network.Legacy, noon.AddTicks(-1)), noon.Date);
        TestHarness.Eq("before Triton", NavalSchedule.Resolve("Port of Brest", noon.AddTicks(-1)), Network.Front);
        TestHarness.Eq("Triton", NavalSchedule.Resolve("La Rochelle Port", noon), Network.Triton);
        TestHarness.Eq("South", NavalSchedule.Resolve("La Spezia Port", new DateTime(1941, 12, 1)), Network.South);
        TestHarness.Eq("Medusa", NavalSchedule.Resolve("Salamis Naval Base", new DateTime(1943, 6, 1, 12, 0, 0)), Network.Medusa);
        TestHarness.Eq("Niobe", NavalSchedule.Resolve("Bergen Port", new DateTime(1944, 6, 17, 12, 0, 0)), Network.Niobe);
        TestHarness.Eq("Penang", NavalSchedule.Resolve("Port of Penang", noon), Network.Triton);
        TestHarness.Eq("Tokyo", NavalSchedule.Resolve("Port of Penang", noon, true), Network.Aegir);
        TestHarness.Eq("Hydra Nov 44", NavalSchedule.Wheels(Network.Hydra, new DateTime(1944, 11, 1)), 4);
        TestHarness.Eq("3-wheel north", NavalSchedule.Wheels(Network.Niobe, new DateTime(1944, 11, 1)), 3);
        TestHarness.Check("midnight card", NavalSchedule.Card(noon.Date.AddTicks(-1)) != NavalSchedule.Card(noon.Date));
        TestHarness.Eq("unchanged at noon", NavalSchedule.Card(noon.AddTicks(-1)), NavalSchedule.Card(noon));
        int checkedRows = 0;
        for (int i = 1; i <= 733; i++)
            for (int j = 0; j < NavalBook.Rows(i); j++)
                if (Column(NavalBook.Group(i, j)) == i) checkedRows++;
        TestHarness.Eq("K-Buch both directions", checkedRows, 17576);
        var a = DailyKey.ForSheet(Network.Triton, noon, true);
        var b = DailyKey.ForSheet(Network.Triton, noon.AddDays(1), true);
        TestHarness.Eq("pair wheels", string.Join("/", a.Rotors), string.Join("/", b.Rotors));
        TestHarness.Eq("pair rings", a.RingSettings, b.RingSettings);
        TestHarness.Check("daily Grund and leads", a.WindowPositions != b.WindowPositions && a.Plugboard != b.Plugboard);
        bool monthly = true;
        for (int year = 1942; year <= 1945; year++)
            for (int month = 1; month <= 12; month++)
            {
                var day = new DateTime(year, month, 1);
                a = DailyKey.ForSheet(Network.Triton, day, true);
                b = DailyKey.ForSheet(Network.Triton, day.AddDays(26), true);
                monthly &= a.ThinRotor == b.ThinRotor && a.ThinReflector == b.ThinReflector && a.RingSettings[0] == 'A'
                  && (day >= new DateTime(1943, 7, 1) || a.ThinRotor == "Beta" && a.ThinReflector == "B");
            }
        TestHarness.Check("monthly thin wheel and UKW", monthly);
        var old = DecryptionJson.Read("{\"Version\":2,\"States\":[{\"MessageId\":\"old\"}]}");
        TestHarness.Eq("v2 defaults to legacy", old.States[0].Net, Network.Legacy);
        TestHarness.SetCampaign("Naval", noon);
        TestHarness.FreshRegistry();
        foreach (var net in new[] { Network.Hydra, Network.Triton, Network.Front, Network.Niobe, Network.Medusa, Network.South, Network.Aegir })
        {
            DateTime date = net == Network.South ? new DateTime(1941, 11, 25) : net == Network.Front ? new DateTime(1941, 10, 10) :
                new DateTime(1944, 7, 25, 11, 0, 0);
            string id = "TEST" + net;
            var t = Transmission.Read(id, date, net, "TEST", x => null);
            if (net != Network.South)
            {
                string top = "", bottom = "";
                var table = NavalIndicator.DisplayCard(date);
                var h = t.Indicator.Header;
                for (int i = 0; i < 8; i += 2)
                {
                    var pair = table[(h[i] - 65) * 26 + h[i + 1] - 65];
                    top += pair[0]; bottom += pair[1];
                }
                int col = Column(top.Substring(1));
                TestHarness.Eq(net + " allocation", Array.Find(NavalBook.Allocations, x => x.First <= col && col <= x.Last).Net, net);
                TestHarness.Check(net + " procedure", Column(bottom) >= NavalBook.Procedure.First && bottom.StartsWith(t.Indicator.Procedure));
            }
            DecryptionRegistry.RememberTransmission(t);
            TestHarness.ResetRegistry();
            TestHarness.GameTime.CurrentDateTime = date.AddDays(6);
            TestHarness.Eq(net + " manual only", DecryptionRegistry.GetProgress(id), 0);
            var read = Transmission.Read(id, date.AddDays(6), Network.Legacy, "NEW", DecryptionRegistry.GetState);
            TestHarness.Check(net + " reload", t.Ciphertext == read.Ciphertext && t.Indicator.Header == read.Indicator.Header && read.Net == net && read.Sent == date && read.Text == "TEST");
            var job = DeskRadiogram.Create(id, t.Ciphertext, t.Raw, t.Text, t.Key, t.Positions, t.Ground, net, t.Indicator);
            job.ReceivedAt = date;
            if (net == Network.Front)
            {
                job.UseCompatibleM4();
                TestHarness.Check("old M3 job on M4", job.Compatible && job.Indicator.Ground == "A" + t.Ground && !t.Key.IsFourRotor);
            }
            var state = EnigmaCipherEngine.CreateState(job.Key, job.Indicator.Ground);
            foreach (char c in t.Indicator.Procedure)
            {
                string before = state.GetPositions(); state.Step(); job.RecordAtMachine(c, state.Process(c), before);
            }
            var copy = job.FreshCopy(); copy.Copy.AcceptCaptured(copy.Wire);
            TestHarness.Check(net + " resume lamps", copy.RestoreLamps(job.IndicatorLamps, "", false) && copy.IndicatorReady);
            if (net == Network.Hydra || net == Network.Niobe)
                TestHarness.Check(net + " M4 compatibility", job.Compatible && t.Positions == "A" + job.IndicatorLamps && t.Ground[0] == 'A' && t.Key.ThinRotor == "Beta" && t.Key.ThinReflector == "B");
            state = EnigmaCipherEngine.CreateState(job.Key, job.Positions);
            foreach (char c in job.Ciphertext)
            {
                string before = state.GetPositions(); state.Step(); job.RecordAtMachine(c, state.Process(c), before);
            }
            TestHarness.Check(net + " full manual transcript", job.Completed && job.Transcript == "TEST");
        }
    }
    static int Column(string g) => NavalBook.Column(g[0] - 65, g[1] - 65, g[2] - 65);
}
