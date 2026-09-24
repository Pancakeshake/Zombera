#if UNITY_EDITOR
// WorldProbeCatalog.SurfaceRender.cs
// A FIXED-RIG top-down render of the terrain material, with luma statistics AND a region-boundary measure.
//
// WHY: the paint census says the ALPHA is smooth, so the boundaries the eye sees are produced by the
// shader - and the shader is the one layer no alphamap probe can measure. This renders the material and
// reports what changed.
//
// The region-boundary section is the one that answers the actual question. The whole-frame statistics
// (meanAbsLumaDelta, hard adjacent pairs) count per-pixel variance, which a hard region boundary is
// indistinguishable from specks, normals or lighting inside - measured: the same-family cap moved the
// hard-pair count 258% while the picture looked the same. The boundary measure reports a WIDTH IN METRES,
// the same unit the alphamap probe uses, so the two are directly comparable.
//
// THE RIG IS FIXED AND DOCUMENTED because the whole value is comparability: same tile, same span, same
// resolution, same clear colour, every run. Change any of them and the numbers stop being comparable to
// the recorded base and to each other. The PNG is written alongside so a number that improves while the
// image regresses is caught rather than believed.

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

        /// <summary>Scan every Nth row when measuring boundaries; 4 keeps the sweep cheap and representative.</summary>
        private const int BoundaryScanStride = 4;

        private static EditorJobResult RunSurfaceRender(int sampleBudget)
        {
            _ = sampleBudget;
            var terrain = TryResolveRenderTarget(out var reason);
            if (terrain == null)
                return EditorJobResult.Failure(reason);

            if (!TryRenderTile(terrain, out var frame, out var error))
                return EditorJobResult.Failure(error);

            try
            {
                var builder = new StringBuilder();
                builder.AppendLine("=== surface render (fixed rig) ===");
                builder.AppendLine("terrain=" + terrain.name +
                                   " tileSize=" + terrain.terrainData.size.x.ToString("F0", CultureInfo.InvariantCulture) + "m" +
                                   " alphamap=" + terrain.terrainData.alphamapWidth);
                builder.AppendLine("rig=" + RenderWidth + "x" + RenderHeight +
                                   " span=" + RenderSpanMeters.ToString("F0", CultureInfo.InvariantCulture) +
                                   "m metresPerPixel=" +
                                   frame.MetresPerPixel.ToString("F3", CultureInfo.InvariantCulture) +
                                   " surfaceY=" + frame.SurfaceY.ToString("F0", CultureInfo.InvariantCulture) +
                                   " clear=black");
                builder.AppendLine("png=" + frame.PngPath);
                builder.AppendLine();

                AppendLumaSection(builder, frame);
                builder.AppendLine();
                AppendBoundarySection(builder, frame);
                builder.AppendLine();
                AppendFrameCensus(builder, terrain, frame);
                return EditorJobResult.Success(builder.ToString());
            }
            finally
            {
                frame.Dispose();
            }
        }

        /// <summary>One rendered frame plus the metadata needed to interpret it.</summary>
        internal struct RenderedFrame
        {
            public int Width;
            public int Height;
            public double[] Luma;
            public float MetresPerPixel;
            public float SurfaceY;
            public string PngPath;
            private Texture2D Texture;

            public void Attach(Texture2D texture) => Texture = texture;
            public void Dispose()
            {
                if (Texture != null)
                    UnityEngine.Object.DestroyImmediate(Texture);
                Texture = null;
            }

            /// <summary>
            ///     The world rectangle this frame actually covers. Reported because it is NOT simply the
            ///     span about the centre: the camera height follows the terrain under the centre, so the
            ///     visible extent moves with the ground - which is how a frame can be assumed to cross a
            ///     tile boundary and in fact sit entirely inside one tile.
            /// </summary>
            public string WorldCoverage()
            {
                var halfW = MetresPerPixel * Width * 0.5f;
                var halfH = MetresPerPixel * Height * 0.5f;
                return "\u00b1" + halfW.ToString("F0", CultureInfo.InvariantCulture) + "m x \u00b1" +
                       halfH.ToString("F0", CultureInfo.InvariantCulture) + "m about the frame centre";
            }
        }

        /// <summary>
        ///     Renders one tile with the fixed rig. Placement is relative to the SAMPLED SURFACE, not the
        ///     terrain's bounding-box top: a tile's transform.position.y is its base and size.y its full
        ///     vertical extent, so a box-top camera can sit hundreds of metres above ground that is near sea
        ///     level - which is how the first version returned an all-black frame on a tile that has terrain
        ///     in it.
        /// </summary>
        internal static bool TryRenderTile(Terrain terrain, out RenderedFrame frame, out string error)
        {
            if (terrain == null || terrain.terrainData == null)
            {
                frame = default;
                error = "terrain has no TerrainData";
                return false;
            }

            var o = terrain.transform.position;
            var s = terrain.terrainData.size;
            return TryRenderAt(
                terrain, o.x + s.x * 0.5f, o.z + s.z * 0.5f,
                RenderSpanMeters, RenderWidth, RenderHeight, terrain.name, out frame, out error);
        }

        /// <summary>
        ///     Renders an arbitrary world position at an arbitrary span. Exists because the fixed rig could
        ///     only ever centre on a TILE CENTRE, so it never crossed a tile boundary - and a seam lives on a
        ///     boundary. No probe in this project could show a tile seam at all until this overload.
        /// </summary>
        internal static bool TryRenderAt(
            Terrain terrain,
            float centreX,
            float centreZ,
            float spanMeters,
            int width,
            int height,
            string label,
            out RenderedFrame frame,
            out string error)
        {
            frame = default;
            error = null;
            if (terrain == null || terrain.terrainData == null)
            {
                error = "terrain has no TerrainData";
                return false;
            }

            var data = terrain.terrainData;
            var origin = terrain.transform.position;
            var surfaceY = terrain.SampleHeight(new Vector3(centreX, 0f, centreZ)) + origin.y;
            var cameraY = surfaceY + CameraHeightAboveTerrain;

            // orthographicSize is HALF THE VERTICAL extent, so a landscape frame spanning spanMeters
            // horizontally needs it scaled by the aspect or the span and the numbers both move.
            var orthoSize = spanMeters * 0.5f * height / width;

            var cameraObject = new GameObject("SurfaceRenderProbeCamera");
            RenderTexture target = null;
            try
            {
                var camera = cameraObject.AddComponent<Camera>();
                camera.transform.position = new Vector3(centreX, cameraY, centreZ);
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

                target = new RenderTexture(width, height, 24, RenderTextureFormat.ARGB32)
                {
                    filterMode = FilterMode.Point
                };
                camera.targetTexture = target;

                // Shadows OFF for the duration of the render, then restored. The rig measures the terrain
                // MATERIAL's luma; a cast shadow adds a dark region that has nothing to do with the blend, and
                // because it is cast from terrain geometry its boundary can be dead straight - which reads
                // exactly like a hard edge. Measured: the four-tile corner frame came back half pure black
                // from real cast shadow, over ground that is 130m above sea level and fully painted.
                // The lights are toggled rather than the camera because URP ignores Camera.shadowDistance.
                var lights = UnityEngine.Object.FindObjectsByType<Light>(
                    FindObjectsInactive.Include, FindObjectsSortMode.None);
                var shadowStates = new LightShadows[lights.Length];
                for (var i = 0; i < lights.Length; i++)
                {
                    shadowStates[i] = lights[i].shadows;
                    lights[i].shadows = LightShadows.None;
                }

                try
                {
                    camera.Render();
                }
                finally
                {
                    for (var i = 0; i < lights.Length; i++)
                    {
                        if (lights[i] != null)
                            lights[i].shadows = shadowStates[i];
                    }
                }

                var previous = RenderTexture.active;
                RenderTexture.active = target;
                var texture = new Texture2D(width, height, TextureFormat.RGB24, false);
                texture.ReadPixels(new Rect(0, 0, width, height), 0, 0);
                texture.Apply();
                RenderTexture.active = previous;

                var pixels = texture.GetPixels32();
                if (IsFrameEmpty(pixels))
                {
                    UnityEngine.Object.DestroyImmediate(texture);
                    error = "the render is entirely black, so the rig did not see the terrain: surfaceY=" +
                            surfaceY.ToString("F0", CultureInfo.InvariantCulture) +
                            " cameraY=" + cameraY.ToString("F0", CultureInfo.InvariantCulture) +
                            " - refusing to report a metric that would read as a perfect result";
                    return false;
                }

                frame = new RenderedFrame
                {
                    Width = width,
                    Height = height,
                    Luma = SurfaceRenderMetrics.LumaField(pixels),
                    MetresPerPixel = spanMeters / width,
                    SurfaceY = surfaceY,
                    PngPath = WritePng(texture, label)
                };
                frame.Attach(texture);
                return true;
            }
            catch (System.Exception exception)
            {
                error = exception.GetType().Name + ": " + exception.Message;
                return false;
            }
            finally
            {
                if (target != null)
                {
                    // Detach BEFORE releasing. A RenderTexture that is still some camera's targetTexture cannot be
                    // released without Unity logging "Releasing render texture that is set as
                    // Camera.targetTexture!" - the camera object is destroyed on the next line, so the order here
                    // matters and getting it wrong costs two errors per render on every seam-detail run.
                    if (cameraObject != null)
                    {
                        var camera = cameraObject.GetComponent<Camera>();
                        if (camera != null && camera.targetTexture == target)
                            camera.targetTexture = null;
                    }

                    target.Release();
                    UnityEngine.Object.DestroyImmediate(target);
                }

                UnityEngine.Object.DestroyImmediate(cameraObject);
            }
        }

        /// <summary>A fixed tile keeps the subject identical between runs; the centred tile is the fallback.</summary>
        private static Terrain TryResolveRenderTarget(out string reason)
        {
            reason = null;
            var terrains = Terrain.activeTerrains;
            if (terrains == null || terrains.Length == 0)
            {
                reason = "no active terrain; build the world first";
                return null;
            }

            for (var i = 0; i < terrains.Length; i++)
            {
                if (terrains[i] != null && terrains[i].terrainData != null && terrains[i].name == "Terrain_7_3")
                    return terrains[i];
            }

            var ordered = SortedTiles(terrains);
            if (ordered.Count == 0)
            {
                reason = "no terrain with TerrainData";
                return null;
            }

            return ordered[ordered.Count / 2].Terrain;
        }

        private static string WritePng(Texture2D texture, string terrainName)
        {
            var directory = Path.Combine(ProjectRootForProbes, "artifacts", "surface");
            Directory.CreateDirectory(directory);
            var path = Path.Combine(directory, "sparkle-" + terrainName + ".png");
            var bytes = texture.EncodeToPNG();
            try
            {
                File.WriteAllBytes(path, bytes);
                return path;
            }
            catch (IOException)
            {
                // A probe must never fail because an ARTEFACT is locked - an image viewer, a diff tool or the
                // agent's own attachment copy can hold the previous PNG open, and the failure then takes the
                // whole probe down after the measurement has already been taken. Measured: Win32 IO 1224 on
                // sparkle-seam.png aborted a seam-detail run whose numbers were already computed and lost.
                // Fall back to a unique name so the measurement always survives; the report prints the path.
                var directoryPart = Path.GetDirectoryName(path) ?? ".";
                var stem = Path.GetFileNameWithoutExtension(path);
                var fallback = Path.Combine(
                    directoryPart,
                    stem + "-" + System.DateTime.Now.ToString("HHmmssfff", CultureInfo.InvariantCulture) + ".png");
                File.WriteAllBytes(fallback, bytes);
                return fallback + "  (primary path was LOCKED; wrote a unique name instead)";
            }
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

        private static void AppendLumaSection(StringBuilder builder, in RenderedFrame frame)
        {
            var stats = SurfaceRenderMetrics.Analyse(frame.Luma);
            SurfaceRenderMetrics.AccumulateDeltas(
                frame.Luma, frame.Width, frame.Height,
                out var meanDelta, out var hard, out var severe);

            builder.AppendLine("=== luma ===");
            builder.AppendLine("meanLuma=" + stats.Mean.ToString("F3", CultureInfo.InvariantCulture) +
                               " stdDev=" + stats.StdDev.ToString("F3", CultureInfo.InvariantCulture));
            builder.AppendLine("meanAbsLumaDelta=" + meanDelta.ToString("F3", CultureInfo.InvariantCulture) +
                               " hard(>=" + 25 + ")=" + hard.ToString("F3", CultureInfo.InvariantCulture) + "%" +
                               " severe(>=40)=" + severe.ToString("F3", CultureInfo.InvariantCulture) + "%");
            builder.AppendLine("pale(>140)=" + stats.Pale140 + " pale(>170)=" + stats.Pale170);
            builder.AppendLine("NOTE these per-pixel numbers are a weak proxy for boundary hardness - see the");
            builder.AppendLine("region-boundary section below, which reports width in metres.");
        }

        private static void AppendBoundarySection(StringBuilder builder, in RenderedFrame frame)
        {
            var boundaries = SurfaceRenderMetrics.AnalyseBoundaries(
                frame.Luma, frame.Width, frame.Height, BoundaryScanStride);

            builder.AppendLine("=== region boundaries (multi-scale step on scan lines) ===");
            if (!boundaries.HasBoundaries)
            {
                builder.AppendLine("none found above the step threshold - the frame has no region structure.");
                return;
            }

            builder.AppendLine("boundaries=" + boundaries.Count +
                               " meanStepLuma=" + boundaries.MeanStepLuma.ToString("F1", CultureInfo.InvariantCulture) +
                               " meanWidth=" +
                               (boundaries.MeanWidthPixels * frame.MetresPerPixel)
                                   .ToString("F2", CultureInfo.InvariantCulture) + "m" +
                               " narrow(<=3px, " +
                               (3f * frame.MetresPerPixel).ToString("F2", CultureInfo.InvariantCulture) + "m)=" +
                               boundaries.NarrowPercent.ToString("F1", CultureInfo.InvariantCulture) + "%");
            builder.Append(SurfaceRenderMetrics.DescribeWidthBuckets(boundaries, frame.MetresPerPixel));
            builder.AppendLine("READ: a cluster at <=2px with a large step is a HARD region edge. A cluster at");
            builder.AppendLine("9-16px+ is a real gradient. Compare the mean width in metres against the");
            builder.AppendLine("alphamap's own ramp width from the paint-blend probe: if the alpha ramps over");
            builder.AppendLine("25m but the render steps in 0.6m, the renderer is throwing the ramp away.");
        }

        /// <summary>
        ///     The framed region's alpha competition, so a boundary measure can be read against what the
        ///     painter actually put in those texels rather than against a world-wide average.
        /// </summary>
        private static void AppendFrameCensus(StringBuilder builder, Terrain terrain, in RenderedFrame frame)
        {
            var census = MeasureFrameCensus(terrain, out var error);
            builder.AppendLine("=== alpha competition inside the framed region ===");
            if (census.Texels == 0)
            {
                builder.AppendLine("unavailable: " + (error ?? "no texels"));
                return;
            }

            builder.AppendLine("texels=" + census.Texels +
                               " meanPartialLayers=" + census.MeanPartial.ToString("F3", CultureInfo.InvariantCulture) +
                               " meanSameFamilyPartial=" + census.MeanSameFamily.ToString("F3", CultureInfo.InvariantCulture) +
                               " texelsWith2PlusSameFamily=" + census.ShareTwoPlus.ToString("F1", CultureInfo.InvariantCulture) + "%");
            builder.AppendLine("layer presence: " + census.PresenceText);
            builder.AppendLine("READ: meanSameFamilyPartial is the alpha side of the correlation. If a tile's");
            builder.AppendLine("rendered mean boundary width is NARROW where this is HIGH, the same-family mush");
            builder.AppendLine("is implicated; if the two do not track, it is not.");
        }

        internal struct FrameCensus
        {
            public int Texels;
            public double MeanPartial;
            public double MeanSameFamily;
            public double ShareTwoPlus;
            public string PresenceText;
        }

        /// <summary>Reads the tile's alphamap over the framed world rect and counts competition per texel.</summary>
        internal static FrameCensus MeasureFrameCensus(Terrain terrain, out string error)
        {
            error = null;
            var census = new FrameCensus();
            if (terrain == null || terrain.terrainData == null)
            {
                error = "no terrain";
                return census;
            }

            var data = terrain.terrainData;
            var layers = data.alphamapLayers;
            if (layers <= 0)
            {
                error = "no alphamap layers";
                return census;
            }

            var palette = UnityEditor.AssetDatabase.LoadAssetAtPath<WorldSurfacePalette>(SurfacePaletteAssetPath);
            var names = BiomeCoverageProductionRun.BuildSemanticNames(palette);

            // The frame spans RenderSpanMeters about the tile centre, in both axes.
            var half = RenderSpanMeters * 0.5f / Mathf.Max(1f, data.size.x);
            var width = data.alphamapWidth;
            var height = data.alphamapHeight;
            var x0 = Mathf.Clamp(Mathf.FloorToInt((0.5f - half) * width), 0, width - 1);
            var x1 = Mathf.Clamp(Mathf.CeilToInt((0.5f + half) * width), x0 + 1, width);
            var z0 = Mathf.Clamp(Mathf.FloorToInt((0.5f - half) * height), 0, height - 1);
            var z1 = Mathf.Clamp(Mathf.CeilToInt((0.5f + half) * height), z0 + 1, height);

            var block = data.GetAlphamaps(x0, z0, x1 - x0, z1 - z0);
            var bw = block.GetLength(1);
            var bh = block.GetLength(0);
            var presence = new int[layers];
            var familyCounts = new int[SurfaceLayerFamilies.Count];
            double partialSum = 0d;
            double sameFamilySum = 0d;
            var twoPlus = 0;

            for (var z = 0; z < bh; z++)
            {
                for (var x = 0; x < bw; x++)
                {
                    for (var f = 0; f < familyCounts.Length; f++)
                        familyCounts[f] = 0;

                    var partial = 0;
                    for (var l = 0; l < layers; l++)
                    {
                        var w = block[z, x, l];
                        if (w <= 0.05f) continue;
                        presence[l]++;
                        if (w >= 0.95f) continue;
                        partial++;
                        var name = names != null && l < names.Length ? names[l] : null;
                        var slot = (int)SurfaceLayerFamilies.Of(name);
                        if (slot >= 0 && slot < familyCounts.Length)
                            familyCounts[slot]++;
                    }

                    var worst = 0;
                    for (var f = 0; f < familyCounts.Length; f++)
                    {
                        if (familyCounts[f] > worst) worst = familyCounts[f];
                    }

                    partialSum += partial;
                    sameFamilySum += worst;
                    if (worst >= 2) twoPlus++;
                }
            }

            var texels = Mathf.Max(1, bw * bh);
            census.Texels = texels;
            census.MeanPartial = partialSum / texels;
            census.MeanSameFamily = sameFamilySum / texels;
            census.ShareTwoPlus = 100d * twoPlus / texels;
            census.PresenceText = BuildPresence(presence, names, texels);
            return census;
        }

        private static string BuildPresence(int[] presence, string[] names, int texels)
        {
            var builder = new StringBuilder();
            for (var l = 0; l < presence.Length; l++)
            {
                var share = 100d * presence[l] / texels;
                if (share < 1d) continue;
                if (builder.Length > 0) builder.Append(' ');
                builder.Append(l).Append(':');
                builder.Append(names != null && l < names.Length && !string.IsNullOrEmpty(names[l])
                    ? names[l]
                    : "layer" + l);
                builder.Append('=').Append(share.ToString("F0", CultureInfo.InvariantCulture)).Append('%');
            }

            return builder.Length == 0 ? "(none above 1%)" : builder.ToString();
        }

        /// <summary>
        ///     True when essentially nothing was drawn. Without this the luma statistics of an empty frame
        ///     read as a flawless result: zero sparkle, zero edge hardness, perfect blend.
        /// </summary>
        private static bool IsFrameEmpty(Color32[] pixels)
        {
            var black = 0;
            for (var i = 0; i < pixels.Length; i++)
            {
                var luma = pixels[i].r * 0.299d + pixels[i].g * 0.587d + pixels[i].b * 0.114d;
                if (luma < 2d) black++;
            }

            return black >= pixels.Length * 99 / 100;
        }
    }
}
#endif
