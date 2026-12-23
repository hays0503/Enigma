using System;
using UBOAT.Game.Scene;
using UBOAT.Mods.EnigmaM4;
using UnityEngine;
using Object = UnityEngine.Object;

namespace EnigmaMod.UI
{
    /// <summary>
    /// Procedural mechanical, paper, and tactile feedback cues for the 3D Funkraum Enigma.
    /// Every clip is synthesised once per session with biquad filtering and damped modal
    /// partials, routed through the boat's interior mixer (zero external audio files).
    /// </summary>
    internal static class FunkraumAudio
    {
        private const int Rate = 44100;
        private static AudioClip keyClip, returnClip, rotorClip, lidClip, metalCoverClip, spindleClip;
        private static AudioClip rotorSwapClip, ringClickClip, boxLidClip, switchClip;
        private static AudioClip plugInClip, plugOutClip;
        private static AudioClip paperClip, pageTurnClip, pencilClip, confirmClip, rejectClip;
        private static readonly System.Random jitterRng = new System.Random(1943);

        public static void Assign(EnigmaM4Controller machine, SteckerbrettInteraction interaction)
        {
            if (machine == null) return;
            EnsureClips();
            machine.keyPressClip = keyClip;
            machine.rotorStepClip = rotorClip;
            machine.lidLatchClip = lidClip;
            machine.metalCoverClip = metalCoverClip;
            machine.spindleClip = spindleClip;
            machine.switchClickClip = switchClip;
            if (interaction != null)
            {
                interaction.insertClip = plugInClip;
                interaction.pullClip = plugOutClip;
                interaction.rejectClip = rejectClip;
            }

            ConfigureSources(machine);
        }

        internal static void ConfigureSources(EnigmaM4Controller machine)
        {
            if (machine == null) return;
            var globals = Globals.Instance;
            var group = globals != null ? globals.InteriorAudioMixerGroup : null;
            foreach (var source in new[] { machine.audioKeys, machine.audioRotors, machine.audioLid, machine.audioSwitches })
            {
                if (source == null) continue;
                if (group != null && source.outputAudioMixerGroup == null)
                    source.outputAudioMixerGroup = group;
                source.playOnAwake = false;
                source.dopplerLevel = 0f;
                // UBOAT's separate Audio Scene listener can be far from the
                // seated camera. Retain panning with a direct interior mix.
                source.spatialBlend = .33f;
                source.minDistance = Mathf.Max(source.minDistance, .8f);
                source.priority = Mathf.Min(source.priority, 80);
                if (source.maxDistance < 2.0f) source.maxDistance = 6.0f;
            }
        }

        internal static void Play(AudioSource source, AudioClip clip, float volume = 1f, float pitchSpread = 0.05f)
        {
            if (!EnigmaConfig.Current.SoundEnabled || source == null || !source.isActiveAndEnabled || clip == null) return;
            if (source.outputAudioMixerGroup == null)
            {
                var globals = Globals.Instance;
                if (globals != null && globals.InteriorAudioMixerGroup != null)
                    source.outputAudioMixerGroup = globals.InteriorAudioMixerGroup;
            }
            float pitch = 1f + (float)(jitterRng.NextDouble() * 2.0 - 1.0) * pitchSpread;
            float vol = volume * (0.94f + (float)jitterRng.NextDouble() * 0.10f);
            source.pitch = pitch;
            source.PlayOneShot(clip, vol);
        }

        private static AudioSource PickSource(EnigmaM4Controller machine, AudioSource preferred)
        {
            if (preferred != null) return preferred;
            if (machine == null) return null;
            return machine.audioSwitches ?? machine.audioKeys ?? machine.audioLid ?? machine.audioRotors;
        }

