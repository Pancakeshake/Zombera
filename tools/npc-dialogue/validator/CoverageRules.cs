// R13 coverage and R14 token share. Coverage is corpus-level: cell counts, voice balance and the
// greet/bye targets. A cell with fewer than 12 lines is an ERROR; the rest are WARN.
using System;
using System.Collections.Generic;
using System.Globalization;
using Zombera.Social;

namespace NpcDialogue.Validator
{
    public static class CoverageRules
    {
        public const int OptionCount = (int)SocialOptionId.PoliceFlee + 1;
        public const int OutcomeCount = 8;
        public const int CellTotal = OptionCount * OutcomeCount;

        private const int MinCellLines = 12;
        private const int MinGreetOpen = 40;
        private const int MinByeBye = 20;
        private const int MinVoicePerCell = 2;

        // Sized from the enum, never hard-coded: the core added Formal and Any, and a 3-wide table
        // indexed with (int)NpcVoiceRegister threw "Index was outside the bounds of the array".
        public static readonly int VoiceRegisterCount = CountVoiceRegisters();

        // R13 voice coverage still requires only the original three registers; formal/any are optional.
        private static readonly NpcVoiceRegister[] RequiredVoices =
        {
            NpcVoiceRegister.Plain, NpcVoiceRegister.Street, NpcVoiceRegister.Folksy
        };

        private static readonly SocialOptionId[] RequiredOptions =
        {
            SocialOptionId.Follow, SocialOptionId.Beg, SocialOptionId.Recruit, SocialOptionId.Seduce,
            SocialOptionId.PoliceSurrender, SocialOptionId.PoliceBribe, SocialOptionId.PoliceTalkDown,
            SocialOptionId.PoliceIntimidate, SocialOptionId.PoliceFlee
        };

        private static readonly LineOutcome[] RequiredOutcomes =
        {
            LineOutcome.Accept, LineOutcome.Refuse, LineOutcome.Angry,
            LineOutcome.Scared, LineOutcome.CritSuccess, LineOutcome.CritFail
        };

        private static int CountVoiceRegisters()
        {
            int count = 0;
            foreach (NpcVoiceRegister value in Enum.GetValues(typeof(NpcVoiceRegister)))
            {
                if ((int)value + 1 > count)
                {
                    count = (int)value + 1;
                }
            }

            return count;
        }

        public static int CellIndex(SocialOptionId option, LineOutcome outcome)
        {
            return (int)option * OutcomeCount + (int)outcome;
        }

        public static void Check(List<CorpusLine> lines, List<Violation> violations)
        {
            var totals = new int[CellTotal];
            var voices = new int[CellTotal, VoiceRegisterCount];
            Count(lines, totals, voices);

            CheckRequiredCells(totals, voices, violations);
            CheckNamedCell(SocialOptionId.Greet, LineOutcome.Open, MinGreetOpen, totals, voices, violations);
            CheckNamedCell(SocialOptionId.Bye, LineOutcome.Bye, MinByeBye, totals, voices, violations);
            CheckTokenShare(lines, violations);
        }

        private static void Count(List<CorpusLine> lines, int[] totals, int[,] voices)
        {
            for (int i = 0; i < lines.Count; i++)
            {
                CorpusLine line = lines[i];
                if (!line.HasOption || !line.HasOutcome)
                {
                    continue;
                }

                int cell = CellIndex(line.Option, line.Outcome);
                totals[cell]++;
                NpcVoiceRegister register;
                if (SocialEnumText.TryParseVoiceRegister(line.VoiceText, out register))
                {
                    voices[cell, (int)register]++;
                }
            }
        }

        private static void CheckRequiredCells(int[] totals, int[,] voices, List<Violation> violations)
        {
            for (int o = 0; o < RequiredOptions.Length; o++)
            {
                for (int x = 0; x < RequiredOutcomes.Length; x++)
                {
                    SocialOptionId option = RequiredOptions[o];
                    LineOutcome outcome = RequiredOutcomes[x];
                    int cell = CellIndex(option, outcome);
                    string name = SocialEnumText.Option(option) + "." + SocialEnumText.LineOutcomeText(outcome);

                    if (totals[cell] < MinCellLines)
                    {
                        AddCorpus(RuleCatalog.R13, Severities.Error, name,
                            "cell " + name + " has " + totals[cell] + " lines (need >= " + MinCellLines + ")",
                            violations);
                    }

                    CheckVoiceBalance(name, voices, cell, violations);
                }
            }
        }

        private static void CheckVoiceBalance(string cellName, int[,] voices, int cell, List<Violation> violations)
        {
            for (int i = 0; i < RequiredVoices.Length; i++)
            {
                NpcVoiceRegister register = RequiredVoices[i];
                int count = voices[cell, (int)register];
                if (count >= MinVoicePerCell)
                {
                    continue;
                }

                string voice = SocialEnumText.VoiceRegister(register);
                AddCorpus(RuleCatalog.R13, Severities.Warning, cellName,
                    "cell " + cellName + " has " + count + " '" + voice + "' lines (need >= " +
                    MinVoicePerCell + ")", violations);
            }
        }

        private static void CheckNamedCell(SocialOptionId option, LineOutcome outcome, int minimum, int[] totals,
            int[,] voices, List<Violation> violations)
        {
            int cell = CellIndex(option, outcome);
            string name = SocialEnumText.Option(option) + "." + SocialEnumText.LineOutcomeText(outcome);
            if (totals[cell] < minimum)
            {
                AddCorpus(RuleCatalog.R13, Severities.Warning, name,
                    "cell " + name + " has " + totals[cell] + " lines (target >= " + minimum + ")", violations);
            }

            CheckVoiceBalance(name, voices, cell, violations);
        }

        private static void CheckTokenShare(List<CorpusLine> lines, List<Violation> violations)
        {
            if (lines.Count == 0)
            {
                return;
            }

            int withToken = 0;
            for (int i = 0; i < lines.Count; i++)
            {
                if (lines[i].Tokens.UsesAny)
                {
                    withToken++;
                }
            }

            double share = (double)withToken / lines.Count;
            if (share >= 0.20)
            {
                return;
            }

            string percent = (share * 100.0).ToString("0.0", CultureInfo.InvariantCulture);
            AddCorpus(RuleCatalog.R14, Severities.Warning, "(token share)",
                "token share " + percent + "% (" + withToken + "/" + lines.Count + "), need >= 20%", violations);
        }

        private static void AddCorpus(string rule, string severity, string id, string detail,
            List<Violation> violations)
        {
            violations.Add(new Violation(rule, severity, id, "(corpus)", detail));
        }
    }
}
