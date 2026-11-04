using System;
using System.Collections.Generic;

namespace Zombera.BuildingGenLab
{
    /// <summary>One failed check on one building. Cells and an edge are carried so the renderer can mark them.</summary>
    public sealed class Violation
    {
        public string Rule { get; set; } = string.Empty;
        public string Label { get; set; } = string.Empty;
        public int Seed { get; set; }
        public int Level { get; set; } = -1;
        public string Detail { get; set; } = string.Empty;
        public List<(int ix, int iz)> Cells { get; } = new();
        public (int ix, int iz)? EdgeA { get; set; }
        public (int ix, int iz)? EdgeB { get; set; }
    }

    /// <summary>A named check over a finished plan. Rules report what the plan says; they never repair it.</summary>
    public interface IPlanRule
    {
        string Name { get; }
        string Why { get; }
        void Check(PlanView plan, List<Violation> into);
    }

    /// <summary>Delegate-backed rule, so a small group of static methods can own several named checks.</summary>
    public sealed class Rule : IPlanRule
    {
        private readonly Action<PlanView, List<Violation>> _check;

        public Rule(string name, string why, Action<PlanView, List<Violation>> check,
            bool requiresComputation = true)
        {
            Name = name;
            Why = why;
            _check = check;
            RequiresComputation = requiresComputation;
        }

        public string Name { get; }
        public string Why { get; }
        public bool RequiresComputation { get; }

        public void Check(PlanView plan, List<Violation> into)
        {
            // An uncomputed plan has no layout to judge; plan_computes is the rule that reports it.
            if (plan == null || (!plan.Computed && RequiresComputation))
                return;
            _check(plan, into);
        }
    }

    internal static class Report
    {
        public static Violation Add(PlanView plan, List<Violation> into, string rule, int level,
            string detail, IEnumerable<(int ix, int iz)> cells = null)
        {
            var violation = new Violation
            {
                Rule = rule,
                Label = plan.Label,
                Seed = plan.Seed,
                Level = level,
                Detail = detail
            };
            if (cells != null)
                foreach (var cell in cells)
                    violation.Cells.Add(cell);
            into.Add(violation);
            return violation;
        }

        public static Violation AddEdge(PlanView plan, List<Violation> into, string rule, int level,
            string detail, Edge edge, IEnumerable<(int ix, int iz)> cells = null)
        {
            var violation = Add(plan, into, rule, level, detail, cells);
            violation.EdgeA = (edge.Ax, edge.Az);
            violation.EdgeB = (edge.Bx, edge.Bz);
            return violation;
        }
    }
}
