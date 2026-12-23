using System;
using System.IO;
using System.Reflection;
using DWS.Common.InjectionFramework;
using UBOAT.Game.Core.Mods;
using UnityEngine;

namespace EnigmaMod
{
    [Serializable]
    public class EnigmaConfig
    {
        public bool SoundEnabled = true;
        public bool TickSoundEnabled = true;
        public bool PerCharAnimation = true;
        public float DecryptSpeedMultiplier = 1f;

        // Who copies the Morse at the radio desk (see ReceptionLevel). Crew operator by default:
        // most players cannot read Morse by ear.
        public int ReceptionLevel = (int)global::EnigmaMod.ReceptionLevel.Crew;

        public string LanguageOverride = "";

        // 2D HUD & tooltip font: "fraktur" (KriegsmarineFraktur1939) or "sans" (OS sans-serif).
        public string HudFont = "fraktur";

        // Informational logs (registry, journal and radio views, preprocessing)
        // fire every frame while a message decrypts. Off by default; warnings and
        // errors are always logged.
        public bool VerboseLog = false;

        private static EnigmaConfig current;
        private static string savePath;

        public static EnigmaConfig Current
        {
            get
            {
                if (current == null)
                {
                    current = new EnigmaConfig();
                }
                return current;
            }
        }

        public static void Load(Assembly modAssembly)
        {
            try
            {
                var modManager = ScriptableObjectSingleton.LoadSingleton<ModManager>();
                if (modManager != null)
                {
                    var mod = modManager.GetMod(modAssembly);
                    if (mod != null)
                    {
                        savePath = Path.Combine(mod.Path, "config.json");
                    }
                }

                if (string.IsNullOrEmpty(savePath))
                {
                    savePath = Path.Combine(Application.persistentDataPath, "EnigmaMod", "config.json");
                }

                if (File.Exists(savePath))
                {
                    string json = File.ReadAllText(savePath);
                    current = JsonUtility.FromJson<EnigmaConfig>(json) ?? new EnigmaConfig();
                    Debug.Log($"[EnigmaMod] EnigmaConfig.Load: loaded from '{savePath}'");
                }
                else
                {
                    current = new EnigmaConfig();
                    Save();
                    Debug.Log($"[EnigmaMod] EnigmaConfig.Load: created default config at '{savePath}'");
                }
            }
            catch (Exception e)
            {
                Debug.LogError($"[EnigmaMod] EnigmaConfig.Load: FAILED — {e.Message}");
                current = new EnigmaConfig();
            }
        }

        public static void Save()
        {
            try
            {
                if (string.IsNullOrEmpty(savePath)) return;

                var dir = Path.GetDirectoryName(savePath);
                if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                {
                    Directory.CreateDirectory(dir);
                }

                string json = JsonUtility.ToJson(current, true);
                File.WriteAllText(savePath, json);
            }
            catch (Exception e)
            {
                Debug.LogError($"[EnigmaMod] EnigmaConfig.Save: FAILED — {e.Message}");
            }
        }
    }
}
