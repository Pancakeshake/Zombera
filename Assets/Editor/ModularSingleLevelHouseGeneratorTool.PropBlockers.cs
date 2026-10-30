// Box-collider pass for interior props. The prop prefabs ship with no colliders at any level, so the player
// walks through them. For every placed prop root this adds ONE BoxCollider sized to the combined renderer
// bounds in the ROOT's local space; props already blocked, too small to matter, or on the NavMesh blocker
// layer are left alone. Called from PlaceInteriorProps right after the container stamp.
//
// The same pass also marks large GROUND-storey props with a PropNavBlocker. A placed building is a proxy whose
// prop colliders are stripped, so the bake needs a marker it can turn into a bare layer-7 box on the proxy;
// see BuildingProxyBaker.NavBlockers.cs.

#if UNITY_EDITOR
using System.Collections.Generic;
using UnityEngine;
using Zombera.Interiors;
using Zombera.Inventory;

namespace Zombera.Editor
{
    public static partial class ModularSingleLevelHouseGeneratorTool
    {
        private struct PropBlockerStats
        {
            internal int Props;
            internal int WithCollider;
            internal int Added;
            internal int SkippedSize;
            internal int SkippedLayer7;
            internal int NavBlockers;
            internal int SkippedNavDoorway;
            internal int SkippedNavStorey;
            internal int SkippedNavSize;

            internal void Add(in PropBlockerStats other)
            {
                Props += other.Props;
                WithCollider += other.WithCollider;
                Added += other.Added;
                SkippedSize += other.SkippedSize;
                SkippedLayer7 += other.SkippedLayer7;
                NavBlockers += other.NavBlockers;
                SkippedNavDoorway += other.SkippedNavDoorway;
                SkippedNavStorey += other.SkippedNavStorey;
                SkippedNavSize += other.SkippedNavSize;
            }
        }

        /// <summary>A prop this close above a floor still belongs to that storey (wall-mounted cases).</summary>
        private const float PropStoreyEpsilon = 0.05f;

        private static PropBlockerStats _propBlockerBatch;

        private static void BeginPropBlockerBatch() => _propBlockerBatch = default;

        private static void PlacePropBlockers(GenerationContext context, GameObject houseRoot)
        {
            if (houseRoot == null) return;

            var clearances = BuildGroundClearanceRects(context);
            var stats = default(PropBlockerStats);
            var root = houseRoot.transform;
            var tags = houseRoot.GetComponentsInChildren<HousePropTag>(true);
            for (var i = 0; i < tags.Length; i++)
            {
                var tag = tags[i];
                if (tag == null) continue;

                stats.Props++;
                ApplyPropBlocker(context, root, tag.gameObject, clearances, ref stats);
            }

            _propBlockerBatch.Add(in stats);
            Debug.Log("[Modular Building] prop blockers " + FormatPropBlockerColumns(in stats));
        }

        private static void ApplyPropBlocker(
            GenerationContext context,
            Transform houseRoot,
            GameObject prop,
            PropBlockerRect[] clearances,
            ref PropBlockerStats stats)
        {
            var hasRenderer = TryMeasureRootLocalBounds(prop.transform, out var localBounds);
            var facts = new PropBlockerFacts(
                ToRulesBounds(localBounds), hasRenderer, HasAnyCollider(prop), prop.layer);

            switch (PropBlockerRules.Decide(in facts))
            {
                case PropBlockerAction.SkipAlreadyBlocked:
                    stats.WithCollider++;
                    break;
                case PropBlockerAction.SkipNavMeshLayer:
                    stats.SkippedLayer7++;
                    break;
                case PropBlockerAction.SkipTooSmall:
                    stats.SkippedSize++;
                    break;
                case PropBlockerAction.AddBox:
                    AddBoxCollider(prop, localBounds);
                    stats.Added++;
                    break;
            }

            // Independent of the Default-layer box above: the proxy strips EVERY collider, including one a
            // leased prop already carried, so an already-blocked source prop still needs its NavMesh marker.
            ApplyNavBlocker(context, houseRoot, prop, localBounds, hasRenderer, clearances, ref stats);
        }

