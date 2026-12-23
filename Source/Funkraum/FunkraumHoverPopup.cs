using UnityEngine;
using UnityEngine.UI;

namespace EnigmaMod.UI
{
    internal sealed partial class FunkraumEnigma
    {
        private Canvas enigmaHoverCanvas;
        private RectTransform enigmaHoverBox;
        private Text enigmaHoverLabel;
        private string pointerHint;
        private Vector2 pointerHintPosition;
        private static Font sharedUiFont;
        private static Font sharedSansFont;
        private static AssetBundle sharedUiFontBundle;
        private static string loadedHudFontMode;

        internal static Font LoadUiFont()
        {
            string mode = string.Equals((EnigmaConfig.Current.HudFont ?? "").Trim(), "sans", System.StringComparison.OrdinalIgnoreCase)
                ? "sans" : "fraktur";
            if (mode == "sans")
            {
                if (sharedSansFont != null) { loadedHudFontMode = mode; return sharedSansFont; }
                sharedSansFont = LoadFallbackSansFont();
                loadedHudFontMode = mode;
                return sharedSansFont;
            }
            if (sharedUiFont != null && loadedHudFontMode == mode) return sharedUiFont;
            string bundlePath = ModPaths.ModelsFile("enigma_font");
            try
            {
                if (sharedUiFontBundle == null && System.IO.File.Exists(bundlePath))
                    sharedUiFontBundle = AssetBundle.LoadFromFile(bundlePath);
                if (sharedUiFontBundle != null)
                {
                    sharedUiFont = sharedUiFontBundle.LoadAsset<Font>("KriegsmarineFraktur1939");
                    if (sharedUiFont == null)
                    {
                        Font[] all = sharedUiFontBundle.LoadAllAssets<Font>();
                        if (all != null && all.Length > 0) sharedUiFont = all[0];
                    }
                    if (sharedUiFont != null)
                    {
                        loadedHudFontMode = mode;
                        return sharedUiFont;
                    }
                }
                Debug.LogWarning("[EnigmaMod] enigma_font bundle unavailable at " + bundlePath + "; falling back to OS fonts");
            }
            catch (System.Exception e)
            {
                Debug.LogWarning("[EnigmaMod] Failed loading enigma_font bundle: " + e.Message);
            }
            if (sharedSansFont == null) sharedSansFont = LoadFallbackSansFont();
            sharedUiFont = sharedSansFont;
            loadedHudFontMode = mode;
            return sharedUiFont;
        }

        private static Font LoadFallbackSansFont()
        {
            string[] candidates = { "Segoe UI", "Arial", "Liberation Sans", "DejaVu Sans" };
            Font f;
            try
            {
                f = Font.CreateDynamicFontFromOSFont(candidates, 16);
            }
            catch
            {
                f = null;
            }
            if (f == null)
                f = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            if (f == null)
                f = Resources.GetBuiltinResource<Font>("Arial.ttf");
            return f;
        }

        internal static void UnloadUiFont()
        {
            sharedUiFont = null;
            sharedSansFont = null;
            loadedHudFontMode = null;
            if (sharedUiFontBundle != null)
            {
                sharedUiFontBundle.Unload(true);
                sharedUiFontBundle = null;
            }
        }

        private void SetPointerHint(string text, Vector2 position)
        {
            pointerHint = text;
            pointerHintPosition = position;
        }

        private void HidePointerHint()
        {
            pointerHint = null;
            if (enigmaHoverCanvas != null) enigmaHoverCanvas.enabled = false;
        }

