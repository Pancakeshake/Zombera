#if UNITY_EDITOR
// ItemPipelineWindow.Steps.cs
// The step view: one collapsible section per stage family, with a duration and a failure count per step.
//
// MODELLED ON THE WORLD BUILDER HUB (CityPipelineRunnerWindow.DrawStepSections). The hub groups its steps
// by dependency band because its registry declares sections; this registry does not, so the section is
// DERIVED from UmaContentPipelineRegistry.IsApplicable - a stage both families use is "Shared", one only
// clothing uses is "Clothing", and so on. That keeps the grouping honest without adding a field the runner
// would then have to maintain.
//
// THE STAGE LIST IS NEVER HARD-CODED HERE. It comes from UmaContentPipelineRegistry.Stages, and the
// durations come from the summary the batch writes, so a stage added to the registry appears here without
// this file changing.

using System.Collections.Generic;
using System.Text;
using UnityEditor;
using UnityEngine;

namespace Zombera.Editor
{
    public sealed partial class ItemPipelineWindow
    {
        private const string SharedSection = "Shared";
        private const string ClothingSection = "Clothing";
        private const string WeaponSection = "Weapon";

        /// <summary>
        ///     Which section a stage belongs in, derived from the registry's own applicability rule rather
        ///     than from a hand-written list that could drift from it.
        /// </summary>
        private static string SectionFor(UmaContentStageId id)
        {
            var clothing = UmaContentPipelineRegistry.IsApplicable(id, UmaContentKind.Clothing);
            var weapon = UmaContentPipelineRegistry.IsApplicable(id, UmaContentKind.Weapon);

            if (clothing && weapon)
                return SharedSection;

            return clothing ? ClothingSection : WeaponSection;
        }

        private ItemPipelineBatch.StageStep FindStep(UmaContentStageId id)
        {
            for (var i = 0; i < _steps.Count; i++)
            {
                if (_steps[i].Stage == id)
                    return _steps[i];
            }

            return null;
        }

        /// <summary>Total ms for one section, and how many of its stages reported a failure.</summary>
        private void SectionTotals(string section, out long milliseconds, out int failed, out int total)
        {
            milliseconds = 0;
            failed = 0;
            total = 0;

            var descriptors = UmaContentPipelineRegistry.Stages;
            for (var i = 0; i < descriptors.Count; i++)
            {
                if (SectionFor(descriptors[i].Id) != section)
                    continue;

                total++;
                var step = FindStep(descriptors[i].Id);
                if (step == null)
                    continue;

                milliseconds += step.Milliseconds;
                failed += step.Failed;
            }
        }

        /// <summary>The step view. Shows the resolved pipeline even before a run, so the plan is visible.</summary>
        private void DrawSteps()
        {
            var hasRun = _steps.Count > 0;
            var header = hasRun
                ? "Steps — durations from the last live run"
                : "Steps — registry order (no live run yet)";

            EditorGUILayout.LabelField(header, EditorStyles.boldLabel);

            if (!hasRun)
            {
                EditorGUILayout.LabelField(
                    "A live run records a duration and a failure count per stage; a dry run executes nothing "
                    + "and so leaves these empty.", EditorStyles.wordWrappedMiniLabel);
            }

            _scrollSteps = EditorGUILayout.BeginScrollView(_scrollSteps, GUILayout.Height(240f));
            DrawStepSection(SharedSection);
            DrawStepSection(ClothingSection);
            DrawStepSection(WeaponSection);
            EditorGUILayout.EndScrollView();

            if (hasRun)
            {
                long total = 0;
                for (var i = 0; i < _steps.Count; i++)
                    total += _steps[i].Milliseconds;

                EditorGUILayout.LabelField(
                    "total across stages: " + total + " ms   (summed over every item; one batch run executes "
                    + "each stage once per item)", EditorStyles.miniLabel);
            }
        }

        private void DrawStepSection(string section)
        {
            long milliseconds;
            int failed;
            int total;
            SectionTotals(section, out milliseconds, out failed, out total);

            if (total == 0)
                return;

            var collapsed = _collapsedSections.Contains(section);
            var label = new StringBuilder(section).Append("  (").Append(total).Append(" stage(s)");

            if (milliseconds > 0)
                label.Append(", ").Append(milliseconds).Append(" ms");
            if (failed > 0)
                label.Append(", ").Append(failed).Append(" FAILED");

            label.Append(')');

            var expanded = EditorGUILayout.BeginFoldoutHeaderGroup(!collapsed, label.ToString());
            if (expanded == collapsed)
            {
                if (expanded)
                    _collapsedSections.Remove(section);
                else
                    _collapsedSections.Add(section);
            }

            if (expanded)
            {
                EditorGUI.indentLevel++;
                DrawSectionSteps(section);
                EditorGUI.indentLevel--;
            }

            EditorGUILayout.EndFoldoutHeaderGroup();
        }

        private void DrawSectionSteps(string section)
        {
            var descriptors = UmaContentPipelineRegistry.Stages;
            for (var i = 0; i < descriptors.Count; i++)
            {
                var descriptor = descriptors[i];
                if (SectionFor(descriptor.Id) != section)
                    continue;

                DrawStepRow(descriptor, FindStep(descriptor.Id));
            }
        }

        private void DrawStepRow(UmaContentStageDescriptor descriptor, ItemPipelineBatch.StageStep step)
        {
            // The NUMBER columns are reserved and the NAME takes whatever is left. Without this the long
            // stage names ("Validate rig (bones, weights, single armature)") claim their full width and push
            // the durations off the right edge - and the duration is the one figure this view exists for.
            // 28 px covers the section indent, which currentViewWidth does not subtract.
            const float NumbersWidth = 230f;
            var nameWidth = Mathf.Max(110f, EditorGUIUtility.currentViewWidth - NumbersWidth - 28f);

            using (new EditorGUILayout.HorizontalScope())
            {
                var previous = GUI.color;

                if (step != null && step.Failed > 0)
                    GUI.color = new Color(1f, 0.45f, 0.45f);
                else if (step != null)
                    GUI.color = new Color(0.40f, 0.85f, 0.40f);

                EditorGUILayout.LabelField(descriptor.DisplayName, EditorStyles.miniLabel,
                    GUILayout.Width(nameWidth));
                GUI.color = previous;

                if (step == null)
                {
                    EditorGUILayout.LabelField("not run", EditorStyles.miniLabel, GUILayout.Width(80f));
                    return;
                }

                EditorGUILayout.LabelField(step.Milliseconds + " ms", EditorStyles.miniLabel,
                    GUILayout.Width(80f));
                EditorGUILayout.LabelField(
                    "ok=" + step.Ok + (step.Failed > 0 ? "  failed=" + step.Failed : string.Empty),
                    EditorStyles.miniLabel, GUILayout.Width(140f));
            }

            if (step != null && !string.IsNullOrEmpty(step.FirstError))
                EditorGUILayout.LabelField("      " + step.FirstError, EditorStyles.wordWrappedMiniLabel);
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
