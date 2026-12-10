using System;
using System.Collections.Generic;
using System.Reflection;
using DWS.Common.InjectionFramework;
using HarmonyLib;
using TMPro;
using UBOAT.Game.Core;
using UBOAT.Game.Sandbox.Messages;
using UBOAT.Game.Scene.Entities;
using UBOAT.Game.UI.Journal;
using UnityEngine;

namespace EnigmaMod.Patches
{
    [HarmonyPatch]
    internal static class JournalMessageUIPatch
    {
        private class JournalContext
        {
            public string MessageId;
            public string Ciphertext;
            public string GroupedCiphertext;
            public int DisplayedChars;
            public long LastRefreshTick;
            public string KeyInfo;
        }

        private static readonly FieldInfo MessageField = AccessTools.Field(typeof(JournalMessageUI), "message");
        private static readonly FieldInfo ContentsField = AccessTools.Field(typeof(JournalMessageUI), "contents");

        private static readonly Dictionary<JournalMessageUI, JournalContext> activeInstances = new Dictionary<JournalMessageUI, JournalContext>();
        // ExecutionQueue пересоздаётся при смене сцены — трекаем инстанс, а не булев флаг.
        private static ExecutionQueue registeredQueue;

        private const string LogTag = "[EnigmaMod] JournalMessageUIPatch";

