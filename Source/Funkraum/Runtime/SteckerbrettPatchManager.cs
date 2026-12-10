using System;
using System.Collections.Generic;
using UnityEngine;

namespace UBOAT.Mods.EnigmaM4
{
    [Serializable]
    public struct PatchPair
    {
        public char a;
        public char b;

        public PatchPair(char letterA, char letterB)
        {
            a = letterA;
            b = letterB;
        }
    }

    public class SteckerbrettPatchManager : MonoBehaviour
    {
        public const int MaxPairs = 10;
        public GameObject defaultStaticCables;
        public GameObject singlePlugPrefab;
        public Material cableMaterial;
        public Transform socketsGroup;
        public Transform external4VPlugRoot;
        public string startingPatchPairs;
        public List<PatchPair> initialPairs = new List<PatchPair>();

        // A string of pairs such as "AV BS CG" is the format consumed by the mod cipher engine.
        public event Action<string> PatchPairsChanged;
        public event Action<string> CommittedPatchPairsChanged;
        public bool IsHoldingPlug => _heldIndex >= 0;
        public int SocketCount => _sockets.Count;

        private sealed class Cord
        {
            public char A;
            public char B;
        }

        private readonly Dictionary<char, Transform> _sockets = new Dictionary<char, Transform>(26);
        private readonly List<Cord> _cords = new List<Cord>(MaxPairs);
        private readonly List<GameObject> _staticMeshes = new List<GameObject>(3);
        private readonly Mesh[] _plugs = new Mesh[3];
        private readonly Mesh[] _cables = new Mesh[2];
        private readonly Mesh[] _installed = new Mesh[3];
        private readonly CombineInstance[] _plugInstances = new CombineInstance[MaxPairs * 2];
        private readonly SteckerCableGeometry _geometry = new SteckerCableGeometry();
        private readonly Vector3[] _path = new Vector3[11];
        private readonly Vector3[] _farPath = new Vector3[6];
        private Vector3 _attachOffset;
        private Vector3 _laneNear;
        private Vector3 _laneFar;
        private float _leadDepth;
        private int _heldIndex = -1;
        private bool _heldA;
        private bool _newCord;
        private GameObject _heldPlug;
        private LineRenderer _externalCord;
        private Transform _externalStart;
        private Transform _externalEnd;
        private bool _ready;

        private void Awake()
        {
            AutoBindHierarchy();
            if (!string.IsNullOrWhiteSpace(startingPatchPairs))
                TrySetPatchPairs(startingPatchPairs);
            else if (singlePlugPrefab != null && initialPairs != null && initialPairs.Count != 0)
                ApplyPatchPairs(initialPairs.ToArray());
        }

        private void OnDisable()
        {
            CancelPatch();
        }

        private void OnDestroy()
        {
            foreach (Mesh mesh in _plugs)
                if (mesh != null)
                {
                    if (Application.isPlaying) Destroy(mesh);
                    else DestroyImmediate(mesh);
                }
            foreach (Mesh mesh in _cables)
                if (mesh != null)
                {
                    if (Application.isPlaying) Destroy(mesh);
                    else DestroyImmediate(mesh);
                }
        }

        [ContextMenu("Auto-Bind Hierarchy")]
        public void AutoBindHierarchy()
        {
            _staticMeshes.Clear();
            Transform lod0 = transform.Find("Enigma_M4_LOD0");
            foreach (Transform node in GetComponentsInChildren<Transform>(true))
            {
                if (node.name == "Steckerbrett_Cables_Static")
                {
                    _staticMeshes.Add(node.gameObject);
                    if (defaultStaticCables == null) defaultStaticCables = node.gameObject;
                }
                if (socketsGroup == null && node.name == "Steckerbrett_Sockets_Group" &&
                    (lod0 == null || node.IsChildOf(lod0)))
                    socketsGroup = node;
            }

            _sockets.Clear();
            if (socketsGroup == null) return;
            const string prefix = "Stecker_Socket_";
            foreach (Transform node in socketsGroup)
            {
                if (node.name.StartsWith(prefix, StringComparison.Ordinal) && node.name.Length == prefix.Length + 1)
                    _sockets.Add(node.name[prefix.Length], node);
            }
        }

