using System;
using UnityEngine;
using UnityEngine.Rendering;
using Zombera.Visibility;
using Zombera.World.Crowd;
using Zombera.World.Roads;

namespace Zombera.World.Population
{
    /// <summary>
    ///     T1 proxies: one static POSED mesh per pedestrian body, baked once at bootstrap from the crowd prefab's
    ///     lowest LOD, drawn with <see cref="Graphics.RenderMeshInstanced" />. The crowd pool has no bake
    ///     accessor, so the bake rig is one temporary instance of the same catalog prefab (destroyed right after
    ///     the bake), placed off-scene and sampled at its idle pose. The frame is GPU-bound, so the renderer uses
    ///     at most two materials per body, batches at most 1023 instances per call, frustum-culls whole 50 m
    ///     cells before filling preallocated matrices, and turns shadows off. Nothing allocates per frame; the
    ///     source planner's live T1 list is read directly.
    ///     <para>
    ///     GROUND. Each T1 person gets one height sample when they first appear (the planner promotes at most 8
    ///     per step), stored in a preallocated <c>float[]</c> as NaN when no ground is found. The sample is
    ///     repeated only when the person crosses a 50 m cell boundary; a NaN person is skipped and counted in
    ///     <see cref="ProxiesUngrounded" />. The query is the crowd civilians' own
    ///     <see cref="CityPrefabRoadNetworkBuilder.SampleGroundHeight" /> (through its cached terrain sampler),
    ///     never a per-call <c>Terrain.activeTerrains</c> scan.
    ///     </para>
    /// </summary>
    public sealed partial class PopulationProxyRenderer : MonoBehaviour
    {
        public const int MaxInstancesPerCall = 1023;
        public const int MaxMaterialsPerBody = 2;
        public const float CellSizeMeters = 50f;

        private const int CellCapacity = 512;

        private static readonly Color ZombieTint = new(0.72f, 0.78f, 0.66f, 1f);

        private sealed class ProxyBody
        {
            public string Name;
            public Mesh[] Meshes;
            public Material[] Materials;
            public Bounds LocalBounds;
            public bool InstancingSupported;
            public string InstancingFailure;
        }

        private struct ProxyCell
        {
            public int Key;
            public Bounds Bounds;
        }

        private readonly Plane[] _planes = new Plane[6];
        private readonly ProxyCell[] _cells = new ProxyCell[CellCapacity];
        private MaterialPropertyBlock _tint;
        private readonly int _baseColorId = Shader.PropertyToID("_BaseColor");
        private readonly int _colorId = Shader.PropertyToID("_Color");

        private ProxyBody[] _bodies = Array.Empty<ProxyBody>();
        private Matrix4x4[][] _civMatrices = Array.Empty<Matrix4x4[]>();
        private Matrix4x4[][] _zombieMatrices = Array.Empty<Matrix4x4[]>();
        private Bounds[] _civBounds = Array.Empty<Bounds>();
        private Bounds[] _zombieBounds = Array.Empty<Bounds>();
        private int[] _civCounts = Array.Empty<int>();
        private int[] _zombieCounts = Array.Empty<int>();
        private float[] _groundY = Array.Empty<float>();
        private int[] _groundCellX = Array.Empty<int>();
        private int[] _groundCellZ = Array.Empty<int>();
        private bool[] _groundResolved = Array.Empty<bool>();
        private MaterializationPlanner _planner;
        private PopulationStore _store;
        private IAgentVisualGate _gate;
        private Camera _camera;
        private RenderParams _renderParams;
        private int _cellCount;
        private bool _initialized;

        /// <summary>
        ///     Created on first use, never in a field initializer: Unity throws when a MonoBehaviour constructor
        ///     creates a Unity object, which aborts the constructor and leaves every later field null.
        /// </summary>
        private MaterialPropertyBlock Tint => _tint ??= new MaterialPropertyBlock();

        public int LastInstanceCount { get; private set; }
        public int LastDrawCalls { get; private set; }
        public int LastVisibleCells { get; private set; }

        /// <summary>T1 people skipped on the last frame because no ground could be sampled for them.</summary>
        public int ProxiesUngrounded { get; private set; }

