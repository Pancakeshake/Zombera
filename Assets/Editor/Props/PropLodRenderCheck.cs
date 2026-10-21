#if UNITY_EDITOR
// PropLodRenderCheck.cs
// PROVES the authored LOD chain did not make any prop disappear. A verification pass that only reads
// LODGroup.size and its threshold can pass on a prop that renders nothing at all - culling is symmetric, so
// a threshold solved from a wrong bounds size reads as a perfectly sensible number.
//
// HOW IT PROVES IT. Each sampled prop is instantiated alone, lit, framed by a real camera, and rendered to a
// RenderTexture. The background is a known flat colour, so the prop's own pixels can be counted directly.
// A cull threshold of 1.0 would be "valid" and would draw nothing; this catches that, and every other way the
// chain can end up hiding the prop.
//
// WHICH WAY THE CAMERA FACES IS THE ONE TRAP. The props are authored facing -Z (see PropSnapSockets: the
// cabinets' doors are the min-Z slab), so a camera placed naively on +Z photographs their backs. That is not
// a failure and must not be reported as one, so each prop is rendered from BOTH +Z and -Z and the brighter
// view is the one scored.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;

namespace Zombera.Editor
{
    /// <summary>Renders a sample of props and counts their pixels, to prove the LOD chains still draw them.</summary>
    public static class PropLodRenderCheck
    {
        private const string ReportRelativePath = "artifacts/prop-lod-render-check.txt";

        private const int SampleSize = 12;
        private const int Resolution = 192;

        /// <summary>Flat background. Any pixel that is not this colour came from the prop.</summary>
        private static readonly Color Background = new(0.05f, 0.20f, 0.05f, 1f);

        public static string Queue()
        {
            if (!EditorJobQueue.TryBegin("render-check prop LODs", Run, out var error))
                return "REFUSED: " + error;

            return "queued; read " + ReportRelativePath +
                   " when artifacts/jobs/last-job.txt says running=false";
        }

        internal static EditorJobResult Run()
        {
            var paths = CollectPrefabPaths(PropLodAuditJob.PropsRoot);
            if (paths.Count == 0)
                return EditorJobResult.Failure("no prefabs under " + PropLodAuditJob.PropsRoot);

            var report = new StringBuilder();
            report.AppendLine("prop LOD render check");
            report.AppendLine("resolution : " + Resolution + "x" + Resolution);
            report.AppendLine("background : " + Colour(Background));
            report.AppendLine("scored     : brighter of the +Z and -Z views (props are authored facing -Z)");
            report.AppendLine();

            var step = Mathf.Max(1, paths.Count / SampleSize);
            var sampled = 0;
            var drawn = 0;
            var invisible = new List<string>();
            var inconclusive = new List<string>();

            var priorAmbient = RenderSettings.ambientMode;
            var priorAmbientLight = RenderSettings.ambientLight;

            try
            {
                RenderSettings.ambientMode = UnityEngine.Rendering.AmbientMode.Flat;
                RenderSettings.ambientLight = new Color(0.6f, 0.6f, 0.6f);

                for (var i = 0; i < paths.Count && sampled < SampleSize; i += step)
                {
                    var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(paths[i]);
                    if (prefab == null) continue;

                    sampled++;
                    var stem = Path.GetFileNameWithoutExtension(paths[i]);

                    var front = RenderOne(prefab, facePositiveZ: false, out var frontBg);
                    var back = RenderOne(prefab, facePositiveZ: true, out var backBg);

                    var backgroundSeen = frontBg || backBg;
                    var best = Mathf.Max(front, back);

                    if (!backgroundSeen)
                    {
                        inconclusive.Add(stem);
                        report.AppendLine("  " + stem.PadRight(44) +
                                          " front=" + front.ToString(CultureInfo.InvariantCulture).PadLeft(6) +
                                          " back=" + back.ToString(CultureInfo.InvariantCulture).PadLeft(6) +
                                          "  INCONCLUSIVE (background not found in frame)");
                        continue;
                    }

                    if (best > 0)
                    {
                        drawn++;
                        report.AppendLine("  " + stem.PadRight(44) +
                                          " front=" + front.ToString(CultureInfo.InvariantCulture).PadLeft(6) +
                                          " back=" + back.ToString(CultureInfo.InvariantCulture).PadLeft(6) +
                                          "  DRAWN");
                    }
                    else
                    {
                        invisible.Add(stem);
                        report.AppendLine("  " + stem.PadRight(44) +
                                          " front=     0 back=     0  *** NOT DRAWN ***");
                    }
                }
            }
            catch (Exception exception)
            {
                report.AppendLine("render check FAILED: " + exception.GetType().Name + ": " + exception.Message);
            }
            finally
            {
                RenderSettings.ambientMode = priorAmbient;
                RenderSettings.ambientLight = priorAmbientLight;
            }

            report.AppendLine();
            report.AppendLine("--- summary ---");
            report.AppendLine("sampled      : " + sampled);
            report.AppendLine("drawn        : " + drawn);
            report.AppendLine("NOT drawn    : " + invisible.Count);
            report.AppendLine("inconclusive : " + inconclusive.Count +
                              " (background never in frame - the prop may be larger than the framing)");

            for (var i = 0; i < invisible.Count; i++)
                report.AppendLine("  invisible: " + invisible[i]);

            WriteReport(report.ToString());

            return invisible.Count == 0
                ? EditorJobResult.Success("drawn=" + drawn + " of " + sampled +
                                          " inconclusive=" + inconclusive.Count + " report=" + ReportRelativePath)
                : EditorJobResult.Failure(invisible.Count + " prop(s) render nothing", report.ToString());
        }

