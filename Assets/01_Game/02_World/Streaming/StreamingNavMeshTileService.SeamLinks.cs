// StreamingNavMeshTileService.SeamLinks.cs
// Runtime links across the shared edge of two registered tile NavMeshes.
//
// WHY THIS EXISTS. Each 1 km world tile is its own NavMeshData baked from its own terrain and clipped
// to its own bounds (StreamingNavMeshTileService.BakeSync.cs BuildTileBounds/BuildNavMeshSources).
// Both sides carry NavMesh right up to the seam, but with no shared polygons and no link the two
// instances are disconnected islands: measured 64/64 cross-seam NavMesh.CalculatePath calls return
// PathPartial and end 0.4-0.7 m short of the edge, while 24/24 paths inside one tile are PathComplete.
// This partial samples both sides of each shared edge and installs NavMeshLink segments across it.
//
// The owner is still this service: links are added when a tile's NavMesh is registered and removed
// when it is removed or replaced. All of it is inactive unless enableSeamLinks is on, the service is
// driving the runtime NavMesh, and the application is actually playing.
//
// The run/segment grouping lives in StreamingNavMeshTileService.SeamLinks.Plan.cs so it is pure and
// can be tested without Unity.

using System.Collections.Generic;
using UnityEngine;
using UnityEngine.AI;
using Zombera.World.CityPipeline.WorldBuilder.Tiles;

namespace Zombera.World
{
    public sealed partial class StreamingNavMeshTileService
    {
        [Header("Seam Links")]
        [Tooltip("Bridge each shared 1 km tile edge with NavMeshLink segments when both neighbouring tiles are " +
                 "registered. Off removes nothing that is already built and disables all new seam work.")]
        [SerializeField]
        private bool enableSeamLinks = true;

        [Tooltip("Distance between sample stations along a shared tile edge, in metres. A 1 km edge is about " +
                 "1000 stations at the default.")]
        [SerializeField]
        [Min(0.1f)]
        private float seamLinkSampleStepMeters = 1f;

        [Tooltip("Each link endpoint is this far inside its own tile. Must exceed the measured 0.7 m NavMesh " +
                 "erosion at an unstitched tile edge.")]
        [SerializeField]
        [Min(0.1f)]
        private float seamLinkInsetMeters = 1f;

        [Tooltip("NavMesh.SamplePosition snap radius for each side of the edge, in metres.")]
        [SerializeField]
        [Min(0.05f)]
        private float seamLinkSnapRadiusMeters = 1.25f;

        [Tooltip("Longest single NavMeshLink segment along the seam, in metres. Longer accepted runs are split " +
                 "into consecutive segments of at most this width.")]
        [SerializeField]
        [Min(0.5f)]
        private float seamLinkMaxWidthMeters = 16f;

        [Tooltip("Fixed height tolerance for one seam station, kept as the flat-ground allowance. Above it a " +
                 "station is accepted only when the terrain itself rises across the station by about as much " +
                 "(plus a 0.3 m margin). Default 0.75 matches the bake's agentClimb. The stored value is " +
                 "clamped to at most 0.75, so a scene value cannot widen the flat-ground allowance.")]
        [SerializeField]
        [Min(0.05f)]
        private float seamLinkMaxHeightDeltaMeters = 0.75f;

        // The bake's agentSlope, the slack allowed above the terrain's own rise across a station, and the
        // largest base tolerance the rule will accept. The station tolerance is derived from these in code;
        // only the base tolerance above is serialized.
        private const float SeamLinkBakeMaxSlopeDegrees = 45f;
        private const float SeamLinkHeightMarginMeters = 0.3f;
        private const float SeamLinkMaxBaseHeightDeltaMeters = 0.75f;

        [Tooltip("Maximum seam stations sampled per frame across all queued edges. An edge is about 1000 " +
                 "stations, so the work is spread over several frames.")]
        [SerializeField]
        [Min(1)]
        private int seamLinkSamplesPerFrame = 256;

