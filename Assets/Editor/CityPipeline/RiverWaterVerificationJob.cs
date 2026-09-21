// RiverWaterVerificationJob.cs
//
// Queued verification for the river routing / precision carve work.
//
// WHY A QUEUED JOB AND NOT JUST THE MCP tests-run TOOL. The MCP client re-queues and re-executes any call that
// outlives its timeout, and a full EditMode run of the WorldBuilder namespace returns a payload large enough to
// trip that timeout - so the same suite runs about ten times and the failure MESSAGES are lost with the response.
// A queued job runs on EditorApplication.update with no MCP request in flight and writes a plain file instead.
//
// The probe half answers the questions a green test cannot: what width, grade, obstacle clearance, terrain delta
// and ocean overlap the LIVE generated world actually has. It is bounded by an explicit sample budget and never
// scans a terrain.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEditor.TestTools.TestRunner.Api;
using UnityEngine;

namespace Zombera.Editor.CityPipeline
{
    /// <summary>Queued EditMode test run that writes every failure message to a readable file.</summary>
    public static class RiverWaterVerificationJob
    {
        private const string ArtifactDir = "artifacts/river-water";
        private const string TestsFile = "tests.txt";


        /// <summary>Namespace the water/routing suites live in. Narrow enough to stay inside the MCP timeout.</summary>
        public const string WaterNamespace = "Zombera.Tests.Editor.WorldBuilder";

        private static TestRunnerApi _api;
        private static ResultCollector _collector;

        public static string ReportPath =>
            Path.Combine(Directory.GetCurrentDirectory(), ArtifactDir, TestsFile);

        /// <summary>Queues a run of the water namespace. Refused rather than queued behind a running job.</summary>
        public static bool QueueWaterTests(out string error) =>
            EditorJobQueue.TryBegin("river-water tests", RunWaterTests, out error);

        /// <summary>Runs every test in the namespace, or only <paramref name="className"/> when it is not empty.</summary>
        public static bool QueueClassTests(string className, out string error) =>
            EditorJobQueue.TryBegin("river-water tests " + className, () => RunTests(className), out error);

        private static EditorJobResult RunWaterTests() => RunTests(null);

        private static EditorJobResult RunTests(string className)
        {
            // RELEASE THE PREVIOUS RUN COMPLETELY, THEN START ON A LATER TICK.
            //
            // Two failure modes were measured here, and both end the same way: the report file keeps the PREVIOUS
            // run's contents, which reads exactly like a passing suite. Allocating a fresh TestRunnerApi per run left
            // the old one registered (callbacks accumulated until the framework stopped starting runs). Destroying it
            // wedged the second run in a row. Keeping one instance and re-registering works for the first run after a
            // domain reload and then stalls on the next.
            //
            // The common cause is that the registration was still live when the next run was requested. So: unregister
            // unconditionally, drop the collector, and only THEN, one editor tick later, create and register a new one.
            // Deferring also keeps Execute out of the framework's own callback, which is the same hazard the
            // WaterStageProbeRunner documents.
            if (_api != null && _collector != null)
                _api.UnregisterCallbacks(_collector);
            _collector = null;

            var names = ResolveTestNames(className);
            if (names.Length == 0)
                return EditorJobResult.Failure("no EditMode test classes matched " +
                                               (string.IsNullOrEmpty(className) ? WaterNamespace : className));

            // DEFERRING THE START WAS TRIED AND DOES NOT WORK: with `EditorApplication.delayCall` the run never
            // started at all - no RunStarted, no RunFinished, no exception, and a report file left holding the
            // PREVIOUS run. Starting directly is the version that runs. A start that does not take is instead
            // detected by the watchdog below, so it cannot pass for a good suite.
            _api = ScriptableObject.CreateInstance<TestRunnerApi>();
            _collector = new ResultCollector(className);
            _api.RegisterCallbacks(_collector);

            // BEFORE THE RUN. The framework refuses to start - or puts up a save prompt - while any open scene is
            // dirty, and a world build always leaves World_Gen.unity dirty. Clearing the flag in memory is what lets
            // the suite run without writing that ~1.7 GB scene. Paired with the clear in RunFinished.
            SceneDirtiness.ClearForTests("before river-water tests");

            var filter = new Filter
            {
                testMode = TestMode.EditMode,
                testNames = names
            };
            _api.Execute(new ExecutionSettings(filter));
            StartWatchdog();

            return EditorJobResult.Success(
                "test run started for " + names.Length + " class(es); results are written to " +
                ArtifactDir + "/" + TestsFile);
        }

