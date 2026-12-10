using System;
using System.Collections.Generic;
using UnityEngine;

namespace UBOAT.Mods.EnigmaM4
{
    public enum PowerSourceMode
    {
        InternalBattery4V = -1, // Toggle back toward 4V BATT: -28 deg local X
        Off = 0,                // Center AUS: 0 deg local X
        ExternalMains = 1       // Toggle forward toward NETZ: +28 deg local X
    }

    public enum BatterySelectorMode
    {
        Hell = 0,       // -75 deg local Y (full internal battery brightness)
        Dunkel = 1,     // -25 deg local Y (dimmed via series resistor)
        Aus = 2,        // +25 deg local Y (circuit open)
        Sammler4V = 3   // +75 deg local Y (external 4V Sammler input)
    }

    public enum NavalRotorType
    {
        I = 0,
        II = 1,
        III = 2,
        IV = 3,
        V = 4,
        VI = 5,
        VII = 6,
        VIII = 7,
        Beta = 8,
        Gamma = 9
    }

    public enum NavalReflectorType
    {
        UKW_B_Dunn = 0,
        UKW_C_Dunn = 1
    }

    /// <summary>
    /// Runtime controller for the Kriegsmarine Enigma M4 (1944) UBOAT asset.
    /// Drives interchangeable M4 cipher wheels (I-VIII, Beta, Gamma, UKW B/C dunn),
    /// openable RotorCover_Pivot (-88 deg) and removable Rotor_Spindle_Pivot,
    /// QWERTZU keys, E10 lamps (Slot 0 MaterialPropertyBlock), 5 switches, 4V socket, and 3D audio anchors.
    /// </summary>
    public class EnigmaM4Controller : MonoBehaviour
    {
        public const string QwertzuOrder = "QWERTZUIOASDFGHJKPYXCVBNML";
        private static readonly int EmissionColorId = Shader.PropertyToID("_EmissionColor");
        private static readonly float[] SelectorAnglesY = { -75f, -25f, 25f, 75f };
        private const float LidOpenAngle = 102f;
        private const float RotorCoverOpenAngle = 88f;
        private const float SpindleTravel = 0.095f;
        private const float JointToleranceDegrees = 0.2f;
        private const float SpindleTolerance = 0.0001f;

        [Header("Pivots & Movable Groups")]
        public Transform lidPivot;
        public Transform rotorCoverPivot;
        public Transform lampDeckPivot;
        public Transform rotorSpindlePivot;
        public Transform ukwReflectorSlot;
        public Transform ukwReflectorMesh;
        public Transform steckerDoorPivot;
        public Transform[] rotors = new Transform[4];   // Rotor_01_Right .. Rotor_04_Left
        public Transform[] keys = new Transform[26];    // Key_Q .. Key_L (QWERTZU)
        public Renderer[] lamps = new Renderer[26];     // Lamp_Q .. Lamp_L (Slot 0 = Enigma_M4_Mat)

        [Header("Naval M4 Rotor & Reflector Kit State")]
        public NavalRotorType[] installedRotorTypes = new NavalRotorType[4]
        {
            NavalRotorType.I,
            NavalRotorType.IV,
            NavalRotorType.II,
            NavalRotorType.Beta
        };
        public NavalReflectorType installedReflectorType = NavalReflectorType.UKW_B_Dunn;
        public int[] rotorSteps = new int[4];           // 0='A' .. 25='Z'
        public int[] ringSettings = new int[4];         // Ringstellung 0..25

        [Header("Top Deck Switches (5) & External 4V Socket")]
        public Transform switchPower4V;
        public Transform switchDimmerRheostat;
        public Transform switchLampDeckRight;
        public Transform switchLampDeckLeft;
        public Transform switchRotorCoverLatch;
        public Transform power4VSocket;                 // Power_4V_Socket (inside RotorCover_Pivot)
        public GameObject external4VPlug;               // Optional instance of 14_Stecker_4V_Power_Plug.fbx

