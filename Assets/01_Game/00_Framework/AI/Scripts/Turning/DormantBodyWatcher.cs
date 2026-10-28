// DormantBodyWatcher: one ticker for every dormant found body. A static registry (swap-remove) is
// checked against the cached player position every 0.5 s; bodies rolled to rise are queued with a
// seeded wake delay and woken from a pending list, never from a coroutine per body.
//
// The #if keeps this Unity-side component out of the offline test harness (UnityEngine.CoreModule only).


using System.Collections.Generic;
using UnityEngine;
using Zombera.Characters;
using Zombera.Systems;

namespace Zombera.AI.Turning
{
    /// <summary>
    ///     Ticks the distant check for all dormant bodies and wakes the ones the player has reached.
    ///     Allocation-free per tick after the lists have warmed up.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class DormantBodyWatcher : MonoBehaviour
    {
        private const float TickIntervalSeconds = 0.5f;
        private const float PlayerResolveIntervalSeconds = 1f;

        private static readonly List<DormantBody> _bodies = new(32);
        private static readonly List<PendingWake> _pending = new(16);

        private static DormantBodyWatcher _instance;
        private static Transform _playerTransform;
        private static float _nextPlayerResolveAt;
        private static bool _loggedAutoCreate;

        private float _nextTickAt;

        private struct PendingWake
        {
            public DormantBody Body;
            public float WakeAt;
        }

        /// <summary>Adds a body to the registry and makes sure one watcher is running.</summary>
        public static void Register(DormantBody body)
        {
            if (body == null) return;

            if (!_bodies.Contains(body)) _bodies.Add(body);

            EnsureWatcher();
        }

        /// <summary>Removes a body from both the registry and the pending wakes.</summary>
        public static void Unregister(DormantBody body)
        {
            if (body == null) return;

            RemoveBody(body);
            RemovePending(body);
            body.HasPendingWake = false;
        }

        private static void EnsureWatcher()
        {
            if (_instance != null) return;

            var host = new GameObject("[DormantBodyWatcher]");
            UnityEngine.Object.DontDestroyOnLoad(host);
            _instance = host.AddComponent<DormantBodyWatcher>();

            if (_loggedAutoCreate) return;

            _loggedAutoCreate = true;
            Debug.Log("[DormantBodyWatcher] Created on first dormant body.", host);
        }

        private void Update()
        {
            var now = Time.time;
            if (now < _nextTickAt) return;

            _nextTickAt = now + TickIntervalSeconds;

            ResolvePlayerTransform(now);
            FireDueWakes(now);
            ScheduleArrivals(now);
        }

        private static void ResolvePlayerTransform(float now)
        {
            if (_playerTransform != null && now < _nextPlayerResolveAt) return;

            _nextPlayerResolveAt = now + PlayerResolveIntervalSeconds;

            if (!UnitManager.HasInstance)
            {
                _playerTransform = null;
                return;
            }

            var player = UnitManager.Instance.FindFirstUnitByRole(UnitRole.Player);
            _playerTransform = player != null ? player.transform : null;
        }

        private static void ScheduleArrivals(float now)
        {
            if (_playerTransform == null) return;

            var playerPosition = _playerTransform.position;

            for (var i = _bodies.Count - 1; i >= 0; i--)
            {
                var body = _bodies[i];

                if (body == null)
                {
                    SwapRemoveBody(i);
                    continue;
                }

                // Bodies that never rise are never re-checked, and a queued body must not be queued twice.
                if (!body.IsDormant || !body.WillRise || body.HasPendingWake) continue;

                var offset = body.transform.position - playerPosition;
                if (offset.sqrMagnitude > body.WakeRadiusSqr) continue;

                body.HasPendingWake = true;
                _pending.Add(new PendingWake
                {
                    Body = body,
                    WakeAt = now + body.ResolveWakeDelay()
                });
            }
        }

        private static void FireDueWakes(float now)
        {
            for (var i = _pending.Count - 1; i >= 0; i--)
            {
                var pending = _pending[i];

                if (pending.Body == null || !pending.Body.IsDormant)
                {
                    SwapRemovePending(i);
                    continue;
                }

                if (now < pending.WakeAt) continue;

                SwapRemovePending(i);
                pending.Body.HasPendingWake = false;
                pending.Body.Wake();
            }
        }

        private static void RemoveBody(DormantBody body)
        {
            for (var i = _bodies.Count - 1; i >= 0; i--)
            {
                if (_bodies[i] != body) continue;

                SwapRemoveBody(i);
                return;
            }
        }

        private static void SwapRemoveBody(int index)
        {
            var last = _bodies.Count - 1;
            _bodies[index] = _bodies[last];
            _bodies.RemoveAt(last);
        }

        private static void RemovePending(DormantBody body)
        {
            for (var i = _pending.Count - 1; i >= 0; i--)
                if (_pending[i].Body == body)
                    SwapRemovePending(i);
        }

        private static void SwapRemovePending(int index)
        {
            var last = _pending.Count - 1;
            _pending[index] = _pending[last];
            _pending.RemoveAt(last);
        }
    }
}

