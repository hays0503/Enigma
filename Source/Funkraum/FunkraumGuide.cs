using System;
using System.Text;
using UnityEngine;
using UnityEngine.UI;
using UBOAT.Mods.EnigmaM4;

namespace EnigmaMod.UI
{
    internal sealed partial class FunkraumEnigma
    {
        private KeyEnvelope keySheet;
        private bool keyBookOpen;
        private bool showSession, showReception, padPreviewShown;
        private bool retryReception, padCopySkipped;
        private bool guideHidden;
        private string hint, receptionNote;
        private bool draftNotice;
        private float draftNoticeUntil;
        private AudioSource replay;
        private float[] replayWave;
        private float replayStarted;
        private Image toneLamp;
        private Canvas guideCanvas;
        private RectTransform panel;
        private Text noteText, titleText;
        private string lastGuideTitle, lastGuideBody;

        private static string Tr(string ru, string de, string en) => Localization.Tr(ru, de, en);

        // Only an existing timed decryption can keep its original progress.
        private void ResetManualDesk()
        {
            RestoreTableOverlays();
            StopReplay();
            CancelSelection();
            reception = null;
            receptionNote = hint = null;
            draftNotice = false;
            draftNoticeUntil = windowNoticeUntil = 0f;
            trafficPinned = retryReception = padCopySkipped = false;
            keyBookOpen = keySheet.Confirmed = showReception = showSession = padPreviewShown = false;
        }

        private void StopReplay()
        {
            replayWave = null;
            if (replay == null || replay.clip == null) return;
            replay.Stop();
            Destroy(replay.clip);
            replay.clip = null;
        }

        private void ReplayGroup(bool slow)
        {
            float[] samples = reception.Replay(slow);
            if (samples == null) return;
            if (EnigmaConfig.Current.SoundEnabled)
            {
                if (replay == null)
                {
                    replay = gameObject.AddComponent<AudioSource>();
                    replay.playOnAwake = false;
                    replay.spatialBlend = 0f;
                }
                if (machine != null && machine.audioKeys != null && machine.audioKeys.outputAudioMixerGroup != null)
                    replay.outputAudioMixerGroup = machine.audioKeys.outputAudioMixerGroup;
                StopReplay();
                replay.clip = AudioClip.Create("QTC", samples.Length, 1, 12000, false);
                if (replay.clip != null && replay.clip.samples > 0 && replay.clip.SetData(samples, 0))
                    replay.Play();
                else if (replay.clip != null)
                {
                    Destroy(replay.clip);
                    replay.clip = null;
                }
            }
            else
            {
                StopReplay();
            }
            replayWave = samples;
            replayStarted = Time.unscaledTime;
        }

        // Display only the current Morse pulse. No recognized sign is inserted.
        private bool CurrentTone()
        {
            bool lit = false;
            if (replayWave != null)
            {
                int sample = (int)((Time.unscaledTime - replayStarted) * 12000);
                if (sample >= replayWave.Length) replayWave = null;
                else lit = ManualReception.ToneAt(replayWave, sample);
            }
            else lit = radioNav.Tone;
            return lit;
        }

