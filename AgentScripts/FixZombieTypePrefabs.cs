using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEngine;

/// <summary>
///     Reconnects every <c>ZT_*.asset</c> ZombieType to its zombie prefab.
/// </summary>
/// <remarks>
///     <para>
///         <b>What broke.</b> A <c>ZombieType.prefab</c> field stores an <c>Object</c> reference to a
///         <b>GameObject inside</b> the prefab: <c>{fileID: 5931227750658003743, guid: 7053749d..., type: 3}</c>.
///         The GUID still resolves - the prefab assets kept their GUIDs - but the fileID named the ROOT
///         GameObject of the old, fully-inlined prefab. The rebuilt prefabs contain the retopo FBX as a
///         nested prefab instance instead, so their hierarchy is laid out differently and that fileID no
///         longer exists. All ten ZombieTypes came back with a missing prefab.
///     </para>
///     <para>
///         <b>The fix is the ROOT GameObject's local id in the CURRENT prefab</b>, which is exactly what
///         <c>AssetDatabase.TryGetGUIDAndLocalFileIdentifier</c> returns. Reading it from Unity avoids
///         parsing prefab YAML by hand - which was the first attempt, and it silently found nothing because
///         <c>m_Father</c> lives in the Transform block that follows the GameObject block it was scanning.
///     </para>
///     <para>
///         <b>Scene instances were never affected.</b> A scene holding a prefab instance serialises
///         <c>m_SourcePrefab: {fileID: 100100000, guid: ...}</c> - the asset's main object, not the root
///         GameObject - so those references survived. Only ScriptableObject fields that hold a GameObject
///         broke, which is why the damage is confined to the ZombieType assets.
///     </para>
/// </remarks>
public static class FixZombieTypePrefabs
{
    public static string Run()
    {
        var sb = new StringBuilder(4096);

        // Every prefab that a ZombieType might point at, keyed by GUID.
        var prefabByGuid = new Dictionary<string, GameObject>();
        foreach (var guid in AssetDatabase.FindAssets("t:Prefab", new[] { "Assets/01_Game/04_Zombies" }))
        {
            var path = AssetDatabase.GUIDToAssetPath(guid);
            if (!Path.GetFileName(path).StartsWith("Zombie_"))
                continue;
            var go = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            if (go != null)
                prefabByGuid[guid] = go;
        }

        sb.AppendLine($"zombie prefabs found: {prefabByGuid.Count}");
        foreach (var kv in prefabByGuid)
        {
            AssetDatabase.TryGetGUIDAndLocalFileIdentifier(kv.Value, out _, out long localId);
            sb.AppendLine($"    {kv.Value.name,-32} guid={kv.Key} rootFileID={localId}");
        }

        // Match each ZT_*.asset's prefab field by the GUID already stored in it, then rewrite the fileID.
        var fixedCount = 0;
        foreach (var guid in AssetDatabase.FindAssets("t:ScriptableObject", new[] { "Assets/01_Game/04_Zombies" }))
        {
            var path = AssetDatabase.GUIDToAssetPath(guid);
            if (!Path.GetFileName(path).StartsWith("ZT_"))
                continue;

            var so = AssetDatabase.LoadAssetAtPath<ScriptableObject>(path);
            if (so == null)
                continue;

            var serialized = new SerializedObject(so);
            var prop = serialized.FindProperty("prefab");
            if (prop == null)
            {
                sb.AppendLine($"  [SKIP] {so.name}: no 'prefab' field");
                continue;
            }

            var current = prop.objectReferenceValue as GameObject;
            if (current != null)
            {
                sb.AppendLine($"  ok     {so.name,-28} already -> {current.name}");
                continue;
            }

            // The stored GUID survives even when the fileID does not, so read it straight from the YAML.
            var text = File.ReadAllText(path);
            var m = System.Text.RegularExpressions.Regex.Match(
                text, @"prefab: \{fileID: -?\d+, guid: ([0-9a-f]{32}), type: 3\}");
            if (!m.Success || !prefabByGuid.TryGetValue(m.Groups[1].Value, out var target))
            {
                sb.AppendLine($"  [SKIP] {so.name,-28} guid {(m.Success ? m.Groups[1].Value : "?")} " +
                              "does not match a zombie prefab");
                continue;
            }

            prop.objectReferenceValue = target;
            serialized.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(so);
            fixedCount++;
            sb.AppendLine($"  FIXED  {so.name,-28} -> {target.name}");
        }

        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();
        sb.AppendLine($"reconnected {fixedCount} ZombieType asset(s)");

        // Verify: reload from disk and confirm nothing is missing any more.
        sb.AppendLine();
        sb.AppendLine("=== verification ===");
        var stillBroken = 0;
        foreach (var guid in AssetDatabase.FindAssets("t:ScriptableObject", new[] { "Assets/01_Game/04_Zombies" }))
        {
            var path = AssetDatabase.GUIDToAssetPath(guid);
            if (!Path.GetFileName(path).StartsWith("ZT_"))
                continue;
            var so = AssetDatabase.LoadAssetAtPath<ScriptableObject>(path);
            var serialized = new SerializedObject(so);
            var prop = serialized.FindProperty("prefab");
            var ok = prop.objectReferenceValue != null;
            if (!ok)
                stillBroken++;
            sb.AppendLine($"  {(ok ? "OK  " : "FAIL")} {so.name,-28} prefab=" +
                          $"{(ok ? ((GameObject)prop.objectReferenceValue).name : "<MISSING>")}");
        }

        sb.AppendLine($"broken: {stillBroken}");
        Debug.Log(sb.ToString());
        return sb.ToString();
    }
}
