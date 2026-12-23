using System;
using System.Reflection;
using HarmonyLib;
using UBOAT.Game;
using UnityEngine;

namespace EnigmaMod
{
    public class EnigmaMod : IUserMod
    {
        private static Harmony harmony;

        public void OnLoaded()
        {
            Debug.Log("[EnigmaMod] ======= ENIGMA MOD LOADING =======");
            EnigmaConfig.Load(GetType().Assembly);
            NavalBook.DataDirectory = ModPaths.ModelsDir;
            try
            {
                Debug.Log("[EnigmaMod] Version: 1.0.1");
                Debug.Log("[EnigmaMod] Assembly: " + GetType().Assembly.FullName);
                Debug.Log("[EnigmaMod] Game version: " + Application.unityVersion);
                Debug.Log("[EnigmaMod] Platform: " + Application.platform);

                // Перезагрузка мода без перезапуска игры навешала бы вторые постфиксы — снимаем старые.
                harmony = new Harmony("com.uboat.enigmamod");
                harmony.UnpatchAll(harmony.Id);

                foreach (var type in GetType().Assembly.GetTypes())
                {
                    var patchAttrs = type.GetCustomAttributes(typeof(HarmonyPatch), false);
                    if (patchAttrs.Length == 0)
                        continue;
                    Debug.Log($"[EnigmaMod] Processing patch class: {type.Name}");
                    foreach (var method in type.GetMethods(BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public))
                    {
                        var methodPatches = method.GetCustomAttributes(typeof(HarmonyPatch), false);
                        if (methodPatches.Length == 0)
                            continue;
                        var hp = (HarmonyPatch)methodPatches[0];
                        var targetType = hp.info.declaringType;
                        var targetMethodName = hp.info.methodName;
                        if (targetType == null || targetMethodName == null)
                            continue;
                        var original = AccessTools.Method(targetType, targetMethodName);
                        if (original != null)
                        {
                            var hm = new HarmonyMethod(method);
                            bool isPrefix = method.GetCustomAttributes(typeof(HarmonyPrefix), false).Length > 0;
                            bool isTranspiler = method.GetCustomAttributes(typeof(HarmonyTranspiler), false).Length > 0;
                            if (isPrefix)
                                harmony.Patch(original, prefix: hm);
                            else if (isTranspiler)
                                harmony.Patch(original, transpiler: hm);
                            else
                                harmony.Patch(original, postfix: hm);
                            Debug.Log($"[EnigmaMod]   Patched: {targetType.Name}.{targetMethodName}");
                        }
                        else
                        {
                            Debug.LogError($"[EnigmaMod]   FAIL: {targetType.Name}.{targetMethodName} not found");
                        }
                    }
                }
                Debug.Log("[EnigmaMod] Patching complete.");

                // Двойная загрузка: игра может скомпилировать и загрузить сборку мода повторно
                // (boot + вход в кампанию). Живая копия держит патчи и стейты, старая остаётся
                // в домене пустой — диагностика по ней врёт, а её стейты теряются. Логируем дубль
                // и переносим его стейты в текущую копию (идемпотентно).
                ReportDuplicateAssemblies();
                DecryptionRegistry.AdoptFromOtherCopies();

                // The 3D M4 on the radio-room desk (Funkraum) is the only machine UI.
                global::EnigmaMod.UI.FunkraumEnigma.Install();
            }
            catch (Exception e)
            {
                Debug.LogError($"[EnigmaMod] FAILED to load: {e.Message}\n{e.StackTrace}");
            }
            Debug.Log("[EnigmaMod] ======= ENIGMA MOD LOADED =======");
        }

        private static void ReportDuplicateAssemblies()
        {
            Assembly mine = typeof(EnigmaMod).Assembly;
            foreach (Assembly asm in AppDomain.CurrentDomain.GetAssemblies())
            {
                if (asm == mine) continue;
                if (!string.Equals(asm.GetName().Name, "EnigmaMod", StringComparison.Ordinal)) continue;
                Debug.LogWarning("[EnigmaMod] DOUBLE LOAD: previous copy of the mod is still loaded: " + asm.FullName);
            }
        }
    }
}
