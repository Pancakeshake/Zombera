// Per-edge wall geometry for the proxy's plan blocker. Same thin boxes as HouseProxyBlocker.BuildWallBoxes, but
// one box per plan edge instead of one per merged run, so the runtime can disable a single destroyed wall's
// blocker. A Door edge emits its two side boxes tagged 'a'/'b' and keeps the same 1.2 m opening.
// Edge identity is fixed by NavMesh: vertical edges come first, then horizontal edges offset by vEdges.Length.

using System.Collections.Generic;
using UnityEngine;

namespace Zombera.Interiors
{
    /// <summary>One per-edge proxy blocker box in plan (building-root) space.</summary>
    public struct HouseEdgeBox
    {
        /// <summary>Edge index from <see cref="HouseWallEdges.EdgeIndex"/>.</summary>
        public int EdgeIndex;

        /// <summary>' ' for a whole Solid/Window edge; 'a'/'b' for a Door edge's two side walls.</summary>
        public char Part;

        public HouseBox Box;
    }

    /// <summary>A wall part the extractor mapped to a ground-storey edge; -1 means it mapped to none.</summary>
    public struct HousePartEdge
    {
        public int PartIndex;
        public int EdgeIndex;

        /// <summary>The edge kind this PART contributes (Arch parts must not tag a blocking edge).</summary>
        public HouseEdgeKind Kind;
    }

    /// <summary>Fixed edge numbering plus the unmerged per-edge boxes for storey 0.</summary>
    public static class HouseWallEdges
    {
        /// <summary>Clear width a Door edge keeps walkable; identical to <see cref="HouseProxyBlocker"/>.</summary>
        private const float DoorOpeningWidth = 1.2f;

        public const char WholeEdgePart = ' ';
        public const char DoorSideAPart = 'a';
        public const char DoorSideBPart = 'b';

        /// <summary>
        ///     Ground-storey edge index agreed with NavMesh: vertical edges first, horizontal edges after the whole
        ///     vertical array (<paramref name="plan"/>'s vEdges length, not just the storey-0 slice).
        /// </summary>
        public static int EdgeIndex(HousePlanData plan, bool vertical, int line, int span)
        {
            if (plan == null || plan.storeyCount <= 0 || plan.width <= 0 || plan.depth <= 0) return -1;
            if (plan.vEdges == null || plan.hEdges == null) return -1;

            if (vertical)
            {
                if (line < 0 || line > plan.width || span < 0 || span >= plan.depth) return -1;
                return plan.VEdgeIndex(0, line, span);
            }

            if (line < 0 || line > plan.depth || span < 0 || span >= plan.width) return -1;
            return plan.vEdges.Length + plan.HEdgeIndex(0, line, span);
        }

        /// <summary>Inverse of <see cref="EdgeIndex"/> for a ground-storey edge.</summary>
        public static bool TryDecode(
            HousePlanData plan, int edgeIndex, out bool vertical, out int line, out int span)
        {
            vertical = false;
            line = -1;
            span = -1;
            if (plan == null || plan.storeyCount <= 0 || plan.width <= 0 || plan.depth <= 0) return false;
            if (plan.vEdges == null || plan.hEdges == null || edgeIndex < 0) return false;

            var verticalSlots = plan.width + 1;
            var verticalCount = plan.depth * verticalSlots;
            if (edgeIndex < verticalCount)
            {
                vertical = true;
                line = edgeIndex % verticalSlots;
                span = edgeIndex / verticalSlots;
                return true;
            }

            var horizontal = edgeIndex - plan.vEdges.Length;
            var horizontalCount = plan.width * (plan.depth + 1);
            if (horizontal < 0 || horizontal >= horizontalCount) return false;

            line = horizontal / plan.width;
            span = horizontal % plan.width;
            return true;
        }

