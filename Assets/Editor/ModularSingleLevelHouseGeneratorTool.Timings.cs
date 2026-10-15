#if UNITY_EDITOR
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using Stopwatch = System.Diagnostics.Stopwatch;

namespace Zombera.Editor
{
    /// <summary>
    ///     Where one generation run spent its time, step by step, for the window to read back under the
    ///     Generate button.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///     WHY THIS EXISTS. Generating a building takes seconds and the editor reports nothing about where
    ///     they went, so every question about generation speed starts by guessing which phase is slow. Each
    ///     named step records its own elapsed milliseconds and the window prints a proportional bar per step.
    ///     </para>
    ///     <para>
    ///     THE RECORD IS STATIC AND OUTLIVES THE RUN. <c>Generate</c> returns before the window repaints, so
    ///     the numbers have to survive the call that produced them. Clearing happens at the START of a run,
    ///     which means a run that THROWS still leaves whatever it managed to record, rather than the previous
    ///     run's timings being read as this one's.
    ///     </para>
    ///     <para>
    ///     STEPS NEST, AND THAT IS INTENDED. <c>Build &amp; save prefab</c> contains the house-creation steps
    ///     inside it, so the bars do not sum to the run: the child bars account for their parent. Reading them
    ///     as disjoint shares would over-count the phases that have children.
    ///     </para>
    /// </remarks>
    public static partial class ModularSingleLevelHouseGeneratorTool
    {
        /// <summary>One recorded step: what it was called and how long it took.</summary>
        private readonly struct GenerationTiming
        {
            internal readonly string Label;
            internal readonly double Ms;

            internal GenerationTiming(string label, double ms)
            {
                Label = label;
                Ms = ms;
            }
        }

        /// <summary>
        ///     Times one step, recording on <c>Dispose</c> — so it covers the whole <c>using</c> block,
        ///     including any early exit from it.
        /// </summary>
        /// <remarks>
        ///     A STRUCT, and deliberately: <c>using var step = Step(...)</c> on a struct that implements
        ///     <see cref="System.IDisposable" /> directly calls <c>Dispose</c> without boxing it, so timing a
        ///     step allocates nothing. This runs inside the generation loop, where an allocation per step
        ///     would be paid on every prefab of a bulk run.
        ///     <para>
        ///     INTERNAL SO THE PROXY BAKER CAN TIME ITS OWN PHASES. That step is one call from here and the
        ///     second largest in a run, so a single figure for it says nothing about where its time goes. The
        ///     dependency is instrumentation-only and runs one way — the baker reads this, the generator never
        ///     reads the baker's state.
        ///     </para>
        /// </remarks>
        internal readonly struct GenerationStep : System.IDisposable
        {
            private readonly string _label;
            private readonly long _started;

            internal GenerationStep(string label)
            {
                _label = label;
                _started = Stopwatch.GetTimestamp();
            }

            public void Dispose()
            {
                if (_label == null)
                    return;

                _generationTimings.Add(new GenerationTiming(_label, ElapsedMs(_started)));
            }
        }

        /// <summary>Milliseconds since a <see cref="Stopwatch.GetTimestamp" /> reading.</summary>
        private static double ElapsedMs(long since) =>
            (Stopwatch.GetTimestamp() - since) * 1000d / Stopwatch.Frequency;

        private static readonly List<GenerationTiming> _generationTimings = new(24);
        private static string _lastGenerationAsset;
        private static double _lastGenerationWallMs;
        private static int _lastGenerationBulkCount = 1;

        /// <summary>
        ///     How tall the step list may grow before it scrolls.
        /// </summary>
        /// <remarks>
        ///     A RUN HAS ~25 STEPS at ~18 px each, which is more than the panel below the button has room for.
        ///     Chosen so a typical run scrolls a little and a short one does not scroll at all.
        /// </remarks>
        private const float TimingsMaxHeight = 260f;

        /// <summary>Opens a timed step. Dispose — which <c>using</c> does — records it.</summary>
        internal static GenerationStep Step(string label) => new(label);

        /// <summary>Clears the previous run's record and starts a new one.</summary>
        /// <remarks>
        ///     Called at the TOP of a generation, not the bottom, so a run that fails part-way still shows the
        ///     steps it reached.
        /// </remarks>
        private static void BeginGenerationTimings()
        {
            _generationTimings.Clear();
            _lastGenerationAsset = null;
            _lastGenerationWallMs = 0d;
            _lastGenerationStartedAt = Stopwatch.GetTimestamp();
        }

