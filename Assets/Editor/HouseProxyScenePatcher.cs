// HouseProxyScenePatcher.cs
// RE-EMITS THE PLAN BLOCKER ON EVERY PLACED PROXY IN THE OPEN WORLD SCENE, WITHOUT A WORLD REBUILD.
//
// WHY THIS EXISTS. HouseProxyPatcher rewrites the 48 proxy PREFABS (in place, same GUIDs) and was the tool that
// first gave every proxy a ProxyPlanBlockerMesh. But a saved World scene already contains placed instances whose
// MeshColliders point at the per-proxy mesh sub-asset; a later plan change (interior walls, door side walls) is not
// in that mesh until it is rebuilt. Re-running HouseProxyPatcher only rewrites prefabs and replaces the sub-asset,
// which would orphan the colliders already in the open scene. This job instead rewrites the EXISTING sub-asset in
// place: every scene instance of that proxy shares the mesh object, so one rewrite updates all of them and no
// collider reference changes. Only proxies that have no plan blocker at all fall back to the prefab helper.
//
// NEVER SAVES THE SCENE. Re-emitting marks the open scene dirty; the user decides when to save. Mesh asset changes
// are persisted with AssetDatabase.SaveAssets, which never writes a scene.
//
// BOUNDED + IDEMPOTENT: one pass over the loaded HouseIdentity components (cap 6000, the live world has ~4.5k),
// each unique blocker mesh rewritten once, fallback rewrites capped at 128. A second run rewrites the same meshes.
// Output: artifacts/house-interior/apply/patch-scene.txt.
//
// PREFAB ENTRY (QueueFromPrefabs). The identical mesh sub-asset is reachable from the proxy PREFAB, so the same
// in-place rewrite needs no scene at all. It enumerates the proxy prefabs, reads each root's HouseIdentity plan
// exactly as the scene path does, and calls the SAME TryRebuildPlanBlockerInPlace helper on the prefab asset. That
// helper mutates only the existing Mesh (Clear/SetVertices/SetTriangles/RecalculateBounds/SetDirty); it creates no
// object and never saves the prefab, so the collider keeps pointing at the same object and the GUID/fileID placed
// instances use is unchanged. Each rewrite is checked after the fact too: the mesh's instance id must match and the
// collider must still reference that same object, or the prefab is reported failed. No scene is opened, loaded,
// dirtied or saved.
// Output: artifacts/house-interior/apply/patch-prefabs.txt.

#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;
using Zombera.World.City.Interiors;
using Object = UnityEngine.Object;

namespace Zombera.Editor
{
    public static class HouseProxyScenePatcher
    {
        private const string BlockerChildName = "ProxyShellBlocker";
        private const string PlanBlockerMeshName = "ProxyPlanBlockerMesh";
        private const string ApplyRelativeDir = "artifacts/house-interior/apply";
        private const string ReportFileName = "patch-scene.txt";
        private const string PrefabReportFileName = "patch-prefabs.txt";

        /// <summary>The live world measured 4,499 HouseIdentity components; this cap refuses rather than truncates.</summary>
        private const int MaxProxies = 6000;

        /// <summary>A proxy with no plan blocker is rebuilt through the prefab helper; keep that rare path bounded.</summary>
        private const int MaxFallbacks = 128;

        /// <summary>The proxy folder holds 48 prefabs; a larger list is refused rather than silently truncated.</summary>
        private const int MaxPrefabs = 64;

        /// <summary>HouseBlockerMeshBuilder writes 8 vertices per box; used only for the before/after report.</summary>
        private const int VerticesPerBlockerBox = 8;

        /// <summary>Queues the in-place scene patch as the "house proxy scene patch" job.</summary>
        public static string Queue() =>
            EditorJobQueue.TryBegin("house proxy scene patch", Run, out var error)
                ? "QUEUED -> " + ApplyRelativeDir + "/" + ReportFileName
                : "REFUSED: " + error;

        /// <summary>
        ///     Queues the scene-free equivalent: rewrites each proxy prefab's existing plan-blocker sub-asset in place.
        ///     The plan and the geometry builder are the ones the scene path uses; only the discovery differs.
        /// </summary>
        public static string QueueFromPrefabs() =>
            EditorJobQueue.TryBegin("house proxy prefab patch", RunFromPrefabs, out var error)
                ? "QUEUED -> " + ApplyRelativeDir + "/" + PrefabReportFileName
                : "REFUSED: " + error;

