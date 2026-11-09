// Immutable whole-grid result: networks, every accepted load, dead poles, duplicate ids and lookup helpers.
namespace Zombera.Power
{
    using System;
    using System.Collections.Generic;

    public sealed class PowerGridState
    {
        private readonly Dictionary<string, PowerLoadResult> _loadsById;

        internal PowerGridState(
            IReadOnlyList<PowerNetwork> networks,
            IReadOnlyList<PowerLoadResult> loads,
            IReadOnlyList<string> deadPoleIds,
            IReadOnlyList<string> rejectedIds,
            bool anyOverload)
        {
            Networks = CopyNetworks(networks);
            Loads = CopyLoads(loads);
            DeadPoleIds = CopyIds(deadPoleIds);
            RejectedIds = CopyIds(rejectedIds);
            AnyOverload = anyOverload;
            _loadsById = new Dictionary<string, PowerLoadResult>(StringComparer.Ordinal);

            for (int i = 0; i < Loads.Count; i++)
            {
                _loadsById[Loads[i].Id] = Loads[i];
            }
        }

        public IReadOnlyList<PowerNetwork> Networks { get; }

        public IReadOnlyList<PowerLoadResult> Loads { get; }

        public IReadOnlyList<string> DeadPoleIds { get; }

        public IReadOnlyList<string> RejectedIds { get; }

        public bool AnyOverload { get; }

        public bool TryGetLoad(string id, out PowerLoadResult result)
        {
            if (id == null)
            {
                result = null;
                return false;
            }

            return _loadsById.TryGetValue(id, out result);
        }

        public bool HasPower(string id)
        {
            PowerLoadResult load;
            if (!TryGetLoad(id, out load))
            {
                return false;
            }

            return load.State == PowerLoadState.Powered;
        }

        private static IReadOnlyList<PowerNetwork> CopyNetworks(IReadOnlyList<PowerNetwork> networks)
        {
            if (networks == null || networks.Count == 0)
            {
                return new PowerNetwork[0];
            }

            var copy = new PowerNetwork[networks.Count];
            for (int i = 0; i < networks.Count; i++)
            {
                copy[i] = networks[i];
            }

            return copy;
        }

        private static IReadOnlyList<PowerLoadResult> CopyLoads(IReadOnlyList<PowerLoadResult> loads)
        {
            if (loads == null || loads.Count == 0)
            {
                return new PowerLoadResult[0];
            }

            var copy = new PowerLoadResult[loads.Count];
            for (int i = 0; i < loads.Count; i++)
            {
                copy[i] = loads[i];
            }

            return copy;
        }

        private static IReadOnlyList<string> CopyIds(IReadOnlyList<string> ids)
        {
            if (ids == null || ids.Count == 0)
            {
                return new string[0];
            }

            var copy = new string[ids.Count];
            for (int i = 0; i < ids.Count; i++)
            {
                copy[i] = ids[i] ?? string.Empty;
            }

            return copy;
        }
    }
}
