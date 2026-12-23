using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using DWS.Common.InjectionFramework;
using UBOAT.Game.Core.Mods;
using UBOAT.Game.Core.Serialization;
using UBOAT.Game.Core.Input;
using UBOAT.Game.Core.Time;
using UBOAT.Game.Scene.Camera;
using UBOAT.Game.Scene.Entities;
using UBOAT.Game.Scene.Items;
using UBOAT.Mods.EnigmaM4;
using UnityEngine;
using UnityEngine.EventSystems;
using Object = UnityEngine.Object;

namespace EnigmaMod.UI
{
    internal sealed partial class FunkraumEnigma : MonoBehaviour
    {
        private const string InstallerName = "Enigma Funkraum Installer";
        private const string BundleName = "enigma_models";
        private const float OperatingDistance = 1.15f;
        private Transform deskStool;
        private Vector3 caseParkedPosition, caseWorkPosition, sheetRest, keySlip;
        private Color paperTint = Color.white;
        private Vector3 portfolioRest, slot1Rest, slot2Rest, boxOffset;
        private float boxYaw;
        private Quaternion sheetRotation;
        private Quaternion caseParkedRotation, caseWorkRotation;
        private Transform caseFocus;
        private Vector3 focusOffset = new Vector3(0f, .108f, -.018f);
        private bool caseRequested;
        private float caseTravel;
        private bool CaseReady => caseTravel >= 1f;

        private static FunkraumEnigma instance;

        // An optional camera-only exception. This never releases gameplay input capture.
        public static object GetDeskCameraBlockadeOwner()
        {
            var desk = instance;
            if (desk == null || !desk.isActiveAndEnabled || !desk.showSession ||
                !desk.keyboardAtMachine || desk.blockedInput == null || desk.keyBookOpen ||
                (desk.cipherSheet != null && desk.cipherSheet.Held) || desk.notebook)
                return null;

            return desk;
        }
        private AssetBundle bundle;
        private Shader dwsShader;
        private Texture m4GlyphMask;
        private readonly Dictionary<Material, Material> runtimeMaterials = new Dictionary<Material, Material>();
        private Transform room;
        private bool rebuildDesk;
        private EnigmaM4Controller machine;
        private SteckerbrettPatchManager patch;
        private SteckerbrettInteraction interaction;
        private Collider[] controls;
        private readonly Dictionary<NavalRotorType, GameObject> drums = new Dictionary<NavalRotorType, GameObject>();
        private readonly Dictionary<NavalReflectorType, GameObject> reflectors = new Dictionary<NavalReflectorType, GameObject>();
        private EnigmaKey key;
        private EnigmaState cipher;
        private DailyKey scheduledKey;
        private EnigmaKey printedKey;
        private DateTime scheduledDate;
        private float nextInstallAttempt;
        private char pressedKey;
        private float releaseAt, lampOffAt;
        private EnigmaDeskMarkings markings;
        private readonly RadioNavigationBridge radioNav = new RadioNavigationBridge();
        private bool spindleHandled;
        private DateTime setupDay;
        private bool installationFailed,loggedSheetError;
        private int selectedRotor = -1;
        private readonly DeskWorkflow deskWork = new DeskWorkflow();
        private DeskRadiogram deskMessage => deskWork.Current;
        private bool trafficPinned, notebook;
        private CipherSheet3D cipherSheet;
        private ManualReception reception;
        private string announcedRadioId;
        private GameInput blockedInput;
        private FreeFlyCameraController deskPointer;
        private SavesManager saves;
        private bool keyboardAtMachine;
        private int notebookPage, archiveGroup;
        private List<DecryptionState> notebookRows = new List<DecryptionState>();
        public bool EnsureDeskLidOpen()
        {
            return machine != null && CaseReady &&
                (IsOpen(machine.lidPivot) || machine.TrySetLidOpen(1f, true));
        }
        public string DeskStage => deskMessage==null?"idle":deskMessage.Filed?"filed":deskMessage.Completed?"decoded":
            !deskMessage.Copy.Accepted?"receive":!deskWork.MachineWork?"setup":deskMessage.Failed?"error":
            deskMessage.IndicatorReady?"body":"indicator";
        public string DeskWireForReceiver => deskMessage==null?null:deskMessage.Wire;
        public string DeskPaper => deskMessage==null?null:deskMessage.Copy.Text;
        public string DeskGround => deskMessage==null||deskMessage.Indicator==null?null:deskMessage.Indicator.Ground;
        public string DeskKeyLamps => deskMessage==null?null:deskMessage.IndicatorLamps;
        public string DeskTable => deskMessage==null||deskMessage.Indicator==null?null:deskMessage.Indicator.LookupCard;
        public string DeskDecoded => deskMessage==null?null:deskMessage.Transcript;
        public int DeskNotebookCount => notebookRows.Count;

        private bool TrainingOffered => machine != null && scheduledKey != null && cipherSheet != null &&
            SeatedAtEnigma() && CanChangeTraffic() && !(deskMessage != null && deskMessage.Training && !deskMessage.Filed);

        public bool StartTrainingRadiogram()
        {
            if (!TrainingOffered || keyBookOpen || !ResolveRadioPad()) return false;
            var practice = deskWork.Training;
            if (practice != null)
            {
                if (practice != deskMessage) SelectRadiogram(practice);
                return true;
            }
            return OfferTraining("FUNKSCHULE:"+Guid.NewGuid().ToString("N"),scheduledDate);
        }

        private bool OfferTraining(string id, DateTime day)
        {
            var daily=DailyKey.ForDate(day.Year,day.Month,day.Day);
            var trainingKey=daily.ToEnigmaKey();
            const string plain="FUNKTEST";
            string windows=DailyKey.PositionsForMessage("FUNKSCHULE",trainingKey.RotorCount);
            string cipher=EnigmaCipherEngine.Process(plain,EnigmaCipherEngine.CreateState(trainingKey,windows));
            if (!OfferRadiogram(id,cipher,plain,plain,trainingKey,windows,daily.WindowPositions,day)) return false;
            if (!deskWork.IsCurrent(id) && deskWork.TryGet(id, out var job)) SelectRadiogram(job);
            return true;
        }

        private void StepNativeCw()
        {
            var job=deskMessage;
            if(job==null||job.Copy.Accepted||reception==null||!ResolveRadioPad()) return;
            // Also for a take already heard: the pad heads its pages with the wave, and after a
            // load it is a new pad.
            radioNav.Tune(global::EnigmaMod.Patches.NativeRadioArrivalPatch.WaveAt(job.ReceivedAt, job.Net));
            if(reception.Heard) return;
            if(announcedRadioId!=job.Id)
            {
                if (!radioNav.OfferTraffic(job.Id, DeskWorkflow.RadioPattern(reception.NextTake), job.Training)) return;
                announcedRadioId=job.Id;
            }
            var received=radioNav.ReadTraffic(job.Id);
            retryReception = radioNav.Retry;
            if (received == null) return;
            if (received.Length != 2 || !reception.Receive(received[0],received[1]))
            {
                retryReception = true;
                return;
            }
            retryReception = false;
            receptionNote = null;
            radioNav.ClearTraffic();
            announcedRadioId = null;
            deskWork.Mark="CW";
        }

        public bool FileRadiogram()
        {
            if (!DeskWorkflow.CanFile(deskMessage, deskWork.TransferDone, deskWork.PlainLine))
            {
                if (deskMessage != null && deskMessage.Completed && !deskMessage.Filed)
                    deskWork.Mark = "Klartext prüfen";
                FunkraumAudio.PlayReject(machine);
                return false;
            }
            DecryptionRegistry.CompleteAtDesk(deskMessage,DeskDate(deskMessage));
            notebookRows=DecryptionRegistry.DeskNotebook();
            deskMessage.Filed=notebookRows.Exists(s=>s.MessageId==deskMessage.Id);
            if(deskMessage.Filed)
            {
                deskWork.RemoveFiled();
                keyboardAtMachine=false;SetDeskPointer(false);
                FunkraumAudio.PlayConfirm(machine);
                string dispatch=Transmission.Dispatch(deskMessage.Id),part=PartOfDispatch();
                global::EnigmaMod.Patches.PatchHelper.ShowNotification(part.Length==0||DecryptionRegistry.IsDecrypted(dispatch)
                    ? Localization.GetDecryptionCompleteMessage()
                    : Tr("Расшифрована часть ","Entschlüsselt: Teil ","Decoded: part ")+part);
            }
            else
            {
                FunkraumAudio.PlayReject(machine);
            }
            notebookPage=0;
            return deskMessage.Filed;
        }

