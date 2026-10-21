// Dump the component set of an existing UMA prefab, so the SurvivorController prefab can be built from
// what the project actually uses rather than from a guess about what a character needs.
//
// Read-only: loads the prefab asset and reports. Creates and destroys nothing persistent.
//
// Run: unity command run_script --file AgentScripts/InspectCharacterPrefab.cs --entry InspectCharacterPrefab.Run

using System.Text;
using UnityEditor;
using UnityEngine;

internal static class InspectCharacterPrefab
{
    private static readonly string[] Targets =
    {
        "Assets/Player.prefab",
        "Assets/00_Inbox/Characters/UmaCivilians/Civilian_Baked_20260119.prefab"
    };

    public static string Run()
    {
        var sb = new StringBuilder();

        foreach (var path in Targets)
        {
            sb.AppendLine("================================================");
            sb.AppendLine("prefab: " + path);

            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            if (prefab == null)
            {
                sb.AppendLine("  NOT FOUND");
                continue;
            }

            Dump(prefab, sb);
        }

        return sb.ToString();
    }

    private static void Dump(GameObject prefab, StringBuilder sb)
    {
        sb.AppendLine("  root='" + prefab.name + "' layer=" + prefab.layer + " tag=" + prefab.tag +
                      " activeSelf=" + prefab.activeSelf);

        // Every component on every descendant, indented by depth. Component ORDER on the root is what
        // decides whether Unit/SurvivorController find each other in Awake.
        Walk(prefab.transform, 1, sb);

        var renderers = prefab.GetComponentsInChildren<SkinnedMeshRenderer>(true);
        sb.AppendLine("  skinnedRenderers=" + renderers.Length);
        foreach (var smr in renderers)
        {
            var mesh = smr.sharedMesh;
            sb.AppendLine("    '" + smr.name + "' mesh=" + (mesh != null ? mesh.name : "(null)") +
                          " verts=" + (mesh != null ? mesh.vertexCount : 0) +
                          " subMeshes=" + (mesh != null ? mesh.subMeshCount : 0) +
                          " materials=" + smr.sharedMaterials.Length +
                          " bones=" + (smr.bones != null ? smr.bones.Length : 0));
        }
    }

    private static void Walk(Transform t, int depth, StringBuilder sb)
    {
        var pad = new string(' ', depth * 2);
        sb.AppendLine(pad + "- '" + t.name + "'");

        foreach (var component in t.GetComponents<Component>())
        {
            if (component == null)
            {
                sb.AppendLine(pad + "    <MISSING SCRIPT>");
                continue;
            }

            var type = component.GetType();
            sb.AppendLine(pad + "    " + type.Name + "  (" + type.Namespace + ")");

            // Serialized object references are what have to be re-pointed when a prefab is re-authored.
            var serialized = new SerializedObject(component);
            var property = serialized.GetIterator();
            var enterChildren = true;
            while (property.NextVisible(enterChildren))
            {
                enterChildren = false;
                if (property.propertyType != SerializedPropertyType.ObjectReference) continue;

                var value = property.objectReferenceValue;
                sb.AppendLine(pad + "        " + property.name + " -> " +
                              (value != null ? value.name + " [" + value.GetType().Name + "]" : "(null)"));
            }
        }

        for (var i = 0; i < t.childCount; i++)
            Walk(t.GetChild(i), depth + 1, sb);
    }
}
