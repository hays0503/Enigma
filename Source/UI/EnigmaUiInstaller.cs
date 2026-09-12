using DWS.Common.InjectionFramework;
using DWS.Common.Resources;
using UnityEngine;

namespace EnigmaMod.UI
{
    /// <summary>
    /// Instantiates the EnigmaPanel prefab from the mod's asset bundle
    /// ("Bundles/enigma") into the game's GUI viewport, mirrors
    /// RadioNavigation's RadioInstaller, and attaches BookPanelHandler.
    /// Falls back silently (TMP-only mod keeps working) if the bundle or
    /// the prefab is missing.
    /// </summary>
    internal static class EnigmaUiInstaller
    {
        private const string ViewportPath = "/GUI/Viewport";
        private const string PrefabName = "EnigmaPanel";

        private static GameObject panel;

        public static bool Installed => panel != null;

        /// <summary>Live handler for the installed panel (null until installed).</summary>
        internal static BookPanelHandler Handler { get; private set; }

        public static void TryInstall()
        {
            if (panel != null)
                return;

            Transform viewport = null;
            var viewportGo = GameObject.Find(ViewportPath);
            if (viewportGo != null)
                viewport = viewportGo.transform;
            if (viewport == null)
            {
                Debug.LogWarning($"[EnigmaMod] EnigmaUiInstaller: viewport '{ViewportPath}' not found");
                return;
            }

            ResourceManager resourceManager = null;
            if (InjectionFramework.Instance != null)
                resourceManager = InjectionFramework.Instance.GetInstance<ResourceManager>();
            if (resourceManager == null)
                resourceManager = ScriptableObjectSingleton.LoadSingleton<ResourceManager>();
            if (resourceManager == null)
            {
                Debug.LogError("[EnigmaMod] EnigmaUiInstaller: ResourceManager not found");
                return;
            }

            GameObject prefab;
            try
            {
                prefab = resourceManager.InstantiatePrefab(PrefabName);
            }
            catch (System.Exception e)
            {
                Debug.LogError($"[EnigmaMod] EnigmaUiInstaller: InstantiatePrefab('{PrefabName}') failed — {e.Message}");
                return;
            }
            if (prefab == null)
            {
                Debug.LogError($"[EnigmaMod] EnigmaUiInstaller: prefab '{PrefabName}' not found in bundle (Enigma/Bundles/enigma)");
                return;
            }

            prefab.name = PrefabName;
            prefab.transform.SetParent(viewport, false);
            prefab.transform.localPosition = Vector3.zero;
            prefab.transform.localScale = Vector3.one;

            var bookPanel = prefab.transform.Find(PrefabNames.BookPanel)?.gameObject;
            if (bookPanel == null)
                Debug.LogWarning("[EnigmaMod] EnigmaUiInstaller: 'book-panel' not found in prefab");

            var controllerGo = new GameObject("EnigmaUiController");
            controllerGo.transform.SetParent(viewport, false);
            var handler = controllerGo.AddComponent<BookPanelHandler>();
            handler.Initialize(prefab, bookPanel);
            Handler = handler;

            prefab.SetActive(false); // workspace shown via BookPanelHandler (B)
            panel = prefab;

            Debug.Log($"[EnigmaMod] EnigmaUiInstaller: panel installed (book-panel={(bookPanel != null)})");
        }
    }
}