        private void EditReception(bool onForm, char pick = '\0', int cell = -1)
        {
            if (reception == null || reception.Done) return;
            int start = reception.Index;
            // On the form the card beside it is the pencil; the pad has its own buttons.
            if (!onForm && !CrewCopies) pick = radioNav.DraftCommand();
            if (pick == 'r' || pick == 's') ReplayGroup(pick == 's');
            if (pick == '<') reception.MoveGroup(-1);
            if (pick == '>') reception.MoveGroup(1);
            if (cell >= 0)
            {
                int letter = DeskWorkflow.WireLetter(deskMessage, deskWork.FormLeaf * DeskWorkflow.LettersPerForm + cell);
                if (letter >= 0) reception.GoTo(letter);
            }
            if (start != reception.Index) FunkraumAudio.PlayPencil(machine);
            bool submit = pick == '\r';
            bool editing = !CrewCopies && (Input.GetKeyDown(KeyCode.Backspace) || pick == '\b');
            if (editing) reception.Erase();
            char mark = pick == 'n' ? ' ' : pick == '.' || pick == '-' || pick >= 'A' && pick <= 'Z' ? pick : '\0';
            if (mark != '\0')
            {
                if (reception.Add(mark)) editing = true;
                else FunkraumAudio.PlayReject(machine);
            }
            if (reception.Translating)
            {
                if (!onForm) return;
                foreach (char letter in PaperLetters()) editing |= reception.Add(letter);
            }
            else if (!CrewCopies)
            {
                // Read ordered keystrokes first. Fall back to physical keys on other layouts.
                bool typed = false;
                foreach (char ch in Input.inputString)
                {
                    if (ch != '.' && ch != '-' && ch != ' ') continue;
                    typed = true;
                    editing |= reception.Add(ch);
                }
                if (!typed)
                {
                    if (Input.GetKeyDown(KeyCode.Period) || Input.GetKeyDown(KeyCode.KeypadPeriod) ||
                        Input.GetKeyDown(KeyCode.Slash)) editing |= reception.Add('.');
                    if (Input.GetKeyDown(KeyCode.Minus) || Input.GetKeyDown(KeyCode.KeypadMinus)) editing |= reception.Add('-');
                    if (Input.GetKeyDown(KeyCode.Space)) editing |= reception.Add(' ');
                }
                if (!onForm) editing |= StepMorseKey();
            }
            if (editing) FunkraumAudio.PlayPencil(machine);
            if (editing || start != reception.Index) receptionNote = null;
            if (submit)
            {
                if (!reception.Heard)
                {
                    receptionNote = Tr("Дождитесь конца сигнала.", "Ende des Funkspruchs abwarten.", "Wait for the transmission to finish.");
                    FunkraumAudio.PlayReject(machine);
                }
                else if (!reception.Submit())
                {
                    receptionNote = Tr("Проверьте выделенный знак.", "Markiertes Zeichen prüfen.", "Check the highlighted character.");
                    FunkraumAudio.PlayReject(machine);
                }
                else if (reception.Done)
                {
                    showReception = false;
                    StopReplay();
                    FunkraumAudio.PlayPaper(machine);
                }
                else
                {
                    receptionNote = null;
                    padCopySkipped = !ResolveRadioPad() || !radioNav.FileMarks(deskMessage.RecordedMorse, DeskDate(deskMessage));
                    deskWork.Mark = "Funkgruppen";
                    FunkraumAudio.PlayPaper(machine);
                }
            }
            if (!onForm && !reception.Translating && (!padPreviewShown || editing || start != reception.Index))
            {
                radioNav.Preview(DeskDate(deskMessage), reception);
                padPreviewShown = true;
            }
            if (onForm && (editing || submit || start != reception.Index))
            {
                if (reception.Translating) deskWork.UpdateTransfer(reception.WrittenLetters(), reception.Done);
                deskWork.FormLeaf = reception.Done ? 0 :
                    DeskWorkflow.PaperCell(deskMessage, reception.Index) / DeskWorkflow.LettersPerForm;
            }
        }

        private string SheetWarning(DeskRadiogram job)
        {
            if(job==null || job.Filed || !keySheet.Confirmed) return "";
            if(keySheet.Net!=job.Net)
                return Tr("Лист сети ","Blatt ","Sheet ")+NavalSchedule.Name(keySheet.Net)+
                    Tr(", радиограмма сети ",", Funkspruch ",", message ")+NavalSchedule.Name(job.Net);
            if(keySheet.Date!=job.KeyDay)
                return Tr("Дата листа ","Blattdatum ","Sheet date ")+keySheet.Date.ToString("dd.MM.yy")+
                    Tr(", нужен лист ",", benötigt ",", need ")+job.KeyDay.ToString("dd.MM.yy");
            return "";
        }

        private bool CorrectKeyDate(DeskRadiogram job)
        {
            return keySheet.Confirmed && keySheet.Net==job.Net && KeyDateMatches(job, setupDay, keySheet.Date);
        }

        internal static bool KeyDateMatches(DeskRadiogram job, DateTime day, DateTime page)
        {
            return page == day && job.KeyDay == day;
        }

        private void ToggleKeyBook()
        {
            if (patch.IsHoldingPlug) return;
            if (keyBookOpen)
            {
                keyBookOpen = false;
                FunkraumAudio.PlayPaper(machine);
                return;
            }
            OpenPortfolio(0);
            if (portfolio != null && guideCanvas != null) guideCanvas.enabled = false;
        }

        private void ReadBookPage()
        {
            var daily = DailyKey.ForSheet(keySheet.Net,keySheet.Date,machine.IsFourRotor);
            var page = daily.ToEnigmaKey();
            string ground = daily.WindowPositions;
            if (deskMessage != null && !deskMessage.Filed && keySheet.Net==deskMessage.Net && keySheet.Date == deskMessage.KeyDay)
            {
                // Older saves can refer to a different wheel set for the same calendar date.
                page = deskMessage.Key;
                if (deskMessage.Indicator != null) ground = deskMessage.Indicator.Ground;
            }
            PopulatePortfolio(page,ground);
        }