        // The AssetBundle model is stripped of scripts. The mod calls this with its plug prefab asset.
        public bool Initialize(GameObject plugPrefab)
        {
            if (plugPrefab == null) return false;
            if (_ready) return singlePlugPrefab == plugPrefab;
            singlePlugPrefab = plugPrefab;
            AutoBindHierarchy();
            Transform attach = plugPrefab.transform.Find("Cord_Attach");
            Transform guides = socketsGroup == null ? null : socketsGroup.parent.Find("Stecker_Cable_Guides");
            if (guides == null || attach == null || _sockets.Count != 26) return false;
            Transform lead = guides.Find("Stecker_Lead_Top");
            Transform near = guides.Find("Stecker_Lane_Near");
            Transform far = guides.Find("Stecker_Lane_Far");
            if (lead == null || near == null || far == null) return false;
            _attachOffset = attach.localPosition;
            _leadDepth = transform.InverseTransformPoint(lead.position).z;
            _laneNear = transform.InverseTransformPoint(near.position);
            _laneFar = transform.InverseTransformPoint(far.position);

            for (int level = 0; level < 3; level++)
            {
                Transform source = plugPrefab.transform.Find("Installed_LOD" + level);
                Transform target = transform.Find("Stecker_DynamicPlugs_LOD" + level);
                if (source == null || target == null) return false;
                _installed[level] = source.GetComponent<MeshFilter>().sharedMesh;
                if (_installed[level] == null || !_installed[level].isReadable) return false;
            }
            for (int level = 0; level < 2; level++)
            {
                if (transform.Find("Stecker_DynamicCords_LOD" + level) == null) return false;
            }
            for (int level = 0; level < 3; level++)
            {
                _plugs[level] = CreateRenderMesh("Stecker_DynamicPlugs_LOD" + level);
                if (level < 2)
                    _cables[level] = CreateRenderMesh("Stecker_DynamicCords_LOD" + level);
            }
            if (cableMaterial == null)
                cableMaterial = transform.Find("Stecker_DynamicCords_LOD0").GetComponent<Renderer>().sharedMaterial;
            _ready = true;
            return true;
        }

        private Mesh CreateRenderMesh(string name)
        {
            var mesh = new Mesh { name = name };
            mesh.MarkDynamic();
            transform.Find(name).GetComponent<MeshFilter>().sharedMesh = mesh;
            return mesh;
        }

        public Transform GetSocket(char key)
        {
            _sockets.TryGetValue(char.ToUpperInvariant(key), out Transform result);
            return result;
        }

        public string GetPatchPairs() => FormatPairs(false);
        public string GetCommittedPatchPairs() => FormatPairs(true);

        private string FormatPairs(bool committed)
        {
            var pairs = new List<string>(_cords.Count);
            for (int i = 0; i < _cords.Count; i++)
            {
                if (i == _heldIndex && (!committed || _newCord)) continue;
                Cord cord = _cords[i];
                pairs.Add(cord.A < cord.B ? new string(new[] { cord.A, cord.B }) : new string(new[] { cord.B, cord.A }));
            }
            pairs.Sort(StringComparer.Ordinal);
            return string.Join(" ", pairs);
        }

        public bool TrySetPatchPairs(string pairs)
        {
            if (pairs == null) return false;
            string[] fields = pairs.Split((char[])null, StringSplitOptions.RemoveEmptyEntries);
            var parsed = new PatchPair[fields.Length];
            for (int i = 0; i < fields.Length; i++)
            {
                if (fields[i].Length != 2) return false;
                parsed[i] = new PatchPair(fields[i][0], fields[i][1]);
            }
            return TrySetPairs(parsed);
        }

        [ContextMenu("Apply Inspector Pairs")]
        public void ApplyInspectorPairs()
        {
            ApplyPatchPairs(initialPairs != null ? initialPairs.ToArray() : null);
        }

        public void ApplyPatchPairs(PatchPair[] pairs)
        {
            TrySetPairs(pairs ?? Array.Empty<PatchPair>());
        }

