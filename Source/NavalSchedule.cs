using System;
using System.Globalization;

namespace EnigmaMod
{
    // Values are part of the draft format.
    public enum Network : byte { Legacy, Hydra, Front, Triton, South, Medusa, Niobe, Aegir }

    internal static class NavalSchedule
    {
        // GameTime.CurrentDateTime and IMessage.Date use story ticks (CET).
        // LocalDateTime includes the boat's time-zone offset and is never used here.
        internal static DateTime Day(Network net, DateTime sent) =>
            net == Network.Legacy || sent.Hour >= 12 || sent.Date == DateTime.MinValue ? sent.Date : sent.Date.AddDays(-1);
        internal static string Name(Network net) => net == Network.Front ? "Front-U-Boote" :
            net == Network.South ? "Süd" : net.ToString();

        internal sealed class Rule
        {
            internal readonly string Area, Source;
            internal readonly Network Net;
            internal readonly int From, Wheels;
            internal Rule(string area, int from, Network net, int wheels, string source)
            { Area = area; From = from; Net = net; Wheels = wheels; Source = source; }
            internal string Print() => Area.PadRight(12) + (From == 0 ? "ab Beginn " :
                DateTime.ParseExact(From.ToString(CultureInfo.InvariantCulture), "yyyyMMdd", CultureInfo.InvariantCulture)
                .ToString("dd.MM.yyyy", CultureInfo.InvariantCulture)) + "   " + Name(Net).PadRight(15) + Wheels;
        }

        const string Home = "Heimat", North = "Norwegen", Atlantic = "Atlantik", Med = "Mittelmeer", East = "Penang", Tokyo = "Tokio";
        const string Mahon = "ellsbury.com/gne, History of Hut 8, I-II";
        const string Messages = "cryptocellar.org/bgac/m4-messages.html";
        // Effective key days. Month-only dates use the first day, including the return to Triton.
        internal static readonly Rule[] Rules ={
            new Rule(Home,0,Network.Hydra,3,Mahon),
            new Rule(Home,19441101,Network.Hydra,4,Mahon),
            new Rule(Atlantic,0,Network.Hydra,3,Mahon),
            new Rule(Atlantic,19411005,Network.Front,3,Mahon),
            new Rule(Atlantic,19420201,Network.Triton,4,Mahon),
            new Rule(North,0,Network.Hydra,3,Mahon),
            new Rule(North,19440617,Network.Niobe,3,Mahon),
            new Rule(Med,0,Network.Hydra,3,Mahon),
            new Rule(Med,19411101,Network.South,3,"Gaspari et al., Enigma M4, 2023"),
            new Rule(Med,19420101,Network.Front,3,Mahon),
            new Rule(Med,19420201,Network.Triton,4,Mahon),
            new Rule(Med,19430601,Network.Medusa,4,Messages),
            new Rule(Med,19440901,Network.Triton,4,Mahon),
            new Rule(East,19420201,Network.Triton,4,Messages),
            new Rule(Tokyo,19420201,Network.Aegir,4,Messages)
        };
        internal static int Code(DateTime d) => d.Year * 10000 + d.Month * 100 + d.Day;
        private static string Area(string dock, bool attache)
        {
            dock = (dock ?? "").Replace("Port of ", "").Replace(" Port", "").Replace(" Naval Base", "").Trim();
            return dock == "Brest" || dock == "La Rochelle" ? Atlantic :
                dock == "Bergen" || dock == "Narvik" ? North :
                dock == "La Spezia" || dock == "Salamis" || dock == "Marseille" ? Med :
                dock == "Penang" ? (attache ? Tokyo : East) : Home;
        }

        internal static Network Resolve(string dock, DateTime sent, bool attache = false)
        {
            string area = Area(dock, attache);
            int day = Code(Day(Network.Hydra, sent));
            for (int i = Rules.Length - 1; i >= 0; i--)
                if (Rules[i].Area == area && Rules[i].From <= day) return Rules[i].Net;
            return Network.Hydra;
        }
        internal static int Wheels(Network net, DateTime day)
        {
            int n = Code(day);
            for (int i = Rules.Length - 1; i >= 0; i--)
                if (Rules[i].Net == net && Rules[i].From <= n && (net != Network.Hydra || Rules[i].Area == Home))
                    return Rules[i].Wheels;
            return 3;
        }

