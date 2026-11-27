// FormationRules.cs — FormationController slot math, mirrored with no Unity types.
//
// Live: FormationController.cs:87-93 (adaptive spacing), 98-231 (dispatch + builders), 234-242 (enum).
// The enum keeps the live declaration order AND numeric values because saves store `(int)activeFormation`
// (FormationController.cs:79) — a reordered mirror would decode an old save as a different formation.

using System;
using System.Collections.Generic;
using Vector3 = System.Numerics.Vector3;

namespace Zombera.Sim.Squad
{
    /// <summary>Copied from FormationController.cs:234-242, same order and same numbers.</summary>
    public enum FormationType
    {
        Line = 0,
        Wedge = 1,
        DefensiveCircle = 2,
        DefaultMovement = 3,
        SpearWall = 4,
        Spread = 5
    }

    /// <summary>The serialized FormationController values the slot math reads.</summary>
    public sealed class FormationSettings
    {
        public float SlotSpacing = SquadTuning.SlotSpacing;
        public float DepthSpacing = SquadTuning.DepthSpacing;
        public float AdaptiveSpacingGain = SquadTuning.AdaptiveSpacingGain;
        public float LateralBias = SquadTuning.LateralBias;
        public float DepthBias = SquadTuning.DepthBias;

        public static FormationSettings Default => new();
    }

    public static class FormationRules
    {
        /// <summary>
        ///     Live: FormationController.cs:87-93. step = max(0.5, slotSpacing); above 4 units add
        ///     (count - 4) * max(0, gain).
        /// </summary>
        public static float AdaptiveSlotSpacing(int unitCount, float slotSpacing, float adaptiveSpacingGain)
        {
            var step = MathF.Max(0.5f, slotSpacing);
            if (unitCount <= 4) return step;
            return step + (unitCount - 4) * MathF.Max(0f, adaptiveSpacingGain);
        }

        /// <summary>
        ///     Live: FormationController.cs:98-145. Flattens forward, defaults to +Z when degenerate,
        ///     builds right = (fwd.z, 0, -fwd.x), then dispatches. Spread and DefaultMovement both use the
        ///     grid; an unknown value also falls back to the grid (live `default:` at 139).
        /// </summary>
        public static List<Vector3> CalculateSlots(
            FormationType formation,
            Vector3 center,
            Vector3 forward,
            int unitCount,
            FormationSettings settings = null)
        {
            settings ??= FormationSettings.Default;
            var slots = new List<Vector3>(unitCount < 0 ? 0 : unitCount);
            if (unitCount <= 0) return slots;

            var fwd = new Vector3(forward.X, 0f, forward.Z);
            if (fwd.LengthSquared() < 0.0001f) fwd = Vector3.UnitZ;
            fwd = Vector3.Normalize(fwd);
            var right = new Vector3(fwd.Z, 0f, -fwd.X);

            var step = AdaptiveSlotSpacing(unitCount, settings.SlotSpacing, settings.AdaptiveSpacingGain);
            var depthStep = MathF.Max(0.5f, settings.DepthSpacing) * settings.DepthBias;
            var lateralStep = step * settings.LateralBias;

            switch (formation)
            {
                case FormationType.DefaultMovement:
                    BuildSpread(slots, center, fwd, right, unitCount, lateralStep, depthStep);
                    break;
                case FormationType.SpearWall:
                    BuildSpearWall(slots, center, fwd, right, unitCount, lateralStep, depthStep);
                    break;
                case FormationType.Spread:
                case FormationType.Line:
                    BuildLine(slots, center, right, unitCount, lateralStep);
                    break;
                case FormationType.Wedge:
                    BuildWedge(slots, center, fwd, right, unitCount, lateralStep, depthStep);
                    break;
                case FormationType.DefensiveCircle:
                    BuildDefensiveCircle(slots, center, unitCount, lateralStep);
                    break;
                default:
                    BuildSpread(slots, center, fwd, right, unitCount, lateralStep, depthStep);
                    break;
            }

            return slots;
        }

        /// <summary>Live: FormationController.cs:147-154. One row, centred on `center`.</summary>
        private static void BuildLine(
            List<Vector3> slots, Vector3 center, Vector3 right, int unitCount, float lateralStep)
        {
            for (var i = 0; i < unitCount; i++)
            {
                var t = unitCount > 1 ? i / (float)(unitCount - 1) - 0.5f : 0f;
                slots.Add(center + right * (t * lateralStep * MathF.Max(1, unitCount - 1)));
            }
        }

