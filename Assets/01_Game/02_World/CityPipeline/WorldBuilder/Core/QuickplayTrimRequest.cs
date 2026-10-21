namespace Zombera.World.CityPipeline.WorldBuilder
{
    /// <summary>
    ///     A pending request to run the Quickplay trim on the next world build.
    ///
    ///     WHY THIS IS NOT A ONE-SHOT READ, WHICH IS WHAT IT LOOKED LIKE IT SHOULD BE.
    ///     CityPipelineRunnerWindow.TryRunPipelineStageRangeSynchronously calls BuildEditorContext() TWICE -
    ///     once as a throwaway (`_ = BuildEditorContext();`) and once for the run that actually executes.
    ///     A request consumed on read is therefore eaten by the call whose context is discarded, and the
    ///     real run sees false. Measured: the trim stage reported ok in 4 ms and the world came back
    ///     byte-identical - 473 city areas, 144 terrains, 177,233 renderers, all unchanged.
    ///
    ///     So the request is a STICKY pending flag that the TRIM STAGE ITSELF clears once it has run. It is
    ///     cleared only after the trim actually executes, which means a build that fails or is cancelled
    ///     before reaching the stage leaves it pending - the right way round, because the alternative is a
    ///     request silently swallowed by a run that never trimmed anything.
    ///
    ///     It lives in the runtime assembly, not in the editor window, because the STAGE has to be able to
    ///     clear it and the runtime assembly cannot reference editor-assembly types.
    /// </summary>
    public static class QuickplayTrimRequest
    {
        /// <summary>True when a trim has been asked for and not yet performed.</summary>
        public static bool IsPending { get; private set; }

        /// <summary>Asks the next world build that reaches the trim stage to trim.</summary>
        public static void Request() => IsPending = true;

        /// <summary>Called by the trim stage once the trim has run.</summary>
        public static void Clear() => IsPending = false;
    }
}
