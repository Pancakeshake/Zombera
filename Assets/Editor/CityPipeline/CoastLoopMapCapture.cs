#if UNITY_EDITOR
// CoastLoopMapCapture.cs
// Land/sea maps for the coastline iteration loop, sampled straight from the terrain heightmaps.
//
// WHY NOT A SCENE RENDER: the loop step ends at BuildWaterSurfaces, which is BEFORE PaintNaturalSurfaces,
// so the terrain still has its unpainted material. A lit camera render of that is a washed-out white field
// in which the coastline is invisible (verified on seed 1). A manual Camera.Render() also does not pick up
// the Crest ocean, so the sea reads as more terrain. Sampling the heightmaps instead gives an unambiguous
// land/sea boundary at exactly sea level, costs no scene mutation, cannot dirty the scene, and cannot leak
// a RenderTexture. Colour is a hypsometric ramp, not a material, so it is identical run to run.

using System;
using System.IO;
using UnityEngine;

namespace Zombera.Editor
{
    /// <summary>Heightmap-derived land/sea maps for the coastline loop. Writes PNGs and nothing else.</summary>
    public static class CoastLoopMapCapture
    {
        public const string MapFileName = "coast-map.png";
        public const string EdgeFileName = "coast-edge.png";

        private const int MapResolution = 1280;
        private const int ZoomResolution = 1024;

        /// <summary>Side of the south-west zoom, as a fraction of the whole map.</summary>
        private const float ZoomSpanFraction = 0.32f;

        // Ramp tied to the AUTHORED beach band (0..OceanBeachMaxElevationMeters = 0..7 m). Painting 0..12 m
        // as sand overstated the beach badly: the measured beach median is 20 m wide, but the map showed a
        // coastal plain. The instrument has to agree with the profile or it misleads.
        private const float WetSandTopMeters = 1f;
        private const float DrySandTopMeters = 7f;
        private const float LowlandTopMeters = 70f;
        private const float MidlandTopMeters = 200f;
        private const float HighlandTopMeters = 480f;
        private const float OceanFullDepthMeters = 80f;
        private const float PeakRangeMeters = 400f;

        /// <summary>Renders the whole-map and corner-zoom shots into <paramref name="directory"/>.</summary>
        public static string CaptureAll(string directory)
        {
            var terrains = Terrain.activeTerrains;
            if (terrains == null || terrains.Length == 0)
                return "none (no active terrain)";

            try
            {
                Directory.CreateDirectory(directory);
            }
            catch (Exception exception)
            {
                return "failed: " + exception.Message;
            }

            var samplers = BuildSamplers(terrains);
            var bounds = TerrainBounds(terrains);
            var written = CaptureInto(samplers, bounds, directory);
            return written;
        }

        private static string CaptureInto(Sampler[] samplers, Bounds bounds, string directory)
        {
            var parts = new System.Collections.Generic.List<string>(2);
            var minXZ = new Vector2(bounds.min.x, bounds.min.z);
            var sizeXZ = new Vector2(bounds.size.x, bounds.size.z);

            var mapPath = Path.Combine(directory, MapFileName);
            AppendMap(parts, mapPath, MapFileName, samplers, minXZ, sizeXZ, MapResolution);

            var zoomPath = Path.Combine(directory, EdgeFileName);
            AppendMap(parts, zoomPath, EdgeFileName, samplers, minXZ, sizeXZ * ZoomSpanFraction, ZoomResolution);

            return parts.Count == 0 ? "failed" : string.Join(",", parts);
        }

        /// <summary>
        /// Renders one map and reports what actually happened. An all-NaN raster used to be written as a
        /// black PNG and reported as success, which silently looked like a real result; a zero-sample map
        /// is now called out explicitly.
        /// </summary>
        private static void AppendMap(
            System.Collections.Generic.List<string> parts,
            string path,
            string label,
            Sampler[] samplers,
            Vector2 minXZ,
            Vector2 sizeXZ,
            int resolution)
        {
            if (!WriteMap(path, samplers, minXZ, sizeXZ, resolution, out var sampled))
            {
                parts.Add(label + "(WRITE_FAILED)");
                return;
            }

            parts.Add(sampled == 0 ? label + "(EMPTY:no terrain sampled)" : label + "(" + sampled + ")");
        }

