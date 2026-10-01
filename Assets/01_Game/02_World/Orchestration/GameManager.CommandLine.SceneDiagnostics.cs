using System.Globalization;
using UnityEngine;

namespace Zombera.Core
{
    /// <summary>
    ///     Reports what the camera is actually looking at, so a black screen can be told apart from a black scene.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///         WHY THIS EXISTS. A development build rendered the HUD correctly over a completely black viewport while
    ///         the same scene in editor play mode showed the world. Every number in the frame report looked healthy
    ///         (28 ms, 21.7 ms of it GPU), which is consistent with BOTH "the scene is drawn and lands nowhere" and
    ///         "the scene is drawn and lands somewhere black" - and those have nothing in common as fixes.
    ///     </para>
    ///     <para>
    ///         The discriminator is <c>Renderer.isVisible</c>: it is true when the renderer survived culling, i.e. the
    ///         camera really is drawing it. Thousands visible with a black screen means a shader/material problem, which
    ///         is a BUILD-only failure mode here - <c>Shader.Find</c> resolves any shader in the editor and only
    ///         build-included ones in a player, and the player log already reports three custom shaders missing
    ///         (<c>Zombera/Water/URP Water</c>, <c>Zombera/UI/BackdropBlur</c>, an Enviro rain shader). Zero visible
    ///         means a camera, culling-mask or activation problem instead.
    ///     </para>
    /// </remarks>
    public sealed partial class GameManager
    {
        private void LogSceneDiagnostics()
        {
            LogCameras();
            LogRenderVisibility();
            LogShaderSupport();
            LogOverlayCanvases();
        }

        /// <summary>
        ///     Names every screen-space-overlay canvas and any full-screen element inside it.
        /// </summary>
        /// <remarks>
        ///     This is what a black-but-drawn frame turned out to be: 814 renderers were visible with supported shaders
        ///     and the screen was still black, because overlay UI draws ON TOP of the 3D view. Disabling the overlay
        ///     canvases revealed a fully rendered world - houses, fences, trees, characters - so the fault was never in
        ///     rendering at all. A canvas that covers the viewport and is left enabled after loading is invisible in
        ///     the editor whenever the asset that would have filled it resolves through the AssetDatabase but not
        ///     through Resources.
        /// </remarks>
        private static void LogOverlayCanvases()
        {
            var canvases = Object.FindObjectsByType<Canvas>(FindObjectsSortMode.None);
            var index = -1;

            for (var i = 0; i < canvases.Length; i++)
            {
                var canvas = canvases[i];
                if (canvas == null || canvas.renderMode != RenderMode.ScreenSpaceOverlay) continue;

                index++;
                var fullScreen = FindFullScreenChild(canvas.transform);
                Debug.Log("[BuildReport]   overlay canvas #" + index + " '" + canvas.name +
                          "' enabled=" + canvas.enabled +
                          " sortingOrder=" + canvas.sortingOrder +
                          " children=" + canvas.transform.childCount +
                          " fullScreenElement=" + fullScreen);
            }

            Debug.Log("[BuildReport] overlayCanvases=" + (index + 1) +
                      " of " + canvases.Length + " canvas(es) - disable one at a time with " +
                      "-zomberaProbe=noui:N to find which one blacks out the viewport.");
        }

        /// <summary>
        ///     Returns the first descendant whose rect covers most of the screen, with the components on it, so a
        ///     full-screen panel is named rather than inferred. Deliberately uses only core Unity types: this file is in
        ///     <c>Zombera.Core</c>, whose asmdef has no references, so it cannot name <c>UnityEngine.UI.Graphic</c>.
        /// </summary>
        private static string FindFullScreenChild(Transform root)
        {
            var screenArea = (float)Screen.width * Screen.height;
            if (screenArea <= 0f) return "(no screen size)";

            for (var i = 0; i < root.childCount; i++)
            {
                var child = root.GetChild(i);
                if (child is not RectTransform rect) continue;

                var size = rect.rect.size;
                var area = Mathf.Abs(size.x * size.y);
                if (area < screenArea * 0.5f) continue;

                var components = string.Empty;
                var behaviours = child.GetComponents<Component>();
                for (var c = 0; c < behaviours.Length; c++)
                {
                    if (behaviours[c] == null) continue;
                    components += behaviours[c].GetType().Name + "+";
                }

                return "'" + child.name + "' rect=" + size.x.ToString("F0", CultureInfo.InvariantCulture) + "x" +
                       size.y.ToString("F0", CultureInfo.InvariantCulture) +
                       " activeSelf=" + child.gameObject.activeSelf +
                       " components=" + components.TrimEnd('+');
            }

            return "(none - no child covers half the screen)";
        }

