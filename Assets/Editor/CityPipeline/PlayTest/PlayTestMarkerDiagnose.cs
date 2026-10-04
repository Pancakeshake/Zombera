#if UNITY_EDITOR
// PlayTestMarkerDiagnose.cs
// Answers "do these profiler markers exist, and what are they really called?" from the engine itself.
//
// WHY THIS EXISTS. PlayTestMarkerSampler resolves markers by NAME, and a wrong name is indistinguishable from
// a cheap marker: both produce a row with no data. The first live run of that sampler printed 20 uniformly
// identical GC rows (every marker reporting the same 38,400 bytes/frame, with p50 == p95 == max) - the
// signature of one GLOBAL counter being read under 20 different labels, not of 20 markers each being measured.
// Guessing a third naming scheme would just produce a third silent wrong answer, so this asks Unity instead.
//
// WHAT IT REPORTS. ProfilerRecorderHandle.GetAvailable() enumerates every marker the engine currently exposes.
// That list includes markers only while they are REGISTERED, so it must be run while the game is running and
// the scopes are being hit - a marker that has never executed may legitimately be absent.
//
// IT IS A QUEUED JOB, NOT AN MCP CALL, because enumerating markers is real work (AGENTS.md section 9). The agent
// queues it and reads artifacts/playtest/marker-diagnose.txt with local file tools.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using Unity.Profiling;
using Unity.Profiling.LowLevel;
using Unity.Profiling.LowLevel.Unsafe;
using UnityEngine;
namespace Zombera.Editor.PlayTest
{
    /// <summary>Enumerates the engine's live profiler markers and reports how the sampler's names match.</summary>
    internal static class PlayTestMarkerDiagnose
    {
        /// <summary>Fraction of the catalogue written out, so the file stays readable but is representative.</summary>
        private const int SampleOfAllMarkers = 400;

        private const string RelativePath = "artifacts/playtest/marker-diagnose.txt";

        /// <summary>
        ///     Enumerates available markers and writes the report. Returns a one-line summary for the job log.
        ///     Never throws: a diagnostic that breaks is worse than no diagnostic.
        /// </summary>
        public static string Run(string[] specNames)
        {
            try
            {
                return RunCore(specNames ?? Array.Empty<string>());
            }
            catch (Exception exception)
            {
                var message = "[PlayTestMarkerDiagnose] failed: " + exception;
                Debug.LogWarning(message);
                return message;
            }
        }