        private readonly Dictionary<SeamEdgeKey, List<NavMeshLinkInstance>> _seamLinksByEdge = new();
        private readonly Dictionary<SeamEdgeKey, SeamEdgeJob> _seamJobs = new();
        private readonly Queue<SeamEdgeKey> _seamJobQueue = new();
        private readonly HashSet<SeamEdgeKey> _seamJobQueued = new();
        private readonly List<SeamEdgeKey> _seamKeyScratch = new(8);

        /// <summary>Links currently registered by this service.</summary>
        public int SeamLinkCount
        {
            get
            {
                var count = 0;
                foreach (var pair in _seamLinksByEdge) count += pair.Value.Count;
                return count;
            }
        }

        /// <summary>Seam edges that still have station work queued or in progress.</summary>
        public int PendingSeamEdgeCount => _seamJobs.Count;

        private bool CanMaintainSeamLinks => enableSeamLinks && Application.isPlaying && IsDrivingRuntimeNavMesh;

        private readonly struct SeamEdgeKey : System.IEquatable<SeamEdgeKey>
        {
            public SeamEdgeKey(WorldTileCoord a, WorldTileCoord b)
            {
                A = a;
                B = b;
            }

            public WorldTileCoord A { get; }
            public WorldTileCoord B { get; }

            public bool Involves(WorldTileCoord coord) => A == coord || B == coord;

            public bool Equals(SeamEdgeKey other) => A == other.A && B == other.B;
            public override bool Equals(object obj) => obj is SeamEdgeKey other && Equals(other);

            public override int GetHashCode() => unchecked((A.GetHashCode() * 397) ^ B.GetHashCode());

            public override string ToString() => A + "-" + B;
        }

        private sealed class SeamEdgeJob
        {
            public SeamEdgeKey Key;

            /// <summary>True when the edge is a line of constant X (the tiles are X neighbours).</summary>
            public bool ConstantX;

            public float EdgeCoord;
            public float AlongStart;
            public float AlongEnd;
            public float SampleStep;
            public int StationCount;
            public int NextStation;
            public int CreatedLinkCount;

            /// <summary>
            ///     Horizontal span between a station's two sampled endpoints (2 * inset). A station's height cap
            ///     is what the bake's maximum slope allows over this span.
            /// </summary>
            public float SlopeSpanMeters;

            public Terrain TerrainA;
            public Terrain TerrainB;
            public readonly SeamLinkRunPlanner Planner = new();
        }

        // ---------------------------------------------------------------- registration / removal hooks

        /// <summary>
        ///     Queues every shared edge this tile now has with an already-registered 4-neighbour. Called
        ///     after the tile's instances are in <see cref="_tiles" /> from every registration path: the
        ///     baked-cache hit, the synchronous bake and the asynchronous bake completion.
        /// </summary>
        private void OnTileNavMeshRegistered(WorldTileCoord coord)
        {
            // The region-rebake bookkeeping must run even when seam links are switched off.
            OnTileRegisteredForRegionRebake(coord);

            if (!CanMaintainSeamLinks) return;

            EnqueueSeamEdgeWithNeighbour(coord, new WorldTileCoord(coord.X - 1, coord.Z));
            EnqueueSeamEdgeWithNeighbour(coord, new WorldTileCoord(coord.X + 1, coord.Z));
            EnqueueSeamEdgeWithNeighbour(coord, new WorldTileCoord(coord.X, coord.Z - 1));
            EnqueueSeamEdgeWithNeighbour(coord, new WorldTileCoord(coord.X, coord.Z + 1));
        }

        private void EnqueueSeamEdgeWithNeighbour(WorldTileCoord coord, WorldTileCoord neighbour)
        {
            if (!_tiles.ContainsKey(neighbour)) return;
            if (!TryResolveTileInfoFromStream(coord, out var first)) return;
            if (!TryResolveTileInfoFromStream(neighbour, out var second)) return;
            if (!TryCreateSeamEdgeJob(first, second, out var job)) return;

            QueueSeamEdgeJob(job);
        }