        private static void ApplyNavBlocker(
            GenerationContext context,
            Transform houseRoot,
            GameObject prop,
            Bounds localBounds,
            bool hasRenderer,
            PropBlockerRect[] clearances,
            ref PropBlockerStats stats)
        {
            if (!hasRenderer) return;

            var storey = ResolvePropStorey(context, houseRoot, prop.transform);
            MeasureNavFootprint(prop.transform, houseRoot, in localBounds,
                out var footprint, out var sizeX, out var sizeY, out var sizeZ);

            var facts = new PropNavBlockerFacts(
                hasRenderer, storey, sizeX, sizeY, sizeZ,
                footprint.Grow(PropBlockerRules.AgentRadiusMeters), clearances);

            switch (PropBlockerRules.DecideNavBlocker(in facts))
            {
                case PropNavBlockerAction.SkipStorey:
                    stats.SkippedNavStorey++;
                    break;
                case PropNavBlockerAction.SkipSize:
                    stats.SkippedNavSize++;
                    break;
                case PropNavBlockerAction.SkipClearance:
                    // Doorways and stairs share this bucket: both are "the agent must walk through here".
                    stats.SkippedNavDoorway++;
                    break;
                case PropNavBlockerAction.AddBlocker:
                    MarkNavBlocker(prop, localBounds);
                    stats.NavBlockers++;
                    break;
            }
        }

        private static void MarkNavBlocker(GameObject prop, in Bounds localBounds)
        {
            var marker = prop.GetComponent<PropNavBlocker>();
            if (marker == null)
                marker = prop.AddComponent<PropNavBlocker>();

            marker.SetLocalBounds(localBounds.center, localBounds.size);
        }

        /// <summary>
        ///     GROUND STOREY IS THE PROP'S OWN Y, not the container it was placed under: the scatter, the
        ///     authored layouts and the palette all file furniture under different roots, and the floor Y is
        ///     the only signal they share. A prop up to one storey above a floor still belongs to it, which
        ///     keeps a wall-mounted ground-floor cabinet on storey 0.
        /// </summary>
        private static int ResolvePropStorey(
            GenerationContext context, Transform houseRoot, Transform prop)
        {
            if (context == null || context.Plan == null || context.Plan.FloorRoomPlans.Count == 0)
                return 0;

            var localY = houseRoot.InverseTransformPoint(prop.position).y;
            var storey = 0;
            var floors = context.Plan.FloorRoomPlans;
            for (var i = 0; i < floors.Count; i++)
            {
                if (floors[i].FloorY <= localY + PropStoreyEpsilon)
                    storey = floors[i].Level;
            }

            return storey;
        }

        /// <summary>
        ///     The prop's renderer bounds as a yawed XZ box in the house root's local space. Sizes are scaled
        ///     by the prop's own axis lengths, so a scaled prop is judged on its shipped footprint rather than
        ///     on its prefab-space one. The FOOTPRINT uses the bake's thickened X/Z sizes; the size thresholds
        ///     are still judged on the raw sizes.
        /// </summary>
        private static void MeasureNavFootprint(
            Transform prop, Transform houseRoot, in Bounds localBounds,
            out PropBlockerRect footprint, out float sizeX, out float sizeY, out float sizeZ)
        {
            var axisX = houseRoot.InverseTransformVector(prop.TransformVector(Vector3.right));
            var axisY = houseRoot.InverseTransformVector(prop.TransformVector(Vector3.up));
            var axisZ = houseRoot.InverseTransformVector(prop.TransformVector(Vector3.forward));
            sizeX = localBounds.size.x * axisX.magnitude;
            sizeY = localBounds.size.y * axisY.magnitude;
            sizeZ = localBounds.size.z * axisZ.magnitude;

            PropBlockerRules.BakedSize(sizeX, sizeY, sizeZ, out var bakedX, out _, out var bakedZ);
            var center = houseRoot.InverseTransformPoint(prop.TransformPoint(localBounds.center));
            var yaw = (Quaternion.Inverse(houseRoot.rotation) * prop.rotation).eulerAngles.y;
            footprint = PropBlockerRect.FromYaw(center.x, center.z, bakedX, bakedZ, yaw);
        }

