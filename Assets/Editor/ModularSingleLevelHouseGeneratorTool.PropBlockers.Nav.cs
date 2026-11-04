// Ground-storey NavMesh marker pass: candidate collection, the descending-footprint order, and the C4
// reachability guard that refuses a hole which would cut a door, stair or room off from the main door.

#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using UnityEngine;
using Zombera.Interiors;

namespace Zombera.Editor
{
    public static partial class ModularSingleLevelHouseGeneratorTool
    {
        private readonly struct NavBlockerCandidate
        {
            internal readonly GameObject Prop;
            internal readonly Bounds LocalBounds;
            internal readonly PropNavBlockerFacts Facts;
            internal readonly PropBlockerRect Footprint;
            internal readonly float Area;

            internal NavBlockerCandidate(
                GameObject prop, in Bounds localBounds, in PropNavBlockerFacts facts,
                in PropBlockerRect footprint, float area)
            {
                Prop = prop;
                LocalBounds = localBounds;
                Facts = facts;
                Footprint = footprint;
                Area = area;
            }
        }

        private static bool TryCreateNavCandidate(
            GenerationContext context, Transform houseRoot, GameObject prop,
            PropBlockerRect[] clearances, out NavBlockerCandidate candidate)
        {
            candidate = default;
            if (!TryMeasureRootLocalBounds(prop.transform, out var localBounds)) return false;

            var storey = ResolvePropStorey(context, houseRoot, prop.transform);
            MeasureNavFootprint(prop.transform, houseRoot, in localBounds,
                out var footprint, out var sizeX, out var sizeY, out var sizeZ);
            var underside = MeasureUndersideAboveFloor(context, houseRoot, prop.transform,
                in localBounds, storey);
            var facts = new PropNavBlockerFacts(
                true, storey, sizeX, sizeY, sizeZ, underside,
                footprint.Grow(PropBlockerRules.AgentRadiusMeters), clearances);
            candidate = new NavBlockerCandidate(prop, in localBounds, in facts, in footprint,
                Math.Abs(sizeX) * Math.Abs(sizeZ));
            return true;
        }

        private static float MeasureUndersideAboveFloor(
            GenerationContext context, Transform houseRoot, Transform prop,
            in Bounds localBounds, int storey)
        {
            var bottom = new Vector3(localBounds.center.x, localBounds.min.y, localBounds.center.z);
            var localY = houseRoot.InverseTransformPoint(prop.TransformPoint(bottom)).y;
            return localY - ResolveFloorY(context, storey);
        }

        private static float ResolveFloorY(GenerationContext context, int storey)
        {
            var floors = context != null && context.Plan != null ? context.Plan.FloorRoomPlans : null;
            if (floors == null) return 0f;
            for (var i = 0; i < floors.Count; i++)
                if (floors[i].Level == storey)
                    return floors[i].FloorY;
            return 0f;
        }

        /// <summary>
        ///     Largest footprint first, name as the tie-break. Big furniture is the hole that matters, and
        ///     marking it before a cushion or a tabletop item lets the containment test drop the small one.
        ///     Equal-area candidates still land in one fixed order, so the result is deterministic.
        /// </summary>
        private static void RunNavBlockerPass(
            GenerationContext context, List<NavBlockerCandidate> candidates, ref PropBlockerStats stats)
        {
            candidates.Sort((left, right) =>
            {
                var byArea = right.Area.CompareTo(left.Area);
                return byArea != 0 ? byArea : string.CompareOrdinal(left.Prop.name, right.Prop.name);
            });

            var guard = TryCreateSealGuard(context, out var sealGuard) ? sealGuard : null;
            var marked = new List<PropBlockerRect>(candidates.Count);
            for (var i = 0; i < candidates.Count; i++)
                ApplyNavCandidate(context, candidates[i], guard, marked, ref stats);
        }

        private static void ApplyNavCandidate(
            GenerationContext context, in NavBlockerCandidate candidate,
            PropSealGuard guard, List<PropBlockerRect> marked, ref PropBlockerStats stats)
        {
            switch (PropBlockerRules.DecideNavBlocker(in candidate.Facts))
            {
                case PropNavBlockerAction.SkipStorey:
                    stats.SkippedNavStorey++;
                    return;
                case PropNavBlockerAction.SkipWallMounted:
                    stats.SkippedNavWallMounted++;
                    return;
                case PropNavBlockerAction.SkipSize:
                    stats.SkippedNavSize++;
                    return;
                case PropNavBlockerAction.SkipClearance:
                    // Doorways and stairs share this bucket: both are "the agent must walk through here".
                    stats.SkippedNavDoorway++;
                    return;
            }

            if (IsInsideMarked(in candidate.Footprint, marked))
            {
                stats.SkippedNavContained++;
                return;
            }

            if (guard != null && !guard.CanMark(in candidate.Footprint))
            {
                stats.SkippedNavSealing++;
                return;
            }

            MarkNavBlocker(candidate.Prop, in candidate.LocalBounds);
            marked.Add(candidate.Footprint);
            stats.NavBlockers++;
        }

