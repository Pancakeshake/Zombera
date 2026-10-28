#if UNITY_EDITOR
// WorldProbeCatalog.NavMeshCoverage.cs
// The navmesh-coverage probe: where can the player stand, and what is missing where they cannot?
//
// WHY THIS PROBE EXISTS. Every world tile is baked from its OWN terrain only, so each 1 km seam is two
// independently clipped + eroded edges with no NavMeshLink; and the tile cache is keyed on build settings,
// never on the terrain, so a rebuilt world can be served a NavMesh baked from a different heightfield.
// Neither is visible in a render or a log line. This probe measures both, then maps what remains: spawn
// +/-64 m and four 128 m windows on a 2 m grid with one cause per hole, a 0.25 m transect across eight tile
// seams, and a 64-point height check on every registered tile against the LIVE terrain.
//
// Sampling order puts the two suspects (seams, stale tiles) ahead of the maps, so a truncated run still
// answers the question it was queued for. The budget is enforced inside NavMeshCoverageSampler.

using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEngine;
using UnityEngine.AI;
using Zombera.Characters;
using Zombera.Core;
using Zombera.Systems;
using Zombera.World;
using Zombera.World.CityPipeline.WorldBuilder.Tiles;
using Zombera.World.Roads;

namespace Zombera.Editor
{
    /// <summary>Registered, budget-bounded world probes.</summary>
    public static partial class WorldProbeCatalog
    {
        public const string NavMeshCoverageProbe = "navmesh-coverage";

        private const int NavCoverageMaxHoles = 20000;
        private const float NavCoverageHalfM = 64f;
        private const float NavCoverageSpacingM = 2f;

        private sealed class NavCoverageArea
        {
            public string Name, Kind;
            public WorldTileInfo Tile;
            public Vector2 Centre;
        }

        private static EditorJobResult RunNavMeshCoverage(int sampleBudget)
        {
            var builder = new StringBuilder();
            var service = ResolveNavCoverageService();
            if (service == null)
            {
                return EditorJobResult.Failure(
                    "navmesh-coverage: no StreamingNavMeshTileService in the open scene(s). Open the built World " +
                    "scene and enter Play mode so the streamed tiles are registered.", builder.ToString());
            }

            var report = NavCoverageNewReport();
            NavCoverageFillReady(report, service);
            var dir = Path.Combine(WorldProbeRunner.ProbeDirectory, "navmesh-coverage");
            var pngDir = Path.Combine(dir, "png");
            Directory.CreateDirectory(pngDir);
            report.artifactPaths = new NavMeshCoverageArtifacts
            {
                pngDir = pngDir,
                csv = Path.Combine(dir, "coverage.csv"),
                json = Path.Combine(dir, "coverage.json")
            };
            if (report.ready.navMeshTriangles == 0)
            {
                report.precondition =
                    "no NavMesh triangles in this editor session. A freshly opened edit-mode scene has none: the " +
                    "streamed NavMesh is registered at runtime from the baked cache. Queue the probe during Play " +
                    "mode after the tiles settle.";
                report.complete = false;
                report.artifactPaths.csv = string.Empty;
                report.artifactPaths.pngDir = string.Empty;
                NavMeshCoverageJson.Write(report.artifactPaths.json, report);
                builder.AppendLine("precondition: " + report.precondition);
                builder.AppendLine("json=" + report.artifactPaths.json + " (no map, no CSV)");
                return EditorJobResult.Failure(report.precondition, builder.ToString());
            }

            if (!NavMeshCoverageContext.TryCreate(service, out var context, out var contextError))
                return EditorJobResult.Failure("navmesh-coverage: " + contextError, builder.ToString());

            NavCoverageFillSettings(report, context);
            var spawn = NavCoverageResolveSpawn(out var spawnSource);
            if (spawnSource == "none")
            {
                return EditorJobResult.Failure(
                    "navmesh-coverage: no PlayerSpawner and no Player unit, so there is no spawn to anchor the " +
                    "coverage areas.", builder.ToString());
            }

            report.spawn = new NavMeshCoverageSpawn { x = spawn.x, y = spawn.y, z = spawn.z, source = spawnSource };
            var sampler = new NavMeshCoverageSampler(Mathf.Max(1000, sampleBudget));
            var csv = new NavMeshCoverageCsv();
            var tally = new NavMeshCoverageTally();
            var areas = NavCoverageSelectAreas(context, spawn, out var selectionNote);
            var windows = new List<Vector2>(areas.Count);
            for (var i = 0; i < areas.Count; i++)
                if (areas[i].Kind != "spawn") windows.Add(areas[i].Centre);
            NavMeshCoverageSeams.Run(context, sampler, csv, report, spawn, windows);
            for (var i = 0; i < areas.Count; i++)
                NavCoverageSampleArea(context, sampler, csv, report, tally, areas[i], pngDir);
            NavCoverageStalePass(context, sampler, report);
            NavMeshCoverageRing.Run(context, sampler, report, spawn);
            NavCoverageFillSummary(report, tally);
            NavCoverageFillBudget(report, sampler);
            csv.Save(report.artifactPaths.csv);
            NavMeshCoverageJson.Write(report.artifactPaths.json, report);
            builder.Append(NavMeshCoverageText.Describe(report, selectionNote));
            return EditorJobResult.Success(builder.ToString());
        }