        public bool TrySetPairs(IReadOnlyList<PatchPair> pairs)
        {
            if (pairs == null || pairs.Count > MaxPairs || !Initialize(singlePlugPrefab)) return false;
            var next = new List<Cord>(pairs.Count);
            var used = new HashSet<char>();
            foreach (PatchPair pair in pairs)
            {
                char a = char.ToUpperInvariant(pair.a);
                char b = char.ToUpperInvariant(pair.b);
                if (!_sockets.ContainsKey(a) || !_sockets.ContainsKey(b) || !used.Add(a) || !used.Add(b))
                    return false;
                next.Add(new Cord { A = a, B = b });
            }

            DropHeldVisual();
            _cords.Clear();
            _cords.AddRange(next);
            SetStaticCablesVisible(false);
            UpdatePresentation();
            NotifyPairs(committed: true);
            return true;
        }

        public bool CanSnap(char target)
        {
            target = char.ToUpperInvariant(target);
            if (!IsHoldingPlug || !_sockets.ContainsKey(target)) return false;
            Cord held = _cords[_heldIndex];
            char fixedEnd = _heldA ? held.B : held.A;
            return target != fixedEnd && FindOccupied(target, out _) < 0;
        }

        public bool BeginPatch(char socket)
        {
            socket = char.ToUpperInvariant(socket);
            if (IsHoldingPlug || !Initialize(singlePlugPrefab) || !_sockets.ContainsKey(socket))
                return false;

            _heldIndex = FindOccupied(socket, out _heldA);
            _newCord = _heldIndex < 0;
            if (_newCord)
            {
                if (_cords.Count >= MaxPairs) return false;
                _heldIndex = _cords.Count;
                _heldA = false;
                _cords.Add(new Cord { A = socket });
            }

            SetStaticCablesVisible(false);
            _heldPlug = Instantiate(singlePlugPrefab, transform, false);
            foreach (Transform node in _heldPlug.GetComponentsInChildren<Transform>(true))
                node.gameObject.layer = gameObject.layer;
            _heldPlug.name = "Stecker_Held_Plug";
            _heldPlug.transform.SetPositionAndRotation(_sockets[socket].position, _sockets[socket].rotation);
            foreach (Collider c in _heldPlug.GetComponentsInChildren<Collider>(true))
                c.enabled = false;
            MoveHeldPlug(transform.InverseTransformPoint(_sockets[socket].position) + Vector3.forward * 0.027f);
            UpdatePresentation();
            NotifyPairs();
            return true;
        }

        public bool SnapPatch(char target)
        {
            if (!CanSnap(target)) return false;
            target = char.ToUpperInvariant(target);
            Cord held = _cords[_heldIndex];
            if (_heldA) held.A = target;
            else held.B = target;
            DropHeldVisual();
            UpdatePresentation();
            NotifyPairs(committed: true);
            return true;
        }

        public void CancelPatch()
        {
            if (!IsHoldingPlug) return;
            if (_newCord) _cords.RemoveAt(_heldIndex);
            DropHeldVisual();
            UpdatePresentation();
            NotifyPairs();
        }

        public bool RemoveHeldCable()
        {
            if (!IsHoldingPlug) return false;
            _cords.RemoveAt(_heldIndex);
            DropHeldVisual();
            UpdatePresentation();
            NotifyPairs(committed: true);
            return true;
        }

        public void MoveHeldPlug(Vector3 localPosition)
        {
            if (_heldPlug == null) return;
            if ((_heldPlug.transform.localPosition - localPosition).sqrMagnitude < 0.0000000025f) return;
            _heldPlug.transform.localPosition = localPosition;
            RebuildCables();
        }

        private int FindOccupied(char letter, out bool endA)
        {
            for (int i = 0; i < _cords.Count; i++)
            {
                Cord current = _cords[i];
                if (current.A == letter && (i != _heldIndex || !_heldA))
                {
                    endA = true;
                    return i;
                }
                if (current.B == letter && (i != _heldIndex || _heldA))
                {
                    endA = false;
                    return i;
                }
            }
            endA = false;
            return -1;
        }

        private void DropHeldVisual()
        {
            _heldIndex = -1;
            _newCord = false;
            if (_heldPlug == null) return;
            _heldPlug.SetActive(false);
            if (Application.isPlaying) Destroy(_heldPlug);
            else DestroyImmediate(_heldPlug);
            _heldPlug = null;
        }