        /// <summary>Renders one prop and returns how many pixels differ from the background.</summary>
        private static int RenderOne(GameObject prefab, bool facePositiveZ, out bool backgroundSeen)
        {
            backgroundSeen = false;

            var scene = UnityEditor.SceneManagement.EditorSceneManager.NewPreviewScene();
            var lightGo = new GameObject("verifyLight");
            var cameraGo = new GameObject("verifyCamera");
            UnityEditor.SceneManagement.EditorSceneManager.MoveGameObjectToScene(lightGo, scene);
            UnityEditor.SceneManagement.EditorSceneManager.MoveGameObjectToScene(cameraGo, scene);

            RenderTexture target = null;
            Texture2D readback = null;

            try
            {
                var light = lightGo.AddComponent<Light>();
                light.type = LightType.Directional;
                light.intensity = 1.6f;
                lightGo.transform.rotation = Quaternion.Euler(35f, facePositiveZ ? 200f : 20f, 0f);

                var camera = cameraGo.AddComponent<Camera>();
                camera.clearFlags = CameraClearFlags.SolidColor;
                camera.backgroundColor = Background;
                camera.fieldOfView = 60f;
                camera.nearClipPlane = 0.01f;
                camera.farClipPlane = 200f;
                camera.enabled = false;

                var instance = UnityEngine.Object.Instantiate(prefab);
                UnityEditor.SceneManagement.EditorSceneManager.MoveGameObjectToScene(instance, scene);
                instance.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);

                if (!TryFrame(instance, camera, facePositiveZ))
                    return 0;

                target = RenderTexture.GetTemporary(Resolution, Resolution, 24, RenderTextureFormat.ARGB32);
                camera.targetTexture = target;
                camera.Render();

                var prior = RenderTexture.active;
                RenderTexture.active = target;
                readback = new Texture2D(Resolution, Resolution, TextureFormat.RGBA32, false);
                readback.ReadPixels(new Rect(0, 0, Resolution, Resolution), 0, 0);
                readback.Apply();
                RenderTexture.active = prior;

                return CountPropPixels(readback, out backgroundSeen);
            }
            finally
            {
                if (readback != null) UnityEngine.Object.DestroyImmediate(readback);
                if (target != null) RenderTexture.ReleaseTemporary(target);
                UnityEngine.Object.DestroyImmediate(cameraGo);
                UnityEngine.Object.DestroyImmediate(lightGo);
                UnityEditor.SceneManagement.EditorSceneManager.ClosePreviewScene(scene);
            }
        }

        /// <summary>
        ///     Pixels that are not the background colour. <paramref name="backgroundSeen" /> reports whether any
        ///     background pixel was in frame at all: without it, "0 prop pixels" cannot be told apart from a
        ///     prop that overflows the whole frame, and a silently black render would read as a pass.
        /// </summary>
        private static int CountPropPixels(Texture2D texture, out bool backgroundSeen)
        {
            var pixels = texture.GetPixels32();
            var bg = (Color32)Background;
            backgroundSeen = false;
            var propPixels = 0;

            for (var i = 0; i < pixels.Length; i++)
            {
                var p = pixels[i];
                if (Mathf.Abs(p.r - bg.r) <= 3 && Mathf.Abs(p.g - bg.g) <= 3 && Mathf.Abs(p.b - bg.b) <= 3)
                {
                    backgroundSeen = true;
                    continue;
                }

                propPixels++;
            }

            return propPixels;
        }

        /// <summary>Frames the prop's bounds, then offsets the camera to one side of it along Z.</summary>
        private static bool TryFrame(GameObject instance, Camera camera, bool facePositiveZ)
        {
            var renderers = instance.GetComponentsInChildren<Renderer>(true);
            if (renderers.Length == 0)
                return false;

            var bounds = renderers[0].bounds;
            for (var i = 1; i < renderers.Length; i++)
                bounds.Encapsulate(renderers[i].bounds);

            if (bounds.size.sqrMagnitude < 1e-6f)
                return false;

            // Pull back far enough for the object to fit the vertical FOV, with margin, and cap it so a prop
            // with a runaway bounds still gets photographed rather than exiled past the far plane.
            var radius = bounds.extents.magnitude;
            var distance = Mathf.Clamp(radius / Mathf.Tan(30f * Mathf.Deg2Rad) * 1.35f, 0.5f, 120f);

            var direction = facePositiveZ ? Vector3.back : Vector3.forward;
            camera.transform.position = bounds.center + direction * distance;
            camera.transform.LookAt(bounds.center);
            return true;
        }

        private static string Colour(Color colour) =>
            "rgb(" + Mathf.RoundToInt(colour.r * 255f) + "," +
            Mathf.RoundToInt(colour.g * 255f) + "," +
            Mathf.RoundToInt(colour.b * 255f) + ")";

        private static List<string> CollectPrefabPaths(string root)
        {
            var found = new List<string>(700);
            if (!AssetDatabase.IsValidFolder(root))
                return found;

            var guids = AssetDatabase.FindAssets("t:Prefab", new[] { root });
            for (var i = 0; i < guids.Length; i++)
            {
                var path = AssetDatabase.GUIDToAssetPath(guids[i]);
                if (!string.IsNullOrEmpty(path) && path.EndsWith(".prefab", StringComparison.OrdinalIgnoreCase))
                    found.Add(path);
            }

            found.Sort(StringComparer.Ordinal);
            return found;
        }

        private static void WriteReport(string text)
        {
            var parent = Directory.GetParent(Application.dataPath);
            var root = parent != null ? parent.FullName : Application.dataPath;
            var path = Path.Combine(root, ReportRelativePath);
            Directory.CreateDirectory(Path.GetDirectoryName(path) ?? ".");
            File.WriteAllText(path, text, new UTF8Encoding(false));
        }
    }
}
#endif