        private static bool IsInsideMarked(in PropBlockerRect footprint, List<PropBlockerRect> marked)
        {
            for (var i = 0; i < marked.Count; i++)
                if (marked[i].Contains(in footprint))
                    return true;
            return false;
        }

        private static void MarkNavBlocker(GameObject prop, in Bounds localBounds)
        {
            var marker = prop.GetComponent<PropNavBlocker>();
            if (marker == null)
                marker = prop.AddComponent<PropNavBlocker>();
            marker.SetLocalBounds(localBounds.center, localBounds.size);
        }

        // ── C4: required points and the flood guard ─────────────────────────

        private sealed class PropSealGuard
        {
            private readonly PropReachabilityBounds _bounds;
            private readonly PropBlockerRect[] _walls;
            private readonly PropBlockerRect[] _doors;
            private readonly PropReachabilityPoint[] _required;
            private readonly PropReachabilityPoint _mainDoor;
            private readonly List<PropBlockerRect> _marked = new(64);

            internal PropSealGuard(
                in PropReachabilityBounds bounds, PropBlockerRect[] walls, PropBlockerRect[] doors,
                in PropReachabilityPoint mainDoor, PropReachabilityPoint[] required)
            {
                _bounds = bounds;
                _walls = walls;
                _doors = doors;
                _mainDoor = mainDoor;
                _required = required;
            }

            internal bool CanMark(in PropBlockerRect candidate)
            {
                var before = PropReachabilityRules.Evaluate(
                    in _bounds, _walls, _doors, _marked.ToArray(), in _mainDoor, _required);

                _marked.Add(candidate);
                var after = PropReachabilityRules.Evaluate(
                    in _bounds, _walls, _doors, _marked.ToArray(), in _mainDoor, _required);
                _marked.RemoveAt(_marked.Count - 1);

                // A point the plan already seals is not this candidate's fault; only a newly cut-off point
                // refuses the hole. Otherwise one bad room cell would disable the whole pass for a house.
                for (var i = 0; i < after.Count; i++)
                    if (before.IsReachable(i) && !after.IsReachable(i))
                        return false;

                return true;
            }
        }

        private static bool TryCreateSealGuard(
            GenerationContext context, out PropSealGuard guard)
        {
            guard = null;
            var plan = context != null ? context.Plan : null;
            if (plan == null || plan.FloorRoomPlans.Count == 0) return false;

            var origin = GetFloorOriginOffset(context, 0);
            var walls = new List<PropBlockerRect>(64);
            var doors = new List<PropBlockerRect>(16);
            var required = new List<PropReachabilityPoint>(32);
            FillPerimeterEdges(plan, walls, doors, required);
            FillInteriorEdges(plan, origin, walls, doors);
            AddStairPoints(plan, required);
            AddRoomPoints(plan, origin, walls, required);
            if (required.Count == 0 || walls.Count == 0) return false;

            var mainDoor = ResolveMainDoor(plan, origin, required);
            if (!TryBounds(walls, out var bounds)) return false;

            guard = new PropSealGuard(in bounds, walls.ToArray(), doors.ToArray(), in mainDoor,
                required.ToArray());
            return true;
        }

        private static void FillPerimeterEdges(
            GenerationPlan plan, List<PropBlockerRect> walls, List<PropBlockerRect> doors,
            List<PropReachabilityPoint> required)
        {
            for (var i = 0; i < plan.PerimeterWallPlans.Count; i++)
            {
                var level = plan.PerimeterWallPlans[i];
                if (level.Level != 0) continue;
                for (var s = 0; s < level.Segments.Count; s++)
                    AddWallOrDoor(level.Segments[s].Segment, level.Segments[s].IsDoor,
                        Vector3.zero, walls, doors, required);
            }
        }

        private static void FillInteriorEdges(
            GenerationPlan plan, Vector3 origin, List<PropBlockerRect> walls,
            List<PropBlockerRect> doors)
        {
            for (var i = 0; i < plan.FloorRoomPlans.Count; i++)
            {
                var floor = plan.FloorRoomPlans[i];
                if (floor.Level != 0) continue;
                for (var w = 0; w < floor.InteriorWalls.Count; w++)
                {
                    var wall = floor.InteriorWalls[w];
                    AddWallOrDoor(wall.Segment, wall.IsDoorway, origin, walls, doors, null);
                }

                for (var a = 0; a < floor.ArchSpans.Count; a++)
                {
                    var span = floor.ArchSpans[a];
                    var run = span.Rotation * Vector3.right;
                    var center = span.Position + run * ((span.Tiles - 1) * CellSize * 0.5f) + origin;
                    doors.Add(PropBlockerRect.FromYaw(center.x, center.z, span.Tiles * CellSize,
                        WallThickness * 2f, span.Rotation.eulerAngles.y));
                }
            }
        }

        private static void AddWallOrDoor(
            WallSegment segment, bool isDoor, Vector3 origin,
            List<PropBlockerRect> walls, List<PropBlockerRect> doors,
            List<PropReachabilityPoint> required)
        {
            var center = segment.Position + origin;
            var yaw = segment.Rotation.eulerAngles.y;
            var opening = isDoor ? PropBlockerRules.DoorOpeningWidthMeters : CellSize;
            var rect = PropBlockerRect.FromYaw(center.x, center.z, opening, WallThickness * 2f, yaw);
            if (isDoor)
            {
                doors.Add(rect);
                required?.Add(new PropReachabilityPoint(center.x, center.z));
            }
            else
            {
                walls.Add(rect);
            }
        }

