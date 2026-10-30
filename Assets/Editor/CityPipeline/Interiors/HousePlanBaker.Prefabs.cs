// Prefab-side half of HousePlanBaker: one DFS walk produces the root-local HousePartRecords and RoomVolume records
// the pure extractor consumes, plus the transforms that share that exact order (chunk splitting indexes into both).
// The coordinate rules mirror AgentScripts/HouseInteriorProbe.cs, which produced the committed real-data fixtures.

#if UNITY_EDITOR
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using Zombera.BuildingSystem;
using Zombera.Data;
using Zombera.Interiors;

namespace Zombera.World.City.Editor.Interiors
{
    public static partial class HousePlanBaker
    {
        private static bool TryExtract(
            GameObject contents, out HousePrefabWalk walk, out HousePlanData plan, out string reason)
        {
            plan = null;
            reason = null;
            walk = HousePrefabWalker.Collect(contents);

            var result = HousePlanExtractor.Extract(walk.Parts, walk.Rooms, walk.PartEdges);
            if (result.plan == null)
            {
                reason = "extractor produced no plan";
                return false;
            }

            var invalid = result.plan.Validate();
            if (invalid != null)
            {
                reason = "invalid plan: " + invalid;
                return false;
            }

            if (result.unmatchedParts > 0)
            {
                reason = "unmatchedParts=" + result.unmatchedParts + " " + FirstWarning(result);
                return false;
            }

            plan = result.plan;
            return true;
        }

        private static string FirstWarning(HousePlanExtractResult result) =>
            result.warnings != null && result.warnings.Count > 0 ? result.warnings[0] : string.Empty;
    }

    /// <summary>One prefab's extractor inputs, kept aligned by DFS index.</summary>
    internal sealed class HousePrefabWalk
    {
        internal readonly List<HousePartRecord> Parts = new(256);
        internal readonly List<Transform> Transforms = new(256);
        internal readonly List<HouseRoomRecord> Rooms = new(16);

        /// <summary>Ground-storey wall part -> plan edge, filled by the extractor for the chunk tagger.</summary>
        internal readonly List<HousePartEdge> PartEdges = new(256);
    }

    /// <summary>Walks a prefab hierarchy in hierarchy order and projects it into root-local records.</summary>
    internal static class HousePrefabWalker
    {
        internal static HousePrefabWalk Collect(GameObject contents)
        {
            var walk = new HousePrefabWalk();
            if (contents == null) return walk;

            var root = contents.transform;
            var inverseRootRotation = Quaternion.Inverse(root.rotation);
            var stack = new Stack<(Transform transform, string path)>(64);
            PushChildren(root, string.Empty, stack);

            while (stack.Count > 0)
            {
                var (transform, path) = stack.Pop();
                walk.Transforms.Add(transform);
                walk.Parts.Add(new HousePartRecord
                {
                    path = path,
                    localPosition = root.InverseTransformPoint(transform.position),
                    localRotation = inverseRootRotation * transform.rotation,
                    hasDoorController = transform.GetComponent<DoorController>() != null,
                });
                PushChildren(transform, path, stack);
            }

            CollectRooms(root, walk.Rooms);
            return walk;
        }

        /// <summary>The same DFS order as <see cref="Collect"/>, without building the record list.</summary>
        internal static List<Transform> CollectTransforms(Transform root)
        {
            var transforms = new List<Transform>(256);
            if (root == null) return transforms;

            var stack = new Stack<Transform>(64);
            for (var i = root.childCount - 1; i >= 0; i--) stack.Push(root.GetChild(i));
            while (stack.Count > 0)
            {
                var current = stack.Pop();
                transforms.Add(current);
                for (var i = current.childCount - 1; i >= 0; i--) stack.Push(current.GetChild(i));
            }

            return transforms;
        }

        private static void PushChildren(
            Transform parent, string path, Stack<(Transform transform, string path)> stack)
        {
            for (var i = parent.childCount - 1; i >= 0; i--)
            {
                var child = parent.GetChild(i);
                stack.Push((child, path.Length == 0 ? child.name : path + "/" + child.name));
            }
        }

        private static void CollectRooms(Transform root, List<HouseRoomRecord> rooms)
        {
            var volumes = root.GetComponentsInChildren<RoomVolume>(true);
            for (var i = 0; i < volumes.Length; i++)
            {
                var volume = volumes[i];
                if (volume == null) continue;
                rooms.Add(new HouseRoomRecord
                {
                    roomName = volume.roomName,
                    floorIndex = volume.floorIndex,
                    boundsMin = volume.boundsMin,
                    boundsMax = volume.boundsMax,
                });
            }
        }
    }