        /// <summary>Body types whose shader cannot be GPU-instanced; those bodies are skipped for T1.</summary>
        public int BodiesWithoutInstancing { get; private set; }

        /// <summary>Instances skipped on the last frame because their body cannot be GPU-instanced.</summary>
        public int ProxiesSkippedUninstanced { get; private set; }

        /// <summary>T1 proxies hidden on the last frame because the House Interiors visual gate refused them.</summary>
        public int ProxiesGated { get; private set; }

        /// <summary>T1 people skipped on the last pass because the planner assigned them no body.</summary>
        public int ProxiesNoBody { get; private set; }

        /// <summary>Cells built on the last pass, before the frustum test; 0 with T1 > 0 means nothing reached a cell.</summary>
        public int LastBuiltCells { get; private set; }

        /// <summary>Time.frameCount of the last full pass; stale means Update returned early (no source, bodies or camera).</summary>
        public int LastPassFrame { get; private set; } = -1;

        /// <summary>Builds the posed meshes once. Safe to call twice; the second call is a no-op.</summary>
        public void Initialize(CivilianCrowdCatalog catalog, int personCount = 0)
        {
            if (_initialized || catalog == null || catalog.Count == 0) return;
            _initialized = true;
            EnsureGroundCapacity(personCount);
            ResetGround();
            _bodies = new ProxyBody[catalog.Count];
            for (var i = 0; i < _bodies.Length; i++)
            {
                _bodies[i] = BuildBody(catalog.PrefabAt(i));
                NoteInstancingFailure(_bodies[i]);
            }

            AllocateBatches(_bodies.Length);
        }

        public void SetSource(MaterializationPlanner planner, PopulationStore store)
        {
            _planner = planner;
            if (ReferenceEquals(_store, store)) return;

            _store = store;
            if (store == null) return;
            EnsureGroundCapacity(store.PersonCount);
            ResetGround();
        }

        private void Update()
        {
            if (_planner == null || _store == null || _bodies.Length == 0) return;
            if (_camera == null) _camera = Camera.main;
            if (_camera == null) return;

            GeometryUtility.CalculateFrustumPlanes(_camera, _planes);
            _gate = AgentVisualGate.Current;
            ClearBatches();
            BuildCells();
            LastBuiltCells = _cellCount;
            FillVisibleBatches();
            DrawBatches();
        }

        /// <summary>Draw calls = Σ_bodies [parts × tinted batches], each batch ≤ 1023 instances.</summary>
        public static string DrawCallFormula()
        {
            return "draws = sum over visible body types of parts(body) x tintBatches(body), " +
                   "parts<=2, tintBatches<=2 (civil/zombie tint), instances per call<=1023; " +
                   "worst case 16 bodies x 2 parts x 2 tints = 64 calls, but 300 T1 instances " +
                   "need at most one batch per body/tint (<=32 calls).";
        }

        public static int EstimateBatches(int instances, int bodyTypes)
        {
            if (instances <= 0 || bodyTypes <= 0) return 0;
            var bodies = Math.Min(instances, bodyTypes);
            return bodies * (int)Math.Ceiling(instances / (double)(bodies * MaxInstancesPerCall));
        }

        private void AllocateBatches(int bodyCount)
        {
            _civMatrices = new Matrix4x4[bodyCount][];
            _zombieMatrices = new Matrix4x4[bodyCount][];
            _civBounds = new Bounds[bodyCount];
            _zombieBounds = new Bounds[bodyCount];
            _civCounts = new int[bodyCount];
            _zombieCounts = new int[bodyCount];
            for (var i = 0; i < bodyCount; i++)
            {
                _civMatrices[i] = new Matrix4x4[MaxInstancesPerCall];
                _zombieMatrices[i] = new Matrix4x4[MaxInstancesPerCall];
            }
        }