        private int workLeaf;
        private void ToggleNotebook()
        {
            notebook=!notebook;
            FunkraumAudio.PlayPaper(machine);
            if(!notebook){deskWork.FormLeaf=workLeaf;return;}
            workLeaf=deskWork.FormLeaf;
            notebookRows=DecryptionRegistry.DeskNotebook();notebookPage=archiveGroup=deskWork.FormLeaf=0;
        }

        // The finished form goes into the log; at any other time the log is there to be read.
        private bool FormFinished => !notebook && deskWork.ReadyToFile;

        private void UseFolder()
        {
            if(!FormFinished){ToggleNotebook();return;}
            if(deskWork.CheckHandwriting())FileRadiogram();
            else FunkraumAudio.PlayReject(machine);
        }

        // The journal opens an actual received message. No automatic completion or input injection.
        internal static bool OfferRadiogram(Transmission dispatch)
        {
            for(var t=dispatch;t!=null;t=t.Next)
            {
                var saved=DecryptionRegistry.GetState(t.Id);
                if(saved!=null&&saved.IsDecrypted)continue; // This part is in the log already.
                if(!OfferRadiogram(t.Id,t.Ciphertext,t.Raw,t.Text,t.Key,t.Positions,t.Ground,t.Sent,t.Net,t.Indicator,dispatch.Sent))return false;
            }
            return true;
        }

        internal static bool OfferRadiogram(string id,string cipherText,string rawText,string normalized,
            EnigmaKey messageKey,string positions,string ground,DateTime keyDate,Network net=Network.Legacy,NavalIndicator issued=null,
            DateTime dispatched=default(DateTime))
        {
            var owner=instance;
            if(owner==null||owner.machine==null||string.IsNullOrEmpty(id)||messageKey==null||
                owner.cipherSheet==null||!owner.ResolveRadioPad())return false;
            if(owner.deskWork.Contains(id))return true; // Radio and journal may both offer the same message.
            var job=DeskRadiogram.Create(id,cipherText,rawText,normalized,messageKey,positions,ground,net,issued);
            if(job==null)return false;
            // That traffic's dated key, not the date the journal happens to be opened.
            job.ReceivedAt=keyDate;
            job.DispatchedAt=dispatched;
            owner.deskWork.Enqueue(job);
            if (owner.deskMessage == null) owner.SelectNextRadiogram();
            return true;
        }

        internal static bool IsCurrentDeskMessage(string id) =>
            instance!=null && instance.deskWork.HasOpenRadiogram && Transmission.Dispatch(instance.deskMessage.Id)==id;

        private void SelectNextRadiogram()
        {
            if (deskWork.Count == 0 || keyBookOpen || (cipherSheet != null && cipherSheet.Held)) return;
            var newest = deskWork.Latest;
            // A time skip can deliver months of reports together. Prepare audio only for the
            // last one, and never replace a manual choice, an exercise or a reception in progress.
            if (newest == deskMessage || global::EnigmaMod.Patches.NativeRadioArrivalPatch.HasPending) return;
            if (deskMessage != null && !deskMessage.Filed &&
                (trafficPinned || deskMessage.Training || retryReception || !CanChangeTraffic() ||
                 PadInHands() || radioNav.ReadingBook)) return;
            trafficPinned = false;
            SelectRadiogram(newest);
        }

        private bool CanChangeTraffic()
        {
            if (patch == null || patch.IsHoldingPlug) return false;
            if (deskMessage == null || deskMessage.Filed) return true;
            return reception != null && !reception.Started && !radioNav.Writing;
        }

        /// <summary>One sheet back or on: the leaves of this paper first, then the next entry of the
        /// log or the next radiogram waiting. Without <paramref name="turn"/> only tells whether there is one.</summary>
        private bool TurnPaper(int step,bool turn)
        {
            int leaf=deskWork.FormLeaf+step;
            if(leaf>=0&&leaf<=LastLeaf)
            {
                if(turn){deskWork.FormLeaf=leaf;archiveGroup=0;}
                return true;
            }
            if(notebook)
            {
                int page=notebookPage+step;
                if(page<0||page>=notebookRows.Count)return false;
                if(!turn)return true;
                notebookPage=page;archiveGroup=0;
                deskWork.FormLeaf=step<0?LastLeaf:0;
                return true;
            }
            int index=deskWork.Index+step;
            if(index<0||index>=deskWork.Count||!SeatedAtEnigma()||!CanChangeTraffic())return false;
            if(!turn)return true;
            // Back at the newest one the desk follows new traffic again.
            trafficPinned=deskWork.At(index)!=deskWork.Latest;
            SelectRadiogram(deskWork.At(index));
            return true;
        }

        private int LastLeaf => Math.Max(0,(VisibleWireLength()-1)/DeskWorkflow.LettersPerForm);

        private void SelectRadiogram(DeskRadiogram job)
        {
            if (announcedRadioId != null) radioNav.ClearTraffic();
            announcedRadioId=null;
            reception=new ManualReception(job);
            keySheet.Net=job.Net==Network.Legacy ? Network.Legacy :
                global::EnigmaMod.Patches.NativeRadioArrivalPatch.CurrentNetwork;
            receptionNote=null;
            retryReception = padCopySkipped = false;
            keySheet.Confirmed=false;
            StopReplay();
            keyBookOpen=false;
            deskWork.Select(job);
            keyboardAtMachine=false;SetDeskPointer(false);
            notebook=false;
            // A different dated key can require the other machine. Run the existing installer before decoding.
            nextInstallAttempt=0f;
        }


        internal static string DeskHeader(string id)
        {
            var owner=instance;
            if(owner==null || !owner.deskWork.TryGet(id,out var job) || job.Indicator==null) return "";
            return Groups(job.Indicator.Header);
        }

        private bool SeatedAtEnigma()
        {
            var main=MainCamera.Instance;
            if(main==null||main.CurrentMode!=UBOAT.Game.Scene.CameraMode.Generic||room==null)return false;
            return radioNav.IsSeatInEnigmaView(deskStool);
        }

        private Camera OperatingCamera()
        {
            if (machine == null || !machine.gameObject.activeInHierarchy) return null;
            var main = MainCamera.Instance;
            var camera = main != null && main.InteriorCamera != null ? main.InteriorCamera.Camera : null;
            return camera != null && camera.isActiveAndEnabled &&
                (camera.cullingMask & (1 << machine.gameObject.layer)) != 0 &&
                (camera.transform.position - machine.transform.position).sqrMagnitude <= OperatingDistance * OperatingDistance
                ? camera : null;
        }

        private bool ResolveRadioPad()
        {
            bool rebound;
            if(!radioNav.ResolvePad(room,out rebound))return false;
            // A notepad rebuilt by RadioNavigation starts with an empty feed:
            // the radiogram must be offered to it again.
            if(rebound)announcedRadioId=null;
            return true;
        }

        private bool PadInHands() => ResolveRadioPad()&&radioNav.PadInHands(room);
        private string DeskDate(DeskRadiogram job) => job.ReceivedAt.ToString("dd.MM.yy");
        private void UpdateCasePose()
        {
            if (machine == null)
            {
                RestoreWallPanel();
                radioNav.ReleaseDesk();
                return;
            }
            if (caseRequested && !CaseReady)
            {
                caseTravel = Mathf.MoveTowards(caseTravel, 1f, Time.unscaledDeltaTime / .65f);
                ApplyCasePose();
            }
            UpdateCameraFocus();
        }

