using System;
using System.Collections.Generic;
using UnityEngine;
using Zombera.Social;
using Zombera.Visibility;

namespace Zombera.World.Crowd
{
    /// <summary>
    ///     The hold / release / detach seam of the Unity binding. Every decision lives in the pure
    ///     <see cref="CrowdSimulation" />; this half owns only what needs engine objects: mapping a clicked
    ///     collider back to its civilian, the pooled body's click collider, and handing a detached body back.
    /// </summary>
    /// <remarks>
    ///     A detached body is NOT pooled, deactivated or re-parented by <see cref="Release" />: the crowd
    ///     simply stops writing to it, so its animator and visuals keep running exactly as they were.
    ///     <see cref="ReturnDetached" /> is the only way back into the pool.
    /// </remarks>
    public sealed partial class CivilianCrowdSystem
    {
        private const int ClickLayer = 2; // Unity's built-in "Ignore Raycast" layer
        private const float ClickCapsuleHeightMeters = 1.8f;
        private const float ClickCapsuleRadiusMeters = 0.35f;
        private const float ClickCapsuleCenterY = 0.9f;

        private readonly Dictionary<GameObject, DetachedCivilian> _detached = new();
        private bool _loggedUnknownDetached;

        /// <summary>
        ///     Raised once when a civilian is released with <see cref="CivilianReleaseMode.Detach" />: the crowd
        ///     no longer simulates or pools it and its animator/visuals are untouched. <c>go</c> is the body it
        ///     was bound to, or null when no body had bound yet. This is NOT a <see cref="PersonDespawned" />.
        /// </summary>
        public event Action<int, int, GameObject> CivilianDetached;

        /// <summary>Held civilians that a graph rebuild must not reset; the rebuild waits while one exists.</summary>
        private int HeldCivilianCount => _simulation != null ? _simulation.HeldCount : 0;

        /// <summary>
        ///     Resolves a click to the civilian that owns <paramref name="clicked" />. Accepts the civilian root
        ///     or any child (collider/renderer) by walking up to the pooled instance. The person id of the same
        ///     body is available from <see cref="TryGetActiveCivilian" />.
        /// </summary>
        public bool TryGetCivilianId(GameObject clicked, out int civilianId)
        {
            civilianId = 0;
            var instance = ResolveOwnedInstance(clicked);
            if (instance == null) return false;

            if (TryGetSnapshot(instance, out var snapshot))
            {
                civilianId = snapshot.Id;
                return true;
            }

            if (!_detached.TryGetValue(instance, out var detached)) return false;
            civilianId = detached.CivilianId;
            return true;
        }

        /// <summary>
        ///     Holds one civilian for an NPC interaction, facing <paramref name="faceTowards" />. False while the
        ///     simulation does not exist, for an unknown/already-held id, or at
        ///     <see cref="CrowdSimulationSettings.MaxHeld" />.
        /// </summary>
        public bool TryHold(int civilianId, Vector3 faceTowards)
        {
            if (_simulation == null || !_simulation.TryHold(civilianId, faceTowards)) return false;

            // Publish the accepted hold now: a snapshot reader may run before the next bind tick.
            if (_bindings.TryGetValue(civilianId, out var bound)) bound.IsHeld = true;
            return true;
        }

        /// <summary>Arms or clears one civilian's run gait; false while the simulation does not exist or for an unknown id.</summary>
        public bool SetFleeing(int civilianId, bool fleeing)
        {
            return _simulation != null && _simulation.SetFleeing(civilianId, fleeing);
        }

        /// <summary>Reads the current walker's threat-owned flee flag for the bound conversation.</summary>
        internal bool IsThreatFleeing(int civilianId)
        {
            return _simulation != null && _simulation.TryGetCivilian(civilianId, out var civilian)
                && civilian.Walker != null && civilian.Walker.IsThreatFleeing;
        }

        /// <summary>Points a held civilian at a moving speaker; ignored when the id is not held.</summary>
        public void UpdateHoldFacing(int civilianId, Vector3 faceTowards)
        {
            _simulation?.UpdateHoldFacing(civilianId, faceTowards);
        }

        /// <summary>
        ///     Ends one hold: <see cref="CivilianReleaseMode.Resume" /> returns it to sidewalk life,
        ///     <see cref="CivilianReleaseMode.Flee" /> arms the run gait away from the last facing, and
        ///     <see cref="CivilianReleaseMode.Detach" /> drops every crowd obligation and raises
        ///     <see cref="CivilianDetached" /> once.
        /// </summary>
        public bool Release(int civilianId, CivilianReleaseMode mode)
        {
            if (_simulation == null) return false;

            _bindings.TryGetValue(civilianId, out var bound);
            var instance = bound != null ? bound.Instance : null;
            var personId = -1;
            if (instance != null && TryGetSnapshot(instance, out var snapshot)) personId = snapshot.PersonId;

            if (!_simulation.Release(civilianId, mode)) return false;
            if (bound != null) bound.IsHeld = false;
            if (mode != CivilianReleaseMode.Detach) return true;

            DetachCivilianBinding(civilianId, personId, bound);
            return true;
        }

