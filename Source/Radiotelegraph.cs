using System;
using System.Text;
using System.Collections.Generic;

namespace EnigmaMod
{
    // International Morse timings: dit=1, dah=3, symbol gap=1, letter gap=3, group gap=7.
    internal static class Radiotelegraph
    {
        public static readonly string[] Morse = {".-", "-...", "-.-.", "-..", ".", "..-.", "--.", "....", "..",
            ".---", "-.-", ".-..", "--", "-.", "---", ".--.", "--.-", ".-.", "...", "-", "..-", "...-", ".--", "-..-", "-.--", "--.."};
        public static string Group(string s)
        {
            var r=new StringBuilder();
            for(int i=0;i<s.Length;i++){if(i!=0&&i%4==0)r.Append(' ');r.Append(s[i]);}
            return r.ToString();
        }
        public static string Flatten(string s)
        {
            var r=new StringBuilder();
            foreach(char c in s??""){if(char.IsWhiteSpace(c)) continue; char a=char.ToUpperInvariant(c);
                if(a<'A'||a>'Z') return null; r.Append(a);}
            return r.ToString();
        }
        public static int[] Pulses(string formatted)
        {
            var result=new List<int>(); bool letter=false, group=false;
            foreach(char c in formatted??"")
            {
                if(char.IsWhiteSpace(c)){if(letter)group=true;continue;}
                if(c<'A'||c>'Z')throw new ArgumentException("Morse wire must be A-Z and spaces");
                if(letter)result.Add(group?-7:-3);
                string p=Morse[c-'A'];
                for(int i=0;i<p.Length;i++){if(i>0)result.Add(-1);result.Add(p[i]=='.'?1:3);}
                letter=true;group=false;
            }
            return result.ToArray();
        }
        public static float[] Pcm(string formatted,int hz=12000,int wpm=20)
        {
            if(hz<4000||wpm<5||wpm>45)throw new ArgumentOutOfRangeException();
            var seq=Pulses(formatted);
            int unit=hz*6/(5*wpm),count=0;
            foreach(int n in seq)count=checked(count+Math.Abs(n)*unit);
            if(count==0||count>hz*720)throw new ArgumentOutOfRangeException("formatted","Transmission too long");
            var pcm=new float[count+unit*7];
            int offset=0, edge=Math.Max(1,hz/250);
            foreach(int n in seq)
            {
                int len=Math.Abs(n)*unit;
                if(n>0)for(int i=0;i<len;i++)
                {
                    double fade=Math.Min(1,Math.Min(i,len-1-i)/(double)edge);
                    pcm[offset+i]=(float)(.38*fade*Math.Sin(2*Math.PI*700*i/hz));
                }
                offset+=len;
            }
            return pcm;
        }
    }
    internal sealed class MorseCopy
    {
        private readonly string expected;
        private readonly StringBuilder paper=new StringBuilder();
        public bool Tuned {get;private set;}
        public bool Accepted {get;private set;}
        public string Text=>paper.ToString();
        public int Length=>expected.Length;
        public MorseCopy(string wire) {expected=Radiotelegraph.Flatten(wire); if(string.IsNullOrEmpty(expected))throw new ArgumentException("wire");}
        public bool AcceptCaptured(string fromRadio)
        {
            string decoded=Radiotelegraph.Flatten(fromRadio);
            if(Accepted)return string.Equals(Text,decoded,StringComparison.Ordinal);
            if(!string.Equals(expected,decoded,StringComparison.Ordinal))return false;
            paper.Clear();paper.Append(decoded);Tuned=true;Accepted=true;
            return true;
        }
        public void Tune() {Tuned=true;}
        public bool Write(string letters)
        {
            if(!Tuned||Accepted)return false;
            string s=Radiotelegraph.Flatten(letters);
            if(string.IsNullOrEmpty(s)||paper.Length+s.Length>expected.Length)return false;
            paper.Append(s);return true;
        }
        public void Backspace(){if(!Accepted&&paper.Length>0)paper.Length--;}
        public bool Submit()
        {
            if(Tuned&&string.Equals(expected,Text,StringComparison.Ordinal))Accepted=true;
            return Accepted;
        }
    }
}