        private static readonly Vector3 WorkEye = new Vector3(0f, .550f, .038f);
        private static readonly Quaternion WorkAngle = Quaternion.Euler(80f, 180f, 0f);
        private Vector3 deskEye = WorkEye;
        private Quaternion deskAngle = WorkAngle;

        private void UpdateCameraFocus()
        {
            if (caseFocus == null || room == null || machine == null) return;
            Vector3 desired;
            bool bayOpen = IsOpen(machine.rotorCoverPivot) || machine.IsSpindleRaised;
            int mode = BoardOpen || (patch != null && patch.IsHoldingPlug) ? 3
                : bayOpen && BoxOpen ? 5
                : bayOpen ? 2
                : BoxOpen ? 4 : 1;
            switch (mode)
            {
                case 2: desired = new Vector3(.025f, .148f, -.062f); break; // Rotor bay + spindle
                case 3: desired = new Vector3(0f, .052f, .138f); break;     // Steckerbrett front face
                case 4: desired = new Vector3(.095f, .112f, -.018f); break; // Walzenkasten + machine
                case 5: desired = new Vector3(.078f, .135f, -.052f); break; // Rotor bay + Walzenkasten together
                default: desired = new Vector3(0f, .108f, -.018f); break;   // Keyboard + lampboard + windows
            }
            float blend = 1f - Mathf.Exp(-Time.unscaledDeltaTime * 9f);
            focusOffset = Vector3.Lerp(focusOffset, desired, blend);
            caseFocus.position = room.TransformPoint(caseWorkPosition + caseWorkRotation * focusOffset);
            if (!SeatedAtEnigma())
            {
                RestoreWallPanel();
                radioNav.ReleaseDesk();
                return;
            }

            HideWallPanel();
            // Eye and sight line are relative to the case, independent of hull heading.
            Vector3 eye = WorkEye;
            Quaternion facing = WorkAngle;
            if (mode == 3)
            {
                eye = new Vector3(0f,.265f,.52f);
                facing = Quaternion.LookRotation(desired - eye);
            }
            else if (mode == 2 || mode == 4 || mode == 5)
            {
                // Keep the horizon parallel to the rows of keys when leaning sideways.
                eye = mode == 2 ? new Vector3(.025f,.47f,.016f)
                    : mode == 5 ? new Vector3(.090f,.535f,.032f)
                    : new Vector3(.135f,.55f,.075f);
                facing = Quaternion.LookRotation(new Vector3(0f, desired.y - eye.y, desired.z - eye.z));
            }
            deskEye = Vector3.Lerp(deskEye, eye, blend);
            deskAngle = Quaternion.Slerp(deskAngle, facing, blend);
            Quaternion view = room.rotation * caseWorkRotation * deskAngle;
            Vector3 origin = room.TransformPoint(caseWorkPosition + caseWorkRotation * deskEye);
            radioNav.FollowDesk(origin - view * Vector3.forward * .075f, view,
                Mathf.SmoothStep(0f, 1f, caseTravel));
        }

        private void ApplyCasePose()
        {
            if(machine==null)return;
            // Rotate the closed case on the shelf first; pull it along the shelf only after it faces the player.
            float turn=Mathf.SmoothStep(0f,1f,Mathf.Clamp01(caseTravel/.46f));
            float pull=Mathf.SmoothStep(0f,1f,Mathf.Clamp01((caseTravel-.46f)/.54f));
            machine.transform.localRotation=Quaternion.Slerp(caseParkedRotation,caseWorkRotation,turn);
            machine.transform.localPosition=Vector3.Lerp(caseParkedPosition,caseWorkPosition,pull);
            if (serviceBox != null) PlaceDeskTools();
            if(caseFocus!=null)caseFocus.position=room.TransformPoint(caseWorkPosition+caseWorkRotation*focusOffset);
        }

        private void ResetCaseForLoad()
        {
            RestoreWallPanel();
            caseRequested=false;caseTravel=0f;
            radioNav.ReleaseDesk();
            if(machine==null||room==null)return;
            if(patch!=null)patch.CancelPatch();
            machine.ResetCase();
            pressedKey = '\0';
            releaseAt = lampOffAt = 0f;
            LastOutput = null;
            if (markings != null) markings.SetLit('\0');
            if (powerLead != null) powerLead.enabled = false;
            SnapWheelBoxClosed();
            if (interaction != null) interaction.ResetDoorAnimation();
            ApplyCasePose();
        }

        private void LateUpdate()
        {
            if (saves != null && saves.IsLoading) { HidePointerHint(); return; }
            UpdateCasePose();
            StepDeskControlAnimations();
            var camera=OperatingCamera();
            FollowWheel(camera);
            if(portfolio!=null)portfolio.Step(camera,keyBookOpen);
            UpdateTableOverlays();
            if(cipherSheet!=null)
            {
                WriteMargin();
                cipherSheet.Step(camera,!guideHidden,CardFace);
            }
            UpdateGuide();
            if(markings!=null&&machine!=null)
                markings.Step(machine.LidAccessible,deskMessage!=null&&!deskMessage.Filed?deskMessage.Key:printedKey,RotorOrder);
            if(camera==null || cipherSheet==null){notebook=false;return;}
            if(notebook)
            {
                if(notebookRows.Count==0){WriteFormLeaf("","","","","","",0,0,0);return;}
                var row=notebookRows[notebookPage];
                string wire=Radiotelegraph.Flatten(row.DeskCopy)??"";
                WriteFormLeaf(wire,row.DeskInk??Radiotelegraph.Flatten(row.Plaintext)??"",row.Plaintext??"",
                    row.DeskDate??"",row.DeskKey??"",
                    FormMark("Abgelegt"),wire.Length==row.TotalChars+16?2:0,wire.Length,row.TotalChars,
                    row.SentTicks>0?new DateTime(row.SentTicks).ToString("HHmm",System.Globalization.CultureInfo.InvariantCulture):"");
                return;
            }
            var job=deskMessage;
            string date=job==null?"":DeskDate(job);
            // The message key is pencilled lamp by lamp while the pairs are typed
            // ("UP_" after two of three), so nothing has to be noted from memory.
            string reference=job!=null&&deskWork.TransferDone&&deskWork.MachineWork&&job.Indicator!=null
                ? (job.IndicatorLamps.Length==0&&!job.IndicatorReady ? Tr("Нач. окна ", "Grundst. ", "Ground ") + job.Indicator.Ground
                    : job.IndicatorLamps.PadRight(job.PairCount, '_')) : "";
            // No player-facing text comes from the hidden plaintext or a future lamp.
            string note=FormMark(deskWork.Mark);
            string warning=SheetWarning(job);
            if(job!=null&&deskWork.MachineWork&&job.Indicator!=null&&!job.IndicatorReady&&!job.Failed)
                note=portfolio==null?job.Indicator.LookupCard:Tr("Пары по таблице", "Tauschtafel", "Pairs table");
            if(job!=null&&deskWork.TransferDone&&!deskWork.MachineWork&&!job.Completed)
            {
                reference=Localization.GetRotorsLabel()+" "+job.Key.WalzenlageText();
                note=!keySheet.Confirmed ? Tr("Лист ключа на ","Schlüsselblatt ","Key sheet ")+job.KeyDay.ToString("dd.MM.yy") :
                    warning.Length>0 ? warning : SetupProblem(job).Replace("→", "->");
                if (note.Length == 0) note=job.Indicator != null && Positions != job.Indicator.Ground
                    ? Localization.GetPositionsLabel() + " " + Positions + " -> " + job.Indicator.Ground
                    : Tr("Готово", "Bereit", "Ready");
            }
            if(warning.Length>0) note=warning;
            else if(job!=null&&job.Failed)note=job.ResumeWindows!=null
                ? Tr("Ошибка ", "Fehler ", "Error ") + job.FailedAt +
                    (job.WrongLampOnSheet
                        ? Tr(": стереть, окна ", ": streichen, Fenster ", ": erase, windows ")
                        : Tr(": окна ", ": Fenster ", ": windows ")) + job.ResumeWindows
                : Tr("Проверить окна", "Einstellung prüfen", "Check windows");
            else if(job!=null&&job.Completed&&!job.Filed&&deskWork.PlainLength<job.Count)
                note=Tr("Записать буквы ламп", "Lampen abschreiben", "Copy lamp letters");
            int wrongBodyIndex = job!=null&&job.Failed&&job.WrongLampOnSheet&&job.IndicatorReady&&job.Count>0 ? job.Count-1 : -1;
            bool wrongKeyLamp = job!=null&&job.Failed&&job.WrongLampOnSheet&&!job.IndicatorReady;
            WriteFormLeaf(deskWork.CipherLine,deskWork.PlainLine,
                job!=null&&(job.Completed||job.Filed)?(job.FormattedPlaintext??deskWork.PlainLine):"",
                date,reference,note,job!=null&&job.Indicator!=null?2:0,
                job!=null?job.Copy.Length:0,job!=null?job.Ciphertext.Length:0,job!=null?job.ReceivedAt.ToString("HHmm",System.Globalization.CultureInfo.InvariantCulture):"",
                wrongBodyIndex,wrongKeyLamp,job!=null?job.Notes:null,
                PenOnCopy?DeskWorkflow.PaperCell(job,reception.Index):-1,deskWork.NextLampCell);
        }

