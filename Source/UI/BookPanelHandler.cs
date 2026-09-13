using System;
using System.Collections.Generic;
using System.Text;
using DWS.Common.InjectionFramework;
using TMPro;
using UBOAT.Game.Core.Input;
using UBOAT.Game.Core.Time;
using UnityEngine;

namespace EnigmaMod.UI
{
    /// <summary>
    /// Drives the Enigma workspace (EnigmaPanel): the machine view (encode/decode
    /// text areas + keyboard typing) and the key-book overlay (book-panel).
    ///
    /// Opened from the radio room station action ("Энигма"). While open the panel
    /// registers a GameInput blockade so the game ignores movement/shortcuts and
    /// the operator can type freely.
    ///
    /// Keys:
    ///   Esc        — close the workspace
    ///   Tab        — toggle the key book (machine stays underneath)
    ///   A..Z       — type into the machine (TextEncode = input, TextDecode = output)
    ///   Backspace  — delete the last typed letter
    ///   Delete     — reset the machine
    ///   F2         — set the rotor window key (Spruchschlüssel)
    ///   (key setup) A..Z edit · Backspace delete · Enter apply · Esc cancel
    ///   (book open) ← / → — previous/next month, [ / ] — previous/next year
    ///
    /// The machine key (Walzenlage, thin rotor, UKW, Ringstellung, Stecker) comes
    /// from the daily book for the current in-game date; the window positions
    /// (Spruchschlüssel) can be set per message with F2.
    ///
    /// Lampboard: the "Enigma/lamps/a..z" images sit behind the lamp panel and are
    /// visible through its letter-shaped holes. They are all white (unlit) by
    /// default; while any A..Z key is held the lamp of the machine's output letter
    /// turns yellow. Done at runtime (white fill sprite) so no bundle rebuild is
    /// needed, and the yellow lamp sprite asset stays untouched.
    /// </summary>
    public sealed class BookPanelHandler : MonoBehaviour
    {
        private const int SectionCount = 3;

        private static readonly string[] MonthNames =
        {
            "", "Januar", "Februar", "März", "April", "Mai", "Juni",
            "Juli", "August", "September", "Oktober", "November", "Dezember"
        };

        private GameObject panel;
        private GameObject bookPanel;
        private TextMeshProUGUI header;
        private TextMeshProUGUI body;
        private TextMeshProUGUI footer;
        private TextMeshProUGUI encodeText;
        private TextMeshProUGUI decodeText;

        private EnigmaState machineState;
        private DateTime machineKeyDate;
        private string inputBuffer = string.Empty;
        private string outputBuffer = string.Empty;

        // Lampboard: the 26 "Enigma/lamps/a..z" Images sit behind the lamp panel and
        // show through its letter-shaped holes. Unlit = a white fill, lit = the
        // original yellow lamp sprite (kept as the current look). Driven purely at
        // runtime so no asset-bundle rebuild is needed.
        private readonly Dictionary<char, UnityEngine.UI.Image> lampImages = new Dictionary<char, UnityEngine.UI.Image>();
        private readonly Dictionary<char, Sprite> lampOriginalSprites = new Dictionary<char, Sprite>();
        private Sprite lampWhiteSprite;
        // '\0' is not a lamp, so the first SetLamp(null) is not swallowed by the
        // "already shown" cache.
        private char? shownLamp = '\0';

        // Rotor indicator: the four vertical sliders in "Enigma/rotor-markers" and
        // the four letter texts in "Enigma/rotars" (rotors-1..4), left to right.
        private UnityEngine.UI.Slider[] rotorSliders;
        private TextMeshProUGUI[] rotorLetters;
        // True while RenderRotors() writes slider values, so the onValueChanged
        // callbacks fired by that write are ignored.
        private bool updatingRotors;
        private char lastOutputLetter;
        private bool hasOutputLetter;

        private GameInput gameInput;

        private int section;
        private int year = 1939;
        private int month = 9;
        private bool open;
        private bool bookOpen;
        private bool keySetup;
        private string setupBuffer = string.Empty;

