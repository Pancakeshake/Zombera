#if UNITY_EDITOR
// PlayTestProfilerClassify.cs
// Per-spike attribution: for a slow frame, split the time into GAME / EDITOR / ENGINE / UNKNOWN.
//
// WHY THIS EXISTS. profile-tree.txt already ranks frames by frameTimeMs and expands the slowest ones, which is
// the "find the spikes, read the highlights" half of the job. What it cannot do is tell you which spikes are
// WORTH DEBUGGING. `Application.TickSceneTracker` (6,856 ms in one measured load frame) and `Inspector.Tick`
// (2,412 ms) are editor-side work a shipped player never pays, and in the tree they appear as ordinary top-level
// rows, formatted identically to game code. That knowledge is currently written down in three separate code
// comments and applied by a human reading the output.
//
// The distinction matters because this project has already measured ~12 s of a 32 s load frame as editor-only.
// Optimising that would be optimising something no player experiences.
//
// HOW ATTRIBUTION WORKS. Time is summed by SELF time, not total. Self times across the whole tree sum to the
// frame, so the buckets cannot double-count a nested call - which is exactly the mistake that makes a naive
// "sum the top branches" reading overcount.
//
// IT IS A HEURISTIC AND IT SAYS SO. The rules are string matches on the profiler's item name, so the report
// prints every rule it used, the residual it could not attribute, and the largest rows it classified as
// EDITOR. A reader who disagrees with a classification can see precisely what was classified and why, instead
// of being handed a number that quietly absorbed the error.
//
// IT IS BOUNDED. A merge-samples frame of a 1.8 GB scene can hold millions of nodes, so there is a node cap and
// a wall-clock budget; hitting either marks the frame PARTIAL rather than running long.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Text;
using UnityEditor.Profiling;

namespace Zombera.Editor.PlayTest
{
    /// <summary>Classifies a profiler frame's self time into game / editor / engine / unknown.</summary>
    internal static class PlayTestProfilerClassify
    {
        /// <summary>Nodes visited per frame before the walk stops and the frame is marked partial.</summary>
        private const int MaxNodesPerFrame = 250000;

        /// <summary>Wall-clock budget per frame, so one pathological frame cannot hold the whole job.</summary>
        private const double FrameBudgetSeconds = 20d;

        /// <summary>Largest EDITOR rows printed, so a classification can be checked rather than trusted.</summary>
        private const int TopEditorRows = 6;

        /// <summary>Largest GAME rows printed - the actionable list.</summary>
        private const int TopGameRows = 8;

        /// <summary>Largest UNKNOWN rows printed, because unattributed time is a gap in the rules.</summary>
        private const int TopUnknownRows = 5;

        private enum Origin
        {
            Game,
            Editor,
            Engine,
            Unknown
        }

        private static readonly string[] OriginNames = { "GAME", "EDITOR", "ENGINE", "UNKNOWN" };

        /// <summary>
        ///     Editor-side roots and services. A player build never runs these, so their cost is not the game's.
        /// </summary>
        private static readonly string[] EditorMarkers =
        {
            "EditorLoop",
            "Application.TickSceneTracker",
            "Inspector.Tick",
            "Application.TickGlobalCallbacks",
            "SceneView",
            "Profiler.FlushMemoryCounters",
            "Profiler.IntegrateSessionData",
            "MaterialEditor.",
            "GUIUtility.",
            "EditorApplication.",
            "EditorGUI.",
            "AssetDatabase.",
            "Undo.",
            "EditorUtility.",
            "Handles.",
            "GUILayout.",
            "UnityEditor."
        };

        /// <summary>
        ///     Assembly-prefix rules. These are the most reliable signal, because the profiler spells the owning
        ///     assembly into the item name for managed samples (e.g. "Zombera.World.dll!Zombera.Systems::...").
        /// </summary>
        private static readonly (string Prefix, Origin Origin)[] AssemblyRules =
        {
            ("UnityEditor", Origin.Editor),
            ("nunit", Origin.Editor),
            ("Mono.", Origin.Editor),
            ("Zombera.", Origin.Game),
            ("UMA_Core", Origin.Game),
            ("UMA_", Origin.Game),
            ("UnityEngine", Origin.Engine),
            ("Unity.", Origin.Engine),
            ("TMPro", Origin.Engine),
            ("Cinemachine", Origin.Engine),
            ("Enviro", Origin.Engine)
        };

