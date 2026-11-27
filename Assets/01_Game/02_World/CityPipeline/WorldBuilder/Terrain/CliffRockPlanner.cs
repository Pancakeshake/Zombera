using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    /// <summary>
    /// Plans cliff-kit rows where the ground is too steep for a heightmap to read as rock: one polyline per contour
    /// stretch every <see cref="RowRise"/> m of height, downhill on the right of travel (the kit face, +Z, is laid on
    /// the right). The piece class follows the rise to the top of the steep band, and a row that the 32 m piece of the
    /// row below already covers is left out. Runs split where the class changes and at 1 km tiles. Point y is the foot.
    /// </summary>
    public static partial class CliffRockPlanner
    {
        public const float MinCliffSlopeDegrees = 55f;
        /// <summary>Contour interval: a 16 m piece overlaps the next row by 0.5 m, a 32 m piece covers two rows.</summary>
        public const float RowRise = 15.5f;
        /// <summary>Polyline slot length: 8 m wide pieces overlap by 0.5 m.</summary>
        public const float PieceSpacing = 7.5f;
        public const float FootSink = 0.2f;
        public const float TileSize = 1000f;
        // Rise from a row to the crest above which it needs a 16 m or a 32 m piece.
        private const float Rise16 = 8.5f;
        private const float Rise32 = 28f;
        private const float ProbeStep = 3.75f;
        private const float BandSearch = 30f;
        private const int MaxProbeSteps = 54;
        private const int MaxBelowSteps = 12;

        public readonly struct CliffRock
        {
            public readonly string Prefab;
            public readonly Vector3 Position;
            public readonly float Yaw;
            public readonly float Scale;

            public CliffRock(string prefab, Vector3 position, float yaw, float scale)
            {
                Prefab = prefab;
                Position = position;
                Yaw = yaw;
                Scale = scale;
            }

            public string Kind => Prefab;
        }

        public sealed class CliffRun
        {
            public CliffRun(string prefab, string area, List<Vector3> points)
            {
                Prefab = prefab;
                Area = area;
                Points = points;
            }

            public string Prefab { get; }
            public string Kind => Prefab;
            public string Area { get; }
            public List<Vector3> Points { get; }
        }

        /// <summary>Cliff rows on steep dry ground; hydrology may be null.</summary>
        public static List<CliffRun> PlanRuns(LandformField field, HydrologyPlan hydrology)
        {
            var runs = new List<CliffRun>();
            if (field?.WorldHeights == null || field.WorldHeights.Length != field.Width * field.Height)
                return runs;
            var ground = new Ground(field, hydrology);
            foreach (var (level, points) in TraceContours(ground))
                SplitChain(ground, level, points, runs);
            return runs;
        }

        private static void SplitChain(Ground ground, int level, List<Vector2> chain, List<CliffRun> runs)
        {
            var points = WithTileBreaks(chain);
            var stretch = new List<Vector2>();
            var runClass = 0;
            var runTile = Vector2Int.zero;
            for (var i = 1; i < points.Count; i++)
            {
                var mid = (points[i - 1] + points[i]) * 0.5f;
                var pieceClass = PieceClass(ground, mid, level);
                var tile = TileOf(mid);
                if (pieceClass != runClass || tile != runTile)
                {
                    Emit(level, runClass, runTile, stretch, runs);
                    stretch.Clear();
                    stretch.Add(points[i - 1]);
                    runClass = pieceClass;
                    runTile = tile;
                }
                stretch.Add(points[i]);
            }
            Emit(level, runClass, runTile, stretch, runs);
        }

        /// <summary>Piece height for the row at contour <paramref name="level"/> through p, or 0 for none.</summary>
        private static int PieceClass(Ground ground, Vector2 p, int level)
        {
            var y = level * RowRise;
            var cell = ground.CellAt(p);
            if (cell < 0 || ground.Water[cell] || !TryCrestRise(ground, p, y, out var rise))
                return 0;
            if ((level & 1) != 0 && BelowIs32(ground, p, y))
                return 0;
            return rise >= Rise32 ? 32 : rise > Rise16 ? 16 : 8;
        }

        // Rise from p to the top of the steep band uphill; false when the band does not start within BandSearch m.
        private static bool TryCrestRise(Ground ground, Vector2 p, float level, out float rise)
        {
            var inBand = false;
            for (var step = 0; step < MaxProbeSteps; step++)
            {
                var cell = ground.CellAt(p);
                if (cell < 0)
                    break;
                if (ground.Steep[cell])
                    inBand = true;
                else if (inBand || step * ProbeStep > BandSearch)
                    break;
                var up = ground.Uphill(cell);
                if (up == Vector2.zero)
                    break;
                p += up * ProbeStep;
            }
            rise = LandformFieldSampling.SampleBilinear(ground.Field, p.x, p.y) - level;
            return inBand;
        }

        // Whether the row one RowRise below p gets a 32 m piece, which then covers p's row too.
        private static bool BelowIs32(Ground ground, Vector2 p, float level)
        {
            var below = level - RowRise;
            for (var step = 0; step < MaxBelowSteps; step++)
            {
                var cell = ground.CellAt(p);
                if (cell < 0 || ground.Water[cell])
                    return false;
                if (LandformFieldSampling.SampleBilinear(ground.Field, p.x, p.y) <= below)
                    return TryCrestRise(ground, p, below, out var rise) && rise >= Rise32;
                var up = ground.Uphill(cell);
                if (up == Vector2.zero)
                    return false;
                p -= up * ProbeStep;
            }
            return false;
        }

        private static void Emit(int level, int pieceClass, Vector2Int tile, List<Vector2> stretch, List<CliffRun> runs)
        {
            if (pieceClass == 0 || stretch.Count < 2)
                return;
            var points = Resample(stretch, level * RowRise - FootSink);
            if (points == null)
                return;
            var inv = CultureInfo.InvariantCulture;
            var prefab = "SM_Cliff_Straight_" + pieceClass.ToString("00", inv);
            runs.Add(new CliffRun(prefab, "Cliffs_" + tile.x.ToString(inv) + "_" + tile.y.ToString(inv), points));
        }

        // Even slots of at most PieceSpacing along the stretch; null when it is under 1 m long.
        private static List<Vector3> Resample(List<Vector2> line, float footY)
        {
            var total = 0f;
            for (var i = 1; i < line.Count; i++)
                total += Vector2.Distance(line[i - 1], line[i]);
            if (!(total >= 1f))
                return null;
            var slots = Mathf.CeilToInt(total / PieceSpacing);
            var step = total / slots;
            var output = new List<Vector3>(slots + 1) { Foot(line[0], footY) };
            var seg = 1;
            var segStart = 0f;
            for (var s = 1; s < slots; s++)
            {
                var at = s * step;
                while (seg < line.Count - 1 && segStart + Vector2.Distance(line[seg - 1], line[seg]) < at)
                    segStart += Vector2.Distance(line[seg - 1], line[seg++]);
                var length = Vector2.Distance(line[seg - 1], line[seg]);
                output.Add(Foot(Vector2.Lerp(line[seg - 1], line[seg], length > 0f ? (at - segStart) / length : 0f), footY));
            }
            output.Add(Foot(line[line.Count - 1], footY));
            return output;
        }

        private static Vector3 Foot(Vector2 xz, float y) => new Vector3(xz.x, y, xz.y);

        private static Vector2Int TileOf(Vector2 p) =>
            new Vector2Int(Mathf.FloorToInt(p.x / TileSize), Mathf.FloorToInt(p.y / TileSize));

        // Adds a point wherever the chain crosses a tile line, so each segment lies in one tile.
        private static List<Vector2> WithTileBreaks(List<Vector2> chain)
        {
            var output = new List<Vector2>(chain.Count + 4) { chain[0] };
            for (var i = 1; i < chain.Count; i++)
            {
                Vector2 p = chain[i - 1], q = chain[i];
                float tx = BreakAt(p.x, q.x), tz = BreakAt(p.y, q.y);
                AddBreak(output, Vector2.LerpUnclamped(p, q, Mathf.Min(tx, tz)), Mathf.Min(tx, tz));
                AddBreak(output, Vector2.LerpUnclamped(p, q, Mathf.Max(tx, tz)), Mathf.Max(tx, tz));
                output.Add(q);
            }
            return output;
        }

        // Fraction along a..b where it crosses a tile line, or 2 for none (segments are shorter than a tile).
        private static float BreakAt(float a, float b)
        {
            int ta = Mathf.FloorToInt(a / TileSize), tb = Mathf.FloorToInt(b / TileSize);
            return ta == tb ? 2f : (Mathf.Max(ta, tb) * TileSize - a) / (b - a);
        }

        private static void AddBreak(List<Vector2> output, Vector2 point, float t)
        {
            if (t > 0f && t < 1f && (point - output[output.Count - 1]).sqrMagnitude > 1e-6f)
                output.Add(point);
        }
    }
}