        public void Initialize(GameObject panel, GameObject bookPanel)
        {
            this.panel = panel;
            this.bookPanel = bookPanel;

            header = FindTmp(bookPanel, PrefabNames.BookHeader);
            body = FindTmp(bookPanel, PrefabNames.BookText);
            footer = FindTmp(bookPanel, PrefabNames.BookFooter);
            encodeText = FindTmp(panel, PrefabNames.EncodeText);
            decodeText = FindTmp(panel, PrefabNames.DecodeText);

            BuildLampMap();
            BuildRotorDisplay();

            if (bookPanel != null)
                bookPanel.SetActive(false);
            if (panel != null)
                panel.SetActive(false);

            machineState = null;
            machineKeyDate = DateTime.MinValue;

            Debug.Log($"[EnigmaMod] BookPanelHandler: header={(header != null)}, body={(body != null)}, footer={(footer != null)}, encode={(encodeText != null)}, decode={(decodeText != null)}");

            // Presentation: keep everything inside the paper page. Set here (not
            // only in the prefab) so tweaks need no AssetBundle rebuild.
            if (header != null)
            {
                header.alignment = TextAlignmentOptions.Center;
                header.fontSize = 30f;
                header.enableWordWrapping = false;
                header.overflowMode = TextOverflowModes.Overflow;
            }
            if (body != null)
            {
                body.alignment = TextAlignmentOptions.TopLeft;
                body.fontSize = 24f;
                body.enableWordWrapping = true;
                body.overflowMode = TextOverflowModes.Overflow;
            }
            if (footer != null)
            {
                footer.alignment = TextAlignmentOptions.Center;
                footer.fontSize = 15f;
                footer.enableWordWrapping = false;
                footer.overflowMode = TextOverflowModes.Overflow;
            }
            if (encodeText != null)
            {
                encodeText.alignment = TextAlignmentOptions.TopLeft;
                encodeText.fontSize = 22f;
                encodeText.enableWordWrapping = true;
                encodeText.overflowMode = TextOverflowModes.Overflow;
            }
            if (decodeText != null)
            {
                decodeText.alignment = TextAlignmentOptions.TopLeft;
                decodeText.fontSize = 22f;
                decodeText.enableWordWrapping = true;
                decodeText.overflowMode = TextOverflowModes.Overflow;
            }

            // Restyle the (otherwise bright) vertical scrollbar to a subtle ink strip.
            if (bookPanel != null)
            {
                var scroll = bookPanel.transform.Find("Scroll View");
                var sb = scroll != null ? scroll.Find("Scrollbar Vertical") : null;
                if (sb != null)
                {
                    var img = sb.GetComponent<UnityEngine.UI.Image>();
                    if (img != null)
                        img.color = new Color(0.15f, 0.11f, 0.07f, 0.35f);
                    var rt = sb as RectTransform;
                    if (rt != null)
                    {
                        var sd = rt.sizeDelta;
                        sd.x = 10f;
                        rt.sizeDelta = sd;
                    }
                }
            }

            Render();
            RenderMachine();
        }

        /// <summary>
        /// Builds the machine key for the current in-game day, rebuilding it when
        /// the day changes. Called on open (the campaign date is not final at
        /// panel-install time).
        /// </summary>
        private void EnsureMachineKey()
        {
            var date = CurrentGameDate().Date;
            if (machineState != null && date == machineKeyDate)
                return;

            var daily = DailyKey.ForDate(date.Year, date.Month, date.Day);
            machineState = EnigmaCipherEngine.CreateState(daily.ToEnigmaKey(), daily.WindowPositions);
            machineKeyDate = date;
            inputBuffer = string.Empty;
            outputBuffer = string.Empty;
            Debug.Log($"[EnigmaMod] BookPanelHandler: machine key for {date:yyyy-MM-dd} = {daily.Walzenlage} ukw={daily.ThinReflector} rings={daily.RingSettings} pos={daily.WindowPositions}");
        }

        private static DateTime CurrentGameDate()
        {
            try
            {
                var gt = InjectionFramework.Instance != null
                    ? InjectionFramework.Instance.GetInstance<GameTime>()
                    : null;
                if (gt != null)
                    return gt.CurrentDateTime;
            }
            catch
            {
                // fall through to the system clock
            }
            return DateTime.Now;
        }

