using System;
using EnigmaMod.UI;
using System.Collections.Generic;
using UnityEngine;

namespace UBOAT.Mods.EnigmaM4
{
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
    /// Runtime controller for the Kriegsmarine Enigma UBOAT assets: the three-rotor M3
    /// (fixed full-width UKW) and the four-rotor M4. The machine type follows from the bound
    /// hierarchy (Rotor_04_Left and UKW_B_Dunn exist only on the M4).
    /// Drives interchangeable naval cipher wheels (I-VIII; on the M4 also Beta, Gamma, UKW B/C dunn),
    /// openable RotorCover_Pivot (-88 deg) and removable Rotor_Spindle_Pivot,
    /// QWERTZU keys, E10 lamps (Slot 0 MaterialPropertyBlock), 5 switches, 4V socket, and 3D audio anchors.
    /// </summary>
    public class EnigmaM4Controller : MonoBehaviour
    {
        public const string QwertzuOrder = "QWERTZUIOASDFGHJKPYXCVBNML";
        private static readonly int EmissionColorId = Shader.PropertyToID("_EmissionColor");
        internal float LidOpenAngle { get; set; } = 102f;
        private const float RotorCoverOpenAngle = 88f;
        private float EffectiveRotorCoverOpenAngle => Mathf.Min(RotorCoverOpenAngle, Mathf.Max(45f, LidOpenAngle - 4f));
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
        public Transform[] rotors = new Transform[4];   // Rotor_01_Right .. Rotor_04_Left (M3: .. Rotor_03_MidLeft)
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

        [Header("Top Deck Controls & External 4V Socket")]
        public Transform switchLampDeckRight;
        public Transform switchLampDeckLeft;
        public Transform switchRotorCoverLatch;
        public Transform switchRotorCoverLatchRight;    // M3 only: the cover's second lock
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
        public AudioClip metalCoverClip;
        public AudioClip spindleClip;

        [Header("Emission Tuning (Funkraum HDR)")]
        public Color warmFilamentColor = new Color(1.0f, 0.659f, 0.204f, 1.0f); // #FFA834
        [Range(0.5f, 6.0f)] public float maxHdrIntensity = 3.2f;

        private readonly Vector3[] _keyRestPos = new Vector3[26];
        private readonly float[] _keyTarget = new float[26];
        private readonly float[] _keyCurrent = new float[26];
        private readonly float[] _lampGlow = new float[26];
        private readonly float[] _rotorDisplayAngle = new float[4];
        private Vector3 _spindleRestPos;
        private Vector3 _deckRightRestPos;
        private Vector3 _deckLeftRestPos;
        private Vector3 _latchRestPos;
        private Vector3 _latchRightRestPos;
        private float _lidTarget, _lidCurrent;
        private float _coverTarget, _coverCurrent;
        private float _spindleTarget, _spindleCurrent;
        private float _knobLeftTarget, _knobLeftCurrent;
        private float _knobRightTarget, _knobRightCurrent;
        private float _latchTarget, _latchCurrent;
        private bool _restCached;
        private MaterialPropertyBlock _mpb;
        private Vector3 _lidRestPos, _lampDeckRestPos;
        private float _lidLift, _deckLift, _plugLift = 1f;
        private readonly float[] _ringKick = new float[4];
        private readonly bool[] _returnBeforePress = new bool[26];

        public bool IsLidDetached { get; private set; }
        public bool IsLampDeckRemoved { get; private set; }
        public bool IsExternal4VPlugged { get; private set; } = false;
        /// <summary>True for the M4 (Zusatzwalze + thin reflector), false for the three-rotor M3.</summary>
        public bool IsFourRotor => rotors.Length == 4;
        public bool IsLidOpenTarget => _lidTarget >= 0.5f;
        public bool IsRotorCoverOpenTarget => _coverTarget >= 0.5f;
        private int _activeLampIndex = -1;