        [HarmonyPatch(typeof(JournalMessageUI), "Start")]
        [HarmonyPostfix]
        private static void OnStart(JournalMessageUI __instance)
        {
            IMessage clickMsg = MessageField.GetValue(__instance) as IMessage;
            if (clickMsg != null)
            {
                string clickMsgId = PatchHelper.CreateMessageId(clickMsg);
                bool clickDecrypted = DecryptionRegistry.IsDecrypted(clickMsgId);
                int clickProgress = DecryptionRegistry.GetProgress(clickMsgId);
                Debug.Log($"{LogTag}[CLICK] OnStart: messageId='{clickMsgId}', isDecrypted={clickDecrypted}, progress={clickProgress}");
            }

            PlayerShip playerShip = PatchHelper.GetPlayerShip();
            IMessage message = MessageField.GetValue(__instance) as IMessage;
            if (message == null || playerShip == null)
            {
                Debug.Log($"{LogTag}.OnStart: SKIP — message={message != null}, playerShip={playerShip != null}");
                return;
            }

            TextMeshProUGUI contents = ContentsField.GetValue(__instance) as TextMeshProUGUI;
            if (contents == null)
            {
                Debug.Log($"{LogTag}.OnStart: SKIP — contents TMP field is null");
                return;
            }

            Debug.Log($"{LogTag}.OnStart: senderName='{message.SenderName}', senderCountry={message.Sender?.Country?.CountryCode ?? "NULL"}, encMethod={message.EncryptionMethod}");

            bool shouldEncrypt = PatchHelper.ShouldEncrypt(message, playerShip, "Journal");
            if (!shouldEncrypt)
                return;

            string rawText = message.GetFormattedContents();
            string preprocessed = MessagePreprocessor.Preprocess(rawText);
            string messageId = PatchHelper.CreateMessageId(message);
            var ctx = new JournalContext { MessageId = messageId };

            var daily = DailyKey.ForDate(message.Date.Year, message.Date.Month, message.Date.Day);
            var key = daily.ToEnigmaKey();
            string positions = DailyKey.PositionsForMessage(messageId, key.RotorCount);
            var saved = DecryptionRegistry.GetState(messageId);
            string ciphertext = saved?.Ciphertext;
            if (ciphertext != null)
            {
                string original = string.IsNullOrEmpty(saved.Plaintext) ? preprocessed : MessagePreprocessor.Preprocess(saved.Plaintext);
                key = daily.KeyForStoredCiphertext(original, messageId, ciphertext, out positions);
                Debug.Log($"{LogTag}.OnStart: ciphertext from registry, len={ciphertext.Length}");
            }
            else
            {
                Debug.Log($"{LogTag}.OnStart: ciphertext from re-encrypt");
                var state = EnigmaCipherEngine.CreateState(key, positions);
                ciphertext = EnigmaCipherEngine.Process(preprocessed, state);
            }

            ctx.Ciphertext = ciphertext;
            ctx.KeyInfo = EnigmaKeyDescription.Get(key, positions);
            ctx.GroupedCiphertext = MessagePreprocessor.FormatCiphertext(ciphertext);

            Debug.Log($"{LogTag}.OnStart: rawLen={rawText.Length}, ciphertextLen={ciphertext.Length}, messageId='{messageId}'");

            DecryptionRegistry.Init();
            activeInstances[__instance] = ctx;

            if (!DecryptionRegistry.IsDecrypted(messageId))
            {
                if (DecryptionRegistry.GetState(messageId) == null)
                {
                    DecryptionRegistry.StartDecryption(messageId, ciphertext.Length, ciphertext, rawText);
                    TypewriterAudio.PlayStart();
                }

                int revealed = DecryptionRegistry.GetProgress(messageId);

                if (revealed <= 0)
                {
                    Debug.Log($"{LogTag}.OnStart: showing ENCRYPTED (no progress yet)");
                    contents.text = $"{ctx.KeyInfo}<color=#888888><size=75%>{ctx.GroupedCiphertext}</size></color>\n\n<color=#888888>{Localization.GetUndecryptedLabel()}</color>";
                }
                else if (revealed >= ciphertext.Length)
                {
                    Debug.Log($"{LogTag}.OnStart: showing DECRYPTED (progress complete)");
                    ctx.DisplayedChars = rawText.Length;
                    contents.text = $"{ctx.KeyInfo}==== {Localization.GetDecryptedLabel()} ====\n{rawText}";
                }
                else
                {
                    int percent = revealed * 100 / ciphertext.Length;
                    int plainRevealed = PatchHelper.GetRevealedPlaintextChars(messageId);
                    string revealedText = rawText.Substring(0, Math.Min(plainRevealed, rawText.Length));
                    ctx.DisplayedChars = plainRevealed;
                    string bar = PatchHelper.BuildProgressBar(revealed, ciphertext.Length);
                    string remaining = PatchHelper.FormatRemainingTime(DecryptionRegistry.GetEstimatedTimeRemaining(messageId));
                    string eta = string.IsNullOrEmpty(remaining) ? "" : $"  <color=#888888>{remaining}</color>";
                    contents.text = $"{ctx.KeyInfo}<color=#888888><size=75%>{ctx.GroupedCiphertext}</size></color>\n\n{bar}  {percent}%{eta}\n{new string('=', 28)}\n{Localization.GetDecryptingLabel()}: {revealed}/{ciphertext.Length}\n\n{revealedText}<color=#00ff00>|</color>";
                }

                RegisterUpdateListener();
            }
            else
            {
                string plaintext = DecryptionRegistry.GetPlaintext(messageId);
                Debug.Log($"{LogTag}.OnStart: already decrypted — plaintextLen={plaintext?.Length ?? 0}");
                if (plaintext != null)
                    contents.text = $"{ctx.KeyInfo}==== {Localization.GetDecryptedLabel()} ====\n{plaintext}";
            }

            contents.rectTransform.sizeDelta = new Vector2(contents.rectTransform.sizeDelta.x, contents.preferredHeight);
        }

        private static void RegisterUpdateListener()
        {
            var eq = ScriptableObjectSingleton.LoadSingleton<ExecutionQueue>();
            if (eq == null)
            {
                Debug.LogError($"{LogTag}.RegisterUpdateListener: ExecutionQueue is null!");
                return;
            }

            if (registeredQueue != null && ReferenceEquals((object)eq, (object)registeredQueue))
                return;

            if (registeredQueue != null)
            {
                try { registeredQueue.RemoveUpdateListener(UpdateDecryption); } catch (Exception e) { Debug.LogWarning($"{LogTag}.RegisterUpdateListener: stale queue remove failed — {e.Message}"); }
                Debug.Log($"{LogTag}.RegisterUpdateListener: ExecutionQueue instance changed, re-registering");
            }

            eq.AddUpdateListener(UpdateDecryption);
            registeredQueue = eq;
            Debug.Log($"{LogTag}.RegisterUpdateListener: registered");
        }