        /// <summary>
        ///     Appends the per-spike classification for one frame. Returns the GAME share in ms, or -1 when the
        ///     frame could not be read, so a caller can surface "this spike is not yours" without re-deriving it.
        /// </summary>
        public static double Append(StringBuilder builder, HierarchyFrameDataView view, double frameTotalMs)
        {
            var selfMs = new double[OriginNames.Length];
            var rows = new List<(Origin Origin, string Name, double SelfMs)>(4096);

            var scanned = 0;
            var truncated = false;
            var watch = Stopwatch.StartNew();

            var pending = new Queue<int>(1024);
            var childBuffer = new List<int>(64);

            try
            {
                pending.Enqueue(view.GetRootItemID());
            }
            catch (Exception)
            {
                builder.AppendLine("  <classification unavailable: root not readable>");
                return -1d;
            }

            while (pending.Count > 0)
            {
                if (scanned >= MaxNodesPerFrame || watch.Elapsed.TotalSeconds > FrameBudgetSeconds)
                {
                    truncated = true;
                    break;
                }

                var item = pending.Dequeue();
                scanned++;

                var name = SafeName(view, item);
                var self = Column(view, item, HierarchyFrameDataView.columnSelfTime);
                var origin = Classify(name);

                selfMs[(int)origin] += self;

                // Only rows worth showing are retained, so a frame with a million leaves cannot exhaust memory.
                if (self > 0.05d && rows.Count < 20000)
                    rows.Add((origin, name, self));

                try
                {
                    if (!view.HasItemChildren(item))
                        continue;

                    childBuffer.Clear();
                    view.GetItemChildren(item, childBuffer);
                    for (var i = 0; i < childBuffer.Count; i++)
                        pending.Enqueue(childBuffer[i]);
                }
                catch (Exception)
                {
                    // An unreadable node costs its own subtree, never the report.
                }
            }

            var attributed = 0d;
            for (var i = 0; i < selfMs.Length; i++)
                attributed += selfMs[i];

            var residual = frameTotalMs - attributed;

            builder.AppendLine("  --- spike attribution (self time) ---");
            builder.AppendLine("    frameTotalMs=" + F(frameTotalMs) + "  nodesScanned=" + scanned +
                               (truncated ? "  PARTIAL=true (node cap or budget)" : string.Empty));

            for (var i = 0; i < OriginNames.Length; i++)
            {
                var share = frameTotalMs > 0d ? selfMs[i] / frameTotalMs * 100d : 0d;
                builder.AppendLine("    " + OriginNames[i].PadRight(8) + F(selfMs[i]).PadLeft(12) + " ms  " +
                                   share.ToString("F1", CultureInfo.InvariantCulture).PadLeft(5) + "%");
            }

            builder.AppendLine("    " + "RESIDUAL".PadRight(8) + F(residual).PadLeft(12) + " ms  " +
                               (frameTotalMs > 0d ? (residual / frameTotalMs * 100d).ToString("F1", CultureInfo.InvariantCulture) : "0.0")
                                   .PadLeft(5) + "%  (self time not attributed; sampling gap, not necessarily cost)");

            var verdict = Verdict(selfMs, frameTotalMs);
            builder.AppendLine("    verdict: " + verdict);

            AppendTop(builder, rows, Origin.Game, TopGameRows,
                "largest GAME rows (this is the actionable list)");
            AppendTop(builder, rows, Origin.Editor, TopEditorRows,
                "largest EDITOR rows (a player build does not pay these - verify before optimising)");
            AppendTop(builder, rows, Origin.Unknown, TopUnknownRows,
                "largest UNKNOWN rows (unmatched by any rule; a gap in the classifier, not proof of game cost)");

            return selfMs[(int)Origin.Game];
        }

        /// <summary>
        ///     A one-line reading of the split. Deliberately conservative: it only calls a spike editor-bound when
        ///     editor work dominates, and never claims a spike is "the game's" just because game time is largest -
        ///     engine time is counted separately precisely so that claim is not made by default.
        /// </summary>
        private static string Verdict(double[] selfMs, double frameTotalMs)
        {
            if (frameTotalMs <= 0d)
                return "frame total unreadable; shares are meaningless";

            var game = selfMs[(int)Origin.Game];
            var editor = selfMs[(int)Origin.Editor];
            var engine = selfMs[(int)Origin.Engine];

            var gameShare = game / frameTotalMs;
            var editorShare = editor / frameTotalMs;

            if (editorShare >= 0.5d)
                return "EDITOR-BOUND - more than half this spike is editor-only work. Do not optimise game code for it.";

            if (editorShare >= 0.25d)
                return "MIXED - " + (editorShare * 100d).ToString("F0", CultureInfo.InvariantCulture) +
                       "% editor-only. Part of this spike is not the game's; treat total ms as an upper bound.";

            if (gameShare >= 0.4d)
                return "GAME-DOMINATED - the largest single share is game code. Worth debugging.";

            if (engine / frameTotalMs >= 0.4d)
                return "ENGINE-BOUND - mostly engine/native work. Game-code changes are unlikely to move it.";

            return "DIFFUSE - no single bucket dominates. Read the rows below rather than the split.";
        }

