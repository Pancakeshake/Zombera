using System;
using System.Collections.Generic;
using UnityEngine;

namespace Zombera.World.CityPipeline.WorldBuilder.State
{
    [Serializable]
    public sealed class RegionalLayoutRailService
    {
        public string fromStation;
        public string toStation;
        public int fromRoad;
        public int toRoad;
        public Vector2[] fromWalk;
        public Vector2[] toWalk;
        public Vector2[] track;
        public Vector3[] physicalTrack;
        public float[] trackGround;
        public Vector2[] overpassEnds;
        public Vector3[] fromApproach;
        public Vector3[] toApproach;
        public Vector2 fromAxis;
        public Vector2 toAxis;
        public string fromName;
        public string toName;

        public RegionalLayoutRailService() { }

        internal RegionalLayoutRailService(RegionalRailService service)
        {
            fromStation = service.FromStationId.ToString();
            toStation = service.ToStationId.ToString();
            fromRoad = service.FromAccess.FrontageRoadId;
            toRoad = service.ToAccess.FrontageRoadId;
            fromWalk = new List<Vector2>(service.FromAccess.PointsXZ).ToArray();
            toWalk = new List<Vector2>(service.ToAccess.PointsXZ).ToArray();
            track = new List<Vector2>(service.TrackPath).ToArray();
            if (!service.HasPhysicalVehicle)
                return;
            physicalTrack = new List<Vector3>(service.TrackCenterline).ToArray();
            trackGround = service.TrackGroundHeights == null ? null : new List<float>(service.TrackGroundHeights).ToArray();
            fromApproach = new List<Vector3>(service.FromAccess.ApproachPath).ToArray();
            toApproach = new List<Vector3>(service.ToAccess.ApproachPath).ToArray();
            fromAxis = service.FromAccess.PlatformAxis;
            toAxis = service.ToAccess.PlatformAxis;
            fromName = service.FromAccess.Name;
            toName = service.ToAccess.Name;
            if (service.RoadOverpasses.Count == 0)
                return;
            overpassEnds = new Vector2[service.RoadOverpasses.Count * 2];
            for (var i = 0; i < service.RoadOverpasses.Count; i++)
            {
                overpassEnds[i * 2] = service.RoadOverpasses[i].StartXZ;
                overpassEnds[i * 2 + 1] = service.RoadOverpasses[i].EndXZ;
            }
        }

        internal RegionalLayoutRailService Copy() => new()
        {
            fromStation = fromStation, toStation = toStation, fromRoad = fromRoad, toRoad = toRoad,
            fromWalk = CopyPath(fromWalk), toWalk = CopyPath(toWalk), track = CopyPath(track),
            physicalTrack = CopyPath(physicalTrack), trackGround = CopyPath(trackGround),
            overpassEnds = CopyPath(overpassEnds),
            fromApproach = CopyPath(fromApproach), toApproach = CopyPath(toApproach),
            fromAxis = fromAxis, toAxis = toAxis, fromName = fromName, toName = toName
        };

        private static T[] CopyPath<T>(T[] path) => path == null ? null : (T[])path.Clone();

        internal RegionalRailService Restore()
        {
            if (!ulong.TryParse(fromStation, out var from) || !ulong.TryParse(toStation, out var to) || from == to ||
                fromWalk is not { Length: >= 2 } || toWalk is not { Length: >= 2 } || track is not { Length: >= 2 })
                return null;
            var physical = physicalTrack?.Length == track.Length && fromApproach is { Length: >= 2 } &&
                toApproach is { Length: >= 2 };
            var start = new RegionalRailAccess(from, fromRoad, Array.AsReadOnly(CopyPath(fromWalk)), fromName,
                physical ? Array.AsReadOnly(CopyPath(fromApproach)) : null, physical ? physicalTrack[0] : default, fromAxis);
            var end = new RegionalRailAccess(to, toRoad, Array.AsReadOnly(CopyPath(toWalk)), toName,
                physical ? Array.AsReadOnly(CopyPath(toApproach)) : null, physical ? physicalTrack[^1] : default, toAxis);
            return new RegionalRailService(start, end, Array.AsReadOnly(CopyPath(track)),
                physical ? Array.AsReadOnly(CopyPath(physicalTrack)) : null,
                physical && trackGround?.Length == track.Length ? Array.AsReadOnly(CopyPath(trackGround)) : null,
                physical ? RestoreOverpasses() : null);
        }

        private IReadOnlyList<WorldRailBridge> RestoreOverpasses()
        {
            if (overpassEnds == null || overpassEnds.Length % 2 != 0)
                return null;
            var spans = new WorldRailBridge[overpassEnds.Length / 2];
            for (var i = 0; i < spans.Length; i++)
                spans[i] = new WorldRailBridge(overpassEnds[i * 2], overpassEnds[i * 2 + 1]);
            return Array.AsReadOnly(spans);
        }
    }
}
