// Writes validate.json, validate.md and coverage.json. JSON goes through the core SocialJsonWriter
// so the report files use the same deterministic writer (fixed member order, '\n', invariant culture).
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Zombera.Social;

namespace NpcDialogue.Validator
{
    public static class ReportWriter
    {
        // One bucket per NpcVoiceRegister value plus a trailing "other" bucket for unparseable voices.
        private static readonly int VoiceBucketCount = CoverageRules.VoiceRegisterCount + 1;

        public static void WriteAll(string outDir, string inputDir, CorpusLoadResult corpus,
            List<Violation> violations, int exitCode)
        {
            Directory.CreateDirectory(outDir);
            int[] counts = CountByRule(violations);
            int errors = CountSeverity(violations, Severities.Error);
            int warnings = CountSeverity(violations, Severities.Warning);

            WriteValidationJson(outDir, inputDir, corpus, violations, counts, exitCode, errors, warnings);
            WriteValidationMarkdown(outDir, inputDir, corpus, violations, counts, exitCode, errors, warnings);
            WriteCoverageJson(outDir, inputDir, corpus);
        }

        private static int[] CountByRule(List<Violation> violations)
        {
            var counts = new int[RuleCatalog.All.Length];
            for (int i = 0; i < violations.Count; i++)
            {
                RuleInfo rule = RuleCatalog.Get(violations[i].Rule);
                if (rule != null)
                {
                    counts[Array.IndexOf(RuleCatalog.All, rule)]++;
                }
            }

            return counts;
        }

        private static int CountSeverity(List<Violation> violations, string severity)
        {
            int count = 0;
            for (int i = 0; i < violations.Count; i++)
            {
                if (violations[i].Severity == severity)
                {
                    count++;
                }
            }

            return count;
        }

        private static void WriteValidationJson(string outDir, string inputDir, CorpusLoadResult corpus,
            List<Violation> violations, int[] counts, int exitCode, int errors, int warnings)
        {
            var writer = new SocialJsonWriter();
            writer.BeginObject();
            writer.WriteName("tool");
            writer.WriteValue("NpcLineValidator");
            writer.WriteName("version");
            writer.WriteValue(1);
            writer.WriteName("input");
            writer.WriteValue(inputDir);
            writer.WriteName("files");
            writer.WriteValue(corpus.Files.Count);
            writer.WriteName("lines");
            writer.WriteValue(corpus.Lines.Count);
            writer.WriteName("exitCode");
            writer.WriteValue(exitCode);
            writer.WriteName("errorCount");
            writer.WriteValue(errors);
            writer.WriteName("warnCount");
            writer.WriteValue(warnings);

            writer.WriteName("rules");
            writer.BeginArray();
            for (int i = 0; i < RuleCatalog.All.Length; i++)
            {
                RuleInfo rule = RuleCatalog.All[i];
                writer.BeginObject();
                writer.WriteName("rule");
                writer.WriteValue(rule.Id);
                writer.WriteName("severity");
                writer.WriteValue(rule.Severity);
                writer.WriteName("title");
                writer.WriteValue(rule.Title);
                writer.WriteName("count");
                writer.WriteValue(counts[i]);
                writer.WriteName("description");
                writer.WriteValue(rule.Description);
                writer.EndObject();
            }

            writer.EndArray();

            writer.WriteName("counts");
            writer.BeginObject();
            for (int i = 0; i < RuleCatalog.All.Length; i++)
            {
                writer.WriteName(RuleCatalog.All[i].Id);
                writer.WriteValue(counts[i]);
            }

            writer.EndObject();

            writer.WriteName("violations");
            writer.BeginArray();
            for (int i = 0; i < violations.Count; i++)
            {
                WriteViolation(writer, violations[i]);
            }

            writer.EndArray();
            writer.EndObject();
            WriteText(Path.Combine(outDir, "validate.json"), writer.ToJson() + "\n");
        }

        private static void WriteViolation(SocialJsonWriter writer, Violation violation)
        {
            writer.BeginObject();
            writer.WriteName("rule");
            writer.WriteValue(violation.Rule);
            writer.WriteName("severity");
            writer.WriteValue(violation.Severity);
            writer.WriteName("id");
            writer.WriteValue(violation.Id);
            writer.WriteName("file");
            writer.WriteValue(violation.File);
            writer.WriteName("detail");
            writer.WriteValue(violation.Detail);
            writer.EndObject();
        }