        // The copy is on paper and waits to be put into letters.
        private bool PenOnCopy => deskMessage != null && !deskWork.TransferDone && reception != null && reception.Heard;
        // The card lies beside the form whenever the form itself takes marks or letters.
        private string CardFace => cipherSheet == null || !cipherSheet.Held || notebook || deskMessage == null ||
            deskMessage.Filed || deskMessage.Failed || !SeatedAtEnigma() ? null :
            !PenOnCopy ? (deskWork.NextLampCell >= 0 ? CipherSheet3D.Letters : null) :
            CrewCopies ? null : reception.Translating ? CipherSheet3D.CopyLetters : CipherSheet3D.CopyMarks;

        private bool restartAsked;
        private bool RestartOffered => !notebook && deskWork.MachineWork && deskMessage != null && deskMessage.Failed && SeatedAtEnigma();
        private bool LevelOffered => !notebook && !deskWork.TransferDone && SeatedAtEnigma();

        // What can be done with this form is written on the form.
        private void WriteMargin()
        {
            if (!cipherSheet.Held || !RestartOffered) restartAsked = false;
            cipherSheet.Actions[0] = !cipherSheet.Held || notebook ? "" :
                RestartOffered ? (restartAsked ? Tr("Стереть запись? Да", "Alles streichen? Ja", "Erase it all? Yes")
                    : Tr("Начать заново", "Von vorn beginnen", "Start again")) :
                TrainingOffered ? Tr("Учебная радиограмма", "Übungsspruch", "Training message") : "";
            cipherSheet.Actions[1] = cipherSheet.Held && LevelOffered
                ? Tr("Приём: ", "Aufnahme: ", "Copying: ") + LevelName(Level) : "";
            cipherSheet.CanTurnBack = cipherSheet.Held && TurnPaper(-1, false);
            cipherSheet.CanTurnOn = cipherSheet.Held && TurnPaper(1, false);
            cipherSheet.Folder = FormFinished ? Tr("Подшить бланк", "Blatt abheften", "File the form") :
                notebook ? Tr("Закрыть архив", "Archiv schließen", "Close the archive") : Tr("Архив", "Archiv", "Archive");
        }

        private static string FormMark(string mark)
        {
            switch (mark)
            {
                case "Funkgruppen": return Tr("Впишите группы", "Funkgruppen", "Copy the groups");
                case "Funkgruppen pruefen": return Tr("Проверьте группы", "Funkgruppen prüfen", "Check groups");
                case "Klartext prüfen":
                case "Klartext pruefen": return Tr("Проверьте текст", "Klartext prüfen", "Check text");
                case "Kenngruppen pruefen": return Tr("Проверьте индикатор", "Kenngruppen prüfen", "Check indicator");
                case "Walzen einstellen": return Tr("Настройте роторы", mark, "Set rotors");
                case "Uebertragen": return Tr("Перенесено", "Übertragen", "Transferred");
                case "Abgelegt": return Tr("В архиве", mark, "Filed");
                default: return mark;
            }
        }

        private int VisibleWireLength()
        {
            // Blank squares after a short last group take room on the paper as well.
            if(notebook)
            {
                if(notebookRows.Count==0)return 0;
                var row=notebookRows[notebookPage];
                int wire=(Radiotelegraph.Flatten(row.DeskCopy)??"").Length;
                return wire==row.TotalChars+16?wire+(4-row.TotalChars%4)%4:wire;
            }
            return deskMessage!=null?deskMessage.Copy.Length+DeskWorkflow.PaperPad(deskMessage):0;
        }

        private static string Cut(string text,int offset,int span)
        {
            return offset>=text.Length||span<=0?"":text.Substring(offset,Math.Min(span,text.Length-offset));
        }

        private void WriteFormLeaf(string coded,string ink,string clear,string date,string key,string note,int initialRows,int expected,int bodyLetters,string wireTime="",int wrongBodyIndex=-1,bool wrongKeyLamp=false,
            IndicatorNotes notes=null,int cipherCursor=-1,int plainCursor=-1)
        {
            // A short final body group must not borrow letters from the repeated
            // closing indicator. These are graph-paper spacer cells, not wire data.
            int bodyEnd=initialRows*4+bodyLetters;
            int spacer=initialRows>0?(4-bodyLetters%4)%4:0;
            if(spacer>0 && coded.Length>bodyEnd)
                coded=coded.Insert(bodyEnd,new string(' ',spacer));
            expected+=spacer;
            int leaves=Math.Max(1,(expected+DeskWorkflow.LettersPerForm-1)/DeskWorkflow.LettersPerForm);
            int index=Mathf.Clamp(deskWork.FormLeaf,0,leaves-1);
            int offset=index*DeskWorkflow.LettersPerForm;
            int rows=index==0?initialRows:0;
            int outAt=Math.Max(0,offset-initialRows*4);
            int outSize=DeskWorkflow.LettersPerForm-rows*4;
            if(leaves>1)
                note=Tr("Лист ","Blatt ","Leaf ")+(index+1)+"/"+leaves+"   "+note;
            int clearOffset=index==0?0:index*40-initialRows;
            cipherCursor=cipherCursor>=offset&&cipherCursor<offset+DeskWorkflow.LettersPerForm?cipherCursor-offset:-1;
            plainCursor=plainCursor>=outAt&&plainCursor<outAt+outSize?plainCursor-outAt:-1;
            int leafWrongRaw = wrongBodyIndex>=outAt&&wrongBodyIndex<outAt+outSize ? wrongBodyIndex-outAt : -1;
            bool leafWrongKey = wrongKeyLamp && index==0;
            cipherSheet.Write(Cut(coded,offset,DeskWorkflow.LettersPerForm),Cut(ink,outAt,outSize),
                clear,date,key,note,rows,expected,offset/4,initialRows>0?(bodyEnd+spacer)/4:-1,wireTime,clearOffset,leafWrongRaw,leafWrongKey,
                notes==null||!notes.HasTable?"":notes.KeyLine,notes==null||!notes.HasTable?"":notes.ProcedureLine,cipherCursor,plainCursor);
        }

