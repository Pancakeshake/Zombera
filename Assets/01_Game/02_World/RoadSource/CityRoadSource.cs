using System.Collections.Generic;
using UnityEngine;
using Zombera.Core;

namespace Zombera.World.Roads
{
    /// <summary>
    ///     One shared road-polyline source for traffic and the civilian crowd. Both systems used to resolve
    ///     the builder themselves, and traffic additionally demanded a non-empty
    ///     <see cref="RoadGameplayService.RoadGraph" />, so each had its own silent give-up path that no
    ///     log could describe.
    /// </summary>
    /// <remarks>
    ///     SOURCE ORDER. The city builder's serialized <see cref="CityPrefabRoadNetworkBuilder.CachedPolylines" />
    ///     is authoritative. When it is missing or empty, a non-empty gameplay graph is converted with
    ///     <see cref="GameplayRoadPolylineConverter" /> — including the case where that graph is the only
    ///     source and no builder exists at all.
    ///     <para>
    ///     IDLE COST. A scene search happens at most once a second and only while no source has produced
    ///     polylines; between checks the caller pays one float compare. Once ready, a per-frame reference
    ///     compare notices the builder replacing its cache, and a once-a-second check notices a pause or a
    ///     gameplay-graph rebuild.
    ///     </para>
    /// </remarks>
    public sealed class CityRoadSource
    {
        /// <summary>How often a missing source is searched for, and a ready fallback is revalidated.</summary>
        public const float ResolveIntervalSeconds = 1f;

        private static readonly RoadPolyline[] NoPolylines = System.Array.Empty<RoadPolyline>();

        private readonly List<RoadPolyline> _converted = new();

        private IReadOnlyList<RoadPolyline> _polylines = NoPolylines;
        private CityPrefabRoadNetworkBuilder _builder;
        private RoadGameplayService _roadService;
        private int _version;
        private int _adoptedCount = -1;
        private int _graphSignature;
        private float _nextResolveTime;
        private CityRoadWaitReason _waitReason = CityRoadWaitReason.NoGameState;
        private bool _usingBuilder;

        /// <summary>The last decided reason. Never recomputed by the getter, so reading it is free.</summary>
        public CityRoadWaitReason WaitReason => _waitReason;

        /// <summary>The builder the current polylines came from, or the last one found; may be null.</summary>
        public CityPrefabRoadNetworkBuilder Builder => _builder;

        /// <summary>The gameplay service used by the fallback; may be null.</summary>
        public RoadGameplayService RoadService => _roadService;

        /// <summary>Bumped whenever the polyline set changes, so consumers can rebuild once per change.</summary>
        public int Version => _version;

        /// <summary>
        ///     Returns the current polylines and their version. False means the caller must wait; read
        ///     <see cref="WaitReason" /> for why.
        /// </summary>
        public bool TryGetPolylines(out IReadOnlyList<RoadPolyline> polylines, out int version)
        {
            var now = Time.unscaledTime;

            if (_waitReason == CityRoadWaitReason.Ready)
            {
                if (now >= _nextResolveTime) RefreshWhileReady(now);
                else if (_usingBuilder) RefreshBuilderListIfReplaced();
            }
            else if (now >= _nextResolveTime)
            {
                Resolve(now);
            }
            else
            {
                // The idle path: one enum compare plus one float compare, no search and no allocation.
                polylines = NoPolylines;
                version = _version;
                return false;
            }

            if (_waitReason != CityRoadWaitReason.Ready)
            {
                polylines = NoPolylines;
                version = _version;
                return false;
            }

            polylines = _polylines;
            version = _version;
            return true;
        }

        private void Resolve(float now)
        {
            _nextResolveTime = now + ResolveIntervalSeconds;

            var manager = GameManager.HasInstance ? GameManager.Instance : null;
            if (manager == null)
            {
                SetWaiting(CityRoadWaitReason.NoGameState);
                return;
            }

            if (manager.CurrentState != GameState.Playing)
            {
                SetWaiting(CityRoadWaitReason.NotPlaying);
                return;
            }

            if (_builder == null)
                _builder = Object.FindFirstObjectByType<CityPrefabRoadNetworkBuilder>();
            if (_roadService == null)
                _roadService = Object.FindFirstObjectByType<RoadGameplayService>();

            var builderPolylines = _builder != null ? _builder.CachedPolylines : null;
            var hasBuilderPolylines = builderPolylines != null && builderPolylines.Count > 0;

            var graph = _roadService != null ? _roadService.RoadGraph : null;
            var graphHasSegments = graph != null && graph.Segments != null && graph.Segments.Count > 0;

            var converted = false;
            if (!hasBuilderPolylines && graphHasSegments)
            {
                converted = GameplayRoadPolylineConverter.TryConvert(graph, _converted, out _);
                _graphSignature = converted ? ComputeGraphSignature(graph) : 0;
            }

            var reason = CityRoadReadiness.Decide(
                true,
                true,
                _builder != null,
                hasBuilderPolylines,
                _roadService != null,
                graphHasSegments,
                converted);

            Apply(reason, builderPolylines);
        }

