// ReplayResult.cs
// The outcome of one WorldBuildStageReplay.Run.
//
// WHY THIS TYPE EXISTS: Run used to return a bare string and signal failure with a "replay FAILED at ..." prefix.
// Every caller then had to remember to look for that prefix, and one did not - so a build that failed its own
// carve gate was handed to EditorJobQueue as Success, and the job status file read ok=True while the console said
// "Stage CarveWaterFeatures failed". A string that means two different things is the defect; this makes the
// failure a field, so a caller reports it correctly by default and has to go out of its way to ignore it.
//
// It is NOT split into "gate failed" vs "could not run": both mean the section did not produce a world, both must
// reach the queue as ok=false, and the message already says which happened. A third state would be a distinction
// only the reader of the message cares about.

namespace Zombera.World.CityPipeline.WorldBuilder
{
    /// <summary>The outcome of a pipeline section run.</summary>
    public readonly struct ReplayResult
    {
        private ReplayResult(bool ok, string message)
        {
            Ok = ok;
            Message = message;
        }

        /// <summary>
        ///     False whenever the section did not complete: a stage failed its gate, the replay was refused, or the
        ///     context was unusable. A queued job must report this as its own failure.
        /// </summary>
        public bool Ok { get; }

        /// <summary>
        ///     The run line - stage range, timings and checksum on success; the failing gate on failure. This is the
        ///     text the live editor window shows, so a failure reads the same wherever it is seen.
        /// </summary>
        public string Message { get; }

        public static ReplayResult Succeeded(string message) => new(true, message);

        public static ReplayResult Failed(string message) => new(false, message);

        public override string ToString() => Message;
    }
}
