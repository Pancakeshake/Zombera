// HeightGrid.cs — the recorded chain heightfield and its one bilinear sampler, split out of ChainInputs so
// sibling labs (building-lab) can link this file alone. Self-contained by design: System only plus
// System.Text.Json for the manifest, no sandbox types, no Unity. The grid is the 15 m landform after
// tunnels (chain/seed-<n>/landform-heights-post-tunnels.f32): it does NOT carry road stamping, pad
// flattening or lot terrain, so slope read here approximates the live terrain, it does not reproduce it.

using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;

namespace Zombera.Sandbox.Sim
{
    internal sealed class HeightGrid
    {
        public const string PostTunnelsFileName = "landform-heights-post-tunnels.f32";

        private readonly float[] _samples;

        public HeightGrid(float[] samples, int width, int height, float cellSize, float originX, float originZ,
            float seaLevelWorldY)
        {
            if (samples == null || samples.Length != width * height)
                throw new ArgumentException("samples must hold width * height floats", nameof(samples));
            _samples = samples;
            Width = width;
            Height = height;
            CellSize = cellSize;
            OriginX = originX;
            OriginZ = originZ;
            SeaLevelWorldY = seaLevelWorldY;
        }

        public int Width { get; }
        public int Height { get; }
        public float CellSize { get; }
        public float OriginX { get; }
        public float OriginZ { get; }
        public float SeaLevelWorldY { get; }

        /// <summary>The recorded samples, row-major (index = z * Width + x).</summary>
        public float[] Samples => _samples;

        /// <summary>
        ///     Loads one recorded seed: the grid from chain/seed-&lt;n&gt;/manifest.json and the post-tunnels heights.
        /// </summary>
        public static HeightGrid LoadChain(string repoRoot, int seed)
        {
            var chain = Path.Combine(repoRoot, "artifacts", "offline-world", "chain", "seed-" + seed);
            using var manifest = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(chain, "manifest.json")));
            var root = manifest.RootElement;
            var grid = Property(root, "grid");
            var width = Property(grid, "width").GetInt32();
            var height = Property(grid, "height").GetInt32();
            var cellSize = Property(grid, "cellSizeMeters").GetSingle();
            var originX = 0f;
            var originZ = 0f;
            if (TryProperty(grid, "originXZ", out var origin) && origin.ValueKind == JsonValueKind.Array)
            {
                originX = origin[0].GetSingle();
                originZ = origin[1].GetSingle();
            }

            var seaLevel = TryProperty(root, "seaLevelWorldY", out var sea) ? sea.GetSingle() : 0f;
            var samples = LoadSamples(Path.Combine(chain, PostTunnelsFileName), width, height);
            return new HeightGrid(samples, width, height, cellSize, originX, originZ, seaLevel);
        }

        /// <summary>Reads a raw little-endian float32 grid of exactly width * height samples.</summary>
        public static float[] LoadSamples(string path, int width, int height)
        {
            if (!File.Exists(path)) throw new FileNotFoundException("recorded heights missing", path);
            var bytes = File.ReadAllBytes(path);
            var expected = width * height * 4;
            if (bytes.Length != expected)
                throw new InvalidDataException(path + " is " + bytes.Length + " bytes; expected " + expected);
            var floats = MemoryMarshal.Cast<byte, float>(new ReadOnlySpan<byte>(bytes));
            var heights = new float[width * height];
            for (var i = 0; i < heights.Length; i++) heights[i] = floats[i];
            return heights;
        }

        /// <summary>Bilinear height; outside the grid it returns sea level.</summary>
        public float HeightAt(float x, float z)
        {
            var fx = (x - OriginX) / CellSize;
            var fz = (z - OriginZ) / CellSize;
            if (fx < 0f || fz < 0f || fx > Width - 1 || fz > Height - 1) return SeaLevelWorldY;

            var x0 = (int)Math.Floor(fx);
            var z0 = (int)Math.Floor(fz);
            if (x0 >= Width - 1) x0 = Width - 2;
            if (z0 >= Height - 1) z0 = Height - 2;
            var tx = fx - x0;
            var tz = fz - z0;
            var h00 = _samples[z0 * Width + x0];
            var h10 = _samples[z0 * Width + x0 + 1];
            var h01 = _samples[(z0 + 1) * Width + x0];
            var h11 = _samples[(z0 + 1) * Width + x0 + 1];
            var top = h00 + (h10 - h00) * tx;
            var bottom = h01 + (h11 - h01) * tx;
            return top + (bottom - top) * tz;
        }

        /// <summary>
        ///     Slope in degrees from a central difference of <see cref="HeightAt" /> over ±<paramref name="stepMeters" />.
        ///     The default step is one cell, the finest the 15 m record can honestly resolve.
        /// </summary>
        public float SlopeDegreesAt(float x, float z, float stepMeters = 0f)
        {
            var step = stepMeters > 0f ? stepMeters : CellSize;
            var dx = (HeightAt(x + step, z) - HeightAt(x - step, z)) / (2f * step);
            var dz = (HeightAt(x, z + step) - HeightAt(x, z - step)) / (2f * step);
            return (float)(Math.Atan(Math.Sqrt(dx * dx + dz * dz)) * 180.0 / Math.PI);
        }

        private static JsonElement Property(JsonElement element, string name)
        {
            if (TryProperty(element, name, out var value)) return value;
            throw new InvalidDataException("manifest is missing '" + name + "'");
        }

        private static bool TryProperty(JsonElement element, string name, out JsonElement value)
        {
            foreach (var property in element.EnumerateObject())
            {
                if (!string.Equals(property.Name, name, StringComparison.OrdinalIgnoreCase)) continue;
                value = property.Value;
                return true;
            }

            value = default;
            return false;
        }
    }
}