        // ---------------------------------------------------------------- sampling

        private static Sampler[] BuildSamplers(Terrain[] terrains)
        {
            var samplers = new Sampler[terrains.Length];
            for (var i = 0; i < terrains.Length; i++)
                samplers[i] = new Sampler(terrains[i]);
            return samplers;
        }

        /// <summary>
        /// Union of the terrain FOOTPRINTS. Encapsulating transform positions alone yields the range of
        /// tile CENTRES, which is one tile short on every side and offset by half a tile - measured on the
        /// 12x12 Large grid it produced -500..10500 instead of the true -1000..11000.
        /// </summary>
        private static Bounds TerrainBounds(Terrain[] terrains)
        {
            var first = terrains[0];
            var bounds = new Bounds(
                first.transform.position + first.terrainData.size * 0.5f, first.terrainData.size);
            for (var i = 1; i < terrains.Length; i++)
            {
                var terrain = terrains[i];
                bounds.Encapsulate(new Bounds(
                    terrain.transform.position + terrain.terrainData.size * 0.5f, terrain.terrainData.size));
            }

            return bounds;
        }

        // ---------------------------------------------------------------- raster

        private static bool WriteMap(
            string path,
            Sampler[] samplers,
            Vector2 minXZ,
            Vector2 sizeXZ,
            int resolution,
            out int sampled)
        {
            sampled = 0;
            try
            {
                var pixels = new Color32[resolution * resolution];
                sampled = Rasterise(pixels, resolution, samplers, minXZ, sizeXZ);

                var texture = new Texture2D(resolution, resolution, TextureFormat.RGBA32, false);
                texture.SetPixels32(pixels);
                texture.Apply();
                File.WriteAllBytes(path, texture.EncodeToPNG());
                UnityEngine.Object.DestroyImmediate(texture);
                return true;
            }
            catch (Exception exception)
            {
                Debug.LogWarning("[CoastLoop] map '" + path + "' failed: " + exception.Message);
                return false;
            }
        }

        /// <summary>Fills <paramref name="pixels"/> and returns how many landed inside a real terrain.</summary>
        private static int Rasterise(
            Color32[] pixels, int resolution, Sampler[] samplers, Vector2 minXZ, Vector2 sizeXZ)
        {
            var stepX = sizeXZ.x / resolution;
            var stepZ = sizeXZ.y / resolution;
            var sampled = 0;

            // Terrains tile the map, so consecutive pixels almost always land in the same one. Caching the
            // last hit turns the per-pixel terrain search into a single containment test.
            var cached = 0;
            for (var py = 0; py < resolution; py++)
            {
                var z = minXZ.y + (py + 0.5f) * stepZ;
                var row = py * resolution;
                for (var px = 0; px < resolution; px++)
                {
                    var x = minXZ.x + (px + 0.5f) * stepX;
                    var found = samplers[cached].TrySample(x, z, out var metres);
                    if (!found)
                        found = TrySampleAny(samplers, x, z, ref cached, out metres);

                    if (found)
                        sampled++;
                    pixels[row + px] = ToColour(found ? metres : float.NaN);
                }
            }

            return sampled;
        }

        private static bool TrySampleAny(
            Sampler[] samplers, float x, float z, ref int cached, out float metres)
        {
            for (var i = 0; i < samplers.Length; i++)
            {
                if (!samplers[i].TrySample(x, z, out metres))
                    continue;
                cached = i;
                return true;
            }

            metres = 0f;
            return false;
        }

        // ---------------------------------------------------------------- colour

