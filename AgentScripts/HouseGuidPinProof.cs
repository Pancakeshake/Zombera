#if UNITY_EDITOR
// Run with: unity command run_script --file AgentScripts/HouseGuidPinProof.cs --entry HouseGuidPinProof.Run
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;
using Zombera.World.City.Interiors;
using Zombera.World.CityPipeline.WorldBuilder.Views;

public static class HouseGuidPinProof
{
    private const string Folder = "Assets/_HouseGuidPinProof";
    private const string ResultPath = "A:/Zombera/artifacts/house-interior/apply/guid-pin-proof/result.txt";
    private const string TablePath = "A:/Zombera/tools/house-bake/pinned-guids.tsv";
    private const string PlanScriptGuid = "8970ae97225e10a4588c85aa921b581b";
    public static string Run()
    {
        if (AssetDatabase.IsValidFolder(Folder) || Directory.Exists(Folder))
            return "REFUSED: " + Folder + " already exists";
        var report = new StringBuilder();
        var planGuid = Guid.NewGuid().ToString("N"); var proxyGuid = Guid.NewGuid().ToString("N");
        var rootId = NewFileId();
        var planPath = Folder + "/Plan_Proof.asset"; var proxyPath = Folder + "/Proxy_Proof.prefab";
        var holderPath = Folder + "/Holder_Proof.prefab";
        Directory.CreateDirectory(Path.GetDirectoryName(ResultPath));
        File.WriteAllText(ResultPath, string.Empty, new UTF8Encoding(false));
        Step(report, "0", Step0);
        try
        {
            Directory.CreateDirectory(Folder);
            Step(report, "1", () => Step1(holderPath, planGuid, proxyGuid, rootId));
            Step(report, "2", () => Step2(planPath, proxyPath, planGuid, proxyGuid, rootId));
            Step(report, "3", () => Step3(holderPath));
            Step(report, "4", () => Step4(holderPath, planPath, proxyPath, planGuid, proxyGuid, rootId));
        }
        finally
        {
            if (AssetDatabase.IsValidFolder(Folder) || Directory.Exists(Folder)) AssetDatabase.DeleteAsset(Folder);
            Step(report, "5", () => Pass("proof folder and its .meta are gone",
                !Directory.Exists(Folder) && !File.Exists(Folder + ".meta") && !AssetDatabase.IsValidFolder(Folder)));
        }
        return report.ToString();
    }
    // Read-only: every pinned plan/proxy must resolve and the proxy root fileID must be the one CheckExisting
    // reads. A failure here must not skip steps 1-5, which answer a different question.
    private static string Step0()
    {
        string[] lines;
        try { lines = File.ReadAllLines(TablePath); }
        catch (Exception exception) { return "FAIL real rows=0 ok=0 | " + exception.Message; }
        var rows = 0; var ok = 0;
        var failures = new List<string>();
        for (var i = 1; i < lines.Length; i++)
        {
            var line = lines[i].TrimEnd('\r');
            if (line.Length == 0) continue;
            var parts = line.Split('\t');
            rows++;
            var problem = parts.Length != 5 ? "columns=" + parts.Length : RealRowProblem(parts);
            if (problem == null) ok++; else if (failures.Count < 3) failures.Add(problem);
        }
        var text = "real rows=" + rows + " ok=" + ok;
        return failures.Count == 0 ? "PASS " + text : "FAIL " + text + " | " + string.Join("; ", failures);
    }
    private static string RealRowProblem(string[] parts)
    {
        if (!long.TryParse(parts[4], NumberStyles.Integer, CultureInfo.InvariantCulture, out var rootId)) return parts[1] + ": bad fileID";
        var planPath = AssetDatabase.GUIDToAssetPath(parts[2]);
        if (string.IsNullOrEmpty(planPath) || !planPath.EndsWith("_Plan.asset", StringComparison.Ordinal)) return parts[1] + ": plan path=" + (planPath ?? "<none>");
        var proxyPath = AssetDatabase.GUIDToAssetPath(parts[3]);
        if (string.IsNullOrEmpty(proxyPath) || !proxyPath.EndsWith("_Proxy.prefab", StringComparison.Ordinal)) return parts[1] + ": proxy path=" + (proxyPath ?? "<none>");
        var root = AssetDatabase.LoadAssetAtPath<GameObject>(proxyPath);
        if (root == null) return parts[1] + ": proxy root did not load";
        if (!AssetDatabase.TryGetGUIDAndLocalFileIdentifier(root, out _, out var fileId)) return parts[1] + ": root fileID unreadable";
        return fileId == rootId ? null : parts[1] + ": root fileID=" + fileId + " pinned=" + rootId;
    }
    private static string Step1(string holderPath, string planGuid, string proxyGuid, long rootId)
    {
        var holder = new GameObject("Holder_Proof"); holder.SetActive(false);
        try
        {
            holder.AddComponent<HouseIdentity>(); holder.AddComponent<WorldBuildingView>();
            PrefabUtility.SaveAsPrefabAsset(holder, holderPath);
        }
        finally { UnityEngine.Object.DestroyImmediate(holder); }
        var text = File.ReadAllText(holderPath)
            .Replace("  _plan: {fileID: 0}", "  _plan: {fileID: 11400000, guid: " + planGuid + ", type: 2}")
            .Replace("  _sourcePrefab: {fileID: 0}",
                "  _sourcePrefab: {fileID: " + rootId + ", guid: " + proxyGuid + ", type: 3}");
        WriteUtf8(holderPath, text);
        AssetDatabase.Refresh();
        var ok = TryReadHolder(holderPath, out var plan, out var proxy);
        return Pass("holder _plan and proxy reference dangle before the shells exist",
            text.Contains(planGuid) && text.Contains(proxyGuid) && ok && plan == null && proxy == null);
    }
    private static string Step2(
        string planPath, string proxyPath, string planGuid, string proxyGuid, long rootId)
    {
        WriteUtf8(planPath, PlanShell("Plan_Proof", PlanScriptGuid));
        WriteUtf8(planPath + ".meta", PlanMeta(planGuid));
        WriteUtf8(proxyPath, ProxyShell("Proxy_Proof", rootId, NextFileId(rootId)));
        WriteUtf8(proxyPath + ".meta", ProxyMeta(proxyGuid));
        AssetDatabase.Refresh();
        var guidOk = AssetDatabase.AssetPathToGUID(planPath) == planGuid && AssetDatabase.AssetPathToGUID(proxyPath) == proxyGuid;
        var idOk = TryGetRootId(proxyPath, out var id) && id == rootId;
        return Pass("shell GUIDs are pinned and the proxy root fileID=" + rootId, guidOk && idOk);
    }
    private static string Step3(string holderPath)
    {
        AssetDatabase.ImportAsset(holderPath, ImportAssetOptions.ForceUpdate);
        var ok = TryReadHolder(holderPath, out var plan, out var proxy) && plan != null && proxy != null;
        return Pass("holder _plan resolves to the plan shell and the proxy reference to its root", ok);
    }
    private static string Step4(
        string holderPath, string planPath, string proxyPath, string planGuid, string proxyGuid, long rootId)
    {
        FillPlan(planPath); FillProxy(proxyPath);
        var planKept = AssetDatabase.AssetPathToGUID(planPath) == planGuid;
        var proxyKept = AssetDatabase.AssetPathToGUID(proxyPath) == proxyGuid;
        var rootKept = TryGetRootId(proxyPath, out var id) && id == rootId;
        AssetDatabase.ImportAsset(holderPath, ImportAssetOptions.ForceUpdate);
        var resolves = TryReadHolder(holderPath, out var plan, out var proxy) && plan != null && proxy != null;
        return Pass("in-place fill keeps both GUIDs and root fileID=" + rootId, planKept && proxyKept && rootKept && resolves);
    }
    private static void FillPlan(string planPath)
    {
        var plan = AssetDatabase.LoadAssetAtPath<HousePlanAsset>(planPath);
        if (plan == null) throw new InvalidOperationException("plan shell did not load: " + planPath);
        var serialized = new SerializedObject(plan);
        serialized.FindProperty("_archetypeKey").stringValue = "GuidPinProof";
        serialized.FindProperty("_storeyChunks").arraySize = 0;
        serialized.FindProperty("_roofChunk").objectReferenceValue = null;
        serialized.FindProperty("_chunkWeights").arraySize = 0;
        serialized.ApplyModifiedPropertiesWithoutUndo();
        EditorUtility.SetDirty(plan); AssetDatabase.SaveAssetIfDirty(plan);
    }
    private static void FillProxy(string proxyPath)
    {
        var built = new GameObject("Proxy_Proof"); built.SetActive(false);
        try
        {
            var child = new GameObject("Child"); child.transform.SetParent(built.transform, false);
            PrefabUtility.SaveAsPrefabAsset(built, proxyPath);
        }
        finally { UnityEngine.Object.DestroyImmediate(built); }
    }
    private static bool TryReadHolder(string holderPath, out HousePlanAsset plan, out GameObject proxy)
    {
        plan = null; proxy = null;
        var holder = AssetDatabase.LoadAssetAtPath<GameObject>(holderPath);
        if (holder == null) return false;
        var identity = holder.GetComponent<HouseIdentity>(); var view = holder.GetComponent<WorldBuildingView>();
        if (identity == null || view == null) return false;
        plan = identity.Plan; proxy = view.SourcePrefab;
        return true;
    }
    private static bool TryGetRootId(string assetPath, out long fileId)
    {
        fileId = 0;
        var root = AssetDatabase.LoadAssetAtPath<GameObject>(assetPath);
        return root != null && AssetDatabase.TryGetGUIDAndLocalFileIdentifier(root, out _, out fileId);
    }
    private static string PlanShell(string name, string scriptGuid) =>
        "%YAML 1.1\n%TAG !u! tag:unity3d.com,2011:\n--- !u!114 &11400000\nMonoBehaviour:\n"
        + "  m_ObjectHideFlags: 0\n  m_CorrespondingSourceObject: {fileID: 0}\n  m_PrefabInstance: {fileID: 0}\n  m_PrefabAsset: {fileID: 0}\n  m_GameObject: {fileID: 0}\n  m_Enabled: 1\n  m_EditorHideFlags: 0\n"
        + "  m_Script: {fileID: 11500000, guid: " + scriptGuid + ", type: 3}\n  m_Name: " + name + "\n  m_EditorClassIdentifier: Zombera.World.City::Zombera.World.City.Interiors.HousePlanAsset\n";
    private static string PlanMeta(string guid) =>
        "fileFormatVersion: 2\nguid: " + guid
        + "\nNativeFormatImporter:\n  externalObjects: {}\n  mainObjectFileID: 11400000\n  userData: \n  assetBundleName: \n  assetBundleVariant: \n";
    private static string ProxyShell(string name, long rootId, long transformId) =>
        "%YAML 1.1\n%TAG !u! tag:unity3d.com,2011:\n--- !u!1 &" + rootId + "\nGameObject:\n"
        + "  m_ObjectHideFlags: 0\n  m_CorrespondingSourceObject: {fileID: 0}\n  m_PrefabInstance: {fileID: 0}\n  m_PrefabAsset: {fileID: 0}\n  serializedVersion: 6\n  m_Component:\n  - component: {fileID: " + transformId + "}\n"
        + "  m_Layer: 0\n  m_Name: " + name + "\n  m_TagString: Untagged\n  m_Icon: {fileID: 0}\n  m_NavMeshLayer: 0\n  m_StaticEditorFlags: 0\n  m_IsActive: 1\n"
        + "--- !u!4 &" + transformId + "\nTransform:\n  m_ObjectHideFlags: 0\n  m_CorrespondingSourceObject: {fileID: 0}\n  m_PrefabInstance: {fileID: 0}\n  m_PrefabAsset: {fileID: 0}\n  m_GameObject: {fileID: " + rootId + "}\n  serializedVersion: 2\n"
        + "  m_LocalRotation: {x: 0, y: 0, z: 0, w: 1}\n  m_LocalPosition: {x: 0, y: 0, z: 0}\n  m_LocalScale: {x: 1, y: 1, z: 1}\n  m_ConstrainProportionsScale: 0\n  m_Children: []\n  m_Father: {fileID: 0}\n  m_LocalEulerAnglesHint: {x: 0, y: 0, z: 0}\n";
    private static string ProxyMeta(string guid) =>
        "fileFormatVersion: 2\nguid: " + guid
        + "\nPrefabImporter:\n  externalObjects: {}\n  userData: \n  assetBundleName: \n  assetBundleVariant: \n";
    private static void Step(StringBuilder report, string number, Func<string> body)
    {
        string line;
        try { line = number + " " + body(); }
        catch (Exception exception) { line = number + " FAIL " + exception.GetType().Name + ": " + exception.Message; }
        report.Append(line).Append('\n');
        File.AppendAllText(ResultPath, line + "\n", new UTF8Encoding(false));
    }
    private static string Pass(string what, bool ok) => (ok ? "PASS " : "FAIL ") + what;
    private static void WriteUtf8(string path, string text) => File.WriteAllText(path, text, new UTF8Encoding(false));
    private static long NewFileId()
    {
        var value = BitConverter.ToInt64(Guid.NewGuid().ToByteArray(), 0) & 0x7FFFFFFFFFFFFFFF;
        return value < 1000000 ? value + 1000000 : value;
    }
    private static long NextFileId(long rootFileId) => rootFileId == long.MaxValue ? rootFileId - 1 : rootFileId + 1;
}
#endif