        [Header("Spatial Audio Anchors & Clips (Optional)")]
        public AudioSource audioKeys;
        public AudioSource audioRotors;
        public AudioSource audioLid;
        public AudioSource audioSwitches;
        public AudioClip keyPressClip;
        public AudioClip rotorStepClip;
        public AudioClip switchClickClip;
        public AudioClip lidLatchClip;

        [Header("Emission Tuning (Funkraum HDR)")]
        public Color warmFilamentColor = new Color(1.0f, 0.659f, 0.204f, 1.0f); // #FFA834
        [Range(0.5f, 6.0f)] public float maxHdrIntensity = 3.2f;

        private readonly Vector3[] _keyRestPos = new Vector3[26];
        private Vector3 _spindleRestPos;
        private Vector3 _deckRightRestPos;
        private Vector3 _deckLeftRestPos;
        private Vector3 _latchRestPos;
        private bool _restCached;
        private bool _lampDeckUnlockedRight;
        private bool _lampDeckUnlockedLeft;
        private MaterialPropertyBlock _mpb;
        private readonly List<KeyValuePair<Transform, Transform>> _lodPoses =
            new List<KeyValuePair<Transform, Transform>>();
        private readonly List<Renderer[]> _lodLamps = new List<Renderer[]>();

        public PowerSourceMode CurrentPower { get; private set; } = PowerSourceMode.InternalBattery4V;
        public BatterySelectorMode CurrentSelector { get; private set; } = BatterySelectorMode.Hell;
        public bool IsLidDetached { get; private set; }
        public bool IsLampDeckRemoved { get; private set; }
        public bool IsExternal4VPlugged { get; private set; } = false;
        private int _activeLampIndex = -1;

        public static int[] GetTurnoverIndices(NavalRotorType type)
        {
            switch (type)
            {
                case NavalRotorType.I:    return new int[] { 16 };      // Q -> R
                case NavalRotorType.II:   return new int[] { 4 };       // E -> F
                case NavalRotorType.III:  return new int[] { 21 };      // V -> W
                case NavalRotorType.IV:   return new int[] { 9 };       // J -> K
                case NavalRotorType.V:    return new int[] { 25 };      // Z -> A
                case NavalRotorType.VI:
                case NavalRotorType.VII:
                case NavalRotorType.VIII: return new int[] { 25, 12 };  // Z -> A & M -> N (2 notches)
                case NavalRotorType.Beta:
                case NavalRotorType.Gamma:
                default:                  return new int[0];            // Greek rotors do not step
            }
        }

        private void Awake()
        {
            _mpb = new MaterialPropertyBlock();
            if (lidPivot == null || rotorCoverPivot == null || switchPower4V == null || lamps[0] == null)
                AutoBindFromHierarchy();

            BindVisualLods();
            CacheRestTransforms();
            SetPower4V(CurrentPower, playAudio: false);
            SetBatterySelector(CurrentSelector, playAudio: false);
            SetExternal4VPlugged(IsExternal4VPlugged);
            for (int i = 0; i < rotors.Length; i++)
                SetRotorStep(i, rotorSteps[i]);
            ClearAllLamps();
            SyncVisualLods();
        }

        private void BindVisualLods()
        {
            _lodPoses.Clear();
            _lodLamps.Clear();
            List<Transform> animated = new List<Transform>(keys);
            animated.AddRange(rotors);
            animated.AddRange(new[]
            {
                lidPivot, rotorCoverPivot, lampDeckPivot, rotorSpindlePivot, steckerDoorPivot,
                switchPower4V, switchDimmerRheostat, switchLampDeckRight,
                switchLampDeckLeft, switchRotorCoverLatch, ukwReflectorMesh
            });
            for (int level = 1; level <= 2; level++)
            {
                Transform root = transform.Find("Enigma_M4_LOD" + level);
                if (root == null) continue;
                Dictionary<string, Transform> map = MapHierarchy(root);
                foreach (Transform source in animated)
                {
                    if (source != null && map.TryGetValue(source.name, out Transform target))
                        _lodPoses.Add(new KeyValuePair<Transform, Transform>(source, target));
                }

                Renderer[] visualLamps = new Renderer[QwertzuOrder.Length];
                for (int i = 0; i < visualLamps.Length; i++)
                {
                    if (map.TryGetValue("Lamp_" + QwertzuOrder[i], out Transform lamp))
                        visualLamps[i] = lamp.GetComponent<Renderer>();
                }
                _lodLamps.Add(visualLamps);
            }
        }

