// Samples landform context for rock exposure and talus deposition in both terrain mesh resolutions.
using System;
using Godot;
using ZomberaOrchHub.WorldSim;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotTerrainAndWaterBuilder
    {
        private const float LandformCellM = 32f;
        private const float ReliefRadiusM = 128f;
        private const float Diagonal = 0.70710678f;
        private static readonly Vector2[] ReliefDirections =
        {
            Vector2.Right, Vector2.Left, Vector2.Up, Vector2.Down,
            new(Diagonal, Diagonal), new(-Diagonal, Diagonal),
            new(Diagonal, -Diagonal), new(-Diagonal, -Diagonal)
        };

        private static ImageTexture BuildLandformTexture(WorldTerrainSampler terrain, float widthM, float depthM)
        {
            int width = Math.Max(1, (int)MathF.Ceiling(widthM / LandformCellM));
            int depth = Math.Max(1, (int)MathF.Ceiling(depthM / LandformCellM));
            var pixels = new byte[width * depth * 2];
            for (var z = 0; z < depth; z++)
            for (var x = 0; x < width; x++)
            {
                var center = new Vector2(x + 0.5f, z + 0.5f) * LandformCellM;
                var context = SampleLandform(terrain, center);
                var offset = (z * width + x) * 2;
                pixels[offset] = Quantize(context.X);
                pixels[offset + 1] = Quantize(context.Y);
            }
            using var image = Image.CreateFromData(width, depth, false, Image.Format.Rg8, pixels);
            return ImageTexture.CreateFromImage(image);
        }

        private static Vector2 SampleLandform(WorldTerrainSampler terrain, Vector2 center)
        {
            float height = terrain.Sample(center.X, center.Y), sum = 0f, uphill = 0f;
            foreach (var direction in ReliefDirections)
            {
                var p = center + direction * ReliefRadiusM;
                var rise = terrain.Sample(p.X, p.Y) - height;
                sum += rise;
                uphill = MathF.Max(uphill, rise);
            }
            // R encodes height relative to the surrounding slopes, G the steepest uphill approach.
            return new Vector2(0.5f - sum / (ReliefDirections.Length * 80f), uphill / ReliefRadiusM);
        }

        private static byte Quantize(float value) => (byte)MathF.Round(Math.Clamp(value, 0f, 1f) * 255f);
    }
}