        internal static void PlayKeyReturn(EnigmaM4Controller m) { EnsureClips(); Play(PickSource(m, m?.audioKeys), returnClip, .32f, .08f); }
        internal static void PlayRotorSwap(EnigmaM4Controller m) { EnsureClips(); Play(PickSource(m, m?.audioRotors), rotorSwapClip, 0.85f, 0.04f); }
        internal static void PlayRingClick(EnigmaM4Controller m) { EnsureClips(); Play(PickSource(m, m?.audioRotors), ringClickClip, 0.72f, 0.06f); }
        internal static void PlayBoxLid(EnigmaM4Controller m) { EnsureClips(); Play(PickSource(m, m?.audioLid), boxLidClip, 0.80f, 0.04f); }
        internal static void PlaySpindle(EnigmaM4Controller m) { EnsureClips(); Play(PickSource(m, m?.audioRotors), spindleClip, 0.82f, 0.04f); }
        internal static void PlaySwitch(EnigmaM4Controller m) { EnsureClips(); Play(PickSource(m, m?.audioSwitches), switchClip, 0.78f, 0.05f); }
        internal static void PlayPlugIn(EnigmaM4Controller m) { EnsureClips(); Play(PickSource(m, m?.audioSwitches), plugInClip, 0.85f, 0.05f); }
        internal static void PlayPlugOut(EnigmaM4Controller m) { EnsureClips(); Play(PickSource(m, m?.audioSwitches), plugOutClip, 0.78f, 0.05f); }
        internal static void PlayPaper(EnigmaM4Controller m) { EnsureClips(); Play(PickSource(m, m?.audioLid), paperClip, 0.68f, 0.07f); }
        internal static void PlayPageTurn(EnigmaM4Controller m) { EnsureClips(); Play(PickSource(m, m?.audioLid), pageTurnClip, 0.62f, 0.08f); }
        internal static void PlayPencil(EnigmaM4Controller m) { EnsureClips(); Play(PickSource(m, m?.audioKeys), pencilClip, 0.42f, 0.12f); }
        internal static void PlayConfirm(EnigmaM4Controller m) { EnsureClips(); Play(PickSource(m, m?.audioSwitches), confirmClip, 0.72f, 0.02f); }
        internal static void PlayReject(EnigmaM4Controller m) { EnsureClips(); Play(PickSource(m, m?.audioSwitches), rejectClip, 0.58f, 0.03f); }
        internal static void PlayRotorStep(EnigmaM4Controller m, float volume = 0.70f) { EnsureClips(); Play(PickSource(m, m?.audioRotors), rotorClip, volume, 0.06f); }

        internal static void Cleanup()
        {
            AudioClip[] all = {
                keyClip, returnClip, rotorClip, lidClip, metalCoverClip, spindleClip,
                rotorSwapClip, ringClickClip, boxLidClip, switchClip,
                plugInClip, plugOutClip, paperClip, pageTurnClip, pencilClip, confirmClip, rejectClip
            };
            for (int i = 0; i < all.Length; i++)
                if (all[i] != null) Object.Destroy(all[i]);
            keyClip = returnClip = rotorClip = lidClip = metalCoverClip = spindleClip = null;
            rotorSwapClip = ringClickClip = boxLidClip = switchClip = null;
            plugInClip = plugOutClip = null;
            paperClip = pageTurnClip = pencilClip = confirmClip = rejectClip = null;
        }

        private struct Biquad
        {
            private float b0, b1, b2, a1, a2, z1, z2;

            public static Biquad LowPass(float freq, float q)
            {
                float w = 2f * Mathf.PI * Mathf.Clamp(freq, 20f, Rate * 0.45f) / Rate;
                float cos = Mathf.Cos(w);
                float alpha = Mathf.Sin(w) / (2f * Mathf.Max(0.1f, q));
                float a0 = 1f + alpha;
                return new Biquad
                {
                    b0 = ((1f - cos) * 0.5f) / a0,
                    b1 = (1f - cos) / a0,
                    b2 = ((1f - cos) * 0.5f) / a0,
                    a1 = (-2f * cos) / a0,
                    a2 = (1f - alpha) / a0
                };
            }

