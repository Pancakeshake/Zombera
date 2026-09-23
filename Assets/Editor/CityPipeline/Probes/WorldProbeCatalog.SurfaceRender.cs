#if UNITY_EDITOR
// WorldProbeCatalog.SurfaceRender.cs
// A FIXED-RIG top-down render of the terrain material, with luma statistics, so "does it look blended"
// becomes a number that can be compared across a change.
//
// WHY: the paint census says the ALPHA is smooth, so the hard boundaries the eye sees are produced by the
// shader - and the shader is the one layer no alphamap probe can measure. This renders the material and
// reports what changed: bright speckle (the artifact that forced HeightBlended and blocked linear
// blending) and EDGE HARDNESS.
//
// Edge hardness is the metric that matters here. A blend is smooth when neighbouring pixels differ
// slightly and a hard edge is when they differ a lot, so the mean and the upper tail of |luma delta|
// between horizontally adjacent pixels separate the two cases far better than a mean ever can.
//
// THE RIG IS FIXED AND DOCUMENTED because the whole value is comparability: same tile, same span, same
// resolution, same clear colour, every run. Change any of them and the numbers stop being comparable to
// the recorded base and to each other. The PNG is written alongside the numbers so a number that improves
// while the image regresses is caught rather than believed.

using System.Globalization;
using System.IO;
using System.Text;
using UnityEngine;
using Zombera.World.CityPipeline.WorldBuilder;

namespace Zombera.Editor
{
    public static partial class WorldProbeCatalog
    {
        public const string SurfaceRenderProbe = "surface-render";

        // ---- fixed rig. Do not tune these per run: the metrics are only comparable within one rig. ----
        private const int RenderWidth = 800;
        private const int RenderHeight = 500;

        /// <summary>Horizontal world span of the frame. 240 m matches the recorded sparkle base case.</summary>
        private const float RenderSpanMeters = 240f;

        private const float CameraHeightAboveTerrain = 300f;

        /// <summary>Luma above which a pixel counts as sparkle; the recorded base used 215.</summary>
        private const int SparkleLuma = 215;

        /// <summary>A neighbour delta at or above this counts as a hard edge, not a gradient.</summary>
        private const int HardEdgeDelta = 25;

