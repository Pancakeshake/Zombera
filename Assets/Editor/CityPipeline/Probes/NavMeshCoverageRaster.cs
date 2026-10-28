#if UNITY_EDITOR
// NavMeshCoverageRaster.cs
// The coverage probe's two rasters: the 2-D area map (cause names, colours, PNG) and the 1-D seam
// cross-section taken across a tile edge at 0.25 m.
//
// WHY THE PALETTE IS ONE TABLE. A colour with no label is not evidence - there is no way to tell a seam gap
// from an out-of-terrain pixel. Names, colours and the legend are therefore derived from the SAME arrays,
// indexed by the same enum, so a new cause cannot ship a colour without a label or a label without a colour.
// The PNG is written without a camera: one sample becomes a Scale x Scale block, so the image IS the grid.
//
// WHY THE SEAM TRANSECT LIVES HERE. It is the same question as the map, sampled at right angles to a line
// instead of over an area: a run of consecutive samples with no NavMesh within the coverage tolerance gives
// the band width in metres. Keeping it beside the map vocabulary keeps the four probe files under the cap.

using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEngine;
using Zombera.World.CityPipeline.WorldBuilder.Tiles;

namespace Zombera.Editor
{
    /// <summary>One category per sampled point. Serialized by index, named by <see cref="NavMeshCoveragePalette" />.</summary>
    public enum NavMeshCoverageCause : byte
    {
        Covered = 0,
        TileNotBuilt = 1,
        SteepSlope = 2,
        UnderCollider = 3,
        HeightMismatch = 4,
        CarvingObstacle = 5,
        SeamGap = 6,
        RoadSurfaceOffmesh = 7,
        SidewalkCurb = 8,
        Water = 9,
        Unknown = 10,
        OutOfTerrain = 11,
        NotSampled = 12
    }

    /// <summary>Names, colours and the per-area PNG writer for the coverage map.</summary>
    public static class NavMeshCoveragePalette
    {
        /// <summary>Texture pixels per sample. 4 keeps a 65 x 65 window at 260 x 260.</summary>
        public const int Scale = 4;

        public const int CauseCount = 13;

        private static readonly string[] Names =
        {
            "COVERED", "TILE_NOT_BUILT", "STEEP_SLOPE", "UNDER_COLLIDER", "HEIGHT_MISMATCH",
            "CARVING_OBSTACLE", "SEAM_GAP", "ROAD_SURFACE_OFFMESH", "SIDEWALK_CURB", "WATER",
            "UNKNOWN", "OUT_OF_TERRAIN", "NOT_SAMPLED"
        };

        private static readonly Color32[] Colours =
        {
            new(40, 160, 60, 255), new(30, 30, 30, 255), new(230, 140, 30, 255),
            new(180, 20, 20, 255), new(150, 90, 0, 255), new(120, 60, 200, 255),
            new(220, 40, 220, 255), new(0, 170, 200, 255), new(240, 220, 40, 255),
            new(20, 90, 200, 255), new(255, 255, 255, 255), new(90, 90, 90, 255),
            new(0, 0, 0, 255)
        };

        public static string CauseName(NavMeshCoverageCause cause) => Name((int)cause);

        public static string Name(int index) =>
            index >= 0 && index < Names.Length ? Names[index] : Names[(int)NavMeshCoverageCause.Unknown];

        public static Color32 Colour(int index) =>
            index >= 0 && index < Colours.Length ? Colours[index] : Colours[(int)NavMeshCoverageCause.Unknown];

        /// <summary>The same legend the PNG colours encode, printed so a colour is never unlabelled.</summary>
        public static void AppendLegend(StringBuilder builder)
        {
            for (var i = 0; i < CauseCount; i++)
            {
                var colour = Colours[i];
                builder.AppendLine("  " + Names[i] + " = #" +
                                   colour.r.ToString("X2", CultureInfo.InvariantCulture) +
                                   colour.g.ToString("X2", CultureInfo.InvariantCulture) +
                                   colour.b.ToString("X2", CultureInfo.InvariantCulture) +
                                   " (" + colour.r + "," + colour.g + "," + colour.b + ")");
            }
        }

        /// <summary>
        ///     Writes one area's cause grid as a PNG. Returns the path actually written; a locked target falls
        ///     back to a unique name so a measurement is never lost to an open image viewer.
        /// </summary>
        public static string WriteAreaPng(string directory, string areaName, int columns, int rows, byte[] cells)
        {
            var path = Path.Combine(directory, areaName + ".png");
            if (columns <= 0 || rows <= 0 || cells == null || cells.Length < columns * rows)
                return string.Empty;

            var width = columns * Scale;
            var height = rows * Scale;
            var pixels = new Color32[width * height];
            for (var row = 0; row < rows; row++)
            for (var column = 0; column < columns; column++)
            {
                var colour = Colour(cells[row * columns + column]);
                var x0 = column * Scale;
                var y0 = row * Scale;
                for (var dy = 0; dy < Scale; dy++)
                for (var dx = 0; dx < Scale; dx++)
                    pixels[(y0 + dy) * width + x0 + dx] = colour;
            }

            var texture = new Texture2D(width, height, TextureFormat.RGBA32, false);
            string written;
            try
            {
                texture.SetPixels32(pixels);
                texture.Apply(false, false);
                written = WriteBytes(path, texture.EncodeToPNG());
            }
            finally
            {
                Object.DestroyImmediate(texture);
            }

            return written;
        }