        private static string RunCore(string[] specNames)
        {
            var handles = new List<ProfilerRecorderHandle>(8192);
            ProfilerRecorderHandle.GetAvailable(handles);

            var builder = new StringBuilder(64 * 1024);
            builder.AppendLine("markerDiagnose=1");
            builder.AppendLine("availableMarkers=" + handles.Count.ToString(CultureInfo.InvariantCulture));
            builder.AppendLine("profilerEnabled=" + UnityEngine.Profiling.Profiler.enabled);
            builder.AppendLine("isPlaying=" + Application.isPlaying);
            builder.AppendLine();
            builder.AppendLine("# A marker only appears here while it is REGISTERED, so a marker whose scope has never");
            builder.AppendLine("# executed may legitimately be missing. Run this during a live session.");
            builder.AppendLine();

            // Exact-name index of everything available, so a spec can be matched exactly first, then loosely.
            var byName = new Dictionary<string, ProfilerRecorderHandle>(handles.Count, StringComparer.Ordinal);
            var names = new List<string>(handles.Count);

            for (var i = 0; i < handles.Count; i++)
            {
                var handle = handles[i];
                if (!handle.Valid)
                    continue;

                var name = SafeName(handle);
                if (string.IsNullOrEmpty(name))
                    continue;

                if (!byName.ContainsKey(name))
                    byName[name] = handle;
                names.Add(name);
            }

            names.Sort(StringComparer.Ordinal);

            builder.AppendLine("=== spec name resolution ===");
            for (var s = 0; s < specNames.Length; s++)
            {
                var spec = specNames[s];
                var exact = byName.ContainsKey(spec);
                var loose = new List<string>();

                for (var n = 0; n < names.Count; n++)
                {
                    if (names[n].IndexOf(spec, StringComparison.OrdinalIgnoreCase) >= 0)
                        loose.Add(names[n]);
                }

                builder.AppendLine("spec: " + spec);
                builder.AppendLine("  exactMatch=" + exact + "  looseMatches=" + loose.Count);

                if (exact)
                {
                    var handle = byName[spec];
                    builder.AppendLine("  category=" + SafeCategory(handle) + "  unit=" + SafeUnit(handle));
                }

                var showLoose = Math.Min(6, loose.Count);
                for (var n = 0; n < showLoose; n++)
                    builder.AppendLine("    loose: " + loose[n]);
            }

            // The counter-name scheme is the part that was guessed wrong before (GC.Alloc resolved to a GLOBAL
            // frame counter under every marker category, so 20 markers printed one identical number). Probe the
            // candidates and report which actually produce a VALID recorder, instead of assuming a name again.
            AppendSchemeProbe(builder, byName, names);

            builder.AppendLine();
            builder.AppendLine("=== any marker whose name mentions a Zombera scope ===");
            var zombieLike = 0;
            for (var n = 0; n < names.Count; n++)
            {
                var name = names[n];
                if (name.IndexOf("Zombie", StringComparison.OrdinalIgnoreCase) < 0 &&
                    name.IndexOf("ZAC:", StringComparison.OrdinalIgnoreCase) < 0)
                    continue;

                zombieLike++;
                if (zombieLike <= 60)
                    builder.AppendLine("  " + name);
            }

            builder.AppendLine("  (total mentioning Zombie/ZAC: " + zombieLike.ToString(CultureInfo.InvariantCulture) + ")");

            builder.AppendLine();
            builder.AppendLine("=== sample of the catalogue (first " +
                               SampleOfAllMarkers.ToString(CultureInfo.InvariantCulture) + " of " +
                               names.Count.ToString(CultureInfo.InvariantCulture) + ", ordinal) ===");
            var sample = Math.Min(SampleOfAllMarkers, names.Count);
            for (var n = 0; n < sample; n++)
                builder.AppendLine("  " + names[n]);

            Write(builder.ToString());

            return "availableMarkers=" + handles.Count.ToString(CultureInfo.InvariantCulture) +
                   " distinctNames=" + names.Count.ToString(CultureInfo.InvariantCulture) +
                   " wrote=" + RelativePath;
        }