        private static void AddStairPoints(GenerationPlan plan, List<PropReachabilityPoint> required)
        {
            var transitions = plan.StairTransitions;
            for (var i = 0; i < transitions.Length; i++)
            {
                if (transitions[i].LowerLevel != 0) continue;
                required.Add(new PropReachabilityPoint(
                    transitions[i].Ix * CellSize, transitions[i].Iz * CellSize));
            }
        }

        /// <summary>
        ///     One required point per room: the cell centre with the largest clearance from solid walls. This is
        ///     the generator's stand-in for the room's largest free spot, before any blocker is added.
        /// </summary>
        private static void AddRoomPoints(
            GenerationPlan plan, Vector3 origin, List<PropBlockerRect> walls,
            List<PropReachabilityPoint> required)
        {
            for (var i = 0; i < plan.FloorRoomPlans.Count; i++)
            {
                var floor = plan.FloorRoomPlans[i];
                if (floor.Level != 0) continue;
                for (var r = 0; r < floor.Rooms.Count; r++)
                {
                    if (TryFindRoomSpot(floor.Rooms[r], origin, walls, out var spot))
                        required.Add(spot);
                }
            }
        }

        private static bool TryFindRoomSpot(
            RoomRegion room, Vector3 origin, List<PropBlockerRect> walls,
            out PropReachabilityPoint spot)
        {
            spot = default;
            var best = -1f;
            for (var ix = room.Ix0; ix <= room.Ix1; ix++)
            for (var iz = room.Iz0; iz <= room.Iz1; iz++)
            {
                var x = (ix + 0.5f) * CellSize + origin.x;
                var z = (iz + 0.5f) * CellSize + origin.z;
                var clearance = DistanceToNearestWall(x, z, walls);
                if (clearance <= best) continue;
                best = clearance;
                spot = new PropReachabilityPoint(x, z);
            }

            return best >= 0f;
        }

        private static float DistanceToNearestWall(float x, float z, List<PropBlockerRect> walls)
        {
            var nearest = float.MaxValue;
            for (var i = 0; i < walls.Count; i++)
            {
                var wall = walls[i];
                nearest = Math.Min(nearest, DistanceToRect(in wall, x, z));
            }
            return nearest;
        }

        private static float DistanceToRect(in PropBlockerRect rect, float x, float z)
        {
            var dx = x - rect.CenterX;
            var dz = z - rect.CenterZ;
            var alongX = dx * rect.AxisXx + dz * rect.AxisXz;
            var alongZ = dx * rect.AxisZx + dz * rect.AxisZz;
            var outsideX = Math.Max(0f, Math.Abs(alongX) - rect.HalfSizeX);
            var outsideZ = Math.Max(0f, Math.Abs(alongZ) - rect.HalfSizeZ);
            return (float)Math.Sqrt(outsideX * outsideX + outsideZ * outsideZ);
        }

        private static PropReachabilityPoint ResolveMainDoor(
            GenerationPlan plan, Vector3 origin, List<PropReachabilityPoint> required)
        {
            for (var i = 0; i < plan.PerimeterWallPlans.Count; i++)
            {
                var level = plan.PerimeterWallPlans[i];
                if (level.Level != 0) continue;
                for (var s = 0; s < level.Segments.Count; s++)
                {
                    if (level.Segments[s].SegmentIndex != plan.PrimaryDoorSegmentIndex) continue;
                    var position = level.Segments[s].Segment.Position + origin;
                    return new PropReachabilityPoint(position.x, position.z);
                }
            }

            return required.Count > 0 ? required[0] : default;
        }

        private static bool TryBounds(List<PropBlockerRect> walls, out PropReachabilityBounds bounds)
        {
            var minX = float.MaxValue;
            var minZ = float.MaxValue;
            var maxX = float.MinValue;
            var maxZ = float.MinValue;
            for (var i = 0; i < walls.Count; i++)
            {
                var rect = walls[i];
                var extentX = Math.Abs(rect.AxisXx) * rect.HalfSizeX
                              + Math.Abs(rect.AxisZx) * rect.HalfSizeZ;
                var extentZ = Math.Abs(rect.AxisXz) * rect.HalfSizeX
                              + Math.Abs(rect.AxisZz) * rect.HalfSizeZ;
                minX = Math.Min(minX, rect.CenterX - extentX);
                maxX = Math.Max(maxX, rect.CenterX + extentX);
                minZ = Math.Min(minZ, rect.CenterZ - extentZ);
                maxZ = Math.Max(maxZ, rect.CenterZ + extentZ);
            }

            bounds = new PropReachabilityBounds(minX - 0.5f, minZ - 0.5f, maxX + 0.5f, maxZ + 0.5f);
            return maxX > minX && maxZ > minZ;
        }
    }
}
#endif
