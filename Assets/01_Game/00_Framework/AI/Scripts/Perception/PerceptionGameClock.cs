// PerceptionGameClock — the ONE clock every perception timer reads. Advanced with Time.deltaTime once per frame
// by the host, so it freezes with the simulation (Time.timeScale == 0) instead of running behind the pause menu.
// Plain C# on purpose: no UnityEngine types, so the rule is testable without an editor.
namespace Zombera.AI.Perception
{
    /// <summary>
    ///     A monotonic scaled-game-time accumulator. <see cref="Advance" /> ignores a zero delta (a paused frame),
    ///     so <see cref="Now" /> cannot move while the game clock stands still.
    /// </summary>
    public sealed class PerceptionGameClock
    {
        /// <summary>Scaled game seconds accumulated since the last <see cref="Reset" />.</summary>
        public float Now { get; private set; }

        /// <summary>Adds one frame's scaled delta. Zero, negative and NaN deltas leave the clock untouched.</summary>
        public void Advance(float scaledDelta)
        {
            if (!(scaledDelta > 0f)) return;

            Now += scaledDelta;
        }

        /// <summary>Starts a new session: the clock returns to zero, never backwards (unpaused time never rewinds).</summary>
        public void Reset()
        {
            Now = 0f;
        }
    }
}
