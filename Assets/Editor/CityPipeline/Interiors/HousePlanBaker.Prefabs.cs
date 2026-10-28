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

            var result = HousePlanExtractor.Extract(walk.Parts, walk.Rooms);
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
}
#endif
