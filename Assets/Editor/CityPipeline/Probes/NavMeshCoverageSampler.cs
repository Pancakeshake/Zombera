#if UNITY_EDITOR
// NavMeshCoverageSampler.cs
// Everything the coverage probe measures about one point XZ, with the budget enforced INSIDE the call.
//
// The probe runs synchronously on the editor main thread, so a caller that "remembers" to check a counter is
// not a bound. Every point, every NavMesh.SamplePosition and every path calculation is charged through
// TryBeginPoint/TryQuery; when the budget trips, every later call refuses. Settings come from the LIVE
// service (serialized primaryAgentTypeId, then NavMesh.GetSettingsByID, then the active
// MovementGroundingProfile) because a diagnostic that prints a constant cannot settle what the bake used.
//
// ROAD_SURFACE_OFFMESH is never emitted here: roads are not NavMesh bake sources (r2 section 2), so a road
// point can only restate a hole another cause already explains, and the road index did not fit the cap.
// roadDistanceM is therefore -1 (unknown) and sidewalk stays false.
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using UnityEngine.AI;
using Zombera.Systems;
using Zombera.World;
using Zombera.World.CityPipeline.WorldBuilder;
using Zombera.World.CityPipeline.WorldBuilder.Tiles;
namespace Zombera.Editor
{
    /// <summary>What the service actually bakes with, resolved live rather than assumed.</summary>
    public struct NavMeshCoverageLiveSettings
    {
        public const float HeightMismatchM = 0.5f;
        public const float CoveredRadiusM = 0.35f;
        public int AgentTypeId;
        public string AgentTypeSource;
        public NavMeshBuildSettings Build;
        public float VoxelSize, NavMeshTileMeters, TileBoundsPaddingMeters, VerticalHalfExtentMeters, MinRegionArea;
        public int TileSizeVoxels;
        public bool VoxelOverride, TileSizeOverride, UseBakedCache;
        public int BlockerMask;

        /// <summary>Predicted seam band: both tiles erode by the bake radius, and the voxel quantises it.</summary>
        public float SeamBandM => 2f * Mathf.Max(0f, Build.agentRadius) + Mathf.Max(0.01f, VoxelSize);
        public static bool TryResolve(
            StreamingNavMeshTileService service, out NavMeshCoverageLiveSettings live, out string error)
        {
            live = default;
            error = null;
            var agentTypeId = 0;
            var source = "fallback:0";
            var blockerMask = 1 << 7;
            var useCache = false;
            if (service != null)
            {
                var serialized = new SerializedObject(service);
                var agent = serialized.FindProperty("primaryAgentTypeId");
                if (agent != null) { agentTypeId = agent.intValue; source = "service:primaryAgentTypeId"; }
                var mask = serialized.FindProperty("navMeshBlockerLayerMask");
                if (mask != null) blockerMask = mask.intValue;
                var cache = serialized.FindProperty("useBakedNavMeshCache");
                if (cache != null) useCache = cache.boolValue;
            }
            if (!TrySettings(agentTypeId, out var settings, ref source))
            {
                error = "cannot resolve NavMesh agent type settings (id " + agentTypeId + ")";
                return false;
            }
            var profile = MovementGroundingSettings.Active;
            if (profile != null) profile.ApplyNavMeshBuildSettings(ref settings);
            live = new NavMeshCoverageLiveSettings
            {
                AgentTypeId = settings.agentTypeID, AgentTypeSource = source, Build = settings,
                VoxelSize = settings.voxelSize, TileSizeVoxels = settings.tileSize,
                NavMeshTileMeters = settings.tileSize * Mathf.Max(0.01f, settings.voxelSize),
                TileBoundsPaddingMeters = profile != null ? profile.NavMeshTileBoundsPadding : 0f,
                VerticalHalfExtentMeters = profile != null ? profile.NavMeshVerticalHalfExtent : 0f,
                MinRegionArea = settings.minRegionArea,
                VoxelOverride = settings.overrideVoxelSize, TileSizeOverride = settings.overrideTileSize,
                UseBakedCache = useCache, BlockerMask = blockerMask == 0 ? 1 << 7 : blockerMask
            };
            return true;
        }
        private static bool TrySettings(int agentTypeId, out NavMeshBuildSettings settings, ref string source)
        {
            try { settings = NavMesh.GetSettingsByID(agentTypeId); return true; }
            catch (System.Exception) { source += "+invalid-id"; }
            // An unknown agent type falls back to Unity's default humanoid rather than aborting a probe.
            try { settings = NavMesh.GetSettingsByID(0); return true; }
            catch (System.Exception) { settings = default; return false; }
        }
    }

