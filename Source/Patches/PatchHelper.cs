using System;
using System.Reflection;
using System.Text;
using DWS.Common.InjectionFramework;
using HarmonyLib;
using EnigmaMod;
using UBOAT.Game.Sandbox.Messages;
using UBOAT.Game.Scene.Entities;
using UBOAT.Game.UI;
using UnityEngine;

namespace EnigmaMod.Patches
{
    internal static class PatchHelper
    {
        private const string LogTag = "[EnigmaMod] PatchHelper";

        private static readonly FieldInfo PlayerShipField = AccessTools.Field(typeof(Entity), "playerShip");

        internal const string FilledBlock = "#";
        internal const string EmptyBlock = "-";

        internal static string BuildProgressBar(int filled, int total, int maxBlocks = 20)
        {
            int filledBlocks = Math.Min(filled * maxBlocks / Math.Max(total, 1), maxBlocks);
            int emptyBlocks = maxBlocks - filledBlocks;

            var sb = new StringBuilder();
            sb.Append("<color=#CC7722>");
            for (int i = 0; i < filledBlocks; i++)
                sb.Append(FilledBlock);
            sb.Append("</color>");
            sb.Append("<color=#5A4E3C>");
            for (int i = 0; i < emptyBlocks; i++)
                sb.Append(EmptyBlock);
            sb.Append("</color>");
            return sb.ToString();
        }

        internal static PlayerShip GetPlayerShip()
        {
            return PlayerShipField != null ? PlayerShipField.GetValue(null) as PlayerShip : null;
        }

        internal static bool ShouldEncrypt(IMessage message, PlayerShip playerShip, string source)
        {
            if (message.Sender == playerShip.SandboxEntity)
            {
                EnigmaLog.Info($"{LogTag}.ShouldEncrypt({source}): FALSE — outgoing message");
                return false;
            }

            if (message.Sender == null)
            {
                EnigmaLog.Info($"{LogTag}.ShouldEncrypt({source}): FALSE — message.Sender is null");
                return false;
            }

            if (message.Sender.Country == null)
            {
                EnigmaLog.Info($"{LogTag}.ShouldEncrypt({source}): FALSE — message.Sender.Country is null (senderName='{message.SenderName}')");
                return false;
            }

            if (playerShip.Country == null)
            {
                EnigmaLog.Info($"{LogTag}.ShouldEncrypt({source}): FALSE — playerShip.Country is null");
                return false;
            }

            bool result = message.Sender.Country == playerShip.Country;
            EnigmaLog.Info($"{LogTag}.ShouldEncrypt({source}): {result} (senderCountry={message.Sender.Country.CountryCode}, playerCountry={playerShip.Country.CountryCode})");
            return result;
        }

        internal static int GetRevealedPlaintextChars(string messageId)
        {
            var state = DecryptionRegistry.GetState(messageId);
            if (state == null || state.TotalChars <= 0)
                return 0;

            int revealed = DecryptionRegistry.GetProgress(messageId);
            if (revealed <= 0)
                return 0;

            int plainLen = state.Plaintext?.Length ?? 0;
            int plainRevealed = plainLen * revealed / state.TotalChars;
            EnigmaLog.Info($"{LogTag}.GetRevealedPlaintextChars('{messageId}'): cipherRevealed={revealed}/{state.TotalChars}, plainLen={plainLen}, plainRevealed={plainRevealed}");
            return plainRevealed;
        }

        internal static void ShowNotification() => ShowNotification(Localization.GetDecryptionCompleteMessage());

        internal static void ShowNotification(string text)
        {
            try
            {
                var notificationBar = InjectionFramework.Instance.GetInstance<INotificationBarUI>();
                if (notificationBar != null)
                {
                    notificationBar.OpenNow("", text);
                    EnigmaLog.Info($"{LogTag}.ShowNotification: notification shown — '{text}'");
                }
                else
                {
                    Debug.LogWarning($"{LogTag}.ShowNotification: INotificationBarUI is null");
                }
            }
            catch (Exception e)
            {
                Debug.LogError($"{LogTag}.ShowNotification: exception — {e.Message}");
            }
        }

        internal static string FormatRemainingTime(TimeSpan time)
        {
            if (time == TimeSpan.MaxValue)
                return Localization.GetPausedLabel();
            if (time.TotalSeconds <= 0)
                return "";

            if (time.TotalHours >= 1)
                return $"~{time.Hours}{Localization.GetHoursLabel()} {time.Minutes}{Localization.GetMinutesLabel()}";
            if (time.TotalMinutes >= 1)
                return $"~{time.Minutes}{Localization.GetMinutesLabel()} {time.Seconds}{Localization.GetSecondsLabel()}";
            return $"~{time.Seconds}{Localization.GetSecondsLabel()}";
        }

        internal static string CreateMessageId(IMessage message)
        {
            return message.SenderName + "|" + message.Date.Ticks;
        }
    }
}