        /// <summary>Drops every link and every queued station for an edge that a removed tile touched.</summary>
        private void OnTileNavMeshRemoved(WorldTileCoord coord)
        {
            if (_seamLinksByEdge.Count > 0)
            {
                _seamKeyScratch.Clear();
                foreach (var pair in _seamLinksByEdge)
                    if (pair.Key.Involves(coord))
                        _seamKeyScratch.Add(pair.Key);

                for (var i = 0; i < _seamKeyScratch.Count; i++) RemoveSeamLinks(_seamKeyScratch[i]);
            }

            if (_seamJobs.Count > 0)
            {
                _seamKeyScratch.Clear();
                foreach (var pair in _seamJobs)
                    if (pair.Key.Involves(coord))
                        _seamKeyScratch.Add(pair.Key);

                for (var i = 0; i < _seamKeyScratch.Count; i++) CancelSeamJob(_seamKeyScratch[i]);
            }
        }

        private void ClearSeamLinkState()
        {
            _seamKeyScratch.Clear();
            foreach (var pair in _seamLinksByEdge) _seamKeyScratch.Add(pair.Key);
            for (var i = 0; i < _seamKeyScratch.Count; i++) RemoveSeamLinks(_seamKeyScratch[i]);

            _seamJobs.Clear();
            _seamJobQueued.Clear();
            _seamJobQueue.Clear();
            _seamKeyScratch.Clear();
        }

        // ---------------------------------------------------------------- edge geometry

        private bool TryCreateSeamEdgeJob(WorldTileInfo first, WorldTileInfo second, out SeamEdgeJob job)
        {
            job = null;

            var dx = second.Coord.X - first.Coord.X;
            var dz = second.Coord.Z - first.Coord.Z;
            if (dx * dx + dz * dz != 1) return false;

            var a = IsCoordBefore(first.Coord, second.Coord) ? first : second;
            var b = IsCoordBefore(first.Coord, second.Coord) ? second : first;
            var rectA = a.WorldRectXZ;
            var rectB = b.WorldRectXZ;

            var constantX = dx != 0;
            var edgeCoord = constantX
                ? (rectA.xMax + rectB.xMin) * 0.5f
                : (rectA.yMax + rectB.yMin) * 0.5f;
            var alongStart = constantX
                ? Mathf.Max(rectA.yMin, rectB.yMin)
                : Mathf.Max(rectA.xMin, rectB.xMin);
            var alongEnd = constantX
                ? Mathf.Min(rectA.yMax, rectB.yMax)
                : Mathf.Min(rectA.xMax, rectB.xMax);

            var length = alongEnd - alongStart;
            if (length < 0.5f) return false;

            var step = Mathf.Max(0.1f, seamLinkSampleStepMeters);
            job = new SeamEdgeJob
            {
                Key = new SeamEdgeKey(a.Coord, b.Coord),
                ConstantX = constantX,
                EdgeCoord = edgeCoord,
                AlongStart = alongStart,
                AlongEnd = alongEnd,
                SampleStep = step,
                StationCount = Mathf.Max(2, Mathf.FloorToInt(length / step) + 1),
                SlopeSpanMeters = 2f * Mathf.Max(0.05f, seamLinkInsetMeters),
                TerrainA = a.Terrain,
                TerrainB = b.Terrain
            };

            return true;
        }

        private static bool IsCoordBefore(WorldTileCoord first, WorldTileCoord second)
        {
            return first.X != second.X ? first.X < second.X : first.Z < second.Z;
        }

        // ---------------------------------------------------------------- job queue

        private void QueueSeamEdgeJob(SeamEdgeJob job)
        {
            // Re-planning an edge always starts from no links: a re-registered tile can have moved the
            // ground under the old segments, so keeping them would leave a link to stale geometry.
            RemoveSeamLinks(job.Key);
            _seamJobs[job.Key] = job;
            if (_seamJobQueued.Add(job.Key)) _seamJobQueue.Enqueue(job.Key);
        }

