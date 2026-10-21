// SceneTypeCensusJob.cs
// Reports what each LOADED scene is made of, per root, plus a component-type histogram - so a laggy build can be
// attributed to content instead of guessed at.
//
// TWO BUGS IN THE FIRST VERSION, BOTH FIXED HERE:
//  1. It scanned SceneManager.GetActiveScene(), and with Boot + World open the ACTIVE scene is Boot. It reported
//     roots=6 in 1.75 s and described the wrong scene entirely. It now walks EVERY loaded scene by root.
//  2. It used whole-scene FindObjectsByType calls, which walk every object in the editor process. Root-scoped
//     GetComponentsInChildren(true) reaches the same objects for the scenes that are actually loaded, and is
//     bounded by those roots.
//
// WHY ROOT-SCOPED MATTERS: this is the scan that wedged the editor once when it was run inline (AGENTS.md section
// 9). As a job it is bounded and leaves a file; the report also returns the written path and size so a silent
// write failure is visible instead of being mistaken for "nothing to report".

#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Zombera.Editor.Diagnostics
{
    /// <summary>Queues a component census of every loaded scene.</summary>
    public static class SceneTypeCensusJob
    {
        private const string RelativeReportPath = "artifacts/diag/scene-type-census.txt";
        private const int TopTypeCount = 30;

        /// <summary>Types that prove which kind of building was placed, so the answer is not inferred.</summary>
        private static readonly string[] MarkerTypes =
        {
            "StructureHealth",
            "BuildingSocket",
            "BuildingPart",
            "BuildPiece",
            "StreamedCityBuildingProxySwap",
            "WorldStateGeneratedEntityView"
        };

        public static string Queue()
        {
            return EditorJobQueue.TryBegin("scene-type-census", Run, out var error)
                ? "queued"
                : "refused: " + error;
        }

        private static EditorJobResult Run()
        {
            var report = new StringBuilder(16384);
            var counts = new Dictionary<string, int>(512);
            var summary = new StringBuilder();

            var sceneCount = SceneManager.sceneCount;
            report.AppendLine("loaded scenes=" + sceneCount + "  isPlaying=" + Application.isPlaying);

            var totalsRenderers = 0;
            var totalsColliders = 0;
            var totalsBehaviours = 0;

            for (var s = 0; s < sceneCount; s++)
            {
                var scene = SceneManager.GetSceneAt(s);
                if (!scene.isLoaded)
                {
                    report.AppendLine("scene '" + scene.name + "' NOT LOADED");
                    continue;
                }

                var roots = scene.GetRootGameObjects();
                report.AppendLine();
                report.AppendLine("=== scene '" + scene.name + "' roots=" + roots.Length + " ===");

                for (var r = 0; r < roots.Length; r++)
                {
                    var root = roots[r];
                    if (root == null) continue;

                    var renderers = root.GetComponentsInChildren<Renderer>(true);
                    var colliders = root.GetComponentsInChildren<Collider>(true);
                    var behaviours = root.GetComponentsInChildren<MonoBehaviour>(true);
                    var lodGroups = root.GetComponentsInChildren<LODGroup>(true);

                    totalsRenderers += renderers.Length;
                    totalsColliders += colliders.Length;
                    totalsBehaviours += behaviours.Length;

                    report.Append("  '").Append(root.name).Append("'")
                        .Append("  renderers=").Append(renderers.Length.ToString(CultureInfo.InvariantCulture))
                        .Append("  colliders=").Append(colliders.Length.ToString(CultureInfo.InvariantCulture))
                        .Append("  behaviours=").Append(behaviours.Length.ToString(CultureInfo.InvariantCulture))
                        .Append("  lodGroups=").Append(lodGroups.Length.ToString(CultureInfo.InvariantCulture));

                    if (root.name.IndexOf("proxy", StringComparison.OrdinalIgnoreCase) >= 0)
                        report.Append("   <-- named 'proxy'");

                    report.AppendLine();

                    Accumulate(behaviours, counts);
                }
            }

            report.AppendLine();
            report.AppendLine("=== totals across loaded scenes ===");
            report.AppendLine("renderers=" + totalsRenderers + "  colliders=" + totalsColliders +
                               "  behaviours=" + totalsBehaviours);

            AppendMarkers(report);
            AppendHistogram(report, counts);

            summary.Append("renderers=").Append(totalsRenderers)
                .Append(" colliders=").Append(totalsColliders)
                .Append(" behaviours=").Append(totalsBehaviours);

            var writeNote = WriteReport(report.ToString());
            summary.Append(" | ").Append(writeNote);

            return EditorJobResult.Success(summary.ToString());
        }

        private static void Accumulate(MonoBehaviour[] behaviours, Dictionary<string, int> counts)
        {
            for (var i = 0; i < behaviours.Length; i++)
            {
                var behaviour = behaviours[i];
                if (behaviour == null) continue;

                string typeName;
                try
                {
                    typeName = behaviour.GetType().Name;
                }
                catch (Exception)
                {
                    typeName = "<GetType threw>";
                }

                counts.TryGetValue(typeName, out var count);
                counts[typeName] = count + 1;
            }
        }

        /// <summary>
        ///     Counts the components that distinguish a placed PROXY from a placed FULL building.
        /// </summary>
        /// <remarks>
        ///     The whole point of the change under test. A proxy clone carries no StructureHealth / BuildingSocket /
        ///     BuildingPart and does carry StreamedCityBuildingProxySwap; a full destructible building is the
        ///     opposite. Reading the histogram alone leaves you inferring which happened.
        /// </remarks>
        private static void AppendMarkers(StringBuilder report)
        {
            report.AppendLine();
            report.AppendLine("=== building markers (proxy vs full) ===");

            for (var i = 0; i < MarkerTypes.Length; i++)
            {
                var type = ResolveType(MarkerTypes[i]);
                var count = type == null ? -1 : CountLoaded(type);
                report.Append("  ").Append(MarkerTypes[i].PadRight(34)).Append(count < 0 ? "not loaded" : count.ToString(CultureInfo.InvariantCulture));
                report.AppendLine();
            }
        }

        private static int CountLoaded(Type type)
        {
            var total = 0;

            for (var s = 0; s < SceneManager.sceneCount; s++)
            {
                var scene = SceneManager.GetSceneAt(s);
                if (!scene.isLoaded) continue;

                var roots = scene.GetRootGameObjects();
                for (var r = 0; r < roots.Length; r++)
                {
                    if (roots[r] == null) continue;
                    total += roots[r].GetComponentsInChildren(type, true).Length;
                }
            }

            return total;
        }

        private static void AppendHistogram(StringBuilder report, Dictionary<string, int> counts)
        {
            var ordered = new List<KeyValuePair<string, int>>(counts);
            ordered.Sort((left, right) => right.Value.CompareTo(left.Value));

            report.AppendLine();
            report.AppendLine("=== top " + TopTypeCount + " MonoBehaviour types ===");

            var limit = Math.Min(TopTypeCount, ordered.Count);
            for (var i = 0; i < limit; i++)
                report.Append("  ").Append(ordered[i].Value.ToString(CultureInfo.InvariantCulture).PadLeft(8))
                    .Append("  ").AppendLine(ordered[i].Key);
        }

        private static Type ResolveType(string simpleName)
        {
            foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
            {
                Type[] types;
                try
                {
                    types = assembly.GetTypes();
                }
                catch (System.Reflection.ReflectionTypeLoadException partial)
                {
                    types = partial.Types;
                }
                catch (Exception)
                {
                    continue;
                }

                if (types == null) continue;

                for (var i = 0; i < types.Length; i++)
                    if (types[i] != null && types[i].Name == simpleName &&
                        typeof(Component).IsAssignableFrom(types[i]))
                        return types[i];
            }

            return null;
        }

        /// <summary>Writes the report and says so, so a failed write cannot look like an empty result.</summary>
        private static string WriteReport(string text)
        {
            try
            {
                var root = Directory.GetParent(Application.dataPath);
                var basePath = root != null ? root.FullName : Application.dataPath;
                var path = Path.Combine(basePath, RelativeReportPath.Replace('/', Path.DirectorySeparatorChar));
                var directory = Path.GetDirectoryName(path);

                if (directory != null)
                    Directory.CreateDirectory(directory);

                File.WriteAllText(path, text, new UTF8Encoding(false));
                return "wrote " + path + " (" + text.Length + " chars)";
            }
            catch (Exception exception)
            {
                return "REPORT WRITE FAILED: " + exception.GetType().Name + ": " + exception.Message;
            }
        }
    }
}
#endif
