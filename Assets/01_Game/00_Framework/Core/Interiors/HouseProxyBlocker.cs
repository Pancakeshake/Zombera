// Proxy NavMesh blocker boxes from a baked plan: Solid and Window edges become thin wall boxes. A Door edge emits
// only its two SIDE walls, leaving a 1.2 m opening in the middle of the 3 m cell; Arch and None stay fully open.
// Collinear touching spans merge into one box per run. Pure data in plan-local space; the editor/caller turns the
// boxes into a MeshCollider.

using System.Collections.Generic;
using UnityEngine;

namespace Zombera.Interiors
{
    /// <summary>Axis-aligned box in plan (building-root) space.</summary>
    public struct HouseBox
    {
        public Vector3 center;
        public Vector3 size;
    }

    /// <summary>Turns plan wall edges into the thin boxes that replace the proxy's shell-mesh blocker.</summary>
    public static class HouseProxyBlocker
    {
        /// <summary>Clear width a Door edge keeps walkable; the rest of its cell becomes side wall.</summary>
        private const float DoorOpeningWidth = 1.2f;

        /// <summary>Two spans closer than this merge, so floating-point seams cannot emit sliver boxes.</summary>
        private const float MergeEpsilon = 1e-4f;

        /// <summary>A run of blocked cells along one edge line, measured in cell units.</summary>
        private struct SpanRun
        {
            public float Start;
            public float End;
        }

        /// <summary>
        /// Clears <paramref name="results"/>, appends one box per merged blocking run, and returns how many boxes
        /// were written. Doors contribute their side walls only; arches and open edges contribute nothing.
        /// </summary>
        public static int BuildWallBoxes(
            HousePlanData plan,
            float wallThickness,
            float wallHeight,
            List<HouseBox> results)
        {
            if (results == null) return 0;
            results.Clear();
            if (!IsUsable(plan, wallThickness, wallHeight)) return 0;

            var written = 0;
            for (var storey = 0; storey < plan.storeyCount; storey++)
            {
                written += AddVerticalBoxes(plan, storey, wallThickness, wallHeight, results);
                written += AddHorizontalBoxes(plan, storey, wallThickness, wallHeight, results);
            }

            return written;
        }

        private static bool IsUsable(HousePlanData plan, float wallThickness, float wallHeight) =>
            plan != null
            && wallThickness > 0f
            && wallHeight > 0f
            && plan.cellSize > 0f
            && plan.width > 0
            && plan.depth > 0
            && plan.storeyCount > 0
            && plan.vEdges != null
            && plan.hEdges != null
            && plan.vEdges.Length == plan.storeyCount * plan.depth * (plan.width + 1)
            && plan.hEdges.Length == plan.storeyCount * (plan.depth + 1) * plan.width;

        private static bool IsBlocking(HouseEdgeKind kind) =>
            kind == HouseEdgeKind.Solid || kind == HouseEdgeKind.Window;

        /// <summary>Edges on x-lines: a fixed line, runs along z (one box per merged run).</summary>
        private static int AddVerticalBoxes(
            HousePlanData plan,
            int storey,
            float wallThickness,
            float wallHeight,
            List<HouseBox> results)
        {
            var written = 0;
            var runs = new List<SpanRun>(plan.depth);
            for (var line = 0; line <= plan.width; line++)
            {
                runs.Clear();
                for (var span = 0; span < plan.depth; span++)
                    AppendEdgeRuns(plan.GetVEdge(storey, line, span), span, plan.cellSize, runs);

                written += AddVerticalRunBoxes(plan, storey, line, runs, wallThickness, wallHeight, results);
            }

            return written;
        }

        /// <summary>Edges on z-lines: a fixed line, runs along x (one box per merged run).</summary>
        private static int AddHorizontalBoxes(
            HousePlanData plan,
            int storey,
            float wallThickness,
            float wallHeight,
            List<HouseBox> results)
        {
            var written = 0;
            var runs = new List<SpanRun>(plan.depth);
            for (var line = 0; line <= plan.depth; line++)
            {
                runs.Clear();
                for (var span = 0; span < plan.width; span++)
                    AppendEdgeRuns(plan.GetHEdge(storey, line, span), span, plan.cellSize, runs);

                written += AddHorizontalRunBoxes(plan, storey, line, runs, wallThickness, wallHeight, results);
            }

            return written;
        }

        /// <summary>
        /// Appends the blocked intervals of one cell edge: the whole cell for Solid/Window, the two ends for a Door
        /// (the middle is the doorway), nothing for Arch/None.
        /// </summary>
        private static void AppendEdgeRuns(HouseEdgeKind kind, int span, float cellSize, List<SpanRun> runs)
        {
            if (IsBlocking(kind))
            {
                AppendRun(runs, span, span + 1f);
                return;
            }

            if (kind != HouseEdgeKind.Door) return;

            var side = DoorSideCells(cellSize);
            if (side <= 0f) return;

            AppendRun(runs, span, span + side);
            AppendRun(runs, span + 1f - side, span + 1f);
        }

        /// <summary>Half of the doorway width expressed in cells; zero when the opening fills the cell.</summary>
        private static float DoorSideCells(float cellSize)
        {
            if (cellSize <= 0f) return 0f;

            var opening = Mathf.Min(DoorOpeningWidth, cellSize);
            return (cellSize - opening) * 0.5f / cellSize;
        }

        private static void AppendRun(List<SpanRun> runs, float start, float end)
        {
            if (end <= start) return;

            if (runs.Count > 0)
            {
                var last = runs[runs.Count - 1];
                if (start <= last.End + MergeEpsilon)
                {
                    if (end > last.End) last.End = end;
                    runs[runs.Count - 1] = last;
                    return;
                }
            }

            runs.Add(new SpanRun { Start = start, End = end });
        }

        private static int AddVerticalRunBoxes(
            HousePlanData plan,
            int storey,
            int line,
            List<SpanRun> runs,
            float wallThickness,
            float wallHeight,
            List<HouseBox> results)
        {
            for (var i = 0; i < runs.Count; i++)
            {
                var run = runs[i];
                results.Add(new HouseBox
                {
                    center = new Vector3(
                        plan.originLocal.x + line * plan.cellSize,
                        plan.StoreyBaseLocalY(storey) + wallHeight * 0.5f,
                        plan.originLocal.z + (run.Start + run.End) * 0.5f * plan.cellSize),
                    size = new Vector3(wallThickness, wallHeight, (run.End - run.Start) * plan.cellSize),
                });
            }

            return runs.Count;
        }

        private static int AddHorizontalRunBoxes(
            HousePlanData plan,
            int storey,
            int line,
            List<SpanRun> runs,
            float wallThickness,
            float wallHeight,
            List<HouseBox> results)
        {
            for (var i = 0; i < runs.Count; i++)
            {
                var run = runs[i];
                results.Add(new HouseBox
                {
                    center = new Vector3(
                        plan.originLocal.x + (run.Start + run.End) * 0.5f * plan.cellSize,
                        plan.StoreyBaseLocalY(storey) + wallHeight * 0.5f,
                        plan.originLocal.z + line * plan.cellSize),
                    size = new Vector3((run.End - run.Start) * plan.cellSize, wallHeight, wallThickness),
                });
            }

            return runs.Count;
        }
    }
}