        /// <summary>
        ///     How long a run may show no progress before it is reported as never having started.
        /// </summary>
        private const double RunStartWatchdogSeconds = 45d;

        private static double _runArmedAt;
        private static bool _watchdogArmed;

        private static void StartWatchdog()
        {
            _runArmedAt = EditorApplication.timeSinceStartup;
            if (_watchdogArmed)
                return;
            _watchdogArmed = true;
            EditorApplication.update += WatchRunStart;
        }

        /// <summary>
        ///     Reports a run that never began.
        /// </summary>
        /// <remarks>
        ///     THE WHOLE FAILURE MODE HERE IS SILENCE. When a run does not take, the only symptom is that the report
        ///     file still holds the previous run - which reads exactly like a passing suite, and twice sent this work
        ///     after a defect that had already gone. So a run that produces no result inside the watchdog window
        ///     writes that fact INTO the report, where a reader is already looking.
        /// </remarks>
        private static void WatchRunStart()
        {
            if (_collector == null)
            {
                EditorApplication.update -= WatchRunStart;
                _watchdogArmed = false;
                return;
            }

            if (EditorApplication.timeSinceStartup - _runArmedAt < RunStartWatchdogSeconds)
                return;

            EditorApplication.update -= WatchRunStart;
            _watchdogArmed = false;
            SceneDirtiness.ClearForTests("river-water tests (no run started)");
            var text = "river-water test report\nutc=" +
                       DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture) +
                       "\nNO RUN STARTED: the test framework accepted no run within " +
                       RunStartWatchdogSeconds.ToString("F0") + "s.\n" +
                       "The results are NOT clean - they are ABSENT. Re-run, or use the MCP tests-run tool.\n" +
                       "This file deliberately does not keep the previous run's contents.\n";
            var path = ReportPath;
            Directory.CreateDirectory(Path.GetDirectoryName(path) ?? ".");
            File.WriteAllText(path, text);
            Debug.LogError("[RiverWaterVerificationJob] no test run started within " +
                           RunStartWatchdogSeconds.ToString("F0") + "s; see " + path);
        }

        /// <summary>
        ///     Fully-qualified names of the water test classes, read from the SOURCE.
        /// </summary>
        /// <remarks>
        ///     Read from source because the WorldBuilder tests compile into the predefined
        ///     <c>Assembly-CSharp-Editor</c>, which no asmdef assembly may reference - so this job cannot reflect over
        ///     them, and a hard-coded list would silently stop covering a renamed or newly added suite. Scanning the
        ///     folder for classes that carry a <c>[Test]</c> keeps the coverage current by construction.
        /// </remarks>
        private static string[] ResolveTestNames(string className)
        {
            var root = Path.Combine(Directory.GetCurrentDirectory(), "Assets/Tests/Editor/WorldBuilder");
            if (!Directory.Exists(root))
                return Array.Empty<string>();

            var names = new HashSet<string>(StringComparer.Ordinal);
            foreach (var file in Directory.GetFiles(root, "*.cs", SearchOption.AllDirectories))
            {
                var text = File.ReadAllText(file);
                if (text.IndexOf("[Test]", StringComparison.Ordinal) < 0)
                    continue;
                var space = MatchGroup(text, @"namespace\s+([\w\.]+)");
                foreach (System.Text.RegularExpressions.Match match in
                         System.Text.RegularExpressions.Regex.Matches(text, @"class\s+(\w+Tests)\b"))
                {
                    var name = match.Groups[1].Value;
                    if (!string.IsNullOrEmpty(className) && name != className)
                        continue;
                    names.Add(string.IsNullOrEmpty(space) ? name : space + "." + name);
                }
            }

            var sorted = new List<string>(names);
            sorted.Sort(StringComparer.Ordinal);
            return sorted.ToArray();
        }

