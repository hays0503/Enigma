using DWS.Common.InjectionFramework;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace EnigmaMod.UI
{
    /// <summary>
    /// Hooks the game's scene-start event and installs the Enigma panel once
    /// the Main Scene (GUI viewport) exists. Mirrors RadioNavigation's
    /// ModBootstrapper scene subscription.
    /// </summary>
    internal static class EnigmaUiBootstrap
    {
        private const string MainSceneName = "Main Scene";
        private static bool hooked;

        public static void Hook()
        {
            if (hooked)
                return;
            SceneEventsListener.OnSceneStart -= OnSceneStart;
            SceneEventsListener.OnSceneStart += OnSceneStart;
            hooked = true;
            Debug.Log("[EnigmaMod] EnigmaUiBootstrap: scene hook registered");
        }

        private static void OnSceneStart(Scene scene)
        {
            if (scene.name != MainSceneName)
                return;
            EnigmaUiInstaller.TryInstall();
        }

        /// <summary>Opens the Enigma workspace (called by the radio-room station action).</summary>
        public static void OpenStation()
        {
            var handler = EnigmaUiInstaller.Handler;
            Debug.Log($"[EnigmaMod] EnigmaUiBootstrap.OpenStation: handler={(handler != null)}, installed={EnigmaUiInstaller.Installed}");
            if (handler != null)
                handler.OpenMachine();
            else
                Debug.LogWarning("[EnigmaMod] EnigmaUiBootstrap.OpenStation: panel not installed yet");
        }

        /// <summary>Closes the Enigma workspace (called when the station action stops).</summary>
        public static void CloseStation()
        {
            var handler = EnigmaUiInstaller.Handler;
            Debug.Log($"[EnigmaMod] EnigmaUiBootstrap.CloseStation: handler={(handler != null)}");
            if (handler != null)
                handler.CloseAll();
        }
    }
}
