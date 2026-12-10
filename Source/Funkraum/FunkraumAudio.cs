using System;
using UBOAT.Game.Scene;
using UBOAT.Mods.EnigmaM4;
using UnityEngine;

namespace EnigmaMod.UI
{
    /// <summary>
    /// Short mechanical cues for the Funkraum Enigma. The model bundle ships the four spatial
    /// AudioSource anchors but no samples, so the clips are synthesised once per session and
    /// routed through the boat's interior mixer like other cabin sounds.
    /// </summary>
    internal static class FunkraumAudio
    {
        private const int Rate = 44100;
        private static AudioClip keyClip, rotorClip, lidClip, switchClip, plugInClip, plugOutClip;

        public static void Assign(EnigmaM4Controller machine, SteckerbrettInteraction interaction)
        {
            bool enabled = EnigmaConfig.Current.SoundEnabled;
            if (enabled && keyClip == null) Create();
            machine.keyPressClip = enabled ? keyClip : null;
            machine.rotorStepClip = enabled ? rotorClip : null;
            machine.lidLatchClip = enabled ? lidClip : null;
            machine.switchClickClip = enabled ? switchClip : null;
            interaction.insertClip = enabled ? plugInClip : null;
            interaction.pullClip = enabled ? plugOutClip : null;

            var globals = Globals.Instance;
            var group = globals != null ? globals.InteriorAudioMixerGroup : null;
            foreach (var source in new[] { machine.audioKeys, machine.audioRotors, machine.audioLid, machine.audioSwitches })
            {
                if (source == null) continue;
                if (group != null) source.outputAudioMixerGroup = group;
                source.playOnAwake = false;
            }
        }

        private static void Create()
        {
            var random = new System.Random(1942);
            // Key lever: the cap strikes the stop, then the contact spring closes a few ms later.
            keyClip = Build("Enigma key", 0.14f, random, (t, n) =>
                Click(t, 0f, n, 0.010f, 2600f) + 0.55f * Click(t, 0.024f, n, 0.006f, 3800f) + 0.45f * Thump(t, 0f, 190f, 0.035f));
            // Ratchet: pawl drops into the notch, the wheel settles against the detent spring.
            rotorClip = Build("Enigma rotor step", 0.09f, random, (t, n) =>
                Click(t, 0f, n, 0.004f, 4400f) + 0.6f * Click(t, 0.011f, n, 0.003f, 5200f) + 0.25f * Thump(t, 0f, 520f, 0.015f));
            // Wooden lid: dull body resonance with a brief latch tick.
            lidClip = Build("Enigma lid", 0.40f, random, (t, n) =>
                Thump(t, 0f, 105f, 0.11f) + 0.6f * Thump(t, 0f, 235f, 0.06f) + 0.35f * Click(t, 0.004f, n, 0.020f, 900f) + 0.3f * Click(t, 0.05f, n, 0.005f, 3000f));
            switchClip = Build("Enigma switch", 0.08f, random, (t, n) =>
                Click(t, 0f, n, 0.005f, 3500f) + 0.3f * Thump(t, 0f, 880f, 0.012f));
            plugInClip = Build("Enigma plug in", 0.10f, random, (t, n) =>
                Click(t, 0f, n, 0.012f, 1500f) + 0.5f * Click(t, 0.018f, n, 0.004f, 3200f));
            plugOutClip = Build("Enigma plug out", 0.08f, random, (t, n) =>
                Click(t, 0f, n, 0.009f, 2100f) + 0.2f * Thump(t, 0f, 420f, 0.02f));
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
                // Slightly smoothed noise keeps the transient from sounding like digital hiss.
                float white = (float)(random.NextDouble() * 2.0 - 1.0);
                previous = 0.6f * white + 0.4f * previous;
                float value = shape(i / (float)Rate, previous);
                samples[i] = value;
                peak = Mathf.Max(peak, Mathf.Abs(value));
            }
            float gain = peak > 0f ? 0.7f / peak : 0f;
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