        private void HandleKeyBook(Camera camera)
        {
            if (Input.GetKeyDown(KeyCode.Escape) || Input.GetMouseButtonDown(1))
            {
                keyBookOpen = false;
                FunkraumAudio.PlayPaper(machine);
                return;
            }
            int hoverHit = -1;
            int hit = -1;
            if (portfolio != null && camera != null)
            {
                var screen = Cursor.lockState == CursorLockMode.Locked
                    ? new Vector3(Screen.width * .5f, Screen.height * .5f, 0) : Input.mousePosition;
                if (camera.pixelRect.Contains(screen) && BlockingGraphic(screen) == null)
                {
                    Ray ray = camera.ScreenPointToRay(screen);
                    hoverHit = portfolio.Point(ray, camera, true);
                    if (Input.GetMouseButtonDown(0)) hit = hoverHit;
                }
                portfolio.SetHover(hoverHit);

                float wheel = Input.mouseScrollDelta.y;
                if (Mathf.Abs(wheel) > 0.01f) portfolio.Zoom(wheel);
            }
            if (hit == 190 || hit == 191)
            {
                PlaceCurrentInSlot(hit - 190);
                return;
            }
            if (hit == 95)
            {
                keyBookOpen = false;
                FunkraumAudio.PlayPaper(machine);
                return;
            }
            if (hit >= CipherPortfolio3D.TafelCell)
            {
                TickPair(hit - CipherPortfolio3D.TafelCell);
                return;
            }
            if (hit == 6 || hit == 7 || (hit >= 0 && hit <= 2))
            {
                int target = hit >= 6 ? hit - 3 : hit;
                if (target == 3 && !portfolio.HasManual) target = 4;
                if (target == 4 && !portfolio.HasRegulations) target = 0;
                if (target == volume) return;
                int slot = portfolio.FindVolumeInSlot(target);
                if (slot >= 0) { PickUpFromSlot(slot); return; }
                volume = target;
                if (volume == 0 && keySheet.Section == 0) keySheet.ShowCover();
                if (volume == 4) regulationsLeaf = Mathf.Max(1, regulationsLeaf);
                BookFeedback(KeyEnvelope.Action.Turn);
                return;
            }
            int delta = hit == 3 ? -1 : hit == 4 ? 1 : 0;
            if (volume == 0 && hit == 5) hit = 94;
            if (hit < 92 && delta == 0) return;
            if (volume == 0)
            {
                if (hit == 3 || hit == 4) hit = delta < 0 ? 98 : 99;
                BookFeedback(keySheet.Hit(hit));
                return;
            }
            bool turned = volume == 2 ? TurnRegister(hit >= 92 ? hit : delta < 0 ? 98 : 99) :
                          volume == 1 ? TurnLeaf(ref pairLeaf, delta, 0, 1) :
                          volume == 3 ? TurnLeaf(ref manualLeaf, delta, 0, CipherPortfolio3D.ManualSpreads - 1) :
                          volume == 4 && TurnLeaf(ref regulationsLeaf, delta, 1, portfolio.LastRegulationsPage);
            BookFeedback(turned ? KeyEnvelope.Action.Turn : KeyEnvelope.Action.Reject);
        }

        private static bool TurnLeaf(ref int leaf, int delta, int first, int last)
        {
            int next = Mathf.Clamp(leaf + delta, first, last);
            if (next == leaf) return false;
            leaf = next;
            return true;
        }

        private void BookFeedback(KeyEnvelope.Action action)
        {
            switch (action)
            {
                case KeyEnvelope.Action.Reject:
                    FunkraumAudio.PlayReject(machine);
                    return;
                case KeyEnvelope.Action.Confirm:
                    keyBookOpen = false;
                    FunkraumAudio.PlayConfirm(machine);
                    return;
                case KeyEnvelope.Action.Mark:
                    FunkraumAudio.PlayPencil(machine);
                    break;
                case KeyEnvelope.Action.Turn:
                    FunkraumAudio.PlayPageTurn(machine);
                    portfolio.PulsePageTurn();
                    break;
            }
            ReadBookPage();
        }

        private Text AddLabel(string name, Font font, Color color, FontStyle weight)
        {
            var child = new GameObject(name, typeof(RectTransform), typeof(Text));
            child.transform.SetParent(panel, false);
            var label = child.GetComponent<Text>();
            label.font = font;
            label.color = color;
            label.fontStyle = weight;
            label.supportRichText = false;
            label.alignment = TextAnchor.UpperLeft;
            label.horizontalOverflow = HorizontalWrapMode.Wrap;
            label.verticalOverflow = VerticalWrapMode.Overflow;
            label.raycastTarget = false;
            label.rectTransform.anchorMin = label.rectTransform.anchorMax = label.rectTransform.pivot = Vector2.up;
            return label;
        }