        private void LateUpdate()
        {
            SyncVisualLods();
        }

        private void SyncVisualLods()
        {
            foreach (KeyValuePair<Transform, Transform> pose in _lodPoses)
            {
                if (pose.Key == null || pose.Value == null) continue;
                pose.Value.localPosition = pose.Key.localPosition;
                pose.Value.localRotation = pose.Key.localRotation;
            }
        }

        [ContextMenu("Auto-Bind Hierarchy")]
        public void AutoBindFromHierarchy()
        {
            Transform lod0 = transform.Find("Enigma_M4_LOD0");
            Dictionary<string, Transform> map = MapHierarchy(lod0 != null ? lod0 : transform);

            TryGet(map, "Lid_Pivot", out lidPivot);
            TryGet(map, "RotorCover_Pivot", out rotorCoverPivot);
            TryGet(map, "LampDeck_Pivot", out lampDeckPivot);
            TryGet(map, "Rotor_Spindle_Pivot", out rotorSpindlePivot);
            TryGet(map, "UKW_Reflector_Slot", out ukwReflectorSlot);
            if (ukwReflectorSlot != null && ukwReflectorSlot.childCount > 0)
                ukwReflectorMesh = ukwReflectorSlot.GetChild(0);
            else
                TryGet(map, "UKW_B_Dunn", out ukwReflectorMesh);
            TryGet(map, "Steckerbrett_Door_Pivot", out steckerDoorPivot);

            string[] rotorNames = { "Rotor_01_Right", "Rotor_02_MidRight", "Rotor_03_MidLeft", "Rotor_04_Left" };
            for (int i = 0; i < 4; i++)
                TryGet(map, rotorNames[i], out rotors[i]);

            for (int i = 0; i < 26; i++)
            {
                char ch = QwertzuOrder[i];
                TryGet(map, "Key_" + ch, out keys[i]);
                if (TryGet(map, "Lamp_" + ch, out Transform lt))
                    lamps[i] = lt.GetComponent<Renderer>();
            }

            TryGet(map, "Switch_Power_4V", out switchPower4V);
            TryGet(map, "Switch_Dimmer_Rheostat", out switchDimmerRheostat);
            TryGet(map, "Switch_LampDeck_Right", out switchLampDeckRight);
            TryGet(map, "Switch_LampDeck_Left", out switchLampDeckLeft);
            TryGet(map, "Switch_RotorCover_Latch", out switchRotorCoverLatch);
            TryGet(map, "Power_4V_Socket", out power4VSocket);

            audioKeys = GetAudio(map, "Audio_Keys");
            audioRotors = GetAudio(map, "Audio_Rotors");
            audioLid = GetAudio(map, "Audio_Lid");
            audioSwitches = GetAudio(map, "Audio_Switches");
        }

        private static Dictionary<string, Transform> MapHierarchy(Transform root)
        {
            Dictionary<string, Transform> map = new Dictionary<string, Transform>(128);
            foreach (Transform node in root.GetComponentsInChildren<Transform>(true))
            {
                if (!map.ContainsKey(node.name))
                    map.Add(node.name, node);
            }
            return map;
        }

        private static bool TryGet(Dictionary<string, Transform> map, string name, out Transform t)
        {
            return map.TryGetValue(name, out t);
        }