        // ---------------------------------------------------------------- preconditions and report blocks

        private static StreamingNavMeshTileService ResolveNavCoverageService() =>
            StreamingNavMeshTileService.ResolveRuntimeAuthority() ??
            Object.FindFirstObjectByType<StreamingNavMeshTileService>(FindObjectsInactive.Include);

        private static NavMeshCoverageReport NavCoverageNewReport()
        {
            var report = new NavMeshCoverageReport
            {
                generatedUtc = System.DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture),
                unityVersion = Application.unityVersion,
                isPlaying = Application.isPlaying
            };
            for (var i = 0; i < NavMeshCoveragePalette.CauseCount; i++)
            {
                var colour = NavMeshCoveragePalette.Colour(i);
                report.legend.Add(new NavMeshCoverageLegend
                {
                    cause = NavMeshCoveragePalette.Name(i), r = colour.r, g = colour.g, b = colour.b
                });
            }

            return report;
        }

        private static void NavCoverageFillReady(NavMeshCoverageReport report, StreamingNavMeshTileService service)
        {
            var manager = GameManager.Instance;
            var triangles = NavMesh.CalculateTriangulation();
            report.ready = new NavMeshCoverageReady
            {
                gameState = manager != null ? manager.CurrentState.ToString() : "none",
                runtimeNavMeshReady = StreamingNavMeshTileService.RuntimeNavMeshReady,
                pendingTileBakes = service.PendingTileBakeCount,
                navMeshTriangles = triangles.indices != null ? triangles.indices.Length / 3 : 0,
                serviceCount = Object.FindObjectsByType<StreamingNavMeshTileService>(
                    FindObjectsInactive.Include, FindObjectsSortMode.None).Length,
                authority = service.name, cacheHits = service.CachedTileHits,
                cacheMisses = service.CachedTileMisses, cacheRejections = service.CachedTileRejections,
                seamLinks = service.SeamLinkCount, pendingSeamEdges = service.PendingSeamEdgeCount
            };
        }

        private static void NavCoverageFillSettings(
            NavMeshCoverageReport report, NavMeshCoverageContext context)
        {
            var live = context.Settings;
            report.settings = new NavMeshCoverageSettings
            {
                agentTypeId = live.AgentTypeId, agentTypeSource = live.AgentTypeSource,
                agentRadius = live.Build.agentRadius, agentHeight = live.Build.agentHeight,
                agentSlope = live.Build.agentSlope, agentClimb = live.Build.agentClimb,
                voxelSize = live.VoxelSize, voxelOverride = live.VoxelOverride,
                tileSizeVoxels = live.TileSizeVoxels, tileSizeOverride = live.TileSizeOverride,
                navMeshTileMeters = live.NavMeshTileMeters,
                tileBoundsPaddingMeters = live.TileBoundsPaddingMeters,
                verticalHalfExtentMeters = live.VerticalHalfExtentMeters, minRegionArea = live.MinRegionArea,
                heightMismatchM = context.HeightMismatchM, coveredRadiusM = context.CoveredRadiusM,
                seamBandM = context.SeamBandM, useBakedNavMeshCache = live.UseBakedCache
            };
        }

