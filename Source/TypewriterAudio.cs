using System;
using System.IO;
using DWS.Common.InjectionFramework;
using UBOAT.Game.Core;
using UBOAT.Game.Core.Mods;
using UBOAT.Game.Scene.Audio;
using UnityEngine;

namespace EnigmaMod
{
    public static class TypewriterAudio
    {
        private static DeepAudioSource source;
        private static GameObject go;
        private static AudioClip cachedClip;
        private static string cachedPath;

        private const string LogTag = "[EnigmaMod] TypewriterAudio";

        private static string GetAudioPath()
        {
            if (cachedPath != null)
                return cachedPath;

            var modManager = ScriptableObjectSingleton.LoadSingleton<ModManager>();
            if (modManager != null)
            {
                var mod = modManager.GetMod(typeof(TypewriterAudio).Assembly);
                if (mod != null)
                {
                    cachedPath = Path.Combine(mod.Path, "Source", "Media", "typewriter-sound-of-typing.wav");
                    Debug.Log($"{LogTag}.GetAudioPath: '{cachedPath}' (exists={File.Exists(cachedPath)})");
                    return cachedPath;
                }
            }

            string gameRoot = Path.GetFullPath(Path.Combine(Application.dataPath, ".."));
            cachedPath = Path.Combine(gameRoot, "Mods", "Enigma", "Source", "Media", "typewriter-sound-of-typing.wav");
            Debug.Log($"{LogTag}.GetAudioPath: '{cachedPath}' (fallback, exists={File.Exists(cachedPath)})");
            return cachedPath;
        }

        public static void Play()
        {
            EnsureSourceExists();

            if (cachedClip != null)
            {
                source.clip = cachedClip;
                source.Play();
                Debug.Log($"{LogTag}.Play: playing cached clip ({cachedClip.length:F2}s)");
                return;
            }

            string path = GetAudioPath();
            if (!File.Exists(path))
            {
                Debug.LogError($"{LogTag}.Play: file not found at '{path}'");
                return;
            }

            EnsureSourceExists();

            byte[] bytes;
            try
            {
                bytes = File.ReadAllBytes(path);
            }
            catch (Exception e)
            {
                Debug.LogError($"{LogTag}.Play: failed to read file — {e.Message}");
                return;
            }

            AudioClip clip = ParseWav(bytes);
            if (clip == null)
            {
                Debug.LogError($"{LogTag}.Play: failed to parse WAV");
                return;
            }

            cachedClip = clip;
            source.clip = clip;
            source.Play();
            Debug.Log($"{LogTag}.Play: loaded and playing ({clip.length:F2}s, {clip.channels}ch, {clip.frequency}Hz)");
        }

        public static void Stop()
        {
            if (source != null && source.isPlaying)
            {
                source.Stop();
                Debug.Log($"{LogTag}.Stop: stopped");
            }
        }

        private static void EnsureSourceExists()
        {
            if (go != null && source != null)
                return;

            go = new GameObject("EnigmaTypewriterAudio");
            GameObject.DontDestroyOnLoad(go);

            var audioController = ScriptableObjectSingleton.LoadSingleton<AudioController>();

            source = go.AddComponent<DeepAudioSource>();
            source.Awake();
            source.playOnAwake = false;
            source.loop = false;
            source.spatialBlend = 0f;
            source.ignoreGlobalPitchScale = true;
            source.bypassEffects = true;
            source.volume = 1f;

            if (audioController != null)
                source.outputAudioMixerGroup = audioController.UserInterfaceMixerGroup;

            Debug.Log($"{LogTag}.EnsureSourceExists: created GameObject + DeepAudioSource with UserInterfaceMixerGroup");
        }

