#if UNITY_EDITOR
// LayoutHouseProofJob.cs
using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text;
using UnityEditor;
using UnityEngine;

namespace Zombera.Editor
{
    /// <summary>Generates one proof house per approved layout and renders a 16:9 PNG.</summary>
    public static class LayoutHouseProofJob
    {
        private const string DefaultKitFolder = "Assets/02_Shared/Prefabs/Building/Layout_Kit";
        private const string ProofOutputFolder = "Assets/000 Testing/LayoutHouses";
        private const string ReportRelativePath = "artifacts/house-layout-kit/proof-report.txt";
        private const int Width = 1600;
        private const int Height = 900;

        public static string Queue(string layoutsCsv)
        {
            if (!EditorJobQueue.TryBegin("generate layout proof houses", () => Run(layoutsCsv), out var error))
                return "REFUSED: " + error;

            return "queued; read " + ReportRelativePath +
                   " when artifacts/jobs/last-job.txt says running=false";
        }

        internal static EditorJobResult Run(string layoutsCsv)
        {
            var artifacts = ArtifactRoot();
            Directory.CreateDirectory(artifacts);
            var layouts = Split(layoutsCsv);
            var report = new StringBuilder();
            var ok = 0;
            foreach (var layout in layouts)
            {
                var id = LayoutIdOf(layout);
                try
                {
                    if (Prove(layout, id, artifacts, out var line)) ok++;
                    report.AppendLine(line);
                }
                catch (Exception exception)
                {
                    report.AppendLine(Line(id, false, string.Empty, string.Empty,
                        exception.GetType().Name + ": " + exception.Message));
                }
            }

            var reportPath = Path.Combine(artifacts, "proof-report.txt");
            File.WriteAllText(reportPath, report.ToString());
            var details = "houses=" + layouts.Count + " ok=" + ok + " report=" + reportPath;
            return ok == layouts.Count
                ? EditorJobResult.Success(details)
                : EditorJobResult.Failure((layouts.Count - ok) + " layout(s) failed; see " + reportPath, details);
        }

        private static bool Prove(string layoutPath, string id, string artifacts, out string line)
        {
            if (!File.Exists(layoutPath))
            {
                line = Line(id, false, string.Empty, string.Empty, "layout not found: " + layoutPath);
                return false;
            }

            if (!TryPlanLayout(CreateSettings(layoutPath), out var plan, out var planError))
            {
                line = Line(id, false, string.Empty, string.Empty, "plan failed: " + planError);
                return false;
            }

            var missing = MissingKeys(plan);
            if (missing.Count > 0)
            {
                line = Line(id, false, string.Empty, string.Empty, "missing kit: " + string.Join(", ", missing));
                return false;
            }

            var prefabPath = ProofOutputFolder + "/Residential/" + plan.WidthCells + "x" + plan.DepthCells +
                             "/" + id + ".prefab";
            var settings = CreateSettings(layoutPath);
            settings.OverwritePrefabPath = prefabPath;
            settings.GenerateProxyPrefab = false;

            var oldSuppress = ModularSingleLevelHouseGeneratorTool.SuppressFailDialog;
            var oldDump = ModularSingleLevelHouseGeneratorTool.RoofCorrectionDumpDirectory;
            string generated;
            try
            {
                ModularSingleLevelHouseGeneratorTool.SuppressFailDialog = true;
                ModularSingleLevelHouseGeneratorTool.RoofCorrectionDumpDirectory = Path.Combine(artifacts, "dumps");
                generated = ModularSingleLevelHouseGeneratorTool.Generate(settings);
            }
            finally
            {
                ModularSingleLevelHouseGeneratorTool.SuppressFailDialog = oldSuppress;
                ModularSingleLevelHouseGeneratorTool.RoofCorrectionDumpDirectory = oldDump;
            }

            if (string.IsNullOrWhiteSpace(generated))
            {
                line = Line(id, false, string.Empty, string.Empty, "Generate returned null; see console");
                return false;
            }

            var pngPath = Path.Combine(artifacts, id + ".png");
            try
            {
                Render(generated, pngPath);
            }
            catch (Exception exception)
            {
                line = Line(id, false, generated, string.Empty, "render failed: " + exception.Message);
                return false;
            }

            line = Line(id, true, generated, pngPath, string.Empty);
            return true;
        }

