#if UNITY_EDITOR
// WorldProbeCatalog.SeamFrame.cs
// A CALIBRATED top-down frame over the X=1000 tile boundary, plus a perpendicular layer profile.
//
// WHY THIS EXISTS. Five cameras in the scene all look at X~1000 from Z=6998..11000, and the screenshots
// from them show hard, axis-aligned rectangular patches along that line. What those pictures CANNOT say is
// the GRID SPACING of the straight edges, and that is the whole question: a 1000 m pitch means tile
// boundaries (a stitching bug), a 16 m pitch means the classification field (a classifier bug), and the two
// have different owners and different fixes.
//
// So the frame is rendered ORTHOGRAPHICALLY with a known world span and the corners are printed in world
// coordinates. With that, a distance measured in PIXELS on the image converts to metres by simple ratio, and
// the pitch of the visible grid can be read off the picture instead of inferred.
//
// The profile half is the other direction of evidence: a line of texels walked PERPENDICULAR to the boundary
// shows how the paint actually transitions over distance, which the two-texel seam comparison never could.

using System.Globalization;
using System.Text;
using UnityEngine;
using Zombera.World.CityPipeline.WorldBuilder;

namespace Zombera.Editor
{
    public static partial class WorldProbeCatalog
    {
        public const string SeamFrameProbe = "seam-frame";

        /// <summary>World X of the tile boundary every scene camera is aimed at.</summary>
        private const float SeamFrameBoundaryX = 1000f;

        /// <summary>World Z the frame is centred on - inside the run the row walk flagged (6877..6951 m).</summary>
        private const float SeamFrameCentreZ = 6916f;

        /// <summary>World span of the square frame, in metres. 400 m shows several tile-scale cells.</summary>
        private const float SeamFrameSpan = 400f;

        private const int SeamFramePixels = 1000;

        /// <summary>Rows at which the perpendicular profile is walked.</summary>
        private static readonly float[] SeamFrameProfileRows = { 6830f, 6880f, 6916f, 6950f, 7000f, 7060f };

        /// <summary>How far either side of the boundary the perpendicular profile runs, in metres.</summary>
        private static readonly float[] SeamFrameProfileOffsets =
            { -160f, -96f, -64f, -48f, -32f, -24f, -16f, -8f, -4f, -2f, 0f, 2f, 4f, 8f, 16f, 24f, 32f, 48f, 64f, 96f, 160f };

        private static EditorJobResult RunSeamFrame(int sampleBudget)
        {
            var terrains = Terrain.activeTerrains;
            if (terrains == null || terrains.Length == 0)
                return EditorJobResult.Failure("no active terrain; build the world first");

            var builder = new StringBuilder();
            builder.AppendLine("=== seam-frame: calibrated top-down over the X=" +
                               SeamFrameBoundaryX.ToString("F0", CultureInfo.InvariantCulture) + " boundary ===");
            builder.AppendLine("sampledUtc=" + System.DateTime.UtcNow.ToString("O"));
            builder.AppendLine("span=" + SeamFrameSpan.ToString("F0", CultureInfo.InvariantCulture) + "m over " +
                               SeamFramePixels + "px => " +
                               (SeamFrameSpan / SeamFramePixels).ToString("F3", CultureInfo.InvariantCulture) +
                               " m/px (orthographic, so this is exact and does not vary with terrain height)");
            builder.AppendLine("frame world X " +
                               (SeamFrameBoundaryX - SeamFrameSpan * 0.5f).ToString("F1", CultureInfo.InvariantCulture) +
                               " .. " +
                               (SeamFrameBoundaryX + SeamFrameSpan * 0.5f).ToString("F1", CultureInfo.InvariantCulture) +
                               "   Z " +
                               (SeamFrameCentreZ - SeamFrameSpan * 0.5f).ToString("F1", CultureInfo.InvariantCulture) +
                               " .. " +
                               (SeamFrameCentreZ + SeamFrameSpan * 0.5f).ToString("F1", CultureInfo.InvariantCulture));
            builder.AppendLine("TO MEASURE THE GRID PITCH: pick two adjacent straight edges in the png, count");
            builder.AppendLine("their pixels apart, multiply by m/px above. ~1000 m => tile boundaries;");
            builder.AppendLine("~16 m => classification field; anything else => a third grid.");

            if (!TryRenderSeamFrame(out var pngPath, out var error))
                builder.AppendLine("render FAILED: " + error);
            else
                builder.AppendLine("png=" + pngPath);

            builder.AppendLine();
            AppendPerpendicularProfile(builder, terrains);
            builder.AppendLine();
            AppendCoarseGridMapping(builder, terrains);
            return EditorJobResult.Success(builder.ToString());
        }