        private static void WriteValidationMarkdown(string outDir, string inputDir, CorpusLoadResult corpus,
            List<Violation> violations, int[] counts, int exitCode, int errors, int warnings)
        {
            var text = new StringBuilder(8192);
            text.Append("# NPC dialogue validation\n\n");
            text.Append("Input: `").Append(inputDir).Append("`  \n");
            text.Append("Files: ").Append(corpus.Files.Count).Append("  \n");
            text.Append("Lines: ").Append(corpus.Lines.Count).Append("  \n");
            text.Append("Exit: ").Append(exitCode).Append(" (").Append(errors).Append(" ERROR, ")
                .Append(warnings).Append(" WARN)\n\n");

            text.Append("| Rule | Severity | Count | Checks |\n");
            text.Append("|---|---|---:|---|\n");
            for (int i = 0; i < RuleCatalog.All.Length; i++)
            {
                RuleInfo rule = RuleCatalog.All[i];
                string severity = rule.Severity;
                if (rule.Id == RuleCatalog.R13)
                {
                    severity = "WARN*";
                }

                text.Append("| ").Append(rule.Id).Append(" | ").Append(severity).Append(" | ")
                    .Append(counts[i]).Append(" | ").Append(Escape(rule.Description)).Append(" |\n");
            }

            text.Append("\n`*` R13 escalates to ERROR when a required cell has fewer than 12 lines.\n\n");
            text.Append("## Violations (first 50 of ").Append(violations.Count).Append(")\n\n");
            text.Append("| Rule | Id | File | Detail |\n|---|---|---|---|\n");
            int shown = Math.Min(50, violations.Count);
            for (int i = 0; i < shown; i++)
            {
                Violation violation = violations[i];
                text.Append("| ").Append(violation.Rule).Append(" | ").Append(Escape(violation.Id)).Append(" | ")
                    .Append(Escape(violation.File)).Append(" | ").Append(Escape(violation.Detail)).Append(" |\n");
            }

            if (violations.Count > shown)
            {
                text.Append("\n").Append(violations.Count - shown)
                    .Append(" more violations are listed in `validate.json`.\n");
            }

            WriteText(Path.Combine(outDir, "validate.md"), text.ToString());
        }

        private static void WriteCoverageJson(string outDir, string inputDir, CorpusLoadResult corpus)
        {
            var totals = new int[CoverageRules.CellTotal];
            var voices = new int[CoverageRules.CellTotal, VoiceBucketCount];
            var tones = new List<Dictionary<string, int>>(CoverageRules.CellTotal);
            var voiceTotals = new int[VoiceBucketCount];
            var toneTotals = new Dictionary<string, int>(StringComparer.Ordinal);
            for (int i = 0; i < CoverageRules.CellTotal; i++)
            {
                tones.Add(new Dictionary<string, int>(StringComparer.Ordinal));
            }

            CountCoverage(corpus.Lines, totals, voices, tones, voiceTotals, toneTotals);

            var writer = new SocialJsonWriter();
            writer.BeginObject();
            writer.WriteName("input");
            writer.WriteValue(inputDir);
            writer.WriteName("files");
            writer.WriteValue(corpus.Files.Count);
            writer.WriteName("lines");
            writer.WriteValue(corpus.Lines.Count);
            writer.WriteName("cells");
            writer.BeginArray();
            for (int option = 0; option < CoverageRules.OptionCount; option++)
            {
                for (int outcome = 0; outcome < CoverageRules.OutcomeCount; outcome++)
                {
                    WriteCell(writer, (SocialOptionId)option, (LineOutcome)outcome,
                        total: totals[option * CoverageRules.OutcomeCount + outcome],
                        voices: voices, tones: tones[option * CoverageRules.OutcomeCount + outcome],
                        cell: option * CoverageRules.OutcomeCount + outcome);
                }
            }

            writer.EndArray();
            WriteVoiceTotals(writer, voiceTotals);
            WriteToneTotals(writer, toneTotals);
            writer.EndObject();
            WriteText(Path.Combine(outDir, "coverage.json"), writer.ToJson() + "\n");
        }