        private static AudioSource GetAudio(Dictionary<string, Transform> map, string name)
        {
            return map.TryGetValue(name, out Transform t) ? t.GetComponent<AudioSource>() : null;
        }

        private void CacheRestTransforms()
        {
            if (_restCached) return;
            for (int i = 0; i < 26; i++)
            {
                if (keys[i] != null)
                    _keyRestPos[i] = keys[i].localPosition;
            }
            if (rotorSpindlePivot != null) _spindleRestPos = rotorSpindlePivot.localPosition;
            if (switchLampDeckRight != null) _deckRightRestPos = switchLampDeckRight.localPosition;
            if (switchLampDeckLeft != null) _deckLeftRestPos = switchLampDeckLeft.localPosition;
            if (switchRotorCoverLatch != null) _latchRestPos = switchRotorCoverLatch.localPosition;
            _restCached = true;
        }

        // --- Rotors, Naval Wheel Swapping, Spindle & Keys ---

        public void SetRotorStep(int rotorIndex, int step0To25, bool playAudio = false)
        {
            if (rotorIndex < 0 || rotorIndex >= rotors.Length || rotors[rotorIndex] == null) return;
            int step = ((step0To25 % 26) + 26) % 26;
            rotorSteps[rotorIndex] = step;
            float angleX = step * (360f / 26f);
            rotors[rotorIndex].localRotation = Quaternion.Euler(angleX, 0f, 0f);
            if (playAudio && audioRotors != null && rotorStepClip != null)
                audioRotors.PlayOneShot(rotorStepClip);
        }

        /// <summary>
        /// Mechanical Kriegsmarine Enigma M4 4-wheel stepping with historical double-step and naval dual-notch (VI/VII/VIII) support.
        /// Slot 3 (Beta/Gamma) remains stationary per M4 mechanics.
        /// </summary>
        public void StepMechanism(bool playAudio = false)
        {
            if (IsLampDeckRemoved || SpindleIsRaised() || !JointIsClosed(rotorCoverPivot)) return;
            bool notch0 = IsAtTurnover(0);
            bool notch1 = IsAtTurnover(1);

            if (notch1)
            {
                SetRotorStep(1, rotorSteps[1] + 1, false);
                SetRotorStep(2, rotorSteps[2] + 1, false);
            }
            else if (notch0)
            {
                SetRotorStep(1, rotorSteps[1] + 1, false);
            }
            SetRotorStep(0, rotorSteps[0] + 1, playAudio);
        }

        private bool IsAtTurnover(int slot)
        {
            int[] notches = GetTurnoverIndices(installedRotorTypes[slot]);
            int cur = ((rotorSteps[slot] % 26) + 26) % 26;
            for (int i = 0; i < notches.Length; i++)
            {
                if (cur == notches[i]) return true;
            }
            return false;
        }

        public void InstallNavalRotor(int slotIndex0To3, GameObject rotorPrefab, NavalRotorType type)
        {
            TryInstallNavalRotor(slotIndex0To3, rotorPrefab, type);
        }

        public bool TryInstallNavalRotor(int slotIndex, GameObject rotorPrefab, NavalRotorType type)
        {
            if (slotIndex < 0 || slotIndex >= rotors.Length || !FitsRotorSlot(slotIndex, type))
                return false;
            for (int i = 0; i < installedRotorTypes.Length; i++)
            {
                if (i != slotIndex && installedRotorTypes[i] == type) return false;
            }

            if (!TryApplyWheelPrefab(rotors[slotIndex], rotorPrefab, "Rotor_" + type))
                return false;

            installedRotorTypes[slotIndex] = type;
            SetRotorStep(slotIndex, rotorSteps[slotIndex]);
            return true;
        }