        /// <summary>
        ///     Prints the world X each tile's COARSE paint grid column maps to, for the tiles either side of the
        ///     boundary. If the two tiles disagree about which world position a coarse column represents, every
        ///     paint decision at the seam is made from the wrong ground on one side - which is what a 0.435
        ///     compositional jump across a 2 m gap looks like when the field itself is a smooth gradient.
        /// </summary>
        private static void AppendCoarseGridMapping(StringBuilder builder, Terrain[] terrains)
        {
            builder.AppendLine("=== coarse paint grid: world X per column, both sides of the boundary ===");
            builder.AppendLine("The paint loop iterates a COARSE grid (256 cols over a 1000 m tile) and computes");
            builder.AppendLine("worldX = origin.x + (x + 0.5) / coarseW * size.x. This prints that expression's");
            builder.AppendLine("result near the join, where the two tiles must agree about the ground they sample.");

            Terrain west = null;
            Terrain east = null;
            for (var i = 0; i < terrains.Length; i++)
            {
                var t = terrains[i];
                if (t == null || t.terrainData == null)
                    continue;
                var pos = t.transform.position;
                if (Mathf.Abs(pos.x + t.terrainData.size.x - SeamFrameBoundaryX) < 1f)
                    west = t;
                if (Mathf.Abs(pos.x - SeamFrameBoundaryX) < 1f)
                    east = t;
            }

            if (west == null || east == null)
            {
                builder.AppendLine("could not resolve both tiles at X=" +
                                   SeamFrameBoundaryX.ToString("F0", CultureInfo.InvariantCulture));
                return;
            }

            AppendOneTileCoarseMapping(builder, west, "WEST");
            AppendOneTileCoarseMapping(builder, east, "EAST");

            builder.AppendLine();
            builder.AppendLine("continuity check: the WEST tile's LAST coarse column centre and the EAST");
            builder.AppendLine("tile's FIRST coarse column centre should straddle X=" +
                               SeamFrameBoundaryX.ToString("F0", CultureInfo.InvariantCulture) +
                               " by half a coarse step each.");
        }

