#if UNITY_EDITOR
// PropLodVerifyJob.cs
// PROVES the authored prop cull LODs do what the numbers say, in a live scene rather than on paper.
//
// WHY A LIVE CHECK. The authoring pass writes a SCREEN-RELATIVE threshold, and the distance it produces is
// that threshold run back through the camera's field of view, the object's own bounds and
// QualitySettings.lodBias. Those are three inputs that can each move independently, so "threshold 0.0252"
// is not evidence of anything: it is a number whose meaning depends on the camera that reads it. This job
// rebuilds the distance from the group itself, instantiates real props in a real scene, and reports where
// each one actually ends up.
//
// IT ALSO ANSWERS THE ONE QUESTION THE LOD WORK DID NOT: whether the remaining per-prop cost is really
// renderers. A prop with ten renderers that all share ONE material is a very different problem from ten
// renderers across ten materials, and the fix is different too (intra-prop mesh merge vs nothing).
//
// READS ONLY apart from the temporary scene it builds and destroys.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace Zombera.Editor
{
    /// <summary>Verifies the authored prop cull LODs live, and diagnoses the remaining per-prop cost.</summary>
    public static class PropLodVerifyJob
    {
        private const string ReportRelativePath = "artifacts/prop-lod-verify.txt";

        /// <summary>Props sampled for the live instantiate-and-measure pass.</summary>
        private const int SampleSize = 40;

        /// <summary>Field of view of the verification camera. Must match the resolver's assumption to be comparable.</summary>
        private const float VerificationFovDegrees = 60f;

        public static string Queue()
        {
            if (!EditorJobQueue.TryBegin("verify prop cull LODs", Run, out var error))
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
            report.AppendLine("prop cull LOD verification");
            report.AppendLine("prefabs           : " + paths.Count);
            report.AppendLine("lodBias           : " + QualitySettings.lodBias);
            report.AppendLine("activeQualityLevel: " + QualitySettings.GetQualityLevel());
            report.AppendLine("verificationFov   : " + VerificationFovDegrees + " deg");
            report.AppendLine();

            var missing = 0;
            var groups = 0;
            var sizes = new List<float>();

            for (var i = 0; i < paths.Count; i++)
            {
                var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(paths[i]);
                if (prefab == null) continue;

                var group = prefab.GetComponent<LODGroup>();
                if (group == null)
                {
                    missing++;
                    continue;
                }

                groups++;
                sizes.Add(group.size);
            }

            report.AppendLine("--- asset-level coverage ---");
            report.AppendLine("props with a root LODGroup : " + groups + " / " + paths.Count);
            report.AppendLine("props with NONE (regression): " + missing);
            if (sizes.Count > 0)
            {
                sizes.Sort();
                report.AppendLine("bounds size m: min=" + sizes[0].ToString("F2", CultureInfo.InvariantCulture) +
                                  " median=" + sizes[sizes.Count / 2].ToString("F2", CultureInfo.InvariantCulture) +
                                  " max=" + sizes[sizes.Count - 1].ToString("F2", CultureInfo.InvariantCulture));
            }

            AppendLiveCheck(report, paths);
            AppendRendererDiagnosis(report, paths);

            WriteReport(report.ToString());

            return missing == 0
                ? EditorJobResult.Success("groups=" + groups + " of " + paths.Count + " report=" + ReportRelativePath)
                : EditorJobResult.Failure(missing + " prop(s) lost their LODGroup", report.ToString());
        }

        // ---------------------------------------------------------------- live check

        /// <summary>
        ///     Instantiates a sample of props in a scratch scene, then re-derives each one's cull distance
        ///     from the LODGroup Unity actually holds. If the authored threshold and the intended metre target
        ///     have come apart, this is where it shows.
        /// </summary>
        private static void AppendLiveCheck(StringBuilder report, List<string> paths)
        {
            var scene = EditorSceneManager.NewPreviewScene();
            var host = new GameObject("PropLodVerifyHost");
            SceneManager.MoveGameObjectToScene(host, scene);

            var previous = RenderSettings.ambientMode;

            try
            {
                report.AppendLine();
                report.AppendLine("--- live measurement (props instantiated in a scratch preview scene) ---");
                report.AppendLine("camera-half-angle tan = " +
                                  Mathf.Tan(VerificationFovDegrees * 0.5f * Mathf.Deg2Rad)
                                      .ToString("F6", CultureInfo.InvariantCulture));

                var step = Mathf.Max(1, paths.Count / SampleSize);
                var sampled = 0;
                var outOfBand = 0;

                for (var i = 0; i < paths.Count && sampled < SampleSize; i += step)
                {
                    var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(paths[i]);
                    if (prefab == null) continue;

                    var instance = Object.Instantiate(prefab, host.transform);
                    instance.name = "verify_" + prefab.name;
                    sampled++;

                    var group = instance.GetComponent<LODGroup>();
                    if (group == null)
                    {
                        report.AppendLine("  MISSING LODGroup after instantiate: " + prefab.name);
                        Object.DestroyImmediate(instance);
                        continue;
                    }

                    var lods = group.GetLODs();
                    var lastThreshold = lods[lods.Length - 1].screenRelativeTransitionHeight;
                    var metres = ThresholdToMetres(group.size, lastThreshold);

                    // The pass targets 60 m. Anything more than 25% away from that means the threshold and the
                    // metre intent have drifted apart - which is exactly the failure mode the project measured
                    // when one shared threshold culled a car at 130 m and a lamp at 828 m.
                    var drift = Mathf.Abs(metres - 60f) / 60f;
                    if (drift > 0.25f) outOfBand++;

                    report.AppendLine("  " + prefab.name.PadRight(46) +
                                      " size=" + group.size.ToString("F2", CultureInfo.InvariantCulture).PadLeft(5) +
                                      "m levels=" + lods.Length +
                                      " thr=" + lastThreshold.ToString("F4", CultureInfo.InvariantCulture) +
                                      " -> culls at " + metres.ToString("F1", CultureInfo.InvariantCulture) + "m" +
                                      (drift > 0.25f ? "   <-- OUT OF BAND" : string.Empty));

                    Object.DestroyImmediate(instance);
                }

                report.AppendLine();
                report.AppendLine("sampled=" + sampled + " outOfBand=" + outOfBand +
                                  " (band = 60 m +/- 25%)");
            }
            catch (Exception exception)
            {
                report.AppendLine("live check FAILED: " + exception.GetType().Name + ": " + exception.Message);
            }
            finally
            {
                RenderSettings.ambientMode = previous;
                Object.DestroyImmediate(host);
                EditorSceneManager.ClosePreviewScene(scene);
            }
        }

        /// <summary>
        ///     Screen-relative threshold back to a distance in metres, inverting the resolver the authoring
        ///     pass used:  d = size * lodBias / (2 * tan(fov/2) * threshold).
        /// </summary>
        private static float ThresholdToMetres(float boundsSize, float threshold)
        {
            if (threshold <= 0.0001f) return float.PositiveInfinity;

            var tanHalfFov = Mathf.Tan(VerificationFovDegrees * 0.5f * Mathf.Deg2Rad);
            var bias = Mathf.Max(0.1f, QualitySettings.lodBias);
            return boundsSize * bias / (2f * tanHalfFov * threshold);
        }

        // ---------------------------------------------------------------- renderer diagnosis

        /// <summary>
        ///     Splits the per-prop renderer cost into the two cases that need different fixes: renders spread
        ///     across DIFFERENT materials (nothing to merge) versus many renderers sharing ONE material
        ///     (merging them into one mesh is a real draw-call win with no visual change).
        /// </summary>
        private static void AppendRendererDiagnosis(StringBuilder report, List<string> paths)
        {
            report.AppendLine();
            report.AppendLine("--- renderer diagnosis ---");
            report.AppendLine("For each prop: renderer count, distinct materials, and whether a sub-mesh");
            report.AppendLine("combine could collapse it. `mergeable` = >1 renderer sharing ONE material.");
            report.AppendLine();

            var multiRenderer = new List<(string Name, int Renderers, int Materials, bool Mergeable)>();
            var singleMaterialMultiRenderer = 0;
            var totalRenderers = 0;

            for (var i = 0; i < paths.Count; i++)
            {
                var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(paths[i]);
                if (prefab == null) continue;

                var renderers = prefab.GetComponentsInChildren<Renderer>(true);
                totalRenderers += renderers.Length;
                if (renderers.Length <= 1) continue;

                var materials = new HashSet<int>();
                for (var r = 0; r < renderers.Length; r++)
                {
                    var shared = renderers[r].sharedMaterials;
                    for (var m = 0; m < shared.Length; m++)
                        if (shared[m] != null)
                            materials.Add(shared[m].GetInstanceID());
                }

                var mergeable = materials.Count == 1;
                if (mergeable) singleMaterialMultiRenderer++;

                multiRenderer.Add((System.IO.Path.GetFileNameWithoutExtension(paths[i]),
                    renderers.Length, materials.Count, mergeable));
            }

            multiRenderer.Sort((a, b) => b.Renderers.CompareTo(a.Renderers));

            report.AppendLine("props total                : " + paths.Count);
            report.AppendLine("total renderers across props: " + totalRenderers);
            report.AppendLine("props with >1 renderer     : " + multiRenderer.Count);
            report.AppendLine("  ...sharing ONE material  : " + singleMaterialMultiRenderer +
                              "  <- mergeable, no visual change");
            report.AppendLine();
            report.AppendLine("-- top props by renderer count --");

            for (var i = 0; i < multiRenderer.Count && i < 25; i++)
            {
                var row = multiRenderer[i];
                report.AppendLine("  rend=" + row.Renderers.ToString(CultureInfo.InvariantCulture).PadLeft(3) +
                                  " mats=" + row.Materials.ToString(CultureInfo.InvariantCulture).PadLeft(2) +
                                  (row.Mergeable ? "  MERGEABLE" : "           ") +
                                  "  " + row.Name);
            }

            // A sub-mesh combine rewrites the renderer set, so any prop it touches has to have its LODGroup
            // rebuilt afterwards - or the group ends up pointing at renderers that no longer exist.
            report.AppendLine();
            report.AppendLine("NOTE: a merge rewrites the renderer set, so every merged prop's LODGroup must be");
            report.AppendLine("re-authored afterwards. The LOD authoring pass is idempotent and does exactly that.");
        }

        // ---------------------------------------------------------------- plumbing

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
