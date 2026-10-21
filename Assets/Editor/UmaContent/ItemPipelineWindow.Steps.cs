#if UNITY_EDITOR
// ItemPipelineWindow.Steps.cs
// The step view: one bar per stage, in the style of the modular house generator's generation timings.
//
// WHY BARS, AND WHY THIS SHAPE. The previous view was three foldout sections of label columns - name | ms | ok/failed -
// which reads as a table with no scale: every row looked equally important whether it took 8 ms or 52 seconds, and the
// one question a timing view exists to answer ("where did the run go?") was left to be worked out by comparing numbers.
// UmaFitToBodyStage measured 52 041 ms of a 76 000 ms run, so the distribution is extremely lopsided and a table hides
// exactly that.
//
// The shape is copied deliberately from ModularSingleLevelHouseGeneratorTool.DrawGenerationTimings, because that view
// already solved the three problems this one has:
//   1. the bar is scaled to the SUM OF THE STEPS, not the wall clock, so it always fills the width even when a stage is
//      not reached - the wall-clock figure is a separate line;
//   2. the label lives INSIDE the bar (`EditorGUI.ProgressBar(rect, share, text)`), so there are no columns to keep
//      aligned and nothing can be pushed off the right edge by a long stage name;
//   3. the list scrolls with MaxHeight rather than a fixed height, so a short run shows everything with no scrollbar.
//
// ONE DELIBERATE DIFFERENCE: the bars are ordered by DURATION, longest first, not by execution order. The generator's
// steps are all a similar size, so its order is fine; here one stage is ~70% of the run and sorting puts it at the top
// where it is read. Execution order is still available, deliberately, in the "Stage order" foldout below.

