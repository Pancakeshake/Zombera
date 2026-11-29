// Merge mode (only invoked by Validate-Corpus.ps1 after the real corpus exits 0): sort every loaded
// line by id and re-emit it with the core SocialJsonWriter, then write the SHA-256 of the exact bytes.
using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using Zombera.Social;

namespace NpcDialogue.Validator
{
    public static class Merger
    {
        public static int Merge(string inputDir, string mergedPath, string shaPath, string denyListPath)
        {
            CorpusLoadResult corpus = CorpusLoader.Load(inputDir);
            var violations = new List<Violation>(corpus.Violations);
            Rules.Run(corpus, DenyList.Load(denyListPath), violations);
            int errors = CountErrors(violations);
            if (errors > 0)
            {
                throw new InvalidOperationException("refusing to merge: the corpus has " + errors + " ERROR(s)");
            }

            var lines = new List<CorpusLine>(corpus.Lines);
            lines.Sort(CompareLines);

            string json = ToJson(lines);
            WriteText(mergedPath, json);
            if (!string.IsNullOrEmpty(shaPath))
            {
                WriteText(shaPath, Sha256(json) + "  " + Path.GetFileName(mergedPath) + "\n");
            }

            return lines.Count;
        }

        private static int CompareLines(CorpusLine left, CorpusLine right)
        {
            int compare = string.CompareOrdinal(left.Id, right.Id);
            if (compare != 0)
            {
                return compare;
            }

            compare = string.CompareOrdinal(left.File, right.File);
            return compare != 0 ? compare : left.Index.CompareTo(right.Index);
        }

        private static string ToJson(List<CorpusLine> lines)
        {
            var writer = new SocialJsonWriter();
            writer.BeginArray();
            for (int i = 0; i < lines.Count; i++)
            {
                WriteLine(writer, lines[i]);
            }

            writer.EndArray();
            return writer.ToJson() + "\n";
        }

        private static void WriteLine(SocialJsonWriter writer, CorpusLine line)
        {
            writer.BeginObject();
            writer.WriteName("id");
            writer.WriteValue(line.Id);
            writer.WriteName("option");
            writer.WriteValue(SocialEnumText.Option(line.Option));
            writer.WriteName("outcome");
            writer.WriteValue(SocialEnumText.LineOutcomeText(line.Outcome));
            writer.WriteName("text");
            writer.WriteValue(line.Text);
            writer.WriteName("traitsAny");
            WriteStrings(writer, line.Traits);
            writer.WriteName("voice");
            writer.WriteValue(SocialEnumText.VoiceRegister(ParseVoice(line.VoiceText)));
            writer.WriteName("tone");
            WriteStrings(writer, line.Tones);
            writer.WriteName("minTrust");
            WriteTrust(writer, line.HasMinTrust, line.MinTrust);
            writer.WriteName("maxTrust");
            WriteTrust(writer, line.HasMaxTrust, line.MaxTrust);
            writer.WriteName("weight");
            writer.WriteValue(line.HasWeight ? line.Weight : 1);
            WriteOptionalStrings(writer, "factionsAny", line.Node);
            WriteOptionalStrings(writer, "npcKeys", line.Node);
            writer.EndObject();
        }

        private static NpcVoiceRegister ParseVoice(string text)
        {
            NpcVoiceRegister register;
            return SocialEnumText.TryParseVoiceRegister(text, out register) ? register : NpcVoiceRegister.Plain;
        }

        private static void WriteTrust(SocialJsonWriter writer, bool hasValue, int value)
        {
            if (hasValue)
            {
                writer.WriteValue(value);
            }
            else
            {
                writer.WriteNull();
            }
        }

        private static void WriteOptionalStrings(SocialJsonWriter writer, string name, SocialJsonValue node)
        {
            SocialJsonValue value = node.Get(name);
            if (value == null)
            {
                return;
            }

            writer.WriteName(name);
            WriteStrings(writer, node.GetStringArray(name));
        }

        private static void WriteStrings(SocialJsonWriter writer, string[] values)
        {
            writer.BeginArray();
            for (int i = 0; i < values.Length; i++)
            {
                writer.WriteValue(values[i]);
            }

            writer.EndArray();
        }

        private static int CountErrors(List<Violation> violations)
        {
            int count = 0;
            for (int i = 0; i < violations.Count; i++)
            {
                if (violations[i].IsError)
                {
                    count++;
                }
            }

            return count;
        }

        private static string Sha256(string text)
        {
            byte[] bytes = Encoding.UTF8.GetBytes(text);
            using (SHA256 sha = SHA256.Create())
            {
                byte[] hash = sha.ComputeHash(bytes);
                var builder = new StringBuilder(hash.Length * 2);
                for (int i = 0; i < hash.Length; i++)
                {
                    builder.Append(hash[i].ToString("x2"));
                }

                return builder.ToString();
            }
        }

        private static void WriteText(string path, string text)
        {
            string directory = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(directory))
            {
                Directory.CreateDirectory(directory);
            }

            File.WriteAllText(path, text, new UTF8Encoding(false));
        }
    }
}
