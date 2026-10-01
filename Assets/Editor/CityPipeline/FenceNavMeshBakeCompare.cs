#if UNITY_EDITOR
// FenceNavMeshBakeCompare.cs
// DOES ADDING FENCES TO THE NAVMESH BAKE ACTUALLY CARVE THEM OUT - measured as geometry, not as a play test.
//
// WHY. StreamingNavMeshTileService.BuildNavMeshSources fed Recast the terrain plus allowlisted tunnel floors and
// nothing else, so the 51,510 fence pieces in the built world had no effect on navigation while every unit moved
// by NavMeshAgent path. Adding blockers to the bake is the fix; this tool is how it is accepted or rejected.
//
// WHY IT IS AN A/B IN ONE JOB. The two arms differ by ONE serialized toggle, and the measurement is NavMesh
// geometry. Baking both arms back to back in one queued job removes every confound the load-time docs warn about
// for player runs - session drift, run-1 cold cache, differing settle windows - because nothing here is timed.
// The toggle is restored in a finally block and the scene is never saved: this is a measurement, not an edit.
//
// WHY IT RUNS THROUGH EditorJobQueue. A tile bake is minutes, and an MCP call that takes minutes is re-queued and
// re-executed about ten times. Nothing may do real work inside an MCP call, so this queues and returns.
//
// WHAT MAKES THE RESULT TRUSTWORTHY, and what would make it lie:
//   - BOTH arms must report the same `tiles` count. If the blocker arm baked fewer tiles, a lower triangle count
//     would mean "less work happened", not "fences were carved", and the report says so explicitly.
//   - `errors=0` in both arms. A tile that failed to bake in one arm is not a comparison.
//   - The count is aggregate NavMesh triangles across the whole session, so it also catches an arm that stacked
//     its data on top of the other's instead of replacing it.

using System.Text;
using UnityEditor;
using UnityEngine;
using Zombera.Systems;
using Zombera.World;

namespace Zombera.Editor
{
    /// <summary>Bakes one scoped tile set twice - blockers off, then on - and reports the geometry difference.</summary>
    public static class FenceNavMeshBakeCompare
    {
        private const string MenuRoot = "Tools/World/Fences/";

        /// <summary>Width and depth of the measured region, centred on the fence sample area.</summary>
        private const float TestRegionMeters = 600f;

        /// <summary>Centre of the region, taken from the fence-audit report's nearest-sampled-instance block
        /// (Area_Residential_Remaining_5001 is the first container and its pieces sit here).</summary>
        private static readonly Vector2 TestCentreXZ = new(9700f, 7790f);

        /// <summary>Sea level passed to the bake. 0 is safe: the measured region is at y~30, far above it, so no
        /// tile can be skipped as fully submerged - which would silently drop a tile from one arm only.</summary>
        private const float SeaLevelWorldY = 0f;

        /// <summary>Queues the A/B and returns a status string. Nothing runs inside the MCP call.</summary>
        public static string Queue() =>
            EditorJobQueue.TryBegin("fence navmesh bake A/B", Run, out var error)
                ? "QUEUED 'fence navmesh bake A/B' -> " + EditorJobQueue.StatusPath
                : "REFUSED: " + error;

        [MenuItem(MenuRoot + "NavMesh Bake A/B (fences off vs on)", priority = -520)]
        private static void MenuQueue()
        {
            if (EditorJobQueue.TryBegin("fence navmesh bake A/B", Run, out var error)) return;
            Debug.LogError("[FenceNavMeshBakeCompare] " + error);
        }

        private static EditorJobResult Run()
        {
            var services = Object.FindObjectsByType<StreamingNavMeshTileService>(
                FindObjectsInactive.Include, FindObjectsSortMode.None);
            if (services == null || services.Length == 0)
                return EditorJobResult.Failure("no StreamingNavMeshTileService in the open scene(s)");

            var service = services[0];
            var bake = TunnelNavMeshBakeHooks.BakeTilesIntersectingBounds;
            if (bake == null)
            {
                return EditorJobResult.Failure(
                    "TunnelNavMeshBakeHooks.BakeTilesIntersectingBounds is not assigned - the world-build pipeline " +
                    "hook from StreamingNavMeshTileService.EditorBake did not register. Recompile and retry.");
            }

            var serialized = new SerializedObject(service);
            var blockers = serialized.FindProperty("includeNavMeshBlockerSources");
            if (blockers == null)
                return EditorJobResult.Failure(
                    "includeNavMeshBlockerSources not found on " + service.gameObject.name +
                    " - the field was renamed or the assembly is stale.");

            var rect = new Rect(
                TestCentreXZ.x - TestRegionMeters * 0.5f,
                TestCentreXZ.y - TestRegionMeters * 0.5f,
                TestRegionMeters,
                TestRegionMeters);

            var report = new StringBuilder();
            report.AppendLine("service=" + service.gameObject.name + " region=" + TestRegionMeters + "m centred "
                              + TestCentreXZ + " seaLevelY=" + SeaLevelWorldY);
            report.AppendLine("original includeNavMeshBlockerSources=" + blockers.boolValue);
            report.AppendLine();

            var original = blockers.boolValue;
            var off = default(ArmResult);
            var on = default(ArmResult);
            try
            {
                off = RunArm(serialized, blockers, false, rect);
                report.AppendLine(Describe("OFF", off));
                on = RunArm(serialized, blockers, true, rect);
                report.AppendLine(Describe("ON ", on));
            }
            finally
            {
                blockers.boolValue = original;
                serialized.ApplyModifiedPropertiesWithoutUndo();

                // The scene must not be left carrying either arm's NavMesh, or a later session inherits a bake
                // from a measurement - and a saved scene would ship it.
                TunnelNavMeshBakeHooks.ClearBakedNavMesh?.Invoke();
                report.AppendLine();
                report.AppendLine("restored includeNavMeshBlockerSources=" + blockers.boolValue
                                  + " and cleared the session NavMesh (scene not saved).");
            }

            report.AppendLine();
            report.AppendLine(Verdict(off, on));
            return EditorJobResult.Success(report.ToString());
        }

