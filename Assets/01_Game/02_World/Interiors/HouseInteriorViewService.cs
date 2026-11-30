// Owns the runtime interior cutaway: on a 0.2 s unscaled tick it finds the focus unit, asks the house registry
// which house/storey it is in, and applies the pure controller's plan by hiding the proxy shell and instancing
// the baked storey/roof chunk prefabs (pooled). Never ticks per frame; does nothing outside Playing/Paused.

using System.Collections.Generic;
using System.Text;
using UnityEngine;
using UnityEngine.Rendering;
using Zombera.BuildingSystem;
using Zombera.Characters;
using Zombera.Core;
using Zombera.Interiors;
using Zombera.Systems;
using Zombera.World.Building.Navigation;
using Zombera.World.City.Interiors;

namespace Zombera.World.Interiors
{
    [DisallowMultipleComponent]
    public sealed partial class HouseInteriorViewService : MonoBehaviour
    {
        private const float TickSeconds = 0.2f;
        private const float FocusScanSeconds = 2f;
        private const float NoMargin = 0f;

        private sealed class LiveChunk
        {
            public GameObject Instance;
            public GameObject Prefab;
        }

        /// <summary>One chunk instance's renderers plus the per-renderer ceiling flag, built once and reused.</summary>
        private sealed class RendererPlan
        {
            public Renderer[] Renderers;
            public bool[] Ceilings;
            public bool[] Walls;
            public bool[] ForceRenderingOff;
            public ShadowCastingMode[] ShadowModes;
        }

        private readonly InteriorViewController _controller = new();
        private readonly HouseInstancePool _pool = new(24, 6);
        private readonly Dictionary<GameObject, Stack<GameObject>> _pooled = new();
        private readonly Dictionary<GameObject, RendererPlan> _rendererPlans = new();
        private readonly Dictionary<int, LiveChunk> _live = new(8);
        private readonly List<int> _releaseBuffer = new(8);
        private readonly List<Renderer> _scanBuffer = new(16);
        private readonly List<BreakableWindow> _brokenWindowBuffer = new(4);
        private readonly List<string> _pathSegments = new(16);
        private readonly StringBuilder _pathBuilder = new(128);
        private readonly HashSet<string> _loggedMissingArchetypes = new();

        private SquadManager _squad;
        private PlayerFollowCamera _camera;
        private UnitController _playerUnit;
        private Transform _chunkRoot;
        private int _shellHouseId;
        private float _tickTimer;
        private float _nextFocusScan;
        private bool _subscribed;
        private bool _houseEventsSubscribed;

        private void OnEnable()
        {
            _tickTimer = TickSeconds;
            Subscribe();
            SubscribeHouseEvents();
            RefreshSources();
        }

        private void OnDisable()
        {
            Unsubscribe();
            UnsubscribeHouseEvents();
            ReleaseChunks();
            RestoreShell();
            ClearCutawayFilter();
            PublishFocusOutside();
        }

        private void Update()
        {
            if (!IsWorldLive()) return;

            _tickTimer += Time.unscaledDeltaTime;
            if (_tickTimer < TickSeconds) return;
            _tickTimer = 0f;
            TickView();
        }

        private static bool IsWorldLive()
        {
            if (!GameManager.HasInstance) return false;
            var state = GameManager.Instance.CurrentState;
            return state == GameState.Playing || state == GameState.Paused;
        }

        private void TickView()
        {
            if (!_subscribed) Subscribe();
            if (!_houseEventsSubscribed) SubscribeHouseEvents();

            if (_controller.HouseId > 0 && !HouseRegistry.TryGetHouse(_controller.HouseId, out _))
                ReleaseHouseView(_controller.HouseId);

            var focus = ResolveFocus();
            if (focus == null)
            {
                Apply(_controller.Tick(0, 0, 0));
                return;
            }

            if (TryResolveHouse(focus.position, out var houseId, out var storey, out var storeyCount))
            {
                Apply(_controller.Tick(houseId, storey, storeyCount));
                RetryChunkDoorBinds(houseId);
                return;
            }

            Apply(_controller.Tick(0, 0, 0));
        }

