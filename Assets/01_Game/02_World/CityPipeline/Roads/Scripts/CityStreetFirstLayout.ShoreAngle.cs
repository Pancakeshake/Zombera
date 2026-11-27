using UnityEngine;
using Zombera.World.CityPipeline.WorldBuilder;

namespace Zombera.World.Roads
{
    // The grid bearing a town takes from the water beside it.
    public static partial class CityStreetFirstLayout
    {
        /// <summary>Mean bearing of the water edge over the cells marked in <paramref name="edge" />.</summary>
        private static bool TryShoreBearing(bool[] wet, bool[] edge, int width, int height, out float angle)
        {
            var sin = 0f;
            var cos = 0f;
            for (var z = 1; z < height - 1; z++)
            for (var x = 1; x < width - 1; x++)
            {
                var index = z * width + x;
                if (!wet[index] || !edge[index])
                    continue;
                var gx = (wet[index + 1] ? 1f : 0f) - (wet[index - 1] ? 1f : 0f);
                var gz = (wet[index + width] ? 1f : 0f) - (wet[index - width] ? 1f : 0f);
                if (Mathf.Abs(gx) + Mathf.Abs(gz) < 0.5f)
                    continue;
                var tangent = Mathf.Atan2(gz, gx) + Mathf.PI * 0.5f;
                sin += Mathf.Sin(2f * tangent);
                cos += Mathf.Cos(2f * tangent);
            }

            angle = 0.5f * Mathf.Atan2(sin, cos);
            return Mathf.Sqrt(sin * sin + cos * cos) >= 4f;
        }

        private sealed partial class Surface
        {
            /// <summary>
            ///     Grid axis that follows the shore the city actually touches. A town that touches no
            ///     water still keeps its shore angle when a lake or the sea is in its raster
            ///     (LakeOrOceanNearRegion), so that water gives the bearing then.
            /// </summary>
            private float MeasureShoreAngle(int seed)
            {
                var wet = new bool[Width * Height];
                var open = new bool[wet.Length];
                var edge = new bool[wet.Length];
                for (var i = 0; i < wet.Length; i++)
                {
                    var cls = WaterClass(CellCenter(i % Width, i / Width));
                    wet[i] = cls != WorldWaterClass.None;
                    open[i] = cls == WorldWaterClass.Ocean || cls == WorldWaterClass.Lake;
                    edge[i] = wet[i] && TouchesRegion(i % Width, i / Width);
                }

                if (TryShoreBearing(wet, edge, Width, Height, out var angle) ||
                    TryShoreBearing(open, open, Width, Height, out angle))
                    return angle;
                var rng = new System.Random(unchecked(seed * 73856093));
                return ((float)rng.NextDouble() - 0.5f) * 0.35f;
            }
        }
    }
}
