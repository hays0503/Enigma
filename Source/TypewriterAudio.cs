using System;
using System.Collections;
using System.IO;
using UnityEngine;
using UnityEngine.Networking;

namespace EnigmaMod
{
    public static class TypewriterAudio
    {
        private static AudioSource source;
        private static GameObject go;
        private static AudioClip cachedClip;
        private static bool isLoading;
        private static bool hasPlayed;
        private static bool shouldPlayWhenLoaded;
        private static string cachedPath;

        private const string LogTag = "[EnigmaMod] TypewriterAudio";

        private static string GetAudioPath()
        {
            if (cachedPath != null)
                return cachedPath;

            string gameRoot = Path.GetFullPath(Path.Combine(Application.dataPath, ".."));
            cachedPath = Path.Combine(gameRoot, "Mods", "Enigma", "Source", "Media", "typewriter-sound-of-typing.mp3");
            Debug.Log($"{LogTag}.GetAudioPath: '{cachedPath}' (exists={File.Exists(cachedPath)})");
            return cachedPath;
        }

        public static void Play()
        {
            if (hasPlayed)
                return;

            if (cachedClip != null)
            {
                EnsureSourceExists();
                source.clip = cachedClip;
                source.Play();
                hasPlayed = true;
                Debug.Log($"{LogTag}.Play: playing cached clip ({cachedClip.length:F2}s)");
                return;
            }

            if (isLoading)
            {
                Debug.Log($"{LogTag}.Play: already loading");
                return;
            }

            string path = GetAudioPath();
            if (!File.Exists(path))
            {
                Debug.LogError($"{LogTag}.Play: file not found at '{path}'");
                return;
            }

            EnsureSourceExists();
            shouldPlayWhenLoaded = true;
            string url = "file:///" + path.Replace('\\', '/');
            Debug.Log($"{LogTag}.Play: starting async load from '{url}'");
            isLoading = true;
            go.AddComponent<AudioLoadCoroutine>().Load(url, OnClipLoaded);
        }

        public static void Stop()
        {
            shouldPlayWhenLoaded = false;
            hasPlayed = false;
            if (source != null && source.isPlaying)
            {
                source.Stop();
                Debug.Log($"{LogTag}.Stop: stopped");
            }
        }

        private static void EnsureSourceExists()
        {
            if (go != null)
                return;

            go = new GameObject("EnigmaTypewriterAudio");
            GameObject.DontDestroyOnLoad(go);
            source = go.AddComponent<AudioSource>();
            source.playOnAwake = false;
            source.loop = false;
            Debug.Log($"{LogTag}.EnsureSourceExists: created GameObject + AudioSource");
        }

        private static void OnClipLoaded(AudioClip clip)
        {
            isLoading = false;
            if (clip == null)
            {
                Debug.LogError($"{LogTag}.OnClipLoaded: failed to load audio clip");
                return;
            }

            cachedClip = clip;
            if (shouldPlayWhenLoaded)
            {
                source.clip = clip;
                source.Play();
                hasPlayed = true;
                Debug.Log($"{LogTag}.OnClipLoaded: loaded and playing ({clip.length:F2}s)");
            }
            else
            {
                Debug.Log($"{LogTag}.OnClipLoaded: loaded but window was closed, caching clip for later");
            }
        }

        private class AudioLoadCoroutine : MonoBehaviour
        {
            private string url;
            private Action<AudioClip> onLoaded;

            public void Load(string url, Action<AudioClip> onLoaded)
            {
                this.url = url;
                this.onLoaded = onLoaded;
                StartCoroutine(LoadRoutine());
            }

            private IEnumerator LoadRoutine()
            {
                using var www = UnityWebRequestMultimedia.GetAudioClip(url, AudioType.MPEG);
                yield return www.SendWebRequest();

                AudioClip clip = null;
                if (www.result == UnityWebRequest.Result.Success)
                {
                    clip = DownloadHandlerAudioClip.GetContent(www);
                    Debug.Log($"{LogTag}.LoadRoutine: success, clip={clip != null}, len={clip?.length:F2}s");
                }
                else
                {
                    Debug.LogError($"{LogTag}.LoadRoutine: FAILED — {www.error}");
                }

                onLoaded?.Invoke(clip);
                Destroy(this);
            }
        }
    }
}