        private static TextMeshProUGUI FindTmp(GameObject root, string path)
        {
            if (root == null)
                return null;
            // Paths in PrefabNames are absolute from EnigmaPanel; strip the
            // 'book-panel/' prefix when searching inside the overlay itself.
            var relative = path;
            var prefix = PrefabNames.BookPanel + "/";
            if (relative.StartsWith(prefix, StringComparison.Ordinal))
                relative = relative.Substring(prefix.Length);
            var t = root.transform.Find(relative);
            return t == null ? null : t.GetComponent<TextMeshProUGUI>();
        }

        private void Update()
        {
            if (panel == null)
                return;

            // External activation via MCP/ui_set is still adopted for tests.
            bool externallyOpen = panel.activeInHierarchy;
            if (externallyOpen != open)
            {
                open = externallyOpen;
                if (open)
                {
                    AcquireBlockade();
                    EnsureMachineKey();
                    RenderMachine();
                }
                else
                {
                    ReleaseBlockade();
                }
            }

            if (!open)
                return;

            if (Input.GetKeyDown(KeyCode.Escape))
            {
                if (keySetup)
                {
                    CancelKeySetup();
                    return;
                }
                CloseAll();
                return;
            }

            if (Input.GetKeyDown(KeyCode.Tab))
            {
                ToggleBook();
                return;
            }

            if (Input.GetKeyDown(KeyCode.F2))
            {
                ToggleKeySetup();
                return;
            }

            if (bookOpen)
            {
                HandleBookKeys();
                SetLamp(null);
                return;
            }

            HandleMachineTyping();

            // Lampboard: light the last output letter while any A..Z key is held.
            if (keySetup)
            {
                SetLamp(null);
                return;
            }

            bool held = false;
            for (int i = 0; i < 26; i++)
            {
                if (Input.GetKey((KeyCode)((int)KeyCode.A + i)))
                {
                    held = true;
                    break;
                }
            }
            SetLamp(held && hasOutputLetter ? lastOutputLetter : (char?)null);
        }

        private void HandleBookKeys()
        {
            bool changed = false;
            if (Input.GetKeyDown(KeyCode.LeftArrow))
            {
                month--;
                if (month < 1) { month = 12; year--; }
                changed = true;
            }
            if (Input.GetKeyDown(KeyCode.RightArrow))
            {
                month++;
                if (month > 12) { month = 1; year++; }
                changed = true;
            }
            if (Input.GetKeyDown(KeyCode.LeftBracket)) { year--; changed = true; }
            if (Input.GetKeyDown(KeyCode.RightBracket)) { year++; changed = true; }

            if (changed)
                Render();
        }

        private void HandleMachineTyping()
        {
            EnsureMachineKey();

            if (keySetup)
            {
                HandleKeySetupInput();
                return;
            }

            if (Input.GetKeyDown(KeyCode.Backspace))
            {
                Backspace();
                return;
            }
            if (Input.GetKeyDown(KeyCode.Delete))
            {
                ResetMachine();
                return;
            }

            string typed = ReadTypedLetters();
            if (typed.Length == 0)
                return;

            bool changed = false;
            foreach (char c in typed)
            {
                machineState.Step();
                char outCh = machineState.Process(c);
                inputBuffer += c;
                outputBuffer += outCh;
                lastOutputLetter = outCh;
                hasOutputLetter = true;
                changed = true;
            }

            if (changed)
            {
                RenderMachine();
                TypewriterAudio.PlayTick();
            }
        }

        /// <summary>
        /// Letters pressed this frame, read from the physical key positions
        /// (KeyCode.A..Z). Unlike Input.inputString this is independent of the
        /// OS keyboard layout — on a Cyrillic layout inputString yields
        /// non-Latin characters that the machine cannot use.
        /// </summary>
        private static string ReadTypedLetters()
        {
            var sb = new StringBuilder(4);
            for (int i = 0; i < 26; i++)
            {
                if (Input.GetKeyDown((KeyCode)((int)KeyCode.A + i)))
                    sb.Append((char)('A' + i));
            }
            return sb.ToString();
        }