            public static Biquad BandPass(float freq, float q)
            {
                float w = 2f * Mathf.PI * Mathf.Clamp(freq, 20f, Rate * 0.45f) / Rate;
                float cos = Mathf.Cos(w);
                float alpha = Mathf.Sin(w) / (2f * Mathf.Max(0.1f, q));
                float a0 = 1f + alpha;
                return new Biquad
                {
                    b0 = alpha / a0,
                    b1 = 0f,
                    b2 = -alpha / a0,
                    a1 = (-2f * cos) / a0,
                    a2 = (1f - alpha) / a0
                };
            }

            public float Process(float x)
            {
                float y = b0 * x + z1;
                z1 = b1 * x - a1 * y + z2;
                z2 = b2 * x - a2 * y;
                return y;
            }
        }

        private static void EnsureClips()
        {
            if (keyClip != null) return;
            var random = new System.Random(1942);

            // Key lever: crisp Bakelite strike (bandpassed transient) + contact spring + damped frame thump.
            var keyNoiseBp = Biquad.BandPass(2650f, 1.8f);
            var keySpringBp = Biquad.BandPass(4100f, 3.2f);
            var keyBodyLp = Biquad.LowPass(620f, 0.8f);
            keyClip = Build("Enigma key", 0.135f, random, (t, n) =>
                0.85f * keyNoiseBp.Process(n * Env(t, 0f, 0.008f)) +
                0.55f * keySpringBp.Process(n * Env(t, 0.022f, 0.0045f)) +
                Metal(t, 0.022f, 1380f, 0.009f, 0.18f) +
                keyBodyLp.Process(Modal(t, 0f, 185f, 0.028f, 0.55f) + Modal(t, 0f, 370f, 0.014f, 0.22f)));

            var retBp = Biquad.BandPass(1650f, 2.0f);
            returnClip = Build("Enigma key return", .075f, random, (t, n) =>
                0.65f * retBp.Process(n * Env(t, 0f, 0.006f)) +
                0.70f * retBp.Process(n * Env(t, 0.009f, 0.004f)) +
                Modal(t, 0.009f, 275f, 0.013f, 0.26f) + Modal(t, 0.009f, 890f, 0.006f, 0.12f));

            // Ratchet: steel pawl drops into brass/steel rotor notch with inharmonic partials.
            var ratBp = Biquad.BandPass(4400f, 3.0f);
            rotorClip = Build("Enigma rotor step", 0.09f, random, (t, n) =>
                0.72f * ratBp.Process(n * Env(t, 0f, 0.0035f)) +
                0.58f * ratBp.Process(n * Env(t, 0.011f, 0.003f)) +
                Metal(t, 0f, 1520f, 0.011f, 0.34f) +
                Metal(t, 0.011f, 2050f, 0.008f, 0.24f));

            // Wooden lid: low-passed hollow oak cavity modes + distinct brass clasp click.
            var lidWoodLp = Biquad.LowPass(540f, 0.9f);
            var lidClaspBp = Biquad.BandPass(3100f, 3.4f);
            lidClip = Build("Enigma lid", 0.38f, random, (t, n) =>
                lidWoodLp.Process(
                    Modal(t, 0f, 110f, 0.095f, 0.85f) +
                    Modal(t, 0f, 245f, 0.052f, 0.55f) +
                    Modal(t, 0f, 410f, 0.028f, 0.30f) +
                    0.32f * n * Env(t, 0.003f, 0.016f)) +
                0.52f * lidClaspBp.Process(n * Env(t, 0.048f, 0.0045f)) +
                Metal(t, 0.048f, 1980f, 0.014f, 0.20f));

            // Sheet-metal rotor cover: crisp high-Q metallic clack + spring latch ring.
            var covBp = Biquad.BandPass(3400f, 2.6f);
            metalCoverClip = Build("Enigma metal cover", 0.23f, random, (t, n) =>
                0.80f * covBp.Process(n * Env(t, 0f, 0.007f)) +
                Metal(t, 0f, 640f, 0.026f, 0.42f) +
                Metal(t, 0.003f, 1480f, 0.019f, 0.26f) +
                0.45f * covBp.Process(n * Env(t, 0.032f, 0.004f)));

            // Spindle shaft extraction/seating: metallic slide + solid steel lock click.
            var spinSlideBp = Biquad.BandPass(2200f, 2.8f);
            var spinClickBp = Biquad.BandPass(4200f, 3.0f);
            spindleClip = Build("Enigma spindle", 0.19f, random, (t, n) =>
                0.48f * spinSlideBp.Process(n * NoiseBurst(t, 0f, 0.060f)) +
                0.78f * spinClickBp.Process(n * Env(t, 0.065f, 0.005f)) +
                Metal(t, 0.065f, 920f, 0.020f, 0.40f));

            // Rotor wheel seating onto spindle: solid Bakelite/brass thunk + detent chime.
            var swapLp = Biquad.LowPass(950f, 0.8f);
            var swapBp = Biquad.BandPass(3300f, 2.5f);
            rotorSwapClip = Build("Enigma rotor swap", 0.16f, random, (t, n) =>
                swapLp.Process(Modal(t, 0f, 265f, 0.038f, 0.78f) + Modal(t, 0f, 540f, 0.020f, 0.30f)) +
                0.62f * swapBp.Process(n * Env(t, 0.006f, 0.006f)) +
                Metal(t, 0.028f, 1740f, 0.012f, 0.28f));

            // Ringstellung fine spring-pin detent tick.
            var ringBp = Biquad.BandPass(5200f, 3.5f);
            ringClickClip = Build("Enigma ring click", 0.065f, random, (t, n) =>
                0.85f * ringBp.Process(n * Env(t, 0f, 0.0028f)) +
                Metal(t, 0f, 2320f, 0.007f, 0.30f));

            // Small wooden spare-rotor box lid: tighter hollow oak modes + clasp snap.
            var boxLp = Biquad.LowPass(680f, 0.9f);
            var boxBp = Biquad.BandPass(2400f, 2.5f);
            boxLidClip = Build("Enigma box lid", 0.23f, random, (t, n) =>
                boxLp.Process(
                    Modal(t, 0f, 155f, 0.044f, 0.75f) +
                    Modal(t, 0f, 318f, 0.024f, 0.42f) +
                    Modal(t, 0f, 520f, 0.015f, 0.20f)) +
                0.78f * boxBp.Process(n * Env(t, 0.012f, 0.0065f)) +
                Metal(t, 0.012f, 1850f, 0.009f, 0.16f));

            var swBp = Biquad.BandPass(3500f, 2.8f);
            switchClip = Build("Enigma switch", 0.085f, random, (t, n) =>
                0.80f * swBp.Process(n * Env(t, 0f, 0.0045f)) +
                Metal(t, 0f, 1180f, 0.010f, 0.30f));

            var pinLp = Biquad.LowPass(2400f, 0.9f);
            var pinBp = Biquad.BandPass(3300f, 2.2f);
            plugInClip = Build("Enigma plug in", 0.105f, random, (t, n) =>
                0.65f * pinLp.Process(n * Env(t, 0f, 0.011f)) +
                0.75f * pinBp.Process(n * Env(t, 0.017f, 0.004f)) +
                Modal(t, 0.017f, 820f, 0.010f, 0.24f));

            var poutBp = Biquad.BandPass(2300f, 1.9f);
            plugOutClip = Build("Enigma plug out", 0.085f, random, (t, n) =>
                0.85f * poutBp.Process(n * Env(t, 0f, 0.0085f)) +
                Modal(t, 0f, 410f, 0.018f, 0.26f));

            // Paper pickup / putdown: band-passed crisp crinkle (2.5-6 kHz textured envelope).
            var paperBp = Biquad.BandPass(3900f, 1.1f);
            paperClip = Build("Enigma paper", 0.18f, random, (t, n) =>
            {
                float grit = 0.72f + 0.28f * Mathf.Sin(2f * Mathf.PI * 37f * t);
                return paperBp.Process(n * grit * (0.72f * NoiseBurst(t, 0f, 0.115f) + 0.50f * NoiseBurst(t, 0.048f, 0.095f)));
            });

            // Crisp page turn flick.
            var pageBp = Biquad.BandPass(4300f, 1.25f);
            pageTurnClip = Build("Enigma page turn", 0.14f, random, (t, n) =>
                pageBp.Process(n * (0.55f * NoiseBurst(t, 0f, 0.052f) + 0.92f * NoiseBurst(t, 0.036f, 0.072f))));

            // Graphite pencil stroke (1.2-3.5 kHz granular friction).
            var penBp = Biquad.BandPass(2100f, 1.35f);
            pencilClip = Build("Enigma pencil", 0.06f, random, (t, n) =>
            {
                float grain = 0.65f + 0.35f * Mathf.Sin(2f * Mathf.PI * 95f * t);
                return penBp.Process(n * grain * NoiseBurst(t, 0f, 0.045f)) * 0.90f +
                    0.10f * Metal(t, 0f, 1450f, 0.004f, 0.15f);
            });

            // Confirmation tactile click-chime.
            var okBp = Biquad.BandPass(3200f, 2.5f);
            confirmClip = Build("Enigma confirm", 0.17f, random, (t, n) =>
                0.42f * okBp.Process(n * Env(t, 0f, 0.004f)) +
                Modal(t, 0.005f, 740f, 0.048f, 0.52f) +
                Modal(t, 0.045f, 1110f, 0.058f, 0.56f));

            // Blocked / rejected dull double-thud.
            var rejLp = Biquad.LowPass(420f, 0.9f);
            rejectClip = Build("Enigma reject", 0.145f, random, (t, n) =>
                rejLp.Process(
                    Modal(t, 0f, 145f, 0.026f, 0.78f) +
                    Modal(t, 0.055f, 118f, 0.032f, 0.88f) +
                    0.22f * n * Env(t, 0f, 0.005f)));
        }

