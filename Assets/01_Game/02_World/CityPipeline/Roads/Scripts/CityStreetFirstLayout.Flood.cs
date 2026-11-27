using UnityEngine;
using Zombera.World.CityPipeline.WorldBuilder;

namespace Zombera.World.Roads
{
    // Floodplain mask: natural ground within the review's bank band of the nearest lake or river
    // surface. The graded field hides it (the pads raise the ground), so this reads the natural
    // target the review measures.
    public static partial class CityStreetFirstLayout
    {
        private const float FloodReachMeters = 160f;
        private const float FloodAboveMeters = 1f;
        private const float FloodBelowMeters = 5f;

        private sealed partial class Surface
        {
            private float[] _floodDistance;
            private float[] _floodLevel;

            private void BuildFloodField(LandformField natural)
            {
                _floodDistance = null;
                _floodLevel = null;
                if (natural == null || _plan?.WaterClass == null)
                    return;
                var width = _plan.Width;
                var height = _plan.Height;
                if (width < 2 || height < 2)
                    return;
                var distance = new float[width * height];
                var level = new float[width * height];
                for (var i = 0; i < distance.Length; i++)
                {
                    var cls = _plan.WaterClass[i];
                    var wet = cls == WorldWaterClass.Lake || cls == WorldWaterClass.River;
                    distance[i] = wet ? 0f : float.MaxValue;
                    level[i] = wet ? _plan.SurfaceWorldY[i] : 0f;
                }

                var step = _plan.CellSizeMeters;
                var diagonal = step * 1.41421f;
                _floodDistance = distance;
                _floodLevel = level;
                _natural = natural;
                for (var z = 1; z < height; z++)
                for (var x = 1; x < width; x++)
                {
                    var i = z * width + x;
                    Relax(i, i - 1, step);
                    Relax(i, i - width, step);
                    Relax(i, i - width - 1, diagonal);
                    Relax(i, i - width + 1, diagonal);
                }

                for (var z = height - 2; z >= 0; z--)
                for (var x = width - 2; x >= 0; x--)
                {
                    var i = z * width + x;
                    Relax(i, i + 1, step);
                    Relax(i, i + width, step);
                    Relax(i, i + width + 1, diagonal);
                    Relax(i, i + width - 1, diagonal);
                }
            }

            private LandformField _natural;

            private void Relax(int target, int source, float step)
            {
                if (_floodDistance[source] == float.MaxValue)
                    return;
                var candidate = _floodDistance[source] + step;
                if (candidate >= _floodDistance[target])
                    return;
                _floodDistance[target] = candidate;
                _floodLevel[target] = _floodLevel[source];
            }

            public bool IsFloodAt(Vector2 point)
            {
                if (_floodDistance == null || _natural == null)
                    return false;
                var x = Mathf.FloorToInt((point.x - _plan.OriginXZ.x) / _plan.CellSizeMeters);
                var z = Mathf.FloorToInt((point.y - _plan.OriginXZ.y) / _plan.CellSizeMeters);
                if (x < 0 || z < 0 || x >= _plan.Width || z >= _plan.Height)
                    return false;
                var i = z * _plan.Width + x;
                if (_floodDistance[i] > FloodReachMeters)
                    return false;
                var ground = LandformFieldSampling.SampleBilinear(_natural, point.x, point.y);
                var water = _floodLevel[i];
                return ground >= water - FloodBelowMeters && ground <= water + FloodAboveMeters;
            }
        }
    }
}