        private static void AppendOneTileCoarseMapping(StringBuilder builder, Terrain terrain, string label)
        {
            const int coarseW = 256;
            var origin = terrain.transform.position;
            var size = terrain.terrainData.size;
            var inv = 1f / coarseW;

            builder.AppendLine();
            builder.AppendLine(label + " " + terrain.name + " origin.x=" +
                               origin.x.ToString("F3", CultureInfo.InvariantCulture) +
                               " size.x=" + size.x.ToString("F3", CultureInfo.InvariantCulture) +
                               " coarseW=" + coarseW);
            // Last three and, for the west tile, the tail; first three for the east tile.
            var indices = label == "WEST"
                ? new[] { coarseW - 3, coarseW - 2, coarseW - 1 }
                : new[] { 0, 1, 2 };
            for (var i = 0; i < indices.Length; i++)
            {
                var x = indices[i];
                var worldX = origin.x + (x + 0.5f) * inv * size.x;
                builder.Append("  col ").Append(x).Append(" -> worldX=")
                    .Append(worldX.ToString("F4", CultureInfo.InvariantCulture))
                    .Append("  (offset from boundary ").Append((worldX - SeamFrameBoundaryX).ToString("F4",
                        CultureInfo.InvariantCulture)).Append("m)")
                    .AppendLine();
            }

            // Where each coarse column's centre sits in the classification field's own cell space (16 m cells,
            // origin at the world bounds' min).
            const float fieldCell = 16f;
            builder.Append("  field-cell lerp for the boundary column: ");
            var boundaryCol = label == "WEST" ? coarseW - 1 : 0;
            var bw = origin.x + (boundaryCol + 0.5f) * inv * size.x;
            var frac = (bw - (-200f)) / fieldCell - 0.5f;
            builder.Append("worldX=").Append(bw.ToString("F3", CultureInfo.InvariantCulture))
                .Append(" frac=").Append(frac.ToString("F4", CultureInfo.InvariantCulture))
                .Append(" => cell ").Append(Mathf.FloorToInt(frac))
                .Append(" lerp ").Append((frac - Mathf.FloorToInt(frac)).ToString("F4", CultureInfo.InvariantCulture))
                .AppendLine();
        }

        /// <summary>
        ///     Renders one orthographic top-down frame with exact known world bounds, so pixel distances on the
        ///     image are convertible to metres. Uses a temporary camera and restores everything it touches.
        /// </summary>
        private static bool TryRenderSeamFrame(out string pngPath, out string error)
        {
            pngPath = null;
            error = null;

            const int layer = 31; // unused by terrain rendering for UI, cleared on the temp camera
            var rig = new GameObject("SeamFrameRig");
            var camObject = new GameObject("SeamFrameCamera");
            RenderTexture rt = null;
            try
            {
                camObject.transform.SetParent(rig.transform, false);
                var cam = camObject.AddComponent<Camera>();
                cam.orthographic = true;
                cam.orthographicSize = SeamFrameSpan * 0.5f;
                cam.nearClipPlane = 0.5f;
                cam.farClipPlane = 6000f;
                cam.transform.position = new Vector3(SeamFrameBoundaryX, 3000f, SeamFrameCentreZ);
                cam.transform.rotation = Quaternion.Euler(90f, 0f, 0f);
                cam.clearFlags = CameraClearFlags.SolidColor;
                cam.backgroundColor = Color.black;
                cam.cullingMask = ~(1 << layer);

                rt = new RenderTexture(SeamFramePixels, SeamFramePixels, 24, RenderTextureFormat.ARGB32);
                rt.Create();
                cam.targetTexture = rt;

                // Lights can throw shadows across a diagnostic frame; the point is albedo, so disable them for
                // the capture and restore afterwards.
                var lights = Object.FindObjectsByType<Light>(FindObjectsInactive.Include, FindObjectsSortMode.None);
                var saved = new LightShadows[lights.Length];
                for (var i = 0; i < lights.Length; i++)
                {
                    saved[i] = lights[i].shadows;
                    lights[i].shadows = LightShadows.None;
                }

                try
                {
                    cam.Render();
                }
                finally
                {
                    for (var i = 0; i < lights.Length; i++)
                        lights[i].shadows = saved[i];
                }

                var previous = RenderTexture.active;
                RenderTexture.active = rt;
                var tex = new Texture2D(SeamFramePixels, SeamFramePixels, TextureFormat.RGB24, false);
                tex.ReadPixels(new Rect(0, 0, SeamFramePixels, SeamFramePixels), 0, 0);
                tex.Apply();
                RenderTexture.active = previous;

                pngPath = WritePng(tex, "frame-x1000z6916");
                Object.DestroyImmediate(tex);
                return pngPath != null;
            }
            catch (System.Exception exception)
            {
                error = exception.GetType().Name + ": " + exception.Message;
                return false;
            }
            finally
            {
                camObject.GetComponent<Camera>().targetTexture = null;
                if (rt != null)
                {
                    rt.Release();
                    Object.DestroyImmediate(rt);
                }

                Object.DestroyImmediate(camObject);
                Object.DestroyImmediate(rig);
            }
        }