    /// <summary>World state the sampler measures against: tiles, settings, blockers, water.</summary>
    public sealed class NavMeshCoverageContext
    {
        private static readonly Collider[] Overlaps = new Collider[32];
        private readonly List<WorldTileInfo> _tiles = new(256);
        private readonly Dictionary<long, NavMeshCoverageTileGate> _gates = new(256);
        private IWorldHydrologyQuery _water;
        public StreamingNavMeshTileService Service { get; private set; }
        public NavMeshCoverageLiveSettings Settings { get; private set; }
        public NavMeshQueryFilter Filter { get; private set; }
        public IReadOnlyList<WorldTileInfo> Tiles => _tiles;
        public float HeightMismatchM => NavMeshCoverageLiveSettings.HeightMismatchM;
        public float CoveredRadiusM => NavMeshCoverageLiveSettings.CoveredRadiusM;
        public float SeamBandM => Settings.SeamBandM;
        public static bool TryCreate(
            StreamingNavMeshTileService service, out NavMeshCoverageContext context, out string error)
        {
            context = new NavMeshCoverageContext { Service = service };
            if (!NavMeshCoverageLiveSettings.TryResolve(service, out var live, out error)) return false;
            context.Settings = live;
            context.Filter = new NavMeshQueryFilter { areaMask = NavMesh.AllAreas, agentTypeID = live.AgentTypeId };
            context.CollectTiles();
            if (context._tiles.Count == 0)
            {
                error = "no world tile has a live Terrain (the catalog is empty and no active terrain exists)";
                return false;
            }
            var builder = Object.FindFirstObjectByType<WorldBuilderService>(FindObjectsInactive.Include);
            context._water = builder != null ? builder.HydrologyQuery : null;
            return true;
        }
        private void CollectTiles()
        {
            var catalog = Object.FindFirstObjectByType<WorldTileCatalog>(FindObjectsInactive.Include);
            if (catalog == null) return;
            var buffer = new List<WorldTileInfo>(256);
            catalog.CopyTilesAtOrAbove(WorldTileState.TerrainReady, buffer);
            for (var i = 0; i < buffer.Count; i++)
                if (buffer[i].Terrain != null && buffer[i].Terrain.terrainData != null)
                    _tiles.Add(buffer[i]);
        }

        /// <summary>The catalog tile that owns this XZ, or false outside the world.</summary>
        public bool FindTile(float x, float z, out WorldTileInfo tile)
        {
            var point = new Vector2(x, z);
            for (var i = 0; i < _tiles.Count; i++)
            {
                if (!_tiles[i].WorldRectXZ.Contains(point)) continue;
                tile = _tiles[i];
                return true;
            }
            tile = default;
            return false;
        }
        public bool TryGetTile(WorldTileCoord coord, out WorldTileInfo tile)
        {
            for (var i = 0; i < _tiles.Count; i++)
            {
                if (_tiles[i].Coord != coord) continue;
                tile = _tiles[i];
                return true;
            }
            tile = default;
            return false;
        }

        /// <summary>Memoized per tile: the service's own settled answer, with its reason string shared.</summary>
        public NavMeshCoverageTileGate Gate(WorldTileInfo tile)
        {
            var key = ((long)tile.Coord.X << 32) ^ (uint)tile.Coord.Z;
            if (_gates.TryGetValue(key, out var gate)) return gate;
            if (Service == null)
            {
                gate = new NavMeshCoverageTileGate(false, "no-service");
            }
            else
            {
                var centre = tile.WorldRectXZ.center;
                var settled = Service.IsNavMeshTileSettledAt(
                    new Vector3(centre.x, 0f, centre.y), out var reason);
                gate = new NavMeshCoverageTileGate(settled, reason ?? "unknown");
            }
            _gates[key] = gate;
            return gate;
        }

        /// <summary>Ground height from the owner terrain, or false outside the world.</summary>
        public bool TryGroundY(float x, float z, out float metres)
        {
            metres = 0f;
            if (!FindTile(x, z, out var tile) || tile.Terrain == null || tile.Terrain.terrainData == null)
                return false;
            metres = tile.Terrain.SampleHeight(new Vector3(x, 0f, z)) + tile.Terrain.transform.position.y;
            return true;
        }

