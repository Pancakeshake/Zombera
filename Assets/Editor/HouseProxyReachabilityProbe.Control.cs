// HouseProxyReachabilityProbe.Control.cs
// Control half of HouseProxyReachabilityProbe: bakes the "open" pass, then a "sealed" pass that adds Not-Walkable boxes
// across every exterior ground-storey opening (Door, Arch, or None). Owns the sealing-box rule, the NavMesh bake /
// removal helpers and the per-pass measurement; the probe lifecycle and reporting stay in the primary file.
//
// Exterior opening rule (the control's definition): a storey-0 plan edge with exactly one occupied neighbouring cell
// (HousePlanData.IsExteriorVEdge / IsExteriorHEdge, i.e. XOR occupancy, so exactly one side is inside) whose kind is
// Door, Arch, or None. Solid and Window edges are already closed by the blocker, so they are not openings.

#if UNITY_EDITOR
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.AI;
using Zombera.Interiors;

namespace Zombera.Editor
{
    public static partial class HouseProxyReachabilityProbe
    {
        /// <summary>Matches StreamedCityProxyGeometryHelper.PlanBlocker: 0.2 m thick, full storey height.</summary>
        private const float SealThickness = 0.2f;

        private static bool TryMeasurePasses(
            GameObject prefab, HousePlanData plan, MeshCollider blocker,
            out ProbeResult result, out string error)
        {
            result = default;
            error = null;
            var hasDoor = TryResolveFrontDoor(plan, out var doorStart, out var edge);
            var input = new PassInput
            {
                Plan = plan,
                Blocker = blocker,
                BlockerMatrix = prefab.transform.worldToLocalMatrix * blocker.transform.localToWorldMatrix,
                Settings = NavMesh.GetSettingsByID(0),
                Bounds = ResolveBounds(plan),
                HasDoor = hasDoor,
                DoorStart = doorStart,
            };

            if (!TryMeasureOpen(input, out var open, out var start, out error)) return false;

            var seals = BuildSealingBoxes(plan);
            if (!TryMeasureSealed(input, seals, start, out var sealedReachable, out error)) return false;

            result = new ProbeResult(CountOccupied(plan), open, sealedReachable, seals.Count, edge);
            return true;
        }

        private static bool TryMeasureOpen(
            PassInput input, out int reachable, out Vector3 start, out string error)
        {
            reachable = 0;
            start = Vector3.zero;
            error = null;
            var sources = BuildSources(input.Plan, input.Blocker, input.BlockerMatrix, null);
            if (!TryAddNavMesh(input.Settings, sources, input.Bounds, out var data, out var instance, out error))
                return false;

            try
            {
                start = input.HasDoor ? ResolveStart(input.DoorStart) : Vector3.zero;
                reachable = CountReachable(input.Plan, input.HasDoor, start);
                return true;
            }
            finally
            {
                RemoveNavMesh(data, instance);
            }
        }

        private static bool TryMeasureSealed(
            PassInput input, List<HouseBox> seals, Vector3 start, out int reachable, out string error)
        {
            reachable = 0;
            error = null;
            var sources = BuildSources(input.Plan, input.Blocker, input.BlockerMatrix, seals);
            if (!TryAddNavMesh(input.Settings, sources, input.Bounds, out var data, out var instance, out error))
                return false;

            try
            {
                reachable = CountReachable(input.Plan, input.HasDoor, start);
                return true;
            }
            finally
            {
                RemoveNavMesh(data, instance);
            }
        }

        private static bool TryAddNavMesh(
            NavMeshBuildSettings settings, List<NavMeshBuildSource> sources, Bounds bounds,
            out NavMeshData data, out NavMeshDataInstance instance, out string error)
        {
            data = NavMeshBuilder.BuildNavMeshData(settings, sources, bounds, Vector3.zero, Quaternion.identity);
            instance = default;
            error = null;
            if (data == null)
            {
                error = "NavMeshBuilder returned no data";
                return false;
            }

            instance = NavMesh.AddNavMeshData(data);
            return true;
        }