        private static bool TryResolveHouse(Vector3 position, out int houseId, out int storey, out int storeyCount)
        {
            houseId = 0;
            storey = 0;
            storeyCount = 0;
            if (!HouseRegistry.TryGetHouseAt(position, out var handle)) return false;

            var instance = handle.Instance;
            if (instance == null) return false;
            if (!instance.ContainsWorld(position, NoMargin, out storey)) return false;

            houseId = handle.Id;
            storeyCount = handle.StoreyCount;
            return true;
        }

        private void Apply(InteriorViewTransition transition)
        {
            if (!transition.HasTransition) return;

            var chunksSynced = false;
            switch (transition.Kind)
            {
                case InteriorViewTransitionKind.Exited:
                    ReleaseChunks();
                    RestoreShell();
                    ClearCutawayFilter();
                    break;
                case InteriorViewTransitionKind.Entered:
                    BeginCutawayFilter(transition.HouseId, transition.Storey);
                    chunksSynced = SyncChunks(transition.HouseId);
                    if (chunksSynced)
                    {
                        HideShell(transition.HouseId, transition.Storey);
                    }
                    else
                    {
                        RestoreShell();
                        ClearCutawayFilter();
                    }

                    break;
                case InteriorViewTransitionKind.StoreyChanged:
                    BeginCutawayFilter(transition.HouseId, transition.Storey);
                    chunksSynced = SyncChunks(transition.HouseId);
                    if (chunksSynced)
                    {
                        HideShell(transition.HouseId, transition.Storey);
                        break;
                    }

                    RestoreShell();
                    ClearCutawayFilter();
                    break;
            }

            // After the transition is applied, so a failed chunk sync (shell restored) publishes "outside".
            PublishFocusFromTransition(transition, chunksSynced);
        }

        private Transform ResolveFocus()
        {
            if (_squad != null && _squad.SelectedMembers.Count > 0)
            {
                var member = _squad.SelectedMembers[0];
                if (member != null)
                {
                    return member.UnitController != null ? member.UnitController.transform : member.transform;
                }
            }

            if (_camera != null && _camera.Target != null) return _camera.Target;

            if (_playerUnit == null) RefreshPlayerUnit();
            return _playerUnit != null ? _playerUnit.transform : null;
        }

        private void Subscribe()
        {
            if (_subscribed || !SquadManager.HasInstance) return;
            _squad = SquadManager.Instance;
            _squad.SelectionChanged += OnSelectionChanged;
            _subscribed = true;
        }

        private void Unsubscribe()
        {
            if (!_subscribed) return;
            if (_squad != null) _squad.SelectionChanged -= OnSelectionChanged;
            _subscribed = false;
            _squad = null;
        }

        private void OnSelectionChanged(IReadOnlyList<SquadMember> members) => RefreshSources();

        private void RefreshSources()
        {
            Subscribe();
            if (_camera == null) _camera = FindFirstObjectByType<PlayerFollowCamera>(FindObjectsInactive.Include);
            _nextFocusScan = 0f;
        }

        private void RefreshPlayerUnit()
        {
            if (Time.unscaledTime < _nextFocusScan) return;
            _nextFocusScan = Time.unscaledTime + FocusScanSeconds;

            var units = FindObjectsByType<UnitController>(FindObjectsInactive.Exclude, FindObjectsSortMode.None);
            for (var i = 0; i < units.Length; i++)
            {
                if (units[i] == null || units[i].Role != UnitRole.Player) continue;
                _playerUnit = units[i];
                return;
            }
        }