        private static IEnumerable<char> PaperLetters()
        {
            // Preserve the order of rapid keystrokes in the same frame. Fall back to
            // physical A-Z keys on a non-Latin layout. A key combination is not writing.
            if (Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl)) yield break;
            bool found = false;
            foreach (char ch in Input.inputString)
            {
                char upper = char.ToUpperInvariant(ch);
                if (upper < 'A' || upper > 'Z') continue;
                found = true;
                yield return upper;
            }
            if (found) yield break;
            for(int i=0;i<26;i++)
                if(Input.GetKeyDown((KeyCode)((int)KeyCode.A+i)))yield return (char)('A'+i);
        }

        private void JumpToFailedLeaf()
        {
            if (deskMessage == null || !deskMessage.Failed || !deskWork.MachineWork || !deskMessage.WrongLampOnSheet) return;
            if (!deskMessage.IndicatorReady)
            {
                deskWork.FormLeaf = 0;
                return;
            }
            if (deskMessage.Count > 0)
            {
                int offset = deskMessage.Indicator != null ? DeskWorkflow.IndicatorLetters : 0;
                deskWork.FormLeaf = (deskMessage.Count - 1 + offset) / DeskWorkflow.LettersPerForm;
            }
        }

        private void EditCipherSheet(Camera camera)
        {
            if (deskMessage == null || deskMessage.Filed) return;
            char pick = '\0';
            int cell = -1;
            Vector3 pen = DeskPointerPosition;
            if (camera != null && camera.pixelRect.Contains(pen) && BlockingGraphic(pen) == null)
            {
                Ray ray = camera.ScreenPointToRay(pen);
                char offered = cipherSheet.PointCard(ray);
                if (Input.GetMouseButtonDown(0))
                {
                    pick = offered;
                    cell = cipherSheet.PointCipherCell(ray);
                }
            }
            if (!deskWork.TransferDone)
            {
                if (PenOnCopy) EditReception(true, pick, cell);
                return;
            }
            if (deskMessage.Failed)
            {
                bool clickErase = false;
                if (deskMessage.WrongLampOnSheet && camera != null)
                {
                    Vector3 screen = DeskPointerPosition;
                    if (camera.pixelRect.Contains(screen) && BlockingGraphic(screen) == null &&
                        cipherSheet.HitWrongLetter(camera.ScreenPointToRay(screen), 1.5f))
                    {
                        SetPointerHint(Tr("Неверная буква · ЛКМ — стереть",
                            "Falscher Buchstabe · LMT — streichen",
                            "Wrong letter · LMB — erase"), screen);
                        if (Input.GetMouseButtonDown(0)) clickErase = true;
                    }
                }
                bool keyErase = Input.GetKeyDown(KeyCode.Backspace);
                if (clickErase || keyErase)
                {
                    if (deskWork.EraseWrongLamp(Positions, out bool resumed))
                    {
                        FunkraumAudio.PlayPencil(machine);
                        if (resumed) FunkraumAudio.PlayConfirm(machine);
                    }
                    else
                    {
                        FunkraumAudio.PlayReject(machine);
                    }
                }
                return;
            }
            bool tried = false, wrote = false;
            if (Input.GetKeyDown(KeyCode.Backspace) || pick == '\b') { tried = true; wrote |= deskWork.Backspace(); }
            foreach (char letter in PaperLetters()) { tried = true; wrote |= deskWork.Type(letter); }
            if (pick >= 'A' && pick <= 'Z') { tried = true; wrote |= deskWork.Type(pick); }
            if (wrote) FunkraumAudio.PlayPencil(machine);
            else if (tried) FunkraumAudio.PlayReject(machine);
            if (pick == '\r' && !deskWork.CheckHandwriting()) FunkraumAudio.PlayReject(machine);
        }

        private static string Groups(string text)
        {
            var s = new System.Text.StringBuilder();
            for (int i = 0; i < text.Length; i++)
            {
                if (i != 0 && i % 4 == 0) s.Append(' ');
                s.Append(text[i]);
            }
            return s.ToString();
        }

        private readonly DeskSetup setup = new DeskSetup();

        private bool KeyMatches(EnigmaKey requested) => setup.Check(key, requested);

        internal static bool SameAssembly(EnigmaKey key, EnigmaKey requested) =>
            new DeskSetup().Check(key, requested);

        private bool CanType => machine != null && cipher != null && SeatedAtEnigma() && CaseReady &&
            machine.LidAccessible && machine.CoverClosed && !machine.IsSpindleRaised &&
            machine.DeckSeated && machine.DeckLocked && !patch.IsHoldingPlug && interaction.DoorClosed;

        private bool TryBeginDeskRadiogram()
        {
            var job = deskMessage;
            if (job == null || !job.Copy.Accepted || !deskWork.TransferDone || job.Completed || !CanType)
                return false;
            // A keypress never installs or swaps a rotor. Compare the actual assembly with the key slip.
            if (!spindleHandled || !keySheet.Confirmed || (CorrectKeyDate(job) && !KeyMatches(job.Key)))
                return false; // The guide and the form show the live mismatch, even after another adjustment.
            if(deskWork.MachineWork && !job.Failed) return true;
            deskWork.StartMachineWork();
            keyboardAtMachine = true;
            FunkraumAudio.PlayConfirm(machine);
            return true;
        }
        public string Positions => cipher == null ? string.Empty : cipher.GetPositions();
        public string Plugboard => patch == null ? string.Empty : patch.GetCommittedPatchPairs();
        public string RotorOrder => key == null ? string.Empty : key.WalzenlageText();
        public string MachineModel => machine == null ? string.Empty : machine.IsFourRotor ? "M4" : "M3";
        public string LastOutput { get; private set; }

        public static void Install()
        {
            if (instance != null) return;
            var stale = GameObject.Find(InstallerName);
            if (stale != null)
            {
                Debug.LogWarning("[EnigmaMod] Replacing stale Funkraum installer from previous assembly load.");
                DestroyImmediate(stale);
            }
            var runner = new GameObject(InstallerName);
            DontDestroyOnLoad(runner);
            instance = runner.AddComponent<FunkraumEnigma>();
            instance.saves = ScriptableObjectSingleton.LoadSingleton<SavesManager>();
            if (instance.saves != null)
            {
                instance.saves.LoadingInitialization += instance.ResetDeskForLoad;
                instance.saves.Loaded += instance.LoadDraft;
                instance.saves.SavingStarted += instance.CaptureDraft;
                instance.saves.Saved += instance.SaveDraft;
            }
            Debug.Log("[EnigmaMod] Funkraum installer active");
        }

        private void CapturePaperKeys(bool active)
        {
            if(!active)
            {
                if(blockedInput!=null)blockedInput.RemoveBlockade(this);
                blockedInput=null;
                return;
            }
            if(blockedInput==null && InjectionFramework.Instance!=null)
            {
                blockedInput=InjectionFramework.Instance.GetInstance<GameInput>();
                if(blockedInput!=null)blockedInput.AddBlockade(this);
            }
        }

        private void ResetDeskForLoad()
        {
            ResetMorseKey();
            pendingDraft = null;
            toSave = null;
            slotsBeforeSave = null;
            global::EnigmaMod.Patches.NativeRadioArrivalPatch.Bind(null);
            global::EnigmaMod.Patches.JournalMessageUIPatch.ClearActiveInstances();
            global::EnigmaMod.Patches.RadioStoryPatch.ClearActiveContexts();
            ResetManualDesk();
            ResetCaseForLoad();
            radioNav.ClearTraffic();
            radioNav.Forget();
            announcedRadioId=null;
            keyboardAtMachine=notebook=false;
            if(cipherSheet!=null)cipherSheet.Held=false;
            CapturePaperKeys(false);SetDeskPointer(false);
            deskWork.Clear();
            scheduledKey=null;printedKey=null;key=null;spindleHandled=false;setupDay=default(DateTime);
            // A save carries no machine state; only a desk draft (.cw) restores one. When UBOAT keeps the
            // interior scene across a load, the old machine survived with the previous session's rotor
            // windows, order and rings (AAG after reloading an AAA save). Rebuild the desk from scratch.
            rebuildDesk=true;
        }



