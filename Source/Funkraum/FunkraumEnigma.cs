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
        private Light bayFillLight;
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
                markings.Step(machine.LidAccessible,deskMessage!=null&&!deskMessage.Filed?deskMessage.Key:printedKey,RotorOrder,key!=null?key.Reflector:null);
            if(bayFillLight!=null&&machine!=null)
                bayFillLight.enabled=machine.LidAccessible&&!machine.CoverClosed;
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


        private void RefreshInstallation()
        {
            if (InjectionFramework.Instance == null || (saves!=null && saves.IsLoading)) return;
            var proxy = InjectionFramework.Instance.GetInstance<IPlayerShipProxy>();
            var ship = proxy != null ? proxy.CurrentShip : InjectionFramework.Instance.GetInstance<PlayerShip>();
            global::EnigmaMod.Patches.NativeRadioArrivalPatch.Bind(ship);
            if (ship == null || ship.Interior == null)
            {
                bayFillLight = null;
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
                bayFillLight = null;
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
                bayFillLight = null;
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
            var layout = RadioDeskLayout.For(radio);
            if (!ResolveDeskLayout(radio, out deskRenderer)) return false;
            layout.ClearTop(deskRenderer);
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
                bayFillLight = null;
                if (layout.BayFillLight)
                {
                    var fillGo = new GameObject("Enigma_BayFillLight") { layer = model.layer };
                    fillGo.transform.SetParent(model.transform, false);
                    fillGo.transform.localPosition = new Vector3(-0.075f, 0.155f, -0.025f);
                    bayFillLight = fillGo.AddComponent<Light>();
                    bayFillLight.type = LightType.Point;
                    bayFillLight.color = new Color(1f, 0.90f, 0.72f);
                    bayFillLight.range = 0.32f;
                    bayFillLight.intensity = 0.48f;
                    bayFillLight.shadows = LightShadows.None;
                    bayFillLight.enabled = false;
                }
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
            bayFillLight = null;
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