        /// <summary>Hypsometric ramp keyed on sea level, so the coast edge is the sand/blue transition.</summary>
        private static Color32 ToColour(float metres)
        {
            if (float.IsNaN(metres))
                return new Color32(18, 18, 22, 255);

            if (metres < 0f)
            {
                var depth = Mathf.Clamp01(-metres / OceanFullDepthMeters);
                return Color32.Lerp(
                    new Color32(74, 142, 199, 255), new Color32(7, 19, 58, 255), depth);
            }

            if (metres < WetSandTopMeters)
                return new Color32(216, 204, 160, 255);
            if (metres < DrySandTopMeters)
                return new Color32(206, 189, 137, 255);

            var sand = new Color32(206, 189, 137, 255);
            var lowland = new Color32(92, 134, 72, 255);
            var upland = new Color32(141, 140, 78, 255);
            var rock = new Color32(114, 92, 66, 255);
            var peak = new Color32(227, 229, 233, 255);

            if (metres < LowlandTopMeters)
                return Color32.Lerp(sand, lowland, Mathf.InverseLerp(DrySandTopMeters, LowlandTopMeters, metres));
            if (metres < MidlandTopMeters)
                return Color32.Lerp(lowland, upland, Mathf.InverseLerp(LowlandTopMeters, MidlandTopMeters, metres));
            if (metres < HighlandTopMeters)
                return Color32.Lerp(upland, rock, Mathf.InverseLerp(MidlandTopMeters, HighlandTopMeters, metres));

            return Color32.Lerp(rock, peak, Mathf.Clamp01((metres - HighlandTopMeters) / PeakRangeMeters));
        }

        // ---------------------------------------------------------------- terrain access

        /// <summary>One terrain's heightmap, flattened for direct bilinear sampling in world XZ.</summary>
        private sealed class Sampler
        {
            private readonly float[] _metres;
            private readonly int _width;
            private readonly int _height;
            private readonly Vector2 _origin;
            private readonly Vector2 _size;
            private readonly float _originY;

            public Sampler(Terrain terrain)
            {
                var data = terrain.terrainData;
                _width = data.heightmapResolution;
                _height = data.heightmapResolution;
                var origin = terrain.transform.position;
                var size = data.size;
                _origin = new Vector2(origin.x, origin.z);
                _size = new Vector2(size.x, size.z);
                // Height is relative to the terrain transform, and on the Large tier that transform sits at
                // y = -200 with size.y = 1600, so omitting it reads every sample exactly 200 m too high.
                _originY = origin.y;

                // GetHeights returns [y, x] normalised 0..1; bake to metres once so sampling is branch-free.
                var raw = data.GetHeights(0, 0, _width, _height);
                _metres = new float[_width * _height];
                for (var y = 0; y < _height; y++)
                {
                    var row = y * _width;
                    for (var x = 0; x < _width; x++)
                        _metres[row + x] = raw[y, x] * size.y;
                }
            }

            public bool TrySample(float worldX, float worldZ, out float metres)
            {
                var u = (worldX - _origin.x) / _size.x;
                var v = (worldZ - _origin.y) / _size.y;
                if (u < 0f || u > 1f || v < 0f || v > 1f)
                {
                    metres = 0f;
                    return false;
                }

                var fx = u * (_width - 1);
                var fy = v * (_height - 1);
                var x0 = (int)fx;
                var y0 = (int)fy;
                var x1 = x0 + 1 < _width ? x0 + 1 : x0;
                var y1 = y0 + 1 < _height ? y0 + 1 : y0;
                var tx = fx - x0;
                var ty = fy - y0;

                var top = Mathf.Lerp(_metres[y0 * _width + x0], _metres[y0 * _width + x1], tx);
                var bottom = Mathf.Lerp(_metres[y1 * _width + x0], _metres[y1 * _width + x1], tx);
                metres = _originY + Mathf.Lerp(top, bottom, ty);
                return true;
            }
        }
    }
}
#endif
