// Fits street signal heads and masts to junctions used by the vehicle lane graph.
using Godot;
using System;
using System.Collections.Generic;
using Zombera.World.Roads;
using Zombera.World.Traffic;
using ZomberaOrchHub.WorldSim;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotLivingStreetscapeSystem
    {
        private void DetectTrafficSignals(LoadedWorldSimScene scene, Vector2 center)
        {
            var roads = scene?.QueryPolylinesNear(center.X, center.Y, 640f);
            if (roads == null) return;
            roads.RemoveAll(static p => p.isServiceLane || p.isDirtTrack || p.isOrganicRiverBridge);
            var graph = TrafficLaneGraphBuilder.Build(roads, new TrafficLaneGraphSettings());
            foreach (var node in graph.Nodes)
            {
                if (_signals.Count >= MaxSignals) break;
                var hit = new Vector2(node.Position.x, node.Position.z);
                if (node.Degree < 3 || hit.DistanceSquaredTo(center) > 640f * 640f || !IsFarFromExistingSignal(hit, 46f)) continue;
                if (!TrySignalArms(graph, node, roads, out var primary, out var cross, out var halfWidth)) continue;
                if (TryMastCorner(hit, primary, cross, halfWidth, out var mast, out var ground))
                    AddSignalJunction(hit, primary, cross, mast, ground);
            }
        }

        private static bool TrySignalArms(TrafficLaneGraph graph, TrafficNode node, List<RoadPolyline> roads,
            out Vector2 primary, out Vector2 cross, out float halfWidth)
        {
            primary = cross = Vector2.Zero;
            halfWidth = 0f;
            bool major = false;
            foreach (int index in node.LaneStarts)
            {
                var lane = graph.Lanes[index];
                var road = roads[lane.RoadIndex];
                major |= road.roadClass != RoadClass.Local || road.widthMeters >= 9f;
                if (primary != Vector2.Zero && road.widthMeters * 0.5f <= halfWidth) continue;
                halfWidth = road.widthMeters * 0.5f;
                primary = new Vector2(lane.StartDirection.x, lane.StartDirection.z).Normalized();
            }
            if (!major && node.Degree < 4) return false;
            float closest = 0.70f;
            foreach (int index in node.LaneStarts)
            {
                var v = graph.Lanes[index].StartDirection;
                var dir = new Vector2(v.x, v.z).Normalized();
                float dot = MathF.Abs(dir.Dot(primary));
                if (dot >= closest) continue;
                closest = dot;
                cross = dir;
            }
            return cross != Vector2.Zero;
        }

        private bool TryMastCorner(Vector2 center, Vector2 a, Vector2 b, float halfWidth, out Vector2 mast, out float ground)
        {
            for (int corner = 0; corner < 4; corner++)
            {
                var offset = a * ((corner & 1) == 0 ? 1f : -1f) + b * ((corner & 2) == 0 ? 1f : -1f);
                var start = center + offset * (Mathf.Max(3f, halfWidth) + 1.25f);
                if (TryPlaceGroundedItem(start, offset.Normalized(), 0.45f, 24f, out mast, out ground, 2f)) return true;
            }
            mast = default;
            ground = 0f;
            return false;
        }

        private void AddSignalJunction(Vector2 point, Vector2 primary, Vector2 cross, Vector2 mast, float ground)
        {
            int id = _signals.Count;
            float timer = id * 5f % StreetscapeSignalTiming.FullCycleSec;
            StreetscapeSignalTiming.EvaluateOrthogonalPhases(timer, _gridPowered, out var ns, out var ew);
            bool primaryNs = MathF.Abs(primary.Y) >= MathF.Abs(cross.Y);
            _signals.Add(new TrafficSignalJunction
            {
                JunctionId = id, PosXZ = point, GroundY = SampleGroundY(point.X, point.Y),
                MastPosXZ = mast, MastGroundY = ground, NsApproach = primaryNs ? primary : cross,
                EwApproach = primaryNs ? cross : primary, NsPhase = ns, EwPhase = ew, TimerSec = timer, IsGridPowered = _gridPowered
            });
        }

        private static Basis HeadBasis(Vector2 outward) => new(Vector3.Up, MathF.Atan2(outward.X, outward.Y));

        private static Vector3 SignalHead(TrafficSignalJunction junction, Vector2 outward)
        {
            // Left-hand traffic approaches on the right side of a ray pointing away from the junction.
            var p = junction.PosXZ + outward * 3.2f + new Vector2(-outward.Y, outward.X) * 1.35f;
            return new Vector3(p.X, MathF.Max(junction.MastGroundY, junction.GroundY) + 5.65f, p.Y);
        }
    }
}
