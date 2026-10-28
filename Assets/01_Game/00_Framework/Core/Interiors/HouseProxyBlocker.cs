// Proxy NavMesh blocker boxes from a baked plan: Solid and Window edges become thin wall boxes, while Door,
// Arch and None stay open so the proxy has real walkable doorways. Collinear consecutive blocking edges merge
// into one box per run. Pure data in plan-local space; the editor/caller turns the boxes into a MeshCollider.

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
        /// <summary>
        /// Clears <paramref name="results"/>, appends one box per merged blocking run, and returns how many boxes
        /// were written. Doors, arches and None are deliberately left out (doorways stay walkable).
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
            for (var line = 0; line <= plan.width; line++)
            {
                var start = 0;
                while (start < plan.depth)
                {
                    if (!IsBlocking(plan.GetVEdge(storey, line, start)))
                    {
                        start++;
                        continue;
                    }

                    var end = start + 1;
                    while (end < plan.depth && IsBlocking(plan.GetVEdge(storey, line, end))) end++;

                    var count = end - start;
                    results.Add(new HouseBox
                    {
                        center = new Vector3(
                            plan.originLocal.x + line * plan.cellSize,
                            plan.StoreyBaseLocalY(storey) + wallHeight * 0.5f,
                            plan.originLocal.z + (start + count * 0.5f) * plan.cellSize),
                        size = new Vector3(wallThickness, wallHeight, count * plan.cellSize),
                    });
                    written++;
                    start = end;
                }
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
            for (var line = 0; line <= plan.depth; line++)
            {
                var start = 0;
                while (start < plan.width)
                {
                    if (!IsBlocking(plan.GetHEdge(storey, line, start)))
                    {
                        start++;
                        continue;
                    }

                    var end = start + 1;
                    while (end < plan.width && IsBlocking(plan.GetHEdge(storey, line, end))) end++;

                    var count = end - start;
                    results.Add(new HouseBox
                    {
                        center = new Vector3(
                            plan.originLocal.x + (start + count * 0.5f) * plan.cellSize,
                            plan.StoreyBaseLocalY(storey) + wallHeight * 0.5f,
                            plan.originLocal.z + line * plan.cellSize),
                        size = new Vector3(count * plan.cellSize, wallHeight, wallThickness),
                    });
                    written++;
                    start = end;
                }
            }

            return written;
        }
    }
}