        /// <summary>Exchanges two installed drums while keeping the selected window letters.</summary>
        public bool TrySwapInstalledRotors(int first, int second)
        {
            if (first < 0 || second < 0 || first >= rotors.Length || second >= rotors.Length || first == second)
                return false;
            NavalRotorType typeA = installedRotorTypes[first];
            NavalRotorType typeB = installedRotorTypes[second];
            if (!FitsRotorSlot(first, typeB) || !FitsRotorSlot(second, typeA) || typeA == typeB ||
                !TryGetWheelViews(rotors[first], out WheelView[] a) ||
                !TryGetWheelViews(rotors[second], out WheelView[] b))
                return false;

            for (int level = 0; level < a.Length; level++)
            {
                if ((a[level].Filter == null) != (b[level].Filter == null))
                    return false;
            }
            for (int level = 0; level < a.Length; level++)
            {
                if (a[level].Filter == null) continue;
                Mesh source = a[level].Filter.sharedMesh;
                Material[] materials = a[level].Renderer.sharedMaterials;
                a[level].Filter.sharedMesh = b[level].Filter.sharedMesh;
                a[level].Renderer.sharedMaterials = b[level].Renderer.sharedMaterials;
                b[level].Filter.sharedMesh = source;
                b[level].Renderer.sharedMaterials = materials;
            }
            installedRotorTypes[first] = typeB;
            installedRotorTypes[second] = typeA;
            int firstRing = ringSettings[first];
            ringSettings[first] = ringSettings[second];
            ringSettings[second] = firstRing;
            return true;
        }

        public void InstallNavalReflector(GameObject ukwPrefab, NavalReflectorType type)
        {
            TryInstallNavalReflector(ukwPrefab, type);
        }

        public bool TryInstallNavalReflector(GameObject ukwPrefab, NavalReflectorType type)
        {
            if ((type != NavalReflectorType.UKW_B_Dunn && type != NavalReflectorType.UKW_C_Dunn) ||
                !TryApplyWheelPrefab(ukwReflectorMesh, ukwPrefab, type.ToString()))
                return false;
            installedReflectorType = type;
            return true;
        }

        private static bool FitsRotorSlot(int index, NavalRotorType type)
        {
            int value = (int)type;
            return index == 3
                ? type == NavalRotorType.Beta || type == NavalRotorType.Gamma
                : value >= (int)NavalRotorType.I && value <= (int)NavalRotorType.VIII;
        }

        private struct WheelView
        {
            public MeshFilter Filter;
            public MeshRenderer Renderer;
        }

        private bool TryGetWheelViews(Transform target, out WheelView[] views)
        {
            views = new WheelView[3];
            if (!TryGetWheelView(target, out views[0])) return false;
            for (int level = 1; level < views.Length; level++)
            {
                Transform root = transform.Find("Enigma_M4_LOD" + level);
                if (root == null) continue;
                foreach (KeyValuePair<Transform, Transform> pose in _lodPoses)
                {
                    if (pose.Key != target || pose.Value == null || !pose.Value.IsChildOf(root)) continue;
                    TryGetWheelView(pose.Value, out views[level]);
                    break;
                }
                if (views[level].Filter == null) return false;
            }
            return true;
        }

        private static bool TryGetWheelView(Transform node, out WheelView view)
        {
            view = default(WheelView);
            if (node == null) return false;
            MeshFilter filter = node.GetComponent<MeshFilter>();
            MeshRenderer renderer = node.GetComponent<MeshRenderer>();
            if (filter == null || filter.sharedMesh == null || renderer == null) return false;
            view = new WheelView { Filter = filter, Renderer = renderer };
            return true;
        }

