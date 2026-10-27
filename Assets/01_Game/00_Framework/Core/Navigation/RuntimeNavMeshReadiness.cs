using System;

namespace Zombera.Core
{
    /// <summary>
    ///     Session-wide runtime NavMesh readiness, published by the streaming tile service.
    /// </summary>
    /// <remarks>
    ///     IT LIVES IN CORE BECAUSE GAMEPLAY CANNOT REFERENCE WORLD. Agents live in <c>Zombera.Gameplay</c>,
    ///     the tile service in <c>Zombera.World</c>, and World already references Gameplay - so the flag is
    ///     owned here and <c>StreamingNavMeshTileService</c> forwards it under its own name for world-side
    ///     callers.
    /// </remarks>
    public static class RuntimeNavMeshReadiness
    {
        /// <summary>True once the session's bootstrap burst has preloaded the cached tile NavMeshes.</summary>
        public static bool Ready { get; private set; }

        /// <summary>Raised once per session, after <see cref="Ready" /> flips to true.</summary>
        public static event Action ReadyChanged;

        public static void MarkReady()
        {
            if (Ready) return;

            Ready = true;
            ReadyChanged?.Invoke();
        }

        public static void Reset()
        {
            Ready = false;
        }
    }
}
