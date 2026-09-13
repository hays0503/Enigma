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
        public long StartTick;
        public int TotalChars;
        public bool IsDecrypted;
        public string Ciphertext;
        public string Plaintext;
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
        public const int SaveVersion = 2;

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
                    sb.Append(", \"StartTick\": ").Append(st.StartTick.ToString(CultureInfo.InvariantCulture));
                    sb.Append(", \"TotalChars\": ").Append(st.TotalChars.ToString(CultureInfo.InvariantCulture));
                    sb.Append(", \"IsDecrypted\": ").Append(st.IsDecrypted ? "true" : "false");
                    sb.Append(", \"Ciphertext\": ");
                    AppendEscaped(sb, st.Ciphertext);
                    sb.Append(", \"Plaintext\": ");
                    AppendEscaped(sb, st.Plaintext);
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
                            st.StartTick = ToLong(sd, "StartTick");
                            st.TotalChars = (int)ToLong(sd, "TotalChars");
                            st.IsDecrypted = ToBool(sd, "IsDecrypted");
                            if (sd.TryGetValue("Ciphertext", out v)) st.Ciphertext = v as string;
                            if (sd.TryGetValue("Plaintext", out v)) st.Plaintext = v as string;
                            st.RevealedCount = (int)ToLong(sd, "RevealedCount");
                            st.SpeedMultiplier = ToFloat(sd, "SpeedMultiplier", 1f);
                            data.States.Add(st);
                        }
                    }
                }
                return data;
            }
            catch (Exception)
            {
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
            var sb = new StringBuilder(s.Length - i);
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
        private static string savePath;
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
            // Р’СЃРµРіРґР° РїРµСЂРµСЂР°Р·СЂРµС€Р°РµРј: РїРѕСЃР»Рµ Р·Р°РіСЂСѓР·РєРё СЃРµР№РІР°/СЃРјРµРЅС‹ СЃС†РµРЅС‹ СЃС‚Р°СЂС‹Р№ РёРЅСЃС‚Р°РЅСЃ
            // GameTime СѓРЅРёС‡С‚РѕР¶Р°РµС‚СЃСЏ, Р·Р°РєРµС€РёСЂРѕРІР°РЅРЅР°СЏ СЃСЃС‹Р»РєР° РІС‹РґР°С‘С‚ Р·Р°РјРѕСЂРѕР¶РµРЅРЅРѕРµ РІСЂРµРјСЏ.
            var gt = InjectionFramework.Instance.GetInstance<GameTime>();
            if (gt == null)
            {
                Debug.LogWarning($"{LogTag}.TryGetGameTime: GameTime not available (campaign not ready?)");
                return false;
            }

            if (!ReferenceEquals(gt, gameTime))
            {
                if (gameTime != null)
                    Debug.Log($"{LogTag}.TryGetGameTime: GameTime instance changed (scene reload), currentDateTime={gt.CurrentDateTime:O}");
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
                        catch
                        {
                            // СЃРІРѕР№СЃС‚РІРѕ СЃСѓС‰РµСЃС‚РІСѓРµС‚, РЅРѕ СЌС‚Рѕ РЅРµ С‡РёСЃР»Рѕ (РЅР°РїСЂРёРјРµСЂ, Parameter) вЂ” fallback РЅР° РґРµР»СЊС‚Р°-С‚СЂРµРєРёРЅРі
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
                    // РЅР° РїР°СѓР·Рµ gameDelta = 0, realDelta СЂР°СЃС‚С‘С‚ вЂ” РЅРµ РїРѕСЂС‚РёРј РєРµС€
                    if (gameDelta == 0 && realDelta > 500000)
                    {
                        Debug.Log($"{LogTag}.GetGameSpeed: pause detected (gameDelta=0, realDelta={realDelta}), keeping cached speed={cachedGameSpeed:F3}");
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
            DecryptionState state;
            lock (statesLock)
            {
                if (!states.TryGetValue(messageId, out state) || state.IsDecrypted)
                    return TimeSpan.Zero;
            }

            int remainingChars = state.TotalChars - Math.Max(state.RevealedCount, 0);
            if (remainingChars <= 0)
                return TimeSpan.Zero;

            long remainingGameTicks = remainingChars * GetTicksPerChar(state.SpeedMultiplier);
            double speed = GetGameSpeed();

            if (speed <= 0.001)
            {
                return TimeSpan.MaxValue;
            }

            long remainingRealTicks = (long)(remainingGameTicks / speed);
            return TimeSpan.FromTicks(remainingRealTicks);
        }

        public static void Init()
        {
            if (initialized)
                return;
            initialized = true;
            savePath = Path.Combine(Application.persistentDataPath, "EnigmaMod", "decryption.json");
            Debug.Log($"{LogTag}.Init: savePath='{savePath}'");

            TryGetGameTime();
            loadedCampaignId = GetCampaignId();
            if (loadedCampaignId == null)
            {
                // Campaign (PlayerCareer) is injected later; loading now would only
                // log a bogus mismatch. The real load happens in EnsureLoadedForCampaign.
                Debug.Log($"{LogTag}.Init: campaign not ready, deferring load until first use");
                return;
            }

            Debug.Log($"{LogTag}.Init: campaignId='{loadedCampaignId}'");
            var loaded = new Dictionary<string, DecryptionState>();
            if (LoadInto(loaded) == LoadResult.Loaded)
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
        /// РљР°РјРїР°РЅРёСЏ РјРѕРіР»Р° РїРѕСЏРІРёС‚СЊСЃСЏ РїРѕР·Р¶Рµ Init (РїРѕР·РґРЅСЏСЏ РёРЅСЉРµРєС†РёСЏ PlayerCareer)
        /// РёР»Рё СЃРјРµРЅРёС‚СЊСЃСЏ (Р·Р°РіСЂСѓР·РєР° РґСЂСѓРіРѕРіРѕ СЃРµР№РІР°). РџРµСЂРµС‡РёС‚С‹РІР°РµРј СЃРѕСЃС‚РѕСЏРЅРёСЏ РёР· С„Р°Р№Р»Р°
        /// РїСЂРё РїРµСЂРІРѕРј РѕР±СЂР°С‰РµРЅРёРё РїРѕСЃР»Рµ С‚Р°РєРѕР№ СЃРјРµРЅС‹. Р’С‹Р·С‹РІР°С‚СЊ РёР· UI-РїСѓС‚РµР№ (РЅРµ РёР· РіРѕСЂСЏС‡РµРіРѕ С†РёРєР»Р°).
        /// </summary>
        private static void EnsureLoadedForCampaign()
        {
            string currentId = GetCampaignId();
            if (currentId == null)
            {
                Debug.Log($"{LogTag}.EnsureLoadedForCampaign: campaign not ready, deferring (loaded='{loadedCampaignId}')");
                return;
            }
            if (string.Equals(currentId, loadedCampaignId, StringComparison.Ordinal))
                return;

            Debug.Log($"{LogTag}.EnsureLoadedForCampaign: campaign changed '{loadedCampaignId}' -> '{currentId}', reloading states");

            var loaded = new Dictionary<string, DecryptionState>();
            var result = LoadInto(loaded);

            lock (statesLock)
            {
                if (result == LoadResult.Loaded)
                {
                    states.Clear();
                    foreach (var kv in loaded)
                        states[kv.Key] = kv.Value;
                }
                else if (result == LoadResult.Mismatch || result == LoadResult.NoFile)
                {
                    states.Clear();
                }
                else
                {
                    Debug.LogWarning($"{LogTag}.EnsureLoadedForCampaign: load failed, keeping {states.Count} in-memory states");
                }
            }
            // Фиксируем кампанию ДО Load/Adopt: Save() внутри AdoptFromOtherCopies
            // снова вызывает EnsureLoadedForCampaign — при несинхронизированном
            // loadedCampaignId это дало бы бесконечную рекурсию.
            loadedCampaignId = currentId;
            AdoptFromOtherCopies();
        }

        public static bool IsDecrypted(string messageId)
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
                int timeBased = Math.Min(state.TotalChars, Math.Max(0, (int)(elapsedTicks / ticksPerChar)));
                int revealed = Math.Max(timeBased, state.RevealedCount);
                revealed = Math.Min(state.TotalChars, revealed);


                if (revealed >= state.TotalChars)
                {
                    state.IsDecrypted = true;
                    state.RevealedCount = state.TotalChars;
                    Debug.Log($"{LogTag}.GetProgress('{messageId}'): COMPLETE вЂ” marking as decrypted");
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
                    Debug.Log($"{LogTag}.StartDecryption('{messageId}'): already exists, skipping (wasDecrypted={states[messageId].IsDecrypted})");
                    return;
                }

                if (!TryGetGameTime())
                {
                    Debug.LogError($"{LogTag}.StartDecryption('{messageId}'): GameTime unavailable, cannot start decryption");
                    return;
                }

                long startTick = gameTime.CurrentDateTime.Ticks;
                Debug.Log($"{LogTag}.StartDecryption('{messageId}'): totalChars={totalChars}, startTick={startTick}, now={gameTime.CurrentDateTime:O}");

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
                    Debug.Log($"{LogTag}.GetCiphertext('{messageId}'): found, len={s.Ciphertext?.Length ?? 0}");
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
                    Debug.Log($"{LogTag}.GetPlaintext('{messageId}'): found, len={s.Plaintext?.Length ?? 0}");
                    return s.Plaintext;
                }
            }
            Debug.LogWarning($"{LogTag}.GetPlaintext('{messageId}'): not found, returning null");
            return null;
        }

        private static void Save()
        {
            try
            {
                if (string.IsNullOrEmpty(savePath))
                    Init();
                EnsureLoadedForCampaign();

                var dir = Path.GetDirectoryName(savePath);
                if (!Directory.Exists(dir))
                {
                    Directory.CreateDirectory(dir);
                    Debug.Log($"{LogTag}.Save: created directory '{dir}'");
                }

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

                if (statesCount == 0 && WouldWipeNonEmptySave(campaignId))
                {
                    Debug.LogWarning($"{LogTag}.Save: refusing to overwrite non-empty save with 0 states (campaign='{campaignId}')");
                    return;
                }

                var data = new DecryptionSaveData
                {
                    CampaignId = campaignId,
                    States = statesCopy
                };
                string json = DecryptionJson.Write(data);
                WriteAtomic(json);
                loadedCampaignId = campaignId;
                Debug.Log($"{LogTag}.Save: saved {statesCount} states (campaign='{campaignId}') ({json.Length} bytes)");
            }
            catch (Exception e)
            {
                Debug.LogError($"{LogTag}.Save: FAILED — {e.Message}");
            }
        }

        private enum LoadResult { NoFile, Loaded, Mismatch, ParseError }

        /// <summary>
        /// F5: write via a temp file + replace so a crash mid-write can never
        /// leave a truncated (unparseable) save behind.
        /// </summary>
        private static void WriteAtomic(string json)
        {
            string tmp = savePath + ".tmp";
            File.WriteAllText(tmp, json);
            try
            {
                if (File.Exists(savePath))
                    File.Replace(tmp, savePath, null);
                else
                    File.Move(tmp, savePath);
            }
            catch (Exception)
            {
                // Fallback for filesystems where Replace is unsupported.
                File.Copy(tmp, savePath, true);
                File.Delete(tmp);
            }
        }

        /// <summary>
        /// Loads states into <paramref name="target"/> without touching the live
        /// dictionary, so a failed or mismatched read can never wipe in-memory state.
        /// </summary>
        private static LoadResult LoadInto(Dictionary<string, DecryptionState> target)
        {
            try
            {
                if (string.IsNullOrEmpty(savePath))
                    Init();

                if (!File.Exists(savePath))
                {
                    Debug.Log($"{LogTag}.Load: no save file at '{savePath}'");
                    return LoadResult.NoFile;
                }

                string json = File.ReadAllText(savePath);
                var data = DecryptionJson.Read(json);
                if (data == null)
                {
                    Debug.LogWarning($"{LogTag}.Load: failed to parse save file (jsonLen={json.Length})");
                    return LoadResult.ParseError;
                }

                string storedCampaignId = data.CampaignId;
                string currentId = GetCampaignId();
                if (string.IsNullOrEmpty(storedCampaignId) || currentId == null || storedCampaignId != currentId)
                {
                    Debug.Log($"{LogTag}.Load: CampaignId mismatch (stored='{storedCampaignId}', current='{currentId}')");
                    return LoadResult.Mismatch;
                }

                if (data.Version < DecryptionJson.SaveVersion)
                    Debug.Log($"{LogTag}.Load: legacy save (version {data.Version}) -> migrating to {DecryptionJson.SaveVersion}");

                foreach (var state in data.States)
                {
                    if (state.SpeedMultiplier <= 0)
                    {
                        Debug.Log($"{LogTag}.Load: '{state.MessageId}' SpeedMultiplier was {state.SpeedMultiplier}, reset to 1 (old save)");
                        state.SpeedMultiplier = 1f;
                    }

                    if (!state.IsDecrypted && TryGetGameTime())
                    {
                        state.StartTick = gameTime.CurrentDateTime.Ticks - state.RevealedCount * GetTicksPerChar(state.SpeedMultiplier);
                    }
                    target[state.MessageId] = state;
                }
                Debug.Log($"{LogTag}.Load: loaded {target.Count} states for campaign '{storedCampaignId}' ({json.Length} bytes)");
                foreach (var kv in target)
                    Debug.Log($"{LogTag}.Load:   '{kv.Key}': totalChars={kv.Value.TotalChars}, isDecrypted={kv.Value.IsDecrypted}, startTick={kv.Value.StartTick}, revealed={kv.Value.RevealedCount}");
                return LoadResult.Loaded;
            }
            catch (Exception e)
            {
                Debug.LogError($"{LogTag}.Load: FAILED — {e.Message}");
                return LoadResult.ParseError;
            }
        }

        /// <summary>
        /// F1 guard: true when writing an empty in-memory set would wipe a save
        /// file that already holds states for the same campaign.
        /// </summary>
        private static bool WouldWipeNonEmptySave(string campaignId)
        {
            try
            {
                if (string.IsNullOrEmpty(savePath) || !File.Exists(savePath))
                    return false;
                var existing = DecryptionJson.Read(File.ReadAllText(savePath));
                if (existing == null)
                    return false;
                if (string.IsNullOrEmpty(existing.CampaignId) || existing.CampaignId != campaignId)
                    return false;
                return existing.States != null && existing.States.Count > 0;
            }
            catch
            {
                return false;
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
                            foreach (FieldInfo f in typeof(DecryptionState).GetFields())
                                f.SetValue(copy, f.GetValue(entry.Value));
                            states[mid] = copy;
                            adopted++;
                            fromThisCopy++;
                        }
                    }
                    Debug.Log($"{LogTag}.AdoptFromOtherCopies: +{fromThisCopy} from '{asm.FullName}' (total {adopted})");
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