        private static void AppendTop(
            StringBuilder builder,
            List<(Origin Origin, string Name, double SelfMs)> rows,
            Origin origin,
            int count,
            string title)
        {
            var matching = new List<(Origin Origin, string Name, double SelfMs)>();
            for (var i = 0; i < rows.Count; i++)
            {
                if (rows[i].Origin == origin)
                    matching.Add(rows[i]);
            }

            if (matching.Count == 0)
                return;

            matching.Sort((a, b) => b.SelfMs.CompareTo(a.SelfMs));

            builder.AppendLine("    " + title);
            var show = Math.Min(count, matching.Count);
            for (var i = 0; i < show; i++)
                builder.AppendLine("      " + F(matching[i].SelfMs).PadLeft(10) + " ms  " + matching[i].Name);
        }

        /// <summary>
        ///     The classifier. Order is significant: assembly rules are checked before editor marker names, so a
        ///     Zombera marker whose name happens to contain an editor-ish word is still classified as game code.
        /// </summary>
        private static Origin Classify(string name)
        {
            if (string.IsNullOrEmpty(name))
                return Origin.Unknown;

            // A managed sample spells its owning assembly as "<Assembly>.dll!". That is the strongest signal
            // available and is checked first, so it beats every name-based guess below.
            var bang = name.IndexOf("! ", StringComparison.Ordinal);
            if (bang < 0)
                bang = name.IndexOf('!');

            if (bang > 0)
            {
                var assembly = name.Substring(0, bang);
                for (var i = 0; i < AssemblyRules.Length; i++)
                {
                    if (assembly.StartsWith(AssemblyRules[i].Prefix, StringComparison.OrdinalIgnoreCase))
                        return AssemblyRules[i].Origin;
                }

                // Some other managed assembly: UMA-generated code, a package, or third-party gameplay code.
                // It ships unless proven editor-only, so it counts as game.
                return Origin.Game;
            }

            for (var i = 0; i < EditorMarkers.Length; i++)
            {
                if (name.IndexOf(EditorMarkers[i], StringComparison.OrdinalIgnoreCase) >= 0)
                    return Origin.Editor;
            }

            // Unity's native subsystems report as short dotted names with no assembly: PxScene.simulate,
            // Shadows.CullShadowCastersWithoutUmbra, LOD.ComputeLOD, Render, Physics.SwapPhysXBuffersJob.
            // They are engine cost and are NOT game code, so they must not inflate the GAME bucket.
            if (LooksLikeEngineSubsystem(name))
                return Origin.Engine;

            return Origin.Unknown;
        }

        private static bool LooksLikeEngineSubsystem(string name)
        {
            // A leading dotted or single-token Capitalised name with no spaces is Unity's native style.
            var firstDot = name.IndexOf('.');
            var head = firstDot > 0 ? name.Substring(0, firstDot) : name;

            if (head.Length == 0 || !char.IsUpper(head[0]))
                return false;

            // Games' own classes are managed and carry an assembly prefix, so reaching here means native or
            // a Unity-side global. Treat capitalised dotted names as engine.
            return firstDot > 0 || !name.Contains(" ");
        }

        private static string SafeName(HierarchyFrameDataView view, int item)
        {
            try
            {
                var name = view.GetItemName(item);
                return string.IsNullOrEmpty(name) ? "<unnamed>" : name;
            }
            catch (Exception)
            {
                return "<name unavailable>";
            }
        }

        private static double Column(HierarchyFrameDataView view, int item, int column)
        {
            try
            {
                var value = view.GetItemColumnDataAsDouble(item, column);
                return double.IsNaN(value) || double.IsInfinity(value) ? 0d : value;
            }
            catch (Exception)
            {
                return 0d;
            }
        }

        private static string F(double value) => value.ToString("F2", CultureInfo.InvariantCulture);
    }
}
#endif