        private static EditorJobResult RunSurfaceRender(int sampleBudget)
        {
            _ = sampleBudget;
            if (!TryResolveRenderTarget(out var terrain, out var reason))
                return EditorJobResult.Failure(reason);

            var data = terrain.terrainData;
            var origin = terrain.transform.position;
            // Place the camera relative to the SURFACE, not the terrain's bounding-box top. A tile's
            // transform.position.y is its BASE and size.y its full vertical extent, so a box-top camera
            // sits hundreds of metres above ground that may be near sea level - which is how the first
            // version of this rig returned an all-black frame on a tile that has terrain in it.
            var centreX = origin.x + data.size.x * 0.5f;
            var centreZ = origin.z + data.size.z * 0.5f;
            var surfaceY = terrain.SampleHeight(new Vector3(centreX, 0f, centreZ)) + origin.y;
            var cameraY = surfaceY + CameraHeightAboveTerrain;
            var centre = new Vector3(centreX, cameraY, centreZ);

            // orthographicSize is HALF THE VERTICAL extent, so a landscape frame spanning RenderSpanMeters
            // horizontally needs it scaled by the aspect or the span and the numbers both move.
            var orthoSize = RenderSpanMeters * 0.5f * RenderHeight / RenderWidth;

            var cameraObject = new GameObject("SurfaceRenderProbeCamera");
            RenderTexture target = null;
            try
            {
                var camera = cameraObject.AddComponent<Camera>();
                camera.transform.position = centre;
                camera.transform.rotation = Quaternion.Euler(90f, 0f, 0f);
                camera.orthographic = true;
                camera.orthographicSize = orthoSize;
                camera.nearClipPlane = 0.1f;
                // Far enough to reach the lowest ground the tile can hold, so elevation cannot put the
                // surface outside the frustum.
                camera.farClipPlane = CameraHeightAboveTerrain + data.size.y + 10f;
                camera.clearFlags = CameraClearFlags.SolidColor;
                // Pure black: any pixel the terrain does not cover is unmistakable, and it cannot be
                // mistaken for a bright surface in the luma histogram.
                camera.backgroundColor = Color.black;
                camera.allowHDR = false;
                camera.allowMSAA = false;
                camera.useOcclusionCulling = false;
                camera.cullingMask = ~0;

                target = new RenderTexture(RenderWidth, RenderHeight, 24, RenderTextureFormat.ARGB32)
                {
                    filterMode = FilterMode.Point
                };
                camera.targetTexture = target;
                camera.Render();

                var previous = RenderTexture.active;
                RenderTexture.active = target;
                var texture = new Texture2D(RenderWidth, RenderHeight, TextureFormat.RGB24, false);
                texture.ReadPixels(new Rect(0, 0, RenderWidth, RenderHeight), 0, 0);
                texture.Apply();
                RenderTexture.active = previous;

                var pixels = texture.GetPixels32();
                if (IsFrameEmpty(pixels))
                {
                    UnityEngine.Object.DestroyImmediate(texture);
                    return EditorJobResult.Failure(
                        "the render is entirely black, so the rig did not see the terrain: surfaceY=" +
                        surfaceY.ToString("F0", CultureInfo.InvariantCulture) +
                        " cameraY=" + cameraY.ToString("F0", CultureInfo.InvariantCulture) +
                        " orthoSize=" + orthoSize.ToString("F2", CultureInfo.InvariantCulture) +
                        " - refusing to report a metric that would read as a perfect result");
                }

                var pngPath = WritePng(texture, terrain.name);
                UnityEngine.Object.DestroyImmediate(texture);

                var builder = new StringBuilder();
                builder.AppendLine("=== surface render (fixed rig) ===");
                builder.AppendLine("terrain=" + terrain.name +
                                   " tileSize=" + data.size.x.ToString("F0", CultureInfo.InvariantCulture) + "m" +
                                   " alphamap=" + data.alphamapWidth);
                builder.AppendLine("rig=" + RenderWidth + "x" + RenderHeight +
                                   " span=" + RenderSpanMeters.ToString("F0", CultureInfo.InvariantCulture) +
                                   "m orthoSize=" + orthoSize.ToString("F2", CultureInfo.InvariantCulture) +
                                   " metresPerPixel=" +
                                   (RenderSpanMeters / RenderWidth).ToString("F3", CultureInfo.InvariantCulture) +
                                   " surfaceY=" + surfaceY.ToString("F0", CultureInfo.InvariantCulture) +
                                   " cameraY=" + cameraY.ToString("F0", CultureInfo.InvariantCulture) +
                                   " clear=black");
                builder.AppendLine("png=" + pngPath);
                builder.AppendLine();
                AppendLuma(builder, pixels);
                builder.AppendLine();
                AppendEdgeHardness(builder, pixels);

                return EditorJobResult.Success(builder.ToString());
            }
            catch (System.Exception exception)
            {
                return EditorJobResult.Failure(exception.GetType().Name + ": " + exception.Message);
            }
            finally
            {
                if (target != null)
                {
                    target.Release();
                    UnityEngine.Object.DestroyImmediate(target);
                }

                UnityEngine.Object.DestroyImmediate(cameraObject);
            }
        }

        private static bool TryResolveRenderTarget(out Terrain terrain, out string reason)
        {
            terrain = null;
            var terrains = Terrain.activeTerrains;
            if (terrains == null || terrains.Length == 0)
            {
                reason = "no active terrain; build the world first";
                return false;
            }

            // A fixed tile name keeps the subject identical between runs; the centred tile of the sorted
            // grid is the fallback so the map edge (which paints differently) is not the subject.
            for (var i = 0; i < terrains.Length; i++)
            {
                if (terrains[i] != null && terrains[i].terrainData != null && terrains[i].name == "Terrain_7_3")
                {
                    terrain = terrains[i];
                    reason = null;
                    return true;
                }
            }

            var ordered = SortedTiles(terrains);
            if (ordered.Count == 0)
            {
                reason = "no terrain with TerrainData";
                return false;
            }

            terrain = ordered[ordered.Count / 2].Terrain;
            reason = null;
            return true;
        }

        private static string WritePng(Texture2D texture, string terrainName)
        {
            var directory = Path.Combine(ProjectRootForProbes, "artifacts", "surface");
            Directory.CreateDirectory(directory);
            var path = Path.Combine(directory, "sparkle-" + terrainName + ".png");
            File.WriteAllBytes(path, texture.EncodeToPNG());
            return path;
        }

