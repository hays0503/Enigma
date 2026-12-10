using System;
using System.Collections.Generic;
using System.IO;
using DWS.Common.InjectionFramework;
using UBOAT.Game.Core.Mods;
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
    internal sealed class FunkraumEnigma : MonoBehaviour
    {
        private const string InstallerName = "Enigma Funkraum Installer";
        private const string ModelName = "Funkraum Enigma M4";
        private const float OperatingDistance = 1.15f;
        private const string TypeIxcInterior = "Type IXC Interior";
        private static readonly Vector3 TypeIxcDeskPosition = new Vector3(1.580f, 0.670f, 6.660f);
        private static readonly Quaternion TypeIxcDeskRotation = Quaternion.Euler(0f, -10f, 0f);
        private static FunkraumEnigma instance;
        private AssetBundle bundle;
        private Shader dwsShader;
        private readonly Dictionary<Material, Material> runtimeMaterials = new Dictionary<Material, Material>();
        private Transform room;
        private EnigmaM4Controller machine;
        private SteckerbrettPatchManager patch;
        private SteckerbrettInteraction interaction;
        private Collider[] controls;
        private readonly Dictionary<NavalRotorType, GameObject> drums = new Dictionary<NavalRotorType, GameObject>();
        private readonly Dictionary<NavalReflectorType, GameObject> reflectors = new Dictionary<NavalReflectorType, GameObject>();
        private EnigmaKey key;
        private EnigmaState cipher;
        private DailyKey scheduledKey;
        private DateTime scheduledDate;
        private bool scheduledPreview;
        private float nextInstallAttempt;
        private char pressedKey;
        private float releaseAt;
        private bool installationFailed;
        private bool previewWarningLogged;
        private int selectedRotor = -1;
        public string Positions => cipher == null ? string.Empty : cipher.GetPositions();
        public string Plugboard => patch == null ? string.Empty : patch.GetCommittedPatchPairs();
        public string RotorOrder => key == null ? string.Empty : key.ThinRotor + " " + string.Join(" ", key.Rotors);
        public string LastOutput { get; private set; }

        public static void Install()
        {
            if (instance != null || GameObject.Find(InstallerName) != null) return;
            var runner = new GameObject(InstallerName);
            DontDestroyOnLoad(runner);
            instance = runner.AddComponent<FunkraumEnigma>();
            Debug.Log("[EnigmaMod] Funkraum installer active");
        }

        private void Update()
        {
            if (Time.unscaledTime >= nextInstallAttempt)
            {
                nextInstallAttempt = Time.unscaledTime + 1f;
                RefreshInstallation();
            }
            if (machine == null || !machine.gameObject.activeInHierarchy) return;
            if (pressedKey != '\0' && Time.unscaledTime >= releaseAt)
            {
                machine.SetKeyPressed(pressedKey, false);
                machine.ClearAllLamps();
                pressedKey = '\0';
            }
            MainCamera mainView = MainCamera.Instance;
            Camera camera = mainView != null && mainView.InteriorCamera != null
                ? mainView.InteriorCamera.Camera : null;
            if (camera == null || !camera.isActiveAndEnabled ||
                (camera.cullingMask & (1 << machine.gameObject.layer)) == 0 ||
                (camera.transform.position - machine.transform.position).sqrMagnitude > OperatingDistance * OperatingDistance)
                return;
            var screenPoint = Cursor.lockState == CursorLockMode.Locked
                ? new Vector3(Screen.width / 2f, Screen.height / 2f, 0f) : Input.mousePosition;
            if (!camera.pixelRect.Contains(screenPoint) ||
                (Cursor.lockState != CursorLockMode.Locked && EventSystem.current != null &&
                 EventSystem.current.IsPointerOverGameObject())) return;
            if (Input.GetKeyDown(KeyCode.Escape) || Input.GetMouseButtonDown(1)) patch.CancelPatch();
            if (Input.GetKeyDown(KeyCode.Delete) && patch.IsHoldingPlug) patch.RemoveHeldCable();
            bool click = Input.GetMouseButtonDown(0);
            bool secondary = Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift);
            Ray ray = camera.ScreenPointToRay(screenPoint);
            if (interaction.HandlePointer(ray, click) || !click) return;
            HandleRay(ray, secondary);
        }

        private void RefreshInstallation()
        {
            if (InjectionFramework.Instance == null) return;
            var proxy = InjectionFramework.Instance.GetInstance<IPlayerShipProxy>();
            var ship = proxy != null ? proxy.CurrentShip : InjectionFramework.Instance.GetInstance<PlayerShip>();
            if (ship == null || ship.Interior == null)
            {
                if (machine != null) Destroy(machine.gameObject);
                machine = null;
                room = null;
                installationFailed = false;
                return;
            }
            var radio = ship.GetEquipment<PlayerShipRadio>() ?? ship.Interior.GetComponentInChildren<PlayerShipRadio>(true);
            if (radio == null || !radio.gameObject.activeInHierarchy) return;
            var time = InjectionFramework.Instance.GetInstance<GameTime>();
            if (time == null) return;
            var date = time.CurrentDateTime.Date;
            bool preview = EnigmaConfig.Current.PreviewM4BeforeTriton;
            if (scheduledKey == null || scheduledDate != date || scheduledPreview != preview)
            {
                scheduledKey = DailyKey.ForDate(date.Year, date.Month, date.Day);
                scheduledDate = date;
                scheduledPreview = preview;
                if (preview && scheduledKey.ThinRotor == null)
                {
                    if (!previewWarningLogged)
                    {
                        previewWarningLogged = true;
                        Debug.Log("[EnigmaMod] Funkraum M4 early-campaign preview enabled");
                    }
                    scheduledKey.ThinRotor = "Beta";
                    scheduledKey.RingSettings = "A" + scheduledKey.RingSettings;
                    scheduledKey.WindowPositions = "A" + scheduledKey.WindowPositions;
                }
                key = null;
            }
            if (scheduledKey.ThinRotor == null)
            {
                if (machine != null) machine.gameObject.SetActive(false);
                return;
            }
            if (room != radio.transform)
            {
                if (machine != null) Destroy(machine.gameObject);
                machine = null;
                room = radio.transform;
                installationFailed = false;
            }
            if (installationFailed) return;

            try
            {
                if (machine == null && !TryInstallOnDesk(room)) return;
                if (key == null) ApplyDailyKey(scheduledKey);
                if (!machine.gameObject.activeSelf) machine.gameObject.SetActive(true);
            }
            catch (Exception e)
            {
                if (machine != null) Destroy(machine.gameObject);
                machine = null;
                installationFailed = true;
                Debug.LogError("[EnigmaMod] Funkraum installation failed: " + e);
            }
        }

        private bool TryInstallOnDesk(Transform radio)
        {
            if (radio.gameObject.scene.name != TypeIxcInterior) return false;
            Transform visualRoom = radio.parent == null ? null : radio.parent.Find("Model/Battery Room./Radio Room.");
            Transform desk = visualRoom == null ? null : visualRoom.Find("Radio Room Desk");
            // Keep the cabinet and open door on the wide section beside the desk cutout.
            if (desk == null || radio.Find("Stool") == null) return false;
            MeshRenderer deskRenderer = desk.GetComponent<MeshRenderer>();
            dwsShader = deskRenderer != null && deskRenderer.sharedMaterial != null
                ? deskRenderer.sharedMaterial.shader : Shader.Find("Standard (DWS)");
            if (dwsShader == null || dwsShader.name != "Standard (DWS)")
                throw new InvalidOperationException("UBOAT interior material shader is unavailable");
            if (bundle == null)
            {
                var manager = ScriptableObjectSingleton.LoadSingleton<ModManager>();
                var mod = manager == null ? null : manager.GetMod(typeof(FunkraumEnigma).Assembly);
                string path = mod == null
                    ? Path.Combine(Application.persistentDataPath, "Mods", "Enigma", "Models", "enigma_m4_models")
                    : Path.Combine(mod.Path, "Models", "enigma_m4_models");
                bundle = AssetBundle.LoadFromFile(path);
                if (bundle == null) throw new IOException("Unable to load " + path);
            }

            var model = Instantiate(Load("Enigma_M4_Model"), radio, false);
            try
            {
                model.name = ModelName;
                model.hideFlags = HideFlags.DontSave;
                model.transform.localPosition = TypeIxcDeskPosition;
                model.transform.localRotation = TypeIxcDeskRotation;
                foreach (Transform node in model.GetComponentsInChildren<Transform>(true))
                    node.gameObject.layer = desk.gameObject.layer;
                var coarseCollider = model.GetComponent<BoxCollider>();
                if (coarseCollider != null) coarseCollider.enabled = false;

                machine = model.AddComponent<EnigmaM4Controller>();
                patch = model.AddComponent<SteckerbrettPatchManager>();
                if (!patch.Initialize(Load("Enigma_M4_Stecker_Plug")))
                    throw new InvalidOperationException("Steckerbrett binding failed");
                patch.CommittedPatchPairsChanged += ApplyPlugboard;
                interaction = model.AddComponent<SteckerbrettInteraction>();
                FunkraumAudio.Assign(machine, interaction);

                AddHandle("Enigma_Lid_Control", machine.lidPivot, model.transform.TransformPoint(0f, 0.134f, 0.150f),
                    new Vector3(0.12f, 0.035f, 0.025f));
                AddHandle("Enigma_Spindle_Control", machine.rotorSpindlePivot,
                    machine.rotorSpindlePivot.TransformPoint(0.116f, 0.008f, 0f), new Vector3(0.021f, 0.019f, 0.025f));
                controls = model.GetComponentsInChildren<Collider>(true);
                key = null;
                cipher = null;
                selectedRotor = -1;
                pressedKey = '\0';
                LastOutput = null;
                machine.SetLidOpen(1);
                Debug.Log("[EnigmaMod] Funkraum installed on " + radio.gameObject.scene.name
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
                    if (source == null || source.shader.name != "Standard") continue;
                    if (!runtimeMaterials.TryGetValue(source, out Material material))
                    {
                        material = new Material(source);
                        int queue = source.renderQueue;
                        string renderType = source.GetTag("RenderType", false);
                        material.shader = dwsShader;
                        material.shaderKeywords = source.shaderKeywords;
                        material.renderQueue = queue;
                        material.SetOverrideTag("RenderType", renderType);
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

        private void AddHandle(string name, Transform parent, Vector3 worldPoint, Vector3 size)
        {
            var node = new GameObject(name);
            node.layer = machine.gameObject.layer;
            node.transform.SetParent(parent, false);
            node.transform.position = worldPoint;
            var hit = node.AddComponent<BoxCollider>();
            hit.size = size;
            hit.isTrigger = true;
        }

        private void ApplyDailyKey(DailyKey daily)
        {
            key = daily.ToEnigmaKey();
            for (int slot = 0; slot < 4; slot++)
            {
                var type = (NavalRotorType)Enum.Parse(typeof(NavalRotorType), slot == 3 ? key.ThinRotor : key.Rotors[2 - slot]);
                int occupied = Array.IndexOf(machine.installedRotorTypes, type);
                if (occupied >= 0 && occupied != slot)
                {
                    if (!machine.TrySwapInstalledRotors(slot, occupied))
                        throw new InvalidOperationException("Could not arrange rotors");
                }
                else if (occupied < 0 && !InstallRotor(slot, type))
                {
                    throw new InvalidOperationException("Could not insert " + type);
                }
            }
            for (int slot = 0; slot < 4; slot++)
                machine.ringSettings[slot] = key.RingSettings[3 - slot] - 'A';
            if (!InstallReflector(key.ThinReflector == "C" ? NavalReflectorType.UKW_C_Dunn : NavalReflectorType.UKW_B_Dunn))
                throw new InvalidOperationException("Could not install thin reflector");
            cipher = EnigmaCipherEngine.CreateState(key, daily.WindowPositions);
            if (!patch.TrySetPatchPairs(key.Plugboard)) throw new InvalidOperationException("Invalid daily plugboard");
            SyncWindows();
        }

        private void ApplyPlugboard(string pairs)
        {
            if (key == null || cipher == null || key.Plugboard == pairs) return;
            key.Plugboard = pairs;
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
            for (int slot = 0; slot < 4; slot++)
                machine.SetRotorStep(slot, cipher.Positions[3 - slot]);
        }

        private bool HandleRay(Ray ray, bool secondary)
        {
            Collider closest = null;
            float distance = OperatingDistance;
            foreach (Collider control in controls)
            {
                if (control == null || !control.enabled || !control.gameObject.activeInHierarchy ||
                    !control.Raycast(ray, out RaycastHit hit, distance)) continue;
                closest = control;
                distance = hit.distance;
            }
            return closest != null && Operate(closest.name, secondary);
        }

        public bool Operate(string control, bool secondary)
        {
            if (machine == null || cipher == null) return false;
            if (control == "Enigma_Lid_Control")
                return machine.TrySetLidOpen(IsOpen(machine.lidPivot) ? 0f : 1f, true);
            if (control == "Switch_RotorCover_Latch")
                return machine.TrySetRotorCoverOpen(IsOpen(machine.rotorCoverPivot) ? 0f : 1f, true);
            if (control == "Enigma_Spindle_Control")
            {
                bool raised = machine.IsSpindleRaised;
                bool success = machine.TrySetSpindleExtracted(raised ? 0f : 1f);
                if (success && raised) selectedRotor = -1;
                return success;
            }
            if (control == "Stecker_Door_Handle")
            {
                interaction.ToggleDoor();
                if (machine.audioLid != null && machine.lidLatchClip != null)
                    machine.audioLid.PlayOneShot(machine.lidLatchClip, 0.6f);
                return true;
            }
            if (control == "Switch_Dimmer_Rheostat")
            {
                machine.SetBatterySelector((BatterySelectorMode)(((int)machine.CurrentSelector + 1) % 4), true);
                return true;
            }
            if (control.StartsWith("Key_", StringComparison.Ordinal) && control.Length == 5)
                return PressKey(control[4]);
            for (int slot = 0; slot < machine.rotors.Length; slot++)
            {
                if (machine.rotors[slot].name == control)
                    return TurnOrExchangeRotor(slot, secondary);
            }
            return false;
        }

        private static bool IsOpen(Transform pivot) => Quaternion.Angle(pivot.localRotation, Quaternion.identity) > 5f;

        private bool PressKey(char letter)
        {
            if (!IsOpen(machine.lidPivot) || IsOpen(machine.rotorCoverPivot) || machine.IsSpindleRaised ||
                machine.IsLampDeckRemoved || patch.IsHoldingPlug || IsOpen(machine.steckerDoorPivot) ||
                machine.EvaluatePowerGain() <= 0f) return false;
            if (pressedKey != '\0') machine.SetKeyPressed(pressedKey, false);
            cipher.Step();
            char output = cipher.Process(letter);
            machine.SetKeyPressed(letter, true, true);
            SyncWindows();
            machine.LightLamp(output);
            pressedKey = letter;
            releaseAt = Time.unscaledTime + 0.32f;
            LastOutput = output.ToString();
            return true;
        }

        private bool TurnOrExchangeRotor(int slot, bool secondary)
        {
            if (!IsOpen(machine.lidPivot)) return false;
            if (!machine.IsSpindleRaised)
            {
                if (IsOpen(machine.rotorCoverPivot)) return false;
                int index = 3 - slot;
                cipher.Positions[index] = (cipher.Positions[index] + (secondary ? 25 : 1)) % 26;
                machine.SetRotorStep(slot, cipher.Positions[index], true);
                return true;
            }
            if (secondary && slot < 3)
            {
                if (selectedRotor < 0) { selectedRotor = slot; return true; }
                int first = selectedRotor;
                selectedRotor = -1;
                if (!machine.TrySwapInstalledRotors(first, slot)) return false;
            }
            else
            {
                if (slot == 3)
                {
                    if (!InstallRotor(slot, machine.installedRotorTypes[slot] == NavalRotorType.Beta
                        ? NavalRotorType.Gamma : NavalRotorType.Beta)) return false;
                }
                else
                {
                    int current = (int)machine.installedRotorTypes[slot];
                    do { current = (current + 1) % 8; }
                    while (Array.IndexOf(machine.installedRotorTypes, (NavalRotorType)current) >= 0);
                    if (!InstallRotor(slot, (NavalRotorType)current)) return false;
                }
            }
            for (int index = 0; index < 3; index++) key.Rotors[index] = machine.installedRotorTypes[2 - index].ToString();
            key.ThinRotor = machine.installedRotorTypes[3].ToString();
            var ringLetters = new char[4];
            for (int index = 0; index < 4; index++) ringLetters[index] = (char)('A' + machine.ringSettings[3 - index]);
            key.RingSettings = new string(ringLetters);
            cipher = EnigmaCipherEngine.CreateState(key, Positions);
            return true;
        }

        private void OnDestroy()
        {
            if (instance == this) instance = null;
            if (patch != null) patch.CommittedPatchPairsChanged -= ApplyPlugboard;
            if (machine != null) Destroy(machine.gameObject);
            if (bundle != null) bundle.Unload(true);
            foreach (Material material in runtimeMaterials.Values) Destroy(material);
        }
    }
}
