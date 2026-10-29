// IPopulationOwnershipSource.cs
// Scope: the runtime seam between the population host and the house layer's ownership model. The staged adapter
// (tools/offline/population-apply/Runtime/HouseOwnershipPopulationBridge.cs) installs the implementation; this
// file only describes it, so the worktree's Assets/ never names a house-layer type.
//
// Without a registered source nobody owns anything: every HouseRecord keeps OwnedByPlayer = false and no
// ownership callback is ever raised.

using System;
using UnityEngine;

namespace Zombera.World.Population
{
    /// <summary>House ownership as the population host needs it: seed-time query plus late-change callback.</summary>
    public interface IPopulationOwnershipSource
    {
        /// <summary>
        ///     True when the house with this population-layer id (for example <c>house-13</c>) belongs to the
        ///     player or a faction. Called once per house when the city is seeded, never per frame.
        /// </summary>
        bool IsOwned(string houseRecordId);

        /// <summary>
        ///     Raised when ownership changes after seeding. The bool is the new "owned" state (owner != None).
        ///     The host queues these and applies them on the next zone-driver step.
        /// </summary>
        event Action<string, bool> OwnershipChanged;
    }

    /// <summary>Registration point for the staged ownership bridge. Empty in a worktree without the house layer.</summary>
    public static class PopulationOwnershipSources
    {
        public static IPopulationOwnershipSource Current { get; private set; }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetForDomainReload()
        {
            Clear();
        }

        /// <summary>Installs a source, disposing whatever it replaces. Idempotent for the same instance.</summary>
        public static void Register(IPopulationOwnershipSource source)
        {
            if (ReferenceEquals(Current, source)) return;
            Clear();
            Current = source;
        }

        /// <summary>Unsubscribes and drops the current source.</summary>
        public static void Clear()
        {
            var disposable = Current as IDisposable;
            if (disposable != null) disposable.Dispose();
            Current = null;
        }
    }
}
