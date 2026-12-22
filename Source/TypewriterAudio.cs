using System;
using DWS.Common.InjectionFramework;
using UBOAT.Game.Core;
using UBOAT.Game.Scene.Audio;
using UnityEngine;

namespace EnigmaMod
{
    public static class TypewriterAudio
    {
        private const string LogTag = "[EnigmaMod] TypewriterAudio";
        private static bool stopFailureLogged;

        public static void PlayTick()
        {
            if (!EnigmaConfig.Current.SoundEnabled || !EnigmaConfig.Current.TickSoundEnabled)
                return;

            try
            {
                var sfx = InjectionFramework.Instance.GetInstance<ISoundEffectsDatabase>();
                sfx?.GetClip("UI Tick")?.Play();
            }
            catch (Exception e)
            {
                Debug.LogWarning($"{LogTag}.PlayTick: failed — {e.Message}");
            }
        }

        public static void Stop()
        {
            try
            {
                var sfx = InjectionFramework.Instance.GetInstance<ISoundEffectsDatabase>();
                sfx?.GetClip("Typewriter")?.Stop();
            }
            catch (Exception e)
            {
                if (!stopFailureLogged)
                {
                    stopFailureLogged = true;
                    Debug.LogWarning($"{LogTag}.Stop: failed — {e.Message}");
                }
            }
        }

        public static void PlayComplete()
        {
            if (!EnigmaConfig.Current.SoundEnabled)
                return;

            try
            {
                var sfx = InjectionFramework.Instance.GetInstance<ISoundEffectsDatabase>();
                var clip = sfx?.GetClip("Notification") ?? sfx?.GetClip("UI Tick");
                clip?.Play();
            }
            catch (Exception e)
            {
                Debug.LogWarning($"{LogTag}.PlayComplete: failed — {e.Message}");
            }
        }
    }
}
