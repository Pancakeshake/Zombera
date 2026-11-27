using System;
using System.Collections.Generic;
using UnityEngine;

namespace Zombera.World.Crowd
{
    /// <summary>
    ///     A one-way link from one sidewalk end to a nearby end of a different road: a corner
    ///     continuation, which may cross the carriageway.
    /// </summary>
    public readonly struct SidewalkLink
    {
        public SidewalkLink(int targetPath, bool targetIsEnd, float distanceMeters)
        {
            TargetPath = targetPath;
            TargetIsEnd = targetIsEnd;
            DistanceMeters = distanceMeters;
        }

        public int TargetPath { get; }
        public bool TargetIsEnd { get; }
        public float DistanceMeters { get; }
    }

    /// <summary>One side of one road, as an ordered sidewalk walkway.</summary>
    public sealed class SidewalkPath
    {
        private readonly Vector2[] _points;

        internal SidewalkPath(int roadId, int side, Vector2[] points)
        {
            RoadId = roadId;
            Side = side;
            _points = points;
        }

        public int RoadId { get; }

        /// <summary>+1 for the positive offset side, -1 for the negative one.</summary>
        public int Side { get; }

        public IReadOnlyList<Vector2> Points => _points;
        public int LastIndex => _points.Length - 1;
        public SidewalkLink[] StartLinks { get; internal set; } = Array.Empty<SidewalkLink>();
        public SidewalkLink[] EndLinks { get; internal set; } = Array.Empty<SidewalkLink>();

        public Vector2 PointAt(int index) => _points[index];
        public Vector2 EndpointAt(bool isEnd) => _points[isEnd ? _points.Length - 1 : 0];
        public SidewalkLink[] LinksAt(bool isEnd) => isEnd ? EndLinks : StartLinks;
    }

    /// <summary>
    ///     Immutable sidewalk network: the sidewalk paths of every cached road plus the corner
    ///     links at their ends. Built once; querying it allocates nothing.
    /// </summary>
    public sealed class SidewalkGraph
    {
        /// <summary>Nearest corner continuations kept per path end; more options add little at a junction.</summary>
        public const int MaxLinksPerEnd = 4;

        private readonly SidewalkPath[] _paths;
        private int _linkCount;

        internal SidewalkGraph(SidewalkPath[] paths, float cornerLinkRadiusMeters)
        {
            _paths = paths ?? Array.Empty<SidewalkPath>();
            SpawnIndex = new SidewalkSpawnIndex(_paths);
            BuildLinks(Mathf.Max(0f, cornerLinkRadiusMeters));
            ComputeBounds();
        }

        public static SidewalkGraph Empty { get; } = new(Array.Empty<SidewalkPath>(), 0f);
        public int PathCount => _paths.Length;

        /// <summary>Precomputed segment-sampled civilian spawn points and their spatial grid.</summary>
        public SidewalkSpawnIndex SpawnIndex { get; }

        /// <summary>World XZ extent of every path point; the crowd's spawn summary logs it.</summary>
        public Vector2 MinXZ { get; private set; }

        public Vector2 MaxXZ { get; private set; }

        private void ComputeBounds()
        {
            if (_paths.Length == 0)
            {
                MinXZ = Vector2.zero;
                MaxXZ = Vector2.zero;
                return;
            }

            var min = _paths[0].PointAt(0);
            var max = min;
            for (var path = 0; path < _paths.Length; path++)
            {
                var points = _paths[path].Points;
                for (var i = 0; i < points.Count; i++)
                {
                    min = Vector2.Min(min, points[i]);
                    max = Vector2.Max(max, points[i]);
                }
            }

            MinXZ = min;
            MaxXZ = max;
        }

        /// <summary>Corner continuations attached across all path ends; reported once when the graph starts.</summary>
        public int LinkCount => _linkCount;

        public IReadOnlyList<SidewalkPath> Paths => _paths;

        public SidewalkPath GetPath(int index) => _paths[index];

