using Zombera.Systems;

namespace Zombera.Vfx.Bridges
{
    /// <summary>
    ///     Maps a squad command onto the one-shot marker key it plays. Only Move and Attack have authored markers;
    ///     every other command is silent rather than reusing a misleading cue.
    /// </summary>
    public static class VfxOrderMarkerRule
    {
        public const string MoveKeyId = "rts.order.move";
        public const string AttackKeyId = "rts.order.attack";

        /// <summary>The key id for a command, or null when the command has no marker.</summary>
        public static string KeyFor(SquadCommandType command)
        {
            switch (command)
            {
                case SquadCommandType.Move:
                    return MoveKeyId;
                case SquadCommandType.Attack:
                    return AttackKeyId;
                default:
                    return null;
            }
        }
    }

    /// <summary>
    ///     World-entry gate for the bridge's director creation: only the false-to-true gameplay transition may
    ///     initialize VFX, so the menu never does.
    /// </summary>
    public static class VfxBridgeWorldGate
    {
        public static bool ShouldEnsureDirector(bool wasActive, bool isActive)
        {
            return isActive && !wasActive;
        }
    }
}
