// HouseProxyReachabilityProbe.cs
// READ-ONLY containment probe: for each finished proxy, rebuild a NavMesh from its baked plan blocker in memory and
// count how many occupied ground cells can be reached from 4 m outside the front door. Built from the asset's own
// transforms and meshes (AssetDatabase.LoadAssetAtPath), never instantiated into the open scene, and never saved.
//
// Every proxy gets two passes on the same NavMesh settings and start point: "open" is today's pass (doors, arches and
// open edges stay walkable); "sealed" adds area-1 boxes across every exterior ground-storey opening, so the control
// can prove the blocker actually seals a house. Sealing geometry and the bake helpers live in the .Control.cs partial.
// One NavMesh at a time, removed in finally, bounded to 48 proxies.
// Output: artifacts/house-interior/apply/proxy-reachability.txt.

#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;
using UnityEngine.AI;
using Zombera.World.City.Interiors;
using Zombera.Interiors;

namespace Zombera.Editor
{
    public static partial class HouseProxyReachabilityProbe
    {
        private const string ProxyRoot = "Assets/02_Shared/Proxies/Buildings_Complete";
        private const string BlockerChildName = "ProxyShellBlocker";
        private const string ApplyRelativeDir = "artifacts/house-interior/apply";
        private const string ReportFileName = "proxy-reachability.txt";

        private const int MaxProxies = 48;
        private const float Margin = 6f;
        private const float BoundsHeight = 6f;
        private const float FloorThickness = 0.2f;
        private const float SampleRadius = 0.75f;
        private const float FrontDoorOffset = 4f;

        /// <summary>Area 0 is Walkable; area 1 is Not Walkable, which is what the blocker mesh uses.</summary>
        private const int WalkableArea = 0;
        private const int BlockedArea = 1;
        private const int WalkableMask = 1 << WalkableArea;

        /// <summary>Queues the read-only probe as the "house proxy reachability" job.</summary>
        public static string Queue() =>
            EditorJobQueue.TryBegin("house proxy reachability", Run, out var error)
                ? "QUEUED -> " + ApplyRelativeDir + "/" + ReportFileName
                : "REFUSED: " + error;

        private static EditorJobResult Run()
        {
            if (!AssetDatabase.IsValidFolder(ProxyRoot))
                return EditorJobResult.Failure("proxy folder not found: " + ProxyRoot);

            var paths = CollectProxyPaths();
            var found = paths.Count;
            var truncated = found > MaxProxies;
            if (truncated) paths.RemoveRange(MaxProxies, found - MaxProxies);

            var report = new StringBuilder();
            var totals = new ProbeTotals();
            for (var i = 0; i < paths.Count; i++)
                ProbeOne(paths[i], report, totals);

            AppendTotals(report, totals, truncated, found);
            var details = report.ToString().TrimEnd();
            var wrote = TryWriteReport(details, out var reportPath);
            return wrote
                ? EditorJobResult.Success(details)
                : EditorJobResult.Failure("could not write " + reportPath, details);
        }

        private static void ProbeOne(string proxyPath, StringBuilder report, ProbeTotals totals)
        {
            var name = Path.GetFileNameWithoutExtension(proxyPath);
            try
            {
                var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(proxyPath);
                if (prefab == null)
                {
                    Skip(report, totals, name, "could not load prefab asset");
                    return;
                }

                var plan = ResolvePlan(prefab);
                if (plan == null)
                {
                    Skip(report, totals, name, "no HouseIdentity plan");
                    return;
                }

                var blocker = ResolveBlocker(prefab);
                if (blocker == null)
                {
                    Skip(report, totals, name, "no ProxyShellBlocker mesh");
                    return;
                }

                if (!TryMeasurePasses(prefab, plan, blocker, out var result, out var error))
                {
                    Skip(report, totals, name, error);
                    return;
                }

                totals.Probes++;
                totals.Cells += result.Cells;
                totals.Open += result.Open;
                totals.Sealed += result.Sealed;
                if (result.Open != result.Cells || result.Sealed != 0)
                    totals.Offenders.Add(name + " open=" + result.Open + " sealed=" + result.Sealed +
                                         " cells=" + result.Cells);
                report.AppendLine(name + " cells=" + result.Cells + " open=" + result.Open +
                                  " sealed=" + result.Sealed + " exteriorOpenings=" + result.ExteriorOpenings +
                                  " frontDoor=" + result.Edge);
            }
            catch (Exception exception)
            {
                Skip(report, totals, name, exception.GetType().Name + ": " + exception.Message);
            }
        }

        // ---------------------------------------------------------------- plan + door

        private static HousePlanData ResolvePlan(GameObject prefab)
        {
            var identity = prefab.GetComponent<HouseIdentity>();
            if (identity == null) return null;
            var asset = identity.Plan;
            return asset != null ? asset.Plan : null;
        }

        private static MeshCollider ResolveBlocker(GameObject prefab)
        {
            var child = prefab.transform.Find(BlockerChildName);
            if (child == null) return null;
            var collider = child.GetComponent<MeshCollider>();
            return collider != null && collider.sharedMesh != null ? collider : null;
        }

        /// <summary>Door edge midpoint + outward normal x 4, in plan space (the building is placed at the origin).</summary>
        private static bool TryResolveFrontDoor(HousePlanData plan, out Vector3 start, out string edge)
        {
            start = default;
            edge = "none";
            if (plan.doors == null) return false;

            for (var i = 0; i < plan.doors.Length; i++)
            {
                var door = plan.doors[i];
                if (door == null || !door.isFront) continue;

                ResolveDoorPoint(plan, door, out var midpoint, out var outward);
                edge = DescribeDoor(door);
                start = midpoint + outward * FrontDoorOffset;
                return true;
            }

            return false;
        }