        // ---- lampboard ----

        /// <summary>
        /// Caches the 26 lamp Images under "Enigma/lamps" (named a..z) and turns
        /// them all off.
        /// </summary>
        private void BuildLampMap()
        {
            if (lampImages.Count > 0)
                return;

            var root = panel != null ? panel.transform.Find("Enigma/lamps") : null;
            if (root == null)
            {
                Debug.LogWarning("[EnigmaMod] BookPanelHandler: 'Enigma/lamps' not found — lamps disabled");
                return;
            }

            for (int i = 0; i < 26; i++)
            {
                char c = (char)('a' + i);
                var t = root.Find(c.ToString());
                var img = t != null ? t.GetComponent<UnityEngine.UI.Image>() : null;
                if (img == null)
                    continue;
                lampImages[c] = img;
                lampOriginalSprites[c] = img.sprite;
            }

            shownLamp = '\0';
            SetLamp(null);
            Debug.Log($"[EnigmaMod] BookPanelHandler: lamp map built ({lampImages.Count})");
        }

        /// <summary>A flat white sprite used as the "unlit" fill (4x4, stretched to the lamp rect).</summary>
        private Sprite GetLampWhiteSprite()
        {
            if (lampWhiteSprite != null)
                return lampWhiteSprite;

            var tex = new Texture2D(4, 4, TextureFormat.RGBA32, false);
            tex.name = "EnigmaLampWhite";
            var px = new Color32[16];
            for (int i = 0; i < px.Length; i++)
                px[i] = new Color32(255, 255, 255, 255);
            tex.SetPixels32(px);
            tex.Apply();
            lampWhiteSprite = Sprite.Create(tex, new Rect(0, 0, 4, 4), new Vector2(0.5f, 0.5f), 100f);
            lampWhiteSprite.name = "EnigmaLampWhite";
            return lampWhiteSprite;
        }

        /// <summary>
        /// Shows the lamp for <paramref name="letter"/> (an output letter A..Z) and
        /// leaves every other lamp unlit. Pass null for "all off".
        /// </summary>
        private void SetLamp(char? letter)
        {
            if (shownLamp == letter)
                return;
            shownLamp = letter;

            if (lampImages.Count == 0)
                return;

            var white = GetLampWhiteSprite();
            foreach (var kv in lampImages)
            {
                bool lit = letter.HasValue && char.ToLowerInvariant(letter.Value) == kv.Key;
                Sprite original;
                kv.Value.sprite = lit && lampOriginalSprites.TryGetValue(kv.Key, out original) && original != null
                    ? original
                    : white;
                kv.Value.color = Color.white;
            }
        }

        // ---- rotor indicator ----

        /// <summary>
        /// Caches the four sliders under "Enigma/rotor-markers" (ordered left to
        /// right) and the four letter texts under "Enigma/rotars" (rotors-1..4).
        /// </summary>
        private void BuildRotorDisplay()
        {
            if (rotorSliders != null)
                return;

            var markers = panel != null ? panel.transform.Find("Enigma/rotor-markers") : null;
            var sliders = new List<UnityEngine.UI.Slider>();
            if (markers != null)
            {
                for (int i = 0; i < markers.childCount; i++)
                {
                    var sl = markers.GetChild(i).GetComponent<UnityEngine.UI.Slider>();
                    if (sl != null)
                        sliders.Add(sl);
                }
            }
            sliders.Sort((a, b) => SliderX(a).CompareTo(SliderX(b)));
            rotorSliders = sliders.ToArray();

            var rotars = panel != null ? panel.transform.Find("Enigma/rotars") : null;
            var letters = new List<TextMeshProUGUI>();
            for (int i = 1; i <= 4; i++)
            {
                var t = rotars != null ? rotars.Find("rotors-" + i) : null;
                letters.Add(t != null ? t.GetComponent<TextMeshProUGUI>() : null);
            }
            rotorLetters = letters.ToArray();

            // The sliders sit under the lamp panel (and the lamp sprites), which
            // would swallow the pointer — make those purely decorative.
            UnblockSliderRaycasts();

            for (int i = 0; i < rotorSliders.Length; i++)
            {
                int index = i;
                rotorSliders[i].onValueChanged.AddListener(value => OnRotorSliderChanged(index, value));
            }

            Debug.Log($"[EnigmaMod] BookPanelHandler: rotor display sliders={rotorSliders.Length} letters={rotorLetters.Length}");
        }

