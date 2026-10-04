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
        /// <remarks>
        ///     THE LIST SEPARATOR IS A COMMA, AND SO IS A PROBE VALUE'S - so a comma inside a value must NOT split.
        ///     Measured: <c>campose:9734,80,7973,-135,10</c> was parsed as SIX probes, the pose got one number, and
        ///     every fragment after it reported UNKNOWN. The run still produced a plausible-looking frame report,
        ///     which is the dangerous part: the probe had not applied anything, and only the self-verifying note
        ///     revealed it. A value runs from the FIRST colon to the end of the list, so probes sharing a value are
        ///     written as comma-separated NAMES before that colon: <c>noheightmap,campose:9734,120,7973,-135,15</c>.
        /// </remarks>
        private string ApplyProbe()
        {
            if (string.IsNullOrEmpty(_commandLineProbe) || _commandLineProbe == "none") return string.Empty;

            var notes = string.Empty;
            foreach (var part in SplitProbeList(_commandLineProbe))
            {
                var name = part.Name;
                if (name.Length == 0) continue;

                notes += " [" + name + (part.Value.Length > 0 ? ":" + part.Value : string.Empty) + " -> " +
                         ApplySingleProbe(name, part.Value) + "]";
            }

            return notes;
        }

        /// <summary>One probe: its name and its raw value, with any commas inside the value preserved.</summary>
        private readonly struct ProbePart
        {
            public ProbePart(string name, string value)
            {
                Name = name;
                Value = value;
            }

            public string Name { get; }

            public string Value { get; }
        }

        /// <summary>
        ///     Splits a probe list into name/value pairs, keeping the commas that belong to a value.
        /// </summary>
        /// <remarks>
        ///     THE COLON IS THE ONLY VALUE BOUNDARY, and that single fact makes composition correct. A VALUE NEVER
        ///     CONTAINS A COLON, so everything after the FIRST colon in the list is one value, and everything before
        ///     it is a comma-separated list of probe NAMES sharing that value. So
        ///     <c>noheightmap,campose:9734,120,7973,-135,15</c> reads as names {noheightmap, campose} and value
        ///     {9734,120,7973,-135,15} - <c>noheightmap</c> ignores the value it is handed, and <c>campose</c> gets
        ///     all five numbers.
        ///     <para>
        ///         THE EARLIER VERSION SPLIT ON COMMAS FIRST and was wrong in a way the report could still show as
        ///         plausible: <c>renderscale:0.5,campose:9734,...</c> gave <c>renderscale</c> the value
        ///         <c>0.5,campose:9734,...</c>, which parsed to 0.5 and silently DROPPED the camera pose - so the run
        ///         measured the default view while appearing to be a composed stress test. Probe names are therefore
        ///         comma-separated and the "put the parameterised probe last" rule this replaces is no longer needed.
        ///     </para>
        /// </remarks>
        private static System.Collections.Generic.List<ProbePart> SplitProbeList(string probeList)
        {
            var results = new System.Collections.Generic.List<ProbePart>(4);

            var colon = probeList.IndexOf(':');
            var names = colon < 0 ? probeList : probeList.Substring(0, colon);
            var value = colon < 0 ? string.Empty : probeList.Substring(colon + 1).Trim();

            foreach (var raw in names.Split(','))
            {
                var name = raw.Trim();
                if (name.Length > 0) results.Add(new ProbePart(name, value));
            }

            return results;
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

                case "pincamera":
                    return PinMeasurementCamera();

                case "campose":
                    return ApplyCameraPose(value);

                case "renderscale":
                    return ApplyRenderScale(value);

                case "farclip":
                    return ApplyFarClip(value);

                default:
                    return "UNKNOWN probe - nothing was applied; expected noscene, solidclear, nosunshadow, " +
                           "nodetails, noterrain, noheightmap, notrees, cheapterrain, noui, nopost, pincamera, " +
                           "campose:X,Y,Z,Yaw,Pitch[,Fov], renderscale:N, farclip:N or the numeric terrain probes " +
                           "pixelerror:N, basemap:N, treedistance:N";
            }
        }

        /// <summary>
        ///     Snaps the gameplay camera to its settled pose and reports where it landed, so two measurement runs can
        ///     frame the same world.
        /// </summary>
        /// <remarks>
        ///     WHY. <c>PlayerFollowCamera.LateUpdate</c> moves the camera with
        ///     <c>Vector3.Lerp(position, desired, smoothSpeed * Time.deltaTime)</c> and slerps the rotation, so the
        ///     pose at measurement time depends on the load's FRAME-DELTA HISTORY - a handful of 2-4 s stalls
        ///     alternating with bursts of short frames. Measured 2026-10-01: six runs of ONE build landed in two
        ///     poses, which the census reports as <c>visible</c> ~672 or ~630, and those two poses measured 21.0 ms
        ///     and 17.6 ms with gpuMs 10.6 and 8.5. That 3.4 ms artifact is larger than every effect measured after
        ///     the duplicate-world-camera fix, and it is why a shadow-quality change appeared to be a 3 ms win until
        ///     the runs were stratified by <c>visible</c>.
        ///     <para>
        ///         Re-setting the same target re-snaps: <c>SetTarget</c> calls <c>SnapToTarget</c> when the target is
        ///         unchanged, which makes the pose a pure function of the player's spawn position. The spawn is
        ///         deterministic - every run logs (9734.10, 31.58, 7973.00) - so the pose is too, and the note below
        ///         prints it so any run can prove it rather than assume it.
        ///     </para>
        ///     <para>
        ///         The editor play-test path does the same thing from <c>PlayTestRecorder.Join</c>. This exists
        ///         separately because <c>Run-BuiltPlayer.ps1</c> runs the SHIPPED player, which never executes
        ///         editor-only tooling - and the player is where the trustworthy frame numbers come from.
        ///     </para>
        /// </remarks>
        private static string PinMeasurementCamera()
        {
            var camera = Zombera.UI.DisplayCameraUtility.FindDisplayCamera();
            if (camera == null) return "NO display camera - nothing was applied";

            var follow = camera.GetComponent<Zombera.Characters.PlayerFollowCamera>();
            if (follow == null) return "no PlayerFollowCamera on '" + camera.name + "' - nothing was applied";
            if (follow.Target == null) return "follow target is null on '" + camera.name + "' - nothing was applied";

            follow.SetTarget(follow.Target);

            return "pinned '" + camera.name + "' pos=" + camera.transform.position +
                   " rot=" + camera.transform.eulerAngles;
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