        private void SetDeskPointer(bool active)
        {
            if(!active)
            {
                if(deskPointer!=null)deskPointer.StaticPerspective=false;
                deskPointer=null;
                return;
            }
            var main=MainCamera.Instance;
            if(deskPointer==null&&main!=null&&main.CurrentMode==UBOAT.Game.Scene.CameraMode.FreeFly&&
                main.FreeFlyController!=null&&!main.FreeFlyController.StaticPerspective)
            {
                deskPointer=main.FreeFlyController;
                deskPointer.StaticPerspective=true;
            }
        }

        private void LeaveDesk()
        {
            ResetMorseKey();
            if(cipherSheet!=null)cipherSheet.Held=false;
            notebook=false;
            keyboardAtMachine=false;
            CancelSelection();
            if(interaction!=null)interaction.ClearHover();
            if(patch!=null)patch.CancelPatch();
            CapturePaperKeys(false);
        }

        private void OnDisable()
        {
            CancelSelection();
            RestoreTableOverlays();
            RestoreWallPanel();
            radioNav.ReleaseDesk();
            HidePointerHint();
            if (guideCanvas != null) guideCanvas.enabled = false;
            StopReplay();
            keyBookOpen = showSession = showReception = false;
            CapturePaperKeys(false);
            SetDeskPointer(false);
        }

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

        private void RefreshInstallation()
        {
            if (InjectionFramework.Instance == null || (saves!=null && saves.IsLoading)) return;
            var proxy = InjectionFramework.Instance.GetInstance<IPlayerShipProxy>();
            var ship = proxy != null ? proxy.CurrentShip : InjectionFramework.Instance.GetInstance<PlayerShip>();
            global::EnigmaMod.Patches.NativeRadioArrivalPatch.Bind(ship);
            if (ship == null || ship.Interior == null)
            {
                if (machine != null) Destroy(machine.gameObject);
                machine = null;
                if(cipherSheet!=null)Destroy(cipherSheet.gameObject);
                DestroyPortfolio(); cipherSheet=null; radioNav.Forget(); announcedRadioId=null; notebook=false;
                ResetManualDesk();
                room = null;
                deskWork.Clear();
                installationFailed = false;
                return;
            }
            var radio = ship.GetEquipment<PlayerShipRadio>() ?? ship.Interior.GetComponentInChildren<PlayerShipRadio>(true);
            if (radio == null || !radio.gameObject.activeInHierarchy) return;
            var time = InjectionFramework.Instance.GetInstance<GameTime>();
            if (time == null) return;
            var date = time.CurrentDateTime.Date;
            if (scheduledKey == null || scheduledDate != date)
            {
                scheduledKey = DailyKey.ForDate(date.Year, date.Month, date.Day);
                scheduledDate = date;
                printedKey=scheduledKey.ToEnigmaKey();
            }
            // The desk carries the machine the day's key needs: the three-rotor M3 until Triton
            // (1 Feb 1942), the M4 from then on. A patrol that crosses the date swaps the machine.
            bool fourRotor=scheduledKey.ThinRotor!=null;
            if(deskMessage!=null && !deskMessage.Filed)
            {
                if(fourRotor) deskMessage.UseCompatibleM4();
                fourRotor=deskMessage.Key.IsFourRotor;
            }
            if (machine != null && machine.IsFourRotor != fourRotor)
            {
                Destroy(machine.gameObject);
                machine = null;
            }
            var radioMount = RadioDeskLayout.ResolveVisualRadio(radio.transform);
            if (radioMount == null) return;
            if (room != radioMount || rebuildDesk)
            {
                rebuildDesk = false;
                if (room != null)
                {
                    ResetManualDesk();
                    deskWork.Clear();
                }
                if (machine != null) Destroy(machine.gameObject);
                machine = null;
                if(cipherSheet!=null)Destroy(cipherSheet.gameObject);
                DestroyPortfolio(); cipherSheet=null;radioNav.Forget();announcedRadioId=null;notebook=false;
                room = radioMount;deskStool=null;
                installationFailed = false;
            }
            if (installationFailed) return;

            try
            {
                if (machine == null && !TryInstallOnDesk(room, fourRotor)) return;
                if(cipherSheet==null)
                {
                    try {cipherSheet=CipherSheet3D.Create(room,sheetRest,sheetRotation,machine.gameObject.layer,dwsShader,paperTint);}
                    catch(Exception sheetError)
                    {
                        if (!loggedSheetError) Debug.LogWarning("[EnigmaMod] Cipher form unavailable: "+sheetError);
                        loggedSheetError=true;
                    }
                }
                EnsurePortfolio();
                // Between two radiograms the desk already belongs to the next one, and an idle desk to the
                // running key day: a machine set for that day stays set.
                var next = deskMessage != null && !deskMessage.Filed ? deskMessage : deskWork.Latest;
                DateTime day = next != null ? next.KeyDay : NavalSchedule.Day(Network.Hydra, time.CurrentDateTime);
                if (key == null || setupDay != day)
                {
                    ReadMachineSettings();
                    setupDay = day;
                    keySheet.Date = scheduledDate;
                    keySheet.ShowCover();
                    keySheet.Confirmed = false;
                    spindleHandled = false;
                    deskWork.EndMachineWork();
                }
                if((deskMessage==null || deskMessage.Filed) && !keySheet.Confirmed && !keyBookOpen)
                    keySheet.Net=global::EnigmaMod.Patches.NativeRadioArrivalPatch.CurrentNetwork;
                if (!machine.gameObject.activeSelf) machine.gameObject.SetActive(true);
                if (saves == null || !saves.IsLoading) radioNav.ProbeAvailability(deskStool, room);
                if (cipherSheet!=null && ResolveRadioPad() && (saves == null || !saves.IsLoading))
                {
                    global::EnigmaMod.Patches.NativeRadioArrivalPatch.Pump(ship);
                    if (pendingDraft != null) ResumeDraft(ship);
                    if (global::EnigmaMod.Patches.NativeRadioArrivalPatch.HasPending) nextInstallAttempt = 0f;
                }
            }
            catch (Exception e)
            {
                if (machine != null) Destroy(machine.gameObject);
                machine = null;
                installationFailed = true;
                Debug.LogError("[EnigmaMod] Funkraum installation failed: " + e);
            }
        }

        private bool ResolveDeskLayout(Transform radio, out MeshRenderer renderer)
        {
            renderer = null;
            if (radio.parent == null) return false;
            var layout = RadioDeskLayout.For(radio);
            Transform stool;
            if (layout == null || !layout.TryFind(radio, out renderer, out stool)) return false;
            caseParkedPosition = layout.CaseParked;
            caseWorkPosition = layout.CaseWork;
            caseParkedRotation = layout.CaseParkedRotation;
            caseWorkRotation = layout.CaseWorkRotation;
            sheetRest = layout.SheetRest;
            sheetRotation = layout.SheetRotation;
            portfolioRest = layout.PortfolioRest;
            slot1Rest = layout.Slot1Rest;
            slot2Rest = layout.Slot2Rest;
            boxOffset = layout.BoxOffset;
            boxYaw = layout.BoxYaw;
            keySlip = layout.KeySlip;
            paperTint = layout.PaperTint;
            deskStool = stool;
            BindWallPanel(radio);
            return true;
        }

