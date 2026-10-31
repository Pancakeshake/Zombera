#if UNITY_EDITOR
// HouseBakeStepProof.cs - slot glue for overlay-32's bake step; run one entry per `unity command run_script`.
// Entries: EnsureNoOp, RemoveOne, RemoveAllForOne, BakePlan, BakeProxy, Verify (read-only). No state carries over.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using UnityEditor;
using UnityEngine;
using Zombera.Interiors;
using Zombera.World.City;
using Zombera.World.City.Editor.Interiors;
using Zombera.World.City.Interiors;
using Zombera.World.CityPipeline.WorldBuilder.Stages;

public static class HouseBakeStepProof
{
    private const string SourcePath = "Assets/02_Shared/Prefabs/Building/Buildings_Modular_Complete/Residential/5x4/Residential_1_Bedroom_5x4_2.prefab";
    private const string CatalogPath = "Assets/Resources/World/StreamedCityCatalog.asset";
    private const string ResultPath = "A:/Zombera/artifacts/house-interior/apply/bake-step-proof/result.txt";
    private static string HouseName => Path.GetFileNameWithoutExtension(SourcePath);

    public static string EnsureNoOp() => Report("ensure=" + Ensure(false) + " | proxies=" + Ensure(true));
    public static string BakePlan() => Report(Ensure(false));
    public static string BakeProxy() => Report(Ensure(true));

    /// <summary>Deletes the plan and proxy prefab only; chunks and the mesh bundle stay as a partial set.</summary>
    public static string RemoveOne()
    {
        if (!TryResolvePinned(out _, out var plan, out var proxy))
            return Report("REFUSED: pinned plan/proxy did not resolve to _Plan.asset/_Proxy.prefab");
        AssetDatabase.DeleteAsset(plan);
        AssetDatabase.DeleteAsset(proxy);
        return Report("deleted " + plan + " planGuid='" + AssetDatabase.AssetPathToGUID(plan)
                      + "' | " + proxy + " proxyGuid='" + AssetDatabase.AssetPathToGUID(proxy) + "'");
    }

    /// <summary>One house's fresh-checkout state: plan, proxy, chunks and the proxy mesh bundle all gone.</summary>
    public static string RemoveAllForOne()
    {
        if (!TryResolvePinned(out _, out var plan, out var proxy))
            return Report("REFUSED: pinned plan/proxy did not resolve to _Plan.asset/_Proxy.prefab");
        var house = Path.GetFileName(plan).Replace("_Plan.asset", string.Empty);
        var paths = new List<string> { plan, proxy };
        paths.AddRange(HouseFiles(Path.GetDirectoryName(plan)?.Replace('\\', '/'), house));
        paths.Add(proxy.Substring(0, proxy.Length - ".prefab".Length) + "_ProxyMeshes.asset");
        var deleted = new List<string>();
        foreach (var path in paths)
            if (AssetDatabase.DeleteAsset(path)) deleted.Add(path);
        return Report("deleted " + string.Join(" | ", deleted)
                      + " | planGuid='" + AssetDatabase.AssetPathToGUID(plan)
                      + "' proxyGuid='" + AssetDatabase.AssetPathToGUID(proxy) + "'");
    }

    /// <summary>Read-only; one PASS/FAIL line per required fact, appended verbatim.</summary>
    public static string Verify()
    {
        if (!TryResolvePinned(out var row, out var planPath, out var proxyPath))
            return Report("FAIL pinned row did not resolve to _Plan.asset/_Proxy.prefab");
        var plan = AssetDatabase.LoadAssetAtPath<HousePlanAsset>(planPath);
        var proxy = AssetDatabase.LoadAssetAtPath<GameObject>(proxyPath);
        var planStale = HousePlanBaker.CheckFreshness().Count;
        var proxyStale = ProxyStaleCount();
        return Report(string.Join("\n", new[]
        {
            Check("planGuid", AssetDatabase.AssetPathToGUID(planPath) == row.PlanGuid, row.PlanGuid),
            Check("planChunks", plan != null && HasChunks(plan), "storeys=" + (plan?.StoreyChunks.Count ?? -1)),
            Check("sourcePlan", SourcePlanResolves(plan), SourcePath),
            Check("proxyGuid", AssetDatabase.AssetPathToGUID(proxyPath) == row.ProxyGuid, row.ProxyGuid),
            Check("proxyRootFileId", ProxyRootMatches(proxy, row), row.ProxyRootFileId.ToString()),
            Check("proxyContent", HasContent(proxy), "children=" + (proxy?.transform.childCount ?? -1)),
            Check("planFresh", planStale == 0, "stale=" + planStale),
            Check("proxyFresh", proxyStale == 0, "stale=" + proxyStale),
            Check("catalog", CatalogEntryMatches(proxyPath), proxyPath)
        }));
    }

