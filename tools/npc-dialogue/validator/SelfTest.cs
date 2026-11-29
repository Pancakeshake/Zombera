// --selftest: a handful of in-process checks over the same rule helpers the corpus run uses.
// No files are written; the only IO is reading the deny list passed on the command line.
using System;
using System.Collections.Generic;
using Zombera.Social;

namespace NpcDialogue.Validator
{
    public static class SelfTest
    {
        public static bool Run(string denyListPath)
        {
            int failures = 0;
            failures += Check("normalise strips punctuation", NormaliseChecks());
            failures += Check("first four words", FirstFourChecks());
            failures += Check("token scan", TokenChecks());
            failures += Check("deny list sections", DenyChecks(denyListPath));
            failures += Check("amount rule", AmountChecks());
            failures += Check("name rule", NameChecks());
            failures += Check("trust window", TrustChecks());
            failures += Check("duplicate finder", DuplicateChecks());
            failures += Check("coverage voice table", VoiceTableChecks());
            failures += Check("core DTO parses a line", CoreParseCheck());
            failures += Check("engine reports R01", EngineCheck(denyListPath));
            failures += Check("branch refs", BranchRefChecks());
            failures += Check("faction tags", FactionViolations("[\"government\"]", denyListPath) == 0
                && FactionViolations("[\"law.police\"]", denyListPath) == 1);

            Console.WriteLine(failures == 0 ? "selftest: PASS" : "selftest: FAIL (" + failures + ")");
            return failures == 0;
        }

        private static int Check(string name, bool passed)
        {
            Console.WriteLine((passed ? "PASS " : "FAIL ") + name);
            return passed ? 0 : 1;
        }

        private static bool NormaliseChecks()
        {
            return TextNormalizer.Normalize("Don't TOUCH that, friend!") == "dont touch that friend" &&
                   TextNormalizer.Normalize("  a---b  ") == "ab" &&
                   TextNormalizer.WordCount("a b c d") == 4 &&
                   TextNormalizer.WordCount("  ") == 0;
        }

        private static bool FirstFourChecks()
        {
            return TextNormalizer.FirstFourWords("one two three four five") == "one two three four" &&
                   TextNormalizer.FirstFourWords("one two three") == null;
        }

        private static bool TokenChecks()
        {
            TokenScanResult good = TokenScanner.Scan("Here is {amount} for you, {name}.");
            TokenScanResult bad = TokenScanner.Scan("Well {sir}, you found {name and no closer.");
            return good.Uses(DialogueToken.Amount) && good.Uses(DialogueToken.Name) && !good.Unbalanced &&
                   bad.Unbalanced && bad.Unknown.Contains("sir") && !bad.Uses(DialogueToken.Name);
        }

        private static bool DenyChecks(string denyListPath)
        {
            DenyList deny = DenyList.Load(denyListPath);
            return deny.Hits("That shit will get you killed.", false).Contains("shit") &&
                   deny.Hits("A body's got to eat.", false).Count == 0 &&
                   deny.Hits("A bed upstairs, if you want it.", false).Count == 0 &&
                   deny.Hits("Come to my bed.", true).Contains("bed") &&
                   deny.Hits("Tell me a story.", false).Contains("story") &&
                   deny.Hits("A history of the district.", false).Count == 0;
        }

        private static bool AmountChecks()
        {
            return Rules.RequiresAmount(SocialOptionId.Beg, LineOutcome.Accept) &&
                   Rules.RequiresAmount(SocialOptionId.Beg, LineOutcome.CritSuccess) &&
                   !Rules.RequiresAmount(SocialOptionId.Beg, LineOutcome.Refuse) &&
                   Rules.AllowsAmount(SocialOptionId.Beg) &&
                   Rules.AllowsAmount(SocialOptionId.Threaten) &&
                   Rules.AllowsAmount(SocialOptionId.Trade) &&
                   !Rules.AllowsAmount(SocialOptionId.Greet);
        }

        private static bool NameChecks()
        {
            return Rules.IsNameAllowed(false, false, 0) &&
                   Rules.IsNameAllowed(true, true, 10) &&
                   !Rules.IsNameAllowed(true, true, 9) &&
                   !Rules.IsNameAllowed(true, false, 0);
        }

        private static bool TrustChecks()
        {
            return Rules.IsTrustWindowSane(true, 10, true, 20) &&
                   Rules.IsTrustWindowSane(false, 0, false, 0) &&
                   !Rules.IsTrustWindowSane(true, 50, true, 20) &&
                   !Rules.IsTrustWindowSane(true, -101, false, 0);
        }

        private static bool DuplicateChecks()
        {
            var lines = new List<CorpusLine>
            {
                new CorpusLine { Id = "a", File = "f.json", Text = "The bridge is out and the road is worse." },
                new CorpusLine { Id = "b", File = "g.json", Text = "The bridge is out and the road is worse." }
            };

            string[] reasons = DuplicateFinder.Find(lines);
            return reasons[0] == null && reasons[1] != null;
        }