        private void NotifyPairs(bool committed = false)
        {
            string active = GetPatchPairs();
            PatchPairsChanged?.Invoke(active);
            if (committed) CommittedPatchPairsChanged?.Invoke(active);
        }

        private void UpdatePresentation()
        {
            RebuildPlugs();
            RebuildCables();
        }

        private void RebuildPlugs()
        {
            for (int level = 0; level < _plugs.Length; level++)
            {
                int n = 0;
                Mesh installed = _installed[level == 1 ? 2 : level];
                for (int slot = 0; slot < _cords.Count; slot++)
                {
                    if (slot != _heldIndex || !_heldA)
                        _plugInstances[n++] = CombinePlug(_cords[slot].A, installed);
                    if (slot != _heldIndex || _heldA)
                        _plugInstances[n++] = CombinePlug(_cords[slot].B, installed);
                }
                _plugs[level].Clear();
                if (n == 0) continue;
                var instances = new CombineInstance[n];
                Array.Copy(_plugInstances, instances, n);
                _plugs[level].CombineMeshes(instances, true, true, false);
            }
        }

        private CombineInstance CombinePlug(char socket, Mesh installed)
        {
            return new CombineInstance
            {
                mesh = installed,
                transform = transform.worldToLocalMatrix * _sockets[socket].localToWorldMatrix
            };
        }

        private void RebuildCables()
        {
            // Rank installed cords by the lower endpoint. Short drops use the lower lanes.
            var wiringOrder = new List<int>(_cords.Count);
            for (int index = 0; index < _cords.Count; index++)
                wiringOrder.Add(index);
            wiringOrder.Sort((left, right) =>
            {
                int height = LowerAnchorHeight(_cords[left]).CompareTo(LowerAnchorHeight(_cords[right]));
                return height != 0 ? height : left.CompareTo(right);
            });

            for (int level = 0; level < _cables.Length; level++)
            {
                _geometry.Clear();
                for (int lane = 0; lane < wiringOrder.Count; lane++)
                {
                    int index = wiringOrder[lane];
                    Cord cord = _cords[index];
                    bool onA = index == _heldIndex && _heldA;
                    bool onB = index == _heldIndex && !_heldA;
                    Vector3 a = CableAnchor(cord.A, onA);
                    Vector3 b = CableAnchor(cord.B, onB);
                    if (onA || onB)
                        BuildHeldPath(onA ? b : a, onA ? a : b);
                    else
                        BuildPath(a, b, lane);
                    if (level == 0) _geometry.Add(_path, _path.Length, 6);
                    else
                    {
                        _farPath[0] = _path[0];
                        _farPath[1] = _path[2];
                        _farPath[2] = _path[4];
                        _farPath[3] = _path[6];
                        _farPath[4] = _path[8];
                        _farPath[5] = _path[10];
                        _geometry.Add(_farPath, _farPath.Length, 4);
                    }
                }
                _geometry.WriteTo(_cables[level]);
            }
        }

        private Vector3 CableAnchor(char socket, bool held)
        {
            Transform t = held ? _heldPlug.transform : _sockets[socket];
            return transform.InverseTransformPoint(t.TransformPoint(_attachOffset));
        }

        private float LowerAnchorHeight(Cord cord)
        {
            float a = _sockets.TryGetValue(cord.A, out Transform socketA)
                ? transform.InverseTransformPoint(socketA.TransformPoint(_attachOffset)).y : float.PositiveInfinity;
            float b = _sockets.TryGetValue(cord.B, out Transform socketB)
                ? transform.InverseTransformPoint(socketB.TransformPoint(_attachOffset)).y : float.PositiveInfinity;
            return Mathf.Min(a, b);
        }

        private void BuildPath(Vector3 a, Vector3 b, int lane)
        {
            float height = _laneNear.y - 0.00045f + lane * 0.00232f;
            float crossbarDepth = _leadDepth + 0.0030f;
            float shaftDepth = _laneFar.z + 0.0050f;
            float xA = DropShaftX(a);
            float xB = DropShaftX(b);

            BuildLead(a, xA, height, shaftDepth, crossbarDepth, 0, 1);
            BuildLead(b, xB, height, shaftDepth, crossbarDepth, 10, -1);
            _path[5] = new Vector3((xA + xB) * 0.5f, height, crossbarDepth);
        }

