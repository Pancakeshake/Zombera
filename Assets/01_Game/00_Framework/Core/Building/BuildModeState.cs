using System;

namespace Zombera.BuildingSystem
{
    /// <summary>
    ///     Build-mode gate (PLAN §11 row B3). The real state was a B-1b stub answering "not active"; B3
    ///     replaces it with a flag whose ONLY writer is <c>PlayerPlacementHost</c>, so the input, HUD and
    ///     world-suppression paths that already key off this type need no second source of truth.
    /// </summary>
    public static class BuildModeState
    {
        /// <summary>True while the placement host has the ghost open.</summary>
        public static bool IsActive { get; private set; }

        /// <summary>
        ///     Raised on a real transition. The host also publishes <c>BuildModeChangedEvent</c> on the
        ///     bus for cursor/HUD consumers; this event exists for plain C# subscribers.
        /// </summary>
        public static event Action<bool> Changed;

        /// <summary>
        ///     The one writer. Called by <c>PlayerPlacementHost</c> on enter and on exit/disable; a second
        ///     caller would make "is build mode open" answer two different questions.
        /// </summary>
        public static void SetActive(bool active)
        {
            if (IsActive == active)
            {
                return;
            }

            IsActive = active;
            Changed?.Invoke(active);
        }
    }
}