        internal bool LidAccessible => _lidLift == (IsLidDetached ? 1f : 0f) &&
            _lidTarget == 1f && _lidCurrent == 1f && JointIsFullyOpen(lidPivot, LidOpenAngle);
        internal bool CoverClosed => _coverCurrent == 0f && _coverTarget == 0f && JointIsClosed(rotorCoverPivot);
        internal bool SpindleReady => _spindleTarget == 1f && _spindleCurrent == 1f;
        internal bool DeckSeated => !IsLampDeckRemoved && _deckLift == 0f;
        internal bool PlugClear => !IsExternal4VPlugged && _plugLift == 1f;
        internal bool LeftUnlocked => _knobLeftTarget != 0f;
        internal bool RightUnlocked => _knobRightTarget != 0f;
        internal bool DeckLocked => !LeftUnlocked && !RightUnlocked && _knobLeftCurrent == 0f && _knobRightCurrent == 0f;

        internal void ResetCase()
        {
            IsLidDetached = IsLampDeckRemoved = IsExternal4VPlugged = false;
            _lidTarget = _coverTarget = _spindleTarget = _latchTarget = 0f;
            _knobLeftTarget = _knobRightTarget = 0f;
            _activeLampIndex = -1;
            Array.Clear(_keyTarget, 0, _keyTarget.Length);
            SetSteckerDoorOpen(0f);
            SnapAnimations();
        }

        // The installed wheel is a single mesh. Show the detent moving without
        // changing the window position or stepping the cipher during ring setup.
        internal Quaternion WheelRotation(int slot) => Quaternion.Euler(_rotorDisplayAngle[slot], 0f, 0f);

        internal void NudgeRing(int slot, bool reverse)
        {
            _ringKick[slot] = reverse ? -1f : 1f;
        }

        public void SnapAnimations()
        {
            if (!_restCached) CacheRestTransforms();
            Array.Clear(_returnBeforePress, 0, _returnBeforePress.Length);
            Array.Clear(_ringKick, 0, _ringKick.Length);
            _lidLift = IsLidDetached ? 1f : 0f;
            _deckLift = IsLampDeckRemoved ? 1f : 0f;
            _plugLift = IsExternal4VPlugged ? 0f : 1f;
            ApplyRemovals();
            _lidCurrent = _lidTarget;
            _coverCurrent = _coverTarget;
            _spindleCurrent = _spindleTarget;
            _knobLeftCurrent = _knobLeftTarget;
            _knobRightCurrent = _knobRightTarget;
            _latchCurrent = _latchTarget;
            for (int i = 0; i < 26; i++)
            {
                _keyCurrent[i] = _keyTarget[i];
                if (keys[i] != null) keys[i].localPosition = _keyRestPos[i] + Vector3.down * (0.0045f * _keyCurrent[i]);
                _lampGlow[i] = i == _activeLampIndex ? 1f : 0f;
            }
            for (int i = 0; i < rotors.Length && i < _rotorDisplayAngle.Length; i++)
            {
                _rotorDisplayAngle[i] = WheelAngle(rotorSteps[i]);
                if (rotors[i] != null) rotors[i].localRotation = Quaternion.Euler(_rotorDisplayAngle[i], 0f, 0f);
            }
            ApplyAnimatedJoints();
            RefreshActiveLamp();
        }

