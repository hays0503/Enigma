using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using DWS.Common.InjectionFramework;
using UBOAT.Game.Core.Input;
using UBOAT.Game.Core.Time;
using UBOAT.Game.Scene.Camera;
using UBOAT.Game.Scene.Entities;
using UBOAT.Mods.EnigmaM4;
using UnityEngine;
using UnityEngine.EventSystems;
using Object = UnityEngine.Object;

namespace EnigmaMod.UI
{
    internal sealed partial class FunkraumEnigma
    {
        private void Update()
        {
            pointerHint = null;
            if (portfolio != null) portfolio.SetDeskHover(-1);
            if (saves != null && saves.IsLoading) { CancelWheelPress(); return; }
            PollDiagnosticsKey();
            hint = null;
            showSession = showReception = false;
            if (Time.unscaledTime >= nextInstallAttempt)
            {
                nextInstallAttempt = Time.unscaledTime + 1f;
                RefreshInstallation();
            }
            if(machine==null||!machine.gameObject.activeInHierarchy){CancelWheelPress();CapturePaperKeys(false);SetDeskPointer(false);return;}
            KeepDeskPropsUnoccluded();
            if (pressedKey != '\0' && Time.unscaledTime >= releaseAt)
            {
                machine.SetKeyPressed(pressedKey, false, true);
                // Key return and lamp persistence are independent.
                pressedKey = '\0';
            }
            if(lampOffAt>0f && Time.unscaledTime>=lampOffAt)
            {
                machine.ClearAllLamps();
                if(markings!=null)markings.SetLit('\0');
                lampOffAt=0f;
            }
            StepNativeCw();
            StepCrewReception();
            SelectNextRadiogram();
            var camera=OperatingCamera();
            // The receiver and the machine have different stools. Pen input belongs to
            // the held radio pad even when the Enigma is outside the 1.15 m reach.
            bool heldPad=PadInHands();
            if (!heldPad) padPreviewShown = false;
            bool atSeat = camera != null && SeatedAtEnigma();
            if (wheelPress != null && (!atSeat || heldPad || !CanMoveWheels)) CancelWheelPress();
            if (!atSeat && !heldPad)
            {
                keyBookOpen=false;
                StopReplay();
                LeaveDesk();
                SetDeskPointer(false);
                return;
            }
            if (atSeat && radioNav.ReadingBook)
            {
                keyboardAtMachine = false;
                CapturePaperKeys(false);
                return;
            }
            if (IsGameUiBlockingKeyboard())
            {
                CancelWheelPress();
                keyboardAtMachine = false;
                CapturePaperKeys(false);
                HidePointerHint();
                return;
            }
            bool shift=Input.GetKey(KeyCode.LeftShift)||Input.GetKey(KeyCode.RightShift);
            if (heldPad)
            {
                keyBookOpen = false;
                keyboardAtMachine = false;
                showReception = !radioNav.RecordingOther && deskMessage != null && reception != null && !deskWork.TransferDone &&
                    (retryReception || reception.ReceivedGroups > 0 || radioNav.Writing);
                if (!showReception && !radioNav.RecordingOther && deskMessage != null && !deskMessage.Filed && !deskWork.TransferDone)
                    hint = (deskMessage.Training
                            ? Localization.Tr("Учебная радиограмма", "Übungsfunkspruch", "Training radiogram")
                            : Localization.Tr("Радиограмма ", "Funkspruch ", "Radiogram ") + deskMessage.ReceivedAt.ToString("dd.MM.yyyy HH:mm") +
                              (PartOfDispatch() is string part && part.Length > 0 ? Localization.Tr(", часть ", ", Teil ", ", part ") + part : "")) +
                        Localization.Tr(" · Включите приёмник: ", " · Empfänger einschalten: ", " · Turn on the receiver: ") + Channel() +
                        Localization.Tr(". Нажмите «Запись Морзе» в блокноте.", ". Im Notizblock «Morse aufzeichnen» wählen.",
                            ". Choose Record Morse on the notepad.");
                bool writing = showReception && !reception.Translating && !retryReception;
                CapturePaperKeys(writing);
                if (writing) EditReception(false);
                else
                {
                    ResetMorseKey();
                    padPreviewShown = false;
                    StopReplay();
                }
                if(cipherSheet!=null)cipherSheet.Held=false;
                notebook=false;
                return; // The receiver station owns the native pad and its REC / page controls.
            }
            showSession = atSeat;
            CapturePaperKeys(atSeat || (cipherSheet != null && cipherSheet.Held));
            if (!atSeat) keyBookOpen = false;
            if (Input.GetKeyDown(KeyCode.F2))
            {
                guideHidden = !guideHidden;
                if (keyBookOpen && volume == 1) ReadBookPage();
            }
            if (keyBookOpen)
            {
                if (interaction != null) interaction.ClearHover();
                CapturePaperKeys(true);
                HandleKeyBook(camera);
                return;
            }
            if(cipherSheet!=null&&cipherSheet.Held)
            {
                HandleHeldForm(camera, atSeat);
                return;
            }

            StopReplay();
            if (wheelPress != null)
            {
                Vector2 point = DeskPointerPosition;
                if (Input.GetKeyDown(KeyCode.Escape) || Input.GetMouseButtonDown(1) ||
                    !camera.pixelRect.Contains(point) || BlockingGraphic(point) != null)
                    CancelWheelPress();
                else ContinueWheelPress(camera,point,Input.GetMouseButton(0),Input.GetMouseButtonUp(0));
                return;
            }
            if(atSeat)
            {
                if(Input.GetKeyDown(KeyCode.Escape))
                {
                    if (patch.IsHoldingPlug) { patch.CancelPatch(); FunkraumAudio.PlayPlugOut(machine); return; }
                    if (selectedRotor >= 0 || chosenSpare >= 0) { CancelSelection(); FunkraumAudio.PlaySwitch(machine); return; }
                    keyboardAtMachine=false;
                    CapturePaperKeys(false);
                    var main=MainCamera.Instance;
                    if(main!=null&&main.GenericController!=null&&main.GenericController.Character!=null)
                        main.SetFPPController(main.GenericController.Character,CameraTransitionType.FadeInOut,true);
                    return;
                }
                keyboardAtMachine=true;
                CapturePaperKeys(true);
                if (Input.GetMouseButtonDown(1))
                {
                    if (patch.IsHoldingPlug) { patch.CancelPatch(); FunkraumAudio.PlayPlugOut(machine); }
                    if (selectedRotor >= 0 || chosenSpare >= 0) { CancelSelection(); FunkraumAudio.PlaySwitch(machine); }
                }
                foreach(char letter in PaperLetters())
                {
                    if (BoardOpen) PatchByLetter(letter);
                    else if (!PressKey(letter)) FunkraumAudio.PlayReject(machine);
                }
            }
            else if(keyboardAtMachine)
            {
                keyboardAtMachine=false;
                CapturePaperKeys(false);
            }
            var screenPoint = DeskPointerPosition;
            if (!camera.pixelRect.Contains(screenPoint) || BlockingGraphic(screenPoint) != null) return;
            HandleDeskRay(camera, screenPoint, Input.GetMouseButtonDown(0), shift, atSeat);
        }