        private void ClearBatches()
        {
            _cellCount = 0;
            Array.Clear(_civCounts, 0, _civCounts.Length);
            Array.Clear(_zombieCounts, 0, _zombieCounts.Length);
            Array.Clear(_civBounds, 0, _civBounds.Length);
            Array.Clear(_zombieBounds, 0, _zombieBounds.Length);
            LastInstanceCount = 0;
            LastDrawCalls = 0;
            LastVisibleCells = 0;
            ProxiesUngrounded = 0;
            ProxiesSkippedUninstanced = 0;
            ProxiesGated = 0;
            ProxiesNoBody = 0;
            LastPassFrame = Time.frameCount;
        }

        private void BuildCells()
        {
            EnsureGroundBuilder();
            var count = _planner.T1Proxies;
            for (var i = 0; i < count; i++)
            {
                var person = _planner.T1PersonAt(i);
                if (person < 0 || person >= _store.PersonCount || person >= _groundY.Length) continue;
                if (_planner.BodyIndexFor(person) < 0)
                {
                    ProxiesNoBody++;
                    continue;
                }

                var x = _store.X[person];
                var z = _store.Z[person];
                EnsureGround(person, x, z);
                var y = _groundY[person];
                if (float.IsNaN(y))
                {
                    ProxiesUngrounded++;
                    continue;
                }

                var key = CellKey(x, z);
                var index = FindCell(key);
                if (index < 0)
                {
                    if (_cellCount >= _cells.Length) continue;
                    index = _cellCount++;
                    _cells[index] = new ProxyCell { Key = key, Bounds = CellBounds(x, y, z) };
                }

                var bounds = _cells[index].Bounds;
                bounds.Encapsulate(CellBounds(x, y, z));
                _cells[index].Bounds = bounds;
            }
        }

        private void FillVisibleBatches()
        {
            for (var c = 0; c < _cellCount; c++)
            {
                if (!GeometryUtility.TestPlanesAABB(_planes, _cells[c].Bounds)) continue;
                LastVisibleCells++;
                var key = _cells[c].Key;
                var count = _planner.T1Proxies;
                for (var i = 0; i < count; i++)
                {
                    var person = _planner.T1PersonAt(i);
                    if (person < 0 || person >= _store.PersonCount) continue;
                    var x = _store.X[person];
                    var z = _store.Z[person];
                    if (CellKey(x, z) != key) continue;
                    Append(person, x, z);
                }
            }
        }

        private void Append(int person, float x, float z)
        {
            var body = _planner.BodyIndexFor(person);
            if (body < 0 || body >= _bodies.Length) return;
            var proxy = _bodies[body];
            if (proxy == null) return;
            if (!proxy.InstancingSupported)
            {
                ProxiesSkippedUninstanced++;
                return;
            }

            if (person < 0 || person >= _groundY.Length) return;
            var y = _groundY[person];
            if (float.IsNaN(y)) return;
            if (!PopulationProxyGate.Allows(_gate, _store.PersonId[person], new Vector3(x, y, z)))
            {
                ProxiesGated++;
                return;
            }

            var zombie = _store.State[person] == (int)PersonState.Turned;
            var matrices = zombie ? _zombieMatrices[body] : _civMatrices[body];
            var index = zombie ? _zombieCounts[body] : _civCounts[body];
            if (index >= MaxInstancesPerCall) return;
            var yaw = (person * 47) % 360;
            var matrix = Matrix4x4.TRS(new Vector3(x, y, z), Quaternion.Euler(0f, yaw, 0f), Vector3.one);
            matrices[index] = matrix;
            AccumulateBatchBounds(proxy, zombie, body, index, matrix);
            if (zombie) _zombieCounts[body] = index + 1;
            else _civCounts[body] = index + 1;
            LastInstanceCount++;
        }

        /// <summary>Encapsulates this instance's world AABB; the first instance seeds the batch bounds.</summary>
        private void AccumulateBatchBounds(ProxyBody proxy, bool zombie, int body, int index, in Matrix4x4 matrix)
        {
            var instanceBounds = InstanceBounds(proxy.LocalBounds, matrix);
            var bounds = zombie ? _zombieBounds[body] : _civBounds[body];
            if (index == 0) bounds = instanceBounds;
            else bounds.Encapsulate(instanceBounds);
            if (zombie) _zombieBounds[body] = bounds;
            else _civBounds[body] = bounds;
        }

