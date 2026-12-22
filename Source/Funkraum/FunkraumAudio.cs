using System;
using UBOAT.Game.Scene;
using UBOAT.Mods.EnigmaM4;
using UnityEngine;
using Object = UnityEngine.Object;

namespace EnigmaMod.UI
{
    /// <summary>
    /// Procedural mechanical, paper, and tactile feedback cues for the 3D Funkraum Enigma.
    /// Every clip is synthesised once per session and routed through the boat's interior mixer.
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

        internal static void PlayKeyReturn(EnigmaM4Controller m) { EnsureClips(); Play(m.audioKeys, returnClip, .32f, .08f); }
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

        private static void EnsureClips()
        {
            if (keyClip != null) return;
            var random = new System.Random(1942);
            // Key lever: crisp Bakelite strike + contact spring + frame thump.
            keyClip = Build("Enigma key", 0.13f, random, (t, n) =>
                Click(t, 0f, n, 0.009f, 2600f) + 0.55f * Click(t, 0.022f, n, 0.005f, 3800f) + 0.48f * Thump(t, 0f, 190f, 0.032f));
            returnClip = Build("Enigma key return", .075f, random, (t, n) =>
                .5f * Click(t, 0f, n, .006f, 1350f) + Click(t, .009f, n, .004f, 2100f) + .2f * Thump(t, .009f, 280f, .014f));
            // Ratchet: steel pawl drops into rotor notch.
            rotorClip = Build("Enigma rotor step", 0.085f, random, (t, n) =>
                Click(t, 0f, n, 0.004f, 4400f) + 0.62f * Click(t, 0.010f, n, 0.003f, 5400f) + 0.25f * Thump(t, 0f, 520f, 0.014f));
            // Wooden lid: warm hollow case resonance + brass latch.
            lidClip = Build("Enigma lid", 0.36f, random, (t, n) =>
                Thump(t, 0f, 105f, 0.10f) + 0.6f * Thump(t, 0f, 235f, 0.055f) + 0.35f * Click(t, 0.004f, n, 0.018f, 900f) + 0.3f * Click(t, 0.048f, n, 0.005f, 3000f));
            // Sheet-metal rotor cover: crisp high-Q metallic clack + spring latch.
            metalCoverClip = Build("Enigma metal cover", 0.22f, random, (t, n) =>
                Click(t, 0f, n, 0.008f, 3100f) + 0.38f * Thump(t, 0f, 640f, 0.023f) + 0.22f * Thump(t, 0.003f, 1480f, 0.017f) + 0.3f * Click(t, 0.032f, n, 0.004f, 4600f));
            // Spindle shaft extraction/seating: metallic slide + lock click.
            spindleClip = Build("Enigma spindle", 0.18f, random, (t, n) =>
                Click(t, 0f, n, 0.045f, 1800f) * 0.45f + Click(t, 0.065f, n, 0.006f, 3900f) + 0.4f * Thump(t, 0.065f, 480f, 0.025f));
            // Rotor wheel seating onto spindle: solid brass/Bakelite thunk.
            rotorSwapClip = Build("Enigma rotor swap", 0.15f, random, (t, n) =>
                Thump(t, 0f, 280f, 0.040f) + 0.5f * Click(t, 0.006f, n, 0.007f, 2900f) + 0.45f * Click(t, 0.030f, n, 0.004f, 4800f));
            // Ringstellung fine spring-pin detent tick.
            ringClickClip = Build("Enigma ring click", 0.06f, random, (t, n) =>
                Click(t, 0f, n, 0.003f, 5800f) + 0.35f * Thump(t, 0f, 1150f, 0.009f));
            // Small wooden spare-rotor box lid.
            boxLidClip = Build("Enigma box lid", 0.22f, random, (t, n) =>
                0.62f * Thump(t, 0f, 165f, 0.045f) + 0.3f * Thump(t, 0f, 340f, 0.026f) + 0.75f * Click(t, 0.012f, n, 0.008f, 1900f));
            switchClip = Build("Enigma switch", 0.08f, random, (t, n) =>
                Click(t, 0f, n, 0.005f, 3500f) + 0.3f * Thump(t, 0f, 880f, 0.012f));
            plugInClip = Build("Enigma plug in", 0.10f, random, (t, n) =>
                Click(t, 0f, n, 0.011f, 1600f) + 0.55f * Click(t, 0.017f, n, 0.004f, 3400f));
            plugOutClip = Build("Enigma plug out", 0.08f, random, (t, n) =>
                Click(t, 0f, n, 0.009f, 2200f) + 0.22f * Thump(t, 0f, 420f, 0.02f));
            // Paper pickup / putdown rustle.
            paperClip = Build("Enigma paper", 0.17f, random, (t, n) =>
                NoiseBurst(t, 0.00f, 0.12f, n) * 0.65f + NoiseBurst(t, 0.045f, 0.09f, n) * 0.45f);
            // Crisp page turn flick.
            pageTurnClip = Build("Enigma page turn", 0.13f, random, (t, n) =>
                NoiseBurst(t, 0.00f, 0.055f, n) * 0.55f + NoiseBurst(t, 0.038f, 0.065f, n) * 0.85f);
            // Soft short graphite pencil stroke.
            pencilClip = Build("Enigma pencil", 0.055f, random, (t, n) =>
                NoiseBurst(t, 0.00f, 0.040f, n) * 0.75f + 0.12f * Click(t, 0f, n, 0.005f, 1400f));
            // Confirmation tactile click-chime.
            confirmClip = Build("Enigma confirm", 0.16f, random, (t, n) =>
                Click(t, 0f, n, 0.004f, 3200f) * 0.4f + Thump(t, 0.005f, 740f, 0.045f) * 0.5f + Thump(t, 0.045f, 1110f, 0.055f) * 0.55f);
            // Blocked / rejected dull double-thud.
            rejectClip = Build("Enigma reject", 0.14f, random, (t, n) =>
                Thump(t, 0f, 145f, 0.026f) * 0.75f + Thump(t, 0.055f, 120f, 0.032f) * 0.85f + Click(t, 0f, n, 0.005f, 700f) * 0.25f);
        }

        private static float NoiseBurst(float t, float start, float duration, float noise)
        {
            float local = t - start;
            if (local < 0f || local > duration) return 0f;
            float env = Mathf.Sin(Mathf.PI * (local / duration));
            return env * env * noise;
        }

        private static float Click(float t, float start, float noise, float decay, float tone)
        {
            float local = t - start;
            if (local < 0f) return 0f;
            float envelope = Mathf.Exp(-local / decay);
            return envelope * (0.65f * noise + 0.35f * Mathf.Sin(2f * Mathf.PI * tone * local));
        }

        private static float Thump(float t, float start, float frequency, float decay)
        {
            float local = t - start;
            if (local < 0f) return 0f;
            float attack = Mathf.Clamp01(local / 0.002f);
            return attack * Mathf.Exp(-local / decay) * Mathf.Sin(2f * Mathf.PI * frequency * local);
        }

        private static AudioClip Build(string name, float seconds, System.Random random, Func<float, float, float> shape)
        {
            int count = Mathf.CeilToInt(seconds * Rate);
            var samples = new float[count];
            float peak = 0f, previous = 0f;
            for (int i = 0; i < count; i++)
            {
                float white = (float)(random.NextDouble() * 2.0 - 1.0);
                previous = 0.6f * white + 0.4f * previous;
                float value = shape(i / (float)Rate, previous);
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
