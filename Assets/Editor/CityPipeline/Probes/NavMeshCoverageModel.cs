#if UNITY_EDITOR
// NavMeshCoverageModel.cs
// The coverage probe's JSON contract, its CSV/JSON/text writers, and the ring path pass.
//
// JsonUtility serialises public FIELDS and List<T> only, writing each field name verbatim - so the names
// below ARE the JSON. No dictionaries, no properties, no interfaces: those silently serialise as {} and the
// report looks healthy while carrying nothing. The text report is deliberately a summary: the per-edge and
// per-tile detail lives in the JSON blocks, and the .txt carries the same totals and legend.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEngine;
using Zombera.World.CityPipeline.WorldBuilder.Tiles;

namespace Zombera.Editor
{
    [Serializable]
    public sealed class NavMeshCoverageReady
    {
        public string gameState;
        public bool runtimeNavMeshReady;
        public int pendingTileBakes, navMeshTriangles, serviceCount;
        public string authority;
        public int cacheHits, cacheMisses, cacheRejections;
        public int seamLinks, pendingSeamEdges;
    }

    [Serializable]
    public sealed class NavMeshCoverageSettings
    {
        public int agentTypeId;
        public string agentTypeSource;
        public float agentRadius, agentHeight, agentSlope, agentClimb, voxelSize;
        public bool voxelOverride;
        public int tileSizeVoxels;
        public bool tileSizeOverride;
        public float navMeshTileMeters, tileBoundsPaddingMeters, verticalHalfExtentMeters, minRegionArea;
        public float heightMismatchM, coveredRadiusM, seamBandM;
        public bool useBakedNavMeshCache;
    }

    [Serializable]
    public sealed class NavMeshCoverageSpawn
    {
        public float x, y, z;
        public string source;
    }

    [Serializable]
    public sealed class NavMeshCoverageBudget
    {
        public int points, queries, pointsUsed, queriesUsed;
        public float elapsedMs, maxElapsedMs;
        public bool exhausted;
        public string exhaustReason;
    }

    /// <summary>Generic {label, count} pair, used for causes and for path statuses.</summary>
    [Serializable]
    public sealed class NavMeshCoverageCount
    {
        public string cause;
        public int count;
    }

    [Serializable]
    public sealed class NavMeshCoverageLegend
    {
        public string cause;
        public int r, g, b;
    }

    [Serializable]
    public sealed class NavMeshCoverageArea
    {
        public string name, kind;
        public int tileX, tileZ, points, covered, holes;
        public float minX, minZ, maxX, maxZ, spacingM;
        public List<NavMeshCoverageCount> holeByCause = new();
        public string png;
    }

    [Serializable]
    public sealed class NavMeshCoverageHole
    {
        public float x, z, terrainY, navMeshY, hitRadiusM, seamDistanceM, slopeDeg, rayHeightM;
        public float roadDistanceM, waterDepthM;
        public bool hasNavMesh, sidewalk;
        public string cause, detail, tileState, rayHit;
        public int tileX, tileZ, rayLayer;
        public List<string> flags = new();
    }

    [Serializable]
    public sealed class NavMeshCoveragePath
    {
        public string kind, status;
        public float fromX, fromZ, toX, toZ, fromSnapM, toSnapM, lengthM, straightM, detourRatio;
        public int corners;
    }

    [Serializable]
    public sealed class NavMeshCoverageSeam
    {
        public string name, axis;
        public int tileAX, tileAZ, tileBX, tileBZ;
        public float edgeCoord, from, to, stationSpacingM, crossStepM;
        public int stations, samples, pointsInBand, pathsTested;
        public int pathsComplete, pathsPartial, pathsInvalid, pathsNoSnap;
        public float bandMedianM, bandMaxM, bandMeanM;
    }

    [Serializable]
    public sealed class NavMeshCoverageStaleTile
    {
        public int tileX, tileZ, points, noHit;
        public float medianAbsDeltaM, p90AbsDeltaM, maxAbsDeltaM, fractionOver0_5M;
        public string fromCache, verdict;
    }