        private static void LogCameras()
        {
            var cameras = Camera.allCameras;
            var main = Camera.main;

            Debug.Log("[BuildReport] cameras enabled=" + cameras.Length +
                      " main=" + (main != null ? main.name : "(none)") +
                      " - a display camera that is disabled or has a cullingMask of 0 draws nothing at all.");

            for (var i = 0; i < cameras.Length; i++)
            {
                var camera = cameras[i];
                if (camera == null) continue;

                var position = camera.transform.position;
                Debug.Log("[BuildReport]   camera '" + camera.name + "' depth=" +
                          camera.depth.ToString("F1", CultureInfo.InvariantCulture) +
                          " cullingMask=" + camera.cullingMask +
                          " clearFlags=" + camera.clearFlags +
                          " targetTexture=" + (camera.targetTexture != null ? camera.targetTexture.name : "none") +
                          " pos=" + position.x.ToString("F0", CultureInfo.InvariantCulture) + "," +
                          position.y.ToString("F0", CultureInfo.InvariantCulture) + "," +
                          position.z.ToString("F0", CultureInfo.InvariantCulture) +
                          " fov=" + camera.fieldOfView.ToString("F0", CultureInfo.InvariantCulture) +
                          " far=" + camera.farClipPlane.ToString("F0", CultureInfo.InvariantCulture) +
                          " activeInHierarchy=" + camera.gameObject.activeInHierarchy);
            }
        }

        /// <summary>
        ///     Counts renderers the camera is actually drawing. <c>Renderer.isVisible</c> is only meaningful for the
        ///     frame in which it is read, and the count is what matters, not which objects they are.
        /// </summary>
        private static void LogRenderVisibility()
        {
            var renderers = Object.FindObjectsByType<Renderer>(FindObjectsSortMode.None);
            var visible = 0;
            var enabledRenderers = 0;

            for (var i = 0; i < renderers.Length; i++)
            {
                var renderer = renderers[i];
                if (renderer == null || !renderer.enabled) continue;
                enabledRenderers++;
                if (renderer.isVisible) visible++;
            }

            var skybox = RenderSettings.skybox;
            Debug.Log("[BuildReport] renderVisibility total=" + renderers.Length +
                      " enabled=" + enabledRenderers + " visible=" + visible +
                      " skybox=" + (skybox != null ? skybox.name : "(none)") +
                      " - visible>0 with a black screen means the geometry IS drawn and the fault is a " +
                      "shader/material that the build left out; visible=0 means nothing reached the camera.");
        }

        private sealed class ShaderTally
        {
            public Shader Shader;
            public int Renderers;
            public int Unsupported;
        }

        /// <summary>
        ///     Tallies the shaders behind the renderers the camera is drawing, and counts how many of them the graphics
        ///     device cannot run at all. This is the question a black-but-drawn frame turns into: geometry can be
        ///     visible, correctly lit, and still land as black because its shader failed to ship.
        /// </summary>
        /// <remarks>
        ///     Keyed by instance id and holding the <c>Shader</c> reference rather than its name, because
        ///     <c>Object.name</c> allocates a fresh string per read and this loop runs over every renderer in the world.
        ///     Names are resolved once per DISTINCT shader, at the end.
        /// </remarks>
        private static void LogShaderSupport()
        {
            var renderers = Object.FindObjectsByType<Renderer>(FindObjectsSortMode.None);
            var tally = new System.Collections.Generic.Dictionary<int, ShaderTally>();
            var missingShader = 0;

            for (var i = 0; i < renderers.Length; i++)
            {
                var renderer = renderers[i];
                if (renderer == null || !renderer.enabled || !renderer.isVisible) continue;

                var material = renderer.sharedMaterial;
                var shader = material != null ? material.shader : null;
                if (shader == null)
                {
                    missingShader++;
                    continue;
                }

                var key = shader.GetInstanceID();
                if (!tally.TryGetValue(key, out var entry))
                {
                    entry = new ShaderTally { Shader = shader };
                    tally[key] = entry;
                }

                entry.Renderers++;
                if (!shader.isSupported) entry.Unsupported++;
            }

            var unsupportedTotal = 0;
            var text = "[BuildReport] shaders behind the VISIBLE renderers (name=renderers/unsupported):";
            foreach (var entry in tally.Values)
            {
                unsupportedTotal += entry.Unsupported;
                text += " " + entry.Shader.name + "=" + entry.Renderers + "/" + entry.Unsupported + ";";
            }

            Debug.Log(text + " distinct=" + tally.Count + " missingMaterialOrShader=" + missingShader +
                      " unsupportedRenderers=" + unsupportedTotal +
                      " - ANY unsupported count is geometry that draws black, and the shader is the reason, not the " +
                      "object. Shader.Find resolves every shader in the editor and only build-included ones in a " +
                      "player, so this failure is invisible until a build runs.");
        }
    }
}