        private static void RemoveNavMesh(NavMeshData data, NavMeshDataInstance instance)
        {
            if (instance.valid) NavMesh.RemoveNavMeshData(instance);
            UnityEngine.Object.DestroyImmediate(data);
        }

        // ---------------------------------------------------------------- sealing boxes

        /// <summary>
        /// Every exterior storey-0 edge that is a gap in the wall: Door, Arch, or None. A box mirrors the blocker's
        /// wall box (0.2 m thick, full storey height, one cell long) so the seal is the same geometry that should
        /// already keep a path inside.
        /// </summary>
        private static List<HouseBox> BuildSealingBoxes(HousePlanData plan)
        {
            var boxes = new List<HouseBox>();
            if (plan == null) return boxes;

            AddVerticalSeals(plan, boxes);
            AddHorizontalSeals(plan, boxes);
            return boxes;
        }

        private static void AddVerticalSeals(HousePlanData plan, List<HouseBox> boxes)
        {
            for (var line = 0; line <= plan.width; line++)
            {
                for (var z = 0; z < plan.depth; z++)
                {
                    if (!IsSealingVEdge(plan, line, z)) continue;
                    boxes.Add(VerticalSeal(plan, line, z));
                }
            }
        }

        private static void AddHorizontalSeals(HousePlanData plan, List<HouseBox> boxes)
        {
            for (var line = 0; line <= plan.depth; line++)
            {
                for (var x = 0; x < plan.width; x++)
                {
                    if (!IsSealingHEdge(plan, line, x)) continue;
                    boxes.Add(HorizontalSeal(plan, line, x));
                }
            }
        }

        private static bool IsSealingVEdge(HousePlanData plan, int line, int z) =>
            plan.IsExteriorVEdge(0, line, z) && IsGap(plan.GetVEdge(0, line, z));

        private static bool IsSealingHEdge(HousePlanData plan, int line, int x) =>
            plan.IsExteriorHEdge(0, line, x) && IsGap(plan.GetHEdge(0, line, x));

        private static bool IsGap(HouseEdgeKind kind) =>
            kind == HouseEdgeKind.Door || kind == HouseEdgeKind.Arch || kind == HouseEdgeKind.None;

        private static HouseBox VerticalSeal(HousePlanData plan, int line, int z) => new()
        {
            center = new Vector3(
                plan.originLocal.x + line * plan.cellSize,
                plan.StoreyBaseLocalY(0) + plan.storeyHeight * 0.5f,
                plan.originLocal.z + (z + 0.5f) * plan.cellSize),
            size = new Vector3(SealThickness, plan.storeyHeight, plan.cellSize),
        };

        private static HouseBox HorizontalSeal(HousePlanData plan, int line, int x) => new()
        {
            center = new Vector3(
                plan.originLocal.x + (x + 0.5f) * plan.cellSize,
                plan.StoreyBaseLocalY(0) + plan.storeyHeight * 0.5f,
                plan.originLocal.z + line * plan.cellSize),
            size = new Vector3(plan.cellSize, plan.storeyHeight, SealThickness),
        };

        // ---------------------------------------------------------------- navmesh sources

        private static List<NavMeshBuildSource> BuildSources(
            HousePlanData plan, MeshCollider blocker, Matrix4x4 blockerMatrix, List<HouseBox> seals)
        {
            var sources = new List<NavMeshBuildSource>(2 + (seals != null ? seals.Count : 0))
            {
                BuildFloorSource(plan),
                BuildBlockerSource(blocker, blockerMatrix),
            };

            if (seals == null) return sources;
            for (var i = 0; i < seals.Count; i++)
                sources.Add(BuildSealSource(seals[i], blockerMatrix));
            return sources;
        }