        [MenuItem("Tools/World/House Interiors/Re-emit Placed Proxy Blockers (No Scene Save)")]
        private static void MenuQueue() => Debug.Log("[HouseProxyScenePatcher] " + Queue());

        [MenuItem("Tools/World/House Interiors/Re-emit Prefab Proxy Blockers (Scene Free)")]
        private static void MenuQueueFromPrefabs() => Debug.Log("[HouseProxyScenePatcher] " + QueueFromPrefabs());

        private static EditorJobResult Run()
        {
            var startedUtc = DateTime.UtcNow;
            var scene = SceneManager.GetActiveScene();
            if (!scene.IsValid() || !scene.isLoaded)
                return EditorJobResult.Failure("no loaded active scene");

            var identities = Object.FindObjectsByType<HouseIdentity>(
                FindObjectsInactive.Include, FindObjectsSortMode.None);
            if (identities.Length > MaxProxies)
                return EditorJobResult.Failure("scene has " + identities.Length + " HouseIdentity components, cap " +
                                               MaxProxies);

            var helper = new StreamedCityProxyGeometryHelper(true);
            var totals = new PatchTotals { SceneName = scene.name };
            var rebuiltMeshes = new Dictionary<Mesh, HousePlanAsset>();
            for (var i = 0; i < identities.Length; i++)
            {
                try
                {
                    PatchIdentity(identities[i], helper, rebuiltMeshes, totals);
                }
                catch (Exception exception)
                {
                    totals.Failed++;
                    totals.Failures.Add((identities[i] != null ? identities[i].name : "null") + ": " +
                                        exception.GetType().Name + ": " + exception.Message);
                }
            }

            totals.ElapsedMs = (long)(DateTime.UtcNow - startedUtc).TotalMilliseconds;
            var details = BuildReport(totals);
            var wrote = TryWriteReport(details, out var reportPath);
            return BuildResult(totals, details, wrote, reportPath);
        }

        // ---------------------------------------------------------------- scene-free prefab path

        private static EditorJobResult RunFromPrefabs()
        {
            var startedUtc = DateTime.UtcNow;
            if (!AssetDatabase.IsValidFolder(HouseProxyPatcher.ProxyRoot))
                return EditorJobResult.Failure("proxy folder not found: " + HouseProxyPatcher.ProxyRoot);

            var paths = CollectProxyPrefabPaths();
            if (paths.Count > MaxPrefabs)
                return EditorJobResult.Failure(paths.Count + " proxy prefabs under " + HouseProxyPatcher.ProxyRoot +
                                               ", cap " + MaxPrefabs);

            var helper = new StreamedCityProxyGeometryHelper(true);
            var totals = new PatchTotals { Proxies = paths.Count };
            var report = new StringBuilder();
            for (var i = 0; i < paths.Count; i++)
                PatchPrefab(paths[i], helper, report, totals);

            AssetDatabase.SaveAssets();
            totals.ElapsedMs = (long)(DateTime.UtcNow - startedUtc).TotalMilliseconds;
            var details = BuildPrefabReport(report, totals);
            var wrote = TryWritePrefabReport(details, out var reportPath);
            return BuildResult(totals, details, wrote, reportPath);
        }

        private static void PatchPrefab(
            string proxyPath,
            StreamedCityProxyGeometryHelper helper,
            StringBuilder report,
            PatchTotals totals)
        {
            var name = Path.GetFileNameWithoutExtension(proxyPath);
            try
            {
                PatchLoadedPrefab(proxyPath, name, helper, report, totals);
            }
            catch (Exception exception)
            {
                totals.Failed++;
                totals.Failures.Add(name + ": " + exception.GetType().Name + ": " + exception.Message);
            }
        }