        /// <summary>
        ///     Walks a line of texels PERPENDICULAR to the boundary and prints, at each offset, which tile's
        ///     texel it is, the full layer stack and the dominant biome the painter resolved. This is the
        ///     profile the two-texel seam comparison could never show: how wide the transition is and which
        ///     side each layer lives on.
        /// </summary>
        private static void AppendPerpendicularProfile(StringBuilder builder, Terrain[] terrains)
        {
            var texelSize = 1000f / 512f;
            builder.AppendLine("=== perpendicular profile across the boundary (last A texels .. first B texels) ===");
            builder.AppendLine("texelSize=" + texelSize.ToString("F4", CultureInfo.InvariantCulture) +
                               "m; offset is metres from world X=" +
                               SeamFrameBoundaryX.ToString("F0", CultureInfo.InvariantCulture) +
                               "; L=west tile, R=east tile");

            for (var r = 0; r < SeamFrameProfileRows.Length; r++)
            {
                var worldZ = SeamFrameProfileRows[r];
                builder.AppendLine();
                builder.AppendLine("--- world Z=" + worldZ.ToString("F0", CultureInfo.InvariantCulture) + " ---");

                for (var o = 0; o < SeamFrameProfileOffsets.Length; o++)
                {
                    var worldX = SeamFrameBoundaryX + SeamFrameProfileOffsets[o];
                    if (!TryReadAlphaAt(terrains, worldX, worldZ, out var weights, out var tileName))
                        continue;

                    builder.Append("  x=").Append(worldX.ToString("F1", CultureInfo.InvariantCulture))
                        .Append(" (").Append(SeamFrameProfileOffsets[o] >= 0 ? "+" : "")
                        .Append(SeamFrameProfileOffsets[o].ToString("F0", CultureInfo.InvariantCulture))
                        .Append("m) ").Append(tileName).Append(" : ");
                    var any = false;
                    for (var l = 0; l < weights.Length; l++)
                    {
                        if (weights[l] <= 0.02f)
                            continue;
                        builder.Append('L').Append(l).Append('=')
                            .Append(weights[l].ToString("F3", CultureInfo.InvariantCulture)).Append(' ');
                        any = true;
                    }

                    if (!any)
                        builder.Append("(all <=0.02)");
                    builder.AppendLine();
                }
            }
        }

        /// <summary>Alpha weights at a world point, with the owning tile's name. Read-only.</summary>
        private static bool TryReadAlphaAt(
            Terrain[] terrains, float worldX, float worldZ, out float[] weights, out string tileName)
        {
            weights = null;
            tileName = null;
            for (var i = 0; i < terrains.Length; i++)
            {
                var t = terrains[i];
                if (t == null || t.terrainData == null)
                    continue;
                var pos = t.transform.position;
                var size = t.terrainData.size;
                if (worldX < pos.x || worldX > pos.x + size.x || worldZ < pos.z || worldZ > pos.z + size.z)
                    continue;

                var w = t.terrainData.alphamapWidth;
                var h = t.terrainData.alphamapHeight;
                var tx = Mathf.Clamp(Mathf.RoundToInt((worldX - pos.x) / size.x * (w - 1)), 0, w - 1);
                var tz = Mathf.Clamp(Mathf.RoundToInt((worldZ - pos.z) / size.z * (h - 1)), 0, h - 1);
                var map = t.terrainData.GetAlphamaps(tx, tz, 1, 1);
                var layers = t.terrainData.alphamapLayers;
                weights = new float[layers];
                for (var l = 0; l < layers; l++)
                    weights[l] = map[0, 0, l];
                tileName = t.name;
                return true;
            }

            return false;
        }
    }
}
#endif