        private void BuildGuide()
        {
            var root = new GameObject("Enigma_Guide", typeof(Canvas));
            root.transform.SetParent(transform, false);
            guideCanvas = root.GetComponent<Canvas>();
            guideCanvas.renderMode = RenderMode.ScreenSpaceOverlay;
            guideCanvas.sortingOrder = 10017;
            var background = new GameObject("Instructions", typeof(RectTransform), typeof(Image));
            background.transform.SetParent(root.transform, false);
            panel = background.GetComponent<RectTransform>();
            panel.pivot = panel.anchorMin = panel.anchorMax = new Vector2(.5f, 0f);
            var paper = background.GetComponent<Image>();
            paper.color = new Color(.055f, .070f, .063f, .95f);
            paper.raycastTarget = false;
            var border = background.AddComponent<Outline>();
            border.effectColor = new Color(.70f, .59f, .39f, .85f);
            border.effectDistance = new Vector2(1f, -1f);

            Font font = LoadUiFont();
            titleText = AddLabel("Title", font, new Color(1f, .80f, .44f), FontStyle.Normal);
            noteText = AddLabel("Help", font, new Color(.965f, .943f, .835f), FontStyle.Normal);
            noteText.supportRichText = true;
            var lamp = new GameObject("CW signal", typeof(RectTransform), typeof(Image));
            lamp.transform.SetParent(panel, false);
            toneLamp = lamp.GetComponent<Image>();
            toneLamp.raycastTarget = false;
            toneLamp.rectTransform.anchorMin = toneLamp.rectTransform.anchorMax = toneLamp.rectTransform.pivot = Vector2.one;
        }

        private float radioNavNoticeUntil;
        private bool radioNavNoticeShown;

        private void UpdateGuide()
        {
            bool pointerShown = UpdatePointerHint();
            bool showRadioNavWarning = false;
            if (radioNav.Unavailable && machine != null && machine.gameObject.activeInHierarchy)
            {
                if (!radioNavNoticeShown)
                {
                    radioNavNoticeShown = true;
                    radioNavNoticeUntil = Time.unscaledTime + 12f;
                }
                showRadioNavWarning = Time.unscaledTime < radioNavNoticeUntil;
            }
            else if (!radioNav.Unavailable)
            {
                radioNavNoticeShown = false;
                radioNavNoticeUntil = 0f;
            }
            string guideHint = (cipherSheet != null && cipherSheet.Held)
                ? hint
                : (pointerShown || pointerHint != null ? null : hint);
            if (machine == null || !machine.gameObject.activeInHierarchy || key == null ||
                (!showSession && !showReception && !keyBookOpen && guideHint == null && !showRadioNavWarning))
            {
                if (guideCanvas != null) guideCanvas.enabled = false;
                return;
            }
            if (keyBookOpen || (guideHidden && !PadInHands() && !showRadioNavWarning))
            {
                if (guideCanvas != null) guideCanvas.enabled = false;
                return;
            }
            if (guideCanvas == null) BuildGuide();
            Font activeFont = LoadUiFont();
            if (titleText.font != activeFont) titleText.font = activeFont;
            if (noteText.font != activeFont) noteText.font = activeFont;
            guideCanvas.enabled = cipherSheet==null||!cipherSheet.Held;
            float scale = Mathf.Clamp(Mathf.Min(Screen.width / 1280f, Screen.height / 760f), .75f, 2.2f);
            noteText.fontSize = Mathf.RoundToInt(16.5f * scale);
            titleText.fontSize = Mathf.RoundToInt(18f * scale);
            if (showRadioNavWarning && !showSession && !showReception)
            {
                Panel(Tr("ENIGMA · ТРЕБУЕТСЯ RADIONAVIGATION", "ENIGMA · RADIONAVIGATION ERFORDERLICH", "ENIGMA · RADIONAVIGATION REQUIRED"),
                    NextStep(), scale);
                return;
            }
            if (showReception)
            {
                bool noAudio = radioNav.AudioUnavailable;
                string title = reception != null && reception.Translating
                    ? Tr("ПЕРЕВОД МОРЗЕ", "MORSE-ÜBERTRAGUNG", "MORSE TRANSLATION")
                    : noAudio
                        ? Tr("НЕТ ЗВУКА · ЛАМПА СПРАВА", "KEIN TON · LAMPE RECHTS", "NO AUDIO · LAMP RIGHT")
                        : Tr("ПРИЁМ РАДИОГРАММЫ", "FUNKEMPFANG", "RECEPTION");
                Panel(title, ListeningNotes(), scale);
            }
            else if (showSession || guideHint != null)
            {
                string checklist = showSession ? SetupChecklist() : "";
                string state = showSession
                    ? MachineModel + (checklist.Length > 0
                      ? Tr(" · Суточный ключ", " · Tagesschlüssel", " · Daily key") + " " + setupDay.ToString("dd.MM.yyyy")
                      : "  " + RotorOrder + "  " + Localization.GetRingLabel() + " " + key.RingSettings +
                      "  UKW " + key.UkwText() + "  " + Localization.GetPositionsLabel() + " " + Positions) +
                      Tr("   ·  F2 подсказки", "   ·  F2 Hinweise", "   ·  F2 hints")
                    : (cipherSheet != null && cipherSheet.Held
                        ? (notebook ? Tr("АРХИВ", "ARCHIV", "ARCHIVE") : Tr("ШИФРОВАЛЬНЫЙ БЛАНК", "SCHLÜSSELZETTEL", "CIPHER FORM"))
                        : Tr("РАДИОРУБКА", "FUNKRAUM", "RADIO ROOM"));
                if (showSession && draftNotice)
                {
                    draftNotice = false;
                    draftNoticeUntil = Time.unscaledTime + 8f;
                }
                string notice = showSession && Time.unscaledTime < draftNoticeUntil
                    ? Tr("Черновик восстановлен. ", "Entwurf wiederhergestellt. ", "Draft restored. ") +
                      (reception != null && reception.Started && !reception.Heard ? Tr("Незаконченный приём повторите.", "Unvollständigen Empfang wiederholen.", "Repeat unfinished reception.") : "") + "\n"
                    : "";
                string step = showSession ? NextStep() : "";
                if (showSession && Time.unscaledTime < windowNoticeUntil && WrongRings && machine.CoverClosed && !BoardOpen && !machine.IsExternal4VPlugged)
                    step = Tr("Здесь меняются окна радиограммы. Для колец откройте крышку и поднимите ось.",
                              "Bei geschlossenem Deckel ändern sich nur die Fenster. Für Ringe Deckel öffnen und Achse anheben.",
                              "Only windows change with the cover closed. For rings, open the cover and raise the spindle.");
                Panel(state, checklist + notice + step + (guideHint == null ? "" : (showSession ? "\n" : "") + guideHint), scale);
            }
        }

