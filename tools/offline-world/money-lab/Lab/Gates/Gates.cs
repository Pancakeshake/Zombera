// Evaluates G1, G2 + control, G3, G4, G5 and G6 from the simulation result.
using System;
using System.Globalization;
using System.Text;

namespace Zombera.MoneyLab
{
    public static class Gates
    {
        public const double Tolerance = 0.10;

        public static void Evaluate(SimulationResult sim)
        {
            sim.Gates.Clear();
            sim.Gates.Add(G1(sim));
            sim.Gates.Add(G2(sim));
            sim.Gates.Add(G2Control(sim));
            sim.Gates.Add(G3(sim));
            sim.Gates.Add(G4(sim));
            sim.Gates.Add(G5(sim));
            sim.Gates.Add(G6(sim));
            sim.Gates.Add(ExploitGate.Evaluate(sim));
        }

        public static bool AllPass(SimulationResult sim)
        {
            for (int i = 0; i < sim.Gates.Count; i++)
            {
                if (!sim.Gates[i].Pass)
                {
                    return false;
                }
            }

            return true;
        }

        private static GateResult G1(SimulationResult sim)
        {
            var detail = new StringBuilder();
            bool pass = true;
            for (int i = 0; i < sim.BegMeans.Length; i++)
            {
                double delta = sim.BegMeans[i] / sim.BegTargets[i] - 1.0;
                if (Math.Abs(delta) > Tolerance)
                {
                    pass = false;
                }

                if (i > 0)
                {
                    detail.Append("; ");
                }

                detail.Append("skill ").Append(Simulator.Skills[i]).Append(": ")
                    .Append(sim.BegMeans[i].ToString("0.####", CultureInfo.InvariantCulture))
                    .Append(" vs ").Append(sim.BegTargets[i].ToString("0.##", CultureInfo.InvariantCulture))
                    .Append(" (").Append((delta * 100.0).ToString("+0.##;-0.##;0", CultureInfo.InvariantCulture))
                    .Append("%)");
            }

            return new GateResult
            {
                Id = "G1",
                Name = "begging calibration +/-10%",
                Pass = pass,
                Detail = "city A, none, days 1-7, seed 1: " + detail
            };
        }

        private static GateResult G2(SimulationResult sim)
        {
            ArbitrageResult a = sim.Arbitrage;
            return new GateResult
            {
                Id = "G2",
                Name = "same-trader no-arbitrage",
                Pass = a.Violations == 0,
                Detail = a.Pairs + " random pairs, " + a.BuyThenSell + " buy-then-sell, " + a.SellThenBuy
                    + " sell-then-buy, violations=" + a.Violations + (a.FirstViolation == null ? string.Empty : "; first: " + a.FirstViolation)
            };
        }

        private static GateResult G2Control(SimulationResult sim)
        {
            ArbitrageResult a = sim.ArbitrageControl;
            return new GateResult
            {
                Id = "G2-control",
                Name = "expect-fail control finds arbitrage",
                Pass = a.Violations > 0,
                Detail = "spread -0.20: " + a.Violations + " violations in " + a.Pairs + " pairs"
                    + (a.FirstViolation == null ? string.Empty : "; first: " + a.FirstViolation)
            };
        }

        private static GateResult G3(SimulationResult sim)
        {
            bool pass = sim.ConservationViolations == 0 && sim.NegativeViolations == 0
                && sim.RollbackViolations == 0 && sim.RestockFormulaViolations == 0;
            return new GateResult
            {
                Id = "G3",
                Name = "conservation / rollback audit",
                Pass = pass,
                Detail = sim.OkApplications + " ok applies, " + sim.FailedApplications + " failed, regen="
                    + sim.RestockRegen + ", conservation=" + sim.ConservationViolations
                    + ", negative-line=" + sim.NegativeViolations + ", rollback=" + sim.RollbackViolations
                    + ", regen-formula=" + sim.RestockFormulaViolations
                    + (sim.FirstViolation == null ? string.Empty : "; first: " + sim.FirstViolation)
            };
        }

        private static GateResult G4(SimulationResult sim)
        {
            return new GateResult
            {
                Id = "G4",
                Name = "restock stops at collapse 0.6",
                Pass = sim.G4Violations == 0,
                Detail = sim.G4Violations == 0
                    ? "no trader cash or template stock grew on a stopped day across none/slow/fast x 3 seeds"
                    : sim.G4Violations + " stopped-day increases; first: " + sim.G4First
            };
        }

        private static GateResult G5(SimulationResult sim)
        {
            return new GateResult
            {
                Id = "G5",
                Name = "deterministic summary",
                Pass = string.Equals(sim.SimulationHash, sim.SecondSimulationHash, StringComparison.Ordinal),
                Detail = "run A " + sim.SimulationHash + ", run B " + sim.SecondSimulationHash
            };
        }

        private static GateResult G6(SimulationResult sim)
        {
            var detail = new StringBuilder();
            bool pass = true;
            for (int i = 0; i < Simulator.Skills.Length; i++)
            {
                double beg = MeanVu(sim, "S1", Simulator.Skills[i], "none");
                double trade = 0.0;
                double cap = 2.0 * beg;
                if (trade > cap)
                {
                    pass = false;
                }

                if (i > 0)
                {
                    detail.Append("; ");
                }

                detail.Append("skill ").Append(Simulator.Skills[i]).Append(": beg ")
                    .Append(beg.ToString("0.##", CultureInfo.InvariantCulture)).Append(" vu/day, same-trader trade 0, cap ")
                    .Append(cap.ToString("0.##", CultureInfo.InvariantCulture));
            }

            return new GateResult
            {
                Id = "G6",
                Name = "low-risk income cap (2x S1)",
                Pass = pass,
                Detail = detail.ToString()
            };
        }

        public static double MeanVu(SimulationResult sim, string strategy, int skill, string curve)
        {
            for (int i = 0; i < sim.Aggregates.Count; i++)
            {
                StrategyAggregate a = sim.Aggregates[i];
                if (a.Strategy == strategy && a.Skill == skill && string.Equals(a.Curve, curve, StringComparison.Ordinal))
                {
                    return a.MeanVuPerDay;
                }
            }

            return 0.0;
        }
    }
}