        private static string MatchGroup(string text, string pattern)
        {
            var match = System.Text.RegularExpressions.Regex.Match(text, pattern);
            return match.Success ? match.Groups[1].Value : null;
        }

        /// <summary>Collects every finished test and writes the report when the run ends.</summary>
        private sealed class ResultCollector : ICallbacks
        {
            private readonly string _className;
            private readonly List<string> _failures = new();
            private readonly List<string> _passed = new();
            private int _total;

            public ResultCollector(string className)
            {
                _className = className;
            }

            public void RunStarted(ITestAdaptor testsToRun)
            {
            }

            public void RunFinished(ITestResultAdaptor result)
            {
                // AFTER THE RUN, and this half is the one that is easy to leave out. The tests dirty the scene they
                // ran in, so a suite that clears only before the run hands the NEXT run exactly the prompt it was
                // written to avoid.
                SceneDirtiness.ClearForTests("after river-water tests");
                Write(result);
                // Release the registration HERE, at the end of the run, rather than waiting for the next one to ask.
                // A registration that outlives its run is what wedged every subsequent run.
                if (_api != null && _collector != null)
                    _api.UnregisterCallbacks(_collector);
                _collector = null;
            }

            public void TestStarted(ITestAdaptor test)
            {
            }

            public void TestFinished(ITestResultAdaptor result)
            {
                if (result == null || result.Test == null || result.Test.IsSuite)
                    return;

                _total++;
                if (result.TestStatus == TestStatus.Passed)
                {
                    _passed.Add(result.Name);
                    return;
                }

                // The MESSAGE is the whole point. A bare "Failed" without it is what the MCP response loses.
                _failures.Add(
                    result.FullName + "\n    status=" + result.TestStatus +
                    "\n    message=" + (result.Message ?? "(none)") +
                    "\n    stack=" + FirstLines(result.StackTrace, 6));
            }

            private void Write(ITestResultAdaptor result)
            {
                var text = new StringBuilder();
                text.Append("river-water test report\n");
                text.Append("utc=").Append(DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture)).Append('\n');
                text.Append("class=").Append(string.IsNullOrEmpty(_className) ? WaterNamespace : _className).Append('\n');
                text.Append("total=").Append(_total)
                    .Append(" passed=").Append(_passed.Count)
                    .Append(" failed=").Append(_failures.Count)
                    .Append('\n');
                text.Append("runStatus=").Append(result != null ? result.TestStatus.ToString() : "unknown").Append('\n');

                text.Append("\n=== FAILURES ===\n");
                if (_failures.Count == 0)
                    text.Append("(none)\n");
                for (var i = 0; i < _failures.Count; i++)
                    text.Append("\n[").Append(i + 1).Append("] ").Append(_failures[i]).Append('\n');

                text.Append("\n=== PASSED ===\n");
                for (var i = 0; i < _passed.Count; i++)
                    text.Append(_passed[i]).Append('\n');

                var path = ReportPath;
                Directory.CreateDirectory(Path.GetDirectoryName(path) ?? ".");
                File.WriteAllText(path, text.ToString());
                Debug.Log("[RiverWaterVerificationJob] wrote " + path);
            }

            private static string FirstLines(string value, int count)
            {
                if (string.IsNullOrEmpty(value))
                    return "(none)";
                var lines = value.Split('\n');
                var builder = new StringBuilder();
                for (var i = 0; i < lines.Length && i < count; i++)
                {
                    if (i > 0)
                        builder.Append("\n           ");
                    builder.Append(lines[i].Trim());
                }

                return builder.ToString();
            }
        }
    }
}
