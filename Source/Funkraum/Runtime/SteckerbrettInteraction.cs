using UnityEngine;

namespace UBOAT.Mods.EnigmaM4
{
    [DisallowMultipleComponent]
    public sealed class SteckerbrettInteraction : MonoBehaviour
    {
        public SteckerbrettPatchManager patch;
        public EnigmaM4Controller machine;
        public Camera inputCamera;
        public AudioClip insertClip;
        public AudioClip pullClip;

        private const float MaxPointerDistance = 2f;
        private const float DoorSeconds = 0.24f;
        private static readonly int TintId = Shader.PropertyToID("_Color");
        private readonly RaycastHit[] _hits = new RaycastHit[32];
        private Transform _pointerPlane;
        private Renderer _hover;
        private MaterialPropertyBlock _block;
        private float _doorTarget = -1f;
        private float _opening;

        private void Awake()
        {
            if (patch == null) patch = GetComponent<SteckerbrettPatchManager>();
            if (machine == null) machine = GetComponent<EnigmaM4Controller>();
            if (machine != null && machine.steckerDoorPivot == null) machine.AutoBindFromHierarchy();
            Transform lod0 = transform.Find("Enigma_M4_LOD0");
            Transform guides = lod0 == null ? null :
                lod0.Find("Stecker_Cable_Guides") ?? lod0.Find("Enigma_M4_Root/Stecker_Cable_Guides");
            if (guides != null) _pointerPlane = guides.Find("Stecker_Pointer_Plane");
        }

        private void OnDisable()
        {
            SetHover(null, false);
            if (patch != null) patch.CancelPatch();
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
            if (inputCamera == null) return;
            if (Input.GetKeyDown(KeyCode.Escape) || Input.GetMouseButtonDown(1)) patch.CancelPatch();
            if (Input.GetKeyDown(KeyCode.Delete)) patch.RemoveHeldCable();
            HandlePointer(inputCamera.ScreenPointToRay(Input.mousePosition), Input.GetMouseButtonDown(0));
        }

        // The host can supply its gameplay camera ray and click state instead of using Unity's mouse directly.
        public bool HandlePointer(Ray ray, bool click)
        {
            if (!isActiveAndEnabled || patch == null || machine == null || machine.steckerDoorPivot == null)
                return false;
            bool doorOpen = Quaternion.Angle(Quaternion.identity, machine.steckerDoorPivot.localRotation) >= 84f;
            int count = Physics.RaycastNonAlloc(ray, _hits, MaxPointerDistance, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Collide);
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
            if (!click) return false;
            bool held = patch.IsHoldingPlug;
            bool succeeded = held ? patch.SnapPatch(letter) : patch.BeginPatch(letter);
            AudioClip cue = held ? insertClip : pullClip;
            if (succeeded && cue != null && machine.audioSwitches != null) machine.audioSwitches.PlayOneShot(cue);
            return succeeded;
        }

        public void ToggleDoor()
        {
            if (machine == null || machine.steckerDoorPivot == null) return;
            if (_doorTarget < 0f)
                _opening = Quaternion.Angle(Quaternion.identity, machine.steckerDoorPivot.localRotation) / 90f;
            _doorTarget = (_doorTarget >= 0f ? _doorTarget : _opening) < 0.5f ? 1f : 0f;
            if (_doorTarget == 0f && patch != null) patch.CancelPatch();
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
