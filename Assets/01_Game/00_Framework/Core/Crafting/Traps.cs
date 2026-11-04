// C6 traps: the four crafted defIds, their pure behaviour table, the throttled noise payload and the
// additive deployed-trap save state. No prefab and no engine types: the runtime component builds itself.
using System;
using System.Collections.Generic;

namespace Zombera.Crafting
{
    public enum TrapKind
    {
        TincanAlarm,
        Firecracker,
        BottleNoisemaker,
        Spike
    }

    public struct TrapDefinition
    {
        public string DefId;
        public TrapKind Kind;
        public bool OneShot;
        public bool UsesTrigger;
        public bool UsesFuse;
    }

    /// <summary>The shipped trap ids (PLAN.md §7/§12). No recipe is added here.</summary>
    public static class TrapCatalog
    {
        public const string TincanAlarm = "trap_tincan_alarm";
        public const string Firecracker = "trap_firecracker";
        public const string BottleNoisemaker = "trap_bottle_noisemaker";
        public const string Spike = "trap_spike";
        public const string TrapNoiseTypeName = "Trap";

        public static bool TryGet(string defId, out TrapDefinition definition)
        {
            switch (defId)
            {
                case TincanAlarm:
                    definition = Define(TincanAlarm, TrapKind.TincanAlarm, true, true, false);
                    return true;
                case Firecracker:
                    definition = Define(Firecracker, TrapKind.Firecracker, true, false, true);
                    return true;
                case BottleNoisemaker:
                    definition = Define(BottleNoisemaker, TrapKind.BottleNoisemaker, true, true, false);
                    return true;
                case Spike:
                    definition = Define(Spike, TrapKind.Spike, false, true, false);
                    return true;
                default:
                    definition = default;
                    return false;
            }
        }

        public static bool IsTrap(string defId)
        {
            TrapDefinition ignored;
            return TryGet(defId, out ignored);
        }

        private static TrapDefinition Define(
            string defId,
            TrapKind kind,
            bool oneShot,
            bool usesTrigger,
            bool usesFuse)
        {
            return new TrapDefinition
            {
                DefId = defId,
                Kind = kind,
                OneShot = oneShot,
                UsesTrigger = usesTrigger,
                UsesFuse = usesFuse
            };
        }
    }

    /// <summary>
    ///     Implementation defaults for the component's serialized tuning. PLAN gives the behaviour, not
    ///     numbers, so these live on the component and can be tuned per component without a catalog edit.
    /// </summary>
    public static class TrapTuning
    {
        public const float TincanNoiseRadius = 18f;
        public const float FirecrackerNoiseRadius = 24f;
        public const float BottleNoiseRadius = 10f;
        public const float SpikeNoiseRadius = 6f;
        public const float FirecrackerFuseSeconds = 3f;
        public const float SpikeDamage = 10f;
        public const float SpikeSlowSeconds = 4f;
        public const float SpikeRetriggerSeconds = 1f;
        public const float ArmDelaySeconds = 0.75f;
        public const float NoiseThrottleSeconds = 1f;

        public static float NoiseRadiusFor(TrapKind kind)
        {
            switch (kind)
            {
                case TrapKind.Firecracker: return FirecrackerNoiseRadius;
                case TrapKind.BottleNoisemaker: return BottleNoiseRadius;
                case TrapKind.Spike: return SpikeNoiseRadius;
                default: return TincanNoiseRadius;
            }
        }
    }

    /// <summary>Engine-free mirror of the NoiseEvent the component publishes.</summary>
    public struct TrapNoisePlan
    {
        public float X;
        public float Y;
        public float Z;
        public float Radius;
        public string NoiseTypeName;
        public string TrapId;
    }

    public static class TrapNoiseRules
    {
        public static bool CanPublish(float now, float lastPublishAt)
        {
            if (float.IsNegativeInfinity(lastPublishAt))
            {
                return true;
            }

            return now - lastPublishAt >= TrapTuning.NoiseThrottleSeconds;
        }