    private static string Ensure(bool proxies)
    {
        var hook = proxies ? HouseChunkPipelineHook.EnsureProxies : HouseChunkPipelineHook.Ensure;
        return hook != null ? hook() : (proxies ? "EnsureProxies=null" : "Ensure=null");
    }

    /// <summary>The row is read from the table every call; no pinned value is a constant here.</summary>
    private static bool TryReadRow(out HouseBakeGuidRow row)
    {
        row = null;
        var path = Path.Combine(ProjectRoot(), "tools/house-bake/pinned-guids.tsv");
        if (!File.Exists(path)) return false;
        var rows = HouseBakeGuidTable.Parse(File.ReadAllLines(path), out var error);
        if (rows == null || !string.IsNullOrEmpty(error)) return false;
        row = rows.Values.FirstOrDefault(r => string.Equals(r.Name, HouseName, StringComparison.Ordinal));
        return row != null;
    }

    private static bool TryResolvePinned(out HouseBakeGuidRow row, out string plan, out string proxy)
    {
        plan = proxy = null;
        if (!TryReadRow(out row)) return false;
        plan = AssetDatabase.GUIDToAssetPath(row.PlanGuid);
        proxy = AssetDatabase.GUIDToAssetPath(row.ProxyGuid);
        return plan.EndsWith("_Plan.asset", StringComparison.Ordinal)
               && proxy.EndsWith("_Proxy.prefab", StringComparison.Ordinal);
    }

    private static IEnumerable<string> HouseFiles(string folder, string house)
    {
        if (string.IsNullOrEmpty(folder)) return Array.Empty<string>();
        var files = Directory.GetFiles(folder, house + "_S*.prefab")
            .Select(f => folder + "/" + Path.GetFileName(f)).ToList();
        var roof = folder + "/" + house + "_Roof.prefab";
        if (File.Exists(roof)) files.Add(roof);
        return files;
    }

    private static bool HasChunks(HousePlanAsset plan) =>
        HouseChunkFreshness.HasChunks(plan.RoofChunk != null, plan.StoreyChunks.Count,
            i => plan.StoreyChunks[i] != null);

    private static bool SourcePlanResolves(HousePlanAsset plan) =>
        plan != null && AssetDatabase.LoadAssetAtPath<GameObject>(SourcePath)?.GetComponent<HouseIdentity>()?.Plan == plan;

    private static bool ProxyRootMatches(GameObject proxy, HouseBakeGuidRow row) =>
        proxy != null && AssetDatabase.TryGetGUIDAndLocalFileIdentifier(proxy, out var guid, out var fileId)
        && guid == row.ProxyGuid && fileId == row.ProxyRootFileId;

    private static bool HasContent(GameObject proxy) =>
        proxy != null && (proxy.transform.childCount > 1
            || proxy.GetComponentsInChildren<MeshFilter>(true).Any(f => f.sharedMesh != null));

    /// <summary>CheckProxyFreshness is public on an internal class; this is how HouseFreshnessProbe reads it.</summary>
    private static int ProxyStaleCount()
    {
        var type = Type.GetType("Zombera.Editor.BuildingProxyBaker, Zombera.Editor", false);
        var method = type?.GetMethod("CheckProxyFreshness", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
        return (method?.Invoke(null, null) as System.Collections.ICollection)?.Count ?? -1;
    }

    private static bool CatalogEntryMatches(string proxyPath)
    {
        var catalog = AssetDatabase.LoadAssetAtPath<StreamedCityCatalog>(CatalogPath);
        var entry = catalog?.Entries.FirstOrDefault(e => e?.prefab != null && AssetDatabase.GetAssetPath(e.prefab) == SourcePath);
        return entry?.proxyPrefab != null && AssetDatabase.GetAssetPath(entry.proxyPrefab) == proxyPath
               && entry.proxyPrefab.name == Path.GetFileNameWithoutExtension(proxyPath);
    }

    private static string Check(string label, bool pass, string detail) => (pass ? "PASS " : "FAIL ") + label + " " + detail;

    private static string ProjectRoot() => Directory.GetParent(Application.dataPath)?.FullName ?? Application.dataPath;

    private static string Report(string text)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(ResultPath) ?? ".");
        File.AppendAllText(ResultPath, text + "\n");
        return text;
    }
}
#endif
