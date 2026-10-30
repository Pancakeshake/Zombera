// StructureWorldGate.cs
// Scope: the single GameState check for the building streaming/NavMesh hosts (AGENTS.md §3).
//
// WHY A HELPER. The rules are identical in three places (tile spawn, provider registration, rebake retry)
// and a duplicated "state == Playing" test is how a MainMenu path ends up building NavMesh. Scenes without
// a GameManager are dev/prototype scenes and stay allowed, matching WorldSessionGate.

using Zombera.Core;

namespace Zombera.World.Building.Streaming
{
    internal static class StructureWorldGate
    {
        /// <summary>True in LoadingWorld / Playing / Paused, and in a scene with no GameManager.</summary>
        public static bool IsAllowed
        {
            get
            {
                if (!GameManager.HasInstance) return true;

                var state = GameManager.Instance.CurrentState;
                return state is GameState.LoadingWorld or GameState.Playing or GameState.Paused;
            }
        }

        /// <summary>True only while the player can actually see and act on the world.</summary>
        public static bool IsPlayingOrPaused
        {
            get
            {
                if (!GameManager.HasInstance) return true;

                var state = GameManager.Instance.CurrentState;
                return state is GameState.Playing or GameState.Paused;
            }
        }
    }
}