        private static void RemoveUpdateListenerIfEmpty()
        {
            if (registeredQueue == null || activeInstances.Count > 0)
                return;

            var eq = ScriptableObjectSingleton.LoadSingleton<ExecutionQueue>();
            if (eq != null && ReferenceEquals((object)eq, (object)registeredQueue))
            {
                eq.RemoveUpdateListener(UpdateDecryption);
                Debug.Log($"{LogTag}.RemoveUpdateListenerIfEmpty: removed");
            }
            registeredQueue = null;
        }

        private static void UpdateDecryption()
        {
            if (activeInstances.Count == 0)
                return;

            var toRemove = new List<JournalMessageUI>();

            foreach (var kv in activeInstances)
            {
                var instance = kv.Key;
                var ctx = kv.Value;
                var messageId = ctx.MessageId;

                if (instance == null)
                {
                    toRemove.Add(kv.Key);
                    continue;
                }

                if (DecryptionRegistry.IsDecrypted(messageId))
                {
                    string plaintext = DecryptionRegistry.GetPlaintext(messageId);
                    var contents = ContentsField.GetValue(instance) as TextMeshProUGUI;
                    if (contents != null && plaintext != null)
                    {
                        ctx.DisplayedChars = plaintext.Length;
                        contents.text = $"{ctx.KeyInfo}==== {Localization.GetDecryptedLabel()} ====\n{plaintext}";
                        contents.rectTransform.sizeDelta = new Vector2(contents.rectTransform.sizeDelta.x, contents.preferredHeight);
                        TypewriterAudio.PlayComplete();
                    }
                    toRemove.Add(kv.Key);
                    continue;
                }

                int progress = DecryptionRegistry.GetProgress(messageId);
                if (progress <= 0)
                    continue;

                var state = DecryptionRegistry.GetState(messageId);
                if (state == null) continue;

                int percent = progress * 100 / Math.Max(state.TotalChars, 1);
                int targetChars = PatchHelper.GetRevealedPlaintextChars(messageId);
                string bar = PatchHelper.BuildProgressBar(progress, state.TotalChars);
                string remaining = PatchHelper.FormatRemainingTime(DecryptionRegistry.GetEstimatedTimeRemaining(messageId));
                string eta = string.IsNullOrEmpty(remaining) ? "" : $"  <color=#888888>{remaining}</color>";

                int displayChars;
                if (EnigmaConfig.Current.PerCharAnimation)
                {
                    if (ctx.DisplayedChars < targetChars)
                    {
                        ctx.DisplayedChars++;
                        TypewriterAudio.PlayTick();
                    }
                    displayChars = ctx.DisplayedChars;
                }
                else
                {
                    ctx.DisplayedChars = targetChars;
                    displayChars = targetChars;
                }

                string revealedText = (state.Plaintext ?? "").Substring(0, Math.Min(displayChars, state.Plaintext?.Length ?? 0));

                long now = DateTime.UtcNow.Ticks;
                if (!EnigmaConfig.Current.PerCharAnimation || now - ctx.LastRefreshTick >= 500000)
                {
                    ctx.LastRefreshTick = now;
                    var tmpContents = ContentsField.GetValue(instance) as TextMeshProUGUI;
                    if (tmpContents != null)
                    {
                        tmpContents.text = $"{ctx.KeyInfo}<color=#888888><size=75%>{MessagePreprocessor.FormatCiphertext(state.Ciphertext)}</size></color>\n\n{bar}  {percent}%{eta}\n{new string('=', 28)}\n{Localization.GetDecryptingLabel()}: {progress}/{state.TotalChars}\n\n{revealedText}<color=#00ff00>|</color>";
                        tmpContents.rectTransform.sizeDelta = new Vector2(tmpContents.rectTransform.sizeDelta.x, tmpContents.preferredHeight);
                    }
                }
                else if (ctx.DisplayedChars % 5 == 1)
                {
                    Debug.Log($"{LogTag}.UpdateDecryption: throttled refresh (skip), displayedChars={ctx.DisplayedChars}/{targetChars}, elapsedMs={(now - ctx.LastRefreshTick) / 10000}");
                }
            }

            foreach (var key in toRemove)
                activeInstances.Remove(key);
            RemoveUpdateListenerIfEmpty();
        }
    }
}