        /// <summary>Revalidates a ready source once a second: game state, the builder cache, or the fallback graph.</summary>
        private void RefreshWhileReady(float now)
        {
            _nextResolveTime = now + ResolveIntervalSeconds;

            var manager = GameManager.HasInstance ? GameManager.Instance : null;
            if (manager == null)
            {
                SetWaiting(CityRoadWaitReason.NoGameState);
                return;
            }

            if (manager.CurrentState != GameState.Playing)
            {
                SetWaiting(CityRoadWaitReason.NotPlaying);
                return;
            }

            if (_usingBuilder)
            {
                RefreshBuilderListIfReplaced();
                return;
            }

            // A builder that appeared after the fallback was adopted should take over: its polylines are
            // the authored ones, and the gameplay graph is only a stand-in.
            var builderPolylines = _builder != null ? _builder.CachedPolylines : null;
            if (builderPolylines != null && builderPolylines.Count > 0)
            {
                Adopt(builderPolylines, true);
                return;
            }

            var graph = _roadService != null ? _roadService.RoadGraph : null;
            if (graph == null || graph.Segments == null || graph.Segments.Count == 0)
            {
                SetWaiting(graph == null ? CityRoadWaitReason.NoRoadService : CityRoadWaitReason.RoadGraphEmpty);
                return;
            }

            var signature = ComputeGraphSignature(graph);
            if (signature == _graphSignature) return;

            if (GameplayRoadPolylineConverter.TryConvert(graph, _converted, out _))
            {
                _graphSignature = signature;
                Adopt(_converted, false);
                return;
            }

            SetWaiting(CityRoadWaitReason.NoPolylines);
        }

        private void RefreshBuilderListIfReplaced()
        {
            if (_builder == null)
            {
                SetWaiting(CityRoadWaitReason.NoBuilder);
                return;
            }

            var cached = _builder.CachedPolylines;
            var count = cached?.Count ?? 0;
            if (_usingBuilder && ReferenceEquals(cached, _polylines) && count == _adoptedCount) return;

            if (count == 0)
            {
                // Cleared: the gameplay graph may still supply the fallback, so re-resolve immediately.
                SetWaiting(CityRoadWaitReason.NoPolylines);
                _nextResolveTime = 0f;
                return;
            }

            Adopt(cached, true);
        }

        private void Apply(CityRoadWaitReason reason, IReadOnlyList<RoadPolyline> builderPolylines)
        {
            if (reason != CityRoadWaitReason.Ready)
            {
                SetWaiting(reason);
                return;
            }

            if (builderPolylines != null && builderPolylines.Count > 0)
                Adopt(builderPolylines, true);
            else
                Adopt(_converted, false);
        }

        private void Adopt(IReadOnlyList<RoadPolyline> polylines, bool fromBuilder)
        {
            var replaced = !ReferenceEquals(_polylines, polylines) || _adoptedCount != polylines.Count;

            _polylines = polylines;
            _adoptedCount = polylines.Count;
            _usingBuilder = fromBuilder;
            _waitReason = CityRoadWaitReason.Ready;
            if (replaced) _version++;
        }

        private void SetWaiting(CityRoadWaitReason reason)
        {
            // Keep the last adopted list: resuming from Paused re-adopts the same reference, and a
            // version bump there would make both consumers throw away their graph and their crowd/cars.
            _waitReason = reason;
        }

        /// <summary>
        ///     Cheap shape probe for the converted fallback: enough to notice a graph rebuilt or wiped at
        ///     runtime without hashing 80 polylines every second.
        /// </summary>
        private static int ComputeGraphSignature(GameplayRoadGraph graph)
        {
            var segments = graph.Segments;
            var signature = segments.Count;
            if (segments.Count == 0) return signature;

            var first = segments[0];
            if (first == null) return signature;

            signature = unchecked(signature * 31 + (int)first.roadType);
            var points = first.controlPoints;
            if (points == null || points.Count == 0) return signature;

            signature = unchecked(signature * 31 + points.Count);
            signature = unchecked(signature * 31 + Mathf.RoundToInt(points[0].x * 10f));
            signature = unchecked(signature * 31 + Mathf.RoundToInt(points[0].z * 10f));
            return signature;
        }
    }
}
