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
using UnityEngine.UI;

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

        private static void ResizeContents(TextMeshProUGUI contents)
        {
            if (contents == null) return;
            contents.rectTransform.sizeDelta = new Vector2(contents.rectTransform.sizeDelta.x, contents.preferredHeight);
            var parent = contents.rectTransform.parent as RectTransform;
            if (parent != null) LayoutRebuilder.ForceRebuildLayoutImmediate(parent);
        }

        internal static void ClearActiveInstances()
        {
            activeInstances.Clear();
            RemoveUpdateListenerIfEmpty();
        }

        [HarmonyPatch(typeof(JournalMessageUI), "Start")]
        [HarmonyPostfix]
        private static void OnStart(JournalMessageUI __instance)
        {
            if (MessageField == null || ContentsField == null)
                return;

            IMessage message = MessageField.GetValue(__instance) as IMessage;
            PlayerShip playerShip = PatchHelper.GetPlayerShip();
            if (message == null || playerShip == null)
            {
                EnigmaLog.Info($"{LogTag}.OnStart: SKIP — message={message != null}, playerShip={playerShip != null}");
                return;
            }

            TextMeshProUGUI contents = ContentsField.GetValue(__instance) as TextMeshProUGUI;
            if (contents == null)
            {
                EnigmaLog.Info($"{LogTag}.OnStart: SKIP — contents TMP field is null");
                return;
            }

            EnigmaLog.Info($"{LogTag}.OnStart: senderName='{message.SenderName}', senderCountry={message.Sender?.Country?.CountryCode ?? "NULL"}, encMethod={message.EncryptionMethod}");

            bool shouldEncrypt = PatchHelper.ShouldEncrypt(message, playerShip, "Journal");
            if (!shouldEncrypt)
                return;

            string rawText = message.GetFormattedContents();
            if (string.IsNullOrEmpty(MessagePreprocessor.PreprocessForWire(rawText)))
            {
                contents.text = UI.FunkraumEnigma.EmptyTraffic;
                return;
            }
            string messageId = PatchHelper.CreateMessageId(message);
            var ctx = new JournalContext { MessageId = messageId };

            var traffic=NativeRadioArrivalPatch.Read(message,messageId,rawText);
            var saved=DecryptionRegistry.GetState(messageId);
            string ciphertext=traffic.Ciphertext;
            ctx.Ciphertext = ciphertext;
            ctx.KeyInfo = EnigmaKeyDescription.Get(traffic.Key,traffic.Positions);
            ctx.GroupedCiphertext = MessagePreprocessor.FormatCiphertext(ciphertext);

            EnigmaLog.Info($"{LogTag}.OnStart: rawLen={rawText.Length}, ciphertextLen={ciphertext.Length}, messageId='{messageId}'");

            DecryptionRegistry.Init();
            if (!DecryptionRegistry.IsDecrypted(messageId) && UI.FunkraumEnigma.ManualTraffic(ciphertext, saved))
            {
                activeInstances.Remove(__instance);
                bool offered = UI.FunkraumEnigma.OfferRadiogram(traffic);
                contents.text = UI.FunkraumEnigma.ReceptionNotice(messageId, offered);
                ResizeContents(contents);
                return;
            }

            if (!DecryptionRegistry.IsDecrypted(messageId))
            {
                activeInstances[__instance] = ctx;
                string legacyHeader = UI.FunkraumEnigma.LegacyNotice() + ctx.KeyInfo;

                int revealed = DecryptionRegistry.GetProgress(messageId);

                if (revealed <= 0)
                {
                    EnigmaLog.Info($"{LogTag}.OnStart: showing ENCRYPTED (no progress yet)");
                    contents.text = $"{legacyHeader}<color=#888888><size=75%>{ctx.GroupedCiphertext}</size></color>\n\n<color=#888888>{Localization.GetUndecryptedLabel()}</color>";
                }
                else if (revealed >= ciphertext.Length)
                {
                    EnigmaLog.Info($"{LogTag}.OnStart: showing DECRYPTED (progress complete)");
                    ctx.DisplayedChars = rawText.Length;
                    activeInstances.Remove(__instance);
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
                    contents.text = $"{legacyHeader}<color=#888888><size=75%>{ctx.GroupedCiphertext}</size></color>\n\n{bar}  {percent}%{eta}\n{new string('=', 28)}\n{Localization.GetDecryptingLabel()}: {revealed}/{ciphertext.Length}\n\n{revealedText}<color=#E6B84C>|</color>";
                }

                if (activeInstances.ContainsKey(__instance))
                    RegisterUpdateListener();
            }
            else
            {
                activeInstances.Remove(__instance);
                string plaintext = DecryptionRegistry.GetPlaintext(messageId);
                EnigmaLog.Info($"{LogTag}.OnStart: already decrypted — plaintextLen={plaintext?.Length ?? 0}");
                if (plaintext != null)
                    contents.text = $"{ctx.KeyInfo}==== {Localization.GetDecryptedLabel()} ====\n{plaintext}";
            }

            ResizeContents(contents);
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
                EnigmaLog.Info($"{LogTag}.RegisterUpdateListener: ExecutionQueue instance changed, re-registering");
            }

            eq.AddUpdateListener(UpdateDecryption);
            registeredQueue = eq;
            EnigmaLog.Info($"{LogTag}.RegisterUpdateListener: registered");
        }

        private static void RemoveUpdateListenerIfEmpty()
        {
            if (registeredQueue == null || activeInstances.Count > 0)
                return;

            var eq = ScriptableObjectSingleton.LoadSingleton<ExecutionQueue>();
            if (eq != null && ReferenceEquals((object)eq, (object)registeredQueue))
            {
                eq.RemoveUpdateListener(UpdateDecryption);
                EnigmaLog.Info($"{LogTag}.RemoveUpdateListenerIfEmpty: removed");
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
                        ResizeContents(contents);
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
                bool advanced = false;
                if (EnigmaConfig.Current.PerCharAnimation)
                {
                    if (ctx.DisplayedChars < targetChars)
                    {
                        ctx.DisplayedChars++;
                        advanced = true;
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
                    if (advanced) TypewriterAudio.PlayTick();
                    var tmpContents = ContentsField != null ? ContentsField.GetValue(instance) as TextMeshProUGUI : null;
                    if (tmpContents != null)
                    {
                        string legacyHeader = UI.FunkraumEnigma.LegacyNotice() + ctx.KeyInfo;
                        tmpContents.text = $"{legacyHeader}<color=#888888><size=75%>{MessagePreprocessor.FormatCiphertext(state.Ciphertext)}</size></color>\n\n{bar}  {percent}%{eta}\n{new string('=', 28)}\n{Localization.GetDecryptingLabel()}: {progress}/{state.TotalChars}\n\n{revealedText}<color=#E6B84C>|</color>";
                        ResizeContents(tmpContents);
                    }
                }
                else if (ctx.DisplayedChars % 5 == 1)
                {
                    EnigmaLog.Info($"{LogTag}.UpdateDecryption: throttled refresh (skip), displayedChars={ctx.DisplayedChars}/{targetChars}, elapsedMs={(now - ctx.LastRefreshTick) / 10000}");
                }
            }

            foreach (var key in toRemove)
                activeInstances.Remove(key);
            RemoveUpdateListenerIfEmpty();
        }
    }
}
