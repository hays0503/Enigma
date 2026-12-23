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
        internal static bool ManualTraffic(string body, DecryptionState saved)
        {
            return (saved == null || saved.Net != Network.Legacy) && !string.IsNullOrEmpty(body);
        }

        internal static string LegacyNotice()
        {
            return Tr(
                "Продолжается ранее начатая расшифровка по таймеру.\n",
                "Laufende zeitgesteuerte Entschlüsselung aus dem Spielstand wird fortgesetzt.\n",
                "Continuing the timed decryption from your save.\n");
        }

        internal static string EmptyTraffic => Tr(
            "Нет пригодных для приёма букв. Проверьте язык и текст радиограммы.",
            "Keine verschlüsselbaren Buchstaben. Sprache und Funkspruch prüfen.",
            "No encodable letters. Check the language and the radiogram text.");

        // Where this radiogram is heard, in the order the receiver is set: band, frequency, degree.
        private string Channel()
        {
            float kHz = global::EnigmaMod.Patches.NativeRadioArrivalPatch.WaveAt(deskMessage.ReceivedAt, deskMessage.Net);
            string[] place = radioNav.Tune(kHz);
            if (place == null || place.Length != 2) return Tr("II, 302,0 кГц", "II, 302,0 kHz", "II, 302.0 kHz");
            string number = kHz.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture);
            return place[0] + ", " + Tr(number.Replace('.', ',') + " кГц", number.Replace('.', ',') + " kHz", number + " kHz") +
                " (Grad " + place[1] + ")";
        }

        internal static string ReceptionNotice(string id, bool offered)
        {
            if (!offered) return Tr(
                "Стол пока недоступен. Повторно откройте сообщение после загрузки рубки. Для ручного приёма нужны обе части мода, бланк и блокнот RadioNavigation.",
                "Schlüsseltisch noch nicht bereit. Nachricht nach dem Laden des Funkraums erneut öffnen. Beide Mods, Schlüsselzettel und RadioNavigation-Block prüfen.",
                "The desk is unavailable. Reopen this message once the radio room has loaded. Check both mods, the form and the RadioNavigation notepad.");
            if (!IsCurrentDeskMessage(id)) return Tr(
                "Радиограмма в очереди. До начала записи возьмите бланк на месте шифровальщика и найдите её уголками листа. Если приём начат, сначала закончите его.",
                "In der Warteschlange. Vor der Aufnahme am Enigma-Platz das Blatt nehmen und an den Ecken bis zu diesem Spruch blättern. Laufende Aufnahme zuerst abschließen.",
                "Queued. Before recording, pick up the form at the cipher seat and turn its corners to this message. Finish any recording in progress first.");
            string channel = instance.Channel(), part = instance.PartOfDispatch();
            if (part.Length > 0) part = Tr("Часть ", "Teil ", "Part ") + part + ". ";
            return part + Tr(
                "Включите приёмник: " + channel + ". Нажмите «Запись Морзе» в блокноте. Щёлкайте по листу: коротко — точка, долго — тире. Затем отложите блокнот, возьмите бланк на месте шифровальщика, проверьте запись и переведите её в буквы. Там же лежит конверт с дневными ключами.",
                "Empfänger einschalten: " + channel + ". «Morse aufzeichnen» im Block wählen. Auf das Blatt klicken: kurz — Punkt, lang — Strich. Danach Block ablegen, am Enigma-Platz den Schlüsselzettel nehmen, prüfen und in Buchstaben übertragen. Dort liegt auch der Umschlag mit den Tagesschlüsseln.",
                "Turn on the receiver: " + channel + ". Choose Record Morse. Click on the sheet: short for a dot, long for a dash. Then put the pad down, pick up the form at the cipher seat, check the marks and turn them into letters. The envelope with the daily keys lies there too.");
        }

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

        private string DescribeControl(string target)
        {
            if (patch.IsHoldingPlug && target == "Stecker_Door_Handle")
                return Tr("Крышка коммутатора · ЛКМ — убрать провод.", "Steckerbrettklappe · LMT — Kabel entfernen.", "Plugboard flap · LMB — take the cable out.");
            if (patch.IsHoldingPlug && !target.StartsWith("Stecker_Socket_", StringComparison.Ordinal))
                return Tr(
                    "Штекер в руке · Выберите гнездо. ПКМ — вернуть. ЛКМ по крышке коммутатора — убрать провод.",
                    "Stecker in der Hand · Buchse wählen. RMT — zurückstecken. LMT auf die Klappe — Kabel entfernen.",
                    "Plug in hand · Pick a socket. RMB — put back. LMB on the plugboard flap — take the cable out.");
            if (target == "Enigma_Day_Card")
                return Tr(
                    "Ключи и документы · ЛКМ — дневные ключи. Shift+ЛКМ — документы ОКМ.",
                    "Schlüssel & Unterlagen · LMT — Tagesschlüssel. Shift+LMT — OKM-Heft.",
                    "Keys & manuals · LMB — daily keys. Shift+LMB — OKM manual.");
            if (target == "Enigma_Spares")
                return Tr("Ящик запасных роторов · ЛКМ — ", "Walzenkasten · LMT — ", "Spare rotor box · LMB — ") +
                    (BoxOpen ? Tr("закрыть.", "schließen.", "close.") : Tr("открыть.", "öffnen.", "open."));
            if (target == HeldWheel)
                return HeldWheelLabel + (machine.SpindleReady
                    ? Tr(" · ЛКМ / колесо — повернуть кольцо, Shift — назад. ЛКМ по месту на оси — установить.",
                        " · LMT / Rad — Ring drehen, Shift — zurück. LMT auf Achsplatz — einsetzen.",
                        " · LMB / Wheel — turn ring, Shift — back. LMB on a spindle slot — install.")
                    : Tr(" · ЛКМ / колесо — повернуть кольцо, Shift — назад. Для установки поднимите ось. ПКМ — вернуть.",
                        " · LMT / Rad — Ring drehen, Shift — zurück. Zum Einsetzen Achse anheben. RMT — zurücklegen.",
                        " · LMB / Wheel — turn ring, Shift — back. Raise spindle to install. RMB — put back."));
            if (target.StartsWith("Spare_Slot_", StringComparison.Ordinal))
            {
                int i = Array.FindIndex(spareSlots, t => t.name == target);
                if (i < 0 || spares[i] == null)
                    return Tr("Свободное место в ящике", "Freier Platz im Walzenkasten", "Empty slot in rotor box");
                string itemLabel = spares[i].name
                    .Replace("Rotor_", Tr("Ротор ", "Walze ", "Rotor "))
                    .Replace("UKW_", Tr("Отражатель ", "UKW ", "Reflector "))
                    .Replace("_Dunn", " (" + Localization.GetThinReflectorLabel() + ")");
                if (i < 6)
                    itemLabel += Tr(" · Кольцо ", " · Ring ", " · Ring ") + (char)('A' + spareRings[(int)SpareRotorType(i)]);
                if (i == 6)
                    return itemLabel + (machine.IsSpindleRaised
                        ? Tr(" · Перетащите на отражатель или щёлкните для замены.", " · Auf die UKW ziehen oder zum Wechseln anklicken.", " · Drag onto the reflector or click to swap.")
                        : Tr(" · Откройте крышку роторов и поднимите ось.", " · Walzendeckel öffnen und Achse anheben.", " · Open rotor cover and raise spindle."));
                return itemLabel + (machine.IsSpindleRaised
                    ? Tr(" · Тяните ЛКМ на ось или выберите щелчком.", " · Mit LMT auf die Achse ziehen oder anklicken.", " · Drag onto the spindle or click to pick up.")
                    : Tr(" · ЛКМ — взять и настроить кольцо.", " · LMT — aufnehmen und Ring einstellen.", " · LMB — pick up and set ring."));
            }
            if (target == "Enigma_Lid_Control")
            {
                if (!CaseReady) return caseRequested
                    ? Tr("Футляр выдвигается...", "Gehäuse wird bewegt...", "Moving case...")
                    : Tr("Футляр «Энигмы» · ЛКМ — придвинуть.", "Enigma-Gehäuse · LMT — vorziehen.", "Enigma case · LMB — pull forward.");
                if (!IsOpen(machine.lidPivot))
                    return Tr("Деревянная крышка · ЛКМ — открыть.", "Holzdeckel · LMT — öffnen.", "Wooden lid · LMB — open.");
                if (IsOpen(machine.rotorCoverPivot))
                    return Tr("Сначала опустите ось и закройте крышку роторов.", "Zuerst Achse senken und Walzendeckel schließen.", "Lower spindle and close rotor cover first.");
                if (machine.IsLidDetached) return machine.IsLampDeckRemoved
                    ? Tr("Сначала верните ламповое табло.", "Zuerst Lampenfeld einsetzen.", "Reinstall lamp panel first.")
                    : Tr("Задние петли · ЛКМ — вернуть крышку.", "Scharniere · LMT — Deckel ansetzen.", "Rear hinges · LMB — reattach lid.");
                if (machine.IsExternal4VPlugged || DeckUnlocked || IsOpen(machine.steckerDoorPivot))
                    return Tr("Сначала отключите 4 В, закрепите табло и закройте коммутатор.", "Zuerst 4 V abziehen, Lampenfeld sichern und Klappe schließen.", "Unplug 4V, lock lamp panel, and close plugboard door first.");
                return Tr(
                    "Деревянная крышка · ЛКМ — закрыть. Shift+ЛКМ — снять.",
                    "Holzdeckel · LMT — schließen. Shift+LMT — abnehmen.",
                    "Wooden lid · LMB — close. Shift+LMB — detach.");
            }
            if (target.StartsWith("Switch_RotorCover", StringComparison.Ordinal))
                return machine.IsSpindleRaised
                    ? Tr("Защёлка · Сначала опустите ось.", "Riegel · Zuerst Achse senken.", "Latch · Lower spindle first.")
                    : machine.IsExternal4VPlugged || DeckUnlocked
                        ? Tr("Защёлка · Отключите 4 В и закрепите табло.", "Riegel · 4 V abziehen und Lampenfeld sichern.", "Latch · Unplug 4V and lock lamp panel.")
                        : Tr("Крышка роторов · ЛКМ — ", "Walzendeckel · LMT — ", "Rotor cover · LMB — ") +
                          (IsOpen(machine.rotorCoverPivot) ? Tr("закрыть.", "schließen.", "close.") : Tr("открыть.", "öffnen.", "open."));
            if (target == "Rotor_Spindle_Mesh" || target == "Enigma_Spindle_Control")
                return Tr("Ось роторов · ЛКМ — ", "Walzenachse · LMT — ", "Rotor spindle · LMB — ") +
                    (machine.IsSpindleRaised ? Tr("опустить.", "einsetzen.", "lower.") : Tr("поднять для замены.", "anheben.", "raise to swap."));
            if (target.StartsWith("Switch_LampDeck", StringComparison.Ordinal))
            {
                bool right = target.EndsWith("Right", StringComparison.Ordinal);
                string side = right
                    ? Tr("Правый фиксатор табло", "Rechte Lampenfeld-Sperre", "Right lamp-deck lock")
                    : Tr("Левый фиксатор табло", "Linke Lampenfeld-Sperre", "Left lamp-deck lock");
                if (machine.IsLampDeckRemoved) return side + Tr(" · Сначала верните табло.", " · Zuerst Lampenfeld einsetzen.", " · Reinstall lamp panel first.");
                if (IsOpen(machine.rotorCoverPivot)) return side + Tr(" · Сначала закройте крышку роторов.", " · Zuerst Walzendeckel schließen.", " · Close rotor cover first.");
                return side + Tr(" · ЛКМ", " · LMT", " · LMB") + ((right ? rightFree : leftFree)
                    ? Tr(" — закрепить.", " — verriegeln.", " — lock.")
                    : Tr(" — освободить (для снятия нужны оба).", " — lösen (beide zum Abnehmen).", " — unlock (both needed to lift)."));
            }
            if (target == "Enigma_Lamp_Deck" || target.StartsWith("Lamp_", StringComparison.Ordinal))
            {
                if (machine.IsLampDeckRemoved)
                    return Tr("Табло · ЛКМ — вернуть на место.", "Lampenfeld · LMT — einsetzen.", "Lamp panel · LMB — reinstall.");
                string head = target.StartsWith("Lamp_", StringComparison.Ordinal)
                    ? Tr("Лампа ", "Lampe ", "Lamp ") + target[5]
                    : Tr("Ламповое табло", "Lampenfeld", "Lamp panel");
                return head + (leftFree && rightFree
                    ? Tr(" · ЛКМ — снять табло.", " · LMT — abnehmen.", " · LMB — remove.")
                    : DeckUnlocked
                        ? Tr(" · Освободите второй фиксатор для снятия или закрепите оба.", " · Zweite Sperre lösen oder beide sichern.", " · Release second lock to lift, or lock both to type.")
                        : Tr(" · Загоревшаяся буква пишется на бланк.", " · Leuchtender Buchstabe kommt aufs Blatt.", " · The lit letter goes onto the form."));
            }
            if (target == "Power_4V_Socket")
                return Tr("Питание 4 В · ЛКМ — ", "4 V Anschluß · LMT — ", "4V Power · LMB — ") +
                    (machine.IsExternal4VPlugged ? Tr("отключить штекер.", "abziehen.", "unplug.") : Tr("подключить штекер.", "einstecken.", "plug in."));
            if (target.StartsWith("UKW_", StringComparison.Ordinal))
                return Localization.GetReflectorLabel() + " " + key.UkwText() + (machine.IsSpindleRaised
                    ? (IsThinReflector(target) && BoxOpen
                        ? Tr(" · Тяните на UKW в ящике или щёлкните для замены.", " · Auf die UKW im Kasten ziehen oder zum Wechseln anklicken.", " · Drag onto the spare UKW or click to swap.")
                        : Tr(" · ЛКМ — сменить B / C.", " · LMT — B / C wechseln.", " · LMB — toggle B / C."))
                    : Tr(" · Для замены поднимите ось.", " · Zum Wechseln Achse anheben.", " · Raise spindle to swap."));
            if (target == "Stecker_Door_Handle")
                return Localization.GetPlugboardLabel() + " · " + Tr("ЛКМ — ", "LMT — ", "LMB — ") +
                    (BoardOpen ? Tr("закрыть.", "schließen.", "close.") : Tr("открыть.", "öffnen.", "open."));
            if (target.StartsWith("Stecker_Socket_", StringComparison.Ordinal))
            {
                char socket = target[target.Length - 1];
                string name = Tr("Гнездо ", "Buchse ", "Socket ") + socket + " (" + (socket - 'A' + 1) + ")";
                if (patch.IsHoldingPlug)
                    return name + (patch.CanSnap(socket)
                        ? Tr(" · ЛКМ — вставить.", " · LMT — stecken.", " · LMB — insert.")
                        : Tr(" · Выберите свободное гнездо.", " · Freie Buchse wählen.", " · Pick a free socket.")) +
                        Tr(" ПКМ — вернуть. ЛКМ по крышке коммутатора — убрать провод.", " RMT — zurückstecken. LMT auf die Klappe — Kabel entfernen.", " RMB — put back. LMB on the plugboard flap — take the cable out.");
                int partner = key.Plugboard.IndexOf(socket);
                if (partner >= 0)
                    return name + Tr(" · Пара ", " · Paar ", " · Pair ") + key.Plugboard.Substring(partner - partner % 3, 2) +
                        Tr(" · ЛКМ — вынуть штекер.", " · LMT — Stecker ziehen.", " · LMB — pull the plug.");
                return name + (key.Plugboard.Length >= SteckerbrettPatchManager.MaxPairs * 3 - 1
                    ? Tr(" · Все 10 проводов заняты.", " · Alle 10 Kabel belegt.", " · All 10 cables used.")
                    : Tr(" · ЛКМ — начать пару (или зажать и перетащить).", " · LMT — Paar beginnen (oder ziehen).", " · LMB — start pair (or click-drag)."));
            }
            if (target.StartsWith("Key_", StringComparison.Ordinal))
            {
                string name = Tr("Клавиша ", "Taste ", "Key ") + target[4] + " · ";
                if (machine.IsLampDeckRemoved || DeckUnlocked) return name + Tr("Установите и закрепите табло.", "Lampenfeld einsetzen und sichern.", "Install and lock lamp panel.");
                if (IsOpen(machine.rotorCoverPivot)) return name + Tr("Опустите ось и закройте крышку роторов.", "Achse senken und Walzendeckel schließen.", "Lower spindle and close rotor cover.");
                if (IsOpen(machine.steckerDoorPivot)) return name + Tr("Закройте коммутатор.", "Steckerbrett schließen.", "Close plugboard door.");
                if (deskMessage != null && !deskMessage.Filed && !deskWork.TransferDone)
                    return name + Tr("Сначала примите Морзе и переведите на бланке.", "Zuerst Morse aufnehmen und übertragen.", "Record Morse and translate on form first.");
                return name + Tr("ЛКМ или клавиша на клавиатуре.", "LMT oder Tastatur.", "LMB or keyboard key.");
            }
            for (int i = 0; i < machine.rotors.Length; i++)
                if (machine.rotors[i].name == target)
                {
                    string name = Tr("Ротор ", "Walze ", "Rotor ") + machine.installedRotorTypes[i] +
                        Tr(" · Кольцо", " · Ring", " · Ring") + " " + (char)('A' + machine.ringSettings[i]);
                    if (machine.CoverClosed && !machine.IsSpindleRaised && cipher != null)
                        name = Tr("Окно ", "Fenster ", "Window ") + Positions[machine.rotors.Length - 1 - i] +
                            " · " + Tr("ротор ", "Walze ", "rotor ") + machine.installedRotorTypes[i];
                    if (DeckUnlocked) return name + Tr(" · Закрепите оба фиксатора табло.", " · Beide Lampenfeld-Sperren sichern.", " · Lock both lamp-panel fasteners.");
                    if (!machine.IsSpindleRaised) return name + (IsOpen(machine.rotorCoverPivot)
                        ? Tr(" · Для настройки колец поднимите ось.", " · Für die Ringe Achse anheben.", " · Raise spindle to adjust rings.")
                        : Tr(" · ЛКМ / колесо — вперёд, Shift+ЛКМ — назад", " · LMT / Rad — vor, Shift+LMT — zurück", " · LMB / Wheel — step, Shift+LMB — back"));
                    if (chosenSpare >= 0) return name + ((chosenSpare == 5) != (i == 3)
                        ? Tr(" · Крайнее левое место M4 только для Beta / Gamma.", " · Linker M4-Platz nur für Beta / Gamma.", " · Leftmost M4 slot accepts Beta / Gamma only.")
                        : Tr(" · ЛКМ — установить выбранный ротор. ПКМ — отмена.", " · LMT — gewählte Walze einsetzen. RMT — Abbruch.", " · LMB — install picked rotor. RMB — cancel."));
                    return name + (i == 3
                        ? Tr(" · Тяните к Beta / Gamma в ящике. ЛКМ — сменить, колесо — кольцо.", " · Auf Beta / Gamma im Kasten ziehen. LMT — wechseln, Rad — Ring.", " · Drag to Beta / Gamma in the box. Click to swap, scroll for ring.")
                        : Tr(" · Тяните на другой ротор или в ящик. ЛКМ — сменить, колесо — кольцо, Shift+ЛКМ — обмен.", " · Auf Walze oder in Kasten ziehen. LMT — wechseln, Rad — Ring, Shift+LMT — tauschen.", " · Drag to a wheel or the box. Click to cycle, scroll for ring, Shift+LMB to swap."));
                }
            return null;
        }

        private string HeldWheelLabel => Tr("Ротор ", "Walze ", "Rotor ") + HeldType +
            Tr(" · Кольцо ", " · Ring ", " · Ring ") + (char)('A' + spareRings[(int)HeldType]);
        private DateTime warnedDay;
        private float windowNoticeUntil;
        private bool WrongRings => key != null && deskMessage != null && !deskMessage.Filed &&
            !deskMessage.Completed && key.RingSettings != deskMessage.Key.RingSettings;

        private void WarnAboutWindows()
        {
            if (guideHidden || !showSession || !WrongRings || warnedDay == scheduledDate ||
                machine.IsExternal4VPlugged || !deskWork.TransferDone) return;
            warnedDay = scheduledDate;
            windowNoticeUntil = Time.unscaledTime + 6f;
        }

        private static string Difference(string actual, string required) =>
            actual == required ? actual : actual + " → " + required;

        private string SetupProblem(DeskRadiogram job)
        {
            if (!keySheet.Confirmed)
            {
                if (job.Training)
                    return (!job.Notes.Named ? "" : job.Notes.NetworkRead
                        ? Tr("Сеть: ", "Bereich: ", "Network: ") + NavalSchedule.Name(job.Net) + " · "
                        : Tr("Книга справа: Kenngruppenbuch → сеть. ", "Rechts: Kenngruppenbuch → Bereich. ", "Right rack: Kenngruppenbuch → network. ")) +
                        Tr("Откройте конверт Schlüsseltafeln M на столе и поставьте штамп ", "Umschlag Schlüsseltafeln M öffnen und Blatt stempeln: ", "Open Schlüsseltafeln M envelope on desk and stamp ") +
                        job.KeyDay.ToString("dd.MM.yy");
                return (!job.Notes.Named ? "" : job.Notes.NetworkRead ?
                    Tr("Сеть радиограммы ","Bereich des Funkspruchs ","Message network ")+NavalSchedule.Name(job.Net)+"\n" :
                    Tr("Пары 2–4: первые буквы → Группы → столбец → сеть.\n","Paare 2–4: erste Buchstaben → Gruppen → Spalte → Bereich.\n","Pairs 2–4: first letters → group → column → network.\n"))+
                    Tr("Конверт ключей · поставьте штамп на листе ","Schlüsselumschlag · Blatt abstempeln: ","Key envelope · stamp the sheet for ")+
                    job.KeyDay.ToString("dd.MM.yy");
            }
            var required = job.Key;
            if (key == null || required == null) return Tr("Проверьте ключ", "Schlüssel prüfen", "Check key");
            KeyMatches(required);
            if (!setup.Rotors) return Localization.GetRotorsLabel() + " " + Difference(RotorOrder, required.WalzenlageText());
            if (!setup.Reflector) return "UKW " + Difference(PrintedReflector(key), PrintedReflector(required));
            if (!setup.Rings) return Localization.GetRingLabel() + " " + Difference(key.RingSettings, required.RingSettings);
            if (!spindleHandled) return Tr("Проверьте ось", "Achse prüfen", "Check spindle");
            if (!setup.Plugs) return setup.ExtraPair == null
                ? Tr("Соедините ", "Stecken ", "Connect ") + setup.MissingPair
                : setup.MissingPair == null
                    ? Tr("Снимите ", "Abziehen ", "Remove ") + setup.ExtraPair
                    : Tr("Пара ", "Paar ", "Pair ") + Difference(setup.ExtraPair, setup.MissingPair);
            return "";
        }

        private static string CheckItem(bool ok, string label) => (ok ? "[+] " : "[-] ") + label;

        private string SetupChecklist()
        {
            var job = deskMessage;
            if (key == null || job == null || job.Filed || job.Completed || !deskWork.TransferDone ||
                (deskWork.MachineWork && (!job.Failed || job.ResumeWindows != null)) || !CorrectKeyDate(job)) return "";
            var required = job.Key;
            KeyMatches(required);
            string ground = job.Indicator == null ? null : job.Indicator.Ground;
            string positions = Positions;
            string windows = ground == null ? Localization.GetPositionsLabel() + " " + positions
                : CheckItem(positions == ground, Localization.GetPositionsLabel() + " " + Difference(positions, ground));
            return Tr("Внутри", "Innen", "Inside") + "   " +
                CheckItem(setup.Rotors, Localization.GetRotorsLabel() + " " + RotorOrder) + "   " +
                CheckItem(setup.Reflector, "UKW " + PrintedReflector(key)) + "   " +
                CheckItem(setup.Rings, Localization.GetRingLabel() + " " + Difference(key.RingSettings, required.RingSettings)) +
                "\n" + Tr("Снаружи", "Außen", "Outside") + "   " +
                CheckItem(setup.Plugs, Localization.GetPlugboardLabel() + " " + setup.PairCount) +
                "   " + windows + Tr(" · при закрытой крышке", " · bei geschlossenem Deckel", " · with cover closed") + "\n";
        }

        private string NextStep()
        {
            if (radioNav.Unavailable)
                return radioNav.Incompatible
                    ? Tr("Нужна совместимая версия RadioNavigation с ручным приёмом.", "Kompatible RadioNavigation-Version erforderlich.", "Matching RadioNavigation version required.")
                    : Tr("Мод RadioNavigation не найден. Установите его для работы со столом Enigma.", "RadioNavigation-Mod fehlt. Für den Enigma-Tisch bitte installieren.", "RadioNavigation mod not found. Install it to use the Enigma desk.");
            bool working = deskMessage != null && !deskMessage.Filed;
            if (working && retryReception)
                return Tr("Приём прерван. Проверьте звук и настройку " + Channel() + ", нажмите «Запись Морзе» снова.", "Empfang unterbrochen. Ton und " + Channel() + " prüfen, erneut «Morse aufzeichnen».", "Reception interrupted. Check volume and " + Channel() + ", and press Record Morse again.");
            if (working && !deskMessage.Completed && keySheet.Confirmed && !CorrectKeyDate(deskMessage))
                return SheetWarning(deskMessage)+Tr(" · Лист меняется в конверте ключей. Можно продолжить."," · Blatt im Schlüsselumschlag wechseln. Weiter möglich."," · Change the sheet in the key envelope. You can continue.");
            if (working && reception != null && !reception.Started && deskWork.Count > 1)
                return (deskMessage.Training ? Tr("Учебная ", "Übung ", "Training ") : Tr("Радиограмма ", "Funkspruch ", "Radiogram ")) +
                    (deskWork.Index + 1) + "/" + deskWork.Count + "   " + deskMessage.ReceivedAt.ToString("dd.MM.yyyy HH:mm") +
                    Tr("   Другая — уголками бланка", "   Andere an den Blattecken", "   Others: corners of the form") +
                    "\n" + Tr("Приёмник ", "Empfänger ", "Receiver ") + Channel() + Tr(" → «Запись Морзе».", " → «Morse aufzeichnen».", " → Record Morse.");
            if (working && !deskWork.TransferDone) return reception != null && reception.Heard
                ? Tr("Возьмите бланк Schlüsselzettel слева: проверьте запись Морзе и переведите её в буквы.", "Schlüsselzettel links nehmen: Morse prüfen und in Buchstaben übertragen.", "Pick up the Schlüsselzettel form on the left: check Morse and write letters.")
                : (deskMessage.Training ? Tr("Учебная · ", "Übung · ", "Training · ") : "") +
                  Tr("Приёмник ", "Empfänger ", "Receiver ") + Channel() + Tr(" → «Запись Морзе».", " → «Morse aufzeichnen».", " → Record Morse.");
            if (working && deskMessage.Completed)
                return Tr("Текст на бланке · возьмите его и подшейте в журнал.", "Text auf dem Blatt · aufnehmen und in die Kladde heften.", "The text is on the form · pick it up and file it in the log.");
            if (working && !keySheet.Confirmed)
                return SetupProblem(deskMessage);
            if (!CaseReady || !IsOpen(machine.lidPivot))
                return (CaseReady
                    ? Tr("ЛКМ · откройте крышку.", "LMT · Deckel öffnen.", "LMB · open lid.")
                    : Tr("ЛКМ · придвиньте футляр, затем откройте крышку.", "LMT · Gehäuse vorziehen, dann öffnen.", "LMB · pull case forward, then open lid.")) +
                    (working ? "" : Tr("  Тренировка и архив — на бланке.", "  Übung und Archiv am Schlüsselzettel.", "  Training and archive are on the form."));
            if (machine.IsLampDeckRemoved)
                return Tr("Верните ламповое табло на место.", "Lampenfeld einsetzen.", "Put the lamp panel back.");
            if (DeckUnlocked)
                return Tr("Закрепите оба фиксатора табло.", "Beide Lampenfeld-Sperren sichern.", "Lock both lamp-panel fasteners.");
            string problem = working ? SetupProblem(deskMessage) : "";
            string reason = problem.Length == 0 ? "" : problem + " · ";
            if (machine.IsSpindleRaised)
            {
                if (chosenSpare >= 0)
                    return Tr("В руке · ", "In der Hand · ", "In hand · ") + HeldWheelLabel +
                        Tr(" · укажите место на оси. ПКМ — вернуть в ящик.", " · Platz auf der Achse wählen. RMT — zurücklegen.", " · choose a place on the spindle. RMB — put back.");
                if (selectedRotor >= 0)
                    return Tr("Shift+ЛКМ по второму ротору для обмена. ПКМ — отмена.", "Shift+LMT auf zweite Walze zum Tausch. RMT — Abbruch.", "Shift+LMB second rotor to swap. RMB — cancel.");
                if (working && setup.Inner)
                    return Tr("Внутренняя настройка верна. Опустите ось.", "Innen stimmt alles. Achse senken.", "Internal settings match. Lower the spindle.");
                if (working && setup.Rotors)
                    return reason + (!setup.Reflector
                        ? Tr("Щёлкните по отражателю, чтобы сменить его.", "UKW anklicken, um sie zu wechseln.", "Click the reflector to swap it.")
                        : Tr("Колесо мыши над ротором поворачивает кольцо.", "Mausrad über der Walze dreht den Ring.", "The mouse wheel over a rotor turns its ring."));
                return reason + (BoxOpen ? SpareList() : Tr("Запасные роторы — в ящике.", "Ersatzwalzen im Walzenkasten.", "Spare rotors are in the box.")) +
                    Tr("  Ротор: ЛКМ — заменить, колесо — кольцо.", "  Walze: LMT — wechseln, Rad — Ring.", "  Rotor: LMB — swap, wheel — ring.");
            }
            if (IsOpen(machine.rotorCoverPivot))
                return spindleHandled && (!working || setup.Inner)
                    ? Tr("Закройте крышку роторов.", "Walzendeckel schließen.", "Close the rotor cover.")
                    : reason + Tr("Поднимите ось роторов.", "Walzenachse anheben.", "Raise the rotor spindle.");
            if (machine.IsLidDetached)
                return Tr("ЛКМ по петлям · вернуть крышку.", "LMT auf Scharniere · Deckel ansetzen.", "LMB on the hinges · reattach the lid.");
            if (BoardOpen || patch.IsHoldingPlug)
                return reason + (patch.IsHoldingPlug
                        ? Tr("ЛКМ / A–Z — второе гнездо · ПКМ — вернуть штекер · ЛКМ по крышке — убрать провод.\nПары: ",
                             "LMT / A–Z — zweite Buchse · RMT — Stecker zurück · LMT auf die Klappe — Kabel entfernen.\nPaare: ",
                             "LMB / A–Z — second socket · RMB — put the plug back · LMB on the flap — remove the cable.\nPairs: ")
                        : Tr("ЛКМ / A–Z по двум гнёздам · ЛКМ по крышке — закрыть.\nПары: ",
                             "LMT / A–Z auf zwei Buchsen · LMT auf die Klappe — schließen.\nPaare: ",
                             "LMB / A–Z on two sockets · LMB on the flap — close.\nPairs: ")) +
                    (string.IsNullOrEmpty(key.Plugboard) ? Tr("нет", "keine", "none") : key.Plugboard);
            if (!working)
                return Tr("На бланке: учебная радиограмма, способ приёма Морзе и архив · F2 — скрыть панель.",
                          "Am Schlüsselzettel: Übungsspruch, Morse-Aufnahme und Archiv · F2 — Hinweise aus/ein.",
                          "On the form: training message, Morse copying and the archive · F2 — hide this panel.");
            if (!spindleHandled || !setup.Inner)
                return reason + (machine.IsExternal4VPlugged
                    ? Tr("Отключите штекер 4 В.", "4 V abziehen.", "Unplug 4V.")
                    : deskMessage.Training
                        ? Tr("Откройте крышку роторов, поднимите ось и берите роторы из ящика Walzenkasten слева.", "Walzendeckel öffnen, Achse heben, Walzen aus dem Walzenkasten links nehmen.", "Open rotor cover, raise spindle, take rotors from Walzenkasten box on the left.")
                        : Tr("Откройте крышку роторов и поднимите ось.", "Walzendeckel öffnen und Achse anheben.", "Open the rotor cover and raise the spindle."));
            if (!setup.Plugs)
                return reason + (deskMessage.Training
                    ? Tr("Откройте переднюю крышку Steckerbrett и соедините пары кабелями.", "Vordere Steckerbrett-Klappe öffnen und Paare mit Kabeln stecken.", "Open the front Steckerbrett flap and patch pairs with cables.")
                    : Tr("Откройте коммутатор и исправьте пары по листу ключа.", "Steckerbrett öffnen, Paare nach dem Schlüsselblatt korrigieren.", "Open the plugboard and correct the pairs from the key sheet."));
            if (deskMessage.Failed && deskWork.MachineWork && deskMessage.ResumeWindows != null)
                return FailedHint(deskMessage);
            if (deskMessage.Failed || !deskWork.MachineWork)
            {
                if (deskMessage.Indicator != null && Positions != deskMessage.Indicator.Ground)
                    return Tr("Выставьте окна ", "Grundstellung einstellen ", "Set ground windows ") + deskMessage.Indicator.Ground +
                        Tr(" · колесо мыши над роторами.", " · Mausrad über den Walzen.", " · mouse wheel over the rotors.");
                return deskMessage.Failed
                    ? Tr("Ошибка ввода · «Начать заново» на бланке.", "Eingabefehler · «Von vorn beginnen» auf dem Blatt.", "Input error · «Start again» on the form.")
                    : Tr("Настройка верна · набирайте радиограмму с бланка.", "Einstellung stimmt · Spruch vom Blatt tasten.", "Settings match · type the message from the form.");
            }
            if (!deskMessage.IndicatorReady)
            {
                if (deskMessage.IndicatorLamps.Length == 0 && Positions != deskMessage.Indicator.Ground)
                    return Tr("Перед первой парой выставьте окна ", "Vor dem ersten Paar Fenster einstellen ", "Before pair 1 set windows to ") +
                        deskMessage.Indicator.Ground + ".";
                if(deskMessage.Net==Network.South)
                    return Tr("Süd · Введите первые три буквы без таблицы.","Süd · Erste drei Zeichen direkt tippen.","Süd · Type first three letters directly.");
                return PairGuide.AtMachine(deskMessage.Indicator.Header, deskMessage.PairCount,
                    deskMessage.IndicatorLamps, portfolio != null,deskMessage.Compatible,
                    deskMessage.Notes.Found(deskMessage.IndicatorLamps.Length) ? deskMessage.Indicator.Procedure[deskMessage.IndicatorLamps.Length] : '\0');
            }
            if (deskMessage.Indicator != null && deskMessage.Count == 0)
                return BeginBodyHint(deskMessage);
            int offset = deskMessage.Count / 4 * 4;
            int skip = deskMessage.Indicator == null ? 0 : 8;
            string group = Cut(deskMessage.Copy.Text, skip + offset, Math.Min(4, deskMessage.Ciphertext.Length - offset));
            return Tr("Группа ", "Gruppe ", "Group ") + group +
                Tr(" · Знак ", " · Zeichen ", " · Char ") + (deskMessage.Count % 4 + 1) +
                Tr(" · Введено ", " · Getastet ", " · Typed ") + deskMessage.Count + "/" + deskMessage.Ciphertext.Length +
                Tr(" · Лампы → бланк.", " · Lampen → Blatt.", " · Lamps → form.");
        }

        private static bool OnlyRightmostSteppedOnce(string current, string target)
        {
            if (string.IsNullOrEmpty(current) || string.IsNullOrEmpty(target) || current.Length != target.Length)
                return false;
            for (int i = 0; i < current.Length - 1; i++)
                if (current[i] != target[i]) return false;
            return (current[current.Length - 1] - target[target.Length - 1] + 26) % 26 == 1;
        }

        // A slip is corrected like a real operator: erase the wrong letter on the
        // sheet and turn the windows back to ResumeWindows, in either order.
        private string FailedHint(DeskRadiogram job)
        {
            string what = !job.IndicatorReady
                ? Tr("Ошибка в паре ", "Fehler bei Paar ", "Error at pair ") + job.FailedAt
                : job.Count == 0 && !job.WrongLampOnSheet
                    ? Tr("Окна не по ключу перед текстом", "Fenster vor dem Text falsch", "Windows off the key before the text")
                    : Tr("Ошибка в знаке ", "Fehler bei Zeichen ", "Error at letter ") + job.FailedAt;
            string letterNoun = !job.IndicatorReady
                ? Tr("букву ключа", "Schlüsselbuchstaben", "key letter")
                : Tr("букву", "Buchstaben", "letter");
            string resume = job.ResumeWindows;
            bool needErase = job.WrongLampOnSheet;
            bool needWindows = !string.Equals(Positions, resume, StringComparison.Ordinal);
            bool rightOnly = OnlyRightmostSteppedOnce(Positions, resume);
            if (needErase && needWindows)
                return rightOnly
                    ? what + Tr(" · сотрите ", " · ", " · erase ") + letterNoun +
                      Tr(" на бланке, правый ротор на одну букву назад (", " auf dem Blatt streichen, rechte Walze eins zurück (", " on the form, right rotor one step back (") + resume + ")."
                    : what + Tr(" · сотрите ", " · ", " · erase ") + letterNoun +
                      Tr(" на бланке и верните окна на ", " auf dem Blatt streichen und Fenster auf ", " on the form and turn windows to ") +
                      resume + Tr(" (сейчас ", " (jetzt ", " (now ") + Positions + ").";
            if (needErase)
                return what + Tr(" · окна на месте (", " · Fenster stimmen (", " · windows set (") + resume +
                       Tr("), сотрите ", "), ", "), erase ") + letterNoun + Tr(" на бланке.", " auf dem Blatt streichen.", " on the form.");
            if (needWindows)
                return rightOnly
                    ? what + Tr(" · правый ротор на одну букву назад (", " · rechte Walze eins zurück (", " · right rotor one step back (") + resume + ")."
                    : what + Tr(" · верните окна на ", " · Fenster zurück auf ", " · turn windows back to ") +
                      resume + Tr(" (сейчас ", " (jetzt ", " (now ") + Positions + ").";
            return what + Tr(" · окна ", " · Fenster ", " · windows ") + resume + ".";
        }

        private string BeginBodyHint(DeskRadiogram job) =>
            PairGuide.BeginBody(Cut(job.Copy.Text, DeskWorkflow.IndicatorLetters, Math.Min(4, job.Ciphertext.Length)),
                (job.Compatible?"A":"")+job.IndicatorLamps, Positions);

        private string SpareList()
        {
            var list = new StringBuilder(Tr("В ящике:", "Im Kasten:", "In the box:"));
            int limit = machine.IsFourRotor ? spares.Length : 5;
            for (int i = 0; i < limit; i++)
                if (spares[i] != null) list.Append("  ").Append(spares[i].name.Replace("Rotor_", "").Replace("_Dunn", ""));
            return list.ToString();
        }

        // Only lamp outputs that have already been produced can be checked or revisited.
        private string FormNote(bool atSeat)
        {
            if (notebook)
            {
                if (notebookRows.Count == 0) return Tr("Архив пуст. Журнал справа — вернуться к бланку.", "Archiv leer. Kladde rechts — zurück zum Blatt.", "The archive is empty. The log on the right — back to the form.");
                var row = notebookRows[notebookPage];
                string header = Tr("Архив ", "Archiv ", "Archive ") + (notebookPage + 1) + "/" + notebookRows.Count + "  " +
                    row.DeskDate + "  " + row.DeskModel +
                    Tr("\nУголки или колесо — листы и записи. ЛКМ по группе — её запись Морзе.", "\nEcken oder Rad — Blätter und Sprüche. LMT auf Gruppe — ihre Morsezeichen.", "\nCorners or wheel — leaves and entries. LMB on a group — its Morse.");
                if (string.IsNullOrEmpty(row.DeskMorse) || string.IsNullOrEmpty(row.DeskWire)) return header;
                int first = deskWork.FormLeaf * (DeskWorkflow.LettersPerForm / 4);
                int group = first + archiveGroup;
                if (lastArchive != row)
                {
                    archiveMarks = row.DeskMorse.Split('/');
                    archiveWords = row.DeskWire.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
                    lastArchive = row;
                }
                if (group >= archiveMarks.Length || group >= archiveWords.Length) return header;
                return header + "\n" + Tr("Морзе ", "Morse ", "Morse ") + (group + 1) + "/" + archiveMarks.Length + "   " +
                    archiveMarks[group].Trim() + "   " + archiveWords[group];
            }
            var job = deskMessage;
            if (job == null || job.Filed)
                return (job == null ? Tr("Нет активной радиограммы.", "Kein aktiver Funkspruch.", "No active radiogram.") : Tr("Радиограмма подшита.", "Funkspruch abgelegt.", "Radiogram filed.")) +
                    Tr("\nEsc — положить бланк.", "\nEsc — Blatt ablegen.", "\nEsc — put the form down.");
            if (!atSeat) return Tr("Сядьте к «Энигме» для работы с бланком. Esc — положить.", "An den Enigma-Platz setzen. Esc — ablegen.", "Sit at Enigma to edit the form. Esc — put it down.");
            if (deskWork.MachineWork && job.Failed && job.ResumeWindows != null)
                return job.WrongLampOnSheet
                    ? Tr("Щёлкните по неверной букве, чтобы стереть её.",
                         "Falschen Buchstaben anklicken, um ihn zu streichen.",
                         "Click the wrong letter to erase it.") + "\n" + FailedHint(job)
                    : FailedHint(job);
            if (!deskWork.MachineWork || job.Failed) return NextStep() + Tr("\nEsc — положить бланк.", "\nEsc — Blatt ablegen.", "\nEsc — put the form down.");
            if (!job.IndicatorReady)
                return job.Net==Network.South ? Tr("Süd · Первые три буквы напрямую","Süd · Erste drei Buchstaben direkt","Süd · First three letters directly") :
                    PairGuide.OnForm(job.Indicator.Header, job.PairCount, job.IndicatorLamps,
                    job.Indicator.Ground, portfolio == null ? job.Indicator.LookupCard : null);
            if (job.Indicator != null && job.Count == 0)
                return BeginBodyHint(job) + Tr("\nEsc — положить бланк.", "\nEsc — Blatt ablegen.", "\nEsc — put the form down.");
            int next = deskWork.Correction >= 0 ? deskWork.Correction : deskWork.PlainLength;
            if (next < job.Count)
                return (next < deskWork.PlainLength ? Tr("Исправьте", "Korrigieren", "Fix") : Tr("Впишите", "Eintragen", "Write")) +
                    " #" + (next + 1) + Tr(" · Лампа ", " · Lampe ", " · Lamp ") + job.Transcript[next] +
                    Tr(" · A–Z или карточка. Esc — положить бланк.", " · A–Z oder Karte. Esc — Blatt ablegen.", " · A–Z or the card. Esc — put the form down.");
            if (job.Completed)
                return Tr("Бланк заполнен. ЛКМ по журналу справа — подшить.", "Blatt vollständig. LMT auf die Kladde rechts — abheften.", "The form is complete. LMB on the log to the right — file it.");
            return Tr("Записано с ламп ", "Von Lampen eingetragen ", "Written from lamps ") + deskWork.PlainLength + "/" + job.Ciphertext.Length +
                Tr(". Esc — к машине.", ". Esc — zur Maschine.", ". Esc — back to the machine.");
        }

        private DecryptionState lastArchive;
        private string[] archiveMarks, archiveWords;
        private static readonly string MorseTable = BuildTable();

        // "2/3" for a dispatch sent in parts, "" for a whole one.
        private string PartOfDispatch()
        {
            string dispatch = Transmission.Dispatch(deskMessage.Id);
            int parts = 1;
            while (DecryptionRegistry.GetState(Transmission.PartId(dispatch, parts + 1)) != null) parts++;
            return parts == 1 ? "" : (dispatch == deskMessage.Id ? "1" : deskMessage.Id.Substring(dispatch.Length + 1)) + "/" + parts;
        }

        private static string BuildTable()
        {
            var line = new StringBuilder();
            for (int i = 0; i < 26; i++)
            {
                if (i != 0) line.Append(i % 7 == 0 ? "\n" : "     ");
                line.Append((char)('A' + i)).Append(" ").Append(Radiotelegraph.Morse[i]);
            }
            return line.ToString();
        }

        private string ListeningNotes()
        {
            if (retryReception)
                return Tr("Сигнал прерван. Проверьте питание, громкость и " + Channel() + ". Нажмите «Запись Морзе» снова.", "Signal unterbrochen. Strom, Lautstärke und " + Channel() + " prüfen. Erneut «Morse aufzeichnen».", "Signal interrupted. Check power, volume, and " + Channel() + ". Press Record Morse again.");
            if (reception == null || reception.ReceivedGroups == 0 && !PadInHands())
                return Tr("Сначала примите сигнал: ", "Zuerst Signal aufnehmen: ", "Receive the signal first: ") + Channel() +
                    Tr(" → «Запись Морзе».", " → «Morse aufzeichnen».", " → Record Morse.");
            bool translating = reception.Translating;
            var text = new StringBuilder(Tr("Группа ", "Gruppe ", "Group ")).Append(reception.Group + 1).Append("/").Append(reception.Groups);
            // On the note beside the form the group takes a line of its own.
            bool onNote = cipherSheet != null && cipherSheet.Held;
            text.Append(onNote ? "\n" : "   ");
            string gap = onNote ? " " : "    ";
            bool wrong = false;
            for (int i = 0; i < reception.Width; i++)
            {
                string mark = reception.MarkAt(i);
                string shown = mark.Length == 0 ? "_" : mark;
                if (!translating && AssistedCopy && reception.MarkWrongAt(i))
                {
                    // The panel prints in colour, the note beside the form only in pencil.
                    shown = onNote ? shown + "!" : "<color=#e05a3a>" + shown + "</color>";
                    wrong = true;
                }
                text.Append(i == reception.Column ? "[" : onNote ? "" : "  ").Append(shown);
                if (translating) text.Append(" ").Append(reception.LetterAt(i) == '\0' ? '_' : reception.LetterAt(i));
                text.Append(i == reception.Column ? "]" : "").Append(gap);
            }
            if (wrong && onNote) text.Append("\n").Append(Tr("! — знак не совпадает с сигналом", "! — Zeichen weicht vom Signal ab", "! — differs from the signal"));
            if (!string.IsNullOrEmpty(receptionNote)) text.Append("\n").Append(receptionNote);
            if (padCopySkipped)
                text.Append("\n").Append(Tr("Блокнот занят или полон — знаки остались на бланке.", "Notizblock voll — Zeichen bleiben auf dem Blatt.", "Notepad busy or full — marks kept on form."));
            if (translating && (PadInHands() || !SeatedAtEnigma()))
                return text.Append("\n").Append(Tr("Отложите блокнот, сядьте к «Энигме» и возьмите бланк.", "Block ablegen, an die Enigma setzen und das Blatt nehmen.", "Put the notepad down, sit at the Enigma and pick up the form.")).ToString();
            if (translating) text.Append("\n").Append(Tr("A–Z или карточка — вписать · ЛКМ по клетке — перейти",
                "A–Z oder Karte — eintragen · LMT auf Feld — springen", "A–Z or the card — write · LMB on a cell — go there"));
            else if (CrewCopies)
                return text.Append("\n").Append(Tr("Радист экипажа сам записывает радиограмму. Сменить — на бланке.\n",
                    "Der Funker der Besatzung schreibt mit. Ändern auf dem Schlüsselzettel.\n",
                    "The crew operator copies the message. Change it on the form.\n")).Append(ReceptionStatus()).ToString();
            else
            {
                bool pad = PadInHands();
                if (AssistedCopy && pad) text.Append("\n").Append(MorseTable);
                text.Append("\n").Append(!pad
                    ? Tr("Карточка: точка, тире, следующий знак. OK — проверить. ЛКМ по клетке — перейти.",
                         "Karte: Punkt, Strich, nächstes Zeichen. OK — prüfen. LMT auf Feld — springen.",
                         "The card: dot, dash, next character. OK — check. LMB on a cell — go there.")
                    : Tr("ЛКМ по листу: коротко — точка, долго — тире, пауза — следующий знак.",
                         "LMT auf dem Blatt: kurz — Punkt, lang — Strich, Pause — nächstes Zeichen.",
                         "LMB on the sheet: short — dot, long — dash, pause — next character."));
            }
            string status = ReceptionStatus();
            if (status.Length > 0) text.Append("\n").Append(status);
            return text.ToString();
        }

        private string ReceptionStatus()
        {
            if (reception.Heard) return PadInHands()
                ? Tr("Сигнал принят. Проверка и повтор группы — на бланке у «Энигмы».", "Signal aufgenommen. Prüfen und Wiederholen auf dem Blatt an der Enigma.", "Signal copied. Check it and replay groups on the form at the Enigma.")
                : "";
            bool recording = radioNav.Writing;
            string action = recording
                ? Tr("Идёт приём", "Aufnahme läuft", "Receiving")
                : Tr("Нажмите «Запись Морзе»", "«Morse aufzeichnen» wählen", "Press Record Morse");
            return action + Tr(" · группы ", " · Gruppen ", " · groups ") + (reception.ReceivedGroups + 1) + "–" + reception.TakeEnd;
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
