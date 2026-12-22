using System;

namespace EnigmaMod
{
    /// <summary>
    /// M. Dv. naval indicator layout: two padded trigrams, four vertical bigrams,
    /// a reciprocal daily substitution, and the lower group typed at Grundstellung.
    /// Tables and allocation identifiers are generated campaign data, not archival keys.
    /// </summary>
    internal sealed class NavalIndicator
    {
        public readonly string Ground, Header, LookupCard, Procedure;
        /// <summary>Upper row before the table: filler and Schlüsselkenngruppe. Null for Süd.</summary>
        internal readonly string Top;
        private NavalIndicator(string ground, string header, string lookup, string procedure, string top)
        { Ground = ground; Header = header; LookupCard = lookup; Procedure = procedure; Top = top; }

        internal NavalIndicator WithBeta() => new NavalIndicator("A"+Ground,Header,LookupCard,Procedure,Top);

        private static uint Seed(string value)
        {
            uint x=2166136261u;
            foreach(char c in value) x=unchecked((x ^ c)*16777619u);
            return x == 0 ? 1u : x;
        }

        private static uint Next(ref uint x)
        { x ^= x<<13; x ^= x>>17; x ^= x<<5; return x; }

        private static string Pair(int i) => new string(new[] {(char)('A'+i/26),(char)('A'+i%26)});

        internal static string Transform(string top, string bottom, Func<string,string> convert)
        {
            if(top.Length!=4||bottom.Length!=4) throw new ArgumentException("Expected two padded groups");
            var result=new System.Text.StringBuilder(8);
            for(int i=0;i<4;i++) result.Append(convert(new string(new[]{top[i],bottom[i]})));
            return result.ToString();
        }

        internal static string[] BuildDisplayTable(EnigmaKey key,string ground)
        {
            var raw=BuildTable(key,ground,out _);
            return Array.ConvertAll(raw,Pair);
        }

        private static int[] BuildTable(EnigmaKey key,string ground,out int[] p)
        {
            uint day=Seed(ground+key.RingSettings+key.Plugboard+string.Join("/",key.Rotors)+key.ThinRotor);
            return Shuffle(day,out p);
        }

        private static int[] Shuffle(uint day,out int[] p)
        {
            p=new int[676]; var table=new int[p.Length];
            for(int i=0;i<p.Length;i++) p[i]=i;
            for(int i=p.Length-1;i>0;i--)
            {
                int j=(int)(Next(ref day)%(uint)(i+1));
                int t=p[i];p[i]=p[j];p[j]=t;
            }
            for(int i=0;i<p.Length;i+=2)
            {
                table[p[i]]=p[i+1];table[p[i+1]]=p[i];
            }
            return table;
        }

        internal static string[] DisplayCard(DateTime sent) =>
            Array.ConvertAll(Shuffle((uint)(0x4B425500+NavalSchedule.Card(sent)),out _),Pair);

        internal static NavalIndicator Issue(string id, Network net, DateTime sent, EnigmaKey key,
            string ground, out string positions)
        {
            var random=new Random(unchecked((int)Seed(id)));
            char filler=(char)('A'+random.Next(26));
            if(net==Network.South)
            {
                positions=DailyKey.PositionsForMessage(id,3);
                string repeated=EnigmaCipherEngine.Process(positions+positions,EnigmaCipherEngine.CreateState(key,ground));
                return new NavalIndicator(ground,repeated+filler+(char)('A'+random.Next(26)),"Süd",repeated.Substring(0,3),null);
            }
            string top=filler+NavalBook.Signal(net,random);
            string bottom=NavalBook.Procedure.Pick(random)+(char)('A'+random.Next(26));
            int count=NavalSchedule.Wheels(net,NavalSchedule.Day(net,sent));
            string procedure=bottom.Substring(0,count);
            positions=EnigmaCipherEngine.Process(procedure,EnigmaCipherEngine.CreateState(key,ground));
            if(key.IsFourRotor && count==3) positions="A"+positions;
            var table=DisplayCard(sent);
            return FromRows(ground,procedure,top,bottom,v=>table[(v[0]-'A')*26+v[1]-'A']);
        }

        public static NavalIndicator Create(string id, EnigmaKey key, string positions, string ground)
        {
            if(ground == null || ground.Length!=key.RotorCount) return null;
            foreach(char c in ground) if(c<'A'||c>'Z') return null;
            var table=BuildTable(key,ground,out int[] p);
            uint fill=Seed(id);
            string procedure=EnigmaCipherEngine.Process(positions,EnigmaCipherEngine.CreateState(key,ground));
            string top=new string(new[]{(char)('A'+Next(ref fill)%26u),(char)('A'+p[0]%26),
                    (char)('A'+p[1]%26),(char)('A'+p[2]%26)});
            string bottom=procedure.Length==4 ? procedure : procedure+(char)('A'+Next(ref fill)%26u);
            Func<string,string> Convert = v => Pair(table[(v[0]-'A')*26+v[1]-'A']);
            return FromRows(ground,procedure,top,bottom,Convert);
        }

        private static NavalIndicator FromRows(string ground,string procedure,string top,string bottom,Func<string,string> Convert)
        {
            string header=Transform(top,bottom,Convert);
            var pairs = new System.Collections.Generic.SortedDictionary<string,string>(StringComparer.Ordinal);
            for(int i=0;i<header.Length;i+=2)
            {
                string part=header.Substring(i,2);
                pairs[part]=Convert(part);
            }
            var card=new System.Text.StringBuilder();
            foreach(var e in pairs)
            {
                if(card.Length!=0) card.Append("  ");
                card.Append(e.Key).Append('=').Append(e.Value);
            }
            return new NavalIndicator(ground,header,card.ToString(),procedure,top);
        }
    }
}
