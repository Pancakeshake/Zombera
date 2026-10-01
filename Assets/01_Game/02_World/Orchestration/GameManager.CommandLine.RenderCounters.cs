using System.Globalization;
using Unity.Profiling;
using UnityEngine;

namespace Zombera.Core
{
    /// <summary>
    ///     Reads Unity's per-frame RENDER counters from a built player, which is the only way to find out what a
    ///     GPU-bound frame is actually spending its time on.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///         WHY THIS EXISTS. The player report can say the frame is GPU-bound (<c>gpuMs</c> 24.3 ms against a
    ///         29.5 ms frame, uncapped) and it still cannot say whether those 24 ms are a draw-call submission problem
    ///         or a geometry problem - and those have completely different fixes. The counters answer it directly:
    ///         a five-figure <c>Batches Count</c> with a modest <c>Triangles Count</c> is submission-bound, while a
    ///         huge triangle count with few batches is geometry-bound.
    ///     </para>
    ///     <para>
    ///         These are the same numbers the Game View Stats window shows, so they are collected in a player whether
    ///         or not a profiler is attached - unlike the marker-based approach, which failed here because
    ///         <c>Gfx.WaitForPresentOnGfxThread</c> does not exist in this build.
    ///     </para>
    ///     <para>
    ///         A counter whose name is missing from this Unity build reports <c>unavailable</c> rather than <c>0</c>,
    ///         because a real zero and an absent counter are different answers and the first player report here was
    ///         misread precisely because a missing reading looked like a measurement.
    ///     </para>
    /// </remarks>
    public sealed partial class GameManager
    {
        private sealed class RenderCounterSet : System.IDisposable
        {
            private static readonly string[] CounterNames =
            {
                "Draw Calls Count",
                "Batches Count",
                "SetPass Calls Count",
                "Triangles Count",
                "Vertices Count",
                "Shadow Casters Count",
                "Visible Skinned Meshes Count"
            };

            private readonly ProfilerRecorder[] _recorders;
            private readonly double[] _sums;
            private readonly int[] _samples;

            public RenderCounterSet()
            {
                _recorders = new ProfilerRecorder[CounterNames.Length];
                _sums = new double[CounterNames.Length];
                _samples = new int[CounterNames.Length];

                for (var i = 0; i < CounterNames.Length; i++)
                {
                    _recorders[i] = new ProfilerRecorder(
                        ProfilerCategory.Render, CounterNames[i], 1, ProfilerRecorderOptions.Default);
                }
            }

            /// <summary>Accumulates one frame's reading. Counters that do not exist are skipped, not counted as zero.</summary>
            public void Sample()
            {
                for (var i = 0; i < _recorders.Length; i++)
                {
                    var recorder = _recorders[i];
                    if (!recorder.Valid || recorder.Count <= 0) continue;

                    _sums[i] += recorder.LastValueAsDouble;
                    _samples[i]++;
                }
            }

            public void Log()
            {
                var text = "[BuildReport] renderCounters (mean per frame over the window)";
                for (var i = 0; i < _recorders.Length; i++)
                {
                    text += ", " + CounterNames[i] + "=";
                    text += _samples[i] == 0
                        ? "unavailable"
                        : (_sums[i] / _samples[i]).ToString("F0", CultureInfo.InvariantCulture);
                }

                Debug.Log(text + " - a huge Batches Count is submission-bound (batching/culling); a huge Triangles " +
                          "Count is geometry-bound; both low means the GPU cost is not the scene's objects at all.");
            }

            public void Dispose()
            {
                for (var i = 0; i < _recorders.Length; i++) _recorders[i].Dispose();
            }
        }
    }
}
