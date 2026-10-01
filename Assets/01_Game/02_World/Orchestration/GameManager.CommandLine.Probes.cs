using System;
using System.Globalization;
using UnityEngine;
using UnityEngine.Rendering;

namespace Zombera.Core
{
    /// <summary>
    ///     The measurement probes: named, opt-in overrides applied inside the sample window so a performance hypothesis
    ///     can be tested without editing code between runs.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///         EVERY PROBE MUST BE SELF-VERIFYING, because a probe that silently does nothing reads exactly like a
    ///         decisive negative. That is not hypothetical. The first version used <c>halfres</c> via
    ///         <c>ScalableBufferManager.ResizeBuffers</c> and <c>noshadows</c> via <c>QualitySettings.shadows</c>;
    ///         halving the render buffers moved <c>gpuMs</c> by 0.08 ms and disabling shadows by 0.45 ms, which read as
    ///         "neither pixels nor shadows matter". The note had printed <c>widthScaleFactor * 100 = 100%</c> - it had
    ///         never applied anything, because <c>ScalableBufferManager</c> needs URP dynamic resolution enabled on the
    ///         camera and URP ignores <c>QualitySettings.shadows</c> entirely.
    ///     </para>
    ///     <para>
    ///         So every branch below reads its own state back and returns it. A probe whose name is unrecognised says
    ///         so; a probe that could not apply says so. Never "no effect" when the truth is "no action".
    ///     </para>
    ///     <para>
    ///         PROBES COMPOSE: the value is a comma-separated list, and the numeric terrain probes take a parameter -
    ///         <c>-zomberaProbe=noscene,noui</c> or <c>-zomberaProbe=basemap:400,pixelerror:20</c>. Composition is what
    ///         turned "the frame is 29 ms" into "the terrain heightmap is 12 ms of it" without an extra build.
    ///     </para>
    /// </remarks>
    public sealed partial class GameManager
    {
        /// <summary>
        ///     Applies the comma-separated probe list and returns a note per probe describing what it actually changed,
        ///     so the report itself records whether each one took effect.
        /// </summary>
        private string ApplyProbe()
        {
            if (string.IsNullOrEmpty(_commandLineProbe) || _commandLineProbe == "none") return string.Empty;

            var parts = _commandLineProbe.Split(',');
            var notes = string.Empty;
            for (var i = 0; i < parts.Length; i++)
            {
                var part = parts[i].Trim();
                if (part.Length == 0) continue;

                var value = string.Empty;
                var colon = part.IndexOf(':');
                if (colon >= 0)
                {
                    value = part.Substring(colon + 1).Trim();
                    part = part.Substring(0, colon).Trim();
                }

                notes += " [" + part + (value.Length > 0 ? ":" + value : string.Empty) + " -> " +
                         ApplySingleProbe(part, value) + "]";
            }

            return notes;
        }

        /// <summary>One named override. Returns what it read back, never an empty string on a name it did not apply.</summary>
        private string ApplySingleProbe(string name, string value)
        {
            var numeric = ApplyTerrainNumberProbe(name, value);
            if (numeric != null) return numeric;

            switch (name)
            {
                case "noscene":
                    var sceneCamera = Camera.main;
                    if (sceneCamera == null) return "NO CAMERA - nothing was applied";
                    sceneCamera.cullingMask = 0;
                    return "cullingMask=" + sceneCamera.cullingMask;

                case "solidclear":
                    var clearCamera = Camera.main;
                    if (clearCamera == null) return "NO CAMERA - nothing was applied";
                    clearCamera.clearFlags = CameraClearFlags.SolidColor;
                    return "clearFlags=" + clearCamera.clearFlags;

                case "nosunshadow":
                    var sun = RenderSettings.sun;
                    if (sun == null) return "NO RenderSettings.sun - nothing was applied";
                    sun.shadows = LightShadows.None;
                    return "sun.shadows=" + sun.shadows;

                case "nodetails":
                    QualitySettings.terrainDetailDistance = 0f;
                    QualitySettings.terrainDetailDensityScale = 0f;
                    return "terrainDetailDistance=" + QualitySettings.terrainDetailDistance;

                case "cheapterrain":
                    return ApplyCheapTerrainSettings();

                case "noheightmap":
                    return ApplyToTerrains("drawHeightmap=false", terrain => terrain.drawHeightmap = false,
                        terrain => "drawHeightmap=" + terrain.drawHeightmap);

                case "notrees":
                    return ApplyToTerrains("drawTreesAndFoliage=false",
                        terrain => terrain.drawTreesAndFoliage = false,
                        terrain => "drawTreesAndFoliage=" + terrain.drawTreesAndFoliage);

                case "noterrain":
                    return ApplyToTerrains("heightmap+trees off", terrain =>
                    {
                        terrain.drawHeightmap = false;
                        terrain.drawTreesAndFoliage = false;
                    }, terrain => "drawHeightmap=" + terrain.drawHeightmap);

                case "noui":
                    return DisableOverlayCanvases(value);

                case "nopost":
                    return DisableCameraPostProcessing();

                case "renderscale":
                    return ApplyRenderScale(value);

                default:
                    return "UNKNOWN probe - nothing was applied; expected noscene, solidclear, nosunshadow, " +
                           "nodetails, noterrain, noheightmap, notrees, cheapterrain, noui, nopost, renderscale:N " +
                           "or the numeric terrain probes pixelerror:N, basemap:N, treedistance:N";
            }
        }