        internal struct Channel
        {
            internal readonly string Area, Source;
            internal readonly DateTime From;
            internal readonly float KHz;
            internal Channel(string area, long from, float kHz, string source)
            {
                Area = area; KHz = kHz; Source = source;
                From = from == 0 ? DateTime.MinValue :
                    DateTime.ParseExact(from.ToString(CultureInfo.InvariantCulture), "yyyyMMddHHmm", CultureInfo.InvariantCulture);
            }
        }

        // The very-low-frequency programmes, by the waters a boat worked in and not by its key.
        // A documented wave holds until the next documented one. "?" marks what the source does not
        // state outright. See Docs/OKM-Funkunterlagen.md.
        internal static readonly Channel[] Channels = {
            // Nauen is still the yardstick in March 1941 (KTB U 105); no change is known before
            // November 1943. Kootwijk's 17850 m of February 1941 (KTB U 147) stood in for a breakdown.
            new Channel(Atlantic, 0, 23.08f, "KTB U 34, U 38, U 100: Nauen, 13000 m; from April 1941 ?"),
            new Channel(Atlantic, 194311070800, 18.5f, "KTB U 441: Basse-Lande"),
            new Channel(Atlantic, 194311250000, 21.05f, "U 505: Paris 2"),
            new Channel(Atlantic, 194402091200, 23.08f, "U 505: Nauen"),
            new Channel(Atlantic, 194402180800, 15.22f, "U 505"),
            new Channel(Atlantic, 194408140200, 16.84f, "KTB U 482: Kootwijk"),
            new Channel(Atlantic, 194408282000, 16.55f, "KTB U 482: Nauen I; frequency?"),
            // Kootwijk's 34.3 kHz for the North Sea in 1940 is above the receiver's band.
            new Channel(Home, 0, 23.08f, "?"),
            new Channel(Home, 194408041743, 23.08f, "KTB U 475: Nauen II, Ostsee"),
            new Channel(North, 0, 23.08f, "?"),
            new Channel(North, 194201040000, 16.8f, "KTB U 454: Kootwijk; frequency as in KTB U 147?"),
            new Channel(East, 0, 15.66f, "KTB U 177, U 178: Bordeaux, 1.10.1942; earlier ?"),
            new Channel(East, 194212251400, 15.22f, "KTB U 178: Paris 1"),
            new Channel(East, 194402011603, 21.05f, "U 505: Paris 2, Afrika"),
            new Channel(East, 194408282000, 16.84f, "KTB U 482: Kootwijk; frequency?"),
            new Channel(Med, 0, 16.55f, "?"),
            new Channel(Tokyo, 0, 16.55f, "?")
        };

        /// <summary>The wave, kHz, on which a boat of this flotilla port hears traffic sent then.</summary>
        internal static float Wave(string dock, DateTime sent, bool attache = false)
        {
            string area = Area(dock, attache);
            for (int i = Channels.Length - 1; i >= 0; i--)
                if (Channels[i].Area == area && Channels[i].From <= sent) return Channels[i].KHz;
            return Channels[0].KHz;
        }

        // Campaign Tauschtafelplan: 12 monthly columns, 9 (later 15) reusable cards.
        private static readonly int[] Editions = { 19400701, 19410601, 19411129, 19430301, 19440701, 19450218 };
        internal static int Card(DateTime sent)
        {
            int edition = 0;
            while (edition < Editions.Length && Code(sent) >= Editions[edition]) edition++;
            int column = (sent.Year * 12 + sent.Month - 1) % 12;
            return edition * 16 + (sent.Day - 1 + column * 5) % (edition == Editions.Length ? 15 : 9);
        }
        internal static char CardLetter(DateTime sent) => "ABCDEFGHJKLMNOP"[Card(sent) % 16];
    }
}