        private bool SyncChunks(int houseId)
        {
            if (!TryGetPlan(houseId, out var plan, out var pose))
            {
                ReleaseChunks();
                return false;
            }

            EnsureChunkRoot();
            var storeyCount = _controller.StoreyCount;
            for (var index = 0; index < _controller.ChunkCount; index++)
            {
                var state = EffectiveChunkState(index);
                var prefab = PrefabAt(plan, storeyCount, index);
                if (prefab == null || state == HouseChunkRender.Unloaded)
                {
                    ReleaseChunk(index);
                    continue;
                }

                var instance = RentOrCreate(index, prefab, pose);
                // Hidden wiring for the breach host: idempotent on the chunk root and logged once, so the
                // 0.2 s sync can call it every tick without adding a component or allocating.
                HouseWallBreachWatcher.EnsureOn(instance);
                if (index < storeyCount)
                    InteriorPropDresserComponent.EnsureOn(instance, plan.ArchetypeKey, index, houseId, plan.Plan?.storeyHeight ?? 3f);
                ApplyChunkState(instance, state, index);
                BindChunkDoors(houseId, instance);
            }

            return true;
        }

        private bool TryGetPlan(int houseId, out HousePlanAsset plan, out Transform pose)
        {
            plan = null;
            pose = null;
            if (!HouseIdentity.TryGetHouse(houseId, out var identity)) return false;

            var candidate = identity.Plan;
            if (candidate == null || !HasChunkReferences(candidate))
            {
                LogMissingChunksOnce(houseId, candidate);
                return false;
            }

            plan = candidate;
            pose = identity.transform;
            return true;
        }

        /// <summary>
        ///     A plan without chunk references cannot show an interior. The caller leaves the proxy shell visible, so
        ///     the house never disappears; log once per archetype instead of on every tick.
        /// </summary>
        private void LogMissingChunksOnce(int houseId, HousePlanAsset plan)
        {
            var key = !string.IsNullOrEmpty(plan?.ArchetypeKey) ? plan.ArchetypeKey : "house#" + houseId;
            if (!_loggedMissingArchetypes.Add(key)) return;

            Debug.LogWarning("[HouseInteriorViewService] plan '" + key +
                             "' has no chunk references; leaving the shell visible.", this);
        }

        private static bool HasChunkReferences(HousePlanAsset plan)
        {
            if (plan.RoofChunk != null) return true;

            var storeys = plan.StoreyChunks;
            for (var i = 0; i < storeys.Count; i++)
                if (storeys[i] != null) return true;
            return false;
        }

        private static GameObject PrefabAt(HousePlanAsset plan, int storeyCount, int index)
        {
            if (index < storeyCount)
            {
                var storeys = plan.StoreyChunks;
                return index < storeys.Count ? storeys[index] : null;
            }

            return index == storeyCount ? plan.RoofChunk : null;
        }

        private GameObject RentOrCreate(int index, GameObject prefab, Transform pose)
        {
            if (_live.TryGetValue(index, out var live))
            {
                if (live.Instance != null && live.Prefab == prefab) return live.Instance;
                ReleaseChunk(index);
            }

            var instance = Rent(prefab, pose);
            _live[index] = new LiveChunk { Instance = instance, Prefab = prefab };
            return instance;
        }

        private GameObject Rent(GameObject prefab, Transform pose)
        {
            if (_pooled.TryGetValue(prefab, out var stack) && stack.Count > 0 && _pool.TryRent(prefab.name))
            {
                var pooled = stack.Pop();
                pooled.transform.SetPositionAndRotation(pose.position, pose.rotation);
                pooled.SetActive(true);
                return pooled;
            }

            var created = Instantiate(prefab, pose.position, pose.rotation, EnsureChunkRoot());
            created.name = prefab.name;
            return created;
        }

