using System.Text;
using UnityEditor;
using UnityEngine;
using Zombera.Editor;

/// <summary>
///     Determines, per prop, which LOCAL axis is FRONT-TO-BACK, by comparing the extents of each world
///     axis when the prop is rotated onto a wall. The prop is narrow front-to-back and wide across, so the
///     world axis with the smaller span is the depth axis — a fact that can be measured instead of being
///     hard-coded, which is what two rounds of transposition bugs came from.
/// </summary>
public static class DiagDepthAxis
{
    private const string Props = "Assets/02_Shared/Prefabs/Props/Bathroom/";

    public static string Run()
    {
        var sb = new StringBuilder(3000);
        sb.AppendLine("name                 localX  localZ | yaw90 worldX worldZ | depthAxis | note");

        string[] names =
        {
            "Toilet01", "Toilet02", "Toilet04",
            "BathroomVanity01", "BathroomVanity03", "BathroomVanity05",
            "BathTub03", "BathTub04", "BathTub06",
            "TowelHanger03", "TowelHanger04", "TissueHanger01",
        };

        foreach (var name in names)
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(Props + name + ".prefab");
            if (prefab == null)
            {
                sb.AppendLine($"{name,-20} (missing)");
                continue;
            }

            var x = Measure(prefab, 0f);
            var y90 = Measure(prefab, 90f);

            var localXSpan = x.x;
            var localZSpan = x.z;
            var worldXSpan = y90.x;
            var worldZSpan = y90.z;

            // Which local axis feeds world X at yaw 90.
            string feedsWorldX;
            if (Mathf.Abs(worldXSpan - localXSpan) < 0.01f && Mathf.Abs(worldXSpan - localZSpan) >= 0.01f)
                feedsWorldX = "localX";
            else if (Mathf.Abs(worldXSpan - localZSpan) < 0.01f && Mathf.Abs(worldXSpan - localXSpan) >= 0.01f)
                feedsWorldX = "localZ";
            else
                feedsWorldX = "ambiguous";

            // Depth is the NARROWER of the two world axes on a wall.
            var depthAxis = worldXSpan < worldZSpan ? "worldX" : "worldZ";
            var note = Mathf.Abs(worldXSpan - worldZSpan) < 0.02f ? "square - depth is a coin toss" : "";

            sb.AppendLine($"{name,-20} {localXSpan,6:F3} {localZSpan,6:F3} | " +
                          $"{worldXSpan,6:F3} {worldZSpan,6:F3} | {feedsWorldX,-9} | {note}");
        }

        Debug.Log(sb.ToString());
        return sb.ToString();
    }

    private static Vector3 Measure(GameObject prefab, float yaw)
    {
        var inst = Object.Instantiate(prefab);
        inst.transform.SetPositionAndRotation(Vector3.zero, Quaternion.Euler(0f, yaw, 0f));

        try
        {
            var any = false;
            var b = new Bounds();
            foreach (var r in inst.GetComponentsInChildren<Renderer>(true))
            {
                if (!any) { b = r.bounds; any = true; }
                else b.Encapsulate(r.bounds);
            }

            return any ? b.size : Vector3.zero;
        }
        finally
        {
            Object.DestroyImmediate(inst);
        }
    }
}
