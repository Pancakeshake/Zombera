// C6 prop salvage: durable (houseKey, propIndex) state plus the slow, loud work session the interaction
// provider runs. Pure: the runtime supplies game minutes and the two random draws.
using System;
using System.Collections.Generic;
using Zombera.Core;

namespace Zombera.Crafting
{
    /// <summary>One salvaged house prop. Field names are the save shape; append only.</summary>
    [Serializable]
    public sealed class SalvagedPropState
    {
        public string houseKey = string.Empty;
        public int propIndex;
    }

    /// <summary>Additive save block for prop salvage, stored inside <c>CraftingWorldState</c>.</summary>
    [Serializable]
    public sealed class PropSalvageState
    {
        public List<SalvagedPropState> props = new List<SalvagedPropState>();
    }

    /// <summary>Set of salvaged props keyed on the stable house key plus the baked prop index.</summary>
    public sealed class PropSalvageLedger
    {
        private readonly HashSet<string> _keys = new HashSet<string>(StringComparer.Ordinal);
        private readonly List<SalvagedPropState> _entries = new List<SalvagedPropState>();

        public int Count
        {
            get { return _entries.Count; }
        }

        public static string KeyFor(string houseKey, int propIndex)
        {
            return (houseKey ?? string.Empty) + "::" +
                   propIndex.ToString(System.Globalization.CultureInfo.InvariantCulture);
        }

        public bool IsSalvaged(string houseKey, int propIndex)
        {
            return _keys.Contains(KeyFor(houseKey, propIndex));
        }

        /// <summary>True the first time a prop is marked; false for a repeat.</summary>
        public bool Mark(string houseKey, int propIndex)
        {
            if (!_keys.Add(KeyFor(houseKey, propIndex)))
            {
                return false;
            }

            _entries.Add(new SalvagedPropState
            {
                houseKey = houseKey ?? string.Empty,
                propIndex = propIndex
            });
            return true;
        }

        public PropSalvageState Capture()
        {
            var state = new PropSalvageState();
            for (var i = 0; i < _entries.Count; i++)
            {
                state.props.Add(new SalvagedPropState
                {
                    houseKey = _entries[i].houseKey,
                    propIndex = _entries[i].propIndex
                });
            }

            return state;
        }

        public void Load(PropSalvageState state)
        {
            _keys.Clear();
            _entries.Clear();
            if (state == null || state.props == null)
            {
                return;
            }

            for (var i = 0; i < state.props.Count; i++)
            {
                var entry = state.props[i];
                if (entry == null || string.IsNullOrEmpty(entry.houseKey))
                {
                    continue;
                }

                if (_keys.Add(KeyFor(entry.houseKey, entry.propIndex)))
                {
                    _entries.Add(new SalvagedPropState
                    {
                        houseKey = entry.houseKey,
                        propIndex = entry.propIndex
                    });
                }
            }
        }
    }

    /// <summary>
    ///     One prop-salvage work session. <see cref="Tick"/> consumes game minutes and reports when a
    ///     noise pulse is due; the caller owns the publish, so the source is always the prop's object.
    /// </summary>
    public sealed class PropSalvageSession
    {
        public string HouseKey = string.Empty;
        public int PropIndex;
        public float WorkMinutes;
        public float NoiseRadius;
        public float ProgressMinutes;
        public float LastNoiseAt;

        public bool IsComplete
        {
            get { return ProgressMinutes >= WorkMinutes; }
        }

        public float Progress01
        {
            get { return WorkMinutes <= 0f ? 1f : CraftRules.Clamp(ProgressMinutes / WorkMinutes, 0f, 1f); }
        }

        public static PropSalvageSession Begin(
            string houseKey,
            int propIndex,
            float workMinutes,
            float noiseRadius)
        {
            return new PropSalvageSession
            {
                HouseKey = houseKey ?? string.Empty,
                PropIndex = propIndex,
                WorkMinutes = workMinutes <= 0f ? 0.001f : workMinutes,
                NoiseRadius = noiseRadius,
                LastNoiseAt = float.NegativeInfinity
            };
        }

        /// <summary>Rolls the D5 20-90 game-minute work and the 12-25 m noise band via the shared random.</summary>
        public static PropSalvageSession Begin(string houseKey, int propIndex, IRandomSource random)
        {
            return Begin(
                houseKey,
                propIndex,
                SalvageRules.RollPropWorkMinutes(random),
                SalvageRules.RollPropNoiseRadius(random));
        }

        /// <summary>Advances by <paramref name="dtWork"/> game minutes. Returns true when the job is done.</summary>
        public bool Tick(float dtWork, float now, out bool publishNoise)
        {
            publishNoise = false;
            if (dtWork > 0f)
            {
                ProgressMinutes += dtWork;
            }

            if (TrapNoiseRules.CanPublish(now, LastNoiseAt))
            {
                LastNoiseAt = now;
                publishNoise = true;
            }

            return IsComplete;
        }
    }

    /// <summary>Resolver priorities: loot (container) stays the separate priority-200 provider.</summary>
    public static class CraftingInteractionPriorities
    {
        public const int PropSalvage = 150;

        /// <summary>Mirrors <c>ContainerInteractionProvider.ContainerPriority</c>; the lab asserts the order.</summary>
        public const int ContainerLoot = 200;
    }

    public static class PropSalvageRules
    {
        public const string KindName = "prop_salvage";
        public const int MaxConcurrentSessions = 1;

        public static bool HasRequiredTool(IToolProvider tools)
        {
            if (tools == null)
            {
                return false;
            }

            return tools.HighestToolTier(SalvageRules.PropToolTagPrimary) >= 0 ||
                   tools.HighestToolTier(SalvageRules.PropToolTagAlternative) >= 0;
        }
    }
}