    /// <summary>
    ///     Which chunk wall roots carry a <see cref="HouseWallEdge"/>, plus the per-house counts the bake summary
    ///     reports. Only ground-storey edges whose final kind still blocks (Solid/Window/Door) are tagged.
    /// </summary>
    internal sealed class HouseWallEdgePlan
    {
        private readonly Dictionary<int, int> _edgeByPart = new();

        /// <summary>Wall roots actually tagged while saving the ground-storey chunk.</summary>
        internal int Tagged;

        /// <summary>Destructible wall pieces the extractor mapped to no edge.</summary>
        internal int Unmapped0;

        /// <summary>Destructible wall pieces the extractor mapped to more than one edge.</summary>
        internal int Multi;

        internal static HouseWallEdgePlan Build(HousePrefabWalk walk, HousePlanData plan)
        {
            var result = new HouseWallEdgePlan();
            if (walk == null || plan == null) return result;

            var mapped = CollectMapped(walk.PartEdges, out var unmapped);
            foreach (var partIndex in unmapped)
            {
                if (mapped.ContainsKey(partIndex)) continue;
                if (HasStructureHealth(walk, partIndex)) result.Unmapped0++;
            }

            foreach (var pair in mapped) AddMappedPart(walk, plan, pair.Key, pair.Value, result);
            return result;
        }

        /// <summary>True when saving this unit root should add the tag, with its edge index.</summary>
        internal bool TryGetEdge(int partIndex, out int edgeIndex) =>
            _edgeByPart.TryGetValue(partIndex, out edgeIndex);

        internal void MarkTagged() => Tagged++;

        private static Dictionary<int, List<HousePartEdge>> CollectMapped(
            List<HousePartEdge> parts, out HashSet<int> unmapped)
        {
            var mapped = new Dictionary<int, List<HousePartEdge>>();
            unmapped = new HashSet<int>();
            if (parts == null) return mapped;

            for (var i = 0; i < parts.Count; i++)
            {
                var part = parts[i];
                if (part.EdgeIndex < 0)
                {
                    unmapped.Add(part.PartIndex);
                    continue;
                }

                if (!mapped.TryGetValue(part.PartIndex, out var edges))
                {
                    edges = new List<HousePartEdge>(1);
                    mapped[part.PartIndex] = edges;
                }

                if (!HasEdge(edges, part.EdgeIndex)) edges.Add(part);
            }

            return mapped;
        }

        private static bool HasEdge(List<HousePartEdge> edges, int edgeIndex)
        {
            for (var i = 0; i < edges.Count; i++)
                if (edges[i].EdgeIndex == edgeIndex) return true;
            return false;
        }

        private static void AddMappedPart(
            HousePrefabWalk walk,
            HousePlanData plan,
            int partIndex,
            List<HousePartEdge> edges,
            HouseWallEdgePlan result)
        {
            if (edges.Count == 0) return;
            if (edges.Count > 1)
            {
                if (HasStructureHealth(walk, partIndex)) result.Multi++;
                return;
            }

            var edge = edges[0];
            if (!IsBlockingKind(edge.Kind)) return;
            if (!IsBlockingGroundEdge(plan, edge.EdgeIndex)) return;
            result._edgeByPart[partIndex] = edge.EdgeIndex;
        }

        private static bool IsBlockingKind(HouseEdgeKind kind) =>
            kind == HouseEdgeKind.Solid || kind == HouseEdgeKind.Window || kind == HouseEdgeKind.Door;

        private static bool IsBlockingGroundEdge(HousePlanData plan, int edgeIndex)
        {
            if (!HouseWallEdges.TryDecode(plan, edgeIndex, out var vertical, out var line, out var span))
                return false;

            var kind = vertical ? plan.GetVEdge(0, line, span) : plan.GetHEdge(0, line, span);
            return IsBlockingKind(kind);
        }

        /// <summary>
        ///     The piece itself or any child: a window's StructureHealth lives on its pane, while the tag belongs
        ///     on the wall root that owns the edge.
        /// </summary>
        private static bool HasStructureHealth(HousePrefabWalk walk, int partIndex)
        {
            if (partIndex < 0 || partIndex >= walk.Transforms.Count) return false;
            var transform = walk.Transforms[partIndex];
            return transform != null && transform.GetComponentInChildren<StructureHealth>(true) != null;
        }
    }
}
#endif
