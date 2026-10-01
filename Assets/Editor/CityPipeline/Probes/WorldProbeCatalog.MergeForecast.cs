#if UNITY_EDITOR
// WorldProbeCatalog.MergeForecast.cs
// Answers "what would a per-cell mesh merge do to the open world, and would it bloat the build?" - with no
// build, in seconds.
//
// WHY THIS EXISTS. The per-cell merge was designed, dry-run, built and measured before anyone computed
// what it would do to the SIZE of the scene. It removed 19,926 objects and grew the build from 5.0 GB to
// 9.5 GB, because merging stores a private copy of every member's vertices while the unmerged scene shares
// one mesh across 51,510 renderers. The load got ~7.8 s slower. The whole thing was arithmetic, and the
// arithmetic was available in the editor the entire time - it just had no home.
//
// This probe is that home. It runs the SAME StaticMeshMerger.Analyze the build's shaper runs, so the
// forecast cannot drift from what merge-meshes would actually do, and it reports the one number object
// counts cannot show: duplicationRatio, mergedVertices / distinctSourceVertices.
//
// HOW TO READ IT
//   ratio ~1     each mesh is used about once - merging is size-neutral, the object win is real
//   ratio 1.5-4  a few copies of shared geometry; weigh the object win against the extra bytes
//   ratio >4     REJECT. This is the fence case: merging would store thousands of copies of one small
//                mesh. The tool for highly-repeated content is GPU instancing, not merging.
//
// WHY IT SCANS EVERY LOADED SCENE. The first version analysed SceneManager.GetActiveScene(), which is
// whatever the editor last had focused - measured, that was the 2-object Boot scene, so the probe reported
// "2 candidates, nothing to merge" against a world holding 81,026. It now analyses every loaded scene and
// reports the one with the most candidates, naming the others so the choice is visible rather than assumed.

using System.Collections.Generic;
using System.Text;
using UnityEngine;
using UnityEngine.SceneManagement;
using Zombera.Editor.Build;

namespace Zombera.Editor
{
    /// <summary>Registered, budget-bounded world probes.</summary>
    public static partial class WorldProbeCatalog
    {
        public const string MergeForecastProbe = "merge-forecast";

        private struct SceneForecast
        {
            public string Name;
            public int Candidates;
            public StaticMeshMerger.MergeAnalysis Analysis;
        }

        /// <summary>Budget is a RENDERER cap, enforced inside the collector rather than here.</summary>
        private static EditorJobResult RunMergeForecast(int sampleBudget)
        {
            var plan = SceneShapePlan.Load();
            var settings = new StaticMeshMerger.Settings
            {
                CellMetres = plan.MergeCellMetres,
                MaxRenderers = Mathf.Max(1000, sampleBudget),
                ReportOnly = true
            };

            var forecasts = new List<SceneForecast>();
            var chosen = -1;

            for (var i = 0; i < SceneManager.sceneCount; i++)
            {
                var scene = SceneManager.GetSceneAt(i);
                if (!scene.isLoaded || scene.rootCount == 0) continue;

                var analysis = StaticMeshMerger.Analyze(scene.GetRootGameObjects(), settings);
                forecasts.Add(new SceneForecast
                {
                    Name = scene.name,
                    Candidates = analysis.CandidateRenderers,
                    Analysis = analysis
                });

                if (chosen < 0 || analysis.CandidateRenderers > forecasts[chosen].Candidates)
                    chosen = forecasts.Count - 1;
            }

            if (chosen < 0)
                return EditorJobResult.Failure("no loaded scene with root objects - is the world scene open?");

            var report = new StringBuilder();
            report.Append("cellMetres=").Append(settings.CellMetres.ToString("0.#"))
                .Append(" rendererBudgetPerScene=").Append(settings.MaxRenderers)
                .Append(" stagedPlan=").Append(plan.FileFound ? plan.Describe() : "absent (defaults)").AppendLine();

            report.Append("loadedScenes=").Append(forecasts.Count)
                .Append(" analysed='").Append(forecasts[chosen].Name).AppendLine("' (most merge candidates)");
            for (var i = 0; i < forecasts.Count; i++)
            {
                report.Append("    ").Append(forecasts[i].Candidates).Append(" candidate(s)  ")
                    .Append(forecasts[i].Name)
                    .Append(i == chosen ? "   <- reported below" : string.Empty).AppendLine();
            }

            report.AppendLine();
            report.Append(forecasts[chosen].Analysis.Describe());
            report.AppendLine();
            report.AppendLine("Read-only: nothing was mutated. The build reports the same numbers from the same code");
            report.AppendLine("and adds the one thing only a build can measure - the actual load time.");

            return EditorJobResult.Success(report.ToString());
        }
    }
}
#endif
