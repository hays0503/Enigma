using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace EnigmaMod
{
    [Serializable]
    public class DecryptionState
    {
        public string MessageId;
        public Network Net;
        public long SentTicks;
        public string WireText;
        public bool AwaitingOperator => Net!=Network.Legacy && !IsDecrypted;
        public long StartTick;
        public int TotalChars;
        public bool IsDecrypted;
        public string Ciphertext;
        public string Plaintext, DeskWire, DeskCopy, DeskModel, DeskInk, DeskDate, DeskKey, DeskMorse;
        public long DeskReceivedUtc;
        public int RevealedCount;
        public float SpeedMultiplier = 1f;
    }

    [Serializable]
    public class DecryptionSaveData
    {
        /// <summary>Save format version. 1 = legacy (CampaignId only, no States array).</summary>
        public int Version = 1;
        public string CampaignId;
        public List<DecryptionState> States;
    }

    // Рукописный JSON для DecryptionSaveData: JsonUtility в рантайм-сборке мода
    // молча выбрасывает List<DecryptionState> (файл выходил 47 байт — только CampaignId),
    // при этом List<string> в EnigmaConfig сериализуется нормально.
    internal static class DecryptionJson
    {
        /// <summary>Version written by <see cref="Write"/>.</summary>
        public const int SaveVersion = 3;

        public static string Write(DecryptionSaveData data)
        {
            var sb = new StringBuilder(4096);
            sb.Append("{\n    \"Version\": ").Append(SaveVersion.ToString(CultureInfo.InvariantCulture));
            sb.Append(",\n    \"CampaignId\": ");
            AppendEscaped(sb, data == null ? null : data.CampaignId);
            sb.Append(",\n    \"States\": [");
            bool first = true;
            if (data != null && data.States != null)
            {
                foreach (var st in data.States)
                {
                    if (st == null) continue;
                    if (!first) sb.Append(',');
                    first = false;
                    sb.Append("\n        {\"MessageId\": ");
                    AppendEscaped(sb, st.MessageId);
                    sb.Append(", \"Network\": "); AppendEscaped(sb,st.Net.ToString());
                    sb.Append(", \"SentTicks\": ").Append(st.SentTicks.ToString(CultureInfo.InvariantCulture));
                    sb.Append(", \"WireText\": "); AppendEscaped(sb,st.WireText);
                    sb.Append(", \"StartTick\": ").Append(st.StartTick.ToString(CultureInfo.InvariantCulture));
                    sb.Append(", \"TotalChars\": ").Append(st.TotalChars.ToString(CultureInfo.InvariantCulture));
                    sb.Append(", \"IsDecrypted\": ").Append(st.IsDecrypted ? "true" : "false");
                    sb.Append(", \"Ciphertext\": ");
                    AppendEscaped(sb, st.Ciphertext);
                    sb.Append(", \"Plaintext\": ");
                    AppendEscaped(sb, st.Plaintext);
                    sb.Append(", \"DeskWire\": "); AppendEscaped(sb,st.DeskWire);
                    sb.Append(", \"DeskCopy\": "); AppendEscaped(sb,st.DeskCopy);
                    sb.Append(", \"DeskMorse\": "); AppendEscaped(sb,st.DeskMorse);
                    sb.Append(", \"DeskModel\": "); AppendEscaped(sb,st.DeskModel);
                    sb.Append(", \"DeskInk\": "); AppendEscaped(sb,st.DeskInk);
                    sb.Append(", \"DeskDate\": "); AppendEscaped(sb,st.DeskDate);
                    sb.Append(", \"DeskKey\": "); AppendEscaped(sb,st.DeskKey);
                    sb.Append(", \"DeskReceivedUtc\": ").Append(st.DeskReceivedUtc.ToString(CultureInfo.InvariantCulture));
                    sb.Append(", \"RevealedCount\": ").Append(st.RevealedCount.ToString(CultureInfo.InvariantCulture));
                    sb.Append(", \"SpeedMultiplier\": ").Append(st.SpeedMultiplier.ToString("R", CultureInfo.InvariantCulture));
                    sb.Append('}');
                }
            }
            if (!first) sb.Append("\n    ");
            sb.Append("]\n}\n");
            return sb.ToString();
        }

        public static DecryptionSaveData Read(string json)
        {
            if (string.IsNullOrEmpty(json))
                return null;
            try
            {
                int i = 0;
                object root = ParseValue(json, ref i);
                var dict = root as Dictionary<string, object>;
                if (dict == null)
                    return null;

                var data = new DecryptionSaveData();
                data.States = new List<DecryptionState>();
                object cid;
                if (dict.TryGetValue("CampaignId", out cid))
                    data.CampaignId = cid as string;

                // Missing Version means a legacy file (written before versioning).
                object ver;
                if (dict.TryGetValue("Version", out ver))
                    data.Version = (int)ToLong(dict, "Version");

                object rawStates;
                if (dict.TryGetValue("States", out rawStates))
                {
                    var arr = rawStates as List<object>;
                    if (arr != null)
                    {
                        foreach (object item in arr)
                        {
                            var sd = item as Dictionary<string, object>;
                            if (sd == null) continue;
                            var st = new DecryptionState();
                            object v;
                            if (sd.TryGetValue("MessageId", out v)) st.MessageId = v as string;
                            if(data.Version>=3 && sd.TryGetValue("Network",out v))
                            {
                                if(!Enum.TryParse(v as string,out st.Net) || !Enum.IsDefined(typeof(Network),st.Net))
                                    throw new FormatException("Unknown key network");
                                st.SentTicks=ToLong(sd,"SentTicks");
                                if(sd.TryGetValue("WireText",out v)) st.WireText=v as string;
                                if(st.Net!=Network.Legacy && (st.SentTicks<=0 || st.SentTicks>DateTime.MaxValue.Ticks))
                                    throw new FormatException("Invalid transmission time");
                            }
                            st.StartTick = ToLong(sd, "StartTick");
                            st.TotalChars = (int)ToLong(sd, "TotalChars");
                            st.IsDecrypted = ToBool(sd, "IsDecrypted");
                            if (sd.TryGetValue("Ciphertext", out v)) st.Ciphertext = v as string;
                            if (sd.TryGetValue("Plaintext", out v)) st.Plaintext = v as string;
                            if (sd.TryGetValue("DeskWire", out v)) st.DeskWire = v as string;
                            if (sd.TryGetValue("DeskCopy", out v)) st.DeskCopy = v as string;
                            if (sd.TryGetValue("DeskMorse", out v)) st.DeskMorse = v as string;
                            if (sd.TryGetValue("DeskModel", out v)) st.DeskModel = v as string;
                            if (sd.TryGetValue("DeskInk", out v)) st.DeskInk = v as string;
                            if (sd.TryGetValue("DeskDate", out v)) st.DeskDate = v as string;
                            if (sd.TryGetValue("DeskKey", out v)) st.DeskKey = v as string;
                            st.DeskReceivedUtc = ToLong(sd,"DeskReceivedUtc");
                            st.RevealedCount = (int)ToLong(sd, "RevealedCount");
                            st.SpeedMultiplier = ToFloat(sd, "SpeedMultiplier", 1f);
                            data.States.Add(st);
                        }
                    }
                }
                return data;
            }
            catch (Exception e)
            {
                UnityEngine.Debug.LogWarning("[EnigmaMod] DecryptionJson.Read: unreadable save data ("
                    + e.GetType().Name + ": " + e.Message + ")");
                return null;
            }
        }

        // --- writer helpers ---

        private static void AppendEscaped(StringBuilder sb, string s)
        {
            sb.Append('"');
            if (!string.IsNullOrEmpty(s))
            {
                for (int i = 0; i < s.Length; i++)
                {
                    char c = s[i];
                    switch (c)
                    {
                        case '"': sb.Append("\\\""); break;
                        case '\\': sb.Append("\\\\"); break;
                        case '\b': sb.Append("\\b"); break;
                        case '\f': sb.Append("\\f"); break;
                        case '\n': sb.Append("\\n"); break;
                        case '\r': sb.Append("\\r"); break;
                        case '\t': sb.Append("\\t"); break;
                        default:
                            if (c < ' ') sb.Append("\\u").Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
                            else sb.Append(c);
                            break;
                    }
                }
            }
            sb.Append('"');
        }

        // --- parser ---

        private static int SkipWs(string s, int i)
        {
            while (i < s.Length && (s[i] == ' ' || s[i] == '\t' || s[i] == '\n' || s[i] == '\r'))
                i++;
            return i;
        }

        private static bool MatchLiteral(string s, int i, string lit)
        {
            if (i + lit.Length > s.Length) return false;
            return string.CompareOrdinal(s, i, lit, 0, lit.Length) == 0;
        }

        private static object ParseValue(string s, ref int i)
        {
            i = SkipWs(s, i);
            if (i >= s.Length)
                throw new FormatException("unexpected end of json");
            char c = s[i];
            if (c == '{') return ParseObject(s, ref i);
            if (c == '[') return ParseArray(s, ref i);
            if (c == '"') return ParseString(s, ref i);
            if (MatchLiteral(s, i, "true")) { i += 4; return true; }
            if (MatchLiteral(s, i, "false")) { i += 5; return false; }
            if (MatchLiteral(s, i, "null")) { i += 4; return null; }
            return ParseNumber(s, ref i);
        }

        private static Dictionary<string, object> ParseObject(string s, ref int i)
        {
            var dict = new Dictionary<string, object>();
            i++; // '{'
            i = SkipWs(s, i);
            if (i < s.Length && s[i] == '}') { i++; return dict; }
            while (true)
            {
                i = SkipWs(s, i);
                if (i >= s.Length || s[i] != '"')
                    throw new FormatException("expected object key at " + i);
                string key = ParseString(s, ref i);
                i = SkipWs(s, i);
                if (i >= s.Length || s[i] != ':')
                    throw new FormatException("expected ':' at " + i);
                i++;
                dict[key] = ParseValue(s, ref i);
                i = SkipWs(s, i);
                if (i < s.Length && s[i] == ',') { i++; continue; }
                if (i < s.Length && s[i] == '}') { i++; return dict; }
                throw new FormatException("expected ',' or '}' at " + i);
            }
        }

        private static List<object> ParseArray(string s, ref int i)
        {
            var list = new List<object>();
            i++; // '['
            i = SkipWs(s, i);
            if (i < s.Length && s[i] == ']') { i++; return list; }
            while (true)
            {
                list.Add(ParseValue(s, ref i));
                i = SkipWs(s, i);
                if (i < s.Length && s[i] == ',') { i++; continue; }
                if (i < s.Length && s[i] == ']') { i++; return list; }
                throw new FormatException("expected ',' or ']' at " + i);
            }
        }

        private static string ParseString(string s, ref int i)
        {
            i++; // opening quote
            var sb = new StringBuilder(32);
            while (i < s.Length)
            {
                char c = s[i++];
                if (c == '"') return sb.ToString();
                if (c != '\\') { sb.Append(c); continue; }
                if (i >= s.Length) break;
                char e = s[i++];
                switch (e)
                {
                    case '"': sb.Append('"'); break;
                    case '\\': sb.Append('\\'); break;
                    case '/': sb.Append('/'); break;
                    case 'b': sb.Append('\b'); break;
                    case 'f': sb.Append('\f'); break;
                    case 'n': sb.Append('\n'); break;
                    case 'r': sb.Append('\r'); break;
                    case 't': sb.Append('\t'); break;
                    case 'u':
                        if (i + 4 > s.Length)
                            throw new FormatException("truncated \\u escape");
                        sb.Append((char)int.Parse(s.Substring(i, 4), NumberStyles.HexNumber, CultureInfo.InvariantCulture));
                        i += 4;
                        break;
                    default:
                        throw new FormatException("unknown escape '\\" + e + "'");
                }
            }
            throw new FormatException("unterminated string");
        }

        private static object ParseNumber(string s, ref int i)
        {
            int start = i;
            while (i < s.Length && (char.IsDigit(s[i]) || s[i] == '-' || s[i] == '+' || s[i] == '.' || s[i] == 'e' || s[i] == 'E'))
                i++;
            string token = s.Substring(start, i - start);
            if (token.IndexOf('.') >= 0 || token.IndexOf('e') >= 0 || token.IndexOf('E') >= 0)
                return double.Parse(token, CultureInfo.InvariantCulture);
            return long.Parse(token, CultureInfo.InvariantCulture);
        }

        // --- converters ---

        private static long ToLong(Dictionary<string, object> d, string key)
        {
            object v;
            if (!d.TryGetValue(key, out v)) return 0;
            if (v is long) return (long)v;
            if (v is double) return (long)(double)v;
            if (v is bool) return (bool)v ? 1L : 0L;
            return 0;
        }

        private static bool ToBool(Dictionary<string, object> d, string key)
        {
            object v;
            if (!d.TryGetValue(key, out v)) return false;
            if (v is bool) return (bool)v;
            if (v is long) return (long)v != 0;
            if (v is double) return (double)v != 0.0;
            return false;
        }

        private static float ToFloat(Dictionary<string, object> d, string key, float fallback)
        {
            object v;
            if (!d.TryGetValue(key, out v)) return fallback;
            if (v is double) return (float)(double)v;
            if (v is long) return (float)(long)v;
            return fallback;
        }
    }
}