        /// <summary>
        ///     Carving obstacles by physics proximity, not a bounds sweep. A door obstacle shares a hierarchy with
        ///     its leaf collider, so a sphere at the point finds it; an obstacle with no collider anywhere in its
        ///     hierarchy is invisible to this.
        /// </summary>
        public bool TryObstacle(float x, float y, float z, out string name)
        {
            name = null;
            var count = Physics.OverlapSphereNonAlloc(
                new Vector3(x, y + 1f, z), 2.5f, Overlaps, Physics.AllLayers, QueryTriggerInteraction.Ignore);
            for (var i = 0; i < count; i++)
            {
                var collider = Overlaps[i];
                if (collider == null) continue;
                var obstacle = collider.GetComponentInParent<NavMeshObstacle>();
                if (obstacle == null || !obstacle.carving) continue;
                // The sphere finds it NEARBY; only the obstacle's own box may claim the point.
                var local = obstacle.transform.InverseTransformPoint(new Vector3(x, y, z));
                var half = obstacle.size * 0.5f;
                if (Mathf.Abs(local.x) > half.x + 0.5f || Mathf.Abs(local.z) > half.z + 0.5f) continue;
                name = obstacle.name;
                return true;
            }
            return false;
        }

        /// <summary>Water depth at XZ, or false when live hydrology is unavailable.</summary>
        public bool TryWaterDepth(float x, float z, out float depth)
        {
            depth = 0f;
            if (_water == null) return false;
            try
            {
                depth = _water.SampleWaterDepth(new Vector2(x, z));
                return true;
            }
            catch (System.Exception exception)
            {
                _water = null;
                Debug.LogWarning("[NavMeshCoverage] hydrology query failed, water left unknown: " +
                                 exception.GetType().Name + ": " + exception.Message);
                return false;
            }
        }
    }

    /// <summary>Budget-enforcing point sampler. Every world query in the probe goes through this class.</summary>
    public sealed class NavMeshCoverageSampler
    {
        public const float MaxElapsedMs = 3000f;
        private static readonly float[] Radii = { 0.35f, 1f, 2f, 4f, 8f, 15f };
        private static readonly RaycastHit[] Hits = new RaycastHit[32];
        private static readonly Vector3[] Corners = new Vector3[512];
        private readonly int _pointBudget;
        private readonly int _queryBudget;
        private readonly System.Diagnostics.Stopwatch _watch = System.Diagnostics.Stopwatch.StartNew();
        private readonly NavMeshPath _path = new();
        private int _points;
        private int _queries;
        public NavMeshCoverageSampler(int pointBudget)
        {
            _pointBudget = Mathf.Max(1, pointBudget);
            _queryBudget = Mathf.Max(600000, _pointBudget * 3);
        }
        public int PointBudget => _pointBudget;
        public int QueryBudget => _queryBudget;
        public int PointsUsed => _points;
        public int QueriesUsed => _queries;
        public float ElapsedMs => (float)_watch.Elapsed.TotalMilliseconds;
        public bool Exhausted { get; private set; }
        public string ExhaustReason { get; private set; }
        private bool TryBeginPoint()
        {
            if (Exhausted) return false;
            if (_points >= _pointBudget) return Exhaust("points");
            if (_watch.Elapsed.TotalMilliseconds >= MaxElapsedMs) return Exhaust("elapsedMs");
            _points++;
            return true;
        }
        private bool TryQuery(int count)
        {
            if (Exhausted) return false;
            if (_queries + count > _queryBudget) return Exhaust("queries");
            _queries += count;
            return true;
        }
        private bool Exhaust(string reason)
        {
            if (!Exhausted) { Exhausted = true; ExhaustReason = reason; }
            return false;
        }

