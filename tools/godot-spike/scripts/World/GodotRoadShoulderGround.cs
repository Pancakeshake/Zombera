// Samples the streamed terrain triangles for roads, fence posts and yard paving during their respective bakes.
using System;
using System.Collections.Generic;
using Godot;
using ZomberaOrchHub.WorldSim;

namespace Zombera.GodotSpike
{
    internal sealed class GodotRoadShoulderGround
    {
        private const int TileM = (int)GodotTerrainAndWaterBuilder.TileM;
        internal const int StepM = (int)GodotTerrainAndWaterBuilder.StepM;
        private const int Side = TileM / StepM + 1;
        private readonly Dictionary<Vector2I, Vector3[]> _tiles = new();
        private readonly int _tileLimit;
        private readonly Queue<Vector2I> _tileOrder;
        private readonly WorldTerrainSampler _terrain;
        private readonly GodotLotGrader _grader;
        private readonly Func<float, float, float, float> _grade;
        private readonly Func<float, float, bool> _protect;

        internal GodotRoadShoulderGround(WorldTerrainSampler terrain, GodotLotGrader grader)
            : this(terrain, grader, 0) { }

        internal GodotRoadShoulderGround(WorldTerrainSampler terrain, GodotLotGrader grader, int maxCachedTiles)
        {
            _terrain = terrain;
            _grader = grader;
            _tileLimit = maxCachedTiles;
            if (_tileLimit > 0) _tileOrder = new Queue<Vector2I>(_tileLimit);
            if (grader == null) return;
            _grade = grader.Grade;
            _protect = grader.ProtectGroundShelf;
        }

        internal GodotRoadShoulderGround NewWorker(int tileLimit) => new(_terrain, _grader, tileLimit);

        internal float HeightAt(float x, float z)
        {
            var key = new Vector2I(Mathf.FloorToInt(x / TileM), Mathf.FloorToInt(z / TileM));
            if (!_tiles.TryGetValue(key, out var points))
            {
                if (_tileOrder != null)
                {
                    if (_tileOrder.Count == _tileLimit) _tiles.Remove(_tileOrder.Dequeue());
                    _tileOrder.Enqueue(key);
                }
                points = GodotTerrainFastBuild.SampleNearSurface(_terrain, key.X * TileM, key.Y * TileM,
                    Side, StepM, 0f, _grade, _protect).Vertices;
                _tiles.Add(key, points);
            }
            float fx = (x - key.X * TileM) / StepM, fz = (z - key.Y * TileM) / StepM;
            int ix = Math.Clamp((int)fx, 0, Side - 2), iz = Math.Clamp((int)fz, 0, Side - 2);
            float u = fx - ix, v = fz - iz;
            int i = iz * Side + ix;
            var a = points[i].Y; var b = points[i + 1].Y; var c = points[i + Side].Y; var d = points[i + Side + 1].Y;
            return u + v <= 1f ? a + (b - a) * u + (c - a) * v : d + (c - d) * (1f - u) + (b - d) * (1f - v);
        }
    }
}