        private static float Env(float t, float start, float decay)
        {
            float local = t - start;
            return local < 0f ? 0f : Mathf.Exp(-local / decay);
        }

        private static float NoiseBurst(float t, float start, float duration)
        {
            float local = t - start;
            if (local < 0f || local > duration) return 0f;
            float env = Mathf.Sin(Mathf.PI * (local / duration));
            return env * env;
        }

        private static float Modal(float t, float start, float frequency, float decay, float amp)
        {
            float local = t - start;
            if (local < 0f) return 0f;
            float attack = Mathf.Clamp01(local / 0.0018f);
            return amp * attack * Mathf.Exp(-local / decay) * Mathf.Sin(2f * Mathf.PI * frequency * local);
        }

        // Inharmonic steel/brass partials (1.0x, 2.76x, 5.4x) with progressive decay.
        private static float Metal(float t, float start, float baseFreq, float decay, float amp)
        {
            return Modal(t, start, baseFreq, decay, amp * 0.62f) +
                Modal(t, start, baseFreq * 2.76f, decay * 0.55f, amp * 0.28f) +
                Modal(t, start, baseFreq * 5.40f, decay * 0.30f, amp * 0.10f);
        }

        private static AudioClip Build(string name, float seconds, System.Random random, Func<float, float, float> shape)
        {
            int count = Mathf.CeilToInt(seconds * Rate);
            var samples = new float[count];
            float peak = 0f;
            for (int i = 0; i < count; i++)
            {
                float white = (float)(random.NextDouble() * 2.0 - 1.0);
                float value = shape(i / (float)Rate, white);
                samples[i] = value;
                peak = Mathf.Max(peak, Mathf.Abs(value));
            }
            float gain = peak > 0f ? 0.72f / peak : 0f;
            int fade = Mathf.Min(count, Rate / 200);
            for (int i = 0; i < count; i++)
            {
                samples[i] *= gain;
                if (i >= count - fade) samples[i] *= (count - i) / (float)fade;
            }
            var clip = AudioClip.Create(name, count, 1, Rate, false);
            clip.SetData(samples, 0);
            return clip;
        }
    }
}
