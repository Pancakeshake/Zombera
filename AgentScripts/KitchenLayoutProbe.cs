// Measures KitchenLayout1 (in its own local frame) and the generated 4x6 building it must land in.
// Runs through 'unity command run_script --file ... --entry ...': two prefabs, no world access,
// milliseconds of work, so no EditorJobQueue job is warranted.
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;
using Zombera.Data;

public static class KitchenLayoutProbe
{
    public static void Run()
    {
        var sb = new StringBuilder();

        sb.AppendLine("=== KitchenLayout1 ===");
        var kitchen = AssetDatabase.LoadAssetAtPath<GameObject>(
            "Assets/02_Shared/Prefabs/Prop_Placement/Kitchen/KitchenLayout1.prefab");

        if (kitchen == null)
        {
            sb.AppendLine("  MISSING prefab");
        }
        else
        {
            sb.AppendLine("  root localRotation = " + kitchen.transform.localRotation.eulerAngles.ToString("F1"));
            sb.AppendLine("  root localScale    = " + kitchen.transform.localScale.ToString("F3"));
            sb.AppendLine("  root children      = " + kitchen.transform.childCount);
            sb.AppendLine("  RoomLayoutSet      = " +
                          (kitchen.GetComponent<RoomLayoutSet>() == null ? "*** ABSENT ***" : "present"));

            var toLocal = kitchen.transform.worldToLocalMatrix;
            var min = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue);
            var max = new Vector3(float.MinValue, float.MinValue, float.MinValue);
            var renderers = kitchen.GetComponentsInChildren<Renderer>(true);
            var counted = 0;

            for (var i = 0; i < renderers.Length; i++)
            {
                var b = renderers[i].bounds;
                if (b.size == Vector3.zero) continue;
                for (var c = 0; c < 8; c++)
                {
                    var corner = new Vector3(
                        (c & 1) == 0 ? b.min.x : b.max.x,
                        (c & 2) == 0 ? b.min.y : b.max.y,
                        (c & 4) == 0 ? b.min.z : b.max.z);
                    var local = toLocal.MultiplyPoint3x4(corner);
                    min = Vector3.Min(min, local);
                    max = Vector3.Max(max, local);
                    counted++;
                }
            }

            sb.AppendLine("  renderers = " + renderers.Length + "  bounds-corners counted = " + counted);
            if (counted > 0)
            {
                sb.AppendLine("  LOCAL-XZ vs root: x " + min.x.ToString("F2") + ".." + max.x.ToString("F2")
                              + "   z " + min.z.ToString("F2") + ".." + max.z.ToString("F2")
                              + "   y " + min.y.ToString("F2") + ".." + max.y.ToString("F2"));
                sb.AppendLine("  footprint = " + (max.x - min.x).ToString("F2") + " x "
                              + (max.z - min.z).ToString("F2") + " m"
                              + "   cells@3m = " + ((max.x - min.x) / 3f).ToString("F2") + " x "
                              + ((max.z - min.z) / 3f).ToString("F2"));
                sb.AppendLine("  footprint CENTRE vs root = " + ((min + max) * 0.5f).ToString("F3")
                              + "  (centroid anchor wants ~0,0 XZ)");
                sb.AppendLine("  floor offset min.y = " + min.y.ToString("F3"));
                sb.AppendLine("  long axis = " + (max.x - min.x >= max.z - min.z ? "X" : "Z"));
            }
        }

        sb.AppendLine();
        sb.AppendLine("=== Residential_1_Bedroom_4x6_2 ===");
        var building = AssetDatabase.LoadAssetAtPath<GameObject>(
            "Assets/02_Shared/Prefabs/Building/Buildings_Modular_Complete/Residential/4x6/" +
            "Residential_1_Bedroom_4x6_2.prefab");

        if (building == null)
        {
            sb.AppendLine("  MISSING prefab");
        }
        else
        {
            var volumes = building.GetComponentsInChildren<RoomVolume>(true);
            sb.AppendLine("  RoomVolume count = " + volumes.Length);
            for (var i = 0; i < volumes.Length; i++)
            {
                var v = volumes[i];
                var size = v.boundsMax - v.boundsMin;
                sb.AppendLine("    room='" + v.roomName + "' floor=" + v.floorIndex
                              + "  min=" + v.boundsMin.ToString("F2") + " max=" + v.boundsMax.ToString("F2")
                              + "  size=" + size.x.ToString("F2") + " x " + size.z.ToString("F2") + " m"
                              + "  worldPos=" + v.transform.position.ToString("F2"));
            }

            sb.AppendLine("  root children:");
            for (var i = 0; i < building.transform.childCount && i < 24; i++)
            {
                var child = building.transform.GetChild(i);
                sb.AppendLine("    [" + child.name + "] children=" + child.childCount
                              + " pos=" + child.localPosition.ToString("F2"));
            }

            var sets = building.GetComponentsInChildren<RoomLayoutSet>(true);
            sb.AppendLine("  RoomLayoutSet instances in building = " + sets.Length);

            var kitchenish = 0;
            var props = building.GetComponentsInChildren<Transform>(true);
            for (var i = 0; i < props.Length; i++)
                if (props[i].name.IndexOf("Cabinet", System.StringComparison.OrdinalIgnoreCase) >= 0 ||
                    props[i].name.IndexOf("KitchenOven", System.StringComparison.OrdinalIgnoreCase) >= 0)
                    kitchenish++;
            sb.AppendLine("  kitchen-ish transforms in building = " + kitchenish);
            sb.AppendLine("  total transforms in building = " + props.Length);
        }

        var outPath = Path.Combine(Directory.GetCurrentDirectory(), "artifacts", "probe-kitchen-layout.txt");
        Directory.CreateDirectory(Path.GetDirectoryName(outPath));
        File.WriteAllText(outPath, sb.ToString());
        Debug.Log("[KitchenLayoutProbe] wrote " + outPath);
    }
}
