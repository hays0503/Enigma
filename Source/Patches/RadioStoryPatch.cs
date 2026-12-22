using System;
using System.Collections.Generic;
using System.Reflection;
using System.Text;
using DWS.Common.InjectionFramework;
using HarmonyLib;
using UBOAT.Game.Core;
using UBOAT.Game.Core.Data;
using UBOAT.Game.Sandbox;
using UBOAT.Game.Core.Time;
using UBOAT.Game.Sandbox.Messages;
using UBOAT.Game.Scene;
using UBOAT.Game.Scene.Characters;
using UBOAT.Game.Scene.Entities;
using UBOAT.Game.Scene.Stories;
using UBOAT.Game.Scene.Tasks;
using System.Runtime.CompilerServices;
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
            public Transmission Traffic;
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

        internal static void ClearActiveContexts()
        {
            activeContexts.Clear();
            if (registeredQueue != null)
            {
                try { registeredQueue.RemoveUpdateListener(UpdateDecryption); } catch { }
                registeredQueue = null;
            }
        }

        [HarmonyPatch(typeof(RadioStory), "GetFormattedMessageContents")]
        [HarmonyPostfix]
        private static void OnGetFormattedMessageContents(ref LocalizedString __result, IMessage message, RadioStory __instance)
        {
            PlayerShip playerShip = PatchHelper.GetPlayerShip();
            if (message == null || __result == null || playerShip == null)
            {
                EnigmaLog.Info($"{LogTag}.GetFormattedMessageContents: SKIP — message={message != null}, playerShip={playerShip != null}");
                return;
            }

            string msgId = PatchHelper.CreateMessageId(message);
            bool isDecrypted = DecryptionRegistry.IsDecrypted(msgId);
            int progress = DecryptionRegistry.GetProgress(msgId);
            EnigmaLog.Info($"{LogTag}[CLICK] GetFormattedMessageContents: messageId='{msgId}', isDecrypted={isDecrypted}, progress={progress}");

            EnigmaLog.Info($"{LogTag}.GetFormattedMessageContents: senderName='{message.SenderName}', senderCountry={message.Sender?.Country?.CountryCode ?? "NULL"}, encMethod={message.EncryptionMethod}");

            bool shouldEncrypt = PatchHelper.ShouldEncrypt(message, playerShip, "RadioStory");
            EnigmaLog.Info($"{LogTag}.GetFormattedMessageContents: shouldEncrypt={shouldEncrypt}");

            if (!shouldEncrypt)
                return;

            // The receiver and journal share the same body without the display title.
            string rawText = message.GetFormattedContents();
            if (string.IsNullOrEmpty(rawText)) rawText = __result;
            if (string.IsNullOrEmpty(MessagePreprocessor.PreprocessForWire(rawText)))
            {
                __result = LocalizedString.CreateUnlocalized(UI.FunkraumEnigma.EmptyTraffic);
                return;
            }
            string messageId = PatchHelper.CreateMessageId(message);
            var ctx = GetOrCreateContext(__instance, messageId);

            if(ctx.Traffic==null)
            {
                ctx.Traffic=NativeRadioArrivalPatch.Read(message,messageId,rawText);
                ctx.KeyInfo=EnigmaKeyDescription.Get(ctx.Traffic.Key,ctx.Traffic.Positions);
                ctx.Ciphertext=ctx.Traffic.Ciphertext;
            }
            string ciphertext=ctx.Ciphertext;

            string grouped = MessagePreprocessor.FormatCiphertext(ciphertext);

            EnigmaLog.Info($"{LogTag}.GetFormattedMessageContents: rawLen={rawText?.Length ?? 0}, ciphertextLen={ciphertext?.Length ?? 0}, messageId='{messageId}'");

            if (!DecryptionRegistry.IsDecrypted(messageId))
            {
                if (UI.FunkraumEnigma.ManualTraffic(ciphertext, DecryptionRegistry.GetState(messageId)))
                {
                    bool offered = UI.FunkraumEnigma.OfferRadiogram(ctx.Traffic);
                    __result = LocalizedString.CreateUnlocalized(UI.FunkraumEnigma.ReceptionNotice(messageId, offered));
                    return;
                }
                string legacyKeyInfo = UI.FunkraumEnigma.LegacyNotice() +
                    ctx.KeyInfo;

                int revealed = DecryptionRegistry.GetProgress(messageId);
                ctx.LastRevealed = revealed;
                string radiomanName = GetRadiomanName(__instance);

                EnigmaLog.Info($"{LogTag}.GetFormattedMessageContents: showing decryption view — revealed={revealed}/{ciphertext.Length}, radioman='{radiomanName}'");

                int plainRevealed = PatchHelper.GetRevealedPlaintextChars(messageId);
                string revealedText = (rawText ?? "").Substring(0, Math.Min(plainRevealed, rawText?.Length ?? 0));
                ctx.DisplayedChars = plainRevealed;

                __result = LocalizedString.CreateUnlocalized(BuildDecryptionView(radiomanName, revealed, ciphertext.Length, revealedText, messageId, grouped, legacyKeyInfo));

                RegisterUpdateListener(__instance);
            }
            else
            {
                string plaintext = DecryptionRegistry.GetPlaintext(messageId);
                EnigmaLog.Info($"{LogTag}.GetFormattedMessageContents: already decrypted — plaintextLen={plaintext?.Length ?? 0}");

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
            EnigmaLog.Info($"{LogTag}.OnStopped: cleaning up context for instance {__instance.GetHashCode()}");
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
                    ctx.Traffic = null;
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
            if (StoryPlayerField == null) return;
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
                    EnigmaLog.Info($"{LogTag}.UpdateDecryption: detected decryption completion (lastRevealed={ctx.LastRevealed} → {revealed})");
                    ctx.LastRevealed = revealed;
                    ShowDecryptedAndCleanup(activeStory, ctx);
                }
                return;
            }

            // Only a decryption begun by an old release runs on a timer. A part already in the log
            // must not be shown as progress of its dispatch.
            var state = DecryptionRegistry.GetState(ctx.MessageId);
            if (state == null || state.Net != Network.Legacy) return;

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

                    long now = DateTime.UtcNow.Ticks;
                    if (now - ctx.LastRefreshTick >= 500000)
                    {
                        ctx.LastRefreshTick = now;
                        TypewriterAudio.PlayTick();
                        RefreshRadioDisplay(activeStory, ctx);
                    }
                    else if (ctx.DisplayedChars % 5 == 1)
                    {
                        EnigmaLog.Info($"{LogTag}.UpdateDecryption: throttled refresh (skip), displayedChars={ctx.DisplayedChars}/{targetChars}, elapsedMs={(now - ctx.LastRefreshTick) / 10000}");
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
            EnigmaLog.Info($"{LogTag}.ShowDecryptedAndCleanup: showing DECRYPTED, plaintextLen={plaintext?.Length ?? 0}");

            string keyInfo = ctx.KeyInfo ?? "";
            var newContents = LocalizedString.CreateUnlocalized(
                $"{keyInfo}==== {Localization.GetDecryptedLabel()} ====\n{plaintext}"
            );
            if (ContentsOverrideField != null) ContentsOverrideField.SetValue(story, newContents);
            if (OnUpdatedMethod != null) OnUpdatedMethod.Invoke(story, null);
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

            EnigmaLog.Info($"{LogTag}.RefreshRadioDisplay: updating display — revealed={revealed}/{totalChars}, displayed={displayedChars}, radioman='{radiomanName}'");

            string legacyKeyInfo = UI.FunkraumEnigma.LegacyNotice() + (ctx.KeyInfo ?? "");
            var newContents = LocalizedString.CreateUnlocalized(BuildDecryptionView(radiomanName, revealed, totalChars, revealedText, ctx.MessageId, MessagePreprocessor.FormatCiphertext(ciphertext), legacyKeyInfo));
            if (ContentsOverrideField != null) ContentsOverrideField.SetValue(story, newContents);
            if (OnUpdatedMethod != null) OnUpdatedMethod.Invoke(story, null);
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
            sb.Append("<color=#E6B84C>|</color>");

            return sb.ToString();
        }

        private static string GetRadiomanName(RadioStory story)
        {
            var character = CharacterField != null ? CharacterField.GetValue(story) as PlayableCharacter : null;
            string name = character?.Name ?? Localization.GetRadioOperatorFallback();
            EnigmaLog.Info($"{LogTag}.GetRadiomanName: character={(character != null ? character.Name : "null")} → '{name}'");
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
                EnigmaLog.Info($"{LogTag}.RegisterUpdateListener: already registered");
                return;
            }

            if (registeredQueue != null)
            {
                // обе очереди живы, но разные — снимаем со старой (уничтоженная сравнится с null через Unity-перегрузку)
                try { registeredQueue.RemoveUpdateListener(UpdateDecryption); } catch (Exception e) { Debug.LogWarning($"{LogTag}.RegisterUpdateListener: stale queue remove failed — {e.Message}"); }
                EnigmaLog.Info($"{LogTag}.RegisterUpdateListener: ExecutionQueue instance changed, re-registering");
            }

            eq.AddUpdateListener(UpdateDecryption);
            registeredQueue = eq;
            EnigmaLog.Info($"{LogTag}.RegisterUpdateListener: registered UpdateDecryption listener");
        }

        private static void RemoveUpdateListener(RadioStory story)
        {
            if (registeredQueue == null)
            {
                EnigmaLog.Info($"{LogTag}.RemoveUpdateListener: not registered, nothing to remove");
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
                EnigmaLog.Info($"{LogTag}.RemoveUpdateListener: other active stories still exist, keeping listener");
                return;
            }

            var eq = ScriptableObjectSingleton.LoadSingleton<ExecutionQueue>();
            if (eq != null && ReferenceEquals((object)eq, (object)registeredQueue))
            {
                eq.RemoveUpdateListener(UpdateDecryption);
                EnigmaLog.Info($"{LogTag}.RemoveUpdateListener: removed UpdateDecryption listener");
            }
            registeredQueue = null;
        }
    }

    // Observe genuine arrivals in the player's native journal. Rendering and localisation
    // happen in the desk's Unity update, never on the simulation's writer thread.
    [HarmonyPatch]
    internal static class NativeRadioArrivalPatch
    {
        private sealed class Arrival
        {
            public readonly Journal Journal;
            public readonly IMessage Message;
            public Arrival(Journal journal,IMessage message){Journal=journal;Message=message;}
        }

        private static volatile Journal listeningJournal;
        private static PlayerCareer career;
        private static IRadioTransmissionsRegister radio;
        // RadioUsageAction replaces IMessage.Date with the reception time. Keep the
        // original dispatch stamp without retaining unreceived broadcasts or touching game saves.
        private sealed class Dispatch
        {
            internal DateTime Sent;
            internal Network Net;
        }
        private static readonly ConditionalWeakTable<IMessage,Dispatch> dispatches=
            new ConditionalWeakTable<IMessage,Dispatch>();

        private static bool Attache(IMessage message) =>
            message.SenderName=="Tokyo" || message.SenderName=="Tokio";

        private static void OnTransmission(RadioTransmission transmission)
        {
            if(transmission?.Messages==null || transmission.Messages.Length==0) return;
            lock(assignments)
            {
                if(clock==null || career==null) return;
                var sent=clock.CurrentDateTime;
                foreach(var message in transmission.Messages)
                {
                    if(message==null || dispatches.TryGetValue(message,out _)) continue;
                    dispatches.Add(message,new Dispatch {Sent=sent,
                        Net=NavalSchedule.Resolve(career.FlotillaDock?.Name,sent,Attache(message))});
                }
            }
        }

        internal static Network CurrentNetwork => clock==null ? Network.Legacy :
            NavalSchedule.Resolve(career?.FlotillaDock?.Name,clock.CurrentDateTime);
        private static GameTime clock;
        private static readonly List<KeyValuePair<DateTime,string>> assignments=new List<KeyValuePair<DateTime,string>>();
        private static readonly HashSet<IMessage> replay=new HashSet<IMessage>();
        private static bool restoringJournal;

        internal static void OnSaveLoaded()
        {
            replay.Clear();
            restoringJournal=true;
        }

        private static void DockChanged()
        {
            lock(assignments)
                if(clock!=null && career!=null) assignments.Add(new KeyValuePair<DateTime,string>(clock.CurrentDateTime,career.FlotillaDock?.Name));
        }

        private static string DockAt(DateTime sent)
        {
            lock(assignments)
            {
                for(int i=assignments.Count-1;i>=0;i--)
                    if(assignments[i].Key<=sent) return assignments[i].Value;
            }
            return career?.FlotillaDock?.Name;
        }

        internal static Network NetworkAt(DateTime sent,bool attache=false) =>
            NavalSchedule.Resolve(DockAt(sent),sent,attache);

        internal static float WaveAt(DateTime sent,Network net) =>
            NavalSchedule.Wave(DockAt(sent),sent,net==Network.Aegir);

        // Contact reports, calls for help and attack orders are urgent. An order of a mission is
        // addressed to this boat; everything else goes to all of them and is only signed.
        private static Heading HeadingOf(IMessage message)
        {
            string name=(message as BasicMessage)?.MessageName ?? "";
            bool order=message.Mission!=null && message.Sender!=null && message.Sender==message.Sender.Country?.Headquarters?.SandboxEntity;
            return new Heading
            {
                Routine=message.Priority==MessagePriority.RoutineMessage,
                Urgent=message.Priority==MessagePriority.HighPriority || name=="Convoy Attack" ||
                    name.StartsWith("AllyNeedsHelpEvent.",StringComparison.Ordinal) ||
                    name.StartsWith("SinkShipMission.RouteUpdate.",StringComparison.Ordinal) ||
                    name.EndsWith(".UnderAttack",StringComparison.Ordinal) ||
                    message is GroupReportMessage report && report.MessageName.StartsWith("Convoy Spotted",StringComparison.Ordinal),
                To=order ? career?.PlayerRadioName ?? "" : "",
                From=SenderOf(message)
            };
        }

        // The name the journal shows: "Berlin" is the staff ashore.
        private static string SenderOf(IMessage message)
        {
            string name=message.SenderName ?? "";
            if(name=="Berlin") return message.Date>new DateTime(1939,9,19) ? "BdU" : "FdU";
            return name.Length==0 ? "" : ScriptableObjectSingleton.LoadSingleton<Locale>().RetrieveString("Entities/"+name,name);
        }

        internal static Transmission Read(IMessage message,string id,string raw)
        {
            var saved=DecryptionRegistry.GetState(id);
            var sent=message.Date;
            var net=Network.Legacy;
            if(saved==null && !replay.Contains(message))
            {
                if(dispatches.TryGetValue(message,out var dispatch))
                {
                    sent=dispatch.Sent;
                    net=dispatch.Net;
                }
                else if(sent.Year>1) net=NetworkAt(sent,Attache(message));
            }
            var t=Transmission.Read(id,sent,net,raw,DecryptionRegistry.GetState,HeadingOf(message));
            if(saved==null && net!=Network.Legacy)
                DecryptionRegistry.RememberTransmission(t);
            return t;
        }

        private static readonly System.Collections.Concurrent.ConcurrentQueue<Arrival> pending =
            new System.Collections.Concurrent.ConcurrentQueue<Arrival>();
        internal static bool HasPending => !pending.IsEmpty;

        [HarmonyPatch(typeof(Journal), "AddMessage")]
        [HarmonyPostfix]
        private static void OnAdded(Journal __instance,IMessage message)
        {
            var journal=listeningJournal;
            if(journal!=null && ReferenceEquals(journal,__instance) && message!=null)
                pending.Enqueue(new Arrival(journal,message));
        }

        internal static void Bind(PlayerShip ship)
        {
            var journal=ship!=null && ship.SandboxEntity!=null ? ship.SandboxEntity.Journal : null;
            if(ReferenceEquals(journal,listeningJournal))return;
            listeningJournal=null;
            if(career!=null) career.FlotillaDockChanged-=DockChanged;
            if(radio!=null) radio.TransmissionAdded-=OnTransmission;
            radio=journal==null ? null : InjectionFramework.Instance.GetInstance<IRadioTransmissionsRegister>();
            lock(assignments)
            {
                assignments.Clear();
                career=journal==null ? null : InjectionFramework.Instance.GetInstance<PlayerCareer>();
                clock=journal==null ? null : InjectionFramework.Instance.GetInstance<GameTime>();
                if(career!=null && clock!=null)
                {
                    assignments.Add(new KeyValuePair<DateTime,string>(DateTime.MinValue,career.FlotillaDock?.Name));
                    career.FlotillaDockChanged+=DockChanged;
                    if(radio!=null) radio.TransmissionAdded+=OnTransmission;
                }
            }
            Arrival discarded;
            while(pending.TryDequeue(out discarded)){}
            listeningJournal=journal;
            // On a fresh start a broadcast may precede installation of the desk.
            // Only a real SavesManager.Loaded snapshot can contain pre-network mail.
            // Replay through the same filter, in Pump's small batches. A live arrival
            // during the snapshot is harmless: the desk indexes traffic by message id.
            if (journal != null)
                foreach (var message in journal.Messages.ToArray())
                {
                    if(message==null) continue;
                    if(restoringJournal) replay.Add(message);
                    OnAdded(journal, message);
                }
            if(journal!=null) restoringJournal=false;
        }

        // Resume the selected draft immediately, even at the end of a long queue.
        // Only the original message in the player's current journal is eligible.
        internal static void Reopen(PlayerShip ship, string id)
        {
            var journal = listeningJournal;
            if (journal == null || ship == null || ship.SandboxEntity == null ||
                !ReferenceEquals(journal, ship.SandboxEntity.Journal)) return;
            string dispatch = Transmission.Dispatch(id);
            var message = journal.Messages.Find(m => m != null && PatchHelper.CreateMessageId(m) == dispatch);
            if (message != null) Offer(message, ship);
        }

        private static void Offer(IMessage message, PlayerShip ship)
        {
            if (!PatchHelper.ShouldEncrypt(message, ship, "NativeRadioArrival")) return;
            string id = PatchHelper.CreateMessageId(message);
            if (string.IsNullOrEmpty(id)) return;
            var saved=DecryptionRegistry.GetState(id);
            if(saved!=null && (saved.Net==Network.Legacy || DecryptionRegistry.IsDecrypted(id))) return;
            string body = message.GetFormattedContents();
            if (saved==null && string.IsNullOrEmpty(MessagePreprocessor.PreprocessForWire(body))) return;
            if (UI.FunkraumEnigma.OfferRadiogram(Read(message,id,body)))
                EnigmaLog.Info("[EnigmaMod] Native Enigma radiogram queued, id=" + id);
        }

        internal static void Pump(PlayerShip ship)
        {
            for(int n=0;n<8;n++)
            {
                Arrival item;
                if(!pending.TryDequeue(out item))return;
                if(!ReferenceEquals(item.Journal,listeningJournal))continue;
                try
                {
                    var message=item.Message;
                    // Weather broadcasts use Raw in UBOAT. They already go through the manual
                    // workflow in the journal, so receive them on air even when it stays shut.
                    if (message is WeatherMessage || (message.EncryptionMethod & EncryptionMethod.Enigma) != 0)
                        Offer(message, ship);
                }
                catch(Exception e)
                {
                    Debug.LogWarning("[EnigmaMod] Native Enigma radiogram could not be queued: "+e.GetType().Name+": "+e.Message);
                }
            }
        }
    }
}