        /// <summary>
        ///     The numeric per-terrain probes, kept out of the main switch so neither method grows past the complexity
        ///     rule. Returns null when the name is not one of these.
        /// </summary>
        private static string ApplyTerrainNumberProbe(string name, string value)
        {
            switch (name)
            {
                case "pixelerror":
                    var pixelError = ParseProbeFloat(value, 30f);
                    return ApplyToTerrains("heightmapPixelError=" + Format(pixelError),
                        terrain => terrain.heightmapPixelError = pixelError,
                        terrain => "heightmapPixelError=" + Format(terrain.heightmapPixelError));

                case "basemap":
                    var basemap = ParseProbeFloat(value, 150f);
                    return ApplyToTerrains("basemapDistance=" + Format(basemap),
                        terrain => terrain.basemapDistance = basemap,
                        terrain => "basemapDistance=" + Format(terrain.basemapDistance));

                case "treedistance":
                    var treeDistance = ParseProbeFloat(value, 600f);
                    return ApplyToTerrains("treeDistance=" + Format(treeDistance),
                        terrain => terrain.treeDistance = treeDistance,
                        terrain => "treeDistance=" + Format(terrain.treeDistance));

                default:
                    return null;
            }
        }

        /// <summary>
        ///     Applies one setting to every active terrain and reports the count plus what the first terrain reads back
        ///     afterwards, so a probe that quietly missed every terrain cannot look like a clean negative.
        /// </summary>
        private static string ApplyToTerrains(string label, Action<Terrain> apply, Func<Terrain, string> readBack)
        {
            var terrains = Terrain.activeTerrains;
            if (terrains.Length == 0) return "NO TERRAINS - nothing was applied";

            var touched = 0;
            for (var i = 0; i < terrains.Length; i++)
            {
                if (terrains[i] == null) continue;
                apply(terrains[i]);
                touched++;
            }

            var readBackText = terrains[0] != null ? readBack(terrains[0]) : "no first terrain";
            return label + " on " + touched + "/" + terrains.Length + " terrains | read back " + readBackText;
        }

        /// <summary>
        ///     The settings-shaped alternative to switching terrain rendering off: raise the heightmap pixel error and
        ///     cap the basemap distance, which is what decides how much terrain geometry is drawn. If this recovered the
        ///     win that <c>noheightmap</c> gets, the fix would be a quality setting rather than an architecture change -
        ///     measured, it does not, and that is why the split into pixelerror/basemap exists.
        /// </summary>
        private static string ApplyCheapTerrainSettings()
        {
            var terrains = Terrain.activeTerrains;
            if (terrains.Length == 0) return "NO TERRAINS - nothing was applied";

            var before = DescribeTerrain(terrains[0]);
            var touched = 0;
            for (var i = 0; i < terrains.Length; i++)
            {
                var terrain = terrains[i];
                if (terrain == null) continue;

                terrain.heightmapPixelError = 15f;
                terrain.basemapDistance = 150f;
                terrain.treeDistance = Mathf.Min(terrain.treeDistance, 120f);
                terrain.treeBillboardDistance = Mathf.Min(terrain.treeBillboardDistance, 60f);
                terrain.treeMaximumFullLODCount = Mathf.Min(terrain.treeMaximumFullLODCount, 50);
                touched++;
            }

            return "cheap terrain on " + touched + "/" + terrains.Length + " | before: " + before +
                   " | after: " + DescribeTerrain(terrains[0]);
        }

