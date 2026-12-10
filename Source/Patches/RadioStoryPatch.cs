using System;
using System.Collections.Generic;
using System.Reflection;
using System.Text;
using DWS.Common.InjectionFramework;
using HarmonyLib;
using UBOAT.Game.Core;
using UBOAT.Game.Sandbox.Messages;
using UBOAT.Game.Scene;
using UBOAT.Game.Scene.Characters;
using UBOAT.Game.Scene.Entities;
using UBOAT.Game.Scene.Stories;
using UBOAT.Game.UI;
using UnityEngine;

namespace EnigmaMod.Patches
{
    [HarmonyPatch]
    internal static class RadioStoryPatch
    {
        private class DecryptionContext
        {
            public string MessageId;
            public string Ciphertext;
            public int LastRevealed;
            public int DisplayedChars;
            public long LastRefreshTick;
            public string KeyInfo;
        }

        private static readonly Dictionary<RadioStory, DecryptionContext> activeContexts = new Dictionary<RadioStory, DecryptionContext>();
        // ExecutionQueue пересоздаётся при смене сцены — трекаем инстанс, а не булев флаг,
        // иначе после загрузки сейва слушатель навсегда "зарегистрирован" в мёртвой очереди.
        private static ExecutionQueue registeredQueue;

        private static readonly FieldInfo ContentsOverrideField = AccessTools.Field(typeof(RadioStory), "contentsOverride");
        private static readonly MethodInfo OnUpdatedMethod = AccessTools.Method(typeof(Story), "OnUpdated");
        private static readonly FieldInfo StoryPlayerField = AccessTools.Field(typeof(Story), "storyPlayerUI");
        private static readonly FieldInfo CharacterField = AccessTools.Field(typeof(RadioStory), "character");

        private const string LogTag = "[EnigmaMod] RadioStoryPatch";

