#if UNITY_EDITOR
// LandscapingL3Probe.Session.cs
// Resolving the ContentReady tile and a dry 20 x 20 m spot, building the scripted four-worker board, and
// capturing/restoring the exact pre-edit heights and alphamap. Nothing here runs inside a tool call: Begin()
// is reached from the EditorApplication.update driver only after GameState.Playing.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using UnityEditor;
using UnityEngine;
using Zombera.Landscaping;
using Zombera.World;
using Zombera.World.CityPipeline.WorldBuilder;
using Zombera.World.CityPipeline.WorldBuilder.Tiles;
using Zombera.World.Landscaping;
using Zombera.World.Roads;
using Zombera.Characters;
using Zombera.Systems;

namespace Zombera.Editor.Landscaping
{
    public static partial class LandscapingL3Probe
    {

        private static bool ResolveSession(out string reason)
        {
            reason = null;
            _palette = AssetDatabase.LoadAssetAtPath<WorldSurfacePalette>(SurfacePalettePath);
            var stream = WorldTileStreamSourceUtility.FindBridge();
            if (stream == null)
            {
                reason = "no WorldTileStreamSource in the open scene(s); a Boot play session must reach the world.";
                return false;
            }

            // Precondition, before RestorePersistedBaseline / SelectSpot / BuildBoard / CaptureBaseline.
            if (!TryResolveWorldFrame(stream, out reason))
                return false;

            _player = ResolvePlayer(out var playerSource);
            if (!ResolveTile(stream, out var tileCount, out var distanceM, out reason))
                return false;

            _worldSeed = ResolveWorldSeed();
            _fingerprint = _worldSeed.ToString(CultureInfo.InvariantCulture) + ":" +
                           _tileX.ToString(CultureInfo.InvariantCulture) + ":" +
                           _tileZ.ToString(CultureInfo.InvariantCulture) + ":" +
                           _data.heightmapResolution.ToString(CultureInfo.InvariantCulture) + ":" +
                           _data.size.y.ToString("F1", CultureInfo.InvariantCulture);

            _lastResolved ??= new ResolvedSession();
            _lastResolved.playerSource = playerSource;
            _lastResolved.tileCount = tileCount;
            _lastResolved.distanceM = distanceM;
            _lastResolved.triggerPath = _triggerPath;
            _lastResolved.terrainPosition = _terrain.transform.position;
            _lastResolved.terrainSize = _data.size;
            _lastResolved.heightmapResolution = _data.heightmapResolution;
            _lastResolved.alphamapResolution = _data.alphamapResolution;
            _lastResolved.alphamapLayers = _data.alphamapLayers;
            _lastResolved.treeCount = _data.treeInstanceCount;
            _lastResolved.palettePath = _palette != null ? SurfacePalettePath : "<none>";
            _lastResolved.paletteDirtIndex = -1;
            _lastResolved.defaultDirtLayer = TerrainTileSurface.DefaultDirtLayer;
            if (_palette != null && _palette.TryGetLayerIndex("Dirt", out var dirt))
                _lastResolved.paletteDirtIndex = dirt;
            return true;
        }

        private static int ResolveWorldSeed()
        {
            var runtime = UnityEngine.Object.FindFirstObjectByType<LandscapingRuntime>(
                FindObjectsInactive.Include);
            if (runtime == null)
                return 0;

            var property = new SerializedObject(runtime).FindProperty("worldSeed");
            return property != null ? property.intValue : 0;
        }

        private static Vector3 ResolvePlayer(out string source)
        {
            var spawner = UnityEngine.Object.FindFirstObjectByType<PlayerSpawner>(
                FindObjectsInactive.Include);
            if (spawner != null)
            {
                if (spawner.SpawnedPlayer != null)
                {
                    source = "spawner.SpawnedPlayer";
                    return spawner.SpawnedPlayer.transform.position;
                }

                source = "spawner.transform";
                return spawner.transform.position;
            }

            var unit = UnitManager.Instance != null
                ? UnitManager.Instance.FindFirstUnitByRole(UnitRole.Player)
                : null;
            source = unit != null ? "unitManager.player" : "none";
            return unit != null ? unit.transform.position : Vector3.zero;
        }

        // ---------------------------------------------------------------- spot selection