        private void CancelSeamJob(SeamEdgeKey key)
        {
            _seamJobs.Remove(key);
            _seamJobQueued.Remove(key);
            RemoveSeamLinks(key);
        }

        private void RemoveSeamLinks(SeamEdgeKey key)
        {
            if (!_seamLinksByEdge.TryGetValue(key, out var links)) return;

            for (var i = 0; i < links.Count; i++)
            {
                var instance = links[i];
                if (NavMesh.IsLinkValid(instance)) NavMesh.RemoveLink(instance);
            }

            links.Clear();
            _seamLinksByEdge.Remove(key);
        }

        /// <summary>
        ///     Samples the queued edges within the per-frame station budget and installs the segments
        ///     produced. Called from <see cref="Update" /> after the tile bake queue.
        /// </summary>
        private void ProcessSeamLinkQueue()
        {
            if (!CanMaintainSeamLinks || !IsWorldSessionStateForNavMeshWork()) return;
            if (_seamJobQueue.Count == 0) return;

            var budget = Mathf.Max(1, seamLinkSamplesPerFrame);
            var visits = _seamJobQueue.Count;

            while (budget > 0 && _seamJobQueue.Count > 0 && visits-- > 0)
            {
                var key = _seamJobQueue.Dequeue();
                _seamJobQueued.Remove(key);

                if (!_seamJobs.TryGetValue(key, out var job)) continue;

                if (!_tiles.ContainsKey(job.Key.A) || !_tiles.ContainsKey(job.Key.B))
                {
                    CancelSeamJob(key);
                    continue;
                }

                budget -= ProcessSeamJobStations(job, budget);
                CreateSeamLinks(job);

                if (job.NextStation < job.StationCount)
                {
                    _seamJobQueued.Add(key);
                    _seamJobQueue.Enqueue(key);
                    continue;
                }

                job.Planner.Complete();
                CreateSeamLinks(job);
                _seamJobs.Remove(key);
                LogSeamEdgeCompleted(job);
            }
        }

        private int ProcessSeamJobStations(SeamEdgeJob job, int budget)
        {
            var used = 0;
            while (used < budget && job.NextStation < job.StationCount)
            {
                var index = job.NextStation++;
                var along = Mathf.Min(job.AlongStart + index * job.SampleStep, job.AlongEnd);
                var valid = TrySampleSeamStation(job, along, out var aY, out var bY, out var terrainDelta);

                job.Planner.AddStation(
                    index,
                    along,
                    valid,
                    valid ? aY : 0f,
                    valid ? bY : 0f,
                    valid
                        ? MaxHeightDeltaForStation(
                            terrainDelta,
                            job.SlopeSpanMeters,
                            SeamLinkBakeMaxSlopeDegrees,
                            SeamLinkHeightMarginMeters,
                            Mathf.Clamp(seamLinkMaxHeightDeltaMeters, 0.05f, SeamLinkMaxBaseHeightDeltaMeters))
                        : 0f,
                    seamLinkMaxWidthMeters);

                used++;
            }

            return used;
        }

        // ---------------------------------------------------------------- sampling

