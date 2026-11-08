// LargeKitImporter.Verify.cs
//
// QueueCaptureVerify() stages the imported prefabs in one row per tier inside a
// temporary preview scene, frames them and writes one PNG to
// artifacts/modkit/largekit-import.png under the project root.
//
// WHY A PREVIEW SCENE: the open scene in this project can be a multi-GB regenerated
// world, and saving it by accident is the trap AGENTS.md records. NewPreviewScene()
// is never saved; the finally block destroys the rows and closes the scene, so the
// only thing left behind is the PNG.
//
// WHY THE PREFABS, NOT THE FBX: this shows the shipped article - import settings,
// shared materials, components and child hierarchy included - not a second import.

#if UNITY_EDITOR
using System;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Zombera.Editor
{
    public static partial class LargeKitImporter
    {
        private const string CaptureJobName = "capture large kit";
        private const string CaptureRelativePath =
            "artifacts/modkit/largekit-import.png";
        private const int CaptureWidth = 3200;
        private const int CaptureHeight = 1800;
        private const float CaptureGap = 1.0f;
        private const float RowGap = 6.0f;

        /// <summary>
        ///     Queues the row screenshot. Safe to call after the import job has finished;
        ///     it only reads the prefabs and writes the PNG.
        /// </summary>
        public static string QueueCaptureVerify()
        {
            if (!EditorJobQueue.TryBegin(CaptureJobName, CaptureVerify, out var error))
                return "REFUSED: " + error;
            return "QUEUED -> " + EditorJobQueue.StatusPath;
        }

        private static EditorJobResult CaptureVerify()
        {
            var log = new StringBuilder();
            var scene = EditorSceneManager.NewPreviewScene();
            GameObject root = null;
            try
            {
                root = new GameObject("LARGEKIT_VERIFY");
                EditorSceneManager.MoveGameObjectToScene(root, scene);

                if (!StageRows(scene, root, log, out var bounds))
                    return EditorJobResult.Failure("could not stage all prefabs",
                        log.ToString());

                var camera = AddCamera(scene, root);
                AddLight(scene, root);
                Frame(camera, bounds, log);

                var path = Path.Combine(ProjectRoot,
                    CaptureRelativePath.Replace('/', Path.DirectorySeparatorChar));
                var bytes = Render(camera, path);
                log.AppendLine("wrote " + path + " (" + bytes + " bytes)");
                return EditorJobResult.Success(log.ToString());
            }
            catch (Exception exception)
            {
                log.AppendLine(exception.GetType().Name + ": " + exception.Message);
                return EditorJobResult.Failure(exception.Message, log.ToString());
            }
            finally
            {
                if (root != null) UnityEngine.Object.DestroyImmediate(root);
                EditorSceneManager.ClosePreviewScene(scene);
            }
        }

        /// <summary>
        ///     Instantiates every prefab in tier order, one row per tier, left to right.
        ///     Rows advance in z by that row's deepest piece plus <see cref="RowGap"/>.
        ///     Returns the union of their world bounds for the camera framing.
        /// </summary>
        private static bool StageRows(Scene scene, GameObject root,
            StringBuilder log, out Bounds bounds)
        {
            bounds = default;
            var any = false;
            var total = 0;
            var zCursor = 0f;

            foreach (var tier in Tiers)
            {
                var cursor = 0f;
                var depth = 0f;
                var count = 0;

                foreach (var piece in Pieces)
                {
                    if (piece.Tier != tier) continue;

                    var path = DestRoot + "/" + piece.Name + ".prefab";
                    var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
                    if (prefab == null)
                    {
                        log.AppendLine("MISSING " + path);
                        return false;
                    }

                    var go = (GameObject)PrefabUtility.InstantiatePrefab(prefab, scene);
                    go.transform.SetParent(root.transform, false);

                    // Local bounds give both the size and the authored front/left/base,
                    // so rows pack by geometry rather than by the piece's transform.
                    if (!TryLocalBounds(go, out var local))
                    {
                        log.AppendLine("  " + piece.Name + " has no renderer bounds");
                        return false;
                    }

                    go.transform.position = new Vector3(cursor - local.min.x,
                        -local.min.y, zCursor - local.min.z);
                    cursor += local.size.x + CaptureGap;
                    depth = Mathf.Max(depth, local.size.z);
                    count++;
                    total++;

                    foreach (var renderer in go.GetComponentsInChildren<Renderer>(true))
                    {
                        if (!any)
                        {
                            bounds = renderer.bounds;
                            any = true;
                        }
                        else
                        {
                            bounds.Encapsulate(renderer.bounds);
                        }
                    }
                }

                if (count == 0)
                {
                    log.AppendLine("tier" + tier + " has no table rows");
                    return false;
                }

                log.AppendLine(string.Format(
                    "tier{0} row: {1} prefabs, width {2:F2} m", tier, count,
                    cursor - CaptureGap));
                zCursor += depth + RowGap;
            }

            if (!any || total != Pieces.Length)
            {
                log.AppendLine("staged " + total + " of " + Pieces.Length);
                return false;
            }

            log.AppendLine("rows=3 total=" + total + " depth="
                + (zCursor - RowGap).ToString("F2") + " m");
            return true;
        }

        private static Camera AddCamera(Scene scene, GameObject root)
        {
            var go = new GameObject("VerifyCam");
            EditorSceneManager.MoveGameObjectToScene(go, scene);
            go.transform.SetParent(root.transform, false);

            var camera = go.AddComponent<Camera>();
            camera.scene = scene;
            camera.fieldOfView = 35f;
            camera.nearClipPlane = 0.1f;
            camera.farClipPlane = 500f;
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = new Color(0.10f, 0.10f, 0.12f);
            camera.enabled = false;
            return camera;
        }

        private static void AddLight(Scene scene, GameObject root)
        {
            var go = new GameObject("VerifyLight");
            EditorSceneManager.MoveGameObjectToScene(go, scene);
            go.transform.SetParent(root.transform, false);
            go.transform.rotation = Quaternion.Euler(50f, -30f, 0f);

            var light = go.AddComponent<Light>();
            light.type = LightType.Directional;
            light.intensity = 1.25f;
        }

        /// <summary>
        ///     Fits the bounding sphere into the vertical FOV from an elevated front
        ///     three-quarter view, so three rows and an 18.6 m bell tower all fit. A
        ///     sphere fit is conservative but does not clip a wide row or a tall piece.
        /// </summary>
        private static void Frame(Camera camera, Bounds bounds, StringBuilder log)
        {
            var radius = bounds.extents.magnitude;
            var halfVertical = Mathf.Deg2Rad * camera.fieldOfView * 0.5f;
            var distance = radius / Mathf.Sin(halfVertical) * 1.1f;
            var direction = new Vector3(0f, 0.6f, -1f).normalized;

            camera.transform.position = bounds.center + direction * distance;
            camera.transform.LookAt(bounds.center, Vector3.up);
            camera.farClipPlane = distance + radius * 2f + 50f;
            camera.aspect = CaptureWidth / (float)CaptureHeight;

            log.AppendLine(string.Format(
                "framed size=({0:F2}, {1:F2}, {2:F2}) centre=({3:F2}, {4:F2}, {5:F2}) "
                + "standoff={6:F2}", bounds.size.x, bounds.size.y, bounds.size.z,
                bounds.center.x, bounds.center.y, bounds.center.z, distance));
        }

        /// <summary>
        ///     Renders the preview camera to a PNG outside Assets/. A screenshot is not an
        ///     asset; artifacts/ is already outside the AssetDatabase and is where this
        ///     repo keeps run output.
        /// </summary>
        private static long Render(Camera camera, string path)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);

            var target = new RenderTexture(CaptureWidth, CaptureHeight, 24,
                RenderTextureFormat.ARGB32);
            var previousActive = RenderTexture.active;
            var previousTarget = camera.targetTexture;

            try
            {
                camera.targetTexture = target;
                camera.Render();

                RenderTexture.active = target;
                var texture = new Texture2D(CaptureWidth, CaptureHeight,
                    TextureFormat.RGB24, false);
                try
                {
                    texture.ReadPixels(
                        new Rect(0f, 0f, CaptureWidth, CaptureHeight), 0, 0);
                    texture.Apply();
                    File.WriteAllBytes(path, texture.EncodeToPNG());
                }
                finally
                {
                    UnityEngine.Object.DestroyImmediate(texture);
                }
            }
            finally
            {
                camera.targetTexture = previousTarget;
                RenderTexture.active = previousActive;
                target.Release();
                UnityEngine.Object.DestroyImmediate(target);
            }

            return new FileInfo(path).Length;
        }
    }
}
#endif