using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace Zombera.Editor
{
    public sealed partial class ItemPipelineWindow
    {
        /// <summary>
        ///     Tallest the bar list may get before it scrolls. Twelve stages at 19 px plus a margin fits, so the common
        ///     case never needs a scrollbar; a longer registry scrolls instead of pushing the summary off the page.
        /// </summary>
        private const float BarsMaxHeight = 244f;

        /// <summary>Height of one bar row. 16 px is the generator's bar height; 3 px of it is the gap.</summary>
        private const float BarRowHeight = 19f;

        /// <summary>Red enough to read as a failure against the default progress-bar blue, without hiding the label.</summary>
        private static readonly Color FailedTint = new(1f, 0.45f, 0.45f);

        /// <summary>Dim for a stage the last run never reached.</summary>
        private static readonly Color NotRunTint = new(1f, 1f, 1f, 0.55f);

        private ItemPipelineBatch.StageStep FindStep(UmaContentStageId id)
        {
            for (var i = 0; i < _steps.Count; i++)
                if (_steps[i].Stage == id)
                    return _steps[i];

            return null;
        }

        /// <summary>
        ///     The step view. Before a run it says so and stops - a dry run executes nothing, so there are no durations to
        ///     draw, and an empty bar list would look like a bug rather than an absence of data.
        /// </summary>
        private void DrawSteps()
        {
            var hasRun = _steps.Count > 0;

            EditorGUILayout.LabelField(hasRun ? "Stage timings — last run" : "Stage timings", EditorStyles.boldLabel);

            if (!hasRun)
            {
                EditorGUILayout.LabelField(
                    "No live run yet. A dry run resolves the closures and executes nothing, so it records no durations.",
                    EditorStyles.wordWrappedMiniLabel);
                return;
            }

            var sum = 0d;
            for (var i = 0; i < _steps.Count; i++)
                sum += _steps[i].Milliseconds;

            if (sum <= 0d)
            {
                EditorGUILayout.LabelField("Every stage reported 0 ms.", EditorStyles.miniLabel);
                return;
            }

            var rows = BuildBarRows();
            _scrollSteps = EditorGUILayout.BeginScrollView(_scrollSteps, GUILayout.MaxHeight(BarsMaxHeight));

            for (var i = 0; i < rows.Count; i++)
                DrawStageBar(rows[i], sum);

            EditorGUILayout.EndScrollView();

            DrawStageTotals(rows, sum);
        }

        /// <summary>One bar: the stage's share of the step total, with its own numbers inside the bar.</summary>
        private static void DrawStageBar(BarRow row, double sum)
        {
            var descriptor = row.Descriptor;
            var step = row.Step;
            var share = step == null ? 0f : Mathf.Clamp01((float)(step.Milliseconds / sum));
            var rect = GUILayoutUtility.GetRect(1f, BarRowHeight);

            var previous = GUI.color;
            if (step == null) GUI.color = NotRunTint;
            else if (step.Failed > 0) GUI.color = FailedTint;

            EditorGUI.ProgressBar(rect, share, BarLabel(descriptor, step, share));

            GUI.color = previous;
        }

        private static string BarLabel(UmaContentStageDescriptor descriptor, ItemPipelineBatch.StageStep step, float share)
        {
            if (step == null) return descriptor.DisplayName + "   (not run)";

            var text = descriptor.DisplayName + "   " + step.Milliseconds + " ms   " +
                       (share * 100f).ToString("F0") + "%";

            if (step.Failed > 0) text += "   FAILED " + step.Failed;
            return text;
        }

        /// <summary>
        ///     The lines worth reading at a glance, kept OUTSIDE the scroll for the same reason the generator keeps its
        ///     wall clock there: inside, they are the first thing a long stage list pushes out of sight.
        /// </summary>
        private void DrawStageTotals(List<BarRow> rows, double sum)
        {
            var ran = 0;
            var failed = 0;
            for (var i = 0; i < rows.Count; i++)
            {
                if (rows[i].Step == null) continue;
                ran++;
                if (rows[i].Step.Failed > 0) failed++;
            }

            var line = "total " + sum.ToString("F0") + " ms across " + ran + " stage(s)";
            if (failed > 0) line += "   —   " + failed + " FAILED";

            EditorGUILayout.LabelField(line, EditorStyles.miniBoldLabel);

            if (ran < rows.Count)
                EditorGUILayout.LabelField(
                    (rows.Count - ran) + " stage(s) not reached; the run is the plan, not the registry.",
                    EditorStyles.miniLabel);
        }

        /// <summary>One row of the bar list: a stage descriptor and whatever the last run recorded for it.</summary>
        private readonly struct BarRow
        {
            public BarRow(UmaContentStageDescriptor descriptor, ItemPipelineBatch.StageStep step)
            {
                Descriptor = descriptor;
                Step = step;
            }

            public UmaContentStageDescriptor Descriptor { get; }
            public ItemPipelineBatch.StageStep Step { get; }
        }

        /// <summary>
        ///     Registry order, re-sorted so the longest stage is first and stages that did not run are last. Built per
        ///     frame: it is a dozen structs, and caching it would mean invalidating on every reload for no gain.
        /// </summary>
        private List<BarRow> BuildBarRows()
        {
            var descriptors = UmaContentPipelineRegistry.Stages;
            var rows = new List<BarRow>(descriptors.Count);

            for (var i = 0; i < descriptors.Count; i++)
                rows.Add(new BarRow(descriptors[i], FindStep(descriptors[i].Id)));

            rows.Sort(CompareBars);
            return rows;
        }

        private static int CompareBars(BarRow left, BarRow right)
        {
            // Not-run stages sink to the bottom whichever way the sort is going, so a missing stage is never mistaken for
            // a fast one.
            if (left.Step == null && right.Step == null) return 0;
            if (left.Step == null) return 1;
            if (right.Step == null) return -1;

            return right.Step.Milliseconds.CompareTo(left.Step.Milliseconds);
        }

        private void DrawStageOrder()
        {
            _showStageOrder = EditorGUILayout.Foldout(
                _showStageOrder,
                "Stage order (resolved from the registry)",
                true);

            if (!_showStageOrder)
                return;

            EditorGUI.indentLevel++;
            EditorGUILayout.LabelField(
                "Read from UmaContentPipelineRegistry — the window does not define the order, it reports it.",
                EditorStyles.wordWrappedMiniLabel);

            EditorGUILayout.TextArea(_stageOrder ?? string.Empty, GUILayout.MinHeight(110f));

            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button("Refresh stage order", GUILayout.Width(160f)))
                    _stageOrder = UmaContentPipelineRegistry.DescribePipeline();

                if (GUILayout.Button("Log mapping report", GUILayout.Width(150f)))
                    global::UnityEngine.Debug.Log("[ItemPipeline] " + UmaContentPipelineRegistry.ValidateReport());
            }

            EditorGUI.indentLevel--;
        }
    }
}
#endif