        private static long _lastGenerationStartedAt;

        /// <summary>Closes the run, recording the file it produced and its wall-clock time.</summary>
        /// <remarks>
        ///     IT ALSO LOGS ONE LINE. The window readout is where these are read, but a console line makes
        ///     them greppable after the fact and gives a headless run something to report — the generator is
        ///     driven from scripts often enough that a breakdown only a GUI can show would be lost there.
        /// </remarks>
        private static void EndGenerationTimings(string assetPath)
        {
            _lastGenerationAsset = assetPath;
            _lastGenerationWallMs = ElapsedMs(_lastGenerationStartedAt);

            var text = new System.Text.StringBuilder(256);
            text.Append("[GenSteps] wall ").Append(_lastGenerationWallMs.ToString("F0")).Append(" ms |");

            for (var i = 0; i < _generationTimings.Count; i++)
                text.Append(' ').Append(_generationTimings[i].Label).Append(' ')
                    .Append(_generationTimings[i].Ms.ToString("F0")).Append("ms |");

            Debug.Log(text.ToString());
        }

        /// <summary>How many prefabs the bulk button asked for, so a per-run figure is not read as a total.</summary>
        internal static void NoteBulkCount(int count) => _lastGenerationBulkCount = Mathf.Max(1, count);

        /// <summary>
        ///     Draws the step breakdown under the Generate button.
        /// </summary>
        /// <param name="scroll">
        ///     The scroll position, owned by the window. It is a <c>ref</c> rather than a field here because a
        ///     scroll position is GUI state and belongs to whoever is drawing — and because it must be a
        ///     SEPARATE one from the window's data scroll, or dragging either would move both.
        /// </param>
        /// <remarks>
        ///     THE BARS ARE SCALED TO THE SUM OF THE STEPS, not to the wall-clock total, so they always fill
        ///     the width even when a run stops early. The wall-clock figure is printed separately because the
        ///     two differ: they bracket everything the steps did not name.
        ///     <para>
        ///     THE LIST SCROLLS BECAUSE A RUN HAS ~25 STEPS AND THE PANEL BELOW THE BUTTON IS THE BOTTOM OF
        ///     THE WINDOW. Drawing them unclipped pushed the summary lines off the end, so the two numbers
        ///     most worth reading — the wall clock and the asset path — were the ones that fell off.
        ///     <c>MaxHeight</c> rather than a fixed height so a short run shows all of it with no scrollbar,
        ///     and only a long one scrolls.
        ///     </para>
        /// </remarks>
        internal static void DrawGenerationTimings(ref Vector2 scroll)
        {
            if (_generationTimings.Count == 0)
                return;

            EditorGUILayout.Space(6f);
            EditorGUILayout.LabelField(
                _lastGenerationBulkCount > 1
                    ? $"Generation steps — last of {_lastGenerationBulkCount} runs"
                    : "Generation steps",
                EditorStyles.boldLabel);

            var sum = 0d;
            for (var i = 0; i < _generationTimings.Count; i++)
                sum += _generationTimings[i].Ms;

            if (sum <= 0d)
                return;

            scroll = EditorGUILayout.BeginScrollView(scroll, GUILayout.MaxHeight(TimingsMaxHeight));

            for (var i = 0; i < _generationTimings.Count; i++)
            {
                var timing = _generationTimings[i];
                var share = timing.Ms / sum;

                var rect = GUILayoutUtility.GetRect(1f, 16f);
                EditorGUI.ProgressBar(rect, (float)share,
                    $"{timing.Label}   {timing.Ms:F0} ms   {share * 100d:F0}%");
            }

            EditorGUILayout.EndScrollView();

            // OUTSIDE THE SCROLL ON PURPOSE. These are the two lines worth reading at a glance, and inside the
            // scroll they were the first to be pushed out of sight.
            if (_lastGenerationWallMs > 0d)
                EditorGUILayout.LabelField(
                    $"Wall clock   {_lastGenerationWallMs:F0} ms   " +
                    $"({_generationTimings.Count} steps, sum {sum:F0} ms)",
                    EditorStyles.miniBoldLabel);

            if (!string.IsNullOrEmpty(_lastGenerationAsset))
                EditorGUILayout.LabelField(_lastGenerationAsset, EditorStyles.miniLabel);
        }
    }
}
#endif
