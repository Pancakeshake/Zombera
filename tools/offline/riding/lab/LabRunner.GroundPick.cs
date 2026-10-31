// Ground selection invariant: the step ceiling excludes the body's own height, and an empty set is unknown.
using System;
using Zombera.Riding;

namespace Zombera.RidingLab
{
    internal sealed partial class LabRunner
    {
        private static ScenarioResult GroundPickScenario()
        {
            var result = New("groundpick", 1);
            var heights = new[] { 1.7f, 0.5f, 0f };
            var ok = GroundPick.Choose(heights, heights.Length, 0f, 0.75f, out var chosen);
            Add(
                result,
                "groundpick.picks_kerb_below_self_height",
                ok && Math.Abs(chosen - 0.5f) < 1e-4f,
                "chosen " + LabMath.Fmt(chosen));

            var empty = GroundPick.Choose(heights, 0, 0f, 0.75f, out _);
            Add(
                result,
                "groundpick.empty_is_unknown",
                !empty,
                "empty returned " + empty);

            var above = new[] { 3f, 2f };
            var aboveOk = GroundPick.Choose(above, above.Length, 0f, 0.75f, out var lowest);
            Add(
                result,
                "groundpick.all_above_takes_lowest",
                aboveOk && Math.Abs(lowest - 2f) < 1e-4f,
                "chosen " + LabMath.Fmt(lowest));
            return result;
        }
    }
}
