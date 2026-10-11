// ZOMBERA - UNITY PIPELINE CLI COMMANDS
//
// Thin [CliCommand] wrappers over automation this repo already owns, so a terminal or an agent can
// drive it with `unity command <name>` instead of an MCP script-execute round trip. `eval` stays
// the right tool for genuine one-liners; these exist for the workflows that are run repeatedly and
// whose preconditions are easy to get wrong.
//
// Conventions kept deliberately narrow:
//   * Every handler is `static` and returns the underlying harness's own string. There is no
//     response model here to drift out of sync with the harness.
//   * Nothing here saves a scene. PlayTestHarness flips its flags in memory and clears the dirty
//     flag with SceneDirtiness; these wrappers add no scene I/O of their own.
//   * Editor-only by construction: this file lives under Assets/Editor/, so it compiles into
//     Zombera.Editor (includePlatforms: Editor) and is never part of a player build.
//
// Registered commands - discover them with `unity list`, run with `unity command <name>`:
//   zombera_playtest_status      where the play-test loop is right now
//   zombera_playtest_selfcheck   pure-logic harness checks; never enters play mode
//   zombera_playtest_arm         arm a run (mode: baseline | perftrace | deepcapture)
//   zombera_playtest_abort       end an armed or leave-in-play run
//   zombera_job_last             the EditorJobQueue handshake file, as text
//
// They appear only in an Editor that has com.unity.pipeline loaded. Authoring API reference:
// Library/PackageCache/com.unity.pipeline@*/Documentation~/creating-commands.md
//
// The logic lives in PlayTestHarness / EditorJobQueue; this file only exposes it.

using System.IO;
using Unity.Pipeline.Commands;
using Zombera.Editor.PlayTest;

namespace Zombera.Editor.Pipeline
{
    /// <summary>
    /// Zombera-specific commands for the Unity Pipeline CLI. Every handler is a pass-through.
    /// </summary>
    public static class ZomberaPipelineCommands
    {
        private const string PlayTestTag = "zombera/playtest";

        /// <summary>Where the play-test loop is right now, plus the last completed run.</summary>
        [CliCommand("zombera_playtest_status",
            "Where the play-test loop is right now (armed / playing / compiling / jobRunning) plus the last completed run.",
            Tags = new[] { "zombera", PlayTestTag })]
        public static string PlayTestStatus() => PlayTestHarness.Status();

        /// <summary>Pure-logic harness checks. Safe to call at any time; never enters play mode.</summary>
        [CliCommand("zombera_playtest_selfcheck",
            "Pure-logic checks of the play-test harness. Does not enter play mode or touch the scene.",
            Tags = new[] { "zombera", PlayTestTag })]
        public static string PlayTestSelfCheck() => PlayTestHarness.SelfCheck();

        /// <summary>
        /// Arms a play-test run. The harness refuses unless the active scene is Boot, and never saves
        /// a scene. Entering play mode triggers a domain reload, so this call can report a connection
        /// error after it has already succeeded - confirm with zombera_playtest_status.
        /// </summary>
        [CliCommand("zombera_playtest_arm",
            "Arm a play-test run and enter play mode. Refuses unless the active scene is Boot. " +
            "Entering play mode drops the Pipeline listener for a few seconds, so a connection error " +
            "here can still mean the arm succeeded - confirm with zombera_playtest_status.",
            Tags = new[] { "zombera", PlayTestTag })]
        public static string PlayTestArm(
            [CliArg("mode",
                "baseline (clean numbers) | perftrace (+ PerfTrace scopes) | deepcapture (+ profiler capture, stays in play mode). Default: baseline.")]
            string mode = "baseline")
        {
            switch ((mode ?? string.Empty).Trim().ToLowerInvariant())
            {
                case "":
                case "baseline":
                    return PlayTestHarness.ArmBaseline();

                case "perftrace":
                case "perf":
                    return PlayTestHarness.ArmPerfTrace();

                case "deepcapture":
                case "deep":
                    return PlayTestHarness.ArmDeepCapture();

                default:
                    return "Unknown mode '" + mode +
                           "'. Expected one of: baseline | perftrace | deepcapture.";
            }
        }

        /// <summary>Ends an armed or leave-in-play run. The same escape hatch the menu item offers.</summary>
        [CliCommand("zombera_playtest_abort",
            "End an armed or leave-in-play play-test run, restoring the flags it flipped.",
            Tags = new[] { "zombera", PlayTestTag })]
        public static string PlayTestAbort() => PlayTestHarness.Abort();

        /// <summary>
        /// The EditorJobQueue handshake file - what an agent reads after queueing a job instead of
        /// polling Unity. Returns the raw text so the caller sees every field the queue wrote.
        /// </summary>
        [CliCommand("zombera_job_last",
            "Read the EditorJobQueue handshake file (artifacts/jobs/last-job.txt) as raw text.",
            Tags = new[] { "zombera", "zombera/jobs" })]
        public static string JobLast()
        {
            var path = EditorJobQueue.StatusPath;
            if (!File.Exists(path))
                return "No job status file yet at " + path;

            return File.ReadAllText(path);
        }
    }
}
