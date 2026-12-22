using System;

namespace EnigmaMod.UI
{
    // Paper navigation is independent of the message. A wrong sheet can still be stamped.
    internal struct KeyEnvelope
    {
        internal const int Cover = 7, Inner = 8, Outer = 9;
        internal const int Row = 140, NetworkTab = 160, MonthTab = 168;
        internal enum Action { Reject, Turn, Mark, Confirm }

        internal DateTime Date;
        internal Network Net;
        internal bool Confirmed;
        internal int Section { get; private set; }
        internal int Half { get; private set; }
        internal int TopDay => Half == 0 ? 15 : DateTime.DaysInMonth(Date.Year, Date.Month);
        internal int BottomDay => Half == 0 ? 1 : 16;
        internal bool DayVisible => Date.Day >= BottomDay && Date.Day <= TopDay;

        internal void ShowCover()
        {
            Section = Cover;
            Half = Date.Day > 15 ? 1 : 0;
        }

        private Action Select(DateTime date, Network net, bool pull)
        {
            bool changed = Date != date || Net != net;
            bool open = pull && Section == Cover;
            if (!changed && !open) return Action.Reject;
            bool turn = open || net != Net || date.Month != Date.Month || date.Year != Date.Year ||
                        (date.Day > 15 ? 1 : 0) != Half;
            if (open) Section = Inner;
            if (changed) Confirmed = false;
            Net = net;
            Date = date;
            Half = Date.Day > 15 ? 1 : 0;
            return turn ? Action.Turn : Action.Mark;
        }

        private Action TurnYear(int delta)
        {
            try { return Select(Date.AddYears(delta), Net, false); }
            catch (ArgumentOutOfRangeException) { return Action.Reject; }
        }

        internal Action Hit(int hit)
        {
            if (hit >= NetworkTab && hit < MonthTab)
                return Select(Date, (Network)(hit - NetworkTab), true);
            if (hit >= MonthTab && hit < MonthTab + 12)
                return Select(Date.AddMonths(hit - MonthTab + 1 - Date.Month), Net, true);
            if (hit == 136 || hit == 137) return TurnYear(hit == 136 ? -1 : 1);
            if (hit == 96) { ShowCover(); return Action.Turn; }
            if (hit == 92 || hit == 103 || hit == 93 || hit == 104)
            {
                Section = hit == 92 || hit == 103 ? Inner : Outer;
                return Action.Turn;
            }
            if (hit == 94 && Section != Cover && DayVisible)
            {
                Confirmed = true;
                return Action.Confirm;
            }
            if (Section == Cover) return Action.Reject;
            if (hit == 98 || hit == 99)
            {
                if (Half == hit - 98) return Action.Reject;
                Half = hit - 98;
                return Action.Turn;
            }
            // Printed rows run downwards from the last day of the visible half.
            if (hit >= Row && hit <= Row + TopDay - BottomDay)
                return Select(Date.AddDays(TopDay - (hit - Row) - Date.Day), Net, false);
            return Action.Reject;
        }
    }
}