        private static string WriteBytes(string path, byte[] bytes)
        {
            try
            {
                File.WriteAllBytes(path, bytes);
                return path;
            }
            catch (IOException)
            {
                var directory = Path.GetDirectoryName(path) ?? ".";
                var fallback = Path.Combine(
                    directory,
                    Path.GetFileNameWithoutExtension(path) + "-" +
                    System.DateTime.Now.ToString("HHmmssfff", CultureInfo.InvariantCulture) + ".png");
                File.WriteAllBytes(fallback, bytes);
                return fallback + " (primary path was LOCKED)";
            }
        }
    }

    /// <summary>
    ///     The seam transect: 51 stations along a 200 m stretch of a tile edge, each sampled across it from
    ///     -3 m to +3 m at 0.25 m, plus ten paths from -5 m to +5 m.
    /// </summary>
    public static class NavMeshCoverageSeams
    {
        private const float HalfSpanM = 100f;
        private const float StationM = 4f;
        private const float CrossHalfM = 3f;
        private const float CrossStepM = 0.25f;
        private const int PathCount = 10;

        /// <summary>Builds and runs every seam: the spawn tile's 4 edges, then each window tile's nearest edge.</summary>
        public static void Run(
            NavMeshCoverageContext context, NavMeshCoverageSampler sampler, NavMeshCoverageCsv csv,
            NavMeshCoverageReport report, Vector3 spawn, List<Vector2> windowCentres)
        {
            var jobs = BuildJobs(context, spawn, windowCentres);
            for (var i = 0; i < jobs.Count; i++)
                if (!RunJob(context, sampler, csv, report, jobs[i]))
                {
                    report.complete = false;
                    return;
                }
        }

        private static List<NavMeshCoverageSeamJob> BuildJobs(
            NavMeshCoverageContext context, Vector3 spawn, List<Vector2> windowCentres)
        {
            var jobs = new List<NavMeshCoverageSeamJob>(8);
            var seen = new HashSet<string>();
            if (context.FindTile(spawn.x, spawn.z, out var spawnTile))
            {
                var rect = spawnTile.WorldRectXZ;
                AddEdge(context, spawnTile, -1, 0, true, rect.xMin, spawn.z, "west", jobs, seen);
                AddEdge(context, spawnTile, 1, 0, true, rect.xMax, spawn.z, "east", jobs, seen);
                AddEdge(context, spawnTile, 0, -1, false, rect.yMin, spawn.x, "south", jobs, seen);
                AddEdge(context, spawnTile, 0, 1, false, rect.yMax, spawn.x, "north", jobs, seen);
            }

            for (var i = 0; i < windowCentres.Count; i++)
            {
                if (!context.FindTile(windowCentres[i].x, windowCentres[i].y, out var tile)) continue;
                var rect = tile.WorldRectXZ;
                var centre = windowCentres[i];
                var west = centre.x - rect.xMin;
                var east = rect.xMax - centre.x;
                var south = centre.y - rect.yMin;
                var north = rect.yMax - centre.y;
                var nearest = Mathf.Min(Mathf.Min(west, east), Mathf.Min(south, north));
                if (nearest == west)
                    AddEdge(context, tile, -1, 0, true, rect.xMin, centre.y, "west", jobs, seen);
                else if (nearest == east)
                    AddEdge(context, tile, 1, 0, true, rect.xMax, centre.y, "east", jobs, seen);
                else if (nearest == south)
                    AddEdge(context, tile, 0, -1, false, rect.yMin, centre.x, "south", jobs, seen);
                else
                    AddEdge(context, tile, 0, 1, false, rect.yMax, centre.x, "north", jobs, seen);
            }

            return jobs;
        }

        private static void AddEdge(
            NavMeshCoverageContext context, WorldTileInfo tile, int dx, int dz, bool fixedIsX, float edge,
            float alongCentre, string side, List<NavMeshCoverageSeamJob> jobs, HashSet<string> seen)
        {
            var neighbourCoord = new WorldTileCoord(tile.Coord.X + dx, tile.Coord.Z + dz);
            if (!context.TryGetTile(neighbourCoord, out var neighbour)) return;
            if (!context.Gate(tile).Settled || !context.Gate(neighbour).Settled) return;
            if (!seen.Add(tile.Coord.X + ":" + tile.Coord.Z + ":" + side)) return;
            var rect = tile.WorldRectXZ;
            var min = fixedIsX ? rect.yMin : rect.xMin;
            var max = fixedIsX ? rect.yMax : rect.xMax;
            var centre = max - min <= HalfSpanM * 2f
                ? (min + max) * 0.5f
                : Mathf.Clamp(alongCentre, min + HalfSpanM, max - HalfSpanM);
            jobs.Add(new NavMeshCoverageSeamJob
            {
                Name = "tile_" + tile.Coord.X + "_" + tile.Coord.Z + "-" + side, A = tile, B = neighbour,
                FixedIsX = fixedIsX, EdgeCoord = edge,
                From = centre - HalfSpanM, To = centre + HalfSpanM
            });
        }

