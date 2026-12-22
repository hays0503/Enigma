using UnityEngine;

namespace EnigmaMod.UI
{
    // The left mouse button over the held notepad works as a telegraph key while Morse is being written:
    // a short press writes a dot, a long press a dash, and a pause moves on to the next character.
    internal sealed partial class FunkraumEnigma
    {
        // Presses shorter than this are dots. Sits between a 5 wpm dot (240 ms) and a 20 wpm dash (180 ms)
        // for the beginner, and well above a 20 wpm dot (60 ms) for the practised operator.
        private const float MorseDashSeconds = .22f;
        // Silence after the last element that closes the character (just over a 5 wpm letter gap, 720 ms).
        private const float MorseLetterGapSeconds = .9f;
        private const int SidetoneRate = 12000;
        private const float SidetoneHz = 700f;

        private float morseKeyDownAt = -1f, morseKeyUpAt = -1f;
        private AudioSource sidetone;

        /// <summary>Reads the mouse key; returns true when a dot, dash or character gap was written.</summary>
        private bool StepMorseKey()
        {
            bool held = morseKeyDownAt >= 0f;
            if (!held && Input.GetMouseButtonDown(0) && PointerOnPad())
            {
                morseKeyDownAt = Time.unscaledTime;
                SetSidetone(true);
                return false;
            }
            if (held)
            {
                if (Input.GetMouseButton(0)) return false;
                float length = Time.unscaledTime - morseKeyDownAt;
                morseKeyDownAt = -1f;
                morseKeyUpAt = Time.unscaledTime;
                SetSidetone(false);
                return reception.Add(length < MorseDashSeconds ? '.' : '-');
            }
            if (morseKeyUpAt >= 0f && Time.unscaledTime - morseKeyUpAt >= MorseLetterGapSeconds)
            {
                morseKeyUpAt = -1f;
                return reception.Add(' ');
            }
            return false;
        }

        /// <summary>Drops a press in progress when writing stops (pad put down, reception ended).</summary>
        private void ResetMorseKey()
        {
            morseKeyDownAt = morseKeyUpAt = -1f;
            SetSidetone(false);
        }

        private bool PointerOnPad()
        {
            var camera = OperatingCamera();
            return camera != null && PadInHands() && radioNav.PointerOnPad(camera.ScreenPointToRay(Input.mousePosition), Input.mousePosition);
        }

        private void SetSidetone(bool on)
        {
            if (!on)
            {
                if (sidetone != null) sidetone.Stop();
                return;
            }
            if (!EnigmaConfig.Current.SoundEnabled) return;
            if (sidetone == null)
            {
                sidetone = gameObject.AddComponent<AudioSource>();
                sidetone.playOnAwake = false;
                sidetone.loop = true;
                sidetone.spatialBlend = 0f;
                sidetone.volume = .35f;
                // A whole number of cycles per clip keeps the loop free of clicks.
                int samples = SidetoneRate / 100 * 7;
                var wave = new float[samples];
                for (int i = 0; i < samples; i++)
                    wave[i] = Mathf.Sin(2f * Mathf.PI * SidetoneHz * i / SidetoneRate);
                sidetone.clip = AudioClip.Create("Sidetone", samples, 1, SidetoneRate, false);
                sidetone.clip.SetData(wave, 0);
            }
            if (machine != null && machine.audioKeys != null && machine.audioKeys.outputAudioMixerGroup != null)
                sidetone.outputAudioMixerGroup = machine.audioKeys.outputAudioMixerGroup;
            sidetone.Play();
        }
    }
}
