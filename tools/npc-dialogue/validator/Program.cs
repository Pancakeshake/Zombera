// NpcLineValidator - offline corpus validator for PLAN 8 dialogue lines.
// Exit codes: 0 = no ERROR, 7 = at least one ERROR, 3 = could not run.
using System;
using System.Collections.Generic;
using System.IO;

namespace NpcDialogue.Validator
{
    public static class Program
    {
        public static int Main(string[] args)
        {
            Options options;
            try
            {
                options = Options.Parse(args);
            }
            catch (Exception exception)
            {
                Console.Error.WriteLine("npc-line-validator: " + exception.Message);
                PrintUsage();
                return 3;
            }

            if (options.Help)
            {
                PrintUsage();
                return 0;
            }

            try
            {
                if (options.SelfTest)
                {
                    return SelfTest.Run(options.DenyList) ? 0 : 3;
                }

                return Run(options);
            }
            catch (Exception exception)
            {
                Console.Error.WriteLine("npc-line-validator: " + exception.Message);
                return 3;
            }
        }

        private static int Run(Options options)
        {
            if (!string.IsNullOrEmpty(options.Merge))
            {
                int merged = Merger.Merge(options.Input, options.Merge, options.Sha, options.DenyList);
                Console.WriteLine("merged " + merged + " lines -> " + options.Merge);
                return 0;
            }

            CorpusLoadResult corpus = CorpusLoader.Load(options.Input);
            DenyList deny = DenyList.Load(options.DenyList);
            var violations = new List<Violation>(corpus.Violations);
            Rules.Run(corpus, deny, violations);

            int errors = CountErrors(violations);
            int warnings = CountWarnings(violations);
            int exitCode = errors > 0 ? 7 : 0;
            ReportWriter.WriteAll(options.Out, options.Input, corpus, violations, exitCode);

            Console.WriteLine("input=" + options.Input);
            Console.WriteLine("files=" + corpus.Files.Count + " lines=" + corpus.Lines.Count);
            Console.WriteLine("errors=" + errors + " warnings=" + warnings + " brokenRefs=" + BranchRefRules.Count(violations));
            Console.WriteLine("out=" + options.Out);
            Console.WriteLine("exit=" + exitCode);
            return exitCode;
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

        private static int CountWarnings(List<Violation> violations)
        {
            int count = 0;
            for (int i = 0; i < violations.Count; i++)
            {
                if (violations[i].Severity == Severities.Warning)
                {
                    count++;
                }
            }

            return count;
        }

        private static void PrintUsage()
        {
            Console.Error.WriteLine("usage: NpcLineValidator [options]");
            Console.Error.WriteLine("  --input <dir>      folder of *.json arrays (default tools/npc-dialogue/corpus/raw)");
            Console.Error.WriteLine("  --out <dir>        report folder (default artifacts/npc-dialogue/p1)");
            Console.Error.WriteLine("  --denylist <file>  R10 word list (default denylist.txt beside the binary)");
            Console.Error.WriteLine("  --selftest         run in-process rule checks and exit 0/3");
            Console.Error.WriteLine("  --merge <file>     write the merged sorted corpus JSON (only on a clean run)");
            Console.Error.WriteLine("  --sha <file>       write the merged file's SHA-256 (sha256sum format)");
            Console.Error.WriteLine("exit: 0 no ERROR, 7 any ERROR, 3 could not run");
        }
    }

    internal sealed class Options
    {
        public string Input;
        public string Out;
        public string DenyList;
        public string Merge;
        public string Sha;
        public bool SelfTest;
        public bool Help;

        public static Options Parse(string[] args)
        {
            var options = new Options();
            for (int i = 0; i < args.Length; i++)
            {
                string arg = args[i];
                switch (arg)
                {
                    case "--selftest":
                        options.SelfTest = true;
                        break;
                    case "--help":
                    case "-h":
                        options.Help = true;
                        break;
                    case "--input":
                        options.Input = Next(args, ref i, arg);
                        break;
                    case "--out":
                        options.Out = Next(args, ref i, arg);
                        break;
                    case "--denylist":
                        options.DenyList = Next(args, ref i, arg);
                        break;
                    case "--merge":
                        options.Merge = Next(args, ref i, arg);
                        break;
                    case "--sha":
                        options.Sha = Next(args, ref i, arg);
                        break;
                    default:
                        throw new ArgumentException("unknown argument '" + arg + "'");
                }
            }

            ResolveDefaults(options);
            return options;
        }

        private static string Next(string[] args, ref int index, string name)
        {
            if (index + 1 >= args.Length)
            {
                throw new ArgumentException(name + " needs a value");
            }

            index++;
            return args[index];
        }

        private static void ResolveDefaults(Options options)
        {
            string root = RepoRoot.Find();
            if (options.SelfTest)
            {
                if (options.DenyList == null)
                {
                    options.DenyList = ResolveDenyList(root);
                }

                return;
            }

            if (options.Input == null)
            {
                options.Input = Combine(root, "tools", "npc-dialogue", "corpus", "raw");
            }

            if (options.Out == null)
            {
                options.Out = Combine(root, "artifacts", "npc-dialogue", "p1");
            }

            if (options.DenyList == null)
            {
                options.DenyList = ResolveDenyList(root);
            }

            if (options.Input == null || options.Out == null)
            {
                throw new InvalidOperationException(
                    "cannot locate the repo root; pass --input and --out explicitly");
            }
        }

        private static string ResolveDenyList(string root)
        {
            string local = Path.Combine(AppContext.BaseDirectory, "denylist.txt");
            if (File.Exists(local))
            {
                return local;
            }

            string source = Combine(root, "tools", "npc-dialogue", "validator", "denylist.txt");
            if (source != null && File.Exists(source))
            {
                return source;
            }

            throw new FileNotFoundException("denylist.txt not found; pass --denylist");
        }

        private static string Combine(string root, params string[] parts)
        {
            if (root == null)
            {
                return null;
            }

            string path = root;
            for (int i = 0; i < parts.Length; i++)
            {
                path = Path.Combine(path, parts[i]);
            }

            return path;
        }
    }

    internal static class RepoRoot
    {
        public static string Find()
        {
            string found = Walk(AppContext.BaseDirectory);
            return found ?? Walk(Directory.GetCurrentDirectory());
        }

        private static string Walk(string start)
        {
            if (string.IsNullOrEmpty(start))
            {
                return null;
            }

            var directory = new DirectoryInfo(start);
            for (int depth = 0; depth < 12 && directory != null; depth++)
            {
                if (Directory.Exists(Path.Combine(directory.FullName, "tools", "npc-dialogue")))
                {
                    return directory.FullName;
                }

                directory = directory.Parent;
            }

            return null;
        }
    }
}