        [HarmonyPatch(typeof(RadioStory), "GetFormattedMessageContents")]
        [HarmonyPostfix]
        private static void OnGetFormattedMessageContents(ref LocalizedString __result, IMessage message, RadioStory __instance)
        {
            PlayerShip playerShip = PatchHelper.GetPlayerShip();
            if (message == null || __result == null || playerShip == null)
            {
                Debug.Log($"{LogTag}.GetFormattedMessageContents: SKIP — message={message != null}, playerShip={playerShip != null}");
                return;
            }

            string msgId = PatchHelper.CreateMessageId(message);
            bool isDecrypted = DecryptionRegistry.IsDecrypted(msgId);
            int progress = DecryptionRegistry.GetProgress(msgId);
            Debug.Log($"{LogTag}[CLICK] GetFormattedMessageContents: messageId='{msgId}', isDecrypted={isDecrypted}, progress={progress}");

            Debug.Log($"{LogTag}.GetFormattedMessageContents: senderName='{message.SenderName}', senderCountry={message.Sender?.Country?.CountryCode ?? "NULL"}, encMethod={message.EncryptionMethod}");

            bool shouldEncrypt = PatchHelper.ShouldEncrypt(message, playerShip, "RadioStory");
            Debug.Log($"{LogTag}.GetFormattedMessageContents: shouldEncrypt={shouldEncrypt}");

            if (!shouldEncrypt)
                return;

            string rawText = __result;
            string preprocessed = MessagePreprocessor.Preprocess(rawText);
            string messageId = PatchHelper.CreateMessageId(message);
            var ctx = GetOrCreateContext(__instance, messageId);

            string ciphertext;
            if (ctx.Ciphertext != null && !DecryptionRegistry.IsDecrypted(messageId))
            {
                ciphertext = ctx.Ciphertext;
                Debug.Log($"{LogTag}.GetFormattedMessageContents: ciphertext from ctx cache, len={ciphertext.Length}");
            }
            else
            {
                var daily = DailyKey.ForDate(message.Date.Year, message.Date.Month, message.Date.Day);
                var key = daily.ToEnigmaKey();
                string positions = DailyKey.PositionsForMessage(messageId, key.RotorCount);

                var saved = DecryptionRegistry.GetState(messageId);
                ciphertext = saved?.Ciphertext;
                if (ciphertext == null)
                {
                    Debug.Log($"{LogTag}.GetFormattedMessageContents: ciphertext from re-encrypt");
                    var state = EnigmaCipherEngine.CreateState(key, positions);
                    ciphertext = EnigmaCipherEngine.Process(preprocessed, state);
                }
                else
                {
                    string original = string.IsNullOrEmpty(saved.Plaintext) ? preprocessed : MessagePreprocessor.Preprocess(saved.Plaintext);
                    key = daily.KeyForStoredCiphertext(original, messageId, ciphertext, out positions);
                    Debug.Log($"{LogTag}.GetFormattedMessageContents: ciphertext from registry, len={ciphertext.Length}");
                }

                ctx.KeyInfo = EnigmaKeyDescription.Get(key, positions);
                ctx.Ciphertext = ciphertext;
            }

            string grouped = MessagePreprocessor.FormatCiphertext(ciphertext);

            Debug.Log($"{LogTag}.GetFormattedMessageContents: rawLen={rawText?.Length ?? 0}, preprocessedLen={preprocessed?.Length ?? 0}, ciphertextLen={ciphertext?.Length ?? 0}, messageId='{messageId}'");

            if (!DecryptionRegistry.IsDecrypted(messageId))
            {
                if (DecryptionRegistry.GetState(messageId) == null)
                {
                    DecryptionRegistry.StartDecryption(messageId, ciphertext.Length, ciphertext, rawText);
                    TypewriterAudio.PlayStart();
                }

                int revealed = DecryptionRegistry.GetProgress(messageId);
                ctx.LastRevealed = revealed;
                string radiomanName = GetRadiomanName(__instance);

                Debug.Log($"{LogTag}.GetFormattedMessageContents: showing decryption view — revealed={revealed}/{ciphertext.Length}, radioman='{radiomanName}'");

                int plainRevealed = PatchHelper.GetRevealedPlaintextChars(messageId);
                string revealedText = (rawText ?? "").Substring(0, Math.Min(plainRevealed, rawText?.Length ?? 0));
                ctx.DisplayedChars = plainRevealed;

                __result = LocalizedString.CreateUnlocalized(BuildDecryptionView(radiomanName, revealed, ciphertext.Length, revealedText, messageId, grouped, ctx.KeyInfo));

                RegisterUpdateListener(__instance);
            }
            else
            {
                string plaintext = DecryptionRegistry.GetPlaintext(messageId);
                Debug.Log($"{LogTag}.GetFormattedMessageContents: already decrypted — plaintextLen={plaintext?.Length ?? 0}");

                if (plaintext != null)
                {
                    string keyInfo = ctx.KeyInfo ?? "";
                    __result = LocalizedString.CreateUnlocalized(
                        $"{keyInfo}==== {Localization.GetDecryptedLabel()} ====\n{plaintext}"
                    );
                }
            }
        }

        [HarmonyPatch(typeof(RadioStory), "OnStopped")]
        [HarmonyPostfix]
        private static void OnStopped(RadioStory __instance)
        {
            Debug.Log($"{LogTag}.OnStopped: cleaning up context for instance {__instance.GetHashCode()}");
            RemoveUpdateListener(__instance);
            activeContexts.Remove(__instance);
            TypewriterAudio.Stop();
        }

        private static DecryptionContext GetOrCreateContext(RadioStory story, string messageId)
        {
            if (activeContexts.TryGetValue(story, out var ctx))
            {
                if (ctx.MessageId != messageId)
                {
                    ctx.MessageId = messageId;
                    ctx.Ciphertext = null;
                    ctx.LastRevealed = -1;
                    ctx.DisplayedChars = 0;
                    ctx.LastRefreshTick = 0;
                }
                return ctx;
            }

            ctx = new DecryptionContext { MessageId = messageId, LastRevealed = -1, Ciphertext = null, DisplayedChars = 0, LastRefreshTick = 0 };
            activeContexts[story] = ctx;
            return ctx;
        }

        private static DecryptionContext GetContext(RadioStory story)
        {
            activeContexts.TryGetValue(story, out var ctx);
            return ctx;
        }