        /// <summary>
        ///     Clears <paramref name="results"/>, appends one box per blocking ground-storey edge, and returns how
        ///     many were written. Solid/Window emit one box; Door emits two side boxes; Arch/None emit nothing.
        /// </summary>
        public static int BuildWallEdgeBoxes(
            HousePlanData plan,
            float wallThickness,
            float wallHeight,
            List<HouseEdgeBox> results)
        {
            if (results == null) return 0;
            results.Clear();
            if (!IsUsable(plan, wallThickness, wallHeight)) return 0;

            var written = 0;
            for (var line = 0; line <= plan.width; line++)
            for (var span = 0; span < plan.depth; span++)
                written += AddEdgeBoxes(plan, true, line, span, wallThickness, wallHeight, results);

            for (var line = 0; line <= plan.depth; line++)
            for (var span = 0; span < plan.width; span++)
                written += AddEdgeBoxes(plan, false, line, span, wallThickness, wallHeight, results);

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

        private static int AddEdgeBoxes(
            HousePlanData plan,
            bool vertical,
            int line,
            int span,
            float wallThickness,
            float wallHeight,
            List<HouseEdgeBox> results)
        {
            var kind = vertical ? plan.GetVEdge(0, line, span) : plan.GetHEdge(0, line, span);
            if (kind == HouseEdgeKind.Solid || kind == HouseEdgeKind.Window)
            {
                AddBox(plan, vertical, line, span, span, span + 1f, WholeEdgePart,
                    wallThickness, wallHeight, results);
                return 1;
            }

            if (kind != HouseEdgeKind.Door) return 0;

            var side = DoorSideCells(plan.cellSize);
            if (side <= 0f) return 0;

            AddBox(plan, vertical, line, span, span, span + side, DoorSideAPart,
                wallThickness, wallHeight, results);
            AddBox(plan, vertical, line, span, span + 1f - side, span + 1f, DoorSideBPart,
                wallThickness, wallHeight, results);
            return 2;
        }

        /// <summary>Half of the doorway width expressed in cells; zero when the opening fills the cell.</summary>
        private static float DoorSideCells(float cellSize)
        {
            if (cellSize <= 0f) return 0f;

            var opening = Mathf.Min(DoorOpeningWidth, cellSize);
            return (cellSize - opening) * 0.5f / cellSize;
        }

        private static void AddBox(
            HousePlanData plan,
            bool vertical,
            int line,
            int span,
            float runStart,
            float runEnd,
            char part,
            float wallThickness,
            float wallHeight,
            List<HouseEdgeBox> results)
        {
            var edgeIndex = EdgeIndex(plan, vertical, line, span);
            if (edgeIndex < 0) return;

            results.Add(new HouseEdgeBox
            {
                EdgeIndex = edgeIndex,
                Part = part,
                Box = MakeBox(plan, vertical, line, runStart, runEnd, wallThickness, wallHeight),
            });
        }

        private static HouseBox MakeBox(
            HousePlanData plan,
            bool vertical,
            int line,
            float runStart,
            float runEnd,
            float wallThickness,
            float wallHeight)
        {
            var centreAlongRun = (runStart + runEnd) * 0.5f * plan.cellSize;
            var length = (runEnd - runStart) * plan.cellSize;
            var y = plan.StoreyBaseLocalY(0) + wallHeight * 0.5f;

            if (vertical)
            {
                return new HouseBox
                {
                    center = new Vector3(
                        plan.originLocal.x + line * plan.cellSize,
                        y,
                        plan.originLocal.z + centreAlongRun),
                    size = new Vector3(wallThickness, wallHeight, length),
                };
            }

            return new HouseBox
            {
                center = new Vector3(
                    plan.originLocal.x + centreAlongRun,
                    y,
                    plan.originLocal.z + line * plan.cellSize),
                size = new Vector3(length, wallHeight, wallThickness),
            };
        }
    }

    /// <summary>
    ///     Index-only lookup over the parallel arrays a <c>HouseWallEdgeBlockers</c> stores. Kept free of Unity
    ///     component types so the index contract can be tested offline.
    /// </summary>
    public static class HouseWallEdgeIndexLookup
    {
        /// <summary>
        ///     Appends the collider indices for <paramref name="edgeIndex"/> in stored order and returns how many
        ///     were appended. A door edge returns both of its side colliders.
        /// </summary>
        public static int GetColliders(int[] edgeIndices, int edgeIndex, List<int> results)
        {
            if (edgeIndices == null || results == null) return 0;

            var added = 0;
            for (var i = 0; i < edgeIndices.Length; i++)
            {
                if (edgeIndices[i] != edgeIndex) continue;
                results.Add(i);
                added++;
            }

            return added;
        }

        /// <summary>Reads the edge index and part stored for one collider slot.</summary>
        public static bool TryGetPart(
            int[] edgeIndices, byte[] parts, int colliderIndex, out int edgeIndex, out char part)
        {
            edgeIndex = -1;
            part = HouseWallEdges.WholeEdgePart;
            if (edgeIndices == null || parts == null) return false;
            if (colliderIndex < 0 || colliderIndex >= edgeIndices.Length || colliderIndex >= parts.Length)
                return false;

            edgeIndex = edgeIndices[colliderIndex];
            part = (char)parts[colliderIndex];
            return true;
        }
    }
}