        public static TrapNoisePlan PlanFor(in TrapDefinition definition, string trapId, float x, float y, float z)
        {
            return new TrapNoisePlan
            {
                X = x,
                Y = y,
                Z = z,
                Radius = TrapTuning.NoiseRadiusFor(definition.Kind),
                NoiseTypeName = TrapCatalog.TrapNoiseTypeName,
                TrapId = trapId ?? string.Empty
            };
        }
    }

    /// <summary>One deployed trap as saved. Field names are the save shape; append only.</summary>
    [Serializable]
    public sealed class DeployedTrapState
    {
        public string trapId = string.Empty;
        public string defId = string.Empty;
        public float x;
        public float y;
        public float z;
        public float yaw;
    }

    /// <summary>Additive save block for deployed traps, stored inside <c>CraftingWorldState</c>.</summary>
    [Serializable]
    public sealed class TrapFieldState
    {
        public List<DeployedTrapState> traps = new List<DeployedTrapState>();
        public long nextTrapId = 1L;
    }

    /// <summary>Deployed traps in save order. A consumed one-shot is removed, so it stays gone.</summary>
    public sealed class TrapField
    {
        private readonly List<DeployedTrapState> _traps = new List<DeployedTrapState>();
        private long _nextTrapId = 1L;

        public int Count
        {
            get { return _traps.Count; }
        }

        public DeployedTrapState Add(string defId, float x, float y, float z, float yaw)
        {
            var state = new DeployedTrapState
            {
                trapId = "trap:" + _nextTrapId.ToString(System.Globalization.CultureInfo.InvariantCulture),
                defId = defId ?? string.Empty,
                x = x,
                y = y,
                z = z,
                yaw = yaw
            };
            _nextTrapId++;
            _traps.Add(state);
            return state;
        }

        public bool Remove(string trapId)
        {
            if (string.IsNullOrEmpty(trapId))
            {
                return false;
            }

            for (var i = 0; i < _traps.Count; i++)
            {
                if (!string.Equals(_traps[i].trapId, trapId, StringComparison.Ordinal))
                {
                    continue;
                }

                _traps.RemoveAt(i);
                return true;
            }

            return false;
        }

        public bool Contains(string trapId)
        {
            for (var i = 0; i < _traps.Count; i++)
            {
                if (string.Equals(_traps[i].trapId, trapId, StringComparison.Ordinal))
                {
                    return true;
                }
            }

            return false;
        }

        public int CopyTo(List<DeployedTrapState> into)
        {
            if (into == null)
            {
                return 0;
            }

            into.Clear();
            for (var i = 0; i < _traps.Count; i++)
            {
                into.Add(_traps[i]);
            }

            return into.Count;
        }

        public TrapFieldState Capture()
        {
            var state = new TrapFieldState { nextTrapId = _nextTrapId };
            for (var i = 0; i < _traps.Count; i++)
            {
                state.traps.Add(Copy(_traps[i]));
            }

            return state;
        }

        public void Load(TrapFieldState state)
        {
            _traps.Clear();
            _nextTrapId = 1L;
            if (state == null || state.traps == null)
            {
                return;
            }

            for (var i = 0; i < state.traps.Count; i++)
            {
                var saved = state.traps[i];
                if (saved == null || string.IsNullOrEmpty(saved.trapId) || string.IsNullOrEmpty(saved.defId))
                {
                    continue;
                }

                var trap = Copy(saved);
                _traps.Add(trap);
                var numeric = ParseId(trap.trapId);
                if (numeric >= _nextTrapId)
                {
                    _nextTrapId = numeric + 1L;
                }
            }

            if (state.nextTrapId > _nextTrapId)
            {
                _nextTrapId = state.nextTrapId;
            }
        }

        private static long ParseId(string trapId)
        {
            var separator = trapId.LastIndexOf(':');
            long value;
            return separator >= 0 && long.TryParse(
                trapId.Substring(separator + 1),
                System.Globalization.NumberStyles.Integer,
                System.Globalization.CultureInfo.InvariantCulture,
                out value)
                ? value
                : 0L;
        }

        private static DeployedTrapState Copy(DeployedTrapState source)
        {
            return new DeployedTrapState
            {
                trapId = source.trapId,
                defId = source.defId,
                x = source.x,
                y = source.y,
                z = source.z,
                yaw = source.yaw
            };
        }
    }
}
