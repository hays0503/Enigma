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

        public static void PlayStart()
        {
            if (!EnigmaConfig.Current.SoundEnabled)
                return;

            try
            {
                var sfx = InjectionFramework.Instance.GetInstance<ISoundEffectsDatabase>();
                sfx?.GetClip("Typewriter")?.Play();
                Debug.Log($"{LogTag}.PlayStart: played Typewriter sound");
            }
            catch (Exception e)
            {
                Debug.LogWarning($"{LogTag}.PlayStart: failed — {e.Message}");
            }
        }

        public static void PlayTick()
        {
            if (!EnigmaConfig.Current.TickSoundEnabled)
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
            catch
            {
                // clip type may not support Stop() — sounds are short, they'll stop naturally
            }
        }

        public static void PlayComplete()
        {
            if (!EnigmaConfig.Current.SoundEnabled)
                return;

            try
            {
                var sfx = InjectionFramework.Instance.GetInstance<ISoundEffectsDatabase>();
                sfx?.GetClip("UI Tick")?.Play();
            }
            catch (Exception e)
            {
                Debug.LogWarning($"{LogTag}.PlayComplete: failed — {e.Message}");
            }
        }
    }
}
