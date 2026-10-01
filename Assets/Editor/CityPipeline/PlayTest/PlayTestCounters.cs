#if UNITY_EDITOR
// PlayTestCounters.cs
// The profiler counters the play-test loop samples, and the units they arrive in.
//
// WHY THIS IS A TABLE AND NOT A LIST OF CONSTANTS: ProfilerRecorder counter names are string-keyed
// runtime lookups, and a name that does not exist in this Unity build produces an INVALID recorder that
// silently reports 0 rather than failing. A table lets the sampler report "unavailable" per counter, so a
// missing name is visible in the artifact instead of being mistaken for a real zero - which is exactly the
// failure mode EditorFrameProbe.Finish() documents for the render-budget probe ("no render counter produced
// a value"). Every name here is a CANDIDATE: validity is decided at runtime, per run.
//
// The five Render names are the ones this repo already proved work (EditorFrameProbe.cs /
// WorldProbeCatalog.RenderBudget.cs). The CPU/GC/memory names are the standard Unity counters and are the
// reason the loop can measure load stalls at all: frame delta alone is capped by the scene's frame pacing.

using Unity.Profiling;

namespace Zombera.Editor.PlayTest
{
    /// <summary>One candidate counter: its artifact key, profiler lookup, and display unit.</summary>
    internal readonly struct PlayTestCounterSpec
    {
        public readonly string Key;
        public readonly string Name;
        public readonly ProfilerCategory Category;

        /// <summary>Unit after <see cref="UnitDivisor"/> is applied, e.g. <c>ms</c> or <c>count</c>.</summary>
        public readonly string Unit;

        /// <summary>Raw value is divided by this before it is reported.</summary>
        public readonly double UnitDivisor;

        public PlayTestCounterSpec(
            string key,
            ProfilerCategory category,
            string name,
            string unit,
            double unitDivisor = 1d)
        {
            Key = key;
            Name = name;
            Category = category;
            Unit = unit;
            UnitDivisor = unitDivisor <= 0d ? 1d : unitDivisor;
        }
    }

    /// <summary>Candidate counter table for the play-test sampler.</summary>
    internal static class PlayTestCounters
    {
        /// <summary>
        ///     CPU thread time counters arrive in nanoseconds. Divided by 1e6 so the artifact reads in ms,
        ///     which is the unit the rest of the loop's numbers (stage ms, frame ms) are already in.
        /// </summary>
        private const double NanosecondsToMilliseconds = 1e6d;

        private const double BytesToMegabytes = 1024d * 1024d;

        public static readonly PlayTestCounterSpec[] All =
        {
            // --- CPU. This is the primary in-window metric: the frame delta is pacing-capped, this is not.
            new("mainThreadMs", ProfilerCategory.Internal, "Main Thread", "ms", NanosecondsToMilliseconds),
            new("renderThreadMs", ProfilerCategory.Internal, "Render Thread", "ms", NanosecondsToMilliseconds),

            // --- GC churn. A non-zero p95 here is the signal that a per-frame allocation exists.
            new("gcAllocInFrameBytes", ProfilerCategory.Memory, "GC Allocated In Frame", "bytes"),
            new("gcAllocInFrameMB", ProfilerCategory.Memory, "GC Allocated In Frame", "MB", BytesToMegabytes),

            // --- Content cost. Proven names in this project.
            new("drawCalls", ProfilerCategory.Render, "Draw Calls Count", "count"),
            new("batches", ProfilerCategory.Render, "Batches Count", "count"),
            new("setPassCalls", ProfilerCategory.Render, "SetPass Calls Count", "count"),
            new("triangles", ProfilerCategory.Render, "Triangles Count", "count"),
            new("vertices", ProfilerCategory.Render, "Vertices Count", "count"),

            // --- Footprint, to catch a load that trades time for memory.
            new("totalUsedMemoryMB", ProfilerCategory.Memory, "Total Used Memory", "MB", BytesToMegabytes),
            new("gcReservedMemoryMB", ProfilerCategory.Memory, "GC Reserved Memory", "MB", BytesToMegabytes),

            // --- Named ProfilerMarkers declared in the game code, for per-subsystem attribution.
            //
            // BEST EFFORT, AND THE `available` FLAG IS THE POINT. A marker that does not run during the settle
            // window produces no sample, so its recorder stays invalid and the report says `available=NO`. That
            // is the honest answer, and it is why the load-phase scopes are NOT in this table: the WorldSession
            // scopes run ONCE during the load, but the settle window covers the seconds AFTER the load, so a
            // recorder for them would report zero and look like a fast subsystem. Those are measured from the
            // console instead - see PlayTestCapture's [PerfTrace] scope folding.
            new("markerChunkLoaderStreaming", ProfilerCategory.Scripts,
                "Zombera.ChunkLoader.UpdateStreaming", "ms", NanosecondsToMilliseconds),
            new("markerPaintLoop", ProfilerCategory.Scripts,
                "WorldSurfacePainter.PaintLoop", "ms", NanosecondsToMilliseconds),
            new("markerUpscale", ProfilerCategory.Scripts,
                "WorldSurfacePainter.Upscale", "ms", NanosecondsToMilliseconds),
            new("markerSoften", ProfilerCategory.Scripts,
                "WorldSurfacePainter.Soften", "ms", NanosecondsToMilliseconds),
            new("markerSetAlphamaps", ProfilerCategory.Scripts,
                "WorldSurfacePainter.SetAlphamaps", "ms", NanosecondsToMilliseconds)
        };

        /// <summary>How many counters the sampler expects to have reportable values for.</summary>
        public static int Count => All.Length;
    }
}
#endif
