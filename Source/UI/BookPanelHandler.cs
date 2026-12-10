using System;
using System.Collections;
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

        // Font sizes the mod owns at runtime for the rotor indicator. Kept here
        // (not only in the prefab) so the row stays even even if the prefab is
        // re-imported with a stray value.
        private const float RotorLetterFontSize = 16f;
        private const float RackLabelFontSize = 24f;
        private const float ActionButtonFontSize = 26f;

        // Floating document windows: one runtime clone of the key-book page per
        // section. Compact by default, draggable and resizable, several at once.
        private const float DocWindowDefaultScale = 0.55f;
        public const float DocWindowMinScale = 0.35f;
        public const float DocWindowMaxScale = 1.10f;

        // Document button tint: idle / its window is open / focused.
        private static readonly Color DocButtonIdleColor = new Color(0.87f, 0.81f, 0.69f, 1f);
        private static readonly Color DocButtonOpenColor = new Color(0.93f, 0.87f, 0.72f, 1f);
        private static readonly Color DocButtonFocusColor = new Color(1f, 0.84f, 0.45f, 1f);

        // Where a document window first appears (window-container local units).
        private static readonly Vector2[] DocWindowSlots =
        {
            new Vector2(-520f, 60f),
            new Vector2(0f, 0f),
            new Vector2(520f, -60f)
        };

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

        // Rotor rack: the four active slots under
        // "Enigma/swap-rotors/active-rotors/slot1..4". Each slot holds the wheel
        // Image (named R_Beta/R_Gamma/R1..R8) and a "RotorTextNumber" label; the
        // label shows the designation of the wheel clipped into that slot
        // (Beta/Gamma, I..VIII) rather than the slot ordinal, so it stays right
        // when the rack is reordered.
        private TextMeshProUGUI[] rotorSlotLabels;

        // Document / close buttons added to the prefab ("doc-button-1..3" and
        // "close-button" under the EnigmaPanel root). The objects live in the
        // prefab; the handlers, the target graphic and the label styling are
        // supplied here so the row stays consistent without a bundle rebuild.
        private UnityEngine.UI.Button[] docButtons;
        private TextMeshProUGUI[] docButtonLabels;
        private UnityEngine.UI.Button closeButton;
        private TextMeshProUGUI closeButtonLabel;

        // Floating document windows: runtime clones of book-panel, one per
        // section, kept under a dedicated layer so they always sit below the
        // document buttons (a focused window rises within that layer).
        private RectTransform docWindowLayer;
        private DocumentWindow[] documents;
        private int focusedSection = -1;

        /// <summary>One open (or closable) floating document window.</summary>
        private sealed class DocumentWindow
        {
            public int Section;
            public GameObject Root;
            public RectTransform Rect;
            public TextMeshProUGUI Header;
            public TextMeshProUGUI Body;
            public TextMeshProUGUI Footer;
            public bool Open;
        }

        // Rack (shelf above the machine): all ten wheels, cached in slot order
        // (active 1..4, then spare 5..10). rackSprites maps a rotor id
        // ("R_Beta", "R1".."R8", "R_Gamma") to its sprite, so the rack can be
        // re-ordered from the daily key without touching the asset bundle.
        private UnityEngine.UI.Image[] rackWheelImages;
        private readonly Dictionary<string, Sprite> rackSprites = new Dictionary<string, Sprite>();

        // The key the machine (and therefore the rack) currently shows.
        private EnigmaKey machineKey;

        // Rack contents per slot: 0 = Zusatzwalze (the thin rotor next to the UKW),
        // 1..3 = Walzen left to right (rightmost steps fastest), 4..9 = the box.
        // Null until the daily key is known; reset whenever the key changes, so a
        // manual rearrangement survives until the next day's key.
        private string[] rackLayout;

        // Rack geometry for drag-and-drop: slot rects (to find the nearest drop
        // target) and slot plate Images (drop-zone highlight).
        private RectTransform[] rackSlotRects;
        private UnityEngine.UI.Image[] rackSlotPlates;
        // Each wheel's resting anchoredPosition inside its slot, so a drag that was
        // interrupted (mouse released outside the window, panel closed mid-drag)
        // can always be put back exactly where it belongs.
        private Vector2[] rackHomePositions;
        // The wheels' resting tint, captured with their home positions, so an
        // interrupted drag restores the real colour instead of forcing white.
        private Color[] rackHomeColors;
        private Sprite slotHighlightSprite;
        private int dragSourceSlot = -1;
        private Color dragSourceColor = Color.white;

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

            // Rotor window letters (rotors-1..4) and rack labels: set the
            // alignment through the API for the same reason as the book texts
            // above. The serialized TMP alignment is the "Converted" marker
            // (m_textAlignment: 65535) that the editor writes when the alignment
            // is picked in the Inspector; the game's TMP build does not resolve
            // it, so a text whose alignment only lives in the prefab renders
            // off-centre in the game while looking right in the editor. Writing
            // it here stores a concrete value instead of the marker.
            if (rotorLetters != null)
            {
                for (int i = 0; i < rotorLetters.Length; i++)
                    Style(rotorLetters[i], TextAlignmentOptions.Center, RotorLetterFontSize);
            }
            if (rotorSlotLabels != null)
            {
                for (int i = 0; i < rotorSlotLabels.Length; i++)
                    Style(rotorSlotLabels[i], TextAlignmentOptions.Center, RackLabelFontSize);
            }

            Debug.Log($"[EnigmaMod] ui-check: letters={Describe(rotorLetters, RotorLetterFontSize)} labels={Describe(rotorSlotLabels, RackLabelFontSize)}");

            BuildActionButtons();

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

            // A new key puts the box back in order: a manual rearrangement only
            // lasts for the day it was made.
            rackLayout = null;

            var daily = DailyKey.ForDate(date.Year, date.Month, date.Day);
            machineKey = daily.ToEnigmaKey();
            machineState = EnigmaCipherEngine.CreateState(machineKey, daily.WindowPositions);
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

            var activeRotors = panel != null
                ? panel.transform.Find("Enigma/swap-rotors/active-rotors")
                : null;
            var spares = panel != null
                ? panel.transform.Find("Enigma/swap-rotors/disable-rotors")
                : null;

            var wheelImages = new List<UnityEngine.UI.Image>();
            var slotLabels = new List<TextMeshProUGUI>();
            var slotRects = new List<RectTransform>();
            var slotPlates = new List<UnityEngine.UI.Image>();
            CacheRackSlots(activeRotors, 1, 4, wheelImages, slotLabels, slotRects, slotPlates);
            CacheRackSlots(spares, 5, 6, wheelImages, null, slotRects, slotPlates);
            rotorSlotLabels = slotLabels.ToArray();
            rackWheelImages = wheelImages.ToArray();
            rackSlotRects = slotRects.ToArray();
            rackSlotPlates = slotPlates.ToArray();

            rackHomePositions = new Vector2[rackWheelImages.Length];
            rackHomeColors = new Color[rackWheelImages.Length];
            for (int i = 0; i < rackWheelImages.Length; i++)
            {
                var wheel = rackWheelImages[i];
                if (wheel == null)
                    continue;

                var wheelRect = wheel.transform as RectTransform;
                rackHomePositions[i] = wheelRect != null ? wheelRect.anchoredPosition : Vector2.zero;
                rackHomeColors[i] = wheel.color;

                wheel.raycastTarget = true;
                var handle = wheel.gameObject.GetComponent<RotorDragHandler>();
                if (handle == null)
                    handle = wheel.gameObject.AddComponent<RotorDragHandler>();
                handle.Owner = this;
                handle.SlotIndex = i;
                handle.Overlay = panel != null ? panel.transform : null;
            }


            // The sliders sit under the lamp panel (and the lamp sprites), which
            // would swallow the pointer — make those purely decorative.
            UnblockSliderRaycasts();

            for (int i = 0; i < rotorSliders.Length; i++)
            {
                int index = i;
                rotorSliders[i].onValueChanged.AddListener(value => OnRotorSliderChanged(index, value));
            }

            RenderRack();
            Debug.Log($"[EnigmaMod] BookPanelHandler: rotor display sliders={rotorSliders.Length} letters={rotorLetters.Length} rack slots={rackWheelImages.Length} labels={rotorSlotLabels.Length}");
        }

        /// <summary>
        /// Sets a TMP text's alignment and size through the API. The setter
        /// stores a concrete value, unlike the Inspector, which stores the
        /// "Converted" marker (m_textAlignment: 65535) that the game's TMP build
        /// does not resolve. Anything the mod displays is styled here, not only
        /// in the prefab, so the game renders it the same as the editor and a
        /// stray prefab value cannot leave the row uneven.
        /// </summary>
        private static void Style(TextMeshProUGUI text, TextAlignmentOptions alignment, float fontSize)
        {
            if (text == null)
                return;

            text.alignment = alignment;
            if (fontSize > 0f)
                text.fontSize = fontSize;
        }

        /// <summary>
        /// Compact ui-check summary for a cached text array: how many entries are
        /// present, centre-aligned and at the expected font size. If a prefab
        /// re-import ever drops or skews the runtime styling, this shows up in the
        /// log (MISMATCH) instead of only on a screenshot.
        /// </summary>
        private static string Describe(TextMeshProUGUI[] texts, float expectedSize)
        {
            if (texts == null)
                return "null";

            int present = 0;
            int centered = 0;
            int sizeOk = 0;
            var sizes = new StringBuilder();
            for (int i = 0; i < texts.Length; i++)
            {
                var t = texts[i];
                if (t == null)
                    continue;

                present++;
                if (t.alignment == TextAlignmentOptions.Center)
                    centered++;
                if (expectedSize <= 0f || Mathf.Approximately(t.fontSize, expectedSize))
                    sizeOk++;
                if (sizes.Length > 0)
                    sizes.Append('/');
                sizes.Append(Mathf.RoundToInt(t.fontSize));
            }

            string flag = present != texts.Length || centered != present || sizeOk != present
                ? " MISMATCH"
                : string.Empty;
            return $"{present}/{texts.Length} center={centered} size={sizes}{flag}";
        }

        /// <summary>
        /// Wires the three document buttons (book sections) and the close button
        /// that live in the prefab. The mod supplies the click handlers, the
        /// target graphic and the label styling, so the buttons work and stay
        /// consistent even if the prefab is re-imported.
        /// </summary>
        private void BuildActionButtons()
        {
            if (panel == null)
                return;

            docButtons = new UnityEngine.UI.Button[SectionCount];
            docButtonLabels = new TextMeshProUGUI[SectionCount];
            for (int i = 0; i < SectionCount; i++)
            {
                var t = panel.transform.Find("doc-button-" + (i + 1));
                if (t == null)
                    continue;

                int index = i;
                docButtons[i] = t.GetComponent<UnityEngine.UI.Button>();
                docButtonLabels[i] = t.GetComponentInChildren<TextMeshProUGUI>();
                Style(docButtonLabels[i], TextAlignmentOptions.Center, ActionButtonFontSize);

                if (docButtons[i] == null)
                    continue;

                var graphic = t.GetComponent<UnityEngine.UI.Image>();
                if (graphic != null)
                    docButtons[i].targetGraphic = graphic;
                docButtons[i].onClick.AddListener(() => ToggleDocument(index));
            }

            var close = panel.transform.Find("close-button");
            if (close != null)
            {
                closeButton = close.GetComponent<UnityEngine.UI.Button>();
                closeButtonLabel = close.GetComponentInChildren<TextMeshProUGUI>();
                Style(closeButtonLabel, TextAlignmentOptions.Center, ActionButtonFontSize);

                if (closeButton != null)
                {
                    var graphic = close.GetComponent<UnityEngine.UI.Image>();
                    if (graphic != null)
                        closeButton.targetGraphic = graphic;
                    closeButton.onClick.AddListener(CloseAll);
                }
            }

            int wired = 0;
            for (int i = 0; i < docButtons.Length; i++)
                if (docButtons[i] != null)
                    wired++;

            BuildDocumentWindows();
            RefreshDocButtons();

            int windows = 0;
            if (documents != null)
                for (int i = 0; i < documents.Length; i++)
                    if (documents[i] != null && documents[i].Root != null)
                        windows++;

            Debug.Log($"[EnigmaMod] ui-check: docButtons={wired}/{SectionCount} close={(closeButton != null ? 1 : 0)} docWindows={windows}/{SectionCount} labels={Describe(docButtonLabels, ActionButtonFontSize)} closeLabel={Describe(new[] { closeButtonLabel }, ActionButtonFontSize)}");
        }

        // ---- floating document windows ----

        /// <summary>
        /// Creates the floating document windows: one runtime clone of the key-book
        /// page per section, under a dedicated layer so the document buttons stay
        /// on top. Everything is built at runtime, so prefab and bundle are
        /// untouched.
        /// </summary>
        private void BuildDocumentWindows()
        {
            if (bookPanel == null || panel == null || documents != null)
                return;

            var layerGo = new GameObject("doc-windows", typeof(RectTransform));
            docWindowLayer = layerGo.transform as RectTransform;
            docWindowLayer.SetParent(panel.transform, false);
            docWindowLayer.anchorMin = Vector2.zero;
            docWindowLayer.anchorMax = Vector2.one;
            docWindowLayer.pivot = new Vector2(0.5f, 0.5f);
            docWindowLayer.anchoredPosition = Vector2.zero;
            docWindowLayer.sizeDelta = Vector2.zero;
            // The windows must render ABOVE the machine (and the machine's paper
            // panels). The layer used to be pinned to index 0, which put every
            // document behind the Enigma machine; the buttons are raised above
            // the layer again at the end of this method.
            docWindowLayer.SetAsLastSibling();

            documents = new DocumentWindow[SectionCount];
            for (int i = 0; i < SectionCount; i++)
            {
                var go = Instantiate(bookPanel, docWindowLayer);
                go.name = "doc-window-" + i;

                var win = new DocumentWindow
                {
                    Section = i,
                    Root = go,
                    Rect = go.transform as RectTransform
                };
                win.Header = FindTmp(go, "Header");
                win.Body = FindTmp(go, "Scroll View/Viewport/BookText");
                win.Footer = FindTmp(go, "Footer");
                Style(win.Header, TextAlignmentOptions.Center, 30f);
                Style(win.Body, TextAlignmentOptions.TopLeft, 24f);
                Style(win.Footer, TextAlignmentOptions.Center, 15f);

                if (win.Rect != null)
                {
                    win.Rect.anchorMin = new Vector2(0.5f, 0.5f);
                    win.Rect.anchorMax = new Vector2(0.5f, 0.5f);
                    win.Rect.pivot = new Vector2(0.5f, 0.5f);
                    win.Rect.anchoredPosition = LoadDocumentPosition(i);
                    float scale = LoadDocumentScale(i);
                    win.Rect.localScale = new Vector3(scale, scale, 1f);
                }

                // Root handler: raises the window when the body is clicked and
                // is the fallback drag surface. The title bar and a full-page
                // catcher get their own handlers (with a move cursor); the grip
                // resizes.
                AttachDrag(go, win, false, 0);
                AttachDrag(FindChild(go, "Footer"), win, false, 1);
                BuildWindowCatcher(win);
                BuildWindowHeaderHandle(win);
                BuildWindowGrip(win, i);
                BuildWindowClose(win, i);

                go.SetActive(false);
                documents[i] = win;
            }

            // Keep the document buttons (and the close button) on top of the
            // window layer, so they stay visible and clickable while documents
            // overlap them.
            if (docButtons != null)
            {
                for (int i = 0; i < docButtons.Length; i++)
                    if (docButtons[i] != null)
                        docButtons[i].transform.SetAsLastSibling();
            }
            if (closeButton != null)
                closeButton.transform.SetAsLastSibling();
        }

        private static GameObject FindChild(GameObject root, string path)
        {
            var t = root != null ? root.transform.Find(path) : null;
            return t != null ? t.gameObject : null;
        }

        private void AttachDrag(GameObject target, DocumentWindow win, bool resize, int cursor)
        {
            if (target == null || win == null || win.Rect == null)
                return;

            var handler = target.GetComponent<DocumentWindowHandler>();
            if (handler == null)
                handler = target.AddComponent<DocumentWindowHandler>();
            handler.Owner = this;
            handler.Section = win.Section;
            handler.Target = win.Rect;
            handler.Resize = resize;
            handler.CursorKind = cursor;
        }

        /// <summary>
        /// Full-page transparent catcher. The visible paper (Page) has
        /// m_RaycastTarget off, so without this the paper margins are not
        /// clickable and the window can only be dragged by its title bar. It sits
        /// behind the scroll view / title bar / footer, so those keep priority.
        /// </summary>
        private void BuildWindowCatcher(DocumentWindow win)
        {
            if (win == null || win.Root == null)
                return;

            var catcher = new GameObject("drag-catcher",
                typeof(RectTransform), typeof(UnityEngine.UI.Image));
            var rect = catcher.transform as RectTransform;
            rect.SetParent(win.Root.transform, false);
            rect.anchorMin = new Vector2(0.5f, 0.5f);
            rect.anchorMax = new Vector2(0.5f, 0.5f);
            rect.pivot = new Vector2(0.5f, 0.5f);
            rect.sizeDelta = new Vector2(708f, 1000f);
            rect.anchoredPosition = Vector2.zero;
            rect.SetSiblingIndex(0);

            var img = catcher.GetComponent<UnityEngine.UI.Image>();
            img.color = new Color(0f, 0f, 0f, 0f);
            img.raycastTarget = true;
            AttachDrag(catcher, win, false, 1);
        }

        /// <summary>
        /// Makes the whole title bar a drag handle: the header text is the only
        /// raycast target there, so an explicit transparent image is added to
        /// catch the empty space around it. A move cursor shows on hover.
        /// </summary>
        private void BuildWindowHeaderHandle(DocumentWindow win)
        {
            if (win == null || win.Root == null)
                return;

            var headerGo = FindChild(win.Root, "Header");
            if (headerGo == null)
                return;

            // The header may already carry an Image (the prefab does); adding a
            // second one returns null, so only add one when there is none and
            // never overwrite an existing look.
            var img = headerGo.GetComponent<UnityEngine.UI.Image>();
            if (img == null)
            {
                img = headerGo.AddComponent<UnityEngine.UI.Image>();
                if (img != null)
                    img.color = new Color(0f, 0f, 0f, 0f);
            }
            if (img != null)
                img.raycastTarget = true;

            AttachDrag(headerGo, win, false, 1);
        }

        /// <summary>Corner grip that scales the whole window (text included).</summary>
        private void BuildWindowGrip(DocumentWindow win, int section)
        {
            if (win == null || win.Root == null)
                return;

            var grip = new GameObject("resize-grip",
                typeof(RectTransform), typeof(UnityEngine.UI.Image));
            var rect = grip.transform as RectTransform;
            rect.SetParent(win.Root.transform, false);
            rect.anchorMin = new Vector2(0.5f, 0.5f);
            rect.anchorMax = new Vector2(0.5f, 0.5f);
            rect.pivot = new Vector2(0.5f, 0.5f);
            rect.sizeDelta = new Vector2(46f, 46f);
            rect.anchoredPosition = new Vector2(330f, -475f);

            var img = grip.GetComponent<UnityEngine.UI.Image>();
            img.color = new Color(0.45f, 0.33f, 0.15f, 0.55f);
            AttachDrag(grip, win, true, 2);
        }

        /// <summary>Small close cross in the window's header.</summary>
        private void BuildWindowClose(DocumentWindow win, int section)
        {
            if (win == null || win.Root == null)
                return;

            var close = new GameObject("close",
                typeof(RectTransform), typeof(UnityEngine.UI.Image), typeof(UnityEngine.UI.Button));
            var rect = close.transform as RectTransform;
            rect.SetParent(win.Root.transform, false);
            rect.anchorMin = new Vector2(0.5f, 0.5f);
            rect.anchorMax = new Vector2(0.5f, 0.5f);
            rect.pivot = new Vector2(0.5f, 0.5f);
            rect.sizeDelta = new Vector2(44f, 44f);
            // Top-right corner of the page (708x1000), mirroring the bottom-right
            // resize grip at (330, -475).
            rect.anchoredPosition = new Vector2(330f, 475f);

            var img = close.GetComponent<UnityEngine.UI.Image>();
            img.color = new Color(0.45f, 0.14f, 0.14f, 0.9f);

            var btn = close.GetComponent<UnityEngine.UI.Button>();
            btn.targetGraphic = img;
            btn.onClick.AddListener(() => CloseDocument(section));

            var labelGo = new GameObject("label", typeof(RectTransform), typeof(TextMeshProUGUI));
            var labelRect = labelGo.transform as RectTransform;
            labelRect.SetParent(close.transform, false);
            labelRect.anchorMin = Vector2.zero;
            labelRect.anchorMax = Vector2.one;
            labelRect.pivot = new Vector2(0.5f, 0.5f);
            labelRect.anchoredPosition = Vector2.zero;
            labelRect.sizeDelta = Vector2.zero;

            var label = labelGo.GetComponent<TextMeshProUGUI>();
            label.text = "×";
            Style(label, TextAlignmentOptions.Center, 24f);
            label.color = new Color(0.96f, 0.92f, 0.86f, 1f);
        }

        /// <summary>Document button: opens/raises its window, or closes it if focused.</summary>
        public void ToggleDocument(int s)
        {
            if (documents == null || s < 0 || s >= documents.Length || documents[s] == null)
                return;

            if (documents[s].Open && focusedSection == s)
                CloseDocument(s);
            else
                OpenDocument(s);
        }

        /// <summary>Opens (or raises) the document window for a section.</summary>
        public void OpenDocument(int s)
        {
            if (documents == null || s < 0 || s >= documents.Length || documents[s] == null)
                return;

            var win = documents[s];
            win.Open = true;
            if (win.Root != null)
                win.Root.SetActive(true);
            RenderDocument(win);
            FocusDocument(s);
            Debug.Log($"[EnigmaMod] BookPanelHandler.OpenDocument: section={s} ({SectionTitle(s)})");
        }

        /// <summary>Closes one document window and stores its layout.</summary>
        public void CloseDocument(int s)
        {
            if (documents == null || s < 0 || s >= documents.Length || documents[s] == null)
                return;

            var win = documents[s];
            win.Open = false;
            SaveDocumentLayout(s);
            if (win.Root != null)
                win.Root.SetActive(false);
            if (focusedSection == s)
                focusedSection = -1;
            RefreshDocButtons();
            Debug.Log($"[EnigmaMod] BookPanelHandler.CloseDocument: section={s}");
        }

        /// <summary>Raises a window inside its layer and marks its button.</summary>
        public void FocusDocument(int s)
        {
            if (documents == null || s < 0 || s >= documents.Length || documents[s] == null)
                return;

            var win = documents[s];
            if (!win.Open)
                return;

            if (win.Root != null)
                win.Root.transform.SetAsLastSibling();
            focusedSection = s;
            RefreshDocButtons();
        }

        /// <summary>Fills a window's header/body/footer from the daily key book.</summary>
        private void RenderDocument(DocumentWindow win)
        {
            if (win == null)
                return;

            int m = Mathf.Clamp(month, 1, 12);
            if (win.Header != null)
                win.Header.text = $"{SectionTitle(win.Section)} · {MonthNames[m]} {year}";
            if (win.Body != null)
                win.Body.text = BuildBody(win.Section);
            if (win.Footer != null)
                win.Footer.text = "× закрыть · тянуть за шапку · угол — размер";
        }

        /// <summary>Tints each document button by its window's state.</summary>
        private void RefreshDocButtons()
        {
            if (docButtons == null)
                return;

            for (int i = 0; i < docButtons.Length; i++)
            {
                var b = docButtons[i];
                if (b == null || b.targetGraphic == null)
                    continue;

                bool open = documents != null && i < documents.Length
                    && documents[i] != null && documents[i].Open;
                bool focused = open && focusedSection == i;
                b.targetGraphic.color = focused
                    ? DocButtonFocusColor
                    : (open ? DocButtonOpenColor : DocButtonIdleColor);
            }
        }

        private static string DocLayoutKey(int s, string part)
        {
            return $"EnigmaMod.Doc{s}.{part}";
        }

        private Vector2 LoadDocumentPosition(int s)
        {
            var slot = DocWindowSlots[s % DocWindowSlots.Length];
            return new Vector2(
                PlayerPrefs.GetFloat(DocLayoutKey(s, "X"), slot.x),
                PlayerPrefs.GetFloat(DocLayoutKey(s, "Y"), slot.y));
        }

        private float LoadDocumentScale(int s)
        {
            return Mathf.Clamp(
                PlayerPrefs.GetFloat(DocLayoutKey(s, "S"), DocWindowDefaultScale),
                DocWindowMinScale, DocWindowMaxScale);
        }

        /// <summary>Remembers a window's position/scale so it reopens where left.</summary>
        public void SaveDocumentLayout(int s)
        {
            if (documents == null || s < 0 || s >= documents.Length || documents[s] == null)
                return;

            var rect = documents[s].Rect;
            if (rect == null)
                return;

            PlayerPrefs.SetFloat(DocLayoutKey(s, "X"), rect.anchoredPosition.x);
            PlayerPrefs.SetFloat(DocLayoutKey(s, "Y"), rect.anchoredPosition.y);
            PlayerPrefs.SetFloat(DocLayoutKey(s, "S"), rect.localScale.x);
            PlayerPrefs.Save();
        }

        /// <summary>
        /// Caches the wheel Image (and, for the active slots, the
        /// "RotorTextNumber" label) of slots first..first+count-1 under
        /// <paramref name="group"/>, and records each rotor's sprite by id.
        /// </summary>
        private void CacheRackSlots(Transform group, int first, int count,
            List<UnityEngine.UI.Image> wheels, List<TextMeshProUGUI> labels,
            List<RectTransform> rects, List<UnityEngine.UI.Image> plates)
        {
            for (int i = 0; i < count; i++)
            {
                var slot = group != null ? group.Find("slot" + (first + i)) : null;
                TextMeshProUGUI label = null;
                UnityEngine.UI.Image wheel = null;
                if (slot != null)
                {
                    for (int c = 0; c < slot.childCount; c++)
                    {
                        var child = slot.GetChild(c);
                        if (child.name == "RotorTextNumber")
                        {
                            label = child.GetComponent<TextMeshProUGUI>();
                            if (label != null)
                                label.raycastTarget = false;
                        }
                        else if (wheel == null)
                        {
                            wheel = child.GetComponent<UnityEngine.UI.Image>();
                        }
                    }
                }

                wheels.Add(wheel);
                rects.Add(slot as RectTransform);
                plates.Add(slot != null ? slot.GetComponent<UnityEngine.UI.Image>() : null);
                if (labels != null)
                    labels.Add(label);

                if (wheel != null && wheel.sprite != null
                    && !rackSprites.ContainsKey(wheel.gameObject.name))
                {
                    rackSprites[wheel.gameObject.name] = wheel.sprite;
                }
            }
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
            int position = index - (machineState.RotorCount == 3 ? 1 : 0);
            string positions = machineState.GetPositions();
            if (position < 0 || position >= positions.Length || positions[position] == letter)
                return;

            var chars = positions.ToCharArray();
            chars[position] = letter;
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
                    int position = i - (machineState != null && machineState.RotorCount == 3 ? 1 : 0);
                    var slider = rotorSliders[i];
                    if (slider != null && slider.gameObject.activeSelf != (position >= 0))
                        slider.gameObject.SetActive(position >= 0);
                    char raw = position >= 0 && position < pos.Length ? pos[position] : 'A';
                    char letter = char.ToUpperInvariant(raw);

                    if (rotorLetters != null && i < rotorLetters.Length && rotorLetters[i] != null)
                        rotorLetters[i].text = position < 0 ? string.Empty : raw.ToString();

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

        /// <summary>
        /// Maps a rack wheel's GameObject name to the designation printed on it:
        /// the thin rotors are Beta/Gamma, the wheels I..VIII.
        /// </summary>
        private static string RotorDesignation(string wheelName)
        {
            if (string.IsNullOrEmpty(wheelName))
                return string.Empty;

            if (wheelName == "R_Beta")
                return "Beta";
            if (wheelName == "R_Gamma")
                return "Gamma";

            if (wheelName.Length >= 2 && wheelName[0] == 'R'
                && int.TryParse(wheelName.Substring(1), out int number)
                && number >= 1 && number <= 8)
            {
                string[] roman = { "", "I", "II", "III", "IV", "V", "VI", "VII", "VIII" };
                return roman[number];
            }

            return wheelName;
        }

        /// <summary>Rotor id ("R_Beta", "R1".."R8", "R_Gamma") for a Walze name.</summary>
        private static string RotorIdForWheel(string wheel)
        {
            switch (wheel)
            {
                case "I": return "R1";
                case "II": return "R2";
                case "III": return "R3";
                case "IV": return "R4";
                case "V": return "R5";
                case "VI": return "R6";
                case "VII": return "R7";
                case "VIII": return "R8";
            }
            return null;
        }

        /// <summary>Rotor id for the M4 thin rotor (Zusatzwalze).</summary>
        private static string RotorIdForThin(string thinRotor)
        {
            if (thinRotor == "Beta")
                return "R_Beta";
            if (thinRotor == "Gamma")
                return "R_Gamma";
            return null;
        }

        /// <summary>
        /// Slot contents left to right from the current key: the Zusatzwalze (the
        /// thin rotor next to the UKW, which never steps), then the three Walzen
        /// (left/middle/right), then the wheels left in the box (remaining Walzen
        /// ascending, the unused Greek wheel last). Falls back to whatever the
        /// prefab already shows while the key is unknown, so installing the panel
        /// changes nothing.
        /// </summary>
        private string[] BuildRackLayout()
        {
            if (rackWheelImages == null)
                return null;

            if (rackLayout != null)
                return rackLayout;

            var layout = new string[rackWheelImages.Length];
            for (int i = 0; i < rackWheelImages.Length; i++)
                layout[i] = rackWheelImages[i] != null ? rackWheelImages[i].gameObject.name : null;

            if (machineKey == null || machineKey.Rotors == null || machineKey.Rotors.Length < 3)
            {
                return layout;
            }

            var ordered = new List<string>();
            ordered.Add(RotorIdForThin(machineKey.ThinRotor));
            for (int i = 0; i < 3; i++)
                ordered.Add(RotorIdForWheel(machineKey.Rotors[i]));

            string[] allWheels = { "R1", "R2", "R3", "R4", "R5", "R6", "R7", "R8" };
            foreach (var id in allWheels)
            {
                if (!ordered.Contains(id))
                    ordered.Add(id);
            }
            ordered.Add(machineKey.IsFourRotor ? RotorIdForThin(machineKey.ThinRotor == "Beta" ? "Gamma" : "Beta") : null);

            for (int i = 0; i < layout.Length && i < ordered.Count; i++)
            {
                layout[i] = ordered[i];
            }

            return layout;
        }

        /// <summary>
        /// Rebuilds the rack from the daily key: clips the right wheels into the
        /// active slots, leaves the rest in the box and writes each active slot's
        /// designation onto its label. Driven from RenderMachine(), so it follows
        /// the date and the key; the future drag-and-drop only has to change the
        /// layout and call this again.
        /// </summary>
        private void RenderRack()
        {
            if (rackWheelImages == null)
                return;

            RestoreRackWheels();

            var layout = BuildRackLayout();
            if (layout == null)
                return;

            // Adopt the key's arrangement once it is known, so later drags mutate
            // it instead of being overwritten on every render.
            if (rackLayout == null && machineKey != null)
                rackLayout = layout;

            for (int i = 0; i < rackWheelImages.Length && i < layout.Length; i++)
            {
                var img = rackWheelImages[i];
                if (img == null)
                    continue;
                bool populated = layout[i] != null;
                if (img.gameObject.activeSelf != populated)
                    img.gameObject.SetActive(populated);
                if (!populated)
                    continue;

                Sprite sprite;
                if (rackSprites.TryGetValue(layout[i], out sprite) && sprite != null)
                {
                    img.sprite = sprite;
                    img.gameObject.name = layout[i];
                }
            }

            if (rotorSlotLabels == null)
                return;

            for (int i = 0; i < rotorSlotLabels.Length; i++)
            {
                if (rotorSlotLabels[i] == null)
                    continue;
                rotorSlotLabels[i].text = i < layout.Length ? RotorDesignation(layout[i]) : string.Empty;
            }
        }

        // ---- rack drag-and-drop ----

        // While a wheel is being dragged every other slot glows faintly (so the
        // drop zones are obvious); the one under the pointer turns green when the
        // exchange is legal and red when it is not.
        private static readonly Color SlotZoneColor = new Color(1f, 1f, 1f, 0.18f);
        private static readonly Color SlotValidColor = new Color(0.25f, 1f, 0.35f, 0.55f);
        private static readonly Color SlotInvalidColor = new Color(1f, 0.25f, 0.25f, 0.55f);

        /// <summary>
        /// False while the F2 key setup owns the machine; the rack must not move
        /// then, so the drag never starts.
        /// </summary>
        public bool CanStartRotorDrag
        {
            get { return !keySetup; }
        }

        /// <summary>A wheel was picked up: dim it and show every drop zone.</summary>
        public void BeginRotorDrag(int slotIndex)
        {
            if (keySetup || rackSlotPlates == null)
                return;

            dragSourceSlot = slotIndex;
            var wheel = RackWheelAt(slotIndex);
            if (wheel != null)
            {
                dragSourceColor = wheel.color;
                wheel.color = new Color(
                    dragSourceColor.r, dragSourceColor.g, dragSourceColor.b, 0.65f);
            }

            HighlightZones();
        }

        /// <summary>Pointer moved: highlight the slot that would receive the wheel.</summary>
        public void UpdateRotorDrag(Vector2 screenPosition, Canvas canvas)
        {
            if (dragSourceSlot < 0)
                return;

            HighlightZones();
            int target = NearestSlot(screenPosition, canvas);
            // Never paint the slot the wheel came from: CanDrop(x, x) is false,
            // so without this the source slot would glow red under the cursor.
            if (target >= 0 && target != dragSourceSlot)
                HighlightSlot(target, CanDrop(dragSourceSlot, target) ? SlotValidColor : SlotInvalidColor);
        }

        /// <summary>Wheel released: exchange the two slots when the drop is legal.</summary>
        public void EndRotorDrag(int slotIndex, Vector2 screenPosition, Canvas canvas)
        {
            if (keySetup)
            {
                // The F2 key setup owns the wheels; a stray drop must not change
                // the rotor order underneath it.
                ClearSlotHighlights();
                dragSourceSlot = -1;
                var setupWheel = RackWheelAt(slotIndex);
                if (setupWheel != null)
                    setupWheel.color = dragSourceColor;
                return;
            }

            int target = NearestSlot(screenPosition, canvas);
            bool valid = target >= 0 && target != slotIndex && CanDrop(slotIndex, target);

            ClearSlotHighlights();
            dragSourceSlot = -1;

            var wheel = RackWheelAt(slotIndex);
            if (wheel != null)
                wheel.color = dragSourceColor;

            if (valid)
                SwapRackSlots(slotIndex, target);
        }

        private UnityEngine.UI.Image RackWheelAt(int slot)
        {
            return rackWheelImages != null && slot >= 0 && slot < rackWheelImages.Length
                ? rackWheelImages[slot]
                : null;
        }

        /// <summary>Slot whose centre is nearest the pointer, or -1 when the pointer is away from the rack.</summary>
        private int NearestSlot(Vector2 screenPosition, Canvas canvas)
        {
            if (rackSlotRects == null)
                return -1;

            var cam = canvas != null && canvas.renderMode != RenderMode.ScreenSpaceOverlay
                ? canvas.worldCamera
                : null;

            int best = -1;
            float bestDistance = float.MaxValue;
            for (int i = 0; i < rackSlotRects.Length; i++)
            {
                var slot = rackSlotRects[i];
                if (slot == null)
                    continue;

                var centre = RectTransformUtility.WorldToScreenPoint(cam, slot.position);
                float distance = Vector2.Distance(screenPosition, centre);
                if (distance <= slot.rect.width * 0.8f && distance < bestDistance)
                {
                    bestDistance = distance;
                    best = i;
                }
            }

            return best;
        }

        /// <summary>
        /// A drop is legal when exchanging the two slots still leaves the thin
        /// rotor in slot 1 and Walzen in slots 2..4 — the machine can never run
        /// with a Walze next to the UKW or a Greek wheel in a stepping position.
        /// </summary>
        private bool CanDrop(int source, int target)
        {
            if (rackLayout == null || source < 0 || target < 0 || source == target
                || source >= rackLayout.Length || target >= rackLayout.Length)
            {
                return false;
            }

            // The box (slots 5..10) is kept sorted, so exchanging two box slots
            // would be undone immediately and look like a no-op. Only allow a
            // wheel to move between an active slot and the box.
            if (source >= 4 && target >= 4)
                return false;

            var trial = (string[])rackLayout.Clone();
            var tmp = trial[source];
            trial[source] = trial[target];
            trial[target] = tmp;
            return machineKey != null && IsLayoutValid(trial, machineKey.IsFourRotor);
        }

        private static bool IsLayoutValid(string[] layout, bool fourRotors)
        {
            if (layout == null || layout.Length < 4)
                return false;
            if (fourRotors ? !IsGreekRotor(layout[0]) : layout[0] != null)
                return false;

            for (int i = 1; i <= 3; i++)
            {
                if (layout[i] == null || IsGreekRotor(layout[i]))
                    return false;
            }
            return true;
        }

        private static bool IsGreekRotor(string rotorId)
        {
            return rotorId == "R_Beta" || rotorId == "R_Gamma";
        }

        private void SwapRackSlots(int a, int b)
        {
            if (rackLayout == null)
                return;

            var tmp = rackLayout[a];
            rackLayout[a] = rackLayout[b];
            rackLayout[b] = tmp;

            SortBox();
            ApplyKeyFromRack();

            // The rotor order changed, so any half-typed message is now garbage.
            inputBuffer = string.Empty;
            outputBuffer = string.Empty;
            hasOutputLetter = false;
            SetLamp(null);
            RenderMachine();
            StartCoroutine(FlashSlots(a, b));

            Debug.Log($"[EnigmaMod] BookPanelHandler: rack slot {a + 1} <-> {b + 1} -> {string.Join(",", rackLayout)} key={string.Join(" ", machineKey.Rotors)} {machineKey.ThinRotor}");
        }

        /// <summary>Briefly confirms the two slots that just traded wheels.</summary>
        private IEnumerator FlashSlots(int a, int b)
        {
            HighlightSlot(a, SlotValidColor);
            HighlightSlot(b, SlotValidColor);
            yield return new WaitForSeconds(1.2f);
            if (dragSourceSlot < 0)
                ClearSlotHighlights();
        }

        /// <summary>Keeps the box tidy: Walzen ascending, the unused Greek wheel last.</summary>
        private void SortBox()
        {
            if (rackLayout == null || rackLayout.Length <= 4)
                return;

            var box = new List<string>();
            for (int i = 4; i < rackLayout.Length; i++)
                box.Add(rackLayout[i]);

            box.Sort(CompareRotorIds);
            for (int i = 4; i < rackLayout.Length; i++)
                rackLayout[i] = box[i - 4];
        }

        private static int CompareRotorIds(string a, string b)
        {
            return RackOrder(a).CompareTo(RackOrder(b));
        }

        private static int RackOrder(string rotorId)
        {
            if (rotorId == "R_Beta")
                return 100;
            if (rotorId == "R_Gamma")
                return 101;

            if (!string.IsNullOrEmpty(rotorId) && rotorId.Length >= 2 && rotorId[0] == 'R'
                && int.TryParse(rotorId.Substring(1), out int number))
            {
                return number;
            }
            return 200;
        }

        /// <summary>
        /// Points the machine at the rotors now clipped into the rack: slot 1 is
        /// the Zusatzwalze (thin rotor next to the UKW, never steps), slots 2..4
        /// the Walzen left to right (rightmost steps fastest). The window
        /// positions are kept, so the operator re-keys only the Walzenlage.
        /// </summary>
        private void ApplyKeyFromRack()
        {
            if (machineKey == null || rackLayout == null || rackLayout.Length < 4)
                return;

            string thin = rackLayout[0] == "R_Beta" ? "Beta"
                : rackLayout[0] == "R_Gamma" ? "Gamma"
                : null;
            string left = WheelNameForId(rackLayout[1]);
            string middle = WheelNameForId(rackLayout[2]);
            string right = WheelNameForId(rackLayout[3]);
            if ((machineKey.IsFourRotor && thin == null) || left == null || middle == null || right == null)
                return;

            machineKey.ThinRotor = thin;
            machineKey.Rotors = new[] { left, middle, right };

            if (machineState != null)
            {
                machineState = EnigmaCipherEngine.CreateState(machineKey, machineState.GetPositions());
                machineKeyDate = CurrentGameDate().Date;
            }
        }

        private static string WheelNameForId(string rotorId)
        {
            if (string.IsNullOrEmpty(rotorId) || rotorId.Length < 2 || rotorId[0] != 'R'
                || !int.TryParse(rotorId.Substring(1), out int number)
                || number < 1 || number > 8)
            {
                return null;
            }

            string[] names = { "", "I", "II", "III", "IV", "V", "VI", "VII", "VIII" };
            return names[number];
        }

        private void HighlightZones()
        {
            if (rackSlotPlates == null)
                return;

            ClearSlotHighlights();
            for (int i = 0; i < rackSlotPlates.Length; i++)
            {
                if (i != dragSourceSlot)
                    HighlightSlot(i, SlotZoneColor);
            }
        }

        private void HighlightSlot(int slot, Color color)
        {
            if (rackSlotPlates == null || slot < 0 || slot >= rackSlotPlates.Length)
                return;

            var plate = rackSlotPlates[slot];
            if (plate == null)
                return;

            plate.sprite = GetSlotHighlightSprite();
            plate.color = color;
        }

        private void ClearSlotHighlights()
        {
            if (rackSlotPlates == null)
                return;

            for (int i = 0; i < rackSlotPlates.Length; i++)
            {
                var plate = rackSlotPlates[i];
                if (plate == null)
                    continue;

                plate.sprite = null;
                plate.color = new Color(1f, 1f, 1f, 0f);
            }
        }

        private Sprite GetSlotHighlightSprite()
        {
            if (slotHighlightSprite == null)
                slotHighlightSprite = GetLampWhiteSprite();
            return slotHighlightSprite;
        }

        /// <summary>
        /// Drops the drag highlight without exchanging anything. Used when the panel
        /// is closed while a wheel is still being dragged.
        /// </summary>
        public void CancelRotorDrag()
        {
            dragSourceSlot = -1;
            ClearSlotHighlights();
        }

        /// <summary>
        /// Puts every wheel back into its own slot. A drag re-parents the wheel to
        /// the panel overlay, so an interrupted drag (mouse released outside the
        /// game window, panel closed mid-drag) would otherwise leave it stranded
        /// there, no longer following its slot. Called before every rack render, so
        /// reopening the panel also repairs a wheel left over from earlier.
        /// </summary>
        private void RestoreRackWheels()
        {
            if (rackWheelImages == null)
                return;

            for (int i = 0; i < rackWheelImages.Length; i++)
            {
                var wheel = rackWheelImages[i];
                var home = rackSlotRects != null && i < rackSlotRects.Length ? rackSlotRects[i] : null;
                var wheelRect = wheel != null ? wheel.transform as RectTransform : null;
                if (wheelRect == null || home == null)
                    continue;

                if (wheelRect.parent != home)
                    wheelRect.SetParent(home, false);
                wheelRect.anchoredPosition = rackHomePositions != null && i < rackHomePositions.Length
                    ? rackHomePositions[i]
                    : wheelRect.anchoredPosition;

                var homeColor = rackHomeColors != null && i < rackHomeColors.Length
                    ? rackHomeColors[i]
                    : Color.white;
                if (wheel.color != homeColor)
                    wheel.color = homeColor;

                var group = wheel.GetComponent<CanvasGroup>();
                if (group != null && !group.blocksRaycasts)
                    group.blocksRaycasts = true;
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

        /// <summary>
        /// Compatibility wrapper (MCP/test hooks): opens the floating document
        /// window for a section. The document buttons call ToggleDocument, which
        /// also closes the window when it is already focused.
        /// </summary>
        public void ShowSection(int s)
        {
            OpenDocument(s);
        }

        /// <summary>Closes the whole workspace.</summary>
        public void CloseAll()
        {
            open = false;
            bookOpen = false;
            keySetup = false;
            // Never leave a half-dragged wheel parented to the panel overlay.
            CancelRotorDrag();
            RestoreRackWheels();
            StopAllCoroutines();

            // Close the floating document windows, remembering where each was left.
            if (documents != null)
            {
                for (int i = 0; i < documents.Length; i++)
                {
                    if (documents[i] == null)
                        continue;
                    if (documents[i].Open)
                        SaveDocumentLayout(i);
                    documents[i].Open = false;
                    if (documents[i].Root != null)
                        documents[i].Root.SetActive(false);
                }
            }
            focusedSection = -1;
            RefreshDocButtons();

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
            RenderRack();
        }

        private string BuildKeyLine()
        {
            if (machineState == null)
                return string.Empty;

            var date = machineKeyDate == DateTime.MinValue ? CurrentGameDate().Date : machineKeyDate;
            var daily = DailyKey.ForDate(date.Year, date.Month, date.Day);

            // Show what the machine is actually set to, not the day's key: the
            // operator can re-order the Walzenlage on the rack. Physical order is
            // the Zusatzwalze (thin rotor next to the UKW) and then the Walzen L/M/R.
            string walzenlage = daily.Walzenlage;
            string ukw = daily.ThinReflector;
            string rings = daily.RingSettings;
            if (machineKey != null && machineKey.Rotors != null && machineKey.Rotors.Length >= 3)
            {
                walzenlage = string.IsNullOrEmpty(machineKey.ThinRotor)
                    ? string.Join(" ", machineKey.Rotors)
                    : machineKey.ThinRotor + " " + string.Join(" ", machineKey.Rotors);
                ukw = machineKey.IsFourRotor ? machineKey.ThinReflector : machineKey.Reflector;
                rings = machineKey.RingSettings;
            }

            string pos = keySetup
                ? setupBuffer.PadRight(machineState.RotorCount, '_')
                : machineState.GetPositions();
            string line = $"{walzenlage} · {ukw} · {rings} · {pos}";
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
            return BuildBody(section);
        }

        private string BuildBody(int s)
        {
            if (s == 1)
                return "Spalte 7\n\nSchlüsselkenngruppen:\nJKM  OGI  NCJ  GLP\n\nVerfahrenkenngruppen:\nQWE  RTZ  UIO  ASD\n\n(заглушка — данные подключит движок процедуры)";

            int m = Mathf.Clamp(month, 1, 12);
            int days = DateTime.DaysInMonth(year, m);

            if (s == 2)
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
                  .Append(k.ThinRotor == null ? k.ThinReflector : k.ThinReflector.ToLowerInvariant()).Append("    ")
                  .Append(k.RingSettings).Append("  ")
                  .Append(k.WindowPositions)
                  .Append('\n');
            }
            return sb.ToString();
        }
    }
}