        private static GeneratorSettings CreateSettings(string layoutPath) => new GeneratorSettings
        {
            LayoutJsonPath = layoutPath,
            LayoutKitFolder = DefaultKitFolder,
            OutputFolder = ProofOutputFolder,
            GenerateProxyPrefab = false
        };

        // The layout planner is private; run the same private entry the generator uses, then read its
        // CurrentLayoutPlan so the key pre-check sees exactly the plan generation will build.
        private static bool TryPlanLayout(
            GeneratorSettings settings,
            out ModularSingleLevelHouseGeneratorTool.LayoutPlan plan,
            out string error)
        {
            plan = null;
            error = null;
            var tool = typeof(ModularSingleLevelHouseGeneratorTool);
            var create = tool.GetMethod("CreateGenerationContext", BindingFlags.NonPublic | BindingFlags.Static);
            var compute = tool.GetMethod("TryComputeGenerationPlan", BindingFlags.NonPublic | BindingFlags.Static);
            if (create == null || compute == null)
            {
                error = "layout planner private entry changed";
                return false;
            }

            try
            {
                var context = create.Invoke(null, new object[] { settings });
                var arguments = new object[] { context, null };
                var planned = (bool)compute.Invoke(null, arguments);
                plan = ModularSingleLevelHouseGeneratorTool.LayoutPlan.CurrentLayoutPlan;
                if (planned && plan != null) return true;
                error = arguments[1] as string ?? "layout plan was not produced";
                return false;
            }
            catch (TargetInvocationException exception)
            {
                error = exception.InnerException?.Message ?? exception.Message;
                return false;
            }
        }

        // Mirrors TryLoadLayoutKit's key sweep exactly.
        private static SortedSet<string> CollectKeys(ModularSingleLevelHouseGeneratorTool.LayoutPlan plan)
        {
            var keys = new SortedSet<string>(StringComparer.Ordinal);
            foreach (var level in plan.Levels)
            {
                foreach (var run in level.Runs)
                foreach (var piece in run.Pieces)
                    keys.Add(piece.Key);
                foreach (var tile in level.FloorTiles)
                    keys.Add(tile.Key);
                foreach (var tile in level.CeilingTiles)
                    keys.Add(tile.Key);
            }

            foreach (var placement in plan.ShellPieces)
                keys.Add(placement.Key);
            return keys;
        }

        private static List<string> MissingKeys(ModularSingleLevelHouseGeneratorTool.LayoutPlan plan)
        {
            var missing = new List<string>();
            var folder = DefaultKitFolder.TrimEnd('/', '\\');
            foreach (var key in CollectKeys(plan))
            {
                if (string.IsNullOrEmpty(key)) continue;
                if (AssetDatabase.LoadAssetAtPath<GameObject>(folder + "/" + key + ".prefab") == null)
                    missing.Add(key);
            }

            return missing;
        }

        private static void Render(string prefabPath, string pngPath)
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath);
            if (prefab == null) throw new InvalidOperationException("generated prefab not found: " + prefabPath);

