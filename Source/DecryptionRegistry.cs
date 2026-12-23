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