        /// <summary>Live: FormationController.cs:156-182. Rows of 1-4, each row 0.75x lateral width.</summary>
        private static void BuildSpearWall(
            List<Vector3> slots,
            Vector3 center,
            Vector3 forward,
            Vector3 right,
            int unitCount,
            float lateralStep,
            float depthStep)
        {
            var unitsPerRow = Clamp(RoundToInt(3f / MathF.Max(0.5f, lateralStep / 2f)), 1, 4);
            var placed = 0;
            var row = 0;

            while (placed < unitCount)
            {
                var inRow = Math.Min(unitsPerRow, unitCount - placed);
                for (var i = 0; i < inRow; i++)
                {
                    var t = inRow > 1 ? i / (float)(inRow - 1) - 0.5f : 0f;
                    var offset = right * (t * lateralStep * 0.75f) - forward * (row * depthStep);
                    slots.Add(center + offset);
                    placed++;
                }

                row++;
            }
        }

        /// <summary>Live: FormationController.cs:184-202. Grid of ceil(sqrt(n)) columns, rows behind.</summary>
        private static void BuildSpread(
            List<Vector3> slots,
            Vector3 center,
            Vector3 forward,
            Vector3 right,
            int unitCount,
            float lateralStep,
            float depthStep)
        {
            var cols = Math.Max(1, (int)Math.Ceiling(MathF.Sqrt(unitCount)));
            for (var i = 0; i < unitCount; i++)
            {
                var row = i / cols;
                var col = i % cols;
                var offset = right * ((col - (cols - 1) * 0.5f) * lateralStep)
                             - forward * (row * depthStep);
                slots.Add(center + offset);
            }
        }

        /// <summary>Live: FormationController.cs:204-221. Leader at centre, pairs stepping back and out.</summary>
        private static void BuildWedge(
            List<Vector3> slots,
            Vector3 center,
            Vector3 forward,
            Vector3 right,
            int unitCount,
            float lateralStep,
            float depthStep)
        {
            slots.Add(center);
            for (var i = 1; i < unitCount; i++)
            {
                var row = (i + 1) / 2;
                var side = i % 2 == 0 ? 1f : -1f;
                var offset = -forward * (row * depthStep) + right * (side * row * lateralStep * 0.6f);
                slots.Add(center + offset);
            }
        }

        /// <summary>
        ///     Live: FormationController.cs:223-231. Radius = max(step, step*n/(2*PI)) and the ring is on
        ///     the WORLD axes (sin, 0, cos) — forward is deliberately not applied, exactly as live.
        /// </summary>
        private static void BuildDefensiveCircle(
            List<Vector3> slots, Vector3 center, int unitCount, float step)
        {
            var radius = MathF.Max(step, step * unitCount / (2f * MathF.PI));
            for (var i = 0; i < unitCount; i++)
            {
                var angle = i * MathF.PI * 2f / unitCount;
                slots.Add(center + new Vector3(MathF.Sin(angle), 0f, MathF.Cos(angle)) * radius);
            }
        }

        /// <summary>Unity's Mathf.RoundToInt is banker's rounding (midpoint to even), not Math.Round's default.</summary>
        private static int RoundToInt(float value) => (int)MathF.Round(value, MidpointRounding.ToEven);

        private static int Clamp(int value, int min, int max) => value < min ? min : value > max ? max : value;

        public static string Name(FormationType formation) => formation.ToString();

        /// <summary>Parses a CLI name; `Circle` is accepted as the short form of DefensiveCircle.</summary>
        public static bool TryParse(string text, out FormationType formation)
        {
            formation = FormationType.DefaultMovement;
            if (string.IsNullOrWhiteSpace(text)) return false;

            var trimmed = text.Trim();
            if (string.Equals(trimmed, "Circle", StringComparison.OrdinalIgnoreCase))
            {
                formation = FormationType.DefensiveCircle;
                return true;
            }

            if (string.Equals(trimmed, "Default", StringComparison.OrdinalIgnoreCase))
            {
                formation = FormationType.DefaultMovement;
                return true;
            }

            return Enum.TryParse(trimmed, true, out formation) && Enum.IsDefined(typeof(FormationType), formation);
        }
    }
}
