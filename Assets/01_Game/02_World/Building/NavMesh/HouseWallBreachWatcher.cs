// HouseWallBreachWatcher.cs
// Scope: the per-chunk-instance event relay between a tagged house wall and HouseWallBreachHost.
//
// WHY IT IS A COMPONENT ON THE CHUNK ROOT. HouseInteriorViewService is the only code that instances a baked
// storey chunk, and it is the only place that can attach this without a per-frame scan. One watcher per chunk
// (not per wall) keeps the install check to one GetComponent on the service's 0.2 s sync.
//
// WHY IT BINDS ON ENABLE. Chunk instances are pooled: SetActive(false) on release, SetActive(true) on rent.
// Binding again on every enable also means a wall destroyed while the chunk was pooled cannot leave a stale
// subscription behind, and a fresh wall is picked up the moment the chunk is returned to service.
//
// WHY ONLY THE SAME-GAMEOBJECT StructureHealth. HousePlanBaker tags the wall ROOT it can map to a plan edge;
// a window's StructureHealth can live on its child pane. Breaking the pane must not open the whole plan edge,
// so only the health on the tagged root is treated as the wall's death.
//
// WHY A WINDOW PIECE IS SKIPPED ENTIRELY. The window root carries BreakableWindow as well as HouseWallEdge (the
// shot path breaks its glass). Its root health dying is a pane swap, not a hole a person can walk through, so it
// must never reach NotifyWallDestroyed and disable the edge blocker. The skip is one GetComponent per tagged piece
// at bind time, and logs once.

using System;
using System.Collections.Generic;
using UnityEngine;
using Zombera.BuildingSystem;
using Zombera.Interiors;

namespace Zombera.World.Building.Navigation
{
    /// <summary>Relays a tagged wall's <c>StructureHealth.Destroyed</c> to the breach host.</summary>
    [DisallowMultipleComponent]
    [AddComponentMenu("")]
    public sealed class HouseWallBreachWatcher : MonoBehaviour
    {
        private sealed class WallBinding
        {
            public HouseWallEdge Edge;
            public StructureHealth Health;

            public void OnDestroyed()
            {
                if (Edge == null) return;

                var host = HouseWallBreachHost.Instance ?? HouseWallBreachHost.EnsureInstance();
                if (host != null) host.NotifyWallDestroyed(Edge);
            }
        }

        private static bool _installLogged;
        private static bool _windowSkipLogged;

        private readonly List<WallBinding> _bindings = new(8);
        private bool _bound;

        /// <summary>
        ///     Installs one watcher on a chunk instance. Idempotent: a chunk that already has one is left alone,
        ///     so the interior service may call this on every sync tick without adding components.
        /// </summary>
        public static void EnsureOn(GameObject chunkRoot)
        {
            if (chunkRoot == null) return;
            if (chunkRoot.GetComponent<HouseWallBreachWatcher>() != null) return;

            chunkRoot.AddComponent<HouseWallBreachWatcher>();
            if (_installLogged) return;

            _installLogged = true;
            Debug.Log("[HouseWallBreach] watching instantiated house chunk walls for breaches " +
                      "(first chunk: '" + chunkRoot.name + "').", chunkRoot);
        }

        private void OnEnable() => Bind();

        private void OnDisable() => Unbind();

        private void Bind()
        {
            if (_bound) return;

            _bound = true;
            _bindings.Clear();

            var edges = GetComponentsInChildren<HouseWallEdge>(true);
            for (var i = 0; i < edges.Length; i++)
            {
                var edge = edges[i];
                if (edge == null || edge.EdgeIndex < 0) continue;
                if (!edge.TryGetComponent<StructureHealth>(out var health) || health == null) continue;

                // A window piece carries BreakableWindow on the same object it tags. Breaking its glass must
                // never become a walkable breach: skip it here, once, instead of relying on the pane's health.
                if (edge.TryGetComponent<BreakableWindow>(out _))
                {
                    LogWindowSkippedOnce(edge);
                    continue;
                }

                var binding = new WallBinding { Edge = edge, Health = health };
                health.Destroyed += binding.OnDestroyed;
                _bindings.Add(binding);
            }
        }

        private static void LogWindowSkippedOnce(HouseWallEdge edge)
        {
            if (_windowSkipLogged) return;
            _windowSkipLogged = true;
            Debug.Log("[HouseWallBreach] window piece is not a breach and is not watched (first: edge=" +
                      edge.EdgeIndex + " '" + edge.name + "').", edge);
        }

        private void Unbind()
        {
            if (!_bound) return;

            _bound = false;
            for (var i = 0; i < _bindings.Count; i++)
            {
                var binding = _bindings[i];
                if (binding.Health != null) binding.Health.Destroyed -= binding.OnDestroyed;
            }

            _bindings.Clear();
        }
    }
}