        private bool TryInstallOnDesk(Transform radio, bool fourRotor)
        {
            MeshRenderer deskRenderer;
            if (!ResolveDeskLayout(radio, out deskRenderer)) return false;
            RadioDeskLayout.For(radio).ClearTop(deskRenderer);
            dwsShader = deskRenderer.sharedMaterial != null ? deskRenderer.sharedMaterial.shader : null;
            if (dwsShader == null || dwsShader.name != "Standard (DWS)")
                dwsShader = Shader.Find("Standard (DWS)");
            if (dwsShader == null)
                throw new InvalidOperationException("UBOAT interior material shader is unavailable");
            if (bundle == null)
            {
                string path = ModPaths.ModelsFile(BundleName);
                bundle = AssetBundle.LoadFromFile(path);
                if (bundle == null) throw new IOException("Unable to load " + path);
            }

            string type = fourRotor ? "M4" : "M3";
            var model = Instantiate(Load("Enigma_" + type + "_Model"), radio, false);
            try
            {
                model.name = RadioNavigationBridge.MachineModelPrefix + type;
                model.hideFlags = HideFlags.DontSave;
                model.transform.localPosition = caseParkedPosition;
                model.transform.localRotation = caseParkedRotation;
                foreach (Transform node in model.GetComponentsInChildren<Transform>(true))
                    // Not the desk's "Static Interior": the game bakes that layer into the lamps' shadow
                    // maps once and never again, so the machine would lie for ever in the shadow of
                    // its own lid, closed as it was on that first frame.
                    node.gameObject.layer = LayerMask.NameToLayer("Interior");
                var coarseCollider = model.GetComponent<BoxCollider>();
                if (coarseCollider != null) coarseCollider.enabled = false;

                machine = model.AddComponent<EnigmaM4Controller>();
                // The built-in wheels and spare meshes use different print phases.
                // Use the same physical Installed mesh both before and after a swap.
                for (int i = 0; i < machine.rotors.Length; i++)
                    if (!InstallRotor(i, machine.installedRotorTypes[i]))
                        throw new InvalidOperationException("Missing " + type + " wheel geometry in slot " + i);
                if (radio.gameObject.scene.name.StartsWith("Type VII", StringComparison.Ordinal))
                    machine.LidOpenAngle = 83f;
                else if (radio.name == "Listening Room.")
                    machine.LidOpenAngle = 80f;
                patch = model.AddComponent<SteckerbrettPatchManager>();
                if (!patch.Initialize(Load("Enigma_M4_Stecker_Plug")))
                    throw new InvalidOperationException("Steckerbrett binding failed");
                interaction = model.AddComponent<SteckerbrettInteraction>();
                FunkraumAudio.Assign(machine, interaction);

                AddHandle("Enigma_Lid_Control", machine.lidPivot, model.transform.TransformPoint(0f, 0.134f, 0.150f),
                    new Vector3(0.12f, 0.035f, 0.025f));
                AddHandle("Enigma_Lid_Control", machine.lidPivot,
                    model.transform.TransformPoint(0f,.149f,.007f),new Vector3(.25f,.018f,.235f));
                AddHandle("Enigma_Spindle_Control", machine.rotorSpindlePivot,
                    machine.rotorSpindlePivot.TransformPoint(0.116f, 0.008f, 0f), new Vector3(0.021f, 0.019f, 0.025f));
                BindDeskControls(model);
                patch.CommittedPatchPairsChanged += ApplyPlugboard;
                key = null;
                cipher = null;
                selectedRotor = -1;
                pressedKey = '\0';
                LastOutput = null;
                machine.SetLidOpen(0);
                caseFocus=new GameObject(RadioNavigationBridge.SeatFocusName).transform;
                caseFocus.SetParent(model.transform,false);
                caseRequested=false;caseTravel=0f;
                ApplyCasePose();
                markings=EnigmaDeskMarkings.Attach(machine,dwsShader,keySlip,caseWorkRotation,m4GlyphMask);
                markings.LabelWheelBox(serviceBox,spareSlots,spares);
                if (machine.IsFourRotor != fourRotor)
                    throw new InvalidOperationException("Enigma " + type + " model has " + machine.rotors.Length + " rotors");
                Debug.Log("[EnigmaMod] Funkraum Enigma " + type + " installed on " + radio.gameObject.scene.name
                    + " desk at " + model.transform.localPosition.ToString("F4") + " layer=" + model.layer);
                return true;
            }
            catch
            {
                Destroy(model);
                machine = null;
                throw;
            }
        }

        private void ApplyInteriorMaterials(GameObject root)
        {
            foreach (Renderer renderer in root.GetComponentsInChildren<Renderer>(true))
            {
                Material[] materials = renderer.sharedMaterials;
                for (int i = 0; i < materials.Length; i++)
                {
                    Material source = materials[i];
                    if (source == null || source.shader == null) continue;
                    bool m4LampLegend = source.shader.name == "Enigma/RevI Lamp Glyph";
                    if (source.shader.name != "Standard" && !m4LampLegend) continue;
                    if (m4LampLegend && m4GlyphMask == null && source.HasProperty("_EmissionMap"))
                        m4GlyphMask = source.GetTexture("_EmissionMap");
                    // Glass (filter, spare bulbs) stays on Unity Standard in its forward transparent pass;
                    // the DWS interior shader has no transparent path and would draw it invisibly.
                    if (source.renderQueue >= 3000) continue;
                    if (!runtimeMaterials.TryGetValue(source, out Material material))
                    {
                        material = new Material(source);
                        int queue = source.renderQueue;
                        string renderType = source.GetTag("RenderType", false);
                        material.shader = dwsShader;
                        if (m4LampLegend)
                        {
                            // Render the same atlas with the interior shader and enable _EMISSION
                            // so EnigmaDeskMarkings can drive real incandescent lamp glow on M4.
                            material.mainTexture = source.mainTexture;
                            material.EnableKeyword("_EMISSION");
                            material.SetColor("_EmissionColor", Color.black);
                        }
                        else
                            material.shaderKeywords = source.shaderKeywords;
                        material.renderQueue = queue;
                        material.SetOverrideTag("RenderType", renderType);
                        // Keep the baked maps but avoid a wet-looking polished slab:
                        // Bakelite keys and the painted lamp panel must remain legible under the desk lamp.
                        if (source.name == "Enigma_M3_Mat" || source.name == "Enigma_M4_Mat")
                        {
                            if (material.HasProperty("_Glossiness")) material.SetFloat("_Glossiness", .32f);
                            if (material.HasProperty("_GlossMapScale")) material.SetFloat("_GlossMapScale", .38f);
                            if (material.HasProperty("_Smoothness")) material.SetFloat("_Smoothness", .32f);
                        }
                        runtimeMaterials.Add(source, material);
                    }
                    materials[i] = material;
                }
                renderer.sharedMaterials = materials;
            }
        }

        private GameObject Load(string name)
        {
            foreach (string path in bundle.GetAllAssetNames())
            {
                if (!path.EndsWith("/" + name + ".prefab", StringComparison.OrdinalIgnoreCase)) continue;
                var prefab = bundle.LoadAsset<GameObject>(path);
                if (prefab != null)
                {
                    ApplyInteriorMaterials(prefab);
                    return prefab;
                }
            }
            throw new InvalidOperationException("Missing model prefab " + name);
        }

        private BoxCollider AddHandle(string name, Transform parent, Vector3 worldPoint, Vector3 size)
        {
            var node = new GameObject(name);
            node.layer = machine.gameObject.layer;
            node.transform.SetParent(parent, false);
            node.transform.position = worldPoint;
            var hit = node.AddComponent<BoxCollider>();
            hit.size = size;
            hit.isTrigger = true;
            return hit;
        }

        // Rebuild from physical settings only, never from the page for the requested day.
        private void ReadMachineSettings()
        {
            int count = machine.rotors.Length;
            string windows = cipher == null ? new string('A', count) : cipher.GetPositions();
            char[] rings = new char[count];
            for (int i = 0; i < count; i++) rings[count - i - 1] = (char)('A' + machine.ringSettings[i]);
            if (key == null) key = new EnigmaKey();
            ReadInstalledRotors();
            key.RingSettings = new string(rings);
            key.Plugboard = DeskSetup.CanonicalLeads(patch.GetCommittedPatchPairs());
            if (machine.IsFourRotor)
                key.Reflector = machine.installedReflectorType == NavalReflectorType.UKW_C_Dunn ? "C" : "B";
            key.ThinReflector = key.Reflector;
            cipher = EnigmaCipherEngine.CreateState(key, windows);
            SyncWindows();
        }