    [Serializable]
    public sealed class NavMeshCoverageSummary
    {
        public int points, covered, holes, seamEdges, seamEdgesOver0_5M;
        public float coveredPct;
        public int staleTiles, staleCandidateTiles, paths;
        public List<NavMeshCoverageCount> holesByCause = new();
        public List<NavMeshCoverageCount> pathsByStatus = new();
    }

    [Serializable]
    public sealed class NavMeshCoverageArtifacts
    {
        public string pngDir, csv, json;
    }

    [Serializable]
    public sealed class NavMeshCoverageReport
    {
        public int coverageVersion = 1;
        public string generatedUtc, unityVersion, precondition;
        public bool isPlaying, holesTruncated, complete = true;
        public NavMeshCoverageReady ready = new();
        public NavMeshCoverageSettings settings = new();
        public NavMeshCoverageSpawn spawn = new();
        public NavMeshCoverageBudget budget = new();
        public List<NavMeshCoverageCount> causes = new();
        public List<NavMeshCoverageLegend> legend = new();
        public List<NavMeshCoverageArea> areas = new();
        public List<NavMeshCoverageHole> holes = new();
        public List<NavMeshCoveragePath> paths = new();
        public List<NavMeshCoverageSeam> seams = new();
        public List<NavMeshCoverageStaleTile> staleCheck = new();
        public NavMeshCoverageSummary summary = new();
        public NavMeshCoverageArtifacts artifactPaths = new();
    }

    /// <summary>One measured point. Primitives only, so 40k points cost no managed allocations.</summary>
    public struct NavMeshCoverageSample
    {
        public float X, Z, TerrainY, NavMeshY, HitRadiusM, SlopeDeg, SeamDistanceM;
        public float RayHeightM, RoadDistanceM, WaterDepthM, SmallestDeltaM;
        public bool HasTerrain, Covered, HasNavMesh, Sidewalk;
        public int TileX, TileZ, RayLayer, HitTileX, HitTileZ;
        public NavMeshCoverageCause Cause;
        public string TileState, Detail, RayHit;
    }

    /// <summary>One tile's settled answer, with the service's own reason string (shared, not per point).</summary>
    public readonly struct NavMeshCoverageTileGate
    {
        public readonly bool Settled;
        public readonly string Reason;

        public NavMeshCoverageTileGate(bool settled, string reason)
        {
            Settled = settled;
            Reason = reason;
        }
    }

    public struct NavMeshCoveragePathResult
    {
        public float FromSnapM, ToSnapM, LengthM, StraightM, DetourRatio;
        public int Corners;
        public string Status;
    }

    /// <summary>One seam transect the entry point asks for.</summary>
    public struct NavMeshCoverageSeamJob
    {
        public string Name;
        public WorldTileInfo A, B;
        public bool FixedIsX;
        public float EdgeCoord, From, To;
    }

    /// <summary>Streams every sampled point to one CSV. Never drops a row, even when the JSON caps holes.</summary>
    public sealed class NavMeshCoverageCsv
    {
        private const string Format =
            "\"{0}\",\"{1}\",{2:0.###},{3:0.###},{4:0.###},\"{5}\",\"{6}\",{7},{8:0.###},{9:0.###}," +
            "{10:0.###},{11:0.###},{12},{13},\"{14}\",{15:0.###},\"{16}\",{17},{18:0.###},{19:0.###}," +
            "{20:0.###},\"{21}\"";

        private readonly StringBuilder _rows = new(1 << 20);

        public NavMeshCoverageCsv() => _rows.AppendLine(
            "area,kind,spacingM,x,z,status,cause,covered,terrainY,navMeshY,hitRadiusM,slopeDeg,tileX,tileZ," +
            "tileState,seamDistanceM,rayHit,rayLayer,rayHeightM,roadClearanceM,waterDepthM,detail");

