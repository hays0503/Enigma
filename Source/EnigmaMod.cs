using System;
using System.Linq;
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
                            var postfix = new HarmonyMethod(method);
                            harmony.Patch(original, postfix: postfix);
                            Debug.Log($"[EnigmaMod]   Patched: {targetType.Name}.{targetMethodName}");
                        }
                        else
                        {
                            Debug.LogError($"[EnigmaMod]   FAIL: {targetType.Name}.{targetMethodName} not found");
                        }
                    }
                }
                // StationActionPatch injects the "Энигма" action into the list the
                // character orders menu reads (3-arg Activator.GetActionInfos).
                // GetActionInfos is overloaded, so the attribute scan (name only)
                // cannot resolve it; patch the exact overload here.
                try
                {
                    var getActionInfos = AccessTools.Method(
                        typeof(UBOAT.Game.Scene.Characters.Activators.Activator),
                        "GetActionInfos",
                        new[]
                        {
                            typeof(UBOAT.Game.Scene.Characters.PlayableCharacter),
                            typeof(UBOAT.Game.Scene.Characters.Activators.ActionContext),
                            typeof(bool)
                        });
                    if (getActionInfos != null)
                    {
                        var postfix = new HarmonyMethod(typeof(Patches.StationActionPatch).GetMethod(
                            "GetActionInfosPostfix",
                            BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public));
                        harmony.Patch(getActionInfos, postfix: postfix);
                        Debug.Log("[EnigmaMod]   Patched: Activator.GetActionInfos (3-arg, explicit)");
                    }
                    else
                    {
                        Debug.LogWarning("[EnigmaMod]   FAIL: Activator.GetActionInfos 3-arg overload not found");
                    }
                }
                catch (Exception e)
                {
                    Debug.LogWarning("[EnigmaMod]   FAIL patching Activator.GetActionInfos: " + e.Message);
                }

                Debug.Log($"[EnigmaMod] Manual patching complete.");

                // Двойная загрузка: игра может скомпилировать и загрузить сборку мода повторно
                // (boot + вход в кампанию). Живая копия держит патчи и стейты, старая остаётся
                // в домене пустой — диагностика по ней врёт, а её стейты теряются. Логируем дубль
                // и переносим его стейты в текущую копию (идемпотентно).
                ReportDuplicateAssemblies();
                DecryptionRegistry.AdoptFromOtherCopies();

                // Install the bundled Enigma UI panel when the Main Scene loads.
                global::EnigmaMod.UI.EnigmaUiBootstrap.Hook();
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
