using System.Collections.Generic;
using UnityEngine;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    /// <summary>Keeps the rail terrain stamp out of planned tunnel bores.</summary>
    internal sealed class RegionalRailTunnelMask
    {
        public const float MinTunnelLengthMeters = 60f;
        private const int RailTunnelRoadId = -1;

        private readonly Vector2[] _points;
        private readonly float[] _arc;
        private readonly LongTunnel[] _tunnels;

        private struct LongTunnel
        {
            public int FirstPoint;
            public int LastPoint;
            public float ArcStart;
            public float ArcEnd;
            public float MinX;
            public float MaxX;
            public float MinZ;
            public float MaxZ;
        }

        public IReadOnlyList<MountainTunnel> MouthTunnels { get; }

        private RegionalRailTunnelMask(Vector2[] points, float[] arc, LongTunnel[] tunnels,
            IReadOnlyList<MountainTunnel> mouths)
        {
            _points = points;
            _arc = arc;
            _tunnels = tunnels;
            MouthTunnels = mouths;
        }

        public static RegionalRailTunnelMask Build(IReadOnlyList<Vector3> track,
            IReadOnlyList<WorldRailPlaceholder> tunnels, ulong serviceId)
        {
            if (track == null || track.Count < 2 || tunnels == null || tunnels.Count == 0)
                return null;

            var points = new Vector2[track.Count];
            var arc = new float[track.Count];
            for (var i = 0; i < track.Count; i++)
            {
                points[i] = new Vector2(track[i].x, track[i].z);
                if (i > 0)
                    arc[i] = arc[i - 1] + Vector2.Distance(points[i - 1], points[i]);
            }

            List<LongTunnel> longTunnels = null;
            List<MountainTunnel> mouths = null;
            for (var i = 0; i < tunnels.Count; i++)
            {
                var tunnel = tunnels[i];
                if (tunnel == null || tunnel.LengthMeters < MinTunnelLengthMeters)
                    continue;
                var first = Mathf.Clamp(tunnel.FirstPoint, 0, points.Length - 1);
                var last = Mathf.Clamp(tunnel.LastPoint, 0, points.Length - 1);
                if (last <= first)
                    continue;

                var min = points[first];
                var max = min;
                for (var p = first + 1; p <= last; p++)
                {
                    min = Vector2.Min(min, points[p]);
                    max = Vector2.Max(max, points[p]);
                }

                (longTunnels ??= new List<LongTunnel>()).Add(new LongTunnel
                {
                    FirstPoint = first,
                    LastPoint = last,
                    ArcStart = arc[first],
                    ArcEnd = arc[last],
                    MinX = min.x,
                    MaxX = max.x,
                    MinZ = min.y,
                    MaxZ = max.y
                });

                var hash = new StableHash64();
                hash.Append("rail-tunnel");
                hash.Append(serviceId);
                hash.Append(i);
                (mouths ??= new List<MountainTunnel>()).Add(new MountainTunnel(
                    hash.Finalize(),
                    RailTunnelRoadId,
                    new Vector2(tunnel.Start.x, tunnel.Start.z),
                    new Vector2(tunnel.End.x, tunnel.End.z),
                    tunnel.Start.y,
                    tunnel.End.y,
                    tunnel.LengthMeters,
                    0f,
                    0f));
            }

            if (longTunnels == null || mouths == null)
                return null;
            return new RegionalRailTunnelMask(points, arc, longTunnels.ToArray(), mouths.AsReadOnly());
        }

        public bool Skip(Vector2 point, float reach)
        {
            reach = Mathf.Max(0f, reach);
            var bestSq = float.MaxValue;
            var bestArc = 0f;
            var nearTunnel = false;
            for (var i = 0; i < _tunnels.Length; i++)
            {
                var tunnel = _tunnels[i];
                if (point.x < tunnel.MinX - reach || point.x > tunnel.MaxX + reach ||
                    point.y < tunnel.MinZ - reach || point.y > tunnel.MaxZ + reach)
                    continue;
                nearTunnel = true;
                FindNearest(point, tunnel, reach, ref bestSq, ref bestArc);
            }

            if (!nearTunnel || bestSq > reach * reach)
                return false;

            for (var i = 0; i < _tunnels.Length; i++)
                if (bestArc > _tunnels[i].ArcStart && bestArc < _tunnels[i].ArcEnd)
                    return true;
            return false;
        }

        private void FindNearest(Vector2 point, LongTunnel tunnel, float reach,
            ref float bestSq, ref float bestArc)
        {
            var margin = reach + 2f;
            var first = tunnel.FirstPoint;
            var limit = _arc[tunnel.FirstPoint] - margin;
            while (first > 0 && _arc[first] > limit)
                first--;

            var last = tunnel.LastPoint - 1;
            var endLimit = _arc[tunnel.LastPoint] + margin;
            while (last < _points.Length - 2 && _arc[last + 1] < endLimit)
                last++;

            for (var i = first; i <= last; i++)
            {
                var a = _points[i];
                var run = _points[i + 1] - a;
                var lengthSq = run.sqrMagnitude;
                var t = lengthSq > 0.0001f
                    ? Mathf.Clamp01(Vector2.Dot(point - a, run) / lengthSq)
                    : 0f;
                var distanceSq = (point - (a + run * t)).sqrMagnitude;
                if (distanceSq >= bestSq)
                    continue;
                bestSq = distanceSq;
                bestArc = _arc[i] + Mathf.Sqrt(lengthSq) * t;
            }
        }
    }
}