        private static void CountCoverage(List<CorpusLine> lines, int[] totals, int[,] voices,
            List<Dictionary<string, int>> tones, int[] voiceTotals, Dictionary<string, int> toneTotals)
        {
            for (int i = 0; i < lines.Count; i++)
            {
                CorpusLine line = lines[i];
                if (!line.HasOption || !line.HasOutcome)
                {
                    continue;
                }

                int cell = CoverageRules.CellIndex(line.Option, line.Outcome);
                totals[cell]++;
                int bucket = VoiceBucket(line.VoiceText);
                voices[cell, bucket]++;
                voiceTotals[bucket]++;
                AddTones(tones[cell], line.Tones, toneTotals);
            }
        }

        private static int VoiceBucket(string voice)
        {
            NpcVoiceRegister register;
            if (!SocialEnumText.TryParseVoiceRegister(voice, out register))
            {
                return VoiceBucketCount - 1;
            }

            return (int)register;
        }

        private static void AddTones(Dictionary<string, int> cellTones, string[] lineTones,
            Dictionary<string, int> totalTones)
        {
            for (int i = 0; i < lineTones.Length; i++)
            {
                string tone = lineTones[i];
                int count;
                cellTones.TryGetValue(tone, out count);
                cellTones[tone] = count + 1;
                totalTones.TryGetValue(tone, out count);
                totalTones[tone] = count + 1;
            }
        }

        private static void WriteCell(SocialJsonWriter writer, SocialOptionId option, LineOutcome outcome,
            int total, int[,] voices, Dictionary<string, int> tones, int cell)
        {
            string cellName = SocialEnumText.Option(option) + "." + SocialEnumText.LineOutcomeText(outcome);
            writer.BeginObject();
            writer.WriteName("option");
            writer.WriteValue(SocialEnumText.Option(option));
            writer.WriteName("outcome");
            writer.WriteValue(SocialEnumText.LineOutcomeText(outcome));
            writer.WriteName("cell");
            writer.WriteValue(cellName);
            writer.WriteName("total");
            writer.WriteValue(total);
            writer.WriteName("voices");
            writer.BeginObject();
            for (int register = 0; register < CoverageRules.VoiceRegisterCount; register++)
            {
                writer.WriteName(SocialEnumText.VoiceRegister((NpcVoiceRegister)register));
                writer.WriteValue(voices[cell, register]);
            }

            writer.WriteName("other");
            writer.WriteValue(voices[cell, VoiceBucketCount - 1]);
            writer.EndObject();
            writer.WriteName("tones");
            WriteStringIntMap(writer, tones);
            writer.EndObject();
        }

        private static void WriteVoiceTotals(SocialJsonWriter writer, int[] voiceTotals)
        {
            writer.WriteName("voiceTotals");
            writer.BeginObject();
            for (int register = 0; register < CoverageRules.VoiceRegisterCount; register++)
            {
                writer.WriteName(SocialEnumText.VoiceRegister((NpcVoiceRegister)register));
                writer.WriteValue(voiceTotals[register]);
            }

            writer.WriteName("other");
            writer.WriteValue(voiceTotals[VoiceBucketCount - 1]);
            writer.EndObject();
        }

        private static void WriteToneTotals(SocialJsonWriter writer, Dictionary<string, int> toneTotals)
        {
            writer.WriteName("toneTotals");
            WriteStringIntMap(writer, toneTotals);
        }

        private static void WriteStringIntMap(SocialJsonWriter writer, Dictionary<string, int> values)
        {
            var keys = new List<string>(values.Keys);
            keys.Sort(StringComparer.Ordinal);
            writer.BeginObject();
            for (int i = 0; i < keys.Count; i++)
            {
                writer.WriteName(keys[i]);
                writer.WriteValue(values[keys[i]]);
            }

            writer.EndObject();
        }

        private static string Escape(string value)
        {
            return (value ?? string.Empty).Replace("|", "\\|").Replace("\r", " ").Replace("\n", " ");
        }

        private static void WriteText(string path, string text)
        {
            File.WriteAllText(path, text, new UTF8Encoding(false));
        }
    }
}