        /// <summary>Assets' parent directory, so probe artifacts land beside the other probe reports.</summary>
        private static string ProjectRootForProbes
        {
            get
            {
                var parent = Directory.GetParent(Application.dataPath);
                return parent != null ? parent.FullName : Application.dataPath;
            }
        }

        private static void AppendLuma(StringBuilder builder, Color32[] pixels)
        {
            double sum = 0d;
            double sumSquares = 0d;
            var sparkle = 0;
            var veryPale = 0;
            var black = 0;
            for (var i = 0; i < pixels.Length; i++)
            {
                var luma = Luma(pixels[i]);
                sum += luma;
                sumSquares += luma * luma;
                if (luma > SparkleLuma)
                    sparkle++;
                if (luma > 235)
                    veryPale++;
                if (luma < 2)
                    black++;
            }

            var count = Mathf.Max(1, pixels.Length);
            var mean = sum / count;
            var variance = sumSquares / count - mean * mean;
            builder.AppendLine("=== luma ===");
            builder.AppendLine("meanLuma=" + mean.ToString("F2", CultureInfo.InvariantCulture) +
                               " stdDev=" + Mathf.Sqrt((float)Mathf.Max(0f, (float)variance))
                                   .ToString("F2", CultureInfo.InvariantCulture));
            builder.AppendLine("sparkle(>" + SparkleLuma + ")=" + Percent(sparkle, count) +
                               "  veryPale(>235)=" + Percent(veryPale, count) +
                               "  black(<2)=" + Percent(black, count));
            builder.AppendLine("READ: sparkle is the artifact that made HeightBlended mandatory - measured");
            builder.AppendLine("1.848% under NormalizedLinear against 0.000% under HeightBlended. A blend-mode");
            builder.AppendLine("change is only safe when this is at or below 0.05%.");
            builder.AppendLine("black means the terrain did not cover the frame; if it is large the rig missed.");
        }

        /// <summary>
        ///     Edge hardness over horizontally adjacent pixel pairs. A smooth blend moves luma a little per
        ///     pixel and piles up near zero; a hard texel boundary moves it a lot and shows up in the mean
        ///     and, more sharply, in the tail.
        /// </summary>
        private static void AppendEdgeHardness(StringBuilder builder, Color32[] pixels)
        {
            double sum = 0d;
            var hard = 0;
            var pairs = 0;
            var over40 = 0;
            for (var y = 0; y < RenderHeight; y++)
            {
                var row = y * RenderWidth;
                for (var x = 1; x < RenderWidth; x++)
                {
                    var a = Luma(pixels[row + x - 1]);
                    var b = Luma(pixels[row + x]);
                    var delta = a > b ? a - b : b - a;
                    sum += delta;
                    pairs++;
                    if (delta >= HardEdgeDelta)
                        hard++;
                    if (delta >= 40)
                        over40++;
                }
            }

            var mean = pairs > 0 ? sum / pairs : 0d;
            builder.AppendLine("=== edge hardness (horizontal pixel pairs) ===");
            builder.AppendLine("pairs=" + pairs +
                               " meanAbsLumaDelta=" + mean.ToString("F3", CultureInfo.InvariantCulture) +
                               " hard(>=" + HardEdgeDelta + ")=" + Percent(hard, pairs) +
                               " severe(>=40)=" + Percent(over40, pairs));
            builder.AppendLine("READ: this is the direct measure of what the eye calls a hard boundary. A wide,");
            builder.AppendLine("smooth blend lowers meanAbsLumaDelta and the tail together; a per-texel winner");
            builder.AppendLine("flip raises the tail even when the mean barely moves. Compare like for like:");
            builder.AppendLine("the same rig, the same tile, both runs.");
        }

        private static int Luma(Color32 c) => (c.r * 299 + c.g * 587 + c.b * 114) / 1000;

        /// <summary>
        ///     True when essentially nothing was drawn. Without this the luma statistics of an empty frame
        ///     read as a flawless result: zero sparkle, zero edge hardness, perfect blend.
        /// </summary>
        private static bool IsFrameEmpty(Color32[] pixels)
        {
            var black = 0;
            for (var i = 0; i < pixels.Length; i++)
            {
                if (Luma(pixels[i]) < 2)
                    black++;
            }

            return black >= pixels.Length * 99 / 100;
        }

        private static string Percent(int part, int whole) =>
            whole <= 0
                ? "n/a"
                : (100f * part / whole).ToString("F3", CultureInfo.InvariantCulture) + "%";
    }
}
#endif