        private void UnblockSliderRaycasts()
        {
            if (panel == null)
                return;

            var lampPanel = panel.transform.Find("Enigma/lamp-panel");
            var lampPanelImage = lampPanel != null ? lampPanel.GetComponent<UnityEngine.UI.Image>() : null;
            if (lampPanelImage != null)
                lampPanelImage.raycastTarget = false;

            foreach (var kv in lampImages)
            {
                if (kv.Value != null)
                    kv.Value.raycastTarget = false;
            }
        }

        /// <summary>
        /// A rotor slider was dragged: point that rotor at the new letter. This is
        /// the mouse equivalent of the F2 window-position setup, so the message
        /// buffers are cleared.
        /// </summary>
        private void OnRotorSliderChanged(int index, float value)
        {
            if (updatingRotors || keySetup || machineState == null)
                return;
            if (rotorSliders == null || index < 0 || index >= rotorSliders.Length)
                return;

            int slot = Mathf.Clamp(Mathf.RoundToInt(value - rotorSliders[index].minValue), 0, 25);
            char letter = (char)('A' + slot);

            string positions = machineState.GetPositions();
            if (index >= positions.Length || positions[index] == letter)
                return;

            var chars = positions.ToCharArray();
            chars[index] = letter;
            machineState.SetPositions(new string(chars));

            inputBuffer = string.Empty;
            outputBuffer = string.Empty;
            hasOutputLetter = false;
            SetLamp(null);
            RenderMachine();
            Debug.Log($"[EnigmaMod] BookPanelHandler: rotor {index + 1} set to {letter} via slider -> {machineState.GetPositions()}");
        }

        private static float SliderX(UnityEngine.UI.Slider slider)
        {
            var rt = slider != null ? slider.transform as RectTransform : null;
            return rt != null ? rt.anchoredPosition.x : 0f;
        }

        /// <summary>
        /// Points the rotor indicator at the machine's current window letters:
        /// A = slider minimum, one step per letter (Enigma has 26 positions).
        /// </summary>
        private void RenderRotors()
        {
            if (rotorSliders == null || rotorSliders.Length == 0)
                return;

            string pos = machineState == null
                ? string.Empty
                : (keySetup ? setupBuffer : machineState.GetPositions());

            updatingRotors = true;
            try
            {
                for (int i = 0; i < rotorSliders.Length; i++)
                {
                    char raw = i < pos.Length ? pos[i] : 'A';
                    char letter = char.ToUpperInvariant(raw);

                    if (rotorLetters != null && i < rotorLetters.Length && rotorLetters[i] != null)
                        rotorLetters[i].text = raw.ToString();

                    if (letter < 'A' || letter > 'Z')
                        continue;

                    var sl = rotorSliders[i];
                    if (sl != null)
                        sl.value = sl.minValue + (letter - 'A');
                }
            }
            finally
            {
                updatingRotors = false;
            }
        }

        private void Backspace()
        {
            if (inputBuffer.Length == 0)
                return;
            inputBuffer = inputBuffer.Substring(0, inputBuffer.Length - 1);
            if (outputBuffer.Length > 0)
                outputBuffer = outputBuffer.Substring(0, outputBuffer.Length - 1);
            hasOutputLetter = false;
            SetLamp(null);
            RenderMachine();
        }

        private void ResetMachine()
        {
            inputBuffer = string.Empty;
            outputBuffer = string.Empty;
            machineState = null;
            hasOutputLetter = false;
            SetLamp(null);
            EnsureMachineKey();
            RenderMachine();
        }

        // ---- key setup (Spruchschlüssel) ----