        private bool TryApplyWheelPrefab(Transform target, GameObject prefab, string expectedName)
        {
            if (prefab == null ||
                (prefab.name != expectedName && prefab.name != expectedName + "(Clone)") ||
                !TryGetWheelViews(target, out WheelView[] targets))
                return false;

            MeshRenderer renderer = prefab.GetComponentInChildren<MeshRenderer>(true);
            if (renderer == null || renderer.sharedMaterial == null) return false;
            Material[] materials = renderer.sharedMaterials;
            var meshes = new Mesh[targets.Length];
            for (int level = 0; level < targets.Length; level++)
            {
                if (targets[level].Filter == null) continue;
                Transform variant = prefab.transform.Find("Installed_LOD" + level);
                MeshFilter filter = variant != null ? variant.GetComponent<MeshFilter>() : null;
                if (filter == null || filter.sharedMesh == null) return false;
                meshes[level] = filter.sharedMesh;
            }

            // Apply only after all LODs have been validated, preserving each existing renderer.
            for (int level = 0; level < targets.Length; level++)
            {
                if (targets[level].Filter == null) continue;
                targets[level].Filter.sharedMesh = meshes[level];
                targets[level].Renderer.sharedMaterials = materials;
            }
            return true;
        }

        public void SetRotorCoverOpen(float open01, bool playAudio = false)
        {
            TrySetRotorCoverOpen(open01, playAudio);
        }

        public bool TrySetRotorCoverOpen(float open01, bool playAudio = false)
        {
            float clamped = Mathf.Clamp01(open01);
            if (rotorCoverPivot == null ||
                (clamped > 0f && !CanAccessMachine()) ||
                (clamped < 1f && SpindleIsRaised()))
                return false;

            rotorCoverPivot.localRotation = Quaternion.Euler(-RotorCoverOpenAngle * clamped, 0f, 0f);
            SetRotorCoverLatch(clamped > 0.02f, playAudio: false);
            if (playAudio && audioLid != null && lidLatchClip != null)
                audioLid.PlayOneShot(lidLatchClip);
            return true;
        }

        public void SetSpindleExtracted(float extract01)
        {
            TrySetSpindleExtracted(extract01);
        }

        public bool TrySetSpindleExtracted(float extract01)
        {
            float clamped = Mathf.Clamp01(extract01);
            if (rotorSpindlePivot == null ||
                (clamped > 0f && (!CanAccessMachine() ||
                                  !JointIsFullyOpen(rotorCoverPivot, RotorCoverOpenAngle))))
                return false;

            if (!_restCached) CacheRestTransforms();
            rotorSpindlePivot.localPosition = _spindleRestPos + Vector3.up * (SpindleTravel * clamped);
            return true;
        }

        public bool IsSpindleRaised => SpindleIsRaised();

        private bool SpindleIsRaised() =>
            _restCached && rotorSpindlePivot != null &&
            (rotorSpindlePivot.localPosition - _spindleRestPos).sqrMagnitude > SpindleTolerance * SpindleTolerance;

        private static bool JointIsClosed(Transform joint) =>
            joint == null || Quaternion.Angle(joint.localRotation, Quaternion.identity) <= JointToleranceDegrees;

        private static bool JointIsFullyOpen(Transform joint, float openAngle) =>
            joint != null && Quaternion.Angle(joint.localRotation, Quaternion.Euler(-openAngle, 0f, 0f)) <= JointToleranceDegrees;

        public void SetKeyPressed(char letter, bool pressed, bool playAudio = false)
        {
            int idx = QwertzuOrder.IndexOf(char.ToUpperInvariant(letter));
            if (idx < 0 || keys[idx] == null) return;
            if (pressed && (IsLampDeckRemoved || SpindleIsRaised() || !JointIsClosed(rotorCoverPivot))) return;
            if (!_restCached) CacheRestTransforms();
            keys[idx].localPosition = _keyRestPos[idx] + (pressed ? new Vector3(0f, -0.0045f, 0f) : Vector3.zero);
            if (pressed && playAudio && audioKeys != null && keyPressClip != null)
                audioKeys.PlayOneShot(keyPressClip);
        }

        public void SetLidOpen(float open01, bool playAudio = false)
        {
            TrySetLidOpen(open01, playAudio);
        }