        private void Update()
        {
            if (!_restCached) return;
            float dt = Time.unscaledDeltaTime;
            bool moving = StepFloat(ref _lidLift, IsLidDetached ? 1f : 0f, dt / .20f);
            moving |= StepFloat(ref _deckLift, IsLampDeckRemoved ? 1f : 0f, dt / .18f);
            moving |= StepFloat(ref _plugLift, IsExternal4VPlugged ? 0f : 1f, dt / .12f);
            if (moving) ApplyRemovals();
            bool dirtyJoints = false;
            dirtyJoints |= StepFloat(ref _lidCurrent, _lidTarget, dt / 0.26f);
            dirtyJoints |= StepFloat(ref _coverCurrent, _coverTarget, dt / 0.22f);
            dirtyJoints |= StepFloat(ref _spindleCurrent, _spindleTarget, dt / 0.22f);
            dirtyJoints |= StepFloat(ref _knobLeftCurrent, _knobLeftTarget, dt / 0.12f);
            dirtyJoints |= StepFloat(ref _knobRightCurrent, _knobRightTarget, dt / 0.12f);
            dirtyJoints |= StepFloat(ref _latchCurrent, _latchTarget, dt / 0.10f);
            if (dirtyJoints) ApplyAnimatedJoints();

            for (int i = 0; i < 26; i++)
            {
                if (keys[i] == null) continue;
                float target = _returnBeforePress[i] ? 0f : _keyTarget[i];
                float seconds = _returnBeforePress[i] ? .032f : target > _keyCurrent[i] ? .04f : .09f;
                if (StepFloat(ref _keyCurrent[i], target, dt / seconds))
                    keys[i].localPosition = _keyRestPos[i] + Vector3.down * (0.0045f * Smooth(_keyCurrent[i]));
                if (_keyCurrent[i] == 0f) _returnBeforePress[i] = false;
            }

            for (int i = 0; i < rotors.Length && i < _rotorDisplayAngle.Length; i++)
            {
                if (rotors[i] == null) continue;
                float targetDeg = WheelAngle(rotorSteps[i]);
                float nextDeg = Mathf.MoveTowardsAngle(_rotorDisplayAngle[i], targetDeg, dt * 190f);
                if (_ringKick[i] != 0f || Mathf.Abs(nextDeg - _rotorDisplayAngle[i]) > 0.001f)
                {
                    _rotorDisplayAngle[i] = nextDeg;
                    _ringKick[i] = Mathf.MoveTowards(_ringKick[i], 0f, dt / .14f);
                    float detent = Mathf.Sin(_ringKick[i] * Mathf.PI) * (360f / 26f);
                    rotors[i].localRotation = Quaternion.Euler(nextDeg + detent, 0f, 0f);
                }
            }

            bool lampDirty = false;
            for (int i = 0; i < 26; i++)
            {
                float target = i == _activeLampIndex ? 1f : 0f;
                float rate = target > _lampGlow[i] ? 1f / 0.035f : 1f / 0.20f;
                if (StepFloat(ref _lampGlow[i], target, dt * rate)) lampDirty = true;
            }
            if (lampDirty) RefreshActiveLamp();
        }

        private static bool StepFloat(ref float current, float target, float delta)
        {
            if (current == target) return false;
            current = Mathf.MoveTowards(current, target, delta);
            return true;
        }

        private static float Smooth(float t) => t * t * (3f - 2f * t);

        private void ApplyAnimatedJoints()
        {
            if (lidPivot != null)
                lidPivot.localRotation = Quaternion.Euler(-LidOpenAngle * Smooth(_lidCurrent), 0f, 0f);
            if (rotorCoverPivot != null)
                rotorCoverPivot.localRotation = Quaternion.Euler(-EffectiveRotorCoverOpenAngle * Smooth(_coverCurrent), 0f, 0f);
            if (rotorSpindlePivot != null)
                rotorSpindlePivot.localPosition = _spindleRestPos + Vector3.up * (SpindleTravel * Smooth(_spindleCurrent));
            if (switchLampDeckLeft != null)
            {
                float s = Smooth(_knobLeftCurrent);
                switchLampDeckLeft.localPosition = _deckLeftRestPos + Vector3.down * (0.0035f * s);
                switchLampDeckLeft.localRotation = Quaternion.Euler(0f, -90f * s, 0f);
            }
            if (switchLampDeckRight != null)
            {
                float s = Smooth(_knobRightCurrent);
                switchLampDeckRight.localPosition = _deckRightRestPos + Vector3.down * (0.0035f * s);
                switchLampDeckRight.localRotation = Quaternion.Euler(0f, 90f * s, 0f);
            }
            if (switchRotorCoverLatch != null)
            {
                switchRotorCoverLatch.localPosition = _latchRestPos;
                switchRotorCoverLatch.localRotation = Quaternion.Euler(0f, 90f * Smooth(_latchCurrent), 0f);
            }
            if (switchRotorCoverLatchRight != null)
            {
                switchRotorCoverLatchRight.localPosition = _latchRightRestPos;
                switchRotorCoverLatchRight.localRotation = Quaternion.Euler(0f, 90f * Smooth(_latchCurrent), 0f);
            }
        }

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
            if (lidPivot == null || rotorCoverPivot == null || lamps[0] == null)
                AutoBindFromHierarchy();