        /// <summary>
        ///     Measures one point. False only when the point could not be BEGUN (budget gone); a point that runs
        ///     out of query budget mid-way comes back NOT_SAMPLED so the caller still counts it.
        /// </summary>
        public bool TryMeasure(
            NavMeshCoverageContext context, float x, float z, out NavMeshCoverageSample sample)
        {
            sample = default;
            sample.X = x;
            sample.Z = z;
            sample.RoadDistanceM = -1f;
            sample.WaterDepthM = -1f;
            sample.RayLayer = -1;
            sample.HitTileX = -9999;
            sample.HitTileZ = -9999;
            sample.Cause = NavMeshCoverageCause.NotSampled;
            if (!TryBeginPoint()) return false;
            if (!context.FindTile(x, z, out var tile) ||
                tile.Terrain == null || tile.Terrain.terrainData == null)
            {
                sample.Cause = NavMeshCoverageCause.OutOfTerrain;
                return true;
            }
            var position = tile.Terrain.transform.position;
            var size = tile.Terrain.terrainData.size;
            var rect = tile.WorldRectXZ;
            sample.HasTerrain = true;
            sample.TileX = tile.Coord.X;
            sample.TileZ = tile.Coord.Z;
            sample.TerrainY = tile.Terrain.SampleHeight(new Vector3(x, 0f, z)) + position.y;
            sample.SlopeDeg = tile.Terrain.terrainData.GetSteepness(
                Mathf.Clamp01((x - position.x) / Mathf.Max(0.01f, size.x)),
                Mathf.Clamp01((z - position.z) / Mathf.Max(0.01f, size.z)));
            sample.SeamDistanceM = Mathf.Min(
                Mathf.Min(x - rect.xMin, rect.xMax - x), Mathf.Min(z - rect.yMin, rect.yMax - z));
            var gate = context.Gate(tile);
            sample.TileState = gate.Reason;
            if (!gate.Settled)
            {
                sample.Cause = NavMeshCoverageCause.TileNotBuilt;
                return true;
            }
            TryCover(context, ref sample);
            if (Exhausted)
            {
                sample.Cause = NavMeshCoverageCause.NotSampled;
                return true;
            }
            sample.Cause = sample.Covered ? NavMeshCoverageCause.Covered : ClassifyHole(context, ref sample);
            return true;
        }

        /// <summary>Coverage: a hit within the tight radius AND within 0.5 m vertically of the ground.</summary>
        private void TryCover(NavMeshCoverageContext context, ref NavMeshCoverageSample sample)
        {
            var origin = new Vector3(sample.X, sample.TerrainY, sample.Z);
            sample.SmallestDeltaM = float.MaxValue;
            for (var i = 0; i < Radii.Length; i++)
            {
                if (!TryQuery(1)) return;
                if (!NavMesh.SamplePosition(origin, out var hit, Radii[i], context.Filter)) continue;
                sample.HasNavMesh = true;
                var delta = Mathf.Abs(hit.position.y - sample.TerrainY);
                if (delta < sample.SmallestDeltaM) sample.SmallestDeltaM = delta;
                var covered = delta <= context.HeightMismatchM;
                if (sample.HitRadiusM <= 0f || covered)
                {
                    sample.NavMeshY = hit.position.y;
                    sample.HitRadiusM = Radii[i];
                    if (context.FindTile(hit.position.x, hit.position.z, out var hitTile))
                    {
                        sample.HitTileX = hitTile.Coord.X;
                        sample.HitTileZ = hitTile.Coord.Z;
                    }
                }
                if (!covered) continue;
                sample.Covered = true;
                return;
            }
        }

        /// <summary>Cause precedence, first match wins. One cause per point, never a list.</summary>
        private NavMeshCoverageCause ClassifyHole(
            NavMeshCoverageContext context, ref NavMeshCoverageSample sample)
        {
            if (sample.SlopeDeg > context.Settings.Build.agentSlope)
            {
                sample.Detail = "slope=" + sample.SlopeDeg.ToString("F1") + " > agentSlope=" +
                                context.Settings.Build.agentSlope.ToString("F1");
                return NavMeshCoverageCause.SteepSlope;
            }
            if (TryBakeSourceAbove(context, ref sample)) return NavMeshCoverageCause.UnderCollider;
            if (sample.HasNavMesh)
            {
                sample.Detail = "smallestDelta=" + sample.SmallestDeltaM.ToString("F2") +
                                "m radius=" + sample.HitRadiusM.ToString("F2") + "m";
                return NavMeshCoverageCause.HeightMismatch;
            }
            if (context.TryObstacle(sample.X, sample.TerrainY, sample.Z, out var obstacle))
            {
                sample.Detail = "carvingObstacle=" + obstacle;
                return NavMeshCoverageCause.CarvingObstacle;
            }
            if (sample.HasNavMesh && sample.SeamDistanceM <= context.SeamBandM &&
                (sample.HitTileX != sample.TileX || sample.HitTileZ != sample.TileZ))
            {
                sample.Detail = "hitTile=" + sample.HitTileX + "," + sample.HitTileZ +
                                " ownerTile=" + sample.TileX + "," + sample.TileZ +
                                " seamDistance=" + sample.SeamDistanceM.ToString("F2") + "m";
                return NavMeshCoverageCause.SeamGap;
            }
            if (context.TryWaterDepth(sample.X, sample.Z, out var depth))
            {
                sample.WaterDepthM = depth;
                if (depth > 0.05f)
                {
                    sample.Detail = "waterDepth=" + depth.ToString("F2") + "m";
                    return NavMeshCoverageCause.Water;
                }
            }
            return NavMeshCoverageCause.Unknown;
        }