        private static Bounds InstanceBounds(in Bounds local, in Matrix4x4 matrix)
        {
            var center = matrix.MultiplyPoint3x4(local.center);
            var extents = local.extents;
            var x = Mathf.Abs(matrix.m00) * extents.x + Mathf.Abs(matrix.m01) * extents.y +
                    Mathf.Abs(matrix.m02) * extents.z;
            var y = Mathf.Abs(matrix.m10) * extents.x + Mathf.Abs(matrix.m11) * extents.y +
                    Mathf.Abs(matrix.m12) * extents.z;
            var z = Mathf.Abs(matrix.m20) * extents.x + Mathf.Abs(matrix.m21) * extents.y +
                    Mathf.Abs(matrix.m22) * extents.z;
            return new Bounds(center, new Vector3(x * 2f, y * 2f, z * 2f));
        }

        private void DrawBatches()
        {
            for (var body = 0; body < _bodies.Length; body++)
            {
                var proxy = _bodies[body];
                if (proxy == null || !proxy.InstancingSupported) continue;
                for (var part = 0; part < proxy.Meshes.Length; part++)
                {
                    if (_civCounts[body] > 0)
                        DrawPart(proxy, part, _civMatrices[body], _civCounts[body], _civBounds[body], false);
                    if (_zombieCounts[body] > 0)
                        DrawPart(proxy, part, _zombieMatrices[body], _zombieCounts[body], _zombieBounds[body], true);
                }
            }
        }

        private void DrawPart(ProxyBody proxy, int part, Matrix4x4[] matrices, int count, in Bounds bounds,
            bool zombie)
        {
            if (part >= proxy.Materials.Length) return;
            var material = proxy.Materials[part];
            if (material == null) return;
            _renderParams.material = material;
            _renderParams.worldBounds = bounds;
            _renderParams.shadowCastingMode = ShadowCastingMode.Off;
            _renderParams.receiveShadows = false;
            _renderParams.lightProbeUsage = LightProbeUsage.Off;
            _renderParams.reflectionProbeUsage = ReflectionProbeUsage.Off;
            if (zombie)
            {
                Tint.SetColor(_baseColorId, ZombieTint);
                Tint.SetColor(_colorId, ZombieTint);
                _renderParams.matProps = Tint;
                Graphics.RenderMeshInstanced(_renderParams, proxy.Meshes[part], 0, matrices, count);
                _renderParams.matProps = null;
            }
            else
            {
                _renderParams.matProps = null;
                Graphics.RenderMeshInstanced(_renderParams, proxy.Meshes[part], 0, matrices, count);
            }

            LastDrawCalls++;
        }

        private int FindCell(int key)
        {
            for (var i = 0; i < _cellCount; i++)
                if (_cells[i].Key == key) return i;
            return -1;
        }

        private static Bounds CellBounds(float x, float y, float z)
        {
            return new Bounds(new Vector3(x, y + 1f, z), new Vector3(1f, 2f, 1f));
        }

        private static int CellX(float x) => Mathf.FloorToInt(x / CellSizeMeters);

        private static int CellZ(float z) => Mathf.FloorToInt(z / CellSizeMeters);

        private static int CellKey(float x, float z) => CellX(x) * 73856093 ^ CellZ(z) * 19349663;

        /// <summary>Destroys every baked mesh and every material copy this renderer owns.</summary>
        public void Dispose()
        {
            var bodies = _bodies;
            _bodies = Array.Empty<ProxyBody>();
            if (bodies == null) return;
            for (var body = 0; body < bodies.Length; body++)
            {
                var proxy = bodies[body];
                if (proxy == null) continue;
                if (proxy.Meshes != null)
                    for (var part = 0; part < proxy.Meshes.Length; part++) DestroyRuntimeObject(proxy.Meshes[part]);
                if (proxy.Materials != null)
                    for (var part = 0; part < proxy.Materials.Length; part++) DestroyRuntimeObject(proxy.Materials[part]);
            }
        }

        private void OnDestroy() => Dispose();
    }
}