        /// <summary>Same geometry as HouseIdentity.ResolveDoorPoint: the edge midpoint and the outside direction.</summary>
        private static void ResolveDoorPoint(
            HousePlanData plan, HouseDoorRecord door, out Vector3 midpoint, out Vector3 outward)
        {
            if (door.vertical)
            {
                midpoint = new Vector3(
                    plan.originLocal.x + door.line * plan.cellSize,
                    plan.StoreyBaseLocalY(door.storey),
                    plan.originLocal.z + (door.span + 0.5f) * plan.cellSize);
                outward = new Vector3(
                    OutwardSign(plan, door.storey, door.line - 1, door.span, door.line, door.span), 0f, 0f);
                return;
            }

            midpoint = new Vector3(
                plan.originLocal.x + (door.span + 0.5f) * plan.cellSize,
                plan.StoreyBaseLocalY(door.storey),
                plan.originLocal.z + door.line * plan.cellSize);
            outward = new Vector3(
                0f, 0f, OutwardSign(plan, door.storey, door.span, door.line - 1, door.span, door.line));
        }

        private static float OutwardSign(
            HousePlanData plan, int storey, int negX, int negZ, int posX, int posZ)
        {
            var negativeSide = plan.IsOccupied(storey, negX, negZ);
            var positiveSide = plan.IsOccupied(storey, posX, posZ);
            return negativeSide && !positiveSide ? 1f : -1f;
        }

        private static string DescribeDoor(HouseDoorRecord door) =>
            (door.vertical ? "v" : "h") + "(line=" + door.line + ",span=" + door.span + ",storey=" + door.storey + ")";

        // ---------------------------------------------------------------- report

        private static void Skip(StringBuilder report, ProbeTotals totals, string name, string reason)
        {
            totals.Skipped++;
            report.AppendLine(name + ": skipped (" + reason + ")");
        }

        private static void AppendTotals(
            StringBuilder report, ProbeTotals totals, bool truncated, int found)
        {
            report.AppendLine("totals: probes=" + totals.Probes + " cells=" + totals.Cells +
                              " open=" + totals.Open + " sealed=" + totals.Sealed +
                              (truncated ? " truncated=yes found=" + found : string.Empty));

            var passed = !truncated && totals.Probes > 0 && totals.Skipped == 0 && totals.Offenders.Count == 0;
            report.AppendLine(passed ? "CONTROL PASS" : "CONTROL FAIL");
            AppendOffenders(report, totals, truncated);
            AppendNavMeshLine(report);
        }

        private static void AppendOffenders(StringBuilder report, ProbeTotals totals, bool truncated)
        {
            if (truncated) report.AppendLine("truncated: not every proxy was probed");
            if (totals.Skipped > 0)
                report.AppendLine("skipped=" + totals.Skipped + ": a skipped proxy cannot be verified");
            if (totals.Offenders.Count == 0) return;

            report.AppendLine("offending proxies (open / sealed / cells):");
            for (var i = 0; i < totals.Offenders.Count; i++)
                report.AppendLine("  " + totals.Offenders[i]);
        }

        /// <summary>Agent radius is printed because a radius large enough to bridge a 0.2 m seal would fake a leak.</summary>
        private static void AppendNavMeshLine(StringBuilder report)
        {
            var settings = NavMesh.GetSettingsByID(0);
            report.AppendLine("navmesh: settingsId=0 agentRadius=" +
                              settings.agentRadius.ToString("0.###", CultureInfo.InvariantCulture) +
                              " agentTypeID=" + settings.agentTypeID);
        }

        private static List<string> CollectProxyPaths()
        {
            var paths = new List<string>();
            var guids = AssetDatabase.FindAssets("t:Prefab", new[] { ProxyRoot });
            for (var i = 0; i < guids.Length; i++)
            {
                var path = AssetDatabase.GUIDToAssetPath(guids[i]);
                if (path.EndsWith("_Proxy.prefab", StringComparison.OrdinalIgnoreCase)) paths.Add(path);
            }

            paths.Sort(StringComparer.OrdinalIgnoreCase);
            return paths;
        }

        private static bool TryWriteReport(string text, out string path)
        {
            path = ResolveApplyPath(ReportFileName);
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path) ?? ".");
                File.WriteAllText(path, text + "\n");
                return true;
            }
            catch (Exception exception)
            {
                Debug.LogWarning("[HouseProxyReachabilityProbe] could not write " + path + ": " + exception.Message);
                return false;
            }
        }

        /// <summary>Project root from Application.dataPath's parent, so the drive is never hard-coded.</summary>
        private static string ResolveApplyPath(string fileName)
        {
            var parent = Directory.GetParent(Application.dataPath);
            var root = parent != null ? parent.FullName : Application.dataPath;
            return Path.Combine(root, ApplyRelativeDir, fileName);
        }

        private readonly struct ProbeResult
        {
            internal readonly int Cells;
            internal readonly int Open;
            internal readonly int Sealed;
            internal readonly int ExteriorOpenings;
            internal readonly string Edge;

            internal ProbeResult(int cells, int open, int sealedReachable, int exteriorOpenings, string edge)
            {
                Cells = cells;
                Open = open;
                Sealed = sealedReachable;
                ExteriorOpenings = exteriorOpenings;
                Edge = edge;
            }
        }

        private sealed class ProbeTotals
        {
            internal int Probes;
            internal int Skipped;
            internal int Cells;
            internal int Open;
            internal int Sealed;
            internal readonly List<string> Offenders = new();
        }
    }
}
#endif