        private static AudioClip ParseWav(byte[] bytes)
        {
            if (bytes.Length < 44)
            {
                Debug.LogError($"{LogTag}.ParseWav: file too short ({bytes.Length} bytes)");
                return null;
            }

            if (bytes[0] != 'R' || bytes[1] != 'I' || bytes[2] != 'F' || bytes[3] != 'F')
            {
                Debug.LogError($"{LogTag}.ParseWav: not a RIFF file");
                return null;
            }
            if (bytes[8] != 'W' || bytes[9] != 'A' || bytes[10] != 'V' || bytes[11] != 'E')
            {
                Debug.LogError($"{LogTag}.ParseWav: not a WAVE file");
                return null;
            }

            int channels = 1;
            int sampleRate = 44100;
            int bitsPerSample = 16;
            int dataOffset = 0;
            int dataSize = 0;

            int offset = 12;
            while (offset < bytes.Length - 8)
            {
                int chunkSize = bytes[offset + 4]
                              | (bytes[offset + 5] << 8)
                              | (bytes[offset + 6] << 16)
                              | (bytes[offset + 7] << 24);
                offset += 8;

                if (chunkSize < 0 || offset + chunkSize > bytes.Length)
                    break;

                if (bytes[offset - 8] == 'f' && bytes[offset - 7] == 'm' && bytes[offset - 6] == 't' && bytes[offset - 5] == ' ')
                {
                    int audioFormat = bytes[offset] | (bytes[offset + 1] << 8);
                    if (audioFormat != 1 && audioFormat != 3)
                    {
                        Debug.LogError($"{LogTag}.ParseWav: unsupported audio format {audioFormat} (expected 1=PCM or 3=IEEE float)");
                        return null;
                    }

                    channels = bytes[offset + 2] | (bytes[offset + 3] << 8);
                    sampleRate = bytes[offset + 4]
                               | (bytes[offset + 5] << 8)
                               | (bytes[offset + 6] << 16)
                               | (bytes[offset + 7] << 24);
                    bitsPerSample = bytes[offset + 14] | (bytes[offset + 15] << 8);
                    if (channels < 1 || sampleRate <= 0)
                    {
                        Debug.LogError($"{LogTag}.ParseWav: invalid format — channels={channels}, sampleRate={sampleRate}");
                        return null;
                    }
                }
                else if (bytes[offset - 8] == 'd' && bytes[offset - 7] == 'a' && bytes[offset - 6] == 't' && bytes[offset - 5] == 'a')
                {
                    dataOffset = offset;
                    dataSize = chunkSize;
                }

                offset += chunkSize;
                if (offset % 2 != 0)
                    offset++;
            }

            if (dataSize <= 0)
            {
                Debug.LogError($"{LogTag}.ParseWav: no data chunk found");
                return null;
            }

            int bytesPerSample = bitsPerSample / 8;
            int totalSamples = dataSize / bytesPerSample;
            int sampleCount = totalSamples / channels;
            float[] samples = new float[totalSamples];

            for (int i = 0; i < totalSamples; i++)
            {
                int byteOffset = dataOffset + i * bytesPerSample;
                if (byteOffset + bytesPerSample > bytes.Length)
                    break;

                switch (bitsPerSample)
                {
                    case 8:
                        samples[i] = (bytes[byteOffset] - 128) / 128f;
                        break;
                    case 16:
                        short s16 = (short)(bytes[byteOffset] | (bytes[byteOffset + 1] << 8));
                        samples[i] = s16 / 32768f;
                        break;
                    case 24:
                    {
                        int s24 = bytes[byteOffset]
                                | (bytes[byteOffset + 1] << 8)
                                | (bytes[byteOffset + 2] << 16);
                        if ((s24 & 0x800000) != 0)
                            s24 |= unchecked((int)0xFF000000);
                        samples[i] = s24 / 8388608f;
                        break;
                    }
                    case 32:
                        samples[i] = BitConverter.ToSingle(bytes, byteOffset);
                        break;
                    default:
                        Debug.LogError($"{LogTag}.ParseWav: unsupported bitsPerSample={bitsPerSample}");
                        return null;
                }
            }

            AudioClip clip = AudioClip.Create("Typewriter", sampleCount, channels, sampleRate, false);
            clip.SetData(samples, 0);
            Debug.Log($"{LogTag}.ParseWav: OK — {sampleCount} samples, {channels}ch, {sampleRate}Hz, {bitsPerSample}bit");
            return clip;
        }
    }
}
