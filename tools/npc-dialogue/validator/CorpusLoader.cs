// Loads every *.json array in a folder with the SAME SocialJson reader the game uses, then
// re-parses each file with DialogueLineLibrary.Parse as a guard that the runtime DTO accepts it.
using System;
using System.Collections.Generic;
using System.IO;
using Zombera.Social;

namespace NpcDialogue.Validator
{
    public sealed class CorpusLoadResult
    {
        public readonly List<CorpusLine> Lines = new List<CorpusLine>();
        public readonly List<Violation> Violations = new List<Violation>();
        public readonly List<string> Files = new List<string>();
    }

    public static class CorpusLoader
    {
        public static CorpusLoadResult Load(string inputDir)
        {
            if (!Directory.Exists(inputDir))
            {
                throw new DirectoryNotFoundException("input folder does not exist: " + inputDir);
            }

            var files = new List<string>(Directory.GetFiles(inputDir, "*.json", SearchOption.TopDirectoryOnly));
            files.Sort(StringComparer.Ordinal);
            if (files.Count == 0)
            {
                throw new InvalidOperationException("no *.json files in " + inputDir);
            }

            var result = new CorpusLoadResult();
            for (int fileIndex = 0; fileIndex < files.Count; fileIndex++)
            {
                LoadFile(files[fileIndex], result);
            }

            return result;
        }

        private static void LoadFile(string path, CorpusLoadResult result)
        {
            string fileName = Path.GetFileName(path);
            result.Files.Add(fileName);

            string raw;
            try
            {
                raw = File.ReadAllText(path);
            }
            catch (IOException exception)
            {
                result.Violations.Add(new Violation(RuleCatalog.R01, Severities.Error, fileName, fileName,
                    "could not read file: " + exception.Message));
                return;
            }

            SocialJsonValue root;
            string error;
            if (!SocialJson.TryParse(raw, out root, out error))
            {
                result.Violations.Add(new Violation(RuleCatalog.R01, Severities.Error, fileName, fileName,
                    "invalid JSON: " + error));
                return;
            }

            if (root.Kind != SocialJsonKind.Array)
            {
                result.Violations.Add(new Violation(RuleCatalog.R01, Severities.Error, fileName, fileName,
                    "root must be a JSON array"));
                return;
            }

            CheckCoreParser(raw, root.Count, fileName, result);
            for (int i = 0; i < root.Count; i++)
            {
                SocialJsonValue node = root[i];
                if (node == null || node.Kind != SocialJsonKind.Object)
                {
                    result.Violations.Add(new Violation(RuleCatalog.R01, Severities.Error,
                        fileName + "[" + i + "]", fileName, "array element is not an object"));
                    continue;
                }

                result.Lines.Add(ParseLine(node, fileName, i));
            }
        }

        /// <summary>DialogueLineLibrary is the runtime parser; a file it rejects cannot ship.</summary>
        private static void CheckCoreParser(string raw, int expectedCount, string fileName, CorpusLoadResult result)
        {
            try
            {
                DialogueLineLibrary library = DialogueLineLibrary.Parse(raw);
                if (library.Count != expectedCount)
                {
                    result.Violations.Add(new Violation(RuleCatalog.R01, Severities.Error, fileName, fileName,
                        "core parser read " + library.Count + " of " + expectedCount + " lines"));
                }
            }
            catch (Exception exception)
            {
                result.Violations.Add(new Violation(RuleCatalog.R01, Severities.Error, fileName, fileName,
                    "DialogueLineLibrary rejected the file: " + exception.Message));
            }
        }

        public static CorpusLine ParseLine(SocialJsonValue node, string file, int index)
        {
            var line = new CorpusLine
            {
                File = file,
                Index = index,
                Node = node,
                Id = node.GetString("id", string.Empty),
                OptionText = node.GetString("option", string.Empty),
                OutcomeText = node.GetString("outcome", string.Empty),
                VoiceText = node.GetString("voice", string.Empty),
                Text = node.GetString("text", string.Empty),
                Traits = node.GetStringArray("traitsAny"),
                Tones = node.GetStringArray("tone"),
                Factions = node.GetStringArray("factionsAny")
            };

            line.HasOption = SocialEnumText.TryParseOption(line.OptionText, out line.Option);
            line.HasOutcome = SocialEnumText.TryParseLineOutcome(line.OutcomeText, out line.Outcome);
            line.HasMinTrust = TryGetInteger(node, "minTrust", out line.MinTrust);
            line.HasMaxTrust = TryGetInteger(node, "maxTrust", out line.MaxTrust);
            line.HasWeight = TryGetInteger(node, "weight", out line.Weight);
            line.Tokens = TokenScanner.Scan(line.Text);
            return line;
        }

        public static bool TryGetInteger(SocialJsonValue node, string name, out int value)
        {
            value = 0;
            SocialJsonValue member = node.Get(name);
            if (member == null || member.Kind != SocialJsonKind.Number)
            {
                return false;
            }

            if (member.NumberValue != Math.Floor(member.NumberValue))
            {
                return false;
            }

            value = (int)member.NumberValue;
            return true;
        }
    }
}