        private void ToggleKeySetup()
        {
            if (bookOpen)
                return;

            keySetup = !keySetup;
            if (keySetup)
                setupBuffer = machineState != null ? machineState.GetPositions() : string.Empty;
            RenderMachine();
            Debug.Log($"[EnigmaMod] BookPanelHandler.ToggleKeySetup: keySetup={keySetup}, buffer='{setupBuffer}'");
        }

        private void CancelKeySetup()
        {
            keySetup = false;
            RenderMachine();
        }

        private void HandleKeySetupInput()
        {
            if (Input.GetKeyDown(KeyCode.Return) || Input.GetKeyDown(KeyCode.KeypadEnter))
            {
                ApplyKeySetup();
                return;
            }
            if (Input.GetKeyDown(KeyCode.Backspace))
            {
                if (setupBuffer.Length > 0)
                    setupBuffer = setupBuffer.Substring(0, setupBuffer.Length - 1);
                RenderMachine();
                return;
            }

            string typed = ReadTypedLetters();
            if (typed.Length == 0)
                return;

            int max = machineState != null ? machineState.RotorCount : 4;
            bool changed = false;
            foreach (char c in typed)
            {
                if (setupBuffer.Length >= max)
                    break;
                setupBuffer += c;
                changed = true;
            }
            if (changed)
                RenderMachine();
        }

        private void ApplyKeySetup()
        {
            EnsureMachineKey();
            if (machineState != null && setupBuffer.Length == machineState.RotorCount)
            {
                machineState.SetPositions(setupBuffer);
                inputBuffer = string.Empty;
                outputBuffer = string.Empty;
                Debug.Log($"[EnigmaMod] BookPanelHandler.ApplyKeySetup: positions='{setupBuffer}'");
            }
            keySetup = false;
            RenderMachine();
        }

        // ---- open / close ----

        /// <summary>Opens the machine workspace (used by the radio-room station action).</summary>
        public void OpenMachine()
        {
            open = true;
            bookOpen = false;
            keySetup = false;
            if (panel != null)
                panel.SetActive(true);
            if (bookPanel != null)
                bookPanel.SetActive(false);
            AcquireBlockade();
            EnsureMachineKey();
            RenderMachine();
            hasOutputLetter = false;
            SetLamp(null);
            Debug.Log("[EnigmaMod] BookPanelHandler.OpenMachine: panelActive=" + (panel != null && panel.activeSelf));
        }

        /// <summary>Toggles the key-book overlay on top of the machine.</summary>
        public void ToggleBook()
        {
            if (!open)
            {
                open = true;
                if (panel != null)
                    panel.SetActive(true);
                AcquireBlockade();
                EnsureMachineKey();
            }

            bookOpen = !bookOpen;
            if (bookPanel != null)
                bookPanel.SetActive(bookOpen);
            if (bookOpen)
                Render();
            Debug.Log($"[EnigmaMod] BookPanelHandler.ToggleBook: bookOpen={bookOpen}");
        }

        /// <summary>Closes the whole workspace.</summary>
        public void CloseAll()
        {
            open = false;
            bookOpen = false;
            keySetup = false;
            if (panel != null)
                panel.SetActive(false);
            if (bookPanel != null)
                bookPanel.SetActive(false);
            ReleaseBlockade();
            hasOutputLetter = false;
            SetLamp(null);
            Debug.Log("[EnigmaMod] BookPanelHandler.CloseAll");
        }

        // Legacy aliases (older callers/tests).
        public void OpenBook() { OpenMachine(); }
        public void CloseBook() { CloseAll(); }

        private void OnDestroy()
        {
            // Never leave the game's input blockaded if the scene changes while
            // the workspace is open.
            ReleaseBlockade();
        }

        private void AcquireBlockade()
        {
            if (gameInput == null)
                gameInput = InjectionFramework.Instance != null
                    ? InjectionFramework.Instance.GetInstance<GameInput>()
                    : null;
            if (gameInput != null)
                gameInput.AddBlockade(this);
            else
                Debug.LogWarning("[EnigmaMod] BookPanelHandler: GameInput not available — game input not blocked");
        }

        private void ReleaseBlockade()
        {
            if (gameInput != null)
                gameInput.RemoveBlockade(this);
        }