        /// <summary>
        ///     Drops the binding for a civilian that is already out of the simulation, exactly like the
        ///     <see cref="CivilianReleaseMode.Detach" /> release: the binding is forgotten, the body stays
        ///     visible and the gate forgets its pooled id, and the body joins <see cref="_detached" /> only
        ///     when one had bound, so <see cref="ReturnDetached" /> can pool it later. Raises
        ///     <see cref="CivilianDetached" /> once and returns the handed-over body (null when no body had
        ///     bound yet).
        /// </summary>
        private GameObject DetachCivilianBinding(int civilianId, int personId, BoundCivilian bound)
        {
            var body = bound != null ? bound.Instance : null;
            if (bound != null)
            {
                _bindings.Remove(civilianId);
                UntrackBoundCivilian(bound);
                // The body leaves the crowd visible and its pooled id stops being tracked by the gate.
                ReleaseCivilianVisual(bound, AgentVisualGate.Current);
            }

            if (body != null)
                _detached[body] = new DetachedCivilian(civilianId, bound != null ? bound.Prefab : null);

            // A detached body is no longer talkable: disable before listeners hear about it, so a started talk
            // ends with "They are gone." instead of the flung body staying a hover/proximity candidate.
            if (body != null)
            {
                var talkable = body.GetComponent<NpcTalkable>();
                if (talkable != null) talkable.enabled = false;
            }

            var handler = CivilianDetached;
            handler?.Invoke(civilianId, personId, body);
            return body;
        }

        /// <summary>
        ///     Puts a detached body back into the pool by its prefab: deactivated, re-parented under the crowd
        ///     root and enqueued for the next spawn. An object this crowd never detached is ignored with one log.
        /// </summary>
        public void ReturnDetached(GameObject go)
        {
            if (go == null) return;

            if (!_detached.TryGetValue(go, out var detached))
            {
                if (_loggedUnknownDetached) return;
                _loggedUnknownDetached = true;
                Debug.LogWarning("[CivilianCrowdSystem] ReturnDetached ignored an object this crowd never " +
                                 "detached from its simulation.", this);
                return;
            }

            _detached.Remove(go);
            if (detached.Prefab == null) return;

            go.SetActive(false);
            if (_crowdRoot != null) go.transform.SetParent(_crowdRoot, false);
            PoolFor(detached.Prefab).Enqueue(go);
        }

        /// <summary>
        ///     Gives a pooled body its one click target: a trigger capsule on the Ignore Raycast layer, created
        ///     the first time the instance is bound and never in a field initializer. Idempotent.
        /// </summary>
        private static void EnsureClickCollider(GameObject instance)
        {
            if (instance == null) return;

            instance.layer = ClickLayer;
            if (instance.GetComponent<CapsuleCollider>() != null) return;

            var clickTarget = instance.AddComponent<CapsuleCollider>();
            clickTarget.isTrigger = true;
            clickTarget.direction = 1;
            clickTarget.height = ClickCapsuleHeightMeters;
            clickTarget.radius = ClickCapsuleRadiusMeters;
            clickTarget.center = new Vector3(0f, ClickCapsuleCenterY, 0f);
        }

        private Queue<GameObject> PoolFor(GameObject prefab)
        {
            if (_pools.TryGetValue(prefab, out var pool)) return pool;

            pool = new Queue<GameObject>(8);
            _pools[prefab] = pool;
            return pool;
        }

        /// <summary>Walks up from a clicked child to the pooled instance this crowd owns (bound or detached).</summary>
        private GameObject ResolveOwnedInstance(GameObject clicked)
        {
            if (clicked == null) return null;

            var current = clicked.transform;
            while (current != null)
            {
                var candidate = current.gameObject;
                if (TryGetSnapshot(candidate, out _) || _detached.ContainsKey(candidate)) return candidate;
                current = current.parent;
            }

            return null;
        }

        /// <summary>
        ///     Reads the bound civilian whose root is <paramref name="instance" /> through the existing
        ///     <see cref="TryGetActiveCivilian" /> snapshot, so the id and person id come from one source.
        /// </summary>
        private bool TryGetSnapshot(GameObject instance, out CivilianSnapshot snapshot)
        {
            for (var i = 0; i < _activeCivilians.Count; i++)
            {
                if (!TryGetActiveCivilian(i, out var candidate)) continue;
                if (candidate.Transform == null || candidate.Transform.gameObject != instance) continue;

                snapshot = candidate;
                return true;
            }

            snapshot = default;
            return false;
        }

        private readonly struct DetachedCivilian
        {
            public DetachedCivilian(int civilianId, GameObject prefab)
            {
                CivilianId = civilianId;
                Prefab = prefab;
            }

            public int CivilianId { get; }
            public GameObject Prefab { get; }
        }
    }
}