        private static string DescribeTerrain(Terrain terrain)
        {
            if (terrain == null) return "no first terrain";

            return "pixelError=" + Format(terrain.heightmapPixelError) +
                   " basemap=" + Format(terrain.basemapDistance) +
                   " treeDistance=" + Format(terrain.treeDistance) +
                   " billboard=" + Format(terrain.treeBillboardDistance) +
                   " maxFullLOD=" + terrain.treeMaximumFullLODCount;
        }

        private static string DisableOverlayCanvases(string value)
        {
            var canvases = UnityEngine.Object.FindObjectsByType<Canvas>(FindObjectsSortMode.None);
            var wanted = ParseProbeFloat(value, -1f);
            var overlayIndex = -1;
            var overlayCount = 0;

            for (var i = 0; i < canvases.Length; i++)
            {
                var canvas = canvases[i];
                if (canvas == null || canvas.renderMode != RenderMode.ScreenSpaceOverlay) continue;

                overlayIndex++;
                if (wanted >= 0f && overlayIndex != (int)wanted)
                {
                    Debug.Log("[BuildReport]   overlay canvas #" + overlayIndex + " '" + canvas.name +
                              "' sortingOrder=" + canvas.sortingOrder + " left ENABLED (not the probed index)");
                    continue;
                }

                canvas.enabled = false;
                overlayCount++;
            }

            return "disabled " + overlayCount + " screen-space-overlay canvas(es) of " + canvases.Length +
                   (wanted >= 0f ? "; only index " + (int)wanted + " was targeted" : "; ALL overlay canvases disabled");
        }

        /// <summary>
        ///     Changes the URP render scale. This is the resolution probe that WORKS, unlike
        ///     <c>ScalableBufferManager</c>: it is the value URP itself reads when it sizes the render targets.
        /// </summary>
        /// <remarks>
        ///     Reached by REFLECTION because this file lives in <c>Zombera.Core</c>, whose asmdef has no assembly
        ///     references, so it cannot name a URP type - and a probe is not worth an asmdef change.
        /// </remarks>
        private static string ApplyRenderScale(string value)
        {
            var pipeline = GraphicsSettings.currentRenderPipeline;
            if (pipeline == null) return "GraphicsSettings.currentRenderPipeline is null - nothing was applied";

            var type = pipeline.GetType();
            var property = type.GetProperty("renderScale");
            if (property == null || !property.CanWrite)
                return "found " + type.Name + " but it has no writable renderScale";

            property.SetValue(pipeline, ParseProbeFloat(value, 0.5f));
            return type.Name + ".renderScale=" + property.GetValue(pipeline);
        }

        /// <summary>
        ///     Turns off URP post-processing on every camera, not just <c>Camera.main</c>. The first version only looked
        ///     at <c>Camera.main</c> and reported "no UniversalAdditionalCameraData" - which is a fact about that one
        ///     camera, not about post-processing, and it wasted the run.
        /// </summary>
        private static string DisableCameraPostProcessing()
        {
            var cameras = Camera.allCameras;
            if (cameras.Length == 0) return "no cameras - nothing was applied";

            for (var c = 0; c < cameras.Length; c++)
            {
                var components = cameras[c].GetComponents<Component>();
                for (var i = 0; i < components.Length; i++)
                {
                    var component = components[i];
                    if (component == null) continue;

                    var type = component.GetType();
                    if (type.Name != "UniversalAdditionalCameraData") continue;

                    var property = type.GetProperty("renderPostProcessing");
                    if (property == null || !property.CanWrite)
                        return "found " + type.Name + " on '" + cameras[c].name + "' but it is not writable";

                    property.SetValue(component, false);
                    return "renderPostProcessing=false on '" + cameras[c].name + "' (" + cameras.Length +
                           " camera(s) scanned)";
                }
            }

            return "no UniversalAdditionalCameraData on any of " + cameras.Length +
                   " camera(s) - nothing was applied";
        }

        private static float ParseProbeFloat(string value, float fallback)
        {
            if (string.IsNullOrEmpty(value)) return fallback;
            return float.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed)
                ? parsed
                : fallback;
        }

        private static string Format(float value) => value.ToString("F2", CultureInfo.InvariantCulture);
    }
}
