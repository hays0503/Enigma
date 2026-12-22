using System;
using EnigmaMod;
using EnigmaMod.UI;

internal static class KeyEnvelopeTests
{
    static KeyEnvelope At(int year, int month, int day, Network net = Network.Hydra)
    {
        var e = new KeyEnvelope { Date = new DateTime(year, month, day), Net = net };
        e.ShowCover();
        return e;
    }

    static int RowOf(KeyEnvelope e, int day) => KeyEnvelope.Row + e.TopDay - day;

    public static void Run()
    {
        // Pulling a sheet out of the envelope with the tab of its own network.
        var e = At(1942, 2, 20, Network.Triton);
        TestHarness.Eq("envelope cover ignores rows", e.Hit(KeyEnvelope.Row), KeyEnvelope.Action.Reject);
        TestHarness.Eq("envelope same tab opens", e.Hit(KeyEnvelope.NetworkTab + (int)Network.Triton), KeyEnvelope.Action.Turn);
        TestHarness.Eq("envelope opens inner", e.Section, KeyEnvelope.Inner);
        TestHarness.Eq("envelope same tab again", e.Hit(KeyEnvelope.NetworkTab + (int)Network.Triton), KeyEnvelope.Action.Reject);
        TestHarness.Eq("envelope same month", e.Hit(KeyEnvelope.MonthTab + 1), KeyEnvelope.Action.Reject);
        TestHarness.Check("envelope half of day", e.Half == 1 && e.TopDay == 28 && e.BottomDay == 16 && e.DayVisible);

        // Every printed row selects its own day, in every half of a leap and an ordinary year.
        bool rows = true, outside = true;
        for (int year = 1943; year <= 1944; year++)
            for (int month = 1; month <= 12; month++)
                for (int half = 0; half < 2; half++)
                {
                    int first = half == 0 ? 1 : 16, last = half == 0 ? 15 : DateTime.DaysInMonth(year, month);
                    for (int day = first; day <= last; day++)
                    {
                        var s = At(year, month, day == first ? last : first);
                        s.Hit(92);
                        s.Confirmed = true;
                        rows &= s.Hit(RowOf(s, day)) == KeyEnvelope.Action.Mark && !s.Confirmed &&
                                s.Date == new DateTime(year, month, day) && s.Half == half;
                        outside &= s.Hit(KeyEnvelope.Row + last - first + 1) == KeyEnvelope.Action.Reject;
                    }
                }
        TestHarness.Check("envelope rows match days", rows);
        TestHarness.Check("envelope no row past the sheet", outside);

        // Turning to the other half keeps the date but disables the stamp.
        e = At(1943, 1, 31);
        e.Hit(93);
        e.Confirmed = true;
        TestHarness.Eq("envelope back edge", e.Hit(99), KeyEnvelope.Action.Reject);
        TestHarness.Eq("envelope corner", e.Hit(98), KeyEnvelope.Action.Turn);
        TestHarness.Check("envelope corner keeps date", e.Date.Day == 31 && e.Confirmed && !e.DayVisible);
        TestHarness.Eq("envelope stamp hidden day", e.Hit(94), KeyEnvelope.Action.Reject);
        TestHarness.Eq("envelope front edge", e.Hit(98), KeyEnvelope.Action.Reject);
        TestHarness.Eq("envelope inner keeps half", e.Hit(92), KeyEnvelope.Action.Turn);
        TestHarness.Eq("envelope section half", e.Half, 0);
        e.Hit(99);

        // Month lengths and leap years clamp the day.
        TestHarness.Eq("envelope February", e.Hit(KeyEnvelope.MonthTab + 1), KeyEnvelope.Action.Turn);
        TestHarness.Check("envelope February clamp", e.Date == new DateTime(1943, 2, 28) && !e.Confirmed);
        e = At(1944, 2, 29);
        e.Hit(92);
        TestHarness.Eq("envelope next year", e.Hit(137), KeyEnvelope.Action.Turn);
        TestHarness.Eq("envelope leap clamp", e.Date, new DateTime(1945, 2, 28));
        e.Hit(136);
        TestHarness.Eq("envelope previous year", e.Date.Year, 1944);
        e.Hit(KeyEnvelope.MonthTab + 11);
        TestHarness.Eq("envelope December keeps year", e.Date, new DateTime(1944, 12, 28));

        // Stamping, then any other sheet needs a new stamp.
        TestHarness.Check("envelope stamp", e.Hit(94) == KeyEnvelope.Action.Confirm && e.Confirmed);
        TestHarness.Check("envelope network resets stamp",
            e.Hit(KeyEnvelope.NetworkTab + (int)Network.Niobe) == KeyEnvelope.Action.Turn && !e.Confirmed && e.Net == Network.Niobe);

        // The calendar ends quietly, and a closed envelope cannot be stamped.
        TestHarness.Eq("envelope first year", At(1, 1, 1).Hit(136), KeyEnvelope.Action.Reject);
        TestHarness.Eq("envelope last year", At(9999, 1, 1).Hit(137), KeyEnvelope.Action.Reject);
        TestHarness.Eq("envelope cover takes no stamp", At(1941, 5, 14).Hit(94), KeyEnvelope.Action.Reject);
        e.Hit(92);
        TestHarness.Eq("envelope cover returns", e.Hit(96), KeyEnvelope.Action.Turn);
        TestHarness.Eq("envelope cover section", e.Section, KeyEnvelope.Cover);
    }
}