        private static void UpdateDecryption()
        {
            IStoryPlayerUI storyPlayer = StoryPlayerField.GetValue(null) as IStoryPlayerUI;
            if (storyPlayer == null || !storyPlayer.IsOpened)
                return;

            var activeStory = storyPlayer.Story as RadioStory;
            if (activeStory == null)
                return;

            var ctx = GetContext(activeStory);
            if (ctx == null || ctx.MessageId == null)
                return;

            if (DecryptionRegistry.IsDecrypted(ctx.MessageId))
            {
                int revealed = DecryptionRegistry.GetProgress(ctx.MessageId);
                if (revealed != ctx.LastRevealed)
                {
                    Debug.Log($"{LogTag}.UpdateDecryption: detected decryption completion (lastRevealed={ctx.LastRevealed} → {revealed})");
                    ctx.LastRevealed = revealed;
                    ShowDecryptedAndCleanup(activeStory, ctx);
                }
                return;
            }

            int progress = DecryptionRegistry.GetProgress(ctx.MessageId);
            if (progress != ctx.LastRevealed)
            {
                ctx.LastRevealed = progress;
            }

            int targetChars = PatchHelper.GetRevealedPlaintextChars(ctx.MessageId);

            if (EnigmaConfig.Current.PerCharAnimation)
            {
                if (ctx.DisplayedChars < targetChars)
                {
                    ctx.DisplayedChars++;
                    TypewriterAudio.PlayTick();

                    long now = DateTime.UtcNow.Ticks;
                    if (now - ctx.LastRefreshTick >= 500000)
                    {
                        ctx.LastRefreshTick = now;
                        RefreshRadioDisplay(activeStory, ctx);
                    }
                    else if (ctx.DisplayedChars % 5 == 1)
                    {
                        Debug.Log($"{LogTag}.UpdateDecryption: throttled refresh (skip), displayedChars={ctx.DisplayedChars}/{targetChars}, elapsedMs={(now - ctx.LastRefreshTick) / 10000}");
                    }
                }
            }
            else if (targetChars > ctx.DisplayedChars)
            {
                ctx.DisplayedChars = targetChars;
                RefreshRadioDisplay(activeStory, ctx);
            }
        }

        private static void ShowDecryptedAndCleanup(RadioStory story, DecryptionContext ctx)
        {
            if (story == null || ctx.MessageId == null)
            {
                Debug.LogWarning($"{LogTag}.ShowDecryptedAndCleanup: story or messageId is null");
                return;
            }

            string plaintext = DecryptionRegistry.GetPlaintext(ctx.MessageId);
            ctx.DisplayedChars = plaintext?.Length ?? 0;
            Debug.Log($"{LogTag}.ShowDecryptedAndCleanup: showing DECRYPTED, plaintextLen={plaintext?.Length ?? 0}");

            string keyInfo = ctx.KeyInfo ?? "";
            var newContents = LocalizedString.CreateUnlocalized(
                $"{keyInfo}==== {Localization.GetDecryptedLabel()} ====\n{plaintext}"
            );
            ContentsOverrideField.SetValue(story, newContents);
            OnUpdatedMethod.Invoke(story, null);
            PatchHelper.ShowNotification();
            TypewriterAudio.PlayComplete();
            RemoveUpdateListener(story);
        }

        private static void RefreshRadioDisplay(RadioStory story, DecryptionContext ctx)
        {
            if (story == null || ctx.MessageId == null)
            {
                Debug.LogWarning($"{LogTag}.RefreshRadioDisplay: story or messageId is null");
                return;
            }

            string plaintext = DecryptionRegistry.GetPlaintext(ctx.MessageId);
            string ciphertext = DecryptionRegistry.GetCiphertext(ctx.MessageId);
            if (ciphertext == null)
            {
                Debug.LogWarning($"{LogTag}.RefreshRadioDisplay: ciphertext is null");
                return;
            }

            int totalChars = ciphertext.Length;
            int revealed = DecryptionRegistry.GetProgress(ctx.MessageId);
            string radiomanName = GetRadiomanName(story);

            int displayedChars = Math.Min(ctx.DisplayedChars, plaintext?.Length ?? 0);
            string revealedText = (plaintext ?? "").Substring(0, displayedChars);

            Debug.Log($"{LogTag}.RefreshRadioDisplay: updating display — revealed={revealed}/{totalChars}, displayed={displayedChars}, radioman='{radiomanName}'");

            var newContents = LocalizedString.CreateUnlocalized(BuildDecryptionView(radiomanName, revealed, totalChars, revealedText, ctx.MessageId, MessagePreprocessor.FormatCiphertext(ciphertext), ctx.KeyInfo ?? ""));
            ContentsOverrideField.SetValue(story, newContents);
            OnUpdatedMethod.Invoke(story, null);
        }

