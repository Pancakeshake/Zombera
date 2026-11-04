using System;
using System.Collections.Generic;

namespace Zombera.BuildingGenLab
{
    /// <summary>Rules that judge the whole plan rather than one level's grid.</summary>
    public static class PlanWideRules
    {
        public const string Computes = "plan_computes";
        public const string Deterministic = "plan_deterministic";
        public const string FloorHasPlan = "floor_has_interior_plan";

        public static IEnumerable<IPlanRule> All(PlanDeterministicRule deterministic)
        {
            yield return new Rule(Computes,
                "Computed is true and the planner raised no exception; an exception is this rule's violation.",
                CheckComputes, requiresComputation: false);
            yield return deterministic;
            yield return new Rule(FloorHasPlan,
                "A level with perimeter walls and a room request must have a room plan; legacy W*D<=9 is exempt.",
                CheckFloorHasPlan);
        }

        private static void CheckComputes(PlanView plan, List<Violation> into)
        {
            if (plan.Computed && string.IsNullOrEmpty(plan.Error))
                return;
            var detail = plan.Computed
                ? "computed=true but Error is set: " + plan.Error
                : "computed=false: " + (plan.Error ?? "(no error text)");
            Report.Add(plan, into, Computes, -1, detail);
        }

        private static void CheckFloorHasPlan(PlanView plan, List<Violation> into)
        {
            if (!plan.RoomsRequested)
                return;

            foreach (var level in plan.Levels)
            {
                if (level.Perimeter.Count == 0)
                    continue;
                if (level.Rooms.Count > 0 && level.RoomAt != null)
                    continue;

                var area = level.Width * level.Depth;
                if (plan.LegacyRoomPath && area <= 9)
                    continue;

                var kind = plan.LegacyRoomPath ? "legacy" : "template";
                Report.Add(plan, into, FloorHasPlan, level.Level,
                    kind + " asked for rooms; level has perimeter=" + level.Perimeter.Count +
                    " rooms=" + level.Rooms.Count + " roomAt=" + (level.RoomAt == null ? "null" : "set") +
                    " grid=" + level.Width + "x" + level.Depth + " area=" + area);
            }
        }
    }

    /// <summary>
    ///     Fed the outcome of the runner's double run. Planning the same settings twice must give an
    ///     identical <see cref="PlanView.Signature" />.
    /// </summary>
    public sealed class PlanDeterministicRule : IPlanRule
    {
        private PlanView _first;
        private PlanView _second;

        public string Name => PlanWideRules.Deterministic;

        public string Why =>
            "Two plans from the same settings must have identical signatures; the sweep plans each building twice.";

        public void Feed(PlanView first, PlanView second)
        {
            _first = first;
            _second = second;
        }

        public void Check(PlanView plan, List<Violation> into)
        {
            if (_first == null || _second == null)
                return;

            var a = _first.Signature();
            var b = _second.Signature();
            if (string.Equals(a, b, StringComparison.Ordinal))
                return;

            Report.Add(_first, into, Name, -1, FirstDifference(a, b));
        }

        private static string FirstDifference(string a, string b)
        {
            var aLines = a.Replace("\r\n", "\n").Split('\n');
            var bLines = b.Replace("\r\n", "\n").Split('\n');
            var count = Math.Max(aLines.Length, bLines.Length);
            for (var i = 0; i < count; i++)
            {
                var left = i < aLines.Length ? aLines[i] : "(missing)";
                var right = i < bLines.Length ? bLines[i] : "(missing)";
                if (string.Equals(left, right, StringComparison.Ordinal))
                    continue;
                return "signatures differ at line " + (i + 1) + ": first<" + Clip(left) + "> second<" + Clip(right) + ">";
            }

            return "signatures differ (no differing line found)";
        }

        private static string Clip(string value) => value.Length <= 120 ? value : value.Substring(0, 120) + "…";
    }
}