        private void BuildLinks(float radius)
        {
            if (radius <= 0f || _paths.Length == 0) return;

            var endpoints = new Endpoint[_paths.Length * 2];
            var cellSize = Mathf.Max(1f, radius);
            var grid = new Dictionary<long, List<int>>(endpoints.Length);
            for (var i = 0; i < _paths.Length; i++)
            {
                var startIdx = i * 2;
                var endIdx = startIdx + 1;
                endpoints[startIdx] = new Endpoint(i, false, _paths[i].EndpointAt(false));
                endpoints[endIdx] = new Endpoint(i, true, _paths[i].EndpointAt(true));
                InsertEndpointCell(grid, endpoints[startIdx].Position, cellSize, startIdx);
                InsertEndpointCell(grid, endpoints[endIdx].Position, cellSize, endIdx);
            }

            var scratch = new SidewalkLink[MaxLinksPerEnd];
            for (var i = 0; i < endpoints.Length; i++)
                AttachLinksSpatial(endpoints[i], endpoints, grid, cellSize, radius, scratch);
        }

        private static long CellKey(int cx, int cz) => ((long)cx << 32) ^ (uint)cz;

        private static void InsertEndpointCell(Dictionary<long, List<int>> grid, Vector2 pos, float cellSize, int idx)
        {
            var key = CellKey(Mathf.FloorToInt(pos.x / cellSize), Mathf.FloorToInt(pos.y / cellSize));
            if (!grid.TryGetValue(key, out var bucket))
            {
                bucket = new List<int>(8);
                grid[key] = bucket;
            }
            bucket.Add(idx);
        }

        private void AttachLinksSpatial(
            Endpoint endpoint,
            Endpoint[] endpoints,
            Dictionary<long, List<int>> grid,
            float cellSize,
            float radius,
            SidewalkLink[] scratch)
        {
            var count = 0;
            var cx = Mathf.FloorToInt(endpoint.Position.x / cellSize);
            var cz = Mathf.FloorToInt(endpoint.Position.y / cellSize);
            var radiusSq = radius * radius;
            var selfRoadId = _paths[endpoint.PathIndex].RoadId;

            for (var dx = -1; dx <= 1; dx++)
            for (var dz = -1; dz <= 1; dz++)
            {
                if (!grid.TryGetValue(CellKey(cx + dx, cz + dz), out var bucket)) continue;
                for (var b = 0; b < bucket.Count; b++)
                {
                    var other = endpoints[bucket[b]];
                    if (other.PathIndex == endpoint.PathIndex) continue;

                    // Two sides of the same road never link: that would be a mid-road U-turn rather
                    // than a corner continuation, and it would also strand dead ends with a link.
                    if (_paths[other.PathIndex].RoadId == selfRoadId) continue;

                    var diff = endpoint.Position - other.Position;
                    if (diff.sqrMagnitude > radiusSq) continue;

                    InsertNearest(scratch, ref count, new SidewalkLink(other.PathIndex, other.IsEnd, diff.magnitude));
                }
            }

            if (count == 0) return;

            var links = new SidewalkLink[count];
            Array.Copy(scratch, links, count);
            _linkCount += count;
            if (endpoint.IsEnd) _paths[endpoint.PathIndex].EndLinks = links;
            else _paths[endpoint.PathIndex].StartLinks = links;
        }

        private static void InsertNearest(SidewalkLink[] scratch, ref int count, SidewalkLink link)
        {
            var index = count;
            while (index > 0 && scratch[index - 1].DistanceMeters > link.DistanceMeters)
                index--;

            if (index >= MaxLinksPerEnd) return;

            var last = Mathf.Min(count, MaxLinksPerEnd - 1);
            for (var i = last; i > index; i--)
                scratch[i] = scratch[i - 1];

            scratch[index] = link;
            if (count < MaxLinksPerEnd) count++;
        }

        private readonly struct Endpoint
        {
            public Endpoint(int pathIndex, bool isEnd, Vector2 position)
            {
                PathIndex = pathIndex;
                IsEnd = isEnd;
                Position = position;
            }

            public int PathIndex { get; }
            public bool IsEnd { get; }
            public Vector2 Position { get; }
        }
    }
}