        private bool UpdatePointerHint()
        {
            if (guideHidden || string.IsNullOrEmpty(pointerHint) || keyBookOpen ||
                (showReception && (cipherSheet == null || !cipherSheet.Held)) ||
                machine == null || !machine.gameObject.activeInHierarchy)
            {
                if (enigmaHoverCanvas != null) enigmaHoverCanvas.enabled = false;
                return false;
            }
            EnsureEnigmaHoverUi();
            Font activeFont = LoadUiFont();
            if (enigmaHoverLabel.font != activeFont) enigmaHoverLabel.font = activeFont;
            float scale = Mathf.Clamp(Mathf.Min(Screen.width / 1280f, Screen.height / 760f), 0.75f, 2.2f);
            int fontSize = Mathf.RoundToInt(16f * scale);
            enigmaHoverLabel.fontSize = fontSize;
            enigmaHoverLabel.text = pointerHint;

            float padX = 11f * scale;
            float padY = 7f * scale;
            float maxBoxW = Mathf.Clamp(480f * scale, 240f, Screen.width - 24f);
            // Measure wrapping at the final text width, independent of the previous box size.
            float singleW = Mathf.Min(maxBoxW, Mathf.Max(110f * scale, enigmaHoverLabel.preferredWidth + padX * 2f + 4f));
            enigmaHoverLabel.rectTransform.sizeDelta = new Vector2(singleW - padX * 2f, 1f);
            float boxH = Mathf.Max(28f * scale, Mathf.Ceil(enigmaHoverLabel.preferredHeight) + padY * 2f);

            enigmaHoverBox.sizeDelta = new Vector2(singleW, boxH);
            enigmaHoverLabel.rectTransform.anchoredPosition = new Vector2(padX, -padY);
            enigmaHoverLabel.rectTransform.sizeDelta = new Vector2(singleW - padX * 2f, boxH - padY * 2f);

            float px = Mathf.Clamp(pointerHintPosition.x + 16f * scale, 8f, Screen.width - singleW - 8f);
            float py = pointerHintPosition.y - boxH - 14f * scale;
            if (py < 8f) py = Mathf.Min(Screen.height - boxH - 8f, pointerHintPosition.y + 18f * scale);
            enigmaHoverBox.position = new Vector3(px, py, 0f);
            enigmaHoverCanvas.enabled = true;
            return true;
        }

        private void EnsureEnigmaHoverUi()
        {
            if (enigmaHoverCanvas != null) return;
            var root = new GameObject("EnigmaHoverCanvas", typeof(RectTransform));
            root.transform.SetParent(transform, false);
            enigmaHoverCanvas = root.AddComponent<Canvas>();
            enigmaHoverCanvas.renderMode = RenderMode.ScreenSpaceOverlay;
            // Always render above Enigma_Guide (10017) so hover tooltips are never hidden behind the HUD.
            enigmaHoverCanvas.sortingOrder = 10050;

            var box = new GameObject("Box", typeof(RectTransform));
            box.transform.SetParent(root.transform, false);
            enigmaHoverBox = box.GetComponent<RectTransform>();
            enigmaHoverBox.anchorMin = enigmaHoverBox.anchorMax = enigmaHoverBox.pivot = Vector2.zero;
            enigmaHoverBox.sizeDelta = new Vector2(220f, 28f);
            var fill = box.AddComponent<Image>();
            fill.color = new Color(0.055f, 0.070f, 0.063f, 0.95f);
            fill.raycastTarget = false;
            var border = box.AddComponent<Outline>();
            border.effectColor = new Color(0.70f, 0.59f, 0.39f, 0.85f);
            border.effectDistance = new Vector2(1f, -1f);

            var label = new GameObject("Text", typeof(RectTransform));
            label.transform.SetParent(box.transform, false);
            enigmaHoverLabel = label.AddComponent<Text>();
            enigmaHoverLabel.font = LoadUiFont();
            enigmaHoverLabel.fontSize = 14;
            enigmaHoverLabel.color = new Color(0.965f, 0.943f, 0.835f);
            enigmaHoverLabel.alignment = TextAnchor.MiddleLeft;
            enigmaHoverLabel.horizontalOverflow = HorizontalWrapMode.Wrap;
            enigmaHoverLabel.verticalOverflow = VerticalWrapMode.Overflow;
            enigmaHoverLabel.supportRichText = false;
            enigmaHoverLabel.raycastTarget = false;
            var rt = enigmaHoverLabel.rectTransform;
            rt.anchorMin = rt.anchorMax = rt.pivot = Vector2.up;
        }
    }
}