            var preview = new PreviewRenderUtility();
            GameObject root = null;
            GameObject keyLight = null;
            GameObject fillLight = null;
            try
            {
                preview.camera.clearFlags = CameraClearFlags.SolidColor;
                preview.camera.backgroundColor = new Color(0.16f, 0.18f, 0.21f, 1f);
                preview.camera.fieldOfView = 32f;
                preview.camera.nearClipPlane = 0.05f;
                preview.camera.farClipPlane = 500f;

                root = UnityEngine.Object.Instantiate(prefab);
                root.hideFlags = HideFlags.HideAndDontSave;
                preview.AddSingleGO(root, false);

                keyLight = AddLight(preview, Quaternion.Euler(50f, -35f, 0f), 1.1f);
                fillLight = AddLight(preview, Quaternion.Euler(25f, 145f, 0f), 0.45f);

                var bounds = BoundsOf(root);
                var center = bounds.center;
                var radius = Mathf.Max(bounds.extents.magnitude, 0.5f);
                var direction = new Vector3(1f, 0.8f, 1f).normalized;
                var distance = radius / Mathf.Tan(preview.camera.fieldOfView * 0.5f * Mathf.Deg2Rad) * 1.35f;
                preview.camera.transform.position = center + direction * distance;
                preview.camera.transform.LookAt(center, Vector3.up);

                preview.BeginPreview(new Rect(0f, 0f, Width, Height), GUIStyle.none);
                preview.camera.Render();
                var source = preview.EndPreview();
                SaveTexture(source, pngPath);
            }
            finally
            {
                if (root != null) UnityEngine.Object.DestroyImmediate(root);
                if (keyLight != null) UnityEngine.Object.DestroyImmediate(keyLight);
                if (fillLight != null) UnityEngine.Object.DestroyImmediate(fillLight);
                preview.Cleanup();
            }
        }

        private static GameObject AddLight(PreviewRenderUtility preview, Quaternion rotation, float intensity)
        {
            var go = new GameObject("ProofLight");
            go.hideFlags = HideFlags.HideAndDontSave;
            var light = go.AddComponent<Light>();
            light.type = LightType.Directional;
            light.intensity = intensity;
            go.transform.rotation = rotation;
            preview.AddSingleGO(go, false);
            return go;
        }

        private static Bounds BoundsOf(GameObject root)
        {
            var renderers = root.GetComponentsInChildren<Renderer>(true);
            if (renderers.Length == 0) throw new InvalidOperationException("prefab has no renderers");
            var bounds = renderers[0].bounds;
            for (var i = 1; i < renderers.Length; i++)
                bounds.Encapsulate(renderers[i].bounds);
            return bounds;
        }

        private static void SaveTexture(Texture source, string path)
        {
            var previous = RenderTexture.active;
            var target = RenderTexture.GetTemporary(Width, Height, 24, RenderTextureFormat.ARGB32,
                RenderTextureReadWrite.sRGB);
            try
            {
                Graphics.Blit(source, target);
                RenderTexture.active = target;
                var texture = new Texture2D(Width, Height, TextureFormat.RGB24, false);
                try
                {
                    texture.ReadPixels(new Rect(0f, 0f, Width, Height), 0, 0);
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
                RenderTexture.active = previous;
                RenderTexture.ReleaseTemporary(target);
            }
        }

        [Serializable]
        private sealed class LayoutIdProbe
        {
            public string id;
        }

        private static string LayoutIdOf(string layoutPath)
        {
            string id = null;
            try
            {
                id = JsonUtility.FromJson<LayoutIdProbe>(File.ReadAllText(layoutPath))?.id;
            }
            catch (Exception)
            {
                // A malformed layout is reported by the planner; the filename keeps the report line usable.
            }

            if (string.IsNullOrWhiteSpace(id)) id = Path.GetFileNameWithoutExtension(layoutPath);
            var builder = new StringBuilder(id.Length);
            foreach (var character in id)
                builder.Append(char.IsLetterOrDigit(character) || character == '_' || character == '-'
                    ? character
                    : '_');
            return builder.ToString();
        }

        private static string Line(string id, bool ok, string prefab, string png, string error)
        {
            return "HOUSE " + id + " ok=" + (ok ? "true" : "false") +
                   " prefab=" + OneLine(prefab) + " png=" + OneLine(png) + " error=" + OneLine(error);
        }

        private static string OneLine(string text) =>
            string.IsNullOrEmpty(text) ? string.Empty : text.Replace('\r', ' ').Replace('\n', ' ');

        private static List<string> Split(string csv)
        {
            var paths = new List<string>();
            foreach (var part in (csv ?? string.Empty).Split(';'))
                if (!string.IsNullOrWhiteSpace(part))
                    paths.Add(part.Trim());
            return paths;
        }

        private static string ArtifactRoot()
        {
            var parent = Directory.GetParent(Application.dataPath);
            return Path.Combine(parent != null ? parent.FullName : Application.dataPath,
                "artifacts", "house-layout-kit");
        }
    }
}
#endif
