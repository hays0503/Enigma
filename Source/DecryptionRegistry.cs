using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text;
using DWS.Common.InjectionFramework;
using UBOAT.Game.Core.Time;
using UBOAT.Game.Sandbox;
using UnityEngine;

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

    public static class DecryptionRegistry
    {
        private static readonly Dictionary<string, DecryptionState> states = new Dictionary<string, DecryptionState>();
        private static readonly object statesLock = new object();
        // One file per career; see DecryptionStore.
        private static DecryptionStore store;
        private static bool initialized;
        private static string loadedCampaignId;
        private static GameTime gameTime;
        private static long lastSpeedRealTick;
        private static long lastSpeedGameTick;
        private static double cachedGameSpeed = 1.0;
        private static long GetTicksPerChar(float multiplier) => (long)(10000000L / Math.Max(multiplier, 0.01f));
        private const long SaveIntervalTicks = 5 * TimeSpan.TicksPerSecond;
        private const string LogTag = "[EnigmaMod] DecryptionRegistry";
        private static long lastSaveRealTick;

        private static bool TryGetGameTime()
        {
            // Всегда переразрешаем: после загрузки сейва/смены сцены старый инстанс
            // GameTime уничтожается, закешированная ссылка выдаёт замороженное время.
            var gt = InjectionFramework.Instance.GetInstance<GameTime>();
            if (gt == null)
            {
                Debug.LogWarning($"{LogTag}.TryGetGameTime: GameTime not available (campaign not ready?)");
                return false;
            }

            if (!ReferenceEquals(gt, gameTime))
            {
                if (gameTime != null)
                    EnigmaLog.Info($"{LogTag}.TryGetGameTime: GameTime instance changed (scene reload), currentDateTime={gt.CurrentDateTime:O}");
                gameTime = gt;
            }
            return true;
        }

        private static double GetGameSpeed()
        {
            if (gameTime != null)
            {
                var type = gameTime.GetType();
                var prop = type.GetProperty("TimeScale") ?? type.GetProperty("Speed") ?? type.GetProperty("TimeMultiplier");
                if (prop != null)
                {
                    var val = prop.GetValue(gameTime, null);
                    if (val != null)
                    {
                        try
                        {
                            double s = Convert.ToDouble(val);
                            if (s > 0)
                            {
                                cachedGameSpeed = s;
                                return s;
                            }
                        }
                        catch (Exception e) when (e is InvalidCastException || e is FormatException || e is OverflowException)
                        {
                            // The property exists but is not a number (e.g. a Parameter):
                            // fall back to measuring game time against real time below.
                        }
                    }
                }
            }

            long nowReal = DateTime.UtcNow.Ticks;
            long nowGame = gameTime?.CurrentDateTime.Ticks ?? nowReal;

            if (lastSpeedRealTick != 0 && lastSpeedGameTick != 0)
            {
                long realDelta = nowReal - lastSpeedRealTick;
                long gameDelta = nowGame - lastSpeedGameTick;
                if (realDelta > 0 && gameDelta >= 0)
                {
                    // на паузе gameDelta = 0, realDelta растёт — не портим кеш
                    if (gameDelta == 0 && realDelta > 500000)
                    {
                        EnigmaLog.Info($"{LogTag}.GetGameSpeed: pause detected (gameDelta=0, realDelta={realDelta}), keeping cached speed={cachedGameSpeed:F3}");
                        lastSpeedRealTick = nowReal;
                        lastSpeedGameTick = nowGame;
                        return cachedGameSpeed;
                    }

                    double s = (double)gameDelta / realDelta;
                    if (s >= 0 && s < 100000)
                        cachedGameSpeed = (cachedGameSpeed * 0.7) + (s * 0.3);
                }
            }

            lastSpeedRealTick = nowReal;
            lastSpeedGameTick = nowGame;
            return cachedGameSpeed;
        }

        private static string GetCampaignId()
        {
            var career = InjectionFramework.Instance.GetInstance<PlayerCareer>();
            if (career == null)
                return null;

            // PlayerCareer is injected before its date is restored; an unset date
            // would produce a different id on every launch, so wait for a real one.
            DateTime startDate = career.StartDate;
            if (startDate.Year <= 1)
                return null;

            // Sandbox / custom games have an empty StartScenarioId; fall back to a
            // stable key so decryption state still persists (previously it was
            // never saved at all in that mode).
            string scenario = career.StartScenarioId;
            if (string.IsNullOrEmpty(scenario))
                scenario = "sandbox";

            return $"{scenario}_{startDate.Ticks}";
        }

        public static TimeSpan GetEstimatedTimeRemaining(string messageId)
        {
            Init();
            EnsureLoadedForCampaign();
            int remainingChars;
            float speedMultiplier;
            lock (statesLock)
            {
                if (!states.TryGetValue(messageId, out var state) || state.IsDecrypted || state.AwaitingOperator)
                    return TimeSpan.Zero;
                remainingChars = state.TotalChars - Math.Max(state.RevealedCount, 0);
                speedMultiplier = state.SpeedMultiplier;
            }

            if (remainingChars <= 0)
                return TimeSpan.Zero;

            long remainingGameTicks = remainingChars * GetTicksPerChar(speedMultiplier);
            double speed = GetGameSpeed();

            if (speed <= 0.001)
            {
                return TimeSpan.MaxValue;
            }

            long remainingRealTicks = (long)(remainingGameTicks / speed);
            return TimeSpan.FromTicks(remainingRealTicks);
        }

        internal static string DeskFolder
        {
            get { Init(); return Path.Combine(store.Directory, "Desk"); }
        }

        public static void Init()
        {
            if (initialized)
                return;
            initialized = true;
            string userData = Application.persistentDataPath;
            bool isolatedQa = File.Exists(Path.Combine(userData, "Mods", "McpBridge", "qa-hull.txt"));
            store = new DecryptionStore(isolatedQa
                ? Path.Combine(userData, "EnigmaSaveQA", "EnigmaMod")
                : Path.Combine(userData, "EnigmaMod"));
            EnigmaLog.Info($"{LogTag}.Init: save directory='{store.Directory}'");
            store.MigrateLegacy();

            TryGetGameTime();
            loadedCampaignId = GetCampaignId();
            if (loadedCampaignId == null)
            {
                // Campaign (PlayerCareer) is injected later; loading now would only
                // log a bogus mismatch. The real load happens in EnsureLoadedForCampaign.
                EnigmaLog.Info($"{LogTag}.Init: campaign not ready, deferring load until first use");
                return;
            }

            EnigmaLog.Info($"{LogTag}.Init: campaignId='{loadedCampaignId}'");
            var loaded = new Dictionary<string, DecryptionState>();
            if (LoadInto(loaded) == DecryptionLoadResult.Loaded)
            {
                lock (statesLock)
                {
                    states.Clear();
                    foreach (var kv in loaded)
                        states[kv.Key] = kv.Value;
                }
            }
        }

        /// <summary>
        /// Кампания могла появиться позже Init (поздняя инъекция PlayerCareer)
        /// или смениться (загрузка другого сейва). Перечитываем состояния из файла
        /// при первом обращении после такой смены. Вызывать из UI-путей (не из горячего цикла).
        /// </summary>
        private static void EnsureLoadedForCampaign()
        {
            string currentId = GetCampaignId();
            if (currentId == null)
            {
                EnigmaLog.Info($"{LogTag}.EnsureLoadedForCampaign: campaign not ready, deferring (loaded='{loadedCampaignId}')");
                return;
            }
            if (string.Equals(currentId, loadedCampaignId, StringComparison.Ordinal))
                return;

            EnigmaLog.Info($"{LogTag}.EnsureLoadedForCampaign: campaign changed '{loadedCampaignId}' -> '{currentId}', reloading states");

            var loaded = new Dictionary<string, DecryptionState>();
            var result = LoadInto(loaded);

            lock (statesLock)
            {
                if (result == DecryptionLoadResult.Loaded)
                {
                    states.Clear();
                    foreach (var kv in loaded)
                        states[kv.Key] = kv.Value;
                }
                else if (result == DecryptionLoadResult.Mismatch || result == DecryptionLoadResult.NoFile
                    || loadedCampaignId != null)
                {
                    // Coming from another career, the in-memory states are that
                    // career's: never carry them into this career's file. An
                    // unreadable file here is kept by DecryptionStore.WouldWipe.
                    if (result == DecryptionLoadResult.ParseError)
                        Debug.LogWarning($"{LogTag}.EnsureLoadedForCampaign: '{currentId}' file unreadable; starting this career empty, the file is kept");
                    states.Clear();
                }
                else
                {
                    // First load of this session's career: the states were made in it.
                    Debug.LogWarning($"{LogTag}.EnsureLoadedForCampaign: load failed, keeping {states.Count} in-memory states");
                }
            }
            // Фиксируем кампанию ДО Load/Adopt: Save() внутри AdoptFromOtherCopies
            // снова вызывает EnsureLoadedForCampaign — при несинхронизированном
            // loadedCampaignId это дало бы бесконечную рекурсию.
            loadedCampaignId = currentId;
            AdoptFromOtherCopies();
        }

        /// <summary>For a dispatch sent in parts, only once every part of it is read.</summary>
        public static bool IsDecrypted(string messageId)
        {
            if (!IsPartDecrypted(messageId)) return false;
            lock (statesLock)
                foreach (var part in FollowingParts(messageId))
                    if (!part.IsDecrypted) return false;
            return true;
        }

        private static List<DecryptionState> FollowingParts(string messageId)
        {
            var parts = new List<DecryptionState>();
            DecryptionState part;
            for (int n = 2; states.TryGetValue(Transmission.PartId(messageId, n), out part); n++)
                parts.Add(part);
            return parts;
        }

        private static bool IsPartDecrypted(string messageId)
        {
            Init();
            EnsureLoadedForCampaign();
            DecryptionState s;
            lock (statesLock)
            {
                if (!states.TryGetValue(messageId, out s))
                {
                    return false;
                }
                if (s.IsDecrypted)
                {
                    return true;
                }
            }
            GetProgress(messageId);
            lock (statesLock)
            {
                return s.IsDecrypted;
            }
        }

        public static int GetProgress(string messageId)
        {
            Init();
            EnsureLoadedForCampaign();
            DecryptionState state;
            lock (statesLock)
            {
                if (!states.TryGetValue(messageId, out state))
                {
                    return -1;
                }
                if (state.AwaitingOperator) return 0;
                if (state.IsDecrypted)
                {
                    return state.TotalChars;
                }

                if (!TryGetGameTime())
                {
                    Debug.LogError($"{LogTag}.GetProgress('{messageId}'): GameTime unavailable");
                    return -1;
                }

                long nowTicks = gameTime.CurrentDateTime.Ticks;
                long elapsedTicks = nowTicks - state.StartTick;
                long ticksPerChar = GetTicksPerChar(state.SpeedMultiplier);
                long rawChars = elapsedTicks <= 0 ? 0L : elapsedTicks / ticksPerChar;
                int timeBased = rawChars >= state.TotalChars ? state.TotalChars : (int)rawChars;
                int revealed = Math.Max(timeBased, state.RevealedCount);
                revealed = Math.Min(state.TotalChars, revealed);


                if (revealed >= state.TotalChars)
                {
                    state.IsDecrypted = true;
                    state.RevealedCount = state.TotalChars;
                    EnigmaLog.Info($"{LogTag}.GetProgress('{messageId}'): COMPLETE — marking as decrypted");
                    Save();
                    return revealed;
                }

                if (revealed != state.RevealedCount)
                {
                    state.RevealedCount = revealed;
                    long nowReal = DateTime.UtcNow.Ticks;
                    if (nowReal - lastSaveRealTick > SaveIntervalTicks)
                    {
                        lastSaveRealTick = nowReal;
                        Save();
                    }
                }

                return revealed;
            }
        }

        public static void StartDecryption(string messageId, int totalChars, string ciphertext, string plaintext)
        {
            Init();
            EnsureLoadedForCampaign();
            lock (statesLock)
            {
                if (states.ContainsKey(messageId))
                {
                    EnigmaLog.Info($"{LogTag}.StartDecryption('{messageId}'): already exists, skipping (wasDecrypted={states[messageId].IsDecrypted})");
                    return;
                }

                if (!TryGetGameTime())
                {
                    Debug.LogError($"{LogTag}.StartDecryption('{messageId}'): GameTime unavailable, cannot start decryption");
                    return;
                }

                long startTick = gameTime.CurrentDateTime.Ticks;
                EnigmaLog.Info($"{LogTag}.StartDecryption('{messageId}'): totalChars={totalChars}, startTick={startTick}, now={gameTime.CurrentDateTime:O}");

                states[messageId] = new DecryptionState
                {
                    MessageId = messageId,
                    StartTick = startTick,
                    TotalChars = totalChars,
                    IsDecrypted = false,
                    Ciphertext = ciphertext,
                    Plaintext = plaintext,
                    RevealedCount = 0,
                    SpeedMultiplier = EnigmaConfig.Current.DecryptSpeedMultiplier
                };
            }
            Save();
        }

        internal static void RememberTransmission(Transmission dispatch)
        {
            Init();
            EnsureLoadedForCampaign();
            lock(statesLock)
            {
                if(states.ContainsKey(dispatch.Id)) return;
                for(var part=dispatch;part!=null;part=part.Next) states[part.Id]=part.Snapshot();
            }
            Save();
        }

        public static DecryptionState GetState(string messageId)
        {
            Init();
            EnsureLoadedForCampaign();
            lock (statesLock)
            {
                states.TryGetValue(messageId, out var state);
                return state;
            }
        }

        public static string GetCiphertext(string messageId)
        {
            Init();
            EnsureLoadedForCampaign();
            lock (statesLock)
            {
                if (states.TryGetValue(messageId, out var s))
                {
                    EnigmaLog.Info($"{LogTag}.GetCiphertext('{messageId}'): found, len={s.Ciphertext?.Length ?? 0}");
                    return s.Ciphertext;
                }
            }
            Debug.LogWarning($"{LogTag}.GetCiphertext('{messageId}'): not found, returning null");
            return null;
        }

        public static string GetPlaintext(string messageId)
        {
            Init();
            EnsureLoadedForCampaign();
            lock (statesLock)
            {
                if (states.TryGetValue(messageId, out var s))
                {
                    EnigmaLog.Info($"{LogTag}.GetPlaintext('{messageId}'): found, len={s.Plaintext?.Length ?? 0}");
                    string text = s.Plaintext;
                    foreach (var part in FollowingParts(messageId)) text += part.Plaintext;
                    return text;
                }
            }
            Debug.LogWarning($"{LogTag}.GetPlaintext('{messageId}'): not found, returning null");
            return null;
        }

        internal static void CompleteAtDesk(DeskRadiogram message, string paperDate = null)
        {
            if (message == null || !message.Completed) return;
            Init();
            EnsureLoadedForCampaign();
            lock (statesLock)
            {
                if (states.TryGetValue(message.Id, out var old) && old.IsDecrypted && old.DeskReceivedUtc > 0) return;
                states[message.Id] = new DecryptionState
                {
                    Net=message.Net, SentTicks=message.ReceivedAt.Ticks, WireText=old?.WireText,
                    MessageId = message.Id, TotalChars = message.Ciphertext.Length,
                    RevealedCount = message.Ciphertext.Length, IsDecrypted = true,
                    Ciphertext = message.Ciphertext, Plaintext = message.FormattedPlaintext,
                    DeskWire = message.Copy.Accepted ? message.Wire : null,
                    DeskCopy = message.Copy.Accepted ? message.Copy.Text : null,
                    DeskMorse = message.RecordedMorse,
                    DeskModel = message.Key.IsFourRotor ? "M4" : "M3",
                      DeskInk = message.Transcript,
                      DeskDate = paperDate,
                      DeskKey = message.IndicatorLamps,
                    DeskReceivedUtc = message.Copy.Accepted ? DateTime.UtcNow.Ticks : 0,
                    SpeedMultiplier = 1f
                };
            }
            Save();
        }

        internal static List<DecryptionState> DeskNotebook()
        {
            Init(); EnsureLoadedForCampaign();
            var result=new List<DecryptionState>();
            lock(statesLock) foreach(var row in states.Values)
                if(row.DeskReceivedUtc>0 && row.IsDecrypted)result.Add(row);
            result.Sort((a,b)=>b.DeskReceivedUtc.CompareTo(a.DeskReceivedUtc));
            return result;
        }

        private static void Save()
        {
            try
            {
                if (store == null)
                    Init();
                EnsureLoadedForCampaign();

                string campaignId = GetCampaignId();
                if (campaignId == null)
                {
                    Debug.LogWarning($"{LogTag}.Save: no CampaignId, skipping save");
                    return;
                }

                List<DecryptionState> statesCopy;
                int statesCount;
                lock (statesLock)
                {
                    statesCopy = new List<DecryptionState>(states.Values);
                    statesCount = states.Count;
                }

                if (statesCount == 0 && store.WouldWipe(campaignId))
                {
                    Debug.LogWarning($"{LogTag}.Save: refusing to overwrite non-empty save with 0 states (campaign='{campaignId}')");
                    return;
                }

                var data = new DecryptionSaveData
                {
                    CampaignId = campaignId,
                    States = statesCopy
                };
                store.Write(data);
                loadedCampaignId = campaignId;
                EnigmaLog.Info($"{LogTag}.Save: saved {statesCount} states (campaign='{campaignId}')");
            }
            catch (Exception e)
            {
                Debug.LogError($"{LogTag}.Save: FAILED — {e.Message}");
            }
        }

        /// <summary>
        /// Loads states into <paramref name="target"/> without touching the live
        /// dictionary, so a failed or mismatched read can never wipe in-memory state.
        /// </summary>
        private static DecryptionLoadResult LoadInto(Dictionary<string, DecryptionState> target)
        {
            try
            {
                if (store == null)
                    Init();

                string currentId = GetCampaignId();
                if (currentId == null)
                {
                    EnigmaLog.Info($"{LogTag}.Load: campaign not ready");
                    return DecryptionLoadResult.Mismatch;
                }
                DecryptionSaveData data;
                DecryptionLoadResult result = store.Load(currentId, out data);
                if (result != DecryptionLoadResult.Loaded)
                    return result;
                string storedCampaignId = data.CampaignId;

                if (data.Version < DecryptionJson.SaveVersion)
                    EnigmaLog.Info($"{LogTag}.Load: legacy save (version {data.Version}) -> migrating to {DecryptionJson.SaveVersion}");

                foreach (var state in data.States)
                {
                    if (state == null || string.IsNullOrEmpty(state.MessageId))
                        continue;
                    if (state.SpeedMultiplier <= 0)
                    {
                        EnigmaLog.Info($"{LogTag}.Load: '{state.MessageId}' SpeedMultiplier was {state.SpeedMultiplier}, reset to 1 (old save)");
                        state.SpeedMultiplier = 1f;
                    }

                    if (!state.IsDecrypted && !state.AwaitingOperator && TryGetGameTime())
                    {
                        state.StartTick = gameTime.CurrentDateTime.Ticks - state.RevealedCount * GetTicksPerChar(state.SpeedMultiplier);
                    }
                    target[state.MessageId] = state;
                }
                EnigmaLog.Info($"{LogTag}.Load: loaded {target.Count} states for campaign '{storedCampaignId}'");
                foreach (var kv in target)
                    EnigmaLog.Info($"{LogTag}.Load:   '{kv.Key}': totalChars={kv.Value.TotalChars}, isDecrypted={kv.Value.IsDecrypted}, startTick={kv.Value.StartTick}, revealed={kv.Value.RevealedCount}");
                return DecryptionLoadResult.Loaded;
            }
            catch (Exception e)
            {
                Debug.LogError($"{LogTag}.Load: FAILED — {e.Message}");
                return DecryptionLoadResult.ParseError;
            }
        }

        /// <summary>
        /// Игра может загрузить сборку мода дважды (boot + перекомпиляция при входе в кампанию):
        /// живая копия получает патчи и стейты, старая остаётся в домене пустой. Переносим
        /// стейты из всех предыдущих копий в текущую. Идемпотентно — по ключу MessageId.
        /// </summary>
        public static void AdoptFromOtherCopies()
        {
            Assembly mine = typeof(DecryptionRegistry).Assembly;
            int adopted = 0;
            foreach (Assembly asm in AppDomain.CurrentDomain.GetAssemblies())
            {
                if (asm == mine) continue;
                if (!string.Equals(asm.GetName().Name, "EnigmaMod", StringComparison.Ordinal)) continue;

                Type regType = asm.GetType("EnigmaMod.DecryptionRegistry", false);
                if (regType == null)
                    continue;

                try
                {
                    MethodInfo initMethod = regType.GetMethod("Init", Type.EmptyTypes);
                    if (initMethod != null)
                        initMethod.Invoke(null, null);

                    FieldInfo statesField = regType.GetField("states", BindingFlags.NonPublic | BindingFlags.Static);
                    IDictionary foreign = statesField != null ? statesField.GetValue(null) as IDictionary : null;
                    if (foreign == null)
                    {
                        Debug.LogWarning($"{LogTag}.AdoptFromOtherCopies: no readable states in '{asm.FullName}'");
                        continue;
                    }

                    int fromThisCopy = 0;
                    lock (statesLock)
                    {
                        foreach (DictionaryEntry entry in foreign)
                        {
                            string mid = entry.Key as string;
                            if (mid == null || entry.Value == null || states.ContainsKey(mid))
                                continue;
                            DecryptionState copy = new DecryptionState();
                            Type foreignType = entry.Value.GetType();
                            foreach (FieldInfo f in typeof(DecryptionState).GetFields())
                            {
                                FieldInfo srcField = foreignType.GetField(f.Name);
                                // Duplicate mod assemblies have different enum identities.
                                if(f.Name==nameof(DecryptionState.Net) && srcField!=null)
                                {
                                    if(!Enum.TryParse(srcField.GetValue(entry.Value)?.ToString(),out copy.Net))
                                        throw new FormatException("Unknown network in duplicate assembly");
                                    continue;
                                }
                                if (srcField != null && f.FieldType.IsAssignableFrom(srcField.FieldType))
                                    f.SetValue(copy, srcField.GetValue(entry.Value));
                            }
                            states[mid] = copy;
                            adopted++;
                            fromThisCopy++;
                        }
                    }
                    EnigmaLog.Info($"{LogTag}.AdoptFromOtherCopies: +{fromThisCopy} from '{asm.FullName}' (total {adopted})");
                }
                catch (Exception ex)
                {
                    Debug.LogWarning($"{LogTag}.AdoptFromOtherCopies: FAILED for '{asm.FullName}': {ex.Message}");
                }
            }

            if (adopted > 0)
                Save();
        }
    }
}