        private static float DropShaftX(Vector3 anchor)
        {
            // The upper and lower socket rows almost share a column. Offset their
            // drops in opposite directions so that the shafts clear the lower plugs.
            if (anchor.y > 0.060f) return anchor.x + 0.007f;
            return anchor.y < 0.043f ? anchor.x - 0.002f : anchor.x;
        }

        private void BuildLead(Vector3 anchor, float x, float height, float shaftDepth, float frontDepth, int start, int direction)
        {
            _path[start] = anchor;
            _path[start + direction] = anchor + Vector3.down * 0.0015f;
            _path[start + 2 * direction] = new Vector3(x, anchor.y - 0.0045f, shaftDepth);
            _path[start + 3 * direction] = new Vector3(x, height, shaftDepth);
            _path[start + 4 * direction] = new Vector3(x, height, frontDepth);
        }

        private void BuildHeldPath(Vector3 fixedEnd, Vector3 hand)
        {
            Vector3 exit = new Vector3(fixedEnd.x, Mathf.Max(0.020f, fixedEnd.y - 0.008f), _leadDepth);
            Vector3 bend = exit + Vector3.down * Mathf.Min(0.024f, Vector3.Distance(exit, hand) * 0.33f);
            bend.y = Mathf.Max(0.018f, bend.y);
            Vector3 lift = hand + Vector3.down * 0.026f;
            lift.y = Mathf.Max(0.020f, lift.y);

            _path[0] = fixedEnd;
            _path[1] = fixedEnd + Vector3.down * 0.0025f;
            for (int i = 2; i < _path.Length; i++)
            {
                float t = (i - 2f) / (_path.Length - 3f);
                float u = 1f - t;
                _path[i] = u * u * u * exit + 3f * u * u * t * bend + 3f * u * t * t * lift + t * t * t * hand;
            }
        }

        private void SetStaticCablesVisible(bool visible)
        {
            if (defaultStaticCables != null) defaultStaticCables.SetActive(visible);
            foreach (GameObject cables in _staticMeshes)
                cables.SetActive(visible);
        }

        public void ClearCustomPlugs()
        {
            TrySetPatchPairs(string.Empty);
        }

        public void SetExternal4VCord(Transform deskTerminal)
        {
            if (_externalCord != null)
            {
                _externalCord.enabled = false;
                Destroy(_externalCord.gameObject);
                _externalCord = null;
            }
            _externalEnd = deskTerminal;
            if (external4VPlugRoot == null || deskTerminal == null) return;
            _externalStart = external4VPlugRoot.Find("Cord_Attach") ?? external4VPlugRoot;
            GameObject cable = new GameObject("External_4V_Cord");
            cable.transform.SetParent(transform, false);
            _externalCord = cable.AddComponent<LineRenderer>();
            _externalCord.useWorldSpace = true;
            _externalCord.sharedMaterial = cableMaterial;
            _externalCord.generateLightingData = true;
            _externalCord.widthMultiplier = 0.0048f;
            _externalCord.numCapVertices = 4;
            _externalCord.positionCount = 12;
        }

        private void LateUpdate()
        {
            if (_externalCord == null) return;
            _externalCord.enabled = _externalStart != null && _externalEnd != null &&
                _externalStart.gameObject.activeInHierarchy && _externalEnd.gameObject.activeInHierarchy;
            if (!_externalCord.enabled) return;
            Vector3 a = _externalStart.position;
            Vector3 b = _externalEnd.position;
            float sag = Mathf.Clamp(Vector3.Distance(a, b) * 0.22f + 0.018f, 0.018f, 0.065f);
            for (int i = 0; i < _externalCord.positionCount; i++)
            {
                float t = i / (float)(_externalCord.positionCount - 1);
                Vector3 point = Vector3.Lerp(a, b, t);
                point.y -= 4f * t * (1f - t) * sag;
                _externalCord.SetPosition(i, point);
            }
        }
    }
}