        private static Vector3 NavCoverageResolveSpawn(out string source)
        {
            var spawner = Object.FindFirstObjectByType<PlayerSpawner>(FindObjectsInactive.Include);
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

        // ---------------------------------------------------------------- area selection

        private static List<NavCoverageArea> NavCoverageSelectAreas(
            NavMeshCoverageContext context, Vector3 spawn, out string note)
        {
            var named = new List<Rect>();
            var builder = Object.FindFirstObjectByType<CityPrefabRoadNetworkBuilder>(
                FindObjectsInactive.Include);
            if (builder != null) builder.CollectNamedAreaBounds(named);
            var spawnXZ = new Vector2(spawn.x, spawn.z);
            var candidates = new List<(WorldTileInfo Tile, int Count, Vector2 Centre, float Distance)>(
                context.Tiles.Count);
            for (var i = 0; i < context.Tiles.Count; i++)
            {
                var tile = context.Tiles[i];
                var rect = tile.WorldRectXZ;
                var count = 0;
                var sum = Vector2.zero;
                for (var n = 0; n < named.Count; n++)
                {
                    if (!rect.Overlaps(named[n])) continue;
                    count++;
                    sum += named[n].center;
                }

                candidates.Add((tile, count, count > 0 ? sum / count : rect.center,
                    Vector2.Distance(spawnXZ, rect.center)));
            }

            var areas = new List<NavCoverageArea>(5);
            var hasSpawnTile = context.FindTile(spawn.x, spawn.z, out var spawnTile);
            if (hasSpawnTile)
                areas.Add(new NavCoverageArea { Name = "spawn-64", Kind = "spawn", Tile = spawnTile, Centre = spawnXZ });
            candidates.Sort((a, b) =>
            {
                var byNamed = b.Count.CompareTo(a.Count);
                return byNamed != 0 ? byNamed : a.Distance.CompareTo(b.Distance);
            });
            var city = 0;
            for (var i = 0; i < candidates.Count && city < 2; i++)
            {
                if (candidates[i].Count <= 0) break;
                city++;
                areas.Add(NavCoverageMakeArea(
                    "city-" + city + "-tile_" + candidates[i].Tile.Coord.X + "_" + candidates[i].Tile.Coord.Z,
                    "city", candidates[i].Tile, candidates[i].Centre, true));
            }

            var outdoors = candidates.FindAll(c =>
                c.Count == 0 && (!hasSpawnTile || c.Tile.Coord != spawnTile.Coord));
            outdoors.Sort((a, b) => a.Distance.CompareTo(b.Distance));
            for (var i = 0; i < outdoors.Count && i < 2; i++)
            {
                areas.Add(NavCoverageMakeArea(
                    "outdoor-" + (i + 1) + "-tile_" + outdoors[i].Tile.Coord.X + "_" + outdoors[i].Tile.Coord.Z,
                    "outdoor", outdoors[i].Tile, outdoors[i].Centre, false));
            }

            note = "namedAreas=" + named.Count + " builder=" + (builder != null ? "yes" : "no") +
                   " cityWindows=" + city + " outdoorWindows=" + (areas.Count - city - 1);
            return areas;
        }

        private static NavCoverageArea NavCoverageMakeArea(
            string name, string kind, WorldTileInfo tile, Vector2 centre, bool clampInside)
        {
            if (clampInside)
            {
                var rect = tile.WorldRectXZ;
                centre = new Vector2(
                    Mathf.Clamp(centre.x, rect.xMin + NavCoverageHalfM, rect.xMax - NavCoverageHalfM),
                    Mathf.Clamp(centre.y, rect.yMin + NavCoverageHalfM, rect.yMax - NavCoverageHalfM));
            }

            return new NavCoverageArea { Name = name, Kind = kind, Tile = tile, Centre = centre };
        }

        // ---------------------------------------------------------------- coverage grid

        private static void NavCoverageSampleArea(
            NavMeshCoverageContext context, NavMeshCoverageSampler sampler, NavMeshCoverageCsv csv,
            NavMeshCoverageReport report, NavMeshCoverageTally tally, NavCoverageArea area, string pngDir)
        {
            var columns = Mathf.FloorToInt(NavCoverageHalfM * 2f / NavCoverageSpacingM) + 1;
            var minX = area.Centre.x - NavCoverageHalfM;
            var minZ = area.Centre.y - NavCoverageHalfM;
            var cells = new byte[columns * columns];
            var record = new NavMeshCoverageArea
            {
                name = area.Name, kind = area.Kind, tileX = area.Tile.Coord.X, tileZ = area.Tile.Coord.Z,
                minX = minX, minZ = minZ, maxX = minX + (columns - 1) * NavCoverageSpacingM,
                maxZ = minZ + (columns - 1) * NavCoverageSpacingM, spacingM = NavCoverageSpacingM
            };
            var counts = new int[NavMeshCoveragePalette.CauseCount];
            var stopped = false;
            for (var row = 0; row < columns && !stopped; row++)
            {
                for (var column = 0; column < columns; column++)
                {
                    var x = minX + column * NavCoverageSpacingM;
                    var z = minZ + row * NavCoverageSpacingM;
                    var index = row * columns + column;
                    if (!sampler.TryMeasure(context, x, z, out var sample))
                    {
                        cells[index] = (byte)NavMeshCoverageCause.NotSampled;
                        report.complete = false;
                        stopped = true;
                        var skipped = new NavMeshCoverageSample
                        {
                            X = x, Z = z, Cause = NavMeshCoverageCause.NotSampled,
                            RoadDistanceM = -1f, WaterDepthM = -1f, RayLayer = -1
                        };
                        csv.Append(area.Name, area.Kind, NavCoverageSpacingM, in skipped);
                        break;
                    }

                    cells[index] = (byte)sample.Cause;
                    counts[(int)sample.Cause]++;
                    tally.Add(in sample);
                    if (sample.Cause == NavMeshCoverageCause.NotSampled)
                    {
                        report.complete = false;
                        stopped = true;
                        break;
                    }

                    record.points++;
                    if (sample.Cause == NavMeshCoverageCause.Covered) record.covered++;
                    else record.holes++;
                    if (sample.Cause != NavMeshCoverageCause.Covered &&
                        sample.Cause != NavMeshCoverageCause.OutOfTerrain)
                        NavCoverageAddHole(report, in sample);
                    csv.Append(area.Name, area.Kind, NavCoverageSpacingM, in sample);
                }
            }

            for (var cause = 0; cause < counts.Length; cause++)
            {
                if (cause == (int)NavMeshCoverageCause.Covered || counts[cause] == 0) continue;
                record.holeByCause.Add(new NavMeshCoverageCount
                {
                    cause = NavMeshCoveragePalette.Name(cause), count = counts[cause]
                });
            }

            record.png = NavMeshCoveragePalette.WriteAreaPng(pngDir, area.Name, columns, columns, cells);
            report.areas.Add(record);
        }

        private static void NavCoverageAddHole(NavMeshCoverageReport report, in NavMeshCoverageSample sample)
        {
            if (report.holes.Count >= NavCoverageMaxHoles)
            {
                report.holesTruncated = true;
                return;
            }

            var hole = new NavMeshCoverageHole
            {
                x = sample.X, z = sample.Z, terrainY = sample.TerrainY, hasNavMesh = sample.HasNavMesh,
                navMeshY = sample.NavMeshY, hitRadiusM = sample.HitRadiusM,
                cause = NavMeshCoveragePalette.CauseName(sample.Cause), detail = sample.Detail ?? string.Empty,
                tileX = sample.TileX, tileZ = sample.TileZ, tileState = sample.TileState,
                seamDistanceM = sample.SeamDistanceM, slopeDeg = sample.SlopeDeg,
                rayHit = sample.RayHit ?? string.Empty, rayLayer = sample.RayLayer,
                rayHeightM = sample.RayHeightM, roadDistanceM = sample.RoadDistanceM,
                sidewalk = sample.Sidewalk, waterDepthM = sample.WaterDepthM
            };
            if (sample.Sidewalk) hole.flags.Add("sidewalk");
            if (sample.WaterDepthM > 0.05f) hole.flags.Add("water");
            report.holes.Add(hole);
        }

        // ---------------------------------------------------------------- stale-cache check

        private static void NavCoverageStalePass(
            NavMeshCoverageContext context, NavMeshCoverageSampler sampler, NavMeshCoverageReport report)
        {
            for (var i = 0; i < context.Tiles.Count; i++)
            {
                var tile = context.Tiles[i];
                if (!context.Gate(tile).Settled) continue;
                var rect = tile.WorldRectXZ;
                var deltas = new List<float>(64);
                var noHit = 0;
                var points = 0;
                var stopped = false;
                for (var row = 0; row < 8 && !stopped; row++)
                {
                    for (var column = 0; column < 8; column++)
                    {
                        var x = rect.xMin + (column + 0.5f) / 8f * rect.width;
                        var z = rect.yMin + (row + 0.5f) / 8f * rect.height;
                        if (!sampler.TryStaleSample(context, x, z, out var delta, out var hasHit))
                        {
                            report.complete = false;
                            stopped = true;
                            break;
                        }

                        points++;
                        if (hasHit) deltas.Add(delta);
                        else noHit++;
                    }
                }

                var stale = new NavMeshCoverageStaleTile
                {
                    tileX = tile.Coord.X, tileZ = tile.Coord.Z, points = points, noHit = noHit,
                    fromCache = "unknown", verdict = "unknown"
                };
                if (deltas.Count > 0)
                {
                    stale.medianAbsDeltaM = NavMeshCoverageStats.Median(deltas);
                    stale.p90AbsDeltaM = NavMeshCoverageStats.Percentile(deltas, 0.9f);
                    stale.maxAbsDeltaM = NavMeshCoverageStats.Max(deltas);
                    var over = 0;
                    for (var d = 0; d < deltas.Count; d++)
                        if (deltas[d] > 0.5f) over++;
                    stale.fractionOver0_5M = (float)over / deltas.Count;
                    stale.verdict = stale.medianAbsDeltaM > 0.3f ? "STALE_CANDIDATE" : "ok";
                }

                report.staleCheck.Add(stale);
                if (stopped) break;
            }
        }

        // ---------------------------------------------------------------- summary

        private static void NavCoverageFillSummary(NavMeshCoverageReport report, NavMeshCoverageTally tally)
        {
            var summary = report.summary;
            summary.points = tally.Points;
            summary.covered = tally.Covered;
            summary.coveredPct = tally.Points > 0 ? 100f * tally.Covered / tally.Points : 0f;
            summary.holes = Mathf.Max(0, tally.Points - tally.Covered);
            summary.seamEdges = report.seams.Count;
            for (var i = 0; i < report.seams.Count; i++)
                if (report.seams[i].bandMaxM > 0.5f) summary.seamEdgesOver0_5M++;
            summary.staleTiles = report.staleCheck.Count;
            for (var i = 0; i < report.staleCheck.Count; i++)
                if (report.staleCheck[i].verdict == "STALE_CANDIDATE") summary.staleCandidateTiles++;
            summary.paths = report.paths.Count;
            for (var i = 0; i < report.paths.Count; i++)
            {
                var status = report.paths[i].status ?? "Unknown";
                var entry = summary.pathsByStatus.Find(c => c.cause == status);
                if (entry == null)
                {
                    entry = new NavMeshCoverageCount { cause = status };
                    summary.pathsByStatus.Add(entry);
                }

                entry.count++;
            }

            tally.CopyCauses(report.causes);
            tally.CopyCauses(summary.holesByCause);
        }

        private static void NavCoverageFillBudget(NavMeshCoverageReport report, NavMeshCoverageSampler sampler)
        {
            report.budget = new NavMeshCoverageBudget
            {
                points = sampler.PointBudget, queries = sampler.QueryBudget,
                pointsUsed = sampler.PointsUsed, queriesUsed = sampler.QueriesUsed,
                elapsedMs = sampler.ElapsedMs, maxElapsedMs = NavMeshCoverageSampler.MaxElapsedMs,
                exhausted = sampler.Exhausted, exhaustReason = sampler.ExhaustReason ?? string.Empty
            };
        }
    }
}
#endif
