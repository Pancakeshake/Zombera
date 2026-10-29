// HouseProxyPatcher.cs
// GIVES THE 48 EXISTING PROXIES A HOUSE IDENTITY WITHOUT TOUCHING THEIR GUIDS.
// BuildingProxyBaker.TryBuildProxy deletes and recreates proxies (DeleteExistingProxyAssets), which changes
// their GUIDs and can break saved scenes and the catalog. This patcher edits each proxy IN PLACE instead:
// load its contents, bind the source prefab's HousePlanAsset on a root HouseIdentity, rebuild the blocker
// through the existing helper (which now prefers a plan-derived blocker), and save back to the SAME path.
// Every proxy's GUID is read before and after; one changed GUID fails the job.
//
// Skipped, with a reason: a proxy whose source prefab (same relative folder, name parsed by
// CityBuildingPrefabNaming.TryParseSourceNameFromProxyPrefabName) is missing or has no HouseIdentity plan.
// Bounded: one prefab at a time, no dialogs, no progress bars, no scene saves.

#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;
using Zombera.World.City;
using Zombera.World.City.Interiors;

namespace Zombera.Editor
{
    public static class HouseProxyPatcher
    {
        internal const string ProxyRoot = "Assets/02_Shared/Proxies/Buildings_Complete";
        private const string SourceRoot = "Assets/02_Shared/Prefabs/Building/Buildings_Modular_Complete";
        private const string BlockerChildName = "ProxyShellBlocker";

        /// <summary>Must match StreamedCityProxyGeometryHelper.PlanBlocker.cs:17, which is private.</summary>
        private const string PlanBlockerMeshName = "ProxyPlanBlockerMesh";

        private const string ApplyRelativeDir = "artifacts/house-interior/apply";
        private const string ReportFileName = "patch-proxies.txt";

        /// <summary>Queues the in-place patch as the "house proxy patch" job; returns the queue verdict.</summary>
        public static string Queue() =>
            EditorJobQueue.TryBegin("house proxy patch", Run, out var error)
                ? "QUEUED -> " + ApplyRelativeDir + "/" + ReportFileName
                : "REFUSED: " + error;

        private static EditorJobResult Run()
        {
            if (!AssetDatabase.IsValidFolder(ProxyRoot))
                return EditorJobResult.Failure("proxy folder not found: " + ProxyRoot);

            var paths = CollectProxyPaths();
            var report = new StringBuilder();
            var totals = new PatchTotals();
            for (var i = 0; i < paths.Count; i++)
                PatchOne(paths[i], report, totals);

            AppendTotals(report, totals);
            var details = report.ToString().TrimEnd();
            var wrote = TryWriteReport(details, out var reportPath);
            return BuildResult(totals, details, wrote, reportPath);
        }

        // ---------------------------------------------------------------- one proxy

        private static void PatchOne(string proxyPath, StringBuilder report, PatchTotals totals)
        {
            var name = Path.GetFileNameWithoutExtension(proxyPath);
            if (!TryResolveSourcePath(proxyPath, name, out var sourcePath))
            {
                Skip(report, totals, name, "source prefab not found under " + SourceRoot);
                return;
            }

            var plan = ResolvePlan(sourcePath);
            if (plan == null)
            {
                Skip(report, totals, name, "source has no HouseIdentity plan");
                return;
            }

            var guidBefore = AssetDatabase.AssetPathToGUID(proxyPath);
            if (string.IsNullOrEmpty(guidBefore))
            {
                Fail(report, totals, name, "no asset GUID before patch");
                return;
            }

            if (!PatchPrefab(proxyPath, plan, out var planBlocker, out var vertices, out var error))
            {
                Fail(report, totals, name, error);
                return;
            }

            var guidAfter = AssetDatabase.AssetPathToGUID(proxyPath);
            if (!string.Equals(guidBefore, guidAfter, StringComparison.Ordinal))
            {
                totals.GuidChanges.Add(name + " " + guidBefore + " -> " + guidAfter);
                Fail(report, totals, name, "GUID changed after in-place save");
                return;
            }

            totals.Patched++;
            if (planBlocker) totals.PlanBlockers++;
            report.AppendLine(name + ": patched planBlocker=" + (planBlocker ? "yes" : "no") +
                              " blockerVerts=" + vertices.ToString(CultureInfo.InvariantCulture));
        }