            CacheRestTransforms();
            SetExternal4VPlugged(IsExternal4VPlugged);
            for (int i = 0; i < rotors.Length; i++)
                SetRotorStep(i, rotorSteps[i]);
            ClearAllLamps();
            SnapAnimations();
        }

        [ContextMenu("Auto-Bind Hierarchy")]
        public void AutoBindFromHierarchy()
        {
            Dictionary<string, Transform> map = MapHierarchy(transform);

            TryGet(map, "Lid_Pivot", out lidPivot);
            TryGet(map, "RotorCover_Pivot", out rotorCoverPivot);
            TryGet(map, "LampDeck_Pivot", out lampDeckPivot);
            TryGet(map, "Rotor_Spindle_Pivot", out rotorSpindlePivot);
            TryGet(map, "UKW_Reflector_Slot", out ukwReflectorSlot);
            if (ukwReflectorSlot != null && ukwReflectorSlot.childCount > 0)
                ukwReflectorMesh = ukwReflectorSlot.GetChild(0);
            else if (!TryGet(map, "UKW_B_Dunn", out ukwReflectorMesh))
                TryGet(map, "UKW_M3", out ukwReflectorMesh);
            TryGet(map, "Steckerbrett_Door_Pivot", out steckerDoorPivot);

            string[] rotorNames = { "Rotor_01_Right", "Rotor_02_MidRight", "Rotor_03_MidLeft", "Rotor_04_Left" };
            int rotorCount = map.ContainsKey(rotorNames[3]) ? 4 : 3;
            rotors = new Transform[rotorCount];
            for (int i = 0; i < rotorCount; i++)
                TryGet(map, rotorNames[i], out rotors[i]);
            if (installedRotorTypes.Length != rotorCount) Array.Resize(ref installedRotorTypes, rotorCount);
            if (rotorSteps.Length != rotorCount) Array.Resize(ref rotorSteps, rotorCount);
            if (ringSettings.Length != rotorCount) Array.Resize(ref ringSettings, rotorCount);

            for (int i = 0; i < 26; i++)
            {
                char ch = QwertzuOrder[i];
                TryGet(map, "Key_" + ch, out keys[i]);
                if (TryGet(map, "Lamp_" + ch, out Transform lt))
                    lamps[i] = lt.GetComponent<Renderer>();
            }

            TryGet(map, "Switch_LampDeck_Right", out switchLampDeckRight);
            TryGet(map, "Switch_LampDeck_Left", out switchLampDeckLeft);
            TryGet(map, "Switch_RotorCover_Latch", out switchRotorCoverLatch);
            TryGet(map, "Switch_RotorCover_Latch_Right", out switchRotorCoverLatchRight);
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
            if (lidPivot != null) _lidRestPos = lidPivot.localPosition;
            if (lampDeckPivot != null) _lampDeckRestPos = lampDeckPivot.localPosition;
            if (rotorSpindlePivot != null) _spindleRestPos = rotorSpindlePivot.localPosition;
            if (switchLampDeckRight != null) _deckRightRestPos = switchLampDeckRight.localPosition;
            if (switchLampDeckLeft != null) _deckLeftRestPos = switchLampDeckLeft.localPosition;
            if (switchRotorCoverLatch != null) _latchRestPos = switchRotorCoverLatch.localPosition;
            if (switchRotorCoverLatchRight != null) _latchRightRestPos = switchRotorCoverLatchRight.localPosition;
            _restCached = true;
        }

        // --- Rotors, Naval Wheel Swapping, Spindle & Keys ---

        // The printed band on the interchangeable Installed mesh is offset
        // from its pivot. Every slot (M3 and M4) carries that mesh, so one
        // phase aligns the detent with the metal sight, including at Z/A.
        internal static float WheelAngle(int step) => step * (360f / 26f) + 4.6f;

