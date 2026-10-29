namespace Zombera.UI.Menus
{
    /// <summary>What the new-game intro should do on the current frame.</summary>
    public enum NewGameIntroStep
    {
        Continue,
        Finished,
        Skipped,
        TimedOut,
        Stalled
    }

    /// <summary>
    ///     Pure timing rules for the skippable new-game intro. Deliberately has no UnityEngine reference so the
    ///     rules can be tested offline; a broken or missing video must never block New Game.
    /// </summary>
    public static class NewGameIntroTiming
    {
        /// <summary>Ignore skip input this long, so the click that confirmed character creation cannot skip.</summary>
        public const float SkipGraceSeconds = 0.35f;

        /// <summary>A video whose decoded frame has not advanced for this long is treated as frozen.</summary>
        public const float StallSeconds = 2f;

        /// <summary>A video that has shown no first frame by now is treated as broken.</summary>
        public const float FirstFrameTimeoutSeconds = 5f;

        /// <summary>Slack past the clip's own length for the finish callback to arrive.</summary>
        public const float EndSlackSeconds = 5f;

        /// <summary>
        ///     Evaluates one frame of the intro. Completion wins over a skip, a skip wins over a stall, and a stall
        ///     wins over both timeouts.
        /// </summary>
        public static NewGameIntroStep Evaluate(
            float elapsed,
            bool firstFrameSeen,
            bool clipFinished,
            bool skipPressed,
            float clipLength,
            float secondsSinceFrameAdvanced)
        {
            if (clipFinished) return NewGameIntroStep.Finished;
            if (skipPressed && elapsed >= SkipGraceSeconds) return NewGameIntroStep.Skipped;
            if (firstFrameSeen && secondsSinceFrameAdvanced >= StallSeconds) return NewGameIntroStep.Stalled;
            if (!firstFrameSeen && elapsed >= FirstFrameTimeoutSeconds) return NewGameIntroStep.TimedOut;
            if (elapsed >= clipLength + EndSlackSeconds) return NewGameIntroStep.TimedOut;

            return NewGameIntroStep.Continue;
        }
    }
}