        /// <summary>One arm: set the toggle, clear, bake the region, read the aggregate triangle count.</summary>
        private static ArmResult RunArm(
            SerializedObject serialized, SerializedProperty blockers, bool enabled, Rect rect)
        {
            blockers.boolValue = enabled;
            serialized.ApplyModifiedPropertiesWithoutUndo();

            // Clear first so this arm cannot be measured on top of the previous arm's data - a stacked bake would
            // ADD triangles and read as the blocker arm having more geometry.
            TunnelNavMeshBakeHooks.ClearBakedNavMesh?.Invoke();
            var before = StreamingNavMeshTileService.AggregateNavMeshTriangles();

            var arm = new ArmResult { Report = TunnelNavMeshBakeHooks.BakeTilesIntersectingBounds(rect, SeaLevelWorldY) };
            arm.TrianglesBefore = before;
            arm.TrianglesAfter = StreamingNavMeshTileService.AggregateNavMeshTriangles();
            return arm;
        }

        private struct ArmResult
        {
            public string Report;
            public int TrianglesBefore;
            public int TrianglesAfter;
        }

        private static string Describe(string label, ArmResult arm) =>
            "arm " + label + ": trianglesBefore=" + arm.TrianglesBefore + " after=" + arm.TrianglesAfter +
            "\n    bake report: " + arm.Report;

        /// <summary>
        ///     States the outcome and names the ways this comparison could be misleading, so a reader cannot take
        ///     a number out of it that the measurement does not support.
        /// </summary>
        private static string Verdict(ArmResult off, ArmResult on)
        {
            var bakedOff = Baked(off.Report);
            var bakedOn = Baked(on.Report);
            var delta = off.TrianglesAfter - on.TrianglesAfter;

            var text = new StringBuilder();
            text.AppendLine("triangles with blockers OFF=" + off.TrianglesAfter
                            + " ON=" + on.TrianglesAfter + " delta=" + delta);
            text.AppendLine("tiles baked OFF=" + bakedOff + " ON=" + bakedOn);

            if (bakedOff <= 0 || bakedOn <= 0)
            {
                text.AppendLine("INCONCLUSIVE: an arm baked no tiles. Check the bake report above - most likely the " +
                                "region's tiles are not ContentReady in this open scene.");
                return text.ToString();
            }

            if (bakedOff != bakedOn)
            {
                text.AppendLine("INCONCLUSIVE: the arms baked DIFFERENT tile counts, so the triangle difference " +
                                "cannot be attributed to the blockers.");
                return text.ToString();
            }

            if (delta > 0)
            {
                text.AppendLine("BLOCKERS REMOVE WALKABLE AREA: the ON arm has fewer triangles over the same tiles. " +
                                "That is a fence carving a hole in the NavMesh.");
                return text.ToString();
            }

            if (delta == 0)
            {
                text.AppendLine("NO EFFECT: identical geometry with the toggle on and off. Either no blocker " +
                                "collider lies inside these tiles, or the blocker layer mask/area is wrong - check " +
                                "the fence-audit probe's collider layer histogram before changing anything else.");
                return text.ToString();
            }

            text.AppendLine("UNEXPECTED: the ON arm has MORE triangles. That is not what blockers can do, so treat " +
                            "this run as invalid rather than as a result.");
            return text.ToString();
        }

        /// <summary>Reads the `baked=N` count out of `EditorBakeReport.Describe()`.</summary>
        private static int Baked(string bakeReport)
        {
            if (string.IsNullOrEmpty(bakeReport)) return -1;

            const string marker = "baked=";
            var at = bakeReport.IndexOf(marker, System.StringComparison.Ordinal);
            if (at < 0) return -1;

            at += marker.Length;
            var end = at;
            while (end < bakeReport.Length && char.IsDigit(bakeReport[end])) end++;
            return end > at && int.TryParse(bakeReport.Substring(at, end - at), out var value) ? value : -1;
        }
    }
}
#endif