        /// <summary>
        ///     A downward ray from just above head height. Only a blocker-layer collider under the point is a
        ///     cause; a roof or prop is recorded but is scenery. Allowlisted tunnel floors are not distinguished,
        ///     so a tunnel-floor hole surfaces as HEIGHT_MISMATCH or UNKNOWN rather than UNDER_COLLIDER.
        /// </summary>
        private bool TryBakeSourceAbove(NavMeshCoverageContext context, ref NavMeshCoverageSample sample)
        {
            if (!TryQuery(1)) return false;
            var reach = Mathf.Max(0.5f, context.Settings.Build.agentHeight) + 0.5f;
            var origin = new Vector3(sample.X, sample.TerrainY + reach, sample.Z);
            var count = Physics.RaycastNonAlloc(
                origin, Vector3.down, Hits, reach, Physics.AllLayers, QueryTriggerInteraction.Ignore);
            var nearest = float.MaxValue;
            var index = -1;
            for (var i = 0; i < count; i++)
            {
                var collider = Hits[i].collider;
                if (collider == null || collider is TerrainCollider) continue;
                if (Hits[i].point.y <= sample.TerrainY + 0.02f || Hits[i].point.y >= nearest) continue;
                nearest = Hits[i].point.y;
                index = i;
            }
            if (index < 0) return false;
            var hit = Hits[index];
            sample.RayHit = hit.collider.name;
            sample.RayLayer = hit.collider.gameObject.layer;
            sample.RayHeightM = nearest - sample.TerrainY;
            if ((context.Settings.BlockerMask & (1 << sample.RayLayer)) == 0) return false;
            sample.Detail = "bakeSource=" + sample.RayHit + " layer=" + sample.RayLayer +
                            " gap=" + sample.RayHeightM.ToString("F2") + "m";
            return true;
        }

        /// <summary>One point of the stale-cache check: NavMesh within 2 m versus the live terrain height.</summary>
        public bool TryStaleSample(
            NavMeshCoverageContext context, float x, float z, out float delta, out bool hasHit)
        {
            delta = 0f;
            hasHit = false;
            if (!TryBeginPoint()) return false;
            if (!context.FindTile(x, z, out var tile) ||
                tile.Terrain == null || tile.Terrain.terrainData == null)
                return true;
            if (!context.Gate(tile).Settled) return true;
            if (!TryQuery(1)) return false;
            var ground = tile.Terrain.SampleHeight(new Vector3(x, 0f, z)) + tile.Terrain.transform.position.y;
            if (!NavMesh.SamplePosition(new Vector3(x, ground, z), out var hit, 2f, context.Filter))
                return true;
            hasHit = true;
            delta = Mathf.Abs(hit.position.y - ground);
            return true;
        }

        /// <summary>Snaps both endpoints, then calculates one path. Charges 210 units so the set is bounded.</summary>
        public bool TryPath(
            NavMeshCoverageContext context, Vector3 from, Vector3 to,
            out NavMeshCoveragePathResult result)
        {
            result = default;
            if (!TryQuery(210)) return false;
            result.StraightM = Vector3.Distance(from, to);
            var fromOk = TrySnap(context, from, out var start, out var fromSnap);
            var toOk = TrySnap(context, to, out var end, out var toSnap);
            result.FromSnapM = fromSnap;
            result.ToSnapM = toSnap;
            if (!fromOk || !toOk)
            {
                result.Status = "NoSnap";
                return true;
            }
            if (!NavMesh.CalculatePath(start, end, context.Filter, _path))
            {
                result.Status = "CalculateFailed";
                return true;
            }
            result.Status = _path.status.ToString();
            result.Corners = _path.GetCornersNonAlloc(Corners);
            var length = 0f;
            for (var i = 1; i < result.Corners; i++)
                length += Vector3.Distance(Corners[i - 1], Corners[i]);
            result.LengthM = length;
            result.DetourRatio = result.StraightM > 0.5f ? length / result.StraightM : 0f;
            return true;
        }
        private bool TrySnap(
            NavMeshCoverageContext context, Vector3 point, out Vector3 snapped, out float distance)
        {
            snapped = point;
            distance = 0f;
            if (!TryQuery(1)) return false;
            if (!NavMesh.SamplePosition(point, out var hit, 15f, context.Filter)) return false;
            snapped = hit.position;
            distance = Vector3.Distance(point, hit.position);
            return true;
        }
    }
}
#endif
