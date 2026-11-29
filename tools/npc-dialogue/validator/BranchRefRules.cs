// R15 branch refs: every option x outcome cell the conversation code can request must hold at least one
// line, or NpcConversation.Say falls back to hard-coded text. The reachable set comes from the core itself
// (SocialOptionOffering.IsOffered x SocialEnumText.ForResult) plus greet.open, bye.bye and the trade window.
using System;
using System.Collections.Generic;
using Zombera.Social;

namespace NpcDialogue.Validator
{
    public static class BranchRefRules
    {
        // TradeClick opens with trade.open; TradeRefusalLines answers with angry or refuse.
        private static readonly LineOutcome[] TradeOutcomes = { LineOutcome.Open, LineOutcome.Angry, LineOutcome.Refuse };

        public static void Check(List<CorpusLine> lines, List<Violation> violations)
        {
            var totals = new int[CoverageRules.CellTotal];
            for (int i = 0; i < lines.Count; i++)
            {
                if (lines[i].HasOption && lines[i].HasOutcome)
                {
                    totals[CoverageRules.CellIndex(lines[i].Option, lines[i].Outcome)]++;
                }
            }

            List<int> refs = ReachableCells();
            for (int i = 0; i < refs.Count; i++)
            {
                if (totals[refs[i]] > 0)
                {
                    continue;
                }

                string name = CellName(refs[i]);
                violations.Add(new Violation(RuleCatalog.R15, Severities.Error, name, "(corpus)",
                    "cell " + name + " is requested by the conversation code but has 0 lines (hard-coded fallback)"));
            }
        }

        public static int Count(List<Violation> violations)
        {
            int count = 0;
            for (int i = 0; i < violations.Count; i++)
            {
                if (violations[i].Rule == RuleCatalog.R15)
                {
                    count++;
                }
            }

            return count;
        }

        public static List<int> ReachableCells()
        {
            var cells = new List<int>();
            Add(cells, SocialOptionId.Greet, LineOutcome.Open);
            Add(cells, SocialOptionId.Bye, LineOutcome.Bye);
            for (int i = 0; i < TradeOutcomes.Length; i++)
            {
                Add(cells, SocialOptionId.Trade, TradeOutcomes[i]);
            }

            foreach (SocialOptionId option in Enum.GetValues(typeof(SocialOptionId)))
            {
                if (option != SocialOptionId.Trade && SocialOptionOffering.IsOffered(option))
                {
                    AddResultOutcomes(cells, option);
                }
            }

            return cells;
        }

        private static void AddResultOutcomes(List<int> cells, SocialOptionId option)
        {
            foreach (SocialOutcome outcome in Enum.GetValues(typeof(SocialOutcome)))
            {
                foreach (FailFlavour flavour in Enum.GetValues(typeof(FailFlavour)))
                {
                    Add(cells, option, SocialEnumText.ForResult(outcome, flavour));
                }
            }
        }

        private static void Add(List<int> cells, SocialOptionId option, LineOutcome outcome)
        {
            int cell = CoverageRules.CellIndex(option, outcome);
            if (!cells.Contains(cell))
            {
                cells.Add(cell);
            }
        }

        private static string CellName(int cell)
        {
            var option = (SocialOptionId)(cell / CoverageRules.OutcomeCount);
            var outcome = (LineOutcome)(cell % CoverageRules.OutcomeCount);
            return SocialEnumText.Option(option) + "." + SocialEnumText.LineOutcomeText(outcome);
        }
    }
}