        public bool TrySetLidOpen(float open01, bool playAudio = false)
        {
            float clamped = Mathf.Clamp01(open01);
            if (lidPivot == null || IsLidDetached ||
                (clamped < 1f && (!JointIsClosed(rotorCoverPivot) || SpindleIsRaised() || IsLampDeckRemoved)))
                return false;

            lidPivot.localRotation = Quaternion.Euler(-LidOpenAngle * clamped, 0f, 0f);
            if (playAudio && audioLid != null && lidLatchClip != null)
                audioLid.PlayOneShot(lidLatchClip);
            return true;
        }

        /// <summary>Removes the open lid from the machine's three LODs. The host can position the separate lid asset.</summary>
        public bool TrySetLidDetached(bool detached)
        {
            if (lidPivot == null || !JointIsFullyOpen(lidPivot, LidOpenAngle) ||
                (!detached && (!JointIsClosed(rotorCoverPivot) || IsLampDeckRemoved)))
                return false;

            IsLidDetached = detached;
            SetAssemblyVisible(lidPivot, !detached);
            return true;
        }

        /// <summary>Removes or reinserts the lamp panel after both fasteners have been released.</summary>
        public bool TrySetLampDeckRemoved(bool removed)
        {
            if (lampDeckPivot == null || !CanAccessMachine() || !JointIsClosed(rotorCoverPivot) ||
                !_lampDeckUnlockedLeft || !_lampDeckUnlockedRight)
                return false;

            IsLampDeckRemoved = removed;
            SetAssemblyVisible(lampDeckPivot, !removed);
            ClearAllLamps();
            return true;
        }

        private bool CanAccessMachine() => IsLidDetached || JointIsFullyOpen(lidPivot, LidOpenAngle);

        private void SetAssemblyVisible(Transform root, bool visible)
        {
            root.gameObject.SetActive(visible);
            foreach (KeyValuePair<Transform, Transform> pose in _lodPoses)
            {
                if (pose.Key == root && pose.Value != null)
                    pose.Value.gameObject.SetActive(visible);
            }
        }

        public void SetSteckerDoorOpen(float open01, bool playAudio = false)
        {
            if (steckerDoorPivot != null)
                steckerDoorPivot.localRotation = Quaternion.Euler(Mathf.Lerp(0f, 90f, Mathf.Clamp01(open01)), 0f, 0f);
            if (playAudio && audioLid != null && lidLatchClip != null)
                audioLid.PlayOneShot(lidLatchClip);
        }

        // --- Top Deck Switches & External 4V Plug ---

        public void SetPower4V(PowerSourceMode mode, bool playAudio = false)
        {
            CurrentPower = mode;
            if (switchPower4V != null)
                switchPower4V.localRotation = Quaternion.Euler((int)mode * 28f, 0f, 0f);
            if (playAudio && audioSwitches != null && switchClickClip != null)
                audioSwitches.PlayOneShot(switchClickClip);
            RefreshActiveLamp();
        }

        public void SetBatterySelector(BatterySelectorMode mode, bool playAudio = false)
        {
            CurrentSelector = mode;
            if (switchDimmerRheostat != null)
                switchDimmerRheostat.localRotation = Quaternion.Euler(0f, SelectorAnglesY[(int)mode], 0f);
            if (playAudio && audioSwitches != null && switchClickClip != null)
                audioSwitches.PlayOneShot(switchClickClip);
            RefreshActiveLamp();
        }

        public void SetExternal4VPlugged(bool plugged)
        {
            IsExternal4VPlugged = plugged;
            if (external4VPlug != null)
            {
                if (plugged && power4VSocket != null)
                {
                    external4VPlug.transform.SetParent(power4VSocket, false);
                    external4VPlug.transform.localPosition = Vector3.zero;
                    external4VPlug.transform.localRotation = Quaternion.identity;
                }
                external4VPlug.SetActive(plugged);
            }
            RefreshActiveLamp();
        }