        private bool TrySampleSeamStation(SeamEdgeJob job, float along, out float aY, out float bY,
            out float terrainDelta)
        {
            aY = 0f;
            bY = 0f;
            terrainDelta = 0f;

            var inset = Mathf.Max(0.05f, seamLinkInsetMeters);
            var aX = job.ConstantX ? job.EdgeCoord - inset : along;
            var aZ = job.ConstantX ? along : job.EdgeCoord - inset;
            var bX = job.ConstantX ? job.EdgeCoord + inset : along;
            var bZ = job.ConstantX ? along : job.EdgeCoord + inset;

            var filter = CreateSeamQueryFilter();
            var snapRadius = Mathf.Max(0.05f, seamLinkSnapRadiusMeters);
            var aPoint = new Vector3(aX, TerrainHeight(job.TerrainA, aX, aZ), aZ);
            var bPoint = new Vector3(bX, TerrainHeight(job.TerrainB, bX, bZ), bZ);

            // Free: both terrain heights are already sampled for the query origins, so the station's terrain
            // rise costs no extra Terrain.SampleHeight call next to the two NavMesh samples below.
            terrainDelta = Mathf.Abs(bPoint.y - aPoint.y);

            if (!NavMesh.SamplePosition(aPoint, out var hitA, snapRadius, filter)) return false;
            if (!NavMesh.SamplePosition(bPoint, out var hitB, snapRadius, filter)) return false;
            if (!IsOnOwnSide(hitA.position, job, true)) return false;
            if (!IsOnOwnSide(hitB.position, job, false)) return false;

            aY = hitA.position.y;
            bY = hitB.position.y;
            return true;
        }

        private static bool IsOnOwnSide(Vector3 hit, SeamEdgeJob job, bool aSide)
        {
            const float tolerance = 0.01f;
            var coordinate = job.ConstantX ? hit.x : hit.z;
            return aSide
                ? coordinate <= job.EdgeCoord + tolerance
                : coordinate >= job.EdgeCoord - tolerance;
        }

        private NavMeshQueryFilter CreateSeamQueryFilter()
        {
            return new NavMeshQueryFilter
            {
                agentTypeID = ResolvePrimaryAgentTypeId(),
                areaMask = NavMesh.AllAreas
            };
        }

        private static float TerrainHeight(Terrain terrain, float x, float z)
        {
            if (terrain == null || terrain.terrainData == null) return 0f;
            return terrain.SampleHeight(new Vector3(x, 0f, z)) + terrain.transform.position.y;
        }

        // ---------------------------------------------------------------- link creation

        private void CreateSeamLinks(SeamEdgeJob job)
        {
            var segments = job.Planner.Segments;
            if (segments.Count == 0) return;

            if (!_seamLinksByEdge.TryGetValue(job.Key, out var links))
            {
                links = new List<NavMeshLinkInstance>(8);
                _seamLinksByEdge[job.Key] = links;
            }

            var maxWidth = Mathf.Max(0.5f, seamLinkMaxWidthMeters);
            var agentTypeId = ResolvePrimaryAgentTypeId();

            for (var i = 0; i < segments.Count; i++)
            {
                var segment = segments[i];
                var width = Mathf.Min(segment.Width, maxWidth);
                if (width <= 0.01f) continue;

                var data = new NavMeshLinkData
                {
                    startPosition = SeamWorldPoint(job, segment.MidAlong, segment.MidAY, true),
                    endPosition = SeamWorldPoint(job, segment.MidAlong, segment.MidBY, false),
                    width = width,
                    bidirectional = true,
                    area = 0,
                    costModifier = -1f,
                    agentTypeID = agentTypeId
                };

                var instance = NavMesh.AddLink(data);
                if (!NavMesh.IsLinkValid(instance)) continue;

                links.Add(instance);
                job.CreatedLinkCount++;
            }

            segments.Clear();
        }

        private Vector3 SeamWorldPoint(SeamEdgeJob job, float along, float y, bool aSide)
        {
            var inset = Mathf.Max(0.05f, seamLinkInsetMeters);
            var offset = aSide ? -inset : inset;
            return job.ConstantX
                ? new Vector3(job.EdgeCoord + offset, y, along)
                : new Vector3(along, y, job.EdgeCoord + offset);
        }

        private void LogSeamEdgeCompleted(SeamEdgeJob job)
        {
            if (!logFocusedNavMeshDiagnostics) return;

            Debug.Log(
                "[StreamingNavMeshTileService] seam edge " + job.Key +
                " stations=" + job.StationCount +
                " links=" + job.CreatedLinkCount,
                this);
        }
    }
}