        private static void PatchLoadedPrefab(
            string proxyPath,
            string name,
            StreamedCityProxyGeometryHelper helper,
            StringBuilder report,
            PatchTotals totals)
        {
            var root = AssetDatabase.LoadAssetAtPath<GameObject>(proxyPath);
            if (root == null)
            {
                totals.Failed++;
                totals.Failures.Add(name + ": could not load prefab asset");
                return;
            }

            if (!TryGetPlanBlockerMesh(root, out var mesh))
            {
                totals.Skipped++;
                report.AppendLine(name + ": skipped (no " + PlanBlockerMeshName + " sub-asset)");
                return;
            }

            var meshPath = AssetDatabase.GetAssetPath(mesh);
            if (!AssetDatabase.IsSubAsset(mesh) || !IsProxyAssetPath(meshPath))
            {
                totals.Failed++;
                totals.Failures.Add(name + ": collider mesh '" + mesh.name + "' is not a " + PlanBlockerMeshName +
                                    " sub-asset under " + HouseProxyPatcher.ProxyRoot);
                return;
            }

            var instanceId = mesh.GetInstanceID();
            var boxesBefore = mesh.vertexCount / VerticesPerBlockerBox;
            if (!helper.TryRebuildPlanBlockerInPlace(root, out var reason))
            {
                totals.Failed++;
                totals.Failures.Add(name + ": " + reason);
                return;
            }

            // The helper mutates the mesh object; prove the prefab still points at that same object.
            if (mesh.GetInstanceID() != instanceId
                || !TryGetPlanBlockerMesh(root, out var meshAfter)
                || !ReferenceEquals(mesh, meshAfter))
            {
                totals.Failed++;
                totals.Failures.Add(name + ": mesh object was replaced (in-place guarantee violated)");
                return;
            }

            var boxesAfter = mesh.vertexCount / VerticesPerBlockerBox;
            totals.MeshesRebuilt++;
            totals.BoxesBefore += boxesBefore;
            totals.BoxesAfter += boxesAfter;
            totals.Vertices += mesh.vertexCount;
            report.AppendLine(name + " " + boxesBefore.ToString(CultureInfo.InvariantCulture) + "\u2192" +
                              boxesAfter.ToString(CultureInfo.InvariantCulture));
        }

        private static List<string> CollectProxyPrefabPaths()
        {
            var paths = new List<string>();
            var guids = AssetDatabase.FindAssets("t:Prefab", new[] { HouseProxyPatcher.ProxyRoot });
            for (var i = 0; i < guids.Length; i++)
            {
                var path = AssetDatabase.GUIDToAssetPath(guids[i]);
                if (path.EndsWith("_Proxy.prefab", StringComparison.OrdinalIgnoreCase)) paths.Add(path);
            }

            paths.Sort(StringComparer.OrdinalIgnoreCase);
            return paths;
        }

        private static bool IsProxyAssetPath(string path) =>
            !string.IsNullOrEmpty(path)
            && path.StartsWith(HouseProxyPatcher.ProxyRoot + "/", StringComparison.OrdinalIgnoreCase);

        private static string BuildPrefabReport(StringBuilder report, PatchTotals totals)
        {
            report.AppendLine("mode=prefabs (no scene opened, loaded, dirtied or saved)");
            report.AppendLine("proxyFolder=" + HouseProxyPatcher.ProxyRoot);
            report.AppendLine("prefabsScanned=" + totals.Proxies);
            report.AppendLine("planBlockersPatched=" + totals.MeshesRebuilt);
            report.AppendLine("skipped=" + totals.Skipped);
            report.AppendLine("failed=" + totals.Failed);
            report.AppendLine("boxesBeforeTotal=" + totals.BoxesBefore + " boxesAfterTotal=" + totals.BoxesAfter);
            report.AppendLine("verticesTotal=" + totals.Vertices);
            report.AppendLine("elapsedMs=" + totals.ElapsedMs.ToString(CultureInfo.InvariantCulture));
            report.AppendLine("sceneSaved=no (this job never touches a scene)");
            for (var i = 0; i < totals.Failures.Count; i++) report.AppendLine("FAILED " + totals.Failures[i]);
            return report.ToString().TrimEnd();
        }

        private static void PatchIdentity(
            HouseIdentity identity,
            StreamedCityProxyGeometryHelper helper,
            Dictionary<Mesh, HousePlanAsset> rebuiltMeshes,
            PatchTotals totals)
        {
            if (identity == null)
            {
                totals.Skipped++;
                return;
            }

            var root = identity.gameObject;
            if (!IsPlacedProxy(root.name))
            {
                totals.Skipped++;
                return;
            }

            totals.Proxies++;
            if (TryGetPlanBlockerMesh(root, out var mesh))
            {
                PatchSharedMesh(identity, helper, mesh, rebuiltMeshes, totals);
                return;
            }

            PatchFallback(identity, helper, totals);
        }

