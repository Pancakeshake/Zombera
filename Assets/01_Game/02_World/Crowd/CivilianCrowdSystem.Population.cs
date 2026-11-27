using System.Collections.Generic;
using System.Globalization;
using UnityEngine;
using Zombera.Social;
using Zombera.Visibility;
using Zombera.World.Traffic;

namespace Zombera.World.Crowd
{
    /// <summary>
    ///     Binding half of the crowd: per-prefab pooling and writing the simulated civilians' transforms and
    ///     animator parameters. Every population decision lives in <see cref="CrowdSimulation" />.
    /// </summary>
    public sealed partial class CivilianCrowdSystem
    {
        /// <summary>Returns civilians the simulation dropped and binds/applies every one still active.</summary>
        /// <remarks>
        ///     Binding is the only per-frame work here that can instantiate a prefab. It is admitted by the
        ///     frame's <see cref="AdoptionBudget" />: one whole instance is always allowed (an Instantiate
        ///     cannot be split), and any further new body waits for the next frame. Already-bound civilians
        ///     are always written, so their transforms never skip a tick.
        /// </remarks>
        private void ApplySimulation()
        {
            var gate = AgentVisualGate.Current;
            var skipVisualGate = gate == null && _hiddenVisualCount == 0;
            var despawned = _simulation.DespawnedThisStep;
            for (var i = 0; i < despawned.Count; i++) ReturnCivilian(despawned[i].CivilianId, gate);

            var active = _simulation.Civilians;
            for (var i = 0; i < active.Count; i++)
            {
                var civilian = active[i];
                if (!_bindings.TryGetValue(civilian.Id, out var bound))
                {
                    if (!_adoption.HasTimeLeft()) continue;

                    bound = BindCivilian(civilian);
                    _adoption.NoteStep();
                    if (bound == null) continue;
                }

                bound.Transform.SetPositionAndRotation(civilian.Position,
                    Quaternion.Euler(0f, civilian.HeadingDegrees, 0f));
                ApplyVisual(bound.Visual, civilian);
                if (!skipVisualGate) ApplyCivilianVisualGate(bound, gate);
                CacheSnapshotState(bound, civilian);
            }
        }

        private void ApplyVisual(CivilianVisual visual, CrowdSimCivilian civilian)
        {
            if (visual == null) return;

            var walkClipSpeed = _catalog != null
                ? _catalog.WalkClipSpeedMetersPerSecond
                : CivilianLocomotion.FallbackWalkClipSpeedMetersPerSecond;
            var runClipSpeed = _catalog != null
                ? _catalog.RunClipSpeedMetersPerSecond
                : CivilianLocomotion.FallbackRunClipSpeedMetersPerSecond;
            visual.Apply(civilian.SpeedMetersPerSecond, civilian.Gait, walkClipSpeed, runClipSpeed);
        }

        private BoundCivilian BindCivilian(CrowdSimCivilian civilian)
        {
            var prefab = _catalog.PrefabAt(civilian.PrefabIndex);
            if (prefab == null) return null;

            var instance = TakeFromPool(prefab);
            // Refresh (not a first-time cache) on every bind: a body/renderer built after the previous
            // bind must join the cache, and a pooled instance always starts visible.
            var view = new AgentVisualView(instance);
            EnsureClickCollider(instance);
            var talkable = instance.GetComponent<NpcTalkable>();
            if (talkable == null) talkable = instance.AddComponent<NpcTalkable>();

            // Read the simulation record here, not the bound snapshot: BoundCivilian.PersonId is cached after bind.
            var personId = civilian.PersonId;
            talkable.Configure(
                personId >= 0 ? "p" : "c",
                personId >= 0
                    ? personId.ToString(CultureInfo.InvariantCulture)
                    : civilian.Id.ToString(CultureInfo.InvariantCulture),
                "civilian",
                null);
            talkable.enabled = true;
            var visual = instance.GetComponent<CivilianVisual>();
            instance.transform.SetParent(_crowdRoot, false);
            instance.transform.SetPositionAndRotation(civilian.Position,
                Quaternion.Euler(0f, civilian.HeadingDegrees, 0f));

            // Once per instance: a pooled body keeps the civilian controller from its first spawn. When the
            // catalog field is empty (builder not run yet) the prefab's Player_Default controller is kept.
            if (visual != null && _catalog != null)
                visual.SetCivilianLocomotionController(_catalog.CivilianLocomotionController);
            ApplyVisual(visual, civilian);

            var bound = new BoundCivilian(civilian.Id, instance, prefab, visual, view);
            _bindings[civilian.Id] = bound;
            TrackBoundCivilian(bound);

            // A reused pooled civilian must be current on its first frame, not one write loop later.
            ApplyCivilianVisualGate(bound, AgentVisualGate.Current);

            if (_logSpawnActions)
                Debug.Log($"[CivilianCrowdSystem] Spawned {prefab.name} on sidewalk path {civilian.PathIndex}.", this);

            return bound;
        }

        private GameObject TakeFromPool(GameObject prefab)
        {
            if (_pools.TryGetValue(prefab, out var pool) && pool.Count > 0)
            {
                var pooled = pool.Dequeue();
                pooled.SetActive(true);
                return pooled;
            }

            var instance = Instantiate(prefab, _crowdRoot);
            instance.name = prefab.name;
            if (instance.GetComponent<CivilianVisual>() == null) instance.AddComponent<CivilianVisual>();
            return instance;
        }

        private void ReturnCivilian(int civilianId, IAgentVisualGate gate)
        {
            if (!_bindings.TryGetValue(civilianId, out var bound)) return;
            _bindings.Remove(civilianId);
            UntrackBoundCivilian(bound);
            ReleaseCivilianVisual(bound, gate);

            if (bound.Instance == null) return;
            bound.Instance.SetActive(false);
            PoolFor(bound.Prefab).Enqueue(bound.Instance);
        }

        private void ReturnAllCivilians()
        {
            var gate = AgentVisualGate.Current;
            foreach (var bound in _bindings.Values)
            {
                ReleaseCivilianVisual(bound, gate);
                if (bound.Instance == null) continue;
                bound.Instance.SetActive(false);
                PoolFor(bound.Prefab).Enqueue(bound.Instance);
            }

            _bindings.Clear();
            _activeCivilians.Clear();
        }

        private sealed class BoundCivilian
        {
            public BoundCivilian(int id, GameObject instance, GameObject prefab, CivilianVisual visual,
                AgentVisualView view)
            {
                Id = id;
                Instance = instance;
                Prefab = prefab;
                Visual = visual;
                View = view;
                Transform = instance != null ? instance.transform : null;
            }

            public int Id { get; }
            public GameObject Instance { get; }
            public GameObject Prefab { get; }
            public Transform Transform { get; }
            public CivilianVisual Visual { get; }
            public AgentVisualView View { get; }

            /// <summary>Cached gate visibility for this civilian's pooled body.</summary>
            public AgentVisualFlip Flip;

            /// <summary>Snapshot state copied from the pure civilian each binding tick.</summary>
            public int PersonId = -1;

            public float SpeedMetersPerSecond;
            public CivilianGait Gait;
            public bool IsFleeing;
            public bool IsHeld;
        }
    }
}