        // ── Ground-storey keep-clear volumes ───────────────────────────────

        private static PropBlockerRect[] BuildGroundClearanceRects(GenerationContext context)
        {
            if (context == null || context.Plan == null)
                return System.Array.Empty<PropBlockerRect>();

            var clearances = new List<PropBlockerRect>(16);
            var origin = GetFloorOriginOffset(context, 0);

            AddPerimeterDoorClearances(context.Plan, clearances);
            AddInteriorDoorClearances(context.Plan, origin, clearances);
            AddArchClearances(context.Plan, origin, clearances);
            AddStairClearances(context, clearances);

            return clearances.ToArray();
        }

        private static void AddPerimeterDoorClearances(
            GenerationPlan plan, List<PropBlockerRect> clearances)
        {
            for (var i = 0; i < plan.PerimeterWallPlans.Count; i++)
            {
                var wallPlan = plan.PerimeterWallPlans[i];
                if (wallPlan.Level != 0) continue;

                for (var s = 0; s < wallPlan.Segments.Count; s++)
                {
                    var segment = wallPlan.Segments[s];
                    if (!segment.IsDoor) continue;

                    // A doorway is a whole cell of missing wall (see Joints.cs), so the kit opening is
                    // CellSize. The clearance is centred on the wall plane and reaches 0.9 m to each side.
                    clearances.Add(PropBlockerRect.DoorClearance(
                        segment.Segment.Position.x, segment.Segment.Position.z,
                        segment.Segment.Rotation.eulerAngles.y, CellSize));
                }
            }
        }

        private static void AddInteriorDoorClearances(
            GenerationPlan plan, Vector3 origin, List<PropBlockerRect> clearances)
        {
            for (var i = 0; i < plan.FloorRoomPlans.Count; i++)
            {
                var floorPlan = plan.FloorRoomPlans[i];
                if (floorPlan.Level != 0) continue;

                for (var w = 0; w < floorPlan.InteriorWalls.Count; w++)
                {
                    var wall = floorPlan.InteriorWalls[w];
                    if (!wall.IsDoorway) continue;

                    var center = wall.Segment.Position + origin;
                    clearances.Add(PropBlockerRect.DoorClearance(
                        center.x, center.z, wall.Segment.Rotation.eulerAngles.y, CellSize));
                }
            }
        }

        private static void AddArchClearances(
            GenerationPlan plan, Vector3 origin, List<PropBlockerRect> clearances)
        {
            for (var i = 0; i < plan.FloorRoomPlans.Count; i++)
            {
                var floorPlan = plan.FloorRoomPlans[i];
                if (floorPlan.Level != 0) continue;

                for (var a = 0; a < floorPlan.ArchSpans.Count; a++)
                {
                    var span = floorPlan.ArchSpans[a];
                    var run = span.Rotation * Vector3.right;
                    var center = span.Position + run * ((span.Tiles - 1) * CellSize * 0.5f) + origin;
                    clearances.Add(PropBlockerRect.DoorClearance(
                        center.x, center.z, span.Rotation.eulerAngles.y, span.Tiles * CellSize));
                }
            }
        }

        /// <summary>
        ///     Foot and top of every ground-to-first stair. The foot is converted in the LOWER floor's frame
        ///     and the top in the UPPER floor's. They coincide unless skyscraper shrink offsets pull the two
        ///     frames apart, and the upper one is the cell PlaceStairs pivots the prefab on.
        /// </summary>
        private static void AddStairClearances(
            GenerationContext context, List<PropBlockerRect> clearances)
        {
            var transitions = context.Plan.StairTransitions;
            for (var i = 0; i < transitions.Length; i++)
            {
                var transition = transitions[i];
                if (transition.LowerLevel != 0) continue;

                AddStairSquare(transition, GetFloorOriginOffset(context, transition.LowerLevel), clearances);
                AddStairSquare(transition, GetFloorOriginOffset(context, transition.LowerLevel + 1), clearances);
            }
        }