        /// <summary>One walkable slab over the footprint plus the margin; its top face is the y = 0 plane.</summary>
        private static NavMeshBuildSource BuildFloorSource(HousePlanData plan)
        {
            var width = plan.width * plan.cellSize;
            var depth = plan.depth * plan.cellSize;
            var centre = new Vector3(
                plan.originLocal.x + width * 0.5f,
                -FloorThickness * 0.5f,
                plan.originLocal.z + depth * 0.5f);

            return new NavMeshBuildSource
            {
                shape = NavMeshBuildSourceShape.Box,
                size = new Vector3(width + 2f * Margin, FloorThickness, depth + 2f * Margin),
                area = WalkableArea,
                transform = Matrix4x4.Translate(centre),
            };
        }

        /// <summary>The blocker mesh in building-root space; area 1 keeps paths from crossing it.</summary>
        private static NavMeshBuildSource BuildBlockerSource(MeshCollider blocker, Matrix4x4 blockerMatrix)
        {
            return new NavMeshBuildSource
            {
                shape = NavMeshBuildSourceShape.Mesh,
                sourceObject = blocker.sharedMesh,
                area = BlockedArea,
                transform = blockerMatrix,
            };
        }

        /// <summary>A seal box authored in plan-local space, placed by the same root-local matrix as the blocker.</summary>
        private static NavMeshBuildSource BuildSealSource(HouseBox box, Matrix4x4 blockerMatrix)
        {
            return new NavMeshBuildSource
            {
                shape = NavMeshBuildSourceShape.Box,
                size = box.size,
                area = BlockedArea,
                transform = blockerMatrix * Matrix4x4.Translate(box.center),
            };
        }

        private static Bounds ResolveBounds(HousePlanData plan)
        {
            var width = plan.width * plan.cellSize;
            var depth = plan.depth * plan.cellSize;

            // Shifted down by the slab thickness so the walkable slab is strictly inside the bake bounds;
            // the top 0.2 m of a 6 m region is above every ground-storey wall.
            var centre = new Vector3(
                plan.originLocal.x + width * 0.5f,
                BoundsHeight * 0.5f - FloorThickness,
                plan.originLocal.z + depth * 0.5f);
            return new Bounds(centre, new Vector3(width + 2f * Margin, BoundsHeight, depth + 2f * Margin));
        }

        // ---------------------------------------------------------------- measuring

        private static int CountOccupied(HousePlanData plan)
        {
            var cells = 0;
            for (var z = 0; z < plan.depth; z++)
            {
                for (var x = 0; x < plan.width; x++)
                {
                    if (plan.IsOccupied(0, x, z)) cells++;
                }
            }

            return cells;
        }

        private static int CountReachable(HousePlanData plan, bool hasDoor, Vector3 start)
        {
            if (!hasDoor) return 0;

            var reachable = 0;
            var path = new NavMeshPath();
            for (var z = 0; z < plan.depth; z++)
            {
                for (var x = 0; x < plan.width; x++)
                {
                    if (plan.IsOccupied(0, x, z) && IsReachable(plan, x, z, start, path)) reachable++;
                }
            }

            return reachable;
        }

        private static bool IsReachable(
            HousePlanData plan, int x, int z, Vector3 start, NavMeshPath path)
        {
            var centre = plan.CellCentreLocal(0, x, z);
            if (!NavMesh.SamplePosition(centre, out var hit, SampleRadius, WalkableMask)) return false;
            if (!NavMesh.CalculatePath(start, hit.position, WalkableMask, path)) return false;
            return path.status == NavMeshPathStatus.PathComplete;
        }

        private static Vector3 ResolveStart(Vector3 raw) =>
            NavMesh.SamplePosition(raw, out var hit, SampleRadius, WalkableMask) ? hit.position : raw;

        private sealed class PassInput
        {
            internal HousePlanData Plan;
            internal MeshCollider Blocker;
            internal Matrix4x4 BlockerMatrix;
            internal NavMeshBuildSettings Settings;
            internal Bounds Bounds;
            internal bool HasDoor;
            internal Vector3 DoorStart;
        }
    }
}
#endif