        public int Rows { get; private set; }

        public void Append(string area, string kind, float spacing, in NavMeshCoverageSample sample)
        {
            _rows.AppendFormat(CultureInfo.InvariantCulture, Format, area, kind, spacing, sample.X, sample.Z,
                StatusOf(in sample), NavMeshCoveragePalette.CauseName(sample.Cause), sample.Covered ? 1 : 0,
                sample.TerrainY, sample.NavMeshY, sample.HitRadiusM, sample.SlopeDeg, sample.TileX, sample.TileZ,
                Clean(sample.TileState), sample.SeamDistanceM, Clean(sample.RayHit), sample.RayLayer,
                sample.RayHeightM, sample.RoadDistanceM, sample.WaterDepthM, Clean(sample.Detail));
            _rows.AppendLine();
            Rows++;
        }

        public void Save(string path)
        {
            var directory = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
            File.WriteAllText(path, _rows.ToString(), new UTF8Encoding(false));
        }

        private static string StatusOf(in NavMeshCoverageSample sample)
        {
            if (sample.Cause == NavMeshCoverageCause.Covered) return "COVERED";
            if (sample.Cause == NavMeshCoverageCause.OutOfTerrain) return "OUT_OF_TERRAIN";
            if (sample.Cause == NavMeshCoverageCause.NotSampled) return "NOT_SAMPLED";
            return "HOLE";
        }

        /// <summary>One CSV cell: quotes removed, CR/LF stripped, absent values empty rather than NaN.</summary>
        private static string Clean(string value)
        {
            if (string.IsNullOrEmpty(value)) return string.Empty;
            var builder = new StringBuilder(value.Length);
            for (var i = 0; i < value.Length; i++)
            {
                var c = value[i];
                if (c == '"') builder.Append('\'');
                else if (c != '\r' && c != '\n') builder.Append(c);
            }

            return builder.ToString();
        }
    }

    public static class NavMeshCoverageJson
    {
        public static void Write(string path, NavMeshCoverageReport report)
        {
            var directory = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
            File.WriteAllText(path, JsonUtility.ToJson(report, true), new UTF8Encoding(false));
        }
    }

    /// <summary>Totals the summary block is built from, plus the per-area cause counts.</summary>
    public sealed class NavMeshCoverageTally
    {
        private readonly int[] _causes = new int[NavMeshCoveragePalette.CauseCount];

        public int Points { get; private set; }
        public int Covered { get; private set; }

        public void Add(in NavMeshCoverageSample sample)
        {
            _causes[(int)sample.Cause]++;
            if (sample.Cause == NavMeshCoverageCause.NotSampled) return;
            Points++;
            if (sample.Cause == NavMeshCoverageCause.Covered) Covered++;
        }

        public void CopyCauses(List<NavMeshCoverageCount> destination)
        {
            for (var i = 0; i < _causes.Length; i++)
            {
                if (i == (int)NavMeshCoverageCause.Covered || _causes[i] == 0) continue;
                destination.Add(new NavMeshCoverageCount
                {
                    cause = NavMeshCoveragePalette.Name(i), count = _causes[i]
                });
            }
        }
    }

    public static class NavMeshCoverageStats
    {
        /// <summary>Medians a list in place; the callee owns the sort.</summary>
        public static float Median(List<float> values)
        {
            if (values == null || values.Count == 0) return 0f;
            values.Sort();
            var middle = values.Count / 2;
            return values.Count % 2 == 1 ? values[middle]
                : (values[middle - 1] + values[middle]) * 0.5f;
        }

        public static float Percentile(List<float> values, float fraction)
        {
            if (values == null || values.Count == 0) return 0f;
            values.Sort();
            return values[Mathf.Clamp(Mathf.RoundToInt(fraction * (values.Count - 1)), 0, values.Count - 1)];
        }

        public static float Mean(List<float> values)
        {
            if (values == null || values.Count == 0) return 0f;
            var sum = 0f;
            for (var i = 0; i < values.Count; i++) sum += values[i];
            return sum / values.Count;
        }

