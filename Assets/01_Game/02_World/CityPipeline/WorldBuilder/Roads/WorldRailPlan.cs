using System;
using System.Collections.Generic;
using UnityEngine;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    public sealed class WorldRailPlan
    {
        public IReadOnlyList<WorldRailStation> Stations { get; }
        public IReadOnlyList<WorldRailLink> Links { get; }
        /// <summary>Major cities the grade-limited search could not reach; never silently faked.</summary>
        public IReadOnlyList<string> Omissions { get; }
        internal bool IsInterchangePlan { get; }

        internal WorldRailPlan(List<WorldRailStation> stations, List<WorldRailLink> links,
            IReadOnlyList<string> omissions = null, bool isInterchangePlan = false)
        {
            Stations = stations.AsReadOnly();
            Links = links.AsReadOnly();
            Omissions = omissions ?? Array.Empty<string>();
            IsInterchangePlan = isInterchangePlan;
        }
    }

    public sealed class WorldRailStation
    {
        public const float LengthMeters = 30f;
        public const float WidthMeters = 10f;

        public ulong SiteId { get; }
        public string Name { get; }
        public Vector2 TrackXZ { get; }
        public Vector2 CenterXZ { get; }
        public Vector2 FrontageXZ { get; }
        public Vector2 ForwardXZ { get; }
        public float Elevation { get; }

        internal WorldRailStation(ulong siteId, string name, Vector2 trackXZ, Vector2 centerXZ,
            Vector2 frontageXZ, Vector2 forwardXZ, float elevation)
        {
            SiteId = siteId;
            Name = name;
            TrackXZ = trackXZ;
            CenterXZ = centerXZ;
            FrontageXZ = frontageXZ;
            ForwardXZ = forwardXZ;
            Elevation = elevation;
        }
    }

    public sealed class WorldRailLink
    {
        public ulong FromSiteId { get; }
        public ulong ToSiteId { get; }
        public IReadOnlyList<Vector3> Centerline { get; }
        public IReadOnlyList<WorldRailBridge> Bridges { get; }
        public IReadOnlyList<WorldRailBridge> RoadOverpasses { get; }
        /// <summary>Deeper-than-limit cuts handed to W9 as tunnel placeholders.</summary>
        public IReadOnlyList<WorldRailPlaceholder> Tunnels { get; }
        /// <summary>Higher-than-limit fills handed to W10 as viaduct records.</summary>
        public IReadOnlyList<WorldRailPlaceholder> Viaducts { get; }

        internal WorldRailLink(ulong fromSiteId, ulong toSiteId, IReadOnlyList<Vector3> centerline,
            IReadOnlyList<WorldRailBridge> bridges, IReadOnlyList<WorldRailBridge> roadOverpasses = null,
            IReadOnlyList<WorldRailPlaceholder> tunnels = null, IReadOnlyList<WorldRailPlaceholder> viaducts = null)
        {
            FromSiteId = fromSiteId;
            ToSiteId = toSiteId;
            Centerline = centerline;
            Bridges = bridges ?? Array.Empty<WorldRailBridge>();
            RoadOverpasses = roadOverpasses ?? Array.Empty<WorldRailBridge>();
            Tunnels = tunnels ?? Array.Empty<WorldRailPlaceholder>();
            Viaducts = viaducts ?? Array.Empty<WorldRailPlaceholder>();
        }
    }

    public sealed class WorldRailPlaceholder
    {
        public int FirstPoint { get; }
        public int LastPoint { get; }
        public Vector3 Start { get; }
        public Vector3 End { get; }
        public float LengthMeters { get; }

        internal WorldRailPlaceholder(int firstPoint, int lastPoint, Vector3 start, Vector3 end, float lengthMeters)
        {
            FirstPoint = firstPoint;
            LastPoint = lastPoint;
            Start = start;
            End = end;
            LengthMeters = lengthMeters;
        }
    }

    public readonly struct WorldRailBridge
    {
        public Vector2 StartXZ { get; }
        public Vector2 EndXZ { get; }

        internal WorldRailBridge(Vector2 startXZ, Vector2 endXZ)
        {
            StartXZ = startXZ;
            EndXZ = endXZ;
        }

        internal bool Contains(Vector2 point)
        {
            var run = EndXZ - StartXZ;
            var t = Vector2.Dot(point - StartXZ, run) / Mathf.Max(0.001f, run.sqrMagnitude);
            return t >= 0f && t <= 1f && (point - (StartXZ + run * t)).sqrMagnitude <= 3f * 3f;
        }
    }
}