        private static void PatchSharedMesh(
            HouseIdentity identity,
            StreamedCityProxyGeometryHelper helper,
            Mesh mesh,
            Dictionary<Mesh, HousePlanAsset> rebuiltMeshes,
            PatchTotals totals)
        {
            if (rebuiltMeshes.TryGetValue(mesh, out var plan))
            {
                if (ReferenceEquals(plan, identity.Plan))
                {
                    totals.ReusedInstances++;
                    return;
                }

                totals.Failed++;
                totals.Failures.Add(identity.name + ": plan blocker mesh shared by two plans");
                return;
            }

            if (!helper.TryRebuildPlanBlockerInPlace(identity.gameObject, out var reason))
            {
                totals.Failed++;
                totals.Failures.Add(identity.name + ": " + reason);
                return;
            }

            rebuiltMeshes[mesh] = identity.Plan;
            AssetDatabase.SaveAssetIfDirty(mesh);
            totals.MeshesRebuilt++;
            totals.Vertices += mesh.vertexCount;
        }

        private static void PatchFallback(
            HouseIdentity identity, StreamedCityProxyGeometryHelper helper, PatchTotals totals)
        {
            if (totals.Fallbacks >= MaxFallbacks)
            {
                totals.Failed++;
                totals.Failures.Add(identity.name + ": fallback cap " + MaxFallbacks + " reached");
                return;
            }

            totals.Fallbacks++;
            if (helper.EnsureProxyShellBlocker(identity.gameObject, out var reason)) return;

            totals.Failed++;
            totals.Failures.Add(identity.name + ": " + reason);
        }

        private static bool IsPlacedProxy(string objectName) =>
            !string.IsNullOrEmpty(objectName)
            && objectName.IndexOf("_Proxy", StringComparison.Ordinal) >= 0;

        private static bool TryGetPlanBlockerMesh(GameObject root, out Mesh mesh)
        {
            mesh = null;
            var child = root.transform.Find(BlockerChildName);
            if (child == null) return false;

            var collider = child.GetComponent<MeshCollider>();
            if (collider == null || collider.sharedMesh == null) return false;
            if (collider.sharedMesh.name != PlanBlockerMeshName) return false;

            mesh = collider.sharedMesh;
            return true;
        }

        private static string BuildReport(PatchTotals totals)
        {
            var builder = new StringBuilder();
            builder.AppendLine("scene=" + totals.SceneName);
            builder.AppendLine("proxies=" + totals.Proxies);
            builder.AppendLine("meshesRebuilt=" + totals.MeshesRebuilt);
            builder.AppendLine("reusedInstances=" + totals.ReusedInstances);
            builder.AppendLine("fallbacks=" + totals.Fallbacks);
            builder.AppendLine("skipped=" + totals.Skipped);
            builder.AppendLine("failed=" + totals.Failed);
            builder.AppendLine("verticesTotal=" + totals.Vertices);
            builder.AppendLine("elapsedMs=" + totals.ElapsedMs.ToString(CultureInfo.InvariantCulture));
            builder.AppendLine("sceneSaved=no (the user saves; this job never writes a scene)");
            for (var i = 0; i < totals.Failures.Count; i++) builder.AppendLine("FAILED " + totals.Failures[i]);
            return builder.ToString().TrimEnd();
        }

        private static EditorJobResult BuildResult(
            PatchTotals totals, string details, bool wrote, string reportPath)
        {
            if (totals.Failed > 0)
                return EditorJobResult.Failure(totals.Failed + " proxy(ies) failed", details);
            if (!wrote)
                return EditorJobResult.Failure("could not write " + reportPath, details);
            return EditorJobResult.Success(details);
        }

        private static bool TryWriteReport(string text, out string path) =>
            TryWriteReport(text, ReportFileName, out path);

        private static bool TryWritePrefabReport(string text, out string path) =>
            TryWriteReport(text, PrefabReportFileName, out path);

        private static bool TryWriteReport(string text, string fileName, out string path)
        {
            path = ResolveApplyPath(fileName);
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path) ?? ".");
                File.WriteAllText(path, text + "\n");
                return true;
            }
            catch (Exception exception)
            {
                Debug.LogWarning("[HouseProxyScenePatcher] could not write " + path + ": " + exception.Message);
                return false;
            }
        }

        private static string ResolveApplyPath(string fileName)
        {
            var parent = Directory.GetParent(Application.dataPath);
            var root = parent != null ? parent.FullName : Application.dataPath;
            return Path.Combine(root, ApplyRelativeDir, fileName);
        }

        private sealed class PatchTotals
        {
            internal string SceneName;
            internal int Proxies;
            internal int MeshesRebuilt;
            internal int ReusedInstances;
            internal int Fallbacks;
            internal int Skipped;
            internal int Failed;
            internal int Vertices;
            internal int BoxesBefore;
            internal int BoxesAfter;
            internal long ElapsedMs;
            internal readonly List<string> Failures = new();
        }
    }
}
#endif