        private static string BuildDecryptionView(string radiomanName, int revealed, int totalChars, string revealedText, string messageId, string groupedCiphertext, string keyInfo)
        {
            var sb = new StringBuilder();
            sb.Append($"==== {radiomanName} ====\n");
            if (!string.IsNullOrEmpty(keyInfo))
            {
                sb.Append(keyInfo);
            }
            if (!string.IsNullOrEmpty(groupedCiphertext))
            {
                sb.Append($"<color=#888888><size=75%>{groupedCiphertext}</size></color>\n");
            }
            sb.Append(PatchHelper.BuildProgressBar(revealed, totalChars, 24));
            int percent = revealed * 100 / Math.Max(totalChars, 1);
            sb.Append($"  {percent}%");

            string remaining = PatchHelper.FormatRemainingTime(DecryptionRegistry.GetEstimatedTimeRemaining(messageId));
            if (!string.IsNullOrEmpty(remaining))
            {
                sb.Append($"  <color=#888888>{remaining}</color>");
            }
            sb.Append("\n");
            sb.Append(new string('=', 28));
            sb.Append($"\n{Localization.GetDecryptingLabel()}: {revealed}/{totalChars}\n\n");
            sb.Append(revealedText);
            sb.Append("<color=#00ff00>|</color>");

            return sb.ToString();
        }

        private static string GetRadiomanName(RadioStory story)
        {
            var character = CharacterField.GetValue(story) as PlayableCharacter;
            string name = character?.Name ?? "Radio Operator";
            Debug.Log($"{LogTag}.GetRadiomanName: character={(character != null ? character.Name : "null")} → '{name}'");
            return name;
        }

        private static void RegisterUpdateListener(RadioStory story)
        {
            var eq = ScriptableObjectSingleton.LoadSingleton<ExecutionQueue>();
            if (eq == null)
            {
                Debug.LogError($"{LogTag}.RegisterUpdateListener: ExecutionQueue is null!");
                return;
            }

            if (registeredQueue != null && ReferenceEquals((object)eq, (object)registeredQueue))
            {
                Debug.Log($"{LogTag}.RegisterUpdateListener: already registered");
                return;
            }

            if (registeredQueue != null)
            {
                // обе очереди живы, но разные — снимаем со старой (уничтоженная сравнится с null через Unity-перегрузку)
                try { registeredQueue.RemoveUpdateListener(UpdateDecryption); } catch (Exception e) { Debug.LogWarning($"{LogTag}.RegisterUpdateListener: stale queue remove failed — {e.Message}"); }
                Debug.Log($"{LogTag}.RegisterUpdateListener: ExecutionQueue instance changed, re-registering");
            }

            eq.AddUpdateListener(UpdateDecryption);
            registeredQueue = eq;
            Debug.Log($"{LogTag}.RegisterUpdateListener: registered UpdateDecryption listener");
        }

        private static void RemoveUpdateListener(RadioStory story)
        {
            if (registeredQueue == null)
            {
                Debug.Log($"{LogTag}.RemoveUpdateListener: not registered, nothing to remove");
                return;
            }

            bool hasActive = false;
            foreach (var kv in activeContexts)
            {
                if (kv.Key != null && kv.Key != story)
                {
                    hasActive = true;
                    break;
                }
            }

            if (hasActive)
            {
                Debug.Log($"{LogTag}.RemoveUpdateListener: other active stories still exist, keeping listener");
                return;
            }

            var eq = ScriptableObjectSingleton.LoadSingleton<ExecutionQueue>();
            if (eq != null && ReferenceEquals((object)eq, (object)registeredQueue))
            {
                eq.RemoveUpdateListener(UpdateDecryption);
                Debug.Log($"{LogTag}.RemoveUpdateListener: removed UpdateDecryption listener");
            }
            registeredQueue = null;
        }
    }
}
