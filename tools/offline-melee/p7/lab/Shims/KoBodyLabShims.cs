// Lab seams for the KO-body provider: a fixed nearby list standing in for UnitManager's spatial grid,
// a no-op provider registry, and a pending-walk recorder. Only what the provider and its tests call.
using System.Collections.Generic;
using UnityEngine;
using Zombera.Characters;

namespace Zombera.Systems
{
    /// <summary>Fixed-list stand-in for LIVE UnitManager's FindNearbyUnits query.</summary>
    public sealed class UnitManager : MonoBehaviour
    {
        public static readonly List<Unit> Units = new();

        public static UnitManager Instance { get; private set; }

        public static bool HasInstance => Instance != null;

        public static void Install()
        {
            Instance = new UnitManager();
        }

        public static void Reset()
        {
            Instance = null;
            Units.Clear();
        }

        public List<Unit> FindNearbyUnits(Vector3 worldPosition, float radius, List<Unit> result = null)
        {
            var units = result ?? new List<Unit>();
            units.Clear();
            var radiusSqr = radius * radius;
            for (var i = 0; i < Units.Count; i++)
            {
                var unit = Units[i];
                if (unit == null) continue;
                if ((unit.transform.position - worldPosition).sqrMagnitude > radiusSqr) continue;
                units.Add(unit);
            }

            return units;
        }
    }
}

namespace Zombera.Interaction
{
    /// <summary>Registration counter; the real registry's ordering is covered by its own owner.</summary>
    public static class InteractionTargetRegistry
    {
        public static readonly List<IInteractionTargetProvider> Registered = new();

        public static void Register(IInteractionTargetProvider provider)
        {
            if (provider != null && !Registered.Contains(provider)) Registered.Add(provider);
        }

        public static void Unregister(IInteractionTargetProvider provider)
        {
            Registered.Remove(provider);
        }

        public static void Reset() => Registered.Clear();
    }

    /// <summary>Records a walk-to start so the provider's out-of-reach branch is observable offline.</summary>
    public static class InteractionPending
    {
        public static int BeginCalls { get; private set; }
        public static bool BeginResult { get; set; }

        public static bool Begin(in InteractionCandidate candidate, in InteractionQuery query)
        {
            BeginCalls++;
            return BeginResult;
        }

        public static void Reset()
        {
            BeginCalls = 0;
            BeginResult = false;
        }
    }
}