        private static bool VoiceTableChecks()
        {
            // A whole required cell voiced only formal/any: the voice table must cover both enum values
            // without throwing, and only plain/street/folksy may be reported as missing.
            var lines = new List<CorpusLine>();
            for (int i = 0; i < 12; i++)
            {
                lines.Add(new CorpusLine
                {
                    Id = "dlg.follow.accept." + i.ToString("D3"),
                    HasOption = true,
                    Option = SocialOptionId.Follow,
                    HasOutcome = true,
                    Outcome = LineOutcome.Accept,
                    VoiceText = i % 2 == 0 ? "formal" : "any"
                });
            }

            var violations = new List<Violation>();
            try
            {
                CoverageRules.Check(lines, violations);
            }
            catch (IndexOutOfRangeException)
            {
                return false;
            }

            int cellWarnings = 0;
            for (int i = 0; i < violations.Count; i++)
            {
                Violation violation = violations[i];
                if (violation.Id != "follow.accept")
                {
                    continue;
                }

                if (violation.IsError || violation.Detail.Contains("'formal'") ||
                    violation.Detail.Contains("'any'"))
                {
                    return false;
                }

                cellWarnings++;
            }

            return CoverageRules.VoiceRegisterCount >= 5 && cellWarnings == 3;
        }

        private static bool CoreParseCheck()
        {
            const string json = "[{\"id\":\"dlg.greet.open.001\",\"option\":\"greet\",\"outcome\":\"open\"," +
                                "\"text\":\"Hello there, friend.\",\"traitsAny\":[],\"voice\":\"plain\"," +
                                "\"tone\":[\"warm\"],\"minTrust\":null,\"maxTrust\":null,\"weight\":1}]";
            DialogueLineLibrary library = DialogueLineLibrary.Parse(json);
            return library.Count == 1 &&
                   library.Lines[0].Option == SocialOptionId.Greet &&
                   library.Lines[0].Outcome == LineOutcome.Open;
        }

        /// <summary>59 reachable cells (4 talk + 5 police options x 6 outcomes, greet, bye, 3 trade); one line leaves 58 broken.</summary>
        private static bool BranchRefChecks()
        {
            List<int> cells = BranchRefRules.ReachableCells();
            var lines = new List<CorpusLine>
            {
                new CorpusLine { Id = "g", HasOption = true, Option = SocialOptionId.Greet, HasOutcome = true, Outcome = LineOutcome.Open }
            };
            var violations = new List<Violation>();
            BranchRefRules.Check(lines, violations);
            return cells.Count == 59 && BranchRefRules.Count(violations) == 58
                && cells.Contains(CoverageRules.CellIndex(SocialOptionId.PoliceFlee, LineOutcome.Scared))
                && !cells.Contains(CoverageRules.CellIndex(SocialOptionId.Threaten, LineOutcome.Accept));
        }

        private static int FactionViolations(string factionsJson, string denyListPath)
        {
            string json = "[{\"id\":\"dlg.greet.open.001\",\"option\":\"greet\",\"outcome\":\"open\","
                + "\"text\":\"Hello there, friend, how are you.\",\"traitsAny\":[],\"voice\":\"plain\","
                + "\"tone\":[\"warm\"],\"minTrust\":null,\"maxTrust\":null,\"weight\":1,\"factionsAny\":" + factionsJson + "}]";
            var corpus = new CorpusLoadResult();
            corpus.Files.Add("selftest.json");
            corpus.Lines.Add(CorpusLoader.ParseLine(SocialJson.Parse(json)[0], "selftest.json", 0));
            var violations = new List<Violation>();
            Rules.Run(corpus, DenyList.Load(denyListPath), violations);
            int count = 0;
            for (int i = 0; i < violations.Count; i++)
            {
                if (violations[i].Rule == RuleCatalog.R04)
                {
                    count++;
                }
            }

            return count;
        }

        private static bool EngineCheck(string denyListPath)
        {
            const string json = "[{\"id\":\"dlg.greet.open.001\",\"option\":\"greet\",\"outcome\":\"open\"," +
                                "\"text\":\"This line has no voice field at all.\",\"traitsAny\":[]," +
                                "\"tone\":[\"warm\"],\"minTrust\":null,\"maxTrust\":null,\"weight\":1}]";
            SocialJsonValue root = SocialJson.Parse(json);
            var corpus = new CorpusLoadResult();
            corpus.Files.Add("selftest.json");
            corpus.Lines.Add(CorpusLoader.ParseLine(root[0], "selftest.json", 0));

            var violations = new List<Violation>();
            Rules.Run(corpus, DenyList.Load(denyListPath), violations);
            for (int i = 0; i < violations.Count; i++)
            {
                if (violations[i].Rule == RuleCatalog.R01 && violations[i].Detail.Contains("voice"))
                {
                    return true;
                }
            }

            return false;
        }
    }
}
