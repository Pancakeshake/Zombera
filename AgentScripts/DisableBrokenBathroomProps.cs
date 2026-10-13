// Disables the bathroom prop variants whose own geometry sits tens of metres from their origin.
//
// MEASURED, NOT ASSUMED: every prefab's renderers were instanced at the origin and their bounds compared with
// what the palette stored — 0 of 49 entries disagree. So the palette is telling the truth about the prefabs, and
// six TissueHanger prefabs really do carry their geometry ~47 m from their pivot. The placer seats the geometry,
// so it faithfully puts those pivots tens of metres outside the room, and one such prop consumes the whole wall
// run and takes the accessories with it.
//
// Disabling is reversible and is the smallest correct change: the alternative is re-exporting the meshes with
// their origins at the wall plate.
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;
using Zombera.Editor;

public static class DisableBrokenBathroomProps
{
    /// <summary>
    ///     How far a prop's geometry may sit from its own pivot before it is unusable as a placed module.
    /// </summary>
    /// <remarks>
    ///     Generous by design: a bath is 0.75 m and a vanity 0.52 m, so anything past a metre is not "a big prop",
    ///     it is a broken pivot. The six offenders measure 47 m.
    /// </remarks>
    private const float MaxReach = 3f;

    private const string PalettePath =
        "Assets/02_Shared/ScriptableObjects/Buildings/Props/Bathroom_RoomPropPalette.asset";

    public static void Run()
    {
        var sb = new StringBuilder();
        var palette = AssetDatabase.LoadAssetAtPath<RoomPropPalette>(PalettePath);
        if (palette == null)
        {
            Write(sb.AppendLine("no palette at " + PalettePath));
            return;
        }

        // The palette's own entries, so a disable is written back to the asset rather than to a copy.
        var so = new SerializedObject(palette);
        var entries = so.FindProperty("entries");
        if (entries == null || !entries.isArray)
        {
            Write(sb.AppendLine("palette has no 'entries' array"));
            return;
        }

        sb.AppendLine($"palette '{palette.name}'  entries={entries.arraySize}");
        sb.AppendLine($"disabled before = {CountDisabled(entries)}");
        sb.AppendLine();

        var changed = 0;
        var preview = UnityEditor.SceneManagement.EditorSceneManager.NewPreviewScene();

        try
        {
            for (var i = 0; i < entries.arraySize; i++)
            {
                var entry = entries.GetArrayElementAtIndex(i);
                var nameProp = entry.FindPropertyRelative("prefabName");
                var guidProp = entry.FindPropertyRelative("guid");
                var enabledProp = entry.FindPropertyRelative("enabled");

                if (nameProp == null || enabledProp == null)
                    continue;

                var name = nameProp.stringValue;
                var guid = guidProp?.stringValue;

                var prefab = RoomPropPlacementTool.ResolveProp(palette, name, guid);
                if (prefab == null)
                {
                    sb.AppendLine($"  {name,-26} UNRESOLVED — left as it is");
                    continue;
                }

                var reach = MeasureReach(prefab);
                if (reach <= MaxReach)
                    continue;

                sb.AppendLine($"  {name,-26} reach={reach,8:F2} m  enabled {enabledProp.boolValue} -> false");

                if (!enabledProp.boolValue)
                    continue;

                enabledProp.boolValue = false;
                changed++;
            }
        }
        finally
        {
            UnityEditor.SceneManagement.EditorSceneManager.ClosePreviewScene(preview);
        }

        if (changed > 0)
        {
            so.ApplyModifiedProperties();
            EditorUtility.SetDirty(palette);
            AssetDatabase.SaveAssets();
        }

        sb.AppendLine();
        sb.AppendLine($"newly disabled = {changed}");
        sb.AppendLine($"disabled after  = {CountDisabled(entries)} of {entries.arraySize}");
        sb.AppendLine();
        sb.AppendLine($"placeable modules after this = {palette.BuildModules().Count}");

        Write(sb);
    }

    /// <summary>How far a prefab's geometry sits from its own origin, in metres.</summary>
    private static float MeasureReach(GameObject prefab)
    {
        var instance = (GameObject)PrefabUtility.InstantiatePrefab(prefab);
        instance.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);

        var reach = 0f;
        foreach (var r in instance.GetComponentsInChildren<Renderer>(true))
        {
            var b = r.bounds;
            if (b.size == Vector3.zero)
                continue;

            reach = Mathf.Max(reach,
                Mathf.Abs(b.min.x), Mathf.Abs(b.max.x), Mathf.Abs(b.min.z), Mathf.Abs(b.max.z));
        }

        Object.DestroyImmediate(instance);
        return reach;
    }

    private static int CountDisabled(SerializedProperty entries)
    {
        var disabled = 0;
        for (var i = 0; i < entries.arraySize; i++)
        {
            var p = entries.GetArrayElementAtIndex(i).FindPropertyRelative("enabled");
            if (p != null && !p.boolValue)
                disabled++;
        }

        return disabled;
    }

    private static void Write(StringBuilder sb)
    {
        var outPath = Path.Combine(Directory.GetCurrentDirectory(), "artifacts", "bathroom-props-disabled.txt");
        Directory.CreateDirectory(Path.GetDirectoryName(outPath));
        File.WriteAllText(outPath, sb.ToString());
        Debug.Log("[DisableBrokenBathroomProps] wrote " + outPath);
    }
}
