using System.IO;
using DWS.Common.InjectionFramework;
using UBOAT.Game.Core.Mods;
using UnityEngine;

namespace EnigmaMod
{
    internal static class ModPaths
    {
        private static string cachedRoot;

        internal static string ModRoot
        {
            get
            {
                if (!string.IsNullOrEmpty(cachedRoot)) return cachedRoot;
                try
                {
                    var manager = ScriptableObjectSingleton.LoadSingleton<ModManager>();
                    var mod = manager != null ? manager.GetMod(typeof(ModPaths).Assembly) : null;
                    if (mod != null && !string.IsNullOrEmpty(mod.Path))
                    {
                        cachedRoot = mod.Path;
                        return cachedRoot;
                    }
                }
                catch
                {
                    // Fall back to the local Mods directory when ModManager is unavailable.
                }
                return Path.Combine(Application.persistentDataPath, "Mods", "Enigma");
            }
        }

        internal static string ModelsDir => Path.Combine(ModRoot, "Models");

        internal static string ModelsFile(string fileName) => Path.Combine(ModelsDir, fileName);
    }
}