        private void Panel(string title, string body, float scale)
        {
            if(cipherSheet!=null&&cipherSheet.Held)
            {
                guideCanvas.enabled=false;
                cipherSheet.ShowNote(title,body,showReception,showReception&&CurrentTone());
                return;
            }
            if (!string.Equals(lastGuideTitle, title, StringComparison.Ordinal))
            {
                titleText.text = title;
                lastGuideTitle = title;
            }
            if (!string.Equals(lastGuideBody, body, StringComparison.Ordinal))
            {
                noteText.text = body;
                lastGuideBody = body;
            }
            float pad = 10f * scale;
            float width = 720f * scale;
            if (showSession && !showReception)
                width = Mathf.Max(width, Mathf.Ceil(titleText.preferredWidth) + 2f * pad + 2f);
            width = Mathf.Min(Screen.width - 24f, width);
            float inner = width - pad * 2f;
            float titleInner = showReception && !keyBookOpen ? Mathf.Max(120f, inner - 46f * scale) : inner;
            titleText.rectTransform.sizeDelta = new Vector2(titleInner, 1f);
            noteText.rectTransform.sizeDelta = new Vector2(inner, 1f);
            float head = Mathf.Ceil(titleText.preferredHeight) + 4f * scale;
            float height = Mathf.Min(Screen.height - 20f, head + Mathf.Ceil(noteText.preferredHeight) + pad * 2f);
            float y=Screen.height-height-8f*scale;
            panel.sizeDelta = new Vector2(width, height);
            toneLamp.rectTransform.anchoredPosition = new Vector2(-pad, -pad);
            toneLamp.rectTransform.sizeDelta = new Vector2(34f * scale, 16f * scale);
            toneLamp.enabled=showReception;
            if(showReception)toneLamp.color=CurrentTone()?new Color(1f,.74f,.22f):new Color(.24f,.27f,.24f);
            panel.anchoredPosition = new Vector2(0f, y);
            titleText.rectTransform.anchoredPosition = new Vector2(pad, -pad);
            noteText.rectTransform.anchoredPosition = new Vector2(pad, -pad - head);
        }
    }
}