        private void HandleHeldForm(Camera camera, bool atSeat)
        {
            pointerHint = null;
            if (interaction != null) interaction.ClearHover();
            showSession = false;
            float wheel = Input.mouseScrollDelta.y;
            int turn = wheel > .05f ? -1 : wheel < -.05f ? 1 : 0;
            bool click = Input.GetMouseButtonDown(0), taken = false;
            Vector3 pen = DeskPointerPosition;
            if (camera != null && camera.pixelRect.Contains(pen) && BlockingGraphic(pen) == null)
            {
                Ray ray = camera.ScreenPointToRay(pen);
                int corner = cipherSheet.PointCorner(ray), action = cipherSheet.PointAction(ray);
                string offer = null;
                if (corner != 0)
                {
                    offer = PaperTurnLabel(corner);
                    if (click) turn = corner;
                }
                else if (cipherSheet.PointFolder(ray))
                {
                    offer = FormFinished
                        ? Tr("Журнал · ЛКМ — подшить бланк", "Funkkladde · LMT — Blatt abheften", "Radio log · LMB — file the form")
                        : notebook ? Tr("Журнал · ЛКМ — вернуться к бланку", "Funkkladde · LMT — zurück zum Blatt", "Radio log · LMB — back to the form")
                        : Tr("Журнал · ЛКМ — открыть архив", "Funkkladde · LMT — Archiv öffnen", "Radio log · LMB — open the archive");
                    if (click) UseFolder();
                }
                else if (action >= 0)
                {
                    offer = action == 1
                        ? Tr("Способ приёма Морзе · ЛКМ — сменить", "Morse-Aufnahme · LMT — wechseln", "Morse copying · LMB — change")
                        : !RestartOffered ? Tr("Учебная радиограмма · ЛКМ — принять", "Übungsspruch · LMT — annehmen", "Training message · LMB — take")
                        : restartAsked ? Tr("ЛКМ — стереть и начать заново", "LMT — streichen und neu beginnen", "LMB — erase and start again")
                        : deskMessage.IndicatorReady
                            ? Tr("Начать заново · текст стирается, ключ сообщения остаётся", "Von vorn · Text wird gestrichen, Spruchschlüssel bleibt", "Start again · the text is erased, the message key stays")
                            : Tr("Начать заново · пары набираются с первой", "Von vorn · Paare ab dem ersten", "Start again · pairs from the first again");
                    if (click) UseMargin(action);
                }
                taken = offer != null;
                if (taken) SetPointerHint(offer, pen);
                if (click && action != 0) restartAsked = false;
            }
            if (turn != 0)
            {
                if (TurnPaper(turn, true)) FunkraumAudio.PlayPageTurn(machine);
                else FunkraumAudio.PlayReject(machine);
            }
            showReception = !notebook && deskMessage != null && !deskMessage.Filed && !deskWork.TransferDone;
            if (notebook)
            {
                int cell = click && !taken && camera != null ? cipherSheet.PointCipherCell(camera.ScreenPointToRay(pen)) : -1;
                if (cell >= 0 && deskWork.FormLeaf * DeskWorkflow.LettersPerForm + cell < VisibleWireLength()) archiveGroup = cell / 4;
            }
            else if (!taken && (atSeat || (showReception && reception != null && !reception.Translating))) EditCipherSheet(camera);
            if (!showReception) hint = FormNote(atSeat);
            if (Input.GetKeyDown(KeyCode.Escape) || Input.GetMouseButtonDown(1))
            {
                cipherSheet.Held = notebook = false;
                FunkraumAudio.PlayPaper(machine);
            }
        }