        // ---- MCP / test hooks (drive the overlay without keyboard focus) ----

        public void CycleSection()
        {
            section = (section + 1) % SectionCount;
            if (bookOpen)
                Render();
        }

        public void StepMonth(int delta)
        {
            month += delta;
            while (month > 12) { month -= 12; year++; }
            while (month < 1) { month += 12; year--; }
            if (bookOpen)
                Render();
        }

        public void StepYear(int delta)
        {
            year += delta;
            if (bookOpen)
                Render();
        }

        // ---- rendering ----

        private void Render()
        {
            int m = Mathf.Clamp(month, 1, 12);
            if (header != null)
                header.text = $"{SectionTitle(section)} · {MonthNames[m]} {year}";
            if (body != null)
                body.text = BuildBody();
            if (footer != null)
                footer.text = "Esc — закрыть · Tab — книга · ←/→ — месяц · [ ] — год";
        }

        private void RenderMachine()
        {
            if (encodeText != null)
            {
                string keyLine = "<color=#888888><size=70%>" + BuildKeyLine() + "</size></color>";
                string body = keySetup ? string.Empty : Group4(inputBuffer);
                encodeText.text = body.Length > 0 ? keyLine + "\n" + body : keyLine;
            }
            if (decodeText != null)
                decodeText.text = Group4(outputBuffer);

            RenderRotors();
        }

        private string BuildKeyLine()
        {
            if (machineState == null)
                return string.Empty;

            var date = machineKeyDate == DateTime.MinValue ? CurrentGameDate().Date : machineKeyDate;
            var daily = DailyKey.ForDate(date.Year, date.Month, date.Day);
            string pos = keySetup
                ? setupBuffer.PadRight(machineState.RotorCount, '_')
                : machineState.GetPositions();
            string line = $"{daily.Walzenlage} · {daily.ThinReflector} · {daily.RingSettings} · {pos}";
            if (keySetup)
                line += "   Enter — применить · Esc — отмена";
            return line;
        }

        private static string Group4(string s)
        {
            if (string.IsNullOrEmpty(s))
                return string.Empty;
            var sb = new StringBuilder(s.Length + s.Length / 4);
            for (int i = 0; i < s.Length; i++)
            {
                if (i > 0 && i % 4 == 0)
                    sb.Append(' ');
                sb.Append(s[i]);
            }
            return sb.ToString();
        }

        private static string SectionTitle(int s)
        {
            switch (s)
            {
                case 1: return "KENNGRUPPENBUCH";
                case 2: return "STECKERTAFEL";
                default: return "SCHLÜSSELTAFEL";
            }
        }

        private string BuildBody()
        {
            if (section == 1)
                return "Spalte 7\n\nSchlüsselkenngruppen:\nJKM  OGI  NCJ  GLP\n\nVerfahrenkenngruppen:\nQWE  RTZ  UIO  ASD\n\n(заглушка — данные подключит движок процедуры)";

            int m = Mathf.Clamp(month, 1, 12);
            int days = DateTime.DaysInMonth(year, m);

            if (section == 2)
            {
                var stecker = new StringBuilder();
                stecker.Append("Steckerverbindungen\n\nTag  Stecker\n");
                for (int d = 1; d <= days; d++)
                {
                    var k = DailyKey.ForDate(year, m, d);
                    stecker.Append(d.ToString("00")).Append("   ").Append(k.Plugboard).Append('\n');
                }
                return stecker.ToString();
            }

            var sb = new StringBuilder();
            sb.Append("Tag  Walzenlage     UKW  Ringst Grundst\n");
            for (int d = 1; d <= days; d++)
            {
                var k = DailyKey.ForDate(year, m, d);
                sb.Append(d.ToString("00")).Append("   ")
                  .Append(k.Walzenlage.PadRight(15)).Append(' ')
                  .Append(k.ThinReflector.ToLowerInvariant()).Append("    ")
                  .Append(k.RingSettings).Append("  ")
                  .Append(k.WindowPositions)
                  .Append('\n');
            }
            return sb.ToString();
        }
    }
}
