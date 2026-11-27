using System;
using System.Collections.Generic;
using UnityEngine;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    public static class RegionalTrainLayout
    {
        public const float LengthMeters = 10f;
        public const float WidthMeters = 2.8f;
        public const float FloorAboveRailMeters = 0.90f;
        public const float PlatformHalfLengthMeters = 12f;
        public const float PlatformWidthMeters = 3f;
        public const float PlatformEdgeFromTrackMeters = 1.75f;
        public const float RailGaugeMeters = 1.435f;
        public const float TrackTailMeters = 6f;
        public const float BallastHalfWidthMeters = 2.1f;
        public const float BedBelowRailMeters = 0.23f;
        internal const float CutHalfWidthMeters = 2.4f;
        private const float BoardingFromEdge = 0.55f;

        internal static RegionalRailAccess CreateAccess(WorldRailStation station, int roadId, Vector2 frontage,
            LandformField terrain, bool gradeApproach = false)
        {
            var track = AtHeight(station.TrackXZ, station.Elevation);
            var outward = (frontage - station.TrackXZ).normalized;
            var boarding = station.TrackXZ + outward * (PlatformEdgeFromTrackMeters + BoardingFromEdge);
            var longWalk = new[] { frontage, station.CenterXZ, boarding };
            var deck = WorldRailDeckY(track);
            var approach = new List<Vector3>();
            var segments = Mathf.Max(1, Mathf.CeilToInt(Vector2.Distance(frontage, boarding) / 2f));
            var groundAtBoarding = GroundY(terrain, boarding, station.Elevation);
            var walkEntrance = GroundY(terrain, frontage, station.Elevation) + 0.08f;
            for (var i = 0; i <= segments; i++)
            {
                var progress = i / (float)segments;
                var point = Vector2.Lerp(frontage, boarding, progress);
                var ramp = Mathf.Clamp01(1f - Vector2.Distance(point, boarding) / 18f);
                var y = gradeApproach ? Mathf.Lerp(walkEntrance, deck, progress) :
                    GroundY(terrain, point, station.Elevation) + Mathf.Lerp(0.08f, deck - groundAtBoarding, ramp);
                approach.Add(AtHeight(point, y));
            }
            return new RegionalRailAccess(station.SiteId, roadId, Array.AsReadOnly(longWalk), station.Name,
                approach.AsReadOnly(), track, station.ForwardXZ.normalized);
        }

        public static float WorldRailDeckY(Vector3 trackStation) => trackStation.y + FloorAboveRailMeters - 0.10f;

        public static Vector2[] PlatformOutline(RegionalRailAccess access)
        {
            var axis = access.PlatformAxis * PlatformHalfLengthMeters;
            var near = XZ(access.TrackStation);
            var outward = (XZ(access.BoardingPosition) - near).normalized;
            near += outward * PlatformEdgeFromTrackMeters;
            var far = near + outward * PlatformWidthMeters;
            return new[] { near - axis, near + axis, far + axis, far - axis };
        }

        public static Vector3 PassengerDoor(RegionalTrainPose pose, Vector3 boardingPosition)
        {
            var right = new Vector3(pose.Forward.z, 0f, -pose.Forward.x).normalized;
            var side = Vector3.Dot(boardingPosition - pose.Position, right) < 0f ? -1f : 1f;
            return pose.Position + right * (side * WidthMeters * 0.5f) + Vector3.up * FloorAboveRailMeters;
        }

        internal static bool FitsStationTrack(RegionalRailAccess start, RegionalRailAccess end, WorldRailLink link,
            HydrologyPlan water)
        {
            var track = link.Centerline;
            return FitsStation(start, track[0], track[1], water) && FitsStation(end, track[^1], track[^2], water);
        }

        private static bool FitsStation(RegionalRailAccess station, Vector3 end, Vector3 adjacent, HydrologyPlan water)
        {
            if ((end - station.TrackStation).sqrMagnitude > 0.01f)
                return false;
            var tail = TrackTail(end, adjacent);
            if ((tail - end).sqrMagnitude < 0.01f)
                return false;
            return water == null || (IsDryTrackPoint(water, XZ(tail)) && IsDryTrackPoint(water, XZ(end)));
        }

        internal static bool IsDryTrackPoint(HydrologyPlan water, Vector2 point)
        {
            var grid = (point - water.OriginXZ) / water.CellSizeMeters;
            var x = Mathf.FloorToInt(grid.x);
            var z = Mathf.FloorToInt(grid.y);
            return water.TrySampleCell(x, z, out var sample) && sample.Class == WorldWaterClass.None &&
                sample.DepthMeters <= 0f && !water.IsMouthKeepOpen(water.Index(x, z));
        }

        internal static Vector2 XZ(Vector3 point) => new(point.x, point.z);
        internal static Vector3 AtHeight(Vector2 point, float y) => new(point.x, y, point.y);

        internal static Vector3[] WithTrackTails(RegionalRailService line)
        {
            var track = line.TrackCenterline;
            var result = new Vector3[track.Count + 2];
            for (var i = 0; i < track.Count; i++)
                result[i + 1] = track[i];
            result[0] = TrackTail(track[0], track[1]);
            result[^1] = TrackTail(track[^1], track[^2]);
            return result;
        }

        internal static IReadOnlyList<float> SampleTrackGround(IReadOnlyList<Vector3> track, LandformField terrain)
        {
            var result = new float[track.Count];
            for (var i = 0; i < result.Length; i++)
                result[i] = GroundY(terrain, XZ(track[i]), track[i].y);
            return Array.AsReadOnly(result);
        }

        private static Vector3 TrackTail(Vector3 end, Vector3 adjacent) =>
            end + AtHeight((XZ(end) - XZ(adjacent)).normalized * TrackTailMeters, 0f);

        private static float GroundY(LandformField field, Vector2 point, float fallback) =>
            field == null ? fallback : LandformFieldSampling.SampleBilinear(field, point.x, point.y);
    }
}