        private static void AddStairSquare(
            in StairTransition transition, Vector3 origin, List<PropBlockerRect> clearances)
        {
            clearances.Add(PropBlockerRect.StairClearance(
                transition.Ix * CellSize + origin.x,
                transition.Iz * CellSize + origin.z));
        }

        // ── Existing c46b collider helpers ─────────────────────────────────

        private static bool HasAnyCollider(GameObject prop) =>
            prop.GetComponentsInChildren<Collider>(true).Length > 0;

        private static void AddBoxCollider(GameObject prop, Bounds localBounds)
        {
            var box = prop.AddComponent<BoxCollider>();
            box.center = localBounds.center;
            box.size = localBounds.size;
        }

        private static PropBlockerBounds ToRulesBounds(Bounds bounds) =>
            new(bounds.center.x, bounds.center.y, bounds.center.z,
                bounds.size.x, bounds.size.y, bounds.size.z);

        /// <summary>
        ///     Unions every child renderer's bounds into the prop ROOT's local space. A world AABB would
        ///     inflate with the prop's rotation, so the union is built from renderer-local corners instead.
        /// </summary>
        private static bool TryMeasureRootLocalBounds(Transform root, out Bounds bounds)
        {
            bounds = default;
            var renderers = root.GetComponentsInChildren<Renderer>(true);
            if (renderers.Length == 0) return false;

            var toRoot = root.worldToLocalMatrix;
            var min = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue);
            var max = new Vector3(float.MinValue, float.MinValue, float.MinValue);

            for (var i = 0; i < renderers.Length; i++)
            {
                var renderer = renderers[i];
                if (renderer == null) continue;

                var local = renderer.localBounds;
                var toRootFromRenderer = toRoot * renderer.transform.localToWorldMatrix;
                for (var corner = 0; corner < 8; corner++)
                {
                    var point = new Vector3(
                        (corner & 1) == 0 ? local.min.x : local.max.x,
                        (corner & 2) == 0 ? local.min.y : local.max.y,
                        (corner & 4) == 0 ? local.min.z : local.max.z);
                    var inRoot = toRootFromRenderer.MultiplyPoint3x4(point);
                    min = Vector3.Min(min, inRoot);
                    max = Vector3.Max(max, inRoot);
                }
            }

            if (min.x > max.x) return false;
            bounds.SetMinMax(min, max);
            return true;
        }

        private static string FormatPropBlockerColumns(in PropBlockerStats stats) =>
            "props=" + stats.Props
            + " withCollider=" + stats.WithCollider
            + " added=" + stats.Added
            + " skippedSize=" + stats.SkippedSize
            + " skippedLayer7=" + stats.SkippedLayer7
            + " navBlockers=" + stats.NavBlockers
            + " navSkippedDoorway=" + stats.SkippedNavDoorway
            + " navSkippedStorey=" + stats.SkippedNavStorey
            + " navSkippedSize=" + stats.SkippedNavSize;

        private static string FormatRegenerateTotals(int total, int ok, int failed, int unmatched) =>
            "totals=" + total + " ok=" + ok + " failed=" + failed + " unmatched=" + unmatched
            + " " + FormatPropBlockerColumns(in _propBlockerBatch);

        private static string FormatRegenerateSummary(
            bool dryRun, int total, int ok, int failed, int unmatched, bool wrote)
        {
            var summary = (dryRun ? "regenerate-in-place dry-run" : "regenerate-in-place")
                          + " total=" + total + " ok=" + ok + " failed=" + failed
                          + " unmatched=" + unmatched + " "
                          + FormatPropBlockerColumns(in _propBlockerBatch);
            return wrote
                ? summary + " -> " + RegenerateReportRelativePath
                : summary + " (report write failed)";
        }
    }
}
#endif