        public void SetRotorStep(int rotorIndex, int step0To25, bool playAudio = false)
        {
            if (rotorIndex < 0 || rotorIndex >= rotors.Length || rotors[rotorIndex] == null) return;
            int step = ((step0To25 % 26) + 26) % 26;
            rotorSteps[rotorIndex] = step;
            if (!Application.isPlaying)
            {
                float angleX = WheelAngle(step);
                if (rotorIndex < _rotorDisplayAngle.Length) _rotorDisplayAngle[rotorIndex] = angleX;
                rotors[rotorIndex].localRotation = Quaternion.Euler(angleX, 0f, 0f);
            }
            if (playAudio) FunkraumAudio.Play(audioRotors, rotorStepClip, 0.9f, 0.06f);
        }

        /// <summary>
        /// Mechanical stepping of the three cipher wheels with historical double-step and naval dual-notch (VI/VII/VIII) support.
        /// On the M4, slot 3 (Beta/Gamma) remains stationary.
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
                !TryGetWheelView(rotors[first], out WheelView a) ||
                !TryGetWheelView(rotors[second], out WheelView b))
                return false;

            Mesh source = a.Filter.sharedMesh;
            Material[] materials = a.Renderer.sharedMaterials;
            a.Filter.sharedMesh = b.Filter.sharedMesh;
            a.Renderer.sharedMaterials = b.Renderer.sharedMaterials;
            b.Filter.sharedMesh = source;
            b.Renderer.sharedMaterials = materials;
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
            // The M3's full-width reflector is fixed (Crypto Museum, Enigma M3: "Fixed (type B or C)").
            if (!IsFourRotor || (type != NavalReflectorType.UKW_B_Dunn && type != NavalReflectorType.UKW_C_Dunn) ||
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
                !TryGetWheelView(target, out WheelView view))
                return false;

            MeshRenderer renderer = prefab.GetComponentInChildren<MeshRenderer>(true);
            if (renderer == null || renderer.sharedMaterial == null) return false;
            Transform variant = prefab.transform.Find("Installed");
            MeshFilter filter = variant != null ? variant.GetComponent<MeshFilter>() : null;
            if (filter == null || filter.sharedMesh == null) return false;

            // Swap mesh and materials on the existing renderer.
            view.Filter.sharedMesh = filter.sharedMesh;
            view.Renderer.sharedMaterials = renderer.sharedMaterials;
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
                (clamped > 0f && (!LidAccessible || !PlugClear || !DeckLocked || !DeckSeated)) ||
                (clamped < 1f && SpindleIsRaised()))
                return false;

            _coverTarget = clamped;
            SetRotorCoverLatch(clamped > 0.02f, playAudio: playAudio);
            if (!Application.isPlaying) { _coverCurrent = clamped; ApplyAnimatedJoints(); }
            if (playAudio) FunkraumAudio.Play(audioLid, metalCoverClip != null ? metalCoverClip : lidLatchClip, 0.85f, 0.04f);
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
                (clamped > 0f && (!LidAccessible || _coverTarget != 1f || _coverCurrent != 1f ||
                                  !JointIsFullyOpen(rotorCoverPivot, EffectiveRotorCoverOpenAngle))))
                return false;

            if (!_restCached) CacheRestTransforms();
            bool changed = !Mathf.Approximately(_spindleTarget, clamped);
            _spindleTarget = clamped;
            if (!Application.isPlaying) { _spindleCurrent = clamped; ApplyAnimatedJoints(); }
            if (changed) FunkraumAudio.Play(audioRotors, spindleClip, 0.85f, 0.04f);
            return true;
        }

        public bool IsSpindleRaised => SpindleIsRaised();

        private bool SpindleIsRaised() =>
            _spindleTarget > 0f || _spindleCurrent > 0f || (_restCached && rotorSpindlePivot != null &&
            (rotorSpindlePivot.localPosition - _spindleRestPos).sqrMagnitude > SpindleTolerance * SpindleTolerance);

        private static bool JointIsClosed(Transform joint) =>
            joint == null || Quaternion.Angle(joint.localRotation, Quaternion.identity) <= JointToleranceDegrees;

        private static bool JointIsFullyOpen(Transform joint, float openAngle) =>
            joint != null && Quaternion.Angle(joint.localRotation, Quaternion.Euler(-openAngle, 0f, 0f)) <= JointToleranceDegrees;

        public void SetKeyPressed(char letter, bool pressed, bool playAudio = false)
        {
            int idx = QwertzuOrder.IndexOf(char.ToUpperInvariant(letter));
            if (idx < 0 || keys[idx] == null) return;
            if (pressed && (!LidAccessible || !DeckSeated || !DeckLocked || SpindleIsRaised() || !CoverClosed)) return;
            if (!_restCached) CacheRestTransforms();
            _returnBeforePress[idx] = pressed && _keyCurrent[idx] > 0f;
            _keyTarget[idx] = pressed ? 1f : 0f;
            if (!Application.isPlaying)
            {
                _keyCurrent[idx] = _keyTarget[idx];
                keys[idx].localPosition = _keyRestPos[idx] + (pressed ? new Vector3(0f, -0.0045f, 0f) : Vector3.zero);
            }
            if (pressed && playAudio) FunkraumAudio.Play(audioKeys, keyPressClip, 0.95f, 0.06f);
            if (!pressed && playAudio) FunkraumAudio.PlayKeyReturn(this);
        }

        public void SetLidOpen(float open01, bool playAudio = false)
        {
            TrySetLidOpen(open01, playAudio);
        }

        public bool TrySetLidOpen(float open01, bool playAudio = false)
        {
            float clamped = Mathf.Clamp01(open01);
            if (lidPivot == null || IsLidDetached || _lidLift != 0f ||
                (clamped < 1f && (!CoverClosed || SpindleIsRaised() || !DeckSeated || !DeckLocked || !PlugClear)))
                return false;

            _lidTarget = clamped;
            if (!Application.isPlaying) { _lidCurrent = clamped; ApplyAnimatedJoints(); }
            if (playAudio) FunkraumAudio.Play(audioLid, lidLatchClip, 0.9f, 0.04f);
            return true;
        }

        /// <summary>Removes the open lid from the machine. The host can position the separate lid asset.</summary>
        public bool TrySetLidDetached(bool detached)
        {
            if (!LidAccessible || !CoverClosed || !DeckSeated || !PlugClear || !DeckLocked)
                return false;

            IsLidDetached = detached;
            if (!Application.isPlaying) SnapAnimations();
            FunkraumAudio.Play(audioLid, lidLatchClip, 0.75f, 0.05f);
            return true;
        }

        /// <summary>Removes or reinserts the lamp panel after both fasteners have been released.</summary>
        public bool TrySetLampDeckRemoved(bool removed)
        {
            if (lampDeckPivot == null || !LidAccessible || !CoverClosed || !PlugClear ||
                !LeftUnlocked || !RightUnlocked || _knobLeftCurrent != 1f || _knobRightCurrent != 1f)
                return false;

            IsLampDeckRemoved = removed;
            if (!Application.isPlaying) SnapAnimations();
            ClearAllLamps();
            FunkraumAudio.Play(audioLid, metalCoverClip != null ? metalCoverClip : lidLatchClip, 0.78f, 0.05f);
            return true;
        }

        private void ApplyRemovals()
        {
            ApplyLift(lidPivot, _lidRestPos, _lidLift, .046f);
            ApplyLift(lampDeckPivot, _lampDeckRestPos, _deckLift, .036f);
            if (external4VPlug != null)
                ApplyLift(external4VPlug.transform, Vector3.zero, _plugLift, .022f);
        }

        private static void ApplyLift(Transform part, Vector3 rest, float lift, float travel)
        {
            if (part == null) return;
            part.localPosition = rest + Vector3.up * (Smooth(lift) * travel);
            if (part.gameObject.activeSelf != (lift < 1f)) part.gameObject.SetActive(lift < 1f);
        }

        public void SetSteckerDoorOpen(float open01, bool playAudio = false)
        {
            if (steckerDoorPivot != null)
                steckerDoorPivot.localRotation = Quaternion.Euler(Mathf.Lerp(0f, 90f, Mathf.Clamp01(open01)), 0f, 0f);
            if (playAudio) FunkraumAudio.Play(audioLid, lidLatchClip);
        }

        // --- Top Deck Switches & External 4V Plug ---

        public void SetExternal4VPlugged(bool plugged)
        {
            IsExternal4VPlugged = plugged;
            if (!Application.isPlaying) _plugLift = plugged ? 0f : 1f;
            if (external4VPlug != null)
                ApplyLift(external4VPlug.transform, Vector3.zero, _plugLift, .022f);
            RefreshActiveLamp();
        }

        public void SetLampDeckKnob(bool isRightKnob, bool pressedAndUnlocked, bool playAudio = false)
        {
            TrySetLampDeckKnob(isRightKnob, pressedAndUnlocked, playAudio);
        }

        internal bool TrySetLampDeckKnob(bool isRightKnob, bool pressedAndUnlocked, bool playAudio = false)
        {
            Transform knob = isRightKnob ? switchLampDeckRight : switchLampDeckLeft;
            if (knob == null || !DeckSeated || !LidAccessible || !CoverClosed || !PlugClear) return false;
            if (!_restCached) CacheRestTransforms();
            if (isRightKnob) _knobRightTarget = pressedAndUnlocked ? 1f : 0f;
            else _knobLeftTarget = pressedAndUnlocked ? 1f : 0f;
            if (!Application.isPlaying) { _knobRightCurrent = _knobRightTarget; _knobLeftCurrent = _knobLeftTarget; ApplyAnimatedJoints(); }
            if (playAudio) FunkraumAudio.Play(audioSwitches, switchClickClip, 0.85f, 0.05f);
            return true;
        }

        public void SetRotorCoverLatch(bool released, bool playAudio = false)
        {
            if (switchRotorCoverLatch == null) return;
            if (!_restCached) CacheRestTransforms();
            _latchTarget = released ? 1f : 0f;
            if (!Application.isPlaying) { _latchCurrent = _latchTarget; ApplyAnimatedJoints(); }
            if (playAudio) FunkraumAudio.Play(audioSwitches, switchClickClip, 0.65f, 0.06f);
        }

        // --- Lampboard Illumination (MaterialPropertyBlock strictly on Slot 0) ---

        public void LightLamp(char letter)
        {
            LightLamp(QwertzuOrder.IndexOf(char.ToUpperInvariant(letter)));
        }

        public void LightLamp(int lampIndex)
        {
            // The M4 shares one painted emission atlas. The old lens cannot
            // keep emitting after the atlas is reused for a different letter.
            if (IsFourRotor && _activeLampIndex >= 0 && _activeLampIndex != lampIndex)
                _lampGlow[_activeLampIndex] = 0f;
            _activeLampIndex = (lampIndex >= 0 && lampIndex < lamps.Length) ? lampIndex : -1;
            RefreshActiveLamp();
        }

        public void ClearAllLamps()
        {
            LightLamp(-1);
        }

        private void RefreshActiveLamp()
        {
            if (_mpb == null) _mpb = new MaterialPropertyBlock();
            // Museum M3/M4: no dimmer or power switch. The lamps run from the internal 4 V battery,
            // or from an external 4 V source when its plug is in the socket ("Stecker heraus" = battery).
            Color hdr = warmFilamentColor * maxHdrIntensity;

            ApplyLampEmission(lamps, hdr);
        }

        private void ApplyLampEmission(Renderer[] renderers, Color hdr)
        {
            for (int i = 0; i < renderers.Length; i++)
            {
                Renderer lamp = renderers[i];
                if (lamp == null) continue;
                float g = Application.isPlaying ? _lampGlow[i] : (i == _activeLampIndex ? 1f : 0f);
                lamp.GetPropertyBlock(_mpb, 0);
                _mpb.SetColor(EmissionColorId, g > 0.002f ? hdr * g : Color.black);
                lamp.SetPropertyBlock(_mpb, 0);
            }
        }
    }
}