        /// <summary>
        ///     Classifies a pooled instance once. Ceilings are decided by hierarchy folder, and a pooled
        ///     instance is only ever reused for the prefab it was created from, so the plan stays valid.
        /// </summary>
        private RendererPlan GetRendererPlan(GameObject instance)
        {
            if (_rendererPlans.TryGetValue(instance, out var cached)) return cached;

            _scanBuffer.Clear();
            instance.GetComponentsInChildren(false, _scanBuffer);
            var plan = new RendererPlan
            {
                Renderers = new Renderer[_scanBuffer.Count],
                Ceilings = new bool[_scanBuffer.Count],
                Walls = new bool[_scanBuffer.Count],
                ForceRenderingOff = new bool[_scanBuffer.Count],
                ShadowModes = new ShadowCastingMode[_scanBuffer.Count],
            };

            for (var i = 0; i < plan.Renderers.Length; i++)
            {
                var renderer = _scanBuffer[i];
                plan.Renderers[i] = renderer;
                var path = renderer != null ? BuildChunkPath(renderer.transform, instance.transform) : null;
                plan.Ceilings[i] = HouseCeilingClassifier.IsCeiling(path);
                plan.Walls[i] = HouseShadowPolicy.IsWallPath(path);
                plan.ForceRenderingOff[i] = renderer != null && renderer.forceRenderingOff;
                plan.ShadowModes[i] = renderer != null ? renderer.shadowCastingMode : ShadowCastingMode.On;
            }

            _rendererPlans[instance] = plan;
            return plan;
        }

        /// <summary>Chunk-relative path, e.g. "Ceilings/Ground Floor/Ceiling_Bedroom_L0_3_0/SM_Floor".</summary>
        private string BuildChunkPath(Transform leaf, Transform root)
        {
            _pathSegments.Clear();
            for (var current = leaf; current != null && current != root; current = current.parent)
                _pathSegments.Add(current.name);

            _pathBuilder.Clear();
            for (var i = _pathSegments.Count - 1; i >= 0; i--)
            {
                if (_pathBuilder.Length > 0) _pathBuilder.Append('/');
                _pathBuilder.Append(_pathSegments[i]);
            }

            return _pathBuilder.ToString();
        }

        private void ReleaseChunk(int index)
        {
            if (!_live.TryGetValue(index, out var live)) return;
            _live.Remove(index);
            UnbindChunkDoors(live.Instance);
            if (live.Instance == null) return;

            RestoreChunkRenderers(live.Instance);
            var hasBrokenWindow = HasBrokenWindow(live.Instance);
            live.Instance.SetActive(false);

            // A broken pane is per-instance state that the pool keeps. The same chunk prefab serves every house
            // of its archetype, so pooling this one would show a stranger's house with broken glass. Destroy it
            // instead; the next rent instantiates a whole, unbroken chunk (visual persistence is deferred).
            if (!hasBrokenWindow && _pool.TryReturn(live.Prefab.name))
            {
                if (!_pooled.TryGetValue(live.Prefab, out var stack))
                {
                    stack = new Stack<GameObject>(4);
                    _pooled[live.Prefab] = stack;
                }

                stack.Push(live.Instance);
                return;
            }

            _rendererPlans.Remove(live.Instance);
            Destroy(live.Instance);
        }

        private bool HasBrokenWindow(GameObject instance)
        {
            if (instance == null) return false;

            _brokenWindowBuffer.Clear();
            instance.GetComponentsInChildren(true, _brokenWindowBuffer);
            for (var i = 0; i < _brokenWindowBuffer.Count; i++)
                if (_brokenWindowBuffer[i] != null && _brokenWindowBuffer[i].IsBroken)
                    return true;

            return false;
        }

        private void ReleaseChunks()
        {
            _releaseBuffer.Clear();
            foreach (var key in _live.Keys) _releaseBuffer.Add(key);
            for (var i = 0; i < _releaseBuffer.Count; i++) ReleaseChunk(_releaseBuffer[i]);
        }

        private Transform EnsureChunkRoot()
        {
            if (_chunkRoot != null) return _chunkRoot;

            var root = new GameObject("HouseInteriorChunks");
            root.transform.SetParent(transform, false);
            _chunkRoot = root.transform;
            return _chunkRoot;
        }
    }
}