        private string PaperTurnLabel(int step)
        {
            int leaf = deskWork.FormLeaf + step;
            string what = leaf >= 0 && leaf <= LastLeaf ? Tr("Лист ", "Blatt ", "Leaf ") + (leaf + 1) + "/" + (LastLeaf + 1)
                : notebook ? Tr("Запись ", "Eintrag ", "Entry ") + (notebookPage + step + 1) + "/" + notebookRows.Count
                : Tr("Радиограмма ", "Funkspruch ", "Radiogram ") + (deskWork.Index + step + 1) + "/" + deskWork.Count;
            return what + Tr(" · ЛКМ / колесо", " · LMT / Rad", " · LMB / wheel");
        }

        private void UseMargin(int action)
        {
            if (action == 1) { CycleReceptionLevel(); return; }
            if (!RestartOffered)
            {
                if (StartTrainingRadiogram()) FunkraumAudio.PlayPaper(machine);
                else FunkraumAudio.PlayReject(machine);
                return;
            }
            if (!restartAsked) { restartAsked = true; FunkraumAudio.PlayPencil(machine); return; }
            restartAsked = false;
            if (!TryBeginDeskRadiogram()) FunkraumAudio.PlayReject(machine);
        }

        // UBOAT's SelectablesRaycaster returns the room itself below the keys.
        // Only a UI graphic can shield a control from the seated operator.
        private PointerEventData deskPointerEvent;
        private EventSystem deskEvents;
        private readonly List<RaycastResult> uiUnderPointer = new List<RaycastResult>(8);

        private bool IsGameUiBlockingKeyboard()
        {
            var current = EventSystem.current;
            if (current != null && current.currentSelectedGameObject != null)
            {
                var selected = current.currentSelectedGameObject;
                var tmpInput = selected.GetComponent<TMPro.TMP_InputField>();
                if (tmpInput != null && tmpInput.isFocused) return true;
                var uguiInput = selected.GetComponent<UnityEngine.UI.InputField>();
                if (uguiInput != null && uguiInput.isFocused) return true;
            }
            // Any modal/journal/pause/story GraphicRaycaster window covering screen center blocks desk keys.
            return BlockingGraphic(new Vector2(Screen.width * 0.5f, Screen.height * 0.5f)) != null;
        }

        private GameObject BlockingGraphic(Vector2 position)
        {
            var current = EventSystem.current;
            if (current == null) return null;
            if (deskPointerEvent == null || current != deskEvents)
            {
                deskEvents = current;
                deskPointerEvent = new PointerEventData(current);
            }
            deskPointerEvent.Reset();
            deskPointerEvent.position = position;
            current.RaycastAll(deskPointerEvent, uiUnderPointer);
            foreach (var hit in uiUnderPointer)
                if (hit.module is UnityEngine.UI.GraphicRaycaster) return hit.gameObject;
            return null;
        }

        private void HandleDeskRay(Camera camera, Vector3 screenPoint, bool click, bool shift, bool atSeat)
        {
            pointerHint = null;
            Ray ray = camera.ScreenPointToRay(screenPoint);
            // A wheel in the hand is in front of everything lying on the desk.
            bool wheelInFront = atSeat && PointsAtHeldWheel(ray);
            if (cipherSheet != null && !patch.IsHoldingPlug && !wheelInFront &&
                cipherSheet.Hit(ray, OperatingDistance, out RaycastHit paper) &&
                !Physics.Raycast(ray, paper.distance - .002f, camera.cullingMask, QueryTriggerInteraction.Ignore))
            {
                hint = Localization.Tr(
                    "Шифровальный бланк и журнал · ЛКМ — взять в руки",
                    "Schlüsselzettel und Funkkladde · LMT — aufnehmen",
                    "Cipher form and radio log · LMB — pick up");
                SetPointerHint(hint, screenPoint);
                if (click) { cipherSheet.Held = true; CapturePaperKeys(true); notebook = false; JumpToFailedLeaf(); FunkraumAudio.PlayPaper(machine); }
                return;
            }
            if (!atSeat) return;
            hint = null;
            lastHoveredControl = null;
            if(!wheelInFront && PointPortfolio(camera,screenPoint,click))return;
            HandlePointer(ray, click, shift);
            if (hint == null && !patch.IsHoldingPlug )
                hint = radioNav.PointBook(ray, click);
            SetPointerHint(hint, screenPoint);
        }
    }
}