        private static bool SelectSpot(out string reason)
        {
            reason = null;
            var pos = _terrain.transform.position;
            var size = _data.size;
            var tileMinX = pos.x;
            var tileMinZ = pos.z;
            var tileMaxX = pos.x + size.x;
            var tileMaxZ = pos.z + size.z;

            const float margin = 35f;
            var half = DigSideMeters * 0.5f;
            var minX = tileMinX + margin + half;
            var maxX = tileMaxX - margin - half;
            var minZ = tileMinZ + margin + half;
            var maxZ = tileMaxZ - margin - half;
            if (maxX <= minX || maxZ <= minZ)
            {
                reason = "tile is too small for a " + DigSideMeters + " m dig with a " + margin + " m margin.";
                return false;
            }

            var roads = CollectRoadPoints(out var roadMeshes);
            var named = new List<Rect>(64);
            var builder = UnityEngine.Object.FindFirstObjectByType<CityPrefabRoadNetworkBuilder>(
                FindObjectsInactive.Include);
            if (builder != null)
                builder.CollectNamedAreaBounds(named);
            var trees = _data.treeInstances;

            var candidates = new List<Vector2>(512);
            const float step = 12f;
            for (var z = minZ; z <= maxZ; z += step)
            {
                for (var x = minX; x <= maxX; x += step)
                {
                    candidates.Add(new Vector2(x, z));
                    if (candidates.Count >= 20000)
                        break;
                }

                if (candidates.Count >= 20000)
                    break;
            }

            candidates.Sort((a, b) =>
            {
                var da = (a.x - _player.x) * (a.x - _player.x) + (a.y - _player.z) * (a.y - _player.z);
                var db = (b.x - _player.x) * (b.x - _player.x) + (b.y - _player.z) * (b.y - _player.z);
                return da.CompareTo(db);
            });

            var strict = true;
            var evaluated = Mathf.Min(candidates.Count, 1500);
            for (var pass = 0; pass < 2; pass++)
            {
                strict = pass == 0;
                for (var i = 0; i < evaluated; i++)
                {
                    if (!SpotPasses(candidates[i].x, candidates[i].y, strict, roads, named, trees,
                            out var slope, out var roadDistance, out var height))
                        continue;

                    _spot = candidates[i];
                    _lastSpot = new SpotFacts
                    {
                        x = _spot.x,
                        z = _spot.y,
                        candidateCount = candidates.Count,
                        evaluatedCount = evaluated,
                        strictPass = strict,
                        slopeDeg = slope,
                        roadDistanceM = roadDistance,
                        heightM = height,
                        roadMeshCount = roadMeshes,
                        roadSampleCount = roads.Count,
                        namedAreaCount = named.Count
                    };
                    return true;
                }
            }

            reason = "no dry 20 x 20 m spot passed (strict slope<10 deg, roads>30 m; then relaxed " +
                     "slope<15 deg, roads>15 m) among " + evaluated + " of " + candidates.Count +
                     " candidates, " + roads.Count + " road samples from " + roadMeshes + " meshes and " +
                     named.Count + " named areas.";
            return false;
        }

