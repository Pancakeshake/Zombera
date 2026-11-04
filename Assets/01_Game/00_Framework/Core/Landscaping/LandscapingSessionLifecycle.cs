// Unity-free session decision for the code-created LandscapingRuntime host.
// The bootstrap maps GameManager.CurrentState onto LandscapingSessionPhase and applies the
// returned action; keeping the rule here makes the create/destroy/idempotence contract testable
// without a scene, a GameManager, or a play session.
namespace Zombera.Landscaping
{
    /// <summary>The GameManager states that matter to the runtime host, mirrored without a Unity dependency.</summary>
    public enum LandscapingSessionPhase
    {
        None = 0,
        MainMenu = 1,
        LoadingWorld = 2,
        Playing = 3,
        Paused = 4
    }

    public enum LandscapingSessionAction
    {
        None = 0,
        Create = 1,
        Destroy = 2
    }

    public static class LandscapingSessionLifecycle
    {
        /// <summary>LoadingWorld, Playing and Paused are the states in which a world session exists.</summary>
        public static bool IsWorldSessionPhase(LandscapingSessionPhase phase) =>
            phase == LandscapingSessionPhase.LoadingWorld ||
            phase == LandscapingSessionPhase.Playing ||
            phase == LandscapingSessionPhase.Paused;

        /// <summary>
        ///     One decision per state transition. A world-session state creates exactly once (an existing
        ///     host is left alone, which is what makes a duplicated hook idempotent); every other state
        ///     destroys a host that is present, so a second session can never inherit saved deltas.
        /// </summary>
        public static LandscapingSessionAction Decide(LandscapingSessionPhase phase, bool runtimeExists)
        {
            if (IsWorldSessionPhase(phase))
            {
                return runtimeExists ? LandscapingSessionAction.None : LandscapingSessionAction.Create;
            }

            return runtimeExists ? LandscapingSessionAction.Destroy : LandscapingSessionAction.None;
        }
    }
}