        private static bool RunJob(
            NavMeshCoverageContext context, NavMeshCoverageSampler sampler, NavMeshCoverageCsv csv,
            NavMeshCoverageReport report, NavMeshCoverageSeamJob job)
        {
            var seam = new NavMeshCoverageSeam
            {
                name = job.Name, tileAX = job.A.Coord.X, tileAZ = job.A.Coord.Z,
                tileBX = job.B.Coord.X, tileBZ = job.B.Coord.Z, axis = job.FixedIsX ? "x" : "z",
                edgeCoord = job.EdgeCoord, from = job.From, to = job.To,
                stationSpacingM = StationM, crossStepM = CrossStepM
            };
            var bands = new List<float>(64);
            var stations = Mathf.Max(1, Mathf.FloorToInt((job.To - job.From) / StationM) + 1);
            for (var s = 0; s < stations; s++)
            {
                if (!MeasureBand(context, sampler, csv, job, seam, job.From + s * StationM, bands))
                {
                    report.complete = false;
                    report.seams.Add(seam);
                    return false;
                }

                seam.stations++;
            }

            if (!MeasurePaths(context, sampler, report, job, seam))
            {
                report.seams.Add(seam);
                return false;
            }

            seam.bandMedianM = NavMeshCoverageStats.Median(bands);
            seam.bandMaxM = NavMeshCoverageStats.Max(bands);
            seam.bandMeanM = NavMeshCoverageStats.Mean(bands);
            report.seams.Add(seam);
            return true;
        }

        /// <summary>
        ///     One station: the run of consecutive samples with no NavMesh within the coverage tolerance that
        ///     contains the edge itself. A covered sample at the edge means band width 0.
        /// </summary>
        private static bool MeasureBand(
            NavMeshCoverageContext context, NavMeshCoverageSampler sampler, NavMeshCoverageCsv csv,
            NavMeshCoverageSeamJob job, NavMeshCoverageSeam seam, float along, List<float> bands)
        {
            var count = Mathf.RoundToInt(CrossHalfM * 2f / CrossStepM) + 1;
            var middle = count / 2;
            var covered = new bool[count];
            for (var i = 0; i < count; i++)
            {
                var offset = -CrossHalfM + i * CrossStepM;
                var x = job.FixedIsX ? job.EdgeCoord + offset : along;
                var z = job.FixedIsX ? along : job.EdgeCoord + offset;
                if (!sampler.TryMeasure(context, x, z, out var sample)) return false;
                seam.samples++;
                covered[i] = sample.Cause == NavMeshCoverageCause.Covered;
                csv.Append(seam.name, "seam", CrossStepM, in sample);
            }

            if (covered[middle])
            {
                bands.Add(0f);
                return true;
            }

            var left = middle;
            while (left > 0 && !covered[left - 1]) left--;
            var right = middle;
            while (right < count - 1 && !covered[right + 1]) right++;
            bands.Add((right - left + 1) * CrossStepM);
            seam.pointsInBand += right - left + 1;
            return true;
        }

        private static bool MeasurePaths(
            NavMeshCoverageContext context, NavMeshCoverageSampler sampler, NavMeshCoverageReport report,
            NavMeshCoverageSeamJob job, NavMeshCoverageSeam seam)
        {
            for (var i = 0; i < PathCount; i++)
            {
                var along = job.From + (job.To - job.From) * (i + 0.5f) / PathCount;
                var from = AcrossPoint(context, job, along, -5f);
                var to = AcrossPoint(context, job, along, 5f);
                if (!sampler.TryPath(context, from, to, out var result))
                {
                    report.complete = false;
                    return false;
                }

                seam.pathsTested++;
                switch (result.Status)
                {
                    case "PathComplete": seam.pathsComplete++; break;
                    case "PathPartial": seam.pathsPartial++; break;
                    case "PathInvalid": seam.pathsInvalid++; break;
                    default: seam.pathsNoSnap++; break;
                }

                NavMeshCoverageRing.Add(report, "seam:" + seam.name, from, to, in result);
            }

            return true;
        }

        private static Vector3 AcrossPoint(
            NavMeshCoverageContext context, NavMeshCoverageSeamJob job, float along, float offset)
        {
            var x = job.FixedIsX ? job.EdgeCoord + offset : along;
            var z = job.FixedIsX ? along : job.EdgeCoord + offset;
            return new Vector3(x, context.TryGroundY(x, z, out var ground) ? ground : 0f, z);
        }
    }
}
#endif