        public void SetLampDeckKnob(bool isRightKnob, bool pressedAndUnlocked, bool playAudio = false)
        {
            Transform knob = isRightKnob ? switchLampDeckRight : switchLampDeckLeft;
            if (knob == null || IsLampDeckRemoved || !CanAccessMachine()) return;
            if (!_restCached) CacheRestTransforms();
            if (isRightKnob) _lampDeckUnlockedRight = pressedAndUnlocked;
            else _lampDeckUnlockedLeft = pressedAndUnlocked;
            Vector3 rest = isRightKnob ? _deckRightRestPos : _deckLeftRestPos;
            float yaw = pressedAndUnlocked ? (isRightKnob ? 90f : -90f) : 0f;
            knob.localPosition = rest + (pressedAndUnlocked ? new Vector3(0f, -0.0035f, 0f) : Vector3.zero);
            knob.localRotation = Quaternion.Euler(0f, yaw, 0f);
            if (playAudio && audioSwitches != null && switchClickClip != null)
                audioSwitches.PlayOneShot(switchClickClip);
        }

        public void SetRotorCoverLatch(bool released, bool playAudio = false)
        {
            if (switchRotorCoverLatch == null) return;
            if (!_restCached) CacheRestTransforms();
            switchRotorCoverLatch.localPosition = _latchRestPos + (released ? new Vector3(0f, -0.0030f, 0f) : Vector3.zero);
            switchRotorCoverLatch.localRotation = Quaternion.Euler(0f, released ? 90f : 0f, 0f);
            if (playAudio && audioSwitches != null && switchClickClip != null)
                audioSwitches.PlayOneShot(switchClickClip);
        }

        // --- Lampboard Illumination (MaterialPropertyBlock strictly on Slot 0) ---

        public void LightLamp(char letter)
        {
            LightLamp(QwertzuOrder.IndexOf(char.ToUpperInvariant(letter)));
        }

        public void LightLamp(int lampIndex)
        {
            _activeLampIndex = (lampIndex >= 0 && lampIndex < lamps.Length) ? lampIndex : -1;
            RefreshActiveLamp();
        }

        public void ClearAllLamps()
        {
            _activeLampIndex = -1;
            RefreshActiveLamp();
        }

        public float EvaluatePowerGain()
        {
            if (CurrentPower == PowerSourceMode.Off || CurrentSelector == BatterySelectorMode.Aus)
                return 0f;

            if (CurrentPower == PowerSourceMode.InternalBattery4V)
            {
                if (CurrentSelector == BatterySelectorMode.Hell) return 1.0f;
                if (CurrentSelector == BatterySelectorMode.Dunkel) return 0.35f;
                return 0f;
            }

            if (CurrentSelector == BatterySelectorMode.Sammler4V)
                return IsExternal4VPlugged ? 1.0f : 0f;
            if (CurrentSelector == BatterySelectorMode.Dunkel) return 0.35f;
            if (CurrentSelector == BatterySelectorMode.Hell) return 1.0f;
            return 0f;
        }

        private void RefreshActiveLamp()
        {
            if (_mpb == null) _mpb = new MaterialPropertyBlock();
            float gain = EvaluatePowerGain();
            Color hdr = warmFilamentColor * (maxHdrIntensity * gain);

            ApplyLampEmission(lamps, hdr);
            foreach (Renderer[] visualLamps in _lodLamps)
                ApplyLampEmission(visualLamps, hdr);
        }

        private void ApplyLampEmission(Renderer[] renderers, Color hdr)
        {
            for (int i = 0; i < renderers.Length; i++)
            {
                Renderer lamp = renderers[i];
                if (lamp == null) continue;
                lamp.GetPropertyBlock(_mpb, 0);
                _mpb.SetColor(EmissionColorId, i == _activeLampIndex ? hdr : Color.black);
                lamp.SetPropertyBlock(_mpb, 0);
            }
        }
    }
}