        public static float Max(List<float> values)
        {
            var best = 0f;
            if (values == null) return best;
            for (var i = 0; i < values.Count; i++)
                if (values[i] > best) best = values[i];
            return best;
        }
    }

    /// <summary>The spawn ring: a path in every direction at 32, 64 and 128 m.</summary>
    public static class NavMeshCoverageRing
    {
        private static readonly float[] Distances = { 32f, 64f, 128f };

        public static void Run(
            NavMeshCoverageContext context, NavMeshCoverageSampler sampler,
            NavMeshCoverageReport report, Vector3 spawn)
        {
            var y = context.TryGroundY(spawn.x, spawn.z, out var ground) ? ground : spawn.y;
            var origin = new Vector3(spawn.x, y, spawn.z);
            for (var direction = 0; direction < 8; direction++)
            {
                var radians = direction * 45f * Mathf.Deg2Rad;
                for (var d = 0; d < Distances.Length; d++)
                {
                    var target = new Vector3(
                        origin.x + Mathf.Sin(radians) * Distances[d], y,
                        origin.z + Mathf.Cos(radians) * Distances[d]);
                    if (!sampler.TryPath(context, origin, target, out var result))
                    {
                        report.complete = false;
                        return;
                    }

                    Add(report, "ring-" + direction * 45 + "-" + (int)Distances[d], origin, target, in result);
                }
            }
        }

        public static void Add(
            NavMeshCoverageReport report, string kind, Vector3 from, Vector3 to,
            in NavMeshCoveragePathResult result)
        {
            report.paths.Add(new NavMeshCoveragePath
            {
                kind = kind, fromX = from.x, fromZ = from.z, toX = to.x, toZ = to.z,
                fromSnapM = result.FromSnapM, toSnapM = result.ToSnapM,
                status = result.Status ?? "Unknown", corners = result.Corners,
                lengthM = result.LengthM, straightM = result.StraightM, detourRatio = result.DetourRatio
            });
        }
    }