        private static bool SpotPasses(float x, float z, bool strict, List<Vector2> roads, List<Rect> named,
                                       TreeInstance[] trees, out float slopeDeg, out float roadDistance,
                                       out float height)
        {
            slopeDeg = 0f;
            roadDistance = 0f;
            height = _terrain.SampleHeight(new Vector3(x, 0f, z));

            var maxSlope = 0f;
            var minHeight = float.MaxValue;
            var maxHeight = float.MinValue;
            for (var dz = -1; dz <= 1; dz++)
            {
                for (var dx = -1; dx <= 1; dx++)
                {
                    var px = x + dx * 8f;
                    var pz = z + dz * 8f;
                    var nx = Mathf.Clamp01((px - _terrain.transform.position.x) / _data.size.x);
                    var nz = Mathf.Clamp01((pz - _terrain.transform.position.z) / _data.size.z);
                    var sample = _terrain.SampleHeight(new Vector3(px, 0f, pz));
                    maxSlope = Mathf.Max(maxSlope, _data.GetSteepness(nx, nz));
                    minHeight = Mathf.Min(minHeight, sample);
                    maxHeight = Mathf.Max(maxHeight, sample);
                }
            }

            slopeDeg = maxSlope;
            if (maxSlope > (strict ? 10f : 15f))
                return false;
            if (maxHeight - minHeight > 3f)
                return false;
            if (height < (strict ? 5f : 1f))
                return false;

            var rect = new WorldRectXZ(x - DigSideMeters * 0.5f, z - DigSideMeters * 0.5f,
                                       x + DigSideMeters * 0.5f, z + DigSideMeters * 0.5f);
            var minAllowed = strict ? 30f : 15f;
            roadDistance = float.MaxValue;
            for (var i = 0; i < roads.Count; i++)
            {
                var d = DistanceToPointXZ(rect, roads[i]);
                if (d < roadDistance)
                    roadDistance = d;
                if (roadDistance < minAllowed)
                    return false;
            }

            if (roads.Count > 0 && roadDistance < minAllowed)
                return false;

            for (var i = 0; i < named.Count; i++)
            {
                var area = named[i];
                if (area.width <= 0f || area.height <= 0f)
                    continue;
                if (Overlaps(rect, area))
                    return false;
                var d = DistanceToRectXZ(rect, area);
                if (strict && d < 5f)
                    return false;
            }

            if (HasTreeInRect(trees, rect))
                return false;

            return true;
        }

        /// <summary>
        ///     Road SAMPLES, not mesh bounds: a long strip's AABB can cover most of the tile and would reject
        ///     every candidate. Every fourth vertex is enough to be 30 m clear of the carriageway.
        /// </summary>
        private static List<Vector2> CollectRoadPoints(out int meshCount)
        {
            meshCount = 0;
            var result = new List<Vector2>(4096);
            var filters = UnityEngine.Object.FindObjectsByType<MeshFilter>(
                FindObjectsInactive.Include, FindObjectsSortMode.None);
            for (var i = 0; i < filters.Length && i < 40000 && result.Count < 30000; i++)
            {
                var filter = filters[i];
                if (filter == null || filter.sharedMesh == null)
                    continue;
                if (!IsRoadObject(filter.gameObject))
                    continue;

                meshCount++;
                var vertices = filter.sharedMesh.vertices;
                var host = filter.transform;
                for (var v = 0; v < vertices.Length && result.Count < 30000; v += 4)
                {
                    var world = host.TransformPoint(vertices[v]);
                    result.Add(new Vector2(world.x, world.z));
                }
            }

            return result;
        }

        private static bool IsRoadObject(GameObject go)
        {
            if (go.name.StartsWith("Road_", StringComparison.Ordinal))
                return true;
            for (var t = go.transform.parent; t != null; t = t.parent)
                if (string.Equals(t.name, "Asphalt", StringComparison.Ordinal))
                    return true;
            return false;
        }

        private static bool HasTreeInRect(TreeInstance[] trees, WorldRectXZ rect)
        {
            if (trees == null || trees.Length == 0)
                return false;
            var pos = _terrain.transform.position;
            var size = _data.size;
            for (var i = 0; i < trees.Length; i++)
            {
                var x = pos.x + trees[i].position.x * size.x;
                var z = pos.z + trees[i].position.z * size.z;
                if (rect.Contains(x, z))
                    return true;
            }

            return false;
        }

        private static float DistanceToPointXZ(WorldRectXZ rect, Vector2 point)
        {
            var x = Mathf.Clamp(point.x, rect.MinX, rect.MaxX);
            var z = Mathf.Clamp(point.y, rect.MinZ, rect.MaxZ);
            var dx = point.x - x;
            var dz = point.y - z;
            return Mathf.Sqrt(dx * dx + dz * dz);
        }

        private static float DistanceToRectXZ(WorldRectXZ rect, Rect area)
        {
            var dx = Mathf.Max(area.xMin - rect.MaxX, rect.MinX - area.xMax, 0f);
            var dz = Mathf.Max(area.yMin - rect.MaxZ, rect.MinZ - area.yMax, 0f);
            return Mathf.Sqrt(dx * dx + dz * dz);
        }

        private static bool Overlaps(WorldRectXZ rect, Rect area)
        {
            return rect.MinX <= area.xMax && rect.MaxX >= area.xMin &&
                   rect.MinZ <= area.yMax && rect.MaxZ >= area.yMin;
        }