        private void ReadInstalledRotors()
        {
            for (int index=0;index<3;index++)
                key.Rotors[index]=machine.installedRotorTypes[2-index].ToString();
            key.ThinRotor=machine.IsFourRotor?machine.installedRotorTypes[3].ToString():null;
        }
        private void ApplyPlugboard(string pairs)
        {
            SetSocketHits(pairs);
            if (key == null || cipher == null || key.Plugboard == pairs) return;
            InvalidateMachineWork();
            key.Plugboard = DeskSetup.CanonicalLeads(pairs);
            cipher = EnigmaCipherEngine.CreateState(key, cipher.GetPositions());
        }

        private bool InstallRotor(int slot, NavalRotorType type)
        {
            if (!drums.TryGetValue(type, out var prefab))
                drums[type] = prefab = Load("Rotor_" + type);
            return machine.TryInstallNavalRotor(slot, prefab, type);
        }

        private bool InstallReflector(NavalReflectorType type)
        {
            if (!reflectors.TryGetValue(type, out var prefab))
                reflectors[type] = prefab = Load(type.ToString());
            return machine.TryInstallNavalReflector(prefab, type);
        }

        private void SyncWindows()
        {
            int count = machine.rotors.Length;
            for (int slot = 0; slot < count; slot++)
                machine.SetRotorStep(slot, cipher.Positions[count - 1 - slot]);
        }

        public bool Operate(string control, bool secondary)
        {
            bool accepted = TryOperate(control, secondary);
            if (!accepted && machine != null && SeatedAtEnigma()) FunkraumAudio.PlayReject(machine);
            return accepted;
        }

        private bool TryOperate(string control, bool secondary)
        {
            if (machine == null || cipher == null || !SeatedAtEnigma()) return false;
            if (control == "Enigma_Day_Card")
            {
                if (secondary && radioNav.OpenBook(false)) return true;
                ToggleKeyBook();
                return true;
            }
            if (control == "Enigma_Spares") return ToggleWheelBox();
            if (control.StartsWith("Spare_Slot_", StringComparison.Ordinal)) return ChooseSpare(control);
            if (control == HeldWheel) return chosenSpare >= 0 && TurnHeldRing(secondary);
            if (control == "Enigma_Lid_Control")
            {
                if(!CaseReady)
                {
                    if(caseRequested)return false;
                    caseRequested=true;
                    FunkraumAudio.Play(machine.audioLid, machine.lidLatchClip, .28f);
                    return true;
                }
                if (!interaction.DoorClosed || patch.IsHoldingPlug) return false;
                if (machine.IsLidDetached || (secondary && IsOpen(machine.lidPivot)))
                    return machine.TrySetLidDetached(!machine.IsLidDetached);
                bool changed=machine.TrySetLidOpen(IsOpen(machine.lidPivot) ? 0f : 1f, true);
                if(changed&&!IsOpen(machine.lidPivot))
                {
                    machine.ClearAllLamps();
                    if(markings!=null)markings.SetLit('\0');
                    lampOffAt=0f;
                }
                return changed;
            }
            if (!CaseReady || !machine.LidAccessible) return false;
            if (control == "Switch_RotorCover_Latch" || control == "Switch_RotorCover_Latch_Right")
            {
                bool changed = !patch.IsHoldingPlug && machine.TrySetRotorCoverOpen(machine.IsRotorCoverOpenTarget ? 0f : 1f, true);
                if (changed) windowNoticeUntil = 0f;
                return changed;
            }
            if (control == "Enigma_Spindle_Control" || control == "Rotor_Spindle_Mesh")
            {
                if (machine.IsSpindleRaised && !machine.SpindleReady) return false;
                bool raised = machine.SpindleReady;
                bool success = machine.TrySetSpindleExtracted(raised ? 0f : 1f);
                if (success && raised)
                {
                    CancelSelection();
                    spindleHandled = true;
                }
                return success;
            }
            if (control.StartsWith("UKW_", StringComparison.Ordinal)) return ExchangeReflector();
            if (control == "Power_4V_Socket") return TogglePower();
            if (control == "Switch_LampDeck_Left" || control == "Switch_LampDeck_Right")
                return ToggleDeckLock(control == "Switch_LampDeck_Right");
            if (control == "Enigma_Lamp_Deck" || control.StartsWith("Lamp_", StringComparison.Ordinal))
                return ToggleLampDeck();
            if (control == "Stecker_Door_Handle")
            {
                interaction.ToggleDoor();
                return true;
            }
            if (control.StartsWith("Key_", StringComparison.Ordinal) && control.Length == 5)
                return PressKey(control[4]);
            for (int slot = 0; slot < machine.rotors.Length; slot++)
            {
                if (machine.rotors[slot].name == control)
                    return AdjustRotor(slot, secondary, false);
            }
            return false;
        }

        private bool IsOpen(Transform pivot)
        {
            if (pivot == null) return false;
            if (machine != null)
            {
                if (pivot == machine.lidPivot) return machine.IsLidOpenTarget;
                if (pivot == machine.rotorCoverPivot) return machine.IsRotorCoverOpenTarget;
            }
            return Quaternion.Angle(pivot.localRotation, Quaternion.identity) > 5f;
        }

        private void InvalidateMachineWork()
        {
            deskWork.AbortMachineWork();
        }

        private bool PressKey(char letter)
        {
            if (!CanType || letter < 'A' || letter > 'Z') return false;
            var job = deskMessage;
            if (job != null && !job.Filed)
            {
                if (job.Completed || !spindleHandled || !keySheet.Confirmed) return false;
                if (!deskWork.MachineWork && !TryBeginDeskRadiogram()) return false;
                if (!deskWork.MachineWork || job.Failed || (CorrectKeyDate(job) && !KeyMatches(job.Key))) return false;
            }
            if (pressedKey != '\0')
            {
                machine.SetKeyPressed(pressedKey, false);
                // Key return and lamp persistence are independent.
            }
            string windowsBefore = deskWork.MachineWork && deskMessage != null ? cipher.GetPositions() : null;
            cipher.Step();
            char output = cipher.Process(letter);
            machine.SetKeyPressed(letter, true, true);
            SyncWindows();
            FunkraumAudio.PlayRotorStep(machine, 0.52f);
            machine.LightLamp(output);
            pressedKey = letter;
            releaseAt = Time.unscaledTime + .18f;
            lampOffAt = Time.unscaledTime + 1.45f;
            if(markings!=null)markings.SetLit(output);
            LastOutput = output.ToString();
            if (deskWork.MachineWork && deskMessage != null)
            {
                bool wasFailed = deskMessage.Failed;
                deskWork.RecordAtMachine(letter, output, windowsBefore);
                // Tell the slip at the key that caused it, not one key later.
                if (!wasFailed && deskMessage.Failed) FunkraumAudio.PlayReject(machine);
            }
            return true;
        }

        private void OnDestroy()
        {
            ResetManualDesk();
            if (saves != null)
            {
                saves.LoadingInitialization -= ResetDeskForLoad;
                saves.Loaded -= LoadDraft;
                saves.SavingStarted -= CaptureDraft;
                saves.Saved -= SaveDraft;
            }
            if (instance == this)
            {
                global::EnigmaMod.Patches.NativeRadioArrivalPatch.Bind(null);
                instance = null;
            }
            if (patch != null) patch.CommittedPatchPairsChanged -= ApplyPlugboard;
            if (cipherSheet != null) Destroy(cipherSheet.gameObject);
            DestroyPortfolio();
            if (machine != null) Destroy(machine.gameObject);
            if (bundle != null) bundle.Unload(true);
            foreach (Material material in runtimeMaterials.Values) Destroy(material);
            foreach (Texture2D map in boxPlateMaps.Values) Destroy(map);
            boxPlateMaps.Clear();
            boxPlateFourRotor = null;
            UnloadUiFont();
            FunkraumAudio.Cleanup();
        }
    }
}