    /// <summary>The runner .txt body: the same summary and legend the JSON and PNGs carry.</summary>
    public static class NavMeshCoverageText
    {
        public static string Describe(NavMeshCoverageReport report, string selectionNote)
        {
            var builder = new StringBuilder();
            var settings = report.settings;
            var summary = report.summary;
            builder.AppendLine("navmesh-coverage " + report.generatedUtc + " playing=" + report.isPlaying +
                               " condition='" + (report.precondition ?? "ok") + "'");
            builder.AppendLine("settings: agentType=" + settings.agentTypeId + " (" + settings.agentTypeSource +
                               ") radius=" + F(settings.agentRadius) + " height=" + F(settings.agentHeight) +
                               " slope=" + F(settings.agentSlope) + " climb=" + F(settings.agentClimb) +
                               " voxel=" + F(settings.voxelSize) + " tileVoxels=" + settings.tileSizeVoxels +
                               " tileM=" + F(settings.navMeshTileMeters) +
                               " pad=" + F(settings.tileBoundsPaddingMeters) +
                               " seamBand=" + F(settings.seamBandM) + " cache=" + settings.useBakedNavMeshCache);
            builder.AppendLine("navmesh: triangles=" + report.ready.navMeshTriangles +
                               " services=" + report.ready.serviceCount + " authority=" + report.ready.authority +
                               " runtimeReady=" + report.ready.runtimeNavMeshReady +
                               " pending=" + report.ready.pendingTileBakes + " cache h/m/r=" +
                               report.ready.cacheHits + "/" + report.ready.cacheMisses + "/" +
                               report.ready.cacheRejections +
                               " seamLinks=" + report.ready.seamLinks +
                               " pendingSeamEdges=" + report.ready.pendingSeamEdges);
            builder.AppendLine("spawn: " + F(report.spawn.x) + "," + F(report.spawn.y) + "," +
                               F(report.spawn.z) + " source=" + report.spawn.source);
            builder.AppendLine("areas: " + selectionNote);
            builder.AppendLine("summary: points=" + summary.points + " covered=" + summary.covered + " (" +
                               F(summary.coveredPct) + "%) holes=" + summary.holes + " seamEdges=" +
                               summary.seamEdges + " gaps>0.5m=" + summary.seamEdgesOver0_5M + " staleTiles=" +
                               summary.staleTiles + " staleCandidates=" + summary.staleCandidateTiles +
                               " paths=" + summary.paths + (report.complete ? "" : " INCOMPLETE"));
            builder.AppendLine("holes by cause:");
            AppendCounts(builder, report.causes);
            builder.AppendLine("paths by status:");
            AppendCounts(builder, summary.pathsByStatus);
            for (var i = 0; i < report.areas.Count; i++)
            {
                var area = report.areas[i];
                builder.AppendLine("area " + area.name + " kind=" + area.kind + " points=" + area.points +
                                   " covered=" + area.covered + " holes=" + area.holes + " png=" + area.png);
            }

            builder.AppendLine("seams: " + report.seams.Count + " (per-edge bands, paths: coverage.json seams[])");
            for (var i = 0; i < report.seams.Count; i++)
            {
                var seam = report.seams[i];
                if (seam.bandMaxM <= 0.5f && i >= 8) continue;
                builder.AppendLine("  " + seam.name + " axis=" + seam.axis + " edge=" + F(seam.edgeCoord) +
                                   " band median=" + F(seam.bandMedianM) + "m max=" + F(seam.bandMaxM) +
                                   "m paths c/p/i/n=" + seam.pathsComplete + "/" + seam.pathsPartial + "/" +
                                   seam.pathsInvalid + "/" + seam.pathsNoSnap);
            }

            builder.AppendLine("stale: " + report.staleCheck.Count + " registered tiles, " +
                               summary.staleCandidateTiles + " candidates (per-tile detail in coverage.json)");
            for (var i = 0; i < report.staleCheck.Count; i++)
            {
                var stale = report.staleCheck[i];
                if (stale.verdict != "STALE_CANDIDATE") continue;
                builder.AppendLine("  tile=" + stale.tileX + "," + stale.tileZ + " median=" +
                                   F(stale.medianAbsDeltaM) + "m p90=" + F(stale.p90AbsDeltaM) + "m max=" +
                                   F(stale.maxAbsDeltaM) + "m over0.5=" + F(stale.fractionOver0_5M * 100f) +
                                   "% cache=" + stale.fromCache);
            }

            builder.AppendLine("legend:");
            NavMeshCoveragePalette.AppendLegend(builder);
            var budget = report.budget;
            builder.AppendLine("budget: points=" + budget.pointsUsed + "/" + budget.points + " queries=" +
                               budget.queriesUsed + "/" + budget.queries + " elapsed=" + F(budget.elapsedMs) +
                               "ms max=" + F(budget.maxElapsedMs) + "ms exhausted=" + budget.exhausted +
                               (string.IsNullOrEmpty(budget.exhaustReason) ? "" : " reason=" + budget.exhaustReason));
            builder.AppendLine("artifacts: json=" + report.artifactPaths.json + " csv=" + report.artifactPaths.csv +
                               " pngDir=" + report.artifactPaths.pngDir +
                               (report.holesTruncated ? " (holes TRUNCATED at the JSON cap)" : ""));
            return builder.ToString();
        }

        private static void AppendCounts(StringBuilder builder, List<NavMeshCoverageCount> counts)
        {
            if (counts == null || counts.Count == 0)
            {
                builder.AppendLine("  (none)");
                return;
            }

            for (var i = 0; i < counts.Count; i++)
                builder.AppendLine("  " + counts[i].cause + " = " + counts[i].count);
        }

        private static string F(float value) => value.ToString("0.###", CultureInfo.InvariantCulture);
    }
}
#endif
