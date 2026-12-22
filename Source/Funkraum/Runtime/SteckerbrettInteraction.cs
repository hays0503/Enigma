using UnityEngine;

namespace UBOAT.Mods.EnigmaM4
{
    [DisallowMultipleComponent]
    public sealed class SteckerbrettInteraction : MonoBehaviour
    {
        public SteckerbrettPatchManager patch;
        public EnigmaM4Controller machine;
        public AudioClip insertClip;
        public AudioClip pullClip;
        public AudioClip rejectClip;
        private char _dragOrigin;

        private const float MaxPointerDistance = 2f;
        private const float DoorSeconds = 0.24f;
        private static readonly int TintId = Shader.PropertyToID("_Color");
        private readonly RaycastHit[] _hits = new RaycastHit[32];
        private Transform _pointerPlane;
        private Renderer _hover;
        private MaterialPropertyBlock _block;
        private float _doorTarget = -1f;
        private float _opening;
        internal bool DoorClosed => _doorTarget < 0f && _opening == 0f;
        internal bool DoorOpen => _doorTarget < 0f && _opening == 1f;

        private void Awake()
        {
            if (patch == null) patch = GetComponent<SteckerbrettPatchManager>();
            if (machine == null) machine = GetComponent<EnigmaM4Controller>();
            if (machine != null && machine.steckerDoorPivot == null) machine.AutoBindFromHierarchy();
            foreach (Transform node in GetComponentsInChildren<Transform>(true))
            {
                if (node.name != "Stecker_Cable_Guides") continue;
                _pointerPlane = node.Find("Stecker_Pointer_Plane");
                break;
            }
        }

        private void OnDisable()
        {
            ClearHover();
            if (patch != null) patch.CancelPatch();
        }

        public void ClearHover()
        {
            SetHover(null, false);
        }

        public void ResetDoorAnimation()
        {
            _doorTarget = -1f;
            _opening = 0f;
            _dragOrigin = '\0';
            ClearHover();
        }

        private void Update()
        {
            if (machine == null || machine.steckerDoorPivot == null || patch == null) return;
            if (_doorTarget >= 0f)
            {
                _opening = Mathf.MoveTowards(_opening, _doorTarget, Time.unscaledDeltaTime / DoorSeconds);
                machine.SetSteckerDoorOpen(Mathf.SmoothStep(0f, 1f, _opening));
                if (_opening == _doorTarget) _doorTarget = -1f;
            }
        }

        // The host can supply its gameplay camera ray and click state instead of using Unity's mouse directly.
        public bool HandlePointer(Ray ray, bool click)
        {
            if (!isActiveAndEnabled || patch == null || machine == null || machine.steckerDoorPivot == null)
                return false;
            bool doorOpen = DoorOpen;
            int mask = 1 << gameObject.layer;
            int count = Physics.RaycastNonAlloc(ray, _hits, MaxPointerDistance, mask, QueryTriggerInteraction.Collide);
            Transform nearest = null;
            float distance = float.PositiveInfinity;
            for (int i = 0; i < count; i++)
            {
                Transform node = _hits[i].transform;
                if (!node.IsChildOf(transform) || _hits[i].distance >= distance) continue;
                if (node.name != "Stecker_Door_Handle" && Vector3.Dot(ray.direction, transform.forward) >= 0f) continue;
                if (node.name != "Stecker_Door_Handle" && !node.name.StartsWith("Stecker_Socket_", System.StringComparison.Ordinal))
                    continue;
                nearest = node;
                distance = _hits[i].distance;
            }
            if (nearest != null && distance > 0.003f &&
                Physics.Raycast(ray, out RaycastHit solidHit, distance - 0.003f, mask, QueryTriggerInteraction.Ignore) &&
                !solidHit.transform.IsChildOf(nearest))
            {
                nearest = null;
            }

            if (nearest != null && nearest.name == "Stecker_Door_Handle")
            {
                SetHover(null, false);
                if (click) ToggleDoor();
                return click;
            }
            if (!doorOpen)
            {
                if (patch.IsHoldingPlug) patch.CancelPatch();
                SetHover(null, false);
                return false;
            }

            if (patch.IsHoldingPlug && _pointerPlane != null)
            {
                var plane = new Plane(_pointerPlane.forward, _pointerPlane.position);
                if (plane.Raycast(ray, out float enter) && enter < MaxPointerDistance)
                {
                    Vector3 local = transform.InverseTransformPoint(ray.GetPoint(enter));
                    local.x = Mathf.Clamp(local.x, -0.126f, 0.126f);
                    local.y = Mathf.Clamp(local.y, 0.043f, 0.107f);
                    patch.MoveHeldPlug(local);
                }
            }

            if (nearest == null)
            {
                SetHover(null, false);
                return false;
            }
            char letter = nearest.name[nearest.name.Length - 1];
            SetHover(nearest.Find("Stecker_Hover")?.GetComponent<Renderer>(),
                !patch.IsHoldingPlug || patch.CanSnap(letter));
            // Support natural click-drag-release onto a second socket in addition to click-click.
            if (!click && patch.IsHoldingPlug && _dragOrigin != '\0' && letter != _dragOrigin && Input.GetMouseButtonUp(0))
            {
                _dragOrigin = '\0';
                bool snapped = patch.SnapPatch(letter);
                AudioClip releaseCue = snapped ? insertClip : rejectClip;
                EnigmaMod.UI.FunkraumAudio.Play(machine.audioSwitches, releaseCue);
                return snapped;
            }
            if (!click) return false;
            bool held = patch.IsHoldingPlug;
            bool succeeded = held ? patch.SnapPatch(letter) : patch.BeginPatch(letter);
            _dragOrigin = (!held && succeeded) ? letter : '\0';
            AudioClip cue = succeeded ? (held ? insertClip : pullClip) : rejectClip;
            EnigmaMod.UI.FunkraumAudio.Play(machine.audioSwitches, cue);
            return succeeded;
        }

        public void ToggleDoor()
        {
            if (machine == null || machine.steckerDoorPivot == null) return;
            if (_doorTarget < 0f)
                _opening = Quaternion.Angle(Quaternion.identity, machine.steckerDoorPivot.localRotation) / 90f;
            _doorTarget = (_doorTarget >= 0f ? _doorTarget : _opening) < 0.5f ? 1f : 0f;
            if (_doorTarget == 0f && patch != null) patch.CancelPatch();
            EnigmaMod.UI.FunkraumAudio.Play(machine.audioLid, machine.lidLatchClip, .6f);
        }

        private void SetHover(Renderer next, bool valid)
        {
            if (_hover != null && _hover != next) _hover.enabled = false;
            _hover = next;
            if (_hover == null) return;
            if (_block == null) _block = new MaterialPropertyBlock();
            _block.SetColor(TintId, valid ? new Color(1f, 0.71f, 0.32f) : new Color(0.83f, 0.32f, 0.25f));
            _hover.SetPropertyBlock(_block);
            _hover.enabled = true;
        }
    }
}