        private static bool PatchPrefab(
            string proxyPath, HousePlanAsset plan, out bool planBlocker, out int vertices, out string error)
        {
            planBlocker = false;
            vertices = 0;
            error = null;
            GameObject root = null;
            try
            {
                root = PrefabUtility.LoadPrefabContents(proxyPath);
                if (root == null)
                {
                    error = "could not load prefab contents";
                    return false;
                }

                BindPlan(root, plan);
                if (!new StreamedCityProxyGeometryHelper(true).EnsureProxyShellBlocker(root, out error))
                    return false;

                ReadBlocker(root, out planBlocker, out vertices);
                return SaveInPlace(root, proxyPath, out error);
            }
            catch (Exception exception)
            {
                error = exception.GetType().Name + ": " + exception.Message;
                return false;
            }
            finally
            {
                if (root != null) PrefabUtility.UnloadPrefabContents(root);
            }
        }

        private static void BindPlan(GameObject root, HousePlanAsset plan)
        {
            var identity = root.GetComponent<HouseIdentity>();
            if (identity == null) identity = root.AddComponent<HouseIdentity>();

            var serialized = new SerializedObject(identity);
            serialized.FindProperty("_plan").objectReferenceValue = plan;
            serialized.ApplyModifiedPropertiesWithoutUndo();
        }

        private static void ReadBlocker(GameObject root, out bool planBlocker, out int vertices)
        {
            planBlocker = false;
            vertices = 0;
            var child = root.transform.Find(BlockerChildName);
            if (child == null) return;

            var collider = child.GetComponent<MeshCollider>();
            if (collider == null || collider.sharedMesh == null) return;

            vertices = collider.sharedMesh.vertexCount;
            planBlocker = string.Equals(collider.sharedMesh.name, PlanBlockerMeshName, StringComparison.Ordinal);
        }

        private static bool SaveInPlace(GameObject root, string path, out string error)
        {
            error = null;
            PrefabUtility.SaveAsPrefabAsset(root, path, out var saved);
            if (saved) return true;

            error = "SaveAsPrefabAsset failed for " + path;
            return false;
        }

        // ---------------------------------------------------------------- source lookup

        private static bool TryResolveSourcePath(string proxyPath, string proxyName, out string sourcePath)
        {
            sourcePath = null;
            if (!CityBuildingPrefabNaming.TryParseSourceNameFromProxyPrefabName(proxyName, out var sourceName))
                return false;

            var relative = proxyPath.Substring(ProxyRoot.Length).TrimStart('/');
            var folder = Path.GetDirectoryName(relative);
            var candidate = string.IsNullOrEmpty(folder)
                ? SourceRoot + "/" + sourceName + ".prefab"
                : SourceRoot + "/" + folder.Replace('\\', '/') + "/" + sourceName + ".prefab";

            if (AssetDatabase.LoadAssetAtPath<GameObject>(candidate) == null) return false;
            sourcePath = candidate;
            return true;
        }

        private static HousePlanAsset ResolvePlan(string sourcePath)
        {
            var source = AssetDatabase.LoadAssetAtPath<GameObject>(sourcePath);
            if (source == null) return null;

            var identity = source.GetComponent<HouseIdentity>();
            if (identity == null) return null;

            var asset = identity.Plan;
            return asset != null && asset.Plan != null ? asset : null;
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

        // ---------------------------------------------------------------- report

        private static void Skip(StringBuilder report, PatchTotals totals, string name, string reason)
        {
            totals.Skipped++;
            report.AppendLine(name + ": skipped (" + reason + ")");
        }

        private static void Fail(StringBuilder report, PatchTotals totals, string name, string reason)
        {
            totals.Failed++;
            report.AppendLine(name + ": FAILED (" + reason + ")");
        }

        private static void AppendTotals(StringBuilder report, PatchTotals totals)
        {
            report.AppendLine("totals: patched=" + totals.Patched + " skipped=" + totals.Skipped +
                              " failed=" + totals.Failed + " planBlocker=" + totals.PlanBlockers +
                              " guidChanges=" + totals.GuidChanges.Count);
        }

        private static EditorJobResult BuildResult(PatchTotals totals, string details, bool wrote, string reportPath)
        {
            if (totals.GuidChanges.Count > 0)
                return EditorJobResult.Failure(
                    totals.GuidChanges.Count + " proxy GUID(s) changed: " + string.Join("; ", totals.GuidChanges), details);
            if (totals.Failed > 0)
                return EditorJobResult.Failure(totals.Failed + " proxy(ies) failed", details);
            if (!wrote)
                return EditorJobResult.Failure("could not write " + reportPath, details);
            return EditorJobResult.Success(details);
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
                Debug.LogWarning("[HouseProxyPatcher] could not write " + path + ": " + exception.Message);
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

        private sealed class PatchTotals
        {
            internal int Patched;
            internal int Skipped;
            internal int Failed;
            internal int PlanBlockers;
            internal readonly List<string> GuidChanges = new();
        }
    }
}
#endif
