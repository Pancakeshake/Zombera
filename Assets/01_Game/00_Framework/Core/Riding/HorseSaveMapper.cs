// Scope: state <-> save row conversion with number clamping, plus a replace-all load that cannot duplicate.
using System;
using System.Collections.Generic;
using Zombera.Core;

namespace Zombera.Riding
{
    /// <summary>
    ///     Pure half of horse persistence: <see cref="ToRow" /> and <see cref="FromRow" /> sanitise every
    ///     field, and <see cref="Apply" /> replaces the save-managed set rather than appending to it.
    /// </summary>
    public static class HorseSaveMapper
    {
        /// <summary>Kind written for the one placeholder horse. Unknown kinds are preserved for forward compatibility.</summary>
        public const string DefaultKind = "horse";

        /// <summary>Serialized upper bound for the default horse pool; live horses clamp to their own tuning.</summary>
        public const float MaxStamina = 100f;

        private const float FullTurnDegrees = 360f;

        /// <summary>Builds a sanitised row. Non-finite numbers become zero, negative health/stamina clamp at zero.</summary>
        public static HorseSaveData ToRow(in HorseSaveState state)
        {
            return new HorseSaveData
            {
                id = state.Id ?? string.Empty,
                x = Finite(state.X),
                y = Finite(state.Y),
                z = Finite(state.Z),
                yaw = NormalizeYaw(Finite(state.Yaw)),
                health = NonNegative(Finite(state.Health)),
                stamina = ClampStamina(Finite(state.Stamina)),
                owned = state.Owned,
                kind = NormalizeKind(state.Kind)
            };
        }

        /// <summary>Reads one row defensively; a null row reads as an empty state.</summary>
        public static HorseSaveState FromRow(HorseSaveData row)
        {
            if (row == null) return default;

            return new HorseSaveState(
                row.id,
                Finite(row.x),
                Finite(row.y),
                Finite(row.z),
                NormalizeYaw(Finite(row.yaw)),
                NonNegative(Finite(row.health)),
                ClampStamina(Finite(row.stamina)),
                row.owned,
                NormalizeKind(row.kind));
        }

        /// <summary>
        ///     Replaces the registry's save-managed horses with the rows. Rows are de-duplicated by id and
        ///     reloading the same snapshot twice leaves exactly one horse per row.
        /// </summary>
        public static void Apply(IReadOnlyList<HorseSaveData> rows, IHorseSaveRegistry registry)
        {
            if (registry == null) return;

            registry.DestroyOwnedHorses();
            if (rows == null || rows.Count == 0) return;

            var seen = new HashSet<string>(StringComparer.Ordinal);
            for (var i = 0; i < rows.Count; i++)
            {
                var state = FromRow(rows[i]);
                if (string.IsNullOrEmpty(state.Id)) continue;
                if (!seen.Add(state.Id)) continue;

                registry.Spawn(in state);
            }
        }

        /// <summary>An absent or unknown kind still restores; only a blank kind falls back to the default.</summary>
        public static string NormalizeKind(string kind)
        {
            if (string.IsNullOrWhiteSpace(kind)) return DefaultKind;

            var trimmed = kind.Trim();
            return string.Equals(trimmed, DefaultKind, StringComparison.OrdinalIgnoreCase)
                ? DefaultKind
                : trimmed;
        }

        private static float Finite(float value)
        {
            return float.IsNaN(value) || float.IsInfinity(value) ? 0f : value;
        }

        private static float NonNegative(float value)
        {
            return value < 0f ? 0f : value;
        }

        private static float ClampStamina(float value)
        {
            if (value < 0f) return 0f;
            return value > MaxStamina ? MaxStamina : value;
        }

        private static float NormalizeYaw(float value)
        {
            var wrapped = value % FullTurnDegrees;
            if (wrapped < 0f) wrapped += FullTurnDegrees;
            return wrapped >= FullTurnDegrees ? 0f : wrapped;
        }
    }
}