        // ---------------------------------------------------------------- board

        private static bool BuildBoard(out string reason)
        {
            reason = null;
            _terrainCollider = _terrain != null ? _terrain.GetComponent<TerrainCollider>() : null;
            _surface = new MeasuredSurface(new TerrainTileSurface(_terrain, _palette));
            _source = new SingleTileSource(_tileX, _tileZ, _surface);
            _queue = new TerrainEditQueue(_source);
            _registry = new LandscapeTileRegistry(_source, _worldSeed);
            _registry.OnTileApplied(_tileX, _tileZ, _fingerprint, _surface);

            // A 2 m falloff keeps the pit wall under the 40 deg constraint while the nominal brush is still
            // 20 x 20 m x 1 m. A zero falloff would be a vertical cliff and the constraint pipeline would
            // clamp the edge, which is a different measurement.
            var brush = BrushShape.Rect(_spot.x, _spot.y, DigSideMeters, DigSideMeters, 0f, 2f);
            var order = new LandscapeOrder(_tileX, _tileZ, LandscapeOp.Lower, brush,
                OpParams.Lower(DigDepthMeters));
            var limits = new LandscapeLimits
            {
                MaxDepth = 10f,
                MaxHeight = 10f,
                MaxVolume = 1e9f,
                MaxBrushSide = 64f,
                Eased01 = 1f
            };
            _job = LandscapeJob.Create(1L, order, limits, _source);
            if (_job.Plan.UnitCount <= 0)
            {
                reason = "the scripted 20 x 20 m dig planned no units (brush produced an empty plan).";
                return false;
            }

            _material = new RecordingMaterial();
            _noise = new RecordingNoise();
            _xp = new RecordingXp();
            _nav = new NavRegionForwarder();
            _nav.ProbeApi();

            var tools = new FixedTools();
            var context = new LandscapeHandlerContext
            {
                Surfaces = _source,
                Queue = _queue,
                Registry = _registry,
                Material = _material,
                Noise = _noise,
                Witness = null,
                ForeignLand = null,
                Nav = _nav,
                XpSink = _xp,
                XpLedger = new LandscapeXpLedger(),
                Tools = tools,
                Skill = null,
                Protection = null
            };
            _handler = new LandscapeWorkHandler(_job, context);

            var now = EditorApplication.timeSinceStartup;
            for (var i = 0; i < WorkerCount; i++)
                _nextCommitAt[i] = now + i * 0.15;

            _commitMs.Clear();
            _setHeightsMs.Clear();
            _commitOtherMs.Clear();
            _syncMs.Clear();
            _paintMs.Clear();
            _frames.Clear();
            _completedUnits = 0;
            _passes = _job.Plan.MaxLayers;
            _commitsQueued = 0;
            _maxLandscapingFrameMs = 0f;
            _sumLandscapingFrameMs = 0f;
            _landscapingFrameCount = 0;
            _lastSyncCount = 0;
            _collider = new ColliderProbe();
            _colliderDiag = new ColliderDiag();
            _hashAfterDig = 0L;
            _hashReverted = 0L;
            _hashReapplied = 0L;
            _hashAfterDigMm = 0L;
            _hashReappliedMm = 0L;
            _rawHashEqual = false;
            _mmHashEqual = false;
            _revertedToBaseline = false;
            _reapplyMaxAbsDiffM = 0f;
            _recordCount = 0;
            _payloadChars = 0;
            _reapplyWrites = 0;
            _reapplySyncs = 0;
            _heightsAfterDig = null;
            _heightsAfterReapply = null;
            _postHeightHash = 0L;
            _postAlphaHash = 0L;
            _postHeightSamples = 0;
            _postAlphaSamples = 0;
            _heightHashEqual = false;
            _alphaHashEqual = false;
            _hashesEqual = false;
            _save = null;
            // Do NOT clear _navFacts here: _nav.ProbeApi() above already created it, and the work handler
            // emits its first region rebake when the dig crosses into the second pass - before NavMeshBegin.
            // Clearing it was the r2 NullReferenceException (RequestRegionRebake dereferenced null).
            return true;
        }
    }
}
#endif