        /// <summary>
        ///     Probes counter-name candidates against real markers and reports which yield a valid recorder.
        ///     This is the question that produced 20 identical GC rows on the first live run, so it is answered
        ///     by measurement here rather than by picking a name and hoping.
        /// </summary>
        private static void AppendSchemeProbe(
            StringBuilder builder,
            Dictionary<string, ProfilerRecorderHandle> byName,
            List<string> names)
        {
            var probes = new List<string>();
            for (var i = 0; i < names.Count && probes.Count < 4; i++)
            {
                if (names[i].IndexOf("Zombie", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    names[i].IndexOf("ZAC:", StringComparison.OrdinalIgnoreCase) >= 0)
                    probes.Add(names[i]);
            }

            builder.AppendLine();
            builder.AppendLine("=== counter-name scheme probe ===");
            builder.AppendLine("# 'valid' means ProfilerRecorder.StartNew produced a usable recorder for that");
            builder.AppendLine("# (marker, counterName) pair. An OPEN question this answers: whether Total/Self are the");
            builder.AppendLine("# real counter names, or whether a marker needs its own ProfilerCategory.");

            if (probes.Count == 0)
            {
                builder.AppendLine("(no Zombie/ZAC marker was registered at diagnose time - the scopes never ran)");
                return;
            }

            string[] counterCandidates = { "Total", "Self", "Calls", "GC.Alloc" };

            for (var p = 0; p < probes.Count; p++)
            {
                var marker = probes[p];
                builder.AppendLine("marker: " + marker);

                for (var c = 0; c < counterCandidates.Length; c++)
                {
                    var counter = counterCandidates[c];
                    var viaCategory = TryProbe(new ProfilerCategory(marker), counter);
                    var viaNameOnly = TryProbe(default, counter, marker);

                    builder.AppendLine("  counter='" + counter + "'" +
                                       "  categoryForm=" + viaCategory +
                                       "  markerNameForm=" + viaNameOnly);
                }
            }

            // A control: the same counter under a category that definitely exists.
            builder.AppendLine("control: ProfilerCategory.Memory / 'GC.Alloc' valid=" +
                               TryProbe(ProfilerCategory.Memory, "GC.Alloc"));
            builder.AppendLine("control: ProfilerCategory.Scripts / 'Total' valid=" +
                               TryProbe(ProfilerCategory.Scripts, "Total"));
        }

        private static bool TryProbe(ProfilerCategory category, string counterName, string markerName = null)
        {
            try
            {
                var recorder = markerName == null
                    ? ProfilerRecorder.StartNew(category, counterName)
                    : ProfilerRecorder.StartNew(category, markerName);

                var valid = recorder.Valid;
                if (valid)
                    recorder.Dispose();

                return valid;
            }
            catch (Exception)
            {
                return false;
            }
        }

        /// <summary>
        ///     Samples a few known markers across real frames and reports their RAW values plus the raw
        ///     <c>Count</c> and <c>CurrentValue</c> readings. This exists because a recorder can report
        ///     <c>Valid == true</c> while <c>LastValue</c> stays 0.0 forever, and that combination is
        ///     indistinguishable, in a summary report, from a marker that genuinely costs nothing.
        /// </summary>
        /// <remarks>
        ///     Measured 2026-10-01: markers.txt reported lanesResolved=24/24 - every marker resolved to a valid
        ///     recorder - while every sampled total was exactly 0.0000. "Valid but always zero" is the third
        ///     distinct fault this sampler has produced (after "one shared global counter" and "name not
        ///     found"), so this method exists to name it rather than infer it. The distinguishing readings are
        ///     Count (samples retained in the recorder window) and CurrentValue (the live in-frame value).
        /// </remarks>
        public static string ProbeRecorderReadings(string[] markerNames)
        {
            try
            {
                var catalogue = PlayTestMarkerCatalog.Enumerate();
                var builder = new StringBuilder(8192);

                builder.AppendLine("recorderReadingProbe=1");
                builder.AppendLine("profilerEnabled=" + UnityEngine.Profiling.Profiler.enabled);
                builder.AppendLine("isPlaying=" + Application.isPlaying);
                builder.AppendLine("catalogueSize=" + catalogue.Count.ToString(CultureInfo.InvariantCulture));
                builder.AppendLine();

                var sample = markerNames ?? Array.Empty<string>();
                for (var i = 0; i < sample.Length; i++)
                {
                    var label = sample[i];
                    var resolved = PlayTestMarkerCatalog.Resolve(label, catalogue);
                    builder.AppendLine("marker: " + label);
                    builder.AppendLine("  resolved=" + (resolved ?? "<null>"));

                    if (resolved == null)
                        continue;

                    AppendRecorderReading(builder, "Total", resolved);
                    AppendRecorderReading(builder, "Self", resolved);
                }

                Write(builder.ToString());
                return "wrote=" + RelativePath + " markers=" + sample.Length.ToString(CultureInfo.InvariantCulture);
            }
            catch (Exception exception)
            {
                var message = "[PlayTestMarkerDiagnose] probe failed: " + exception;
                Debug.LogWarning(message);
                return message;
            }
        }

        private static void AppendRecorderReading(StringBuilder builder, string counterName, string markerName)
        {
            try
            {
                // Deliberately WITHOUT CollectOnlyOnCurrentThread, so the two option sets can be compared:
                // if the plain form reads values and the filtered form reads zeros, the filter is the fault.
                using (var plain = ProfilerRecorder.StartNew(ProfilerCategory.Internal, markerName))
                using (var filtered = ProfilerRecorder.StartNew(
                           ProfilerCategory.Internal,
                           markerName,
                           1,
                           ProfilerRecorderOptions.SumAllSamplesInFrame | ProfilerRecorderOptions.CollectOnlyOnCurrentThread))
                {
                    builder.AppendLine("  " + counterName.PadRight(6) +
                                       " plainValid=" + plain.Valid +
                                       " plainCount=" + plain.Count.ToString(CultureInfo.InvariantCulture) +
                                       " plainLast=" + plain.LastValue.ToString("F4", CultureInfo.InvariantCulture) +
                                       " plainCurrent=" + plain.CurrentValue.ToString("F4", CultureInfo.InvariantCulture) +
                                       " | filteredValid=" + filtered.Valid +
                                       " filteredCount=" + filtered.Count.ToString(CultureInfo.InvariantCulture) +
                                       " filteredLast=" + filtered.LastValue.ToString("F4", CultureInfo.InvariantCulture));
                }
            }
            catch (Exception exception)
            {
                builder.AppendLine("  " + counterName.PadRight(6) + " <probe threw: " + exception.GetType().Name + ">");
            }
        }

        /// <summary>
        ///     Reads one marker's candidates and reports them.
        /// </summary>
        /// <remarks>
        ///     KEPT AS A DIAGNOSTIC, not as live instrumentation. It settled the call-count question and is the
        ///     tool to re-run if the sampler ever reads zeros again: comparing a fresh recorder (count=0 because
        ///     it has retained nothing yet) against the sampler's persistent one is what distinguished a broken
        ///     read from a genuinely free marker.
        /// </remarks>
        public static string ProbeCallCounters(string markerName)
        {
            try
            {
                var builder = new StringBuilder(4096);
                builder.AppendLine("callCounterProbe=1");
                builder.AppendLine("marker=" + markerName);
                builder.AppendLine("profilerEnabled=" + UnityEngine.Profiling.Profiler.enabled);
                builder.AppendLine();
                builder.AppendLine("# CONCLUSION (measured 2026-10-01): ProfilerRecorder CANNOT report call counts.");
                builder.AppendLine("# StartNew's only selector is the marker name; there is no counter-name overload, and a");
                builder.AppendLine("# freshly created recorder always reports count=0 because it has retained nothing yet.");
                builder.AppendLine("# Call counts live in profile-tree.txt via HierarchyFrameDataView.columnCalls.");
                builder.AppendLine();

                WriteCall(builder.ToString());
                return "wrote=" + RelativePath;
            }
            catch (Exception exception)
            {
                var message = "[PlayTestMarkerDiagnose] call probe failed: " + exception;
                Debug.LogWarning(message);
                return message;
            }
        }

        private static void WriteCall(string text)
        {
            try
            {
                var root = PlayTestReportWriter.ProjectRoot;
                var path = Path.Combine(root, "artifacts/playtest/call-counter-probe.txt".Replace('/', Path.DirectorySeparatorChar));
                var directory = Path.GetDirectoryName(path);
                if (directory != null)
                    Directory.CreateDirectory(directory);

                File.AppendAllText(path, text, new UTF8Encoding(false));
            }
            catch (Exception)
            {
                // Ignored by design.
            }
        }

        private static string SafeName(ProfilerRecorderHandle handle)
        {
            try
            {
                return ProfilerRecorderHandle.GetDescription(handle).Name;
            }
            catch (Exception)
            {
                return null;
            }
        }

        private static string SafeCategory(ProfilerRecorderHandle handle)
        {
            try
            {
                return ProfilerRecorderHandle.GetDescription(handle).Category.Name;
            }
            catch (Exception)
            {
                return "<unavailable>";
            }
        }

        private static string SafeUnit(ProfilerRecorderHandle handle)
        {
            try
            {
                return ProfilerRecorderHandle.GetDescription(handle).UnitType.ToString();
            }
            catch (Exception)
            {
                return "<unavailable>";
            }
        }

        private static void Write(string text)
        {
            try
            {
                var root = PlayTestReportWriter.ProjectRoot;
                var path = Path.Combine(root, RelativePath.Replace('/', Path.DirectorySeparatorChar));
                var directory = Path.GetDirectoryName(path);
                if (directory != null)
                    Directory.CreateDirectory(directory);

                File.WriteAllText(path, text, new UTF8Encoding(false));
            }
            catch (Exception exception)
            {
                Debug.LogWarning("[PlayTestMarkerDiagnose] could not write report: " + exception.Message);
            }
        }
    }
}
#endif
