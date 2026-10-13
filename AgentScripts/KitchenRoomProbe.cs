// Second half of the kitchen-layout survey: the CLEAR span of the kitchen room (its furniture can only
// occupy the space the walls leave), and how thin the partition walls actually are.
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;
using Zombera.Data;

public static class KitchenRoomProbe
{
    public static void Run()
    {
        var sb = new StringBuilder();
        var building = AssetDatabase.LoadAssetAtPath<GameObject>(
            "Assets/02_Shared/Prefabs/Building/Buildings_Modular_Complete/Residential/4x6/" +
            "Residential_1_Bedroom_4x6_2.prefab");

        if (building == null)
        {
            sb.AppendLine("MISSING building prefab");
            Write(sb);
            return;
        }

        // The kitchen volume: min=(4.50, .10, -1.50) max=(10.50, .10, 4.50)
        var kitchenMin = new Vector3(4.50f, 0.10f, -1.50f);
        var kitchenMax = new Vector3(10.50f, 0.10f, 4.50f);

        sb.AppendLine("=== renderer extents inside / around the kitchen volume ===");
        sb.AppendLine("kitchen volume = " + kitchenMin.ToString("F2") + " .. " + kitchenMax.ToString("F2"));

        // Colliders are the cheapest proxy for WALLS: a wall prefab is a box. Collect every collider
        // whose bounds intersect the kitchen's slab, expanded a little so the walls bounding it show.
        var expanded = new Bounds((kitchenMin + kitchenMax) * 0.5f, Vector3.zero);
        expanded.Encapsulate(kitchenMin - new Vector3(1.0f, 0f, 1.0f));
        expanded.Encapsulate(kitchenMax + new Vector3(1.0f, 0f, 1.0f));

        var colliders = building.GetComponentsInChildren<Collider>(true);
        sb.AppendLine("colliders in building = " + colliders.Length);

        var wallLike = new List<string>(32);
        for (var i = 0; i < colliders.Length; i++)
        {
            var c = colliders[i];
            var b = c.bounds;
            if (!expanded.Intersects(b))
                continue;
            if (b.size.y < 1.0f)
                continue;
            if (wallLike.Count < 32)
                wallLike.Add("  '" + c.transform.parent.name + "/" + c.name + "'"
                             + " centre=" + b.center.ToString("F2")
                             + " size=" + b.size.ToString("F3")
                             + " min=" + b.min.ToString("F2") + " max=" + b.max.ToString("F2"));
        }

        sb.AppendLine("wall-like colliders near the kitchen (32 max) = " + wallLike.Count);
        for (var i = 0; i < wallLike.Count; i++) sb.AppendLine(wallLike[i]);

        // Where the FLOOR surface actually is: raycast-free, we read the Floors hierarchy and take the
        // renderer top under the kitchen centre.
        sb.AppendLine();
        sb.AppendLine("=== floor surface under the kitchen centre ===");
        var centre = new Vector3(7.5f, 0f, 1.5f);
        var renderers = building.GetComponentsInChildren<Renderer>(true);
        var bestTop = float.MinValue;
        var bestName = "(none)";
        for (var i = 0; i < renderers.Length; i++)
        {
            var b = renderers[i].bounds;
            if (centre.x < b.min.x || centre.x > b.max.x) continue;
            if (centre.z < b.min.z || centre.z > b.max.z) continue;
            if (b.max.y > 1.0f) continue;
            if (b.max.y <= bestTop) continue;
            bestTop = b.max.y;
            bestName = renderers[i].transform.parent.name + "/" + renderers[i].name;
        }
        sb.AppendLine("highest surface <=1.0m at " + centre.ToString("F1") + " : y="
                      + bestTop.ToString("F3") + "  '" + bestName + "'");

        // And the ceiling, so a wall-cabinet run has a height budget.
        var bestCeil = float.MaxValue;
        var ceilName = "(none)";
        for (var i = 0; i < renderers.Length; i++)
        {
            var b = renderers[i].bounds;
            if (centre.x < b.min.x || centre.x > b.max.x) continue;
            if (centre.z < b.min.z || centre.z > b.max.z) continue;
            if (b.min.y < 1.5f) continue;
            if (b.min.y >= bestCeil) continue;
            bestCeil = b.min.y;
            ceilName = renderers[i].transform.parent.name + "/" + renderers[i].name;
        }
        sb.AppendLine("lowest surface >=1.5m at " + centre.ToString("F1") + " : y="
                      + bestCeil.ToString("F3") + "  '" + ceilName + "'");

        sb.AppendLine();
        sb.AppendLine("=== wall segments recorded in the plan (interior, along Z at x=4.5 and x=10.5) ===");
        // The plan text already recorded seams; here we just report what colliders sit on those planes.
        for (var i = 0; i < colliders.Length; i++)
        {
            var b = colliders[i].bounds;
            if (b.size.y < 1.5f) continue;
            var onPlaneX = Mathf.Abs(b.center.x - 4.5f) < 0.35f || Mathf.Abs(b.center.x - 10.5f) < 0.35f;
            var onPlaneZ = Mathf.Abs(b.center.z - 4.5f) < 0.35f || Mathf.Abs(b.center.z - -1.5f) < 0.35f;
            if (!onPlaneX && !onPlaneZ) continue;
            sb.AppendLine("  '" + colliders[i].transform.parent.name + "'"
                          + " centre=" + b.center.ToString("F2")
                          + " size=" + b.size.ToString("F3"));
        }

        Write(sb);
    }

    private static void Write(StringBuilder sb)
    {
        var outPath = Path.Combine(Directory.GetCurrentDirectory(), "artifacts", "probe-kitchen-room.txt");
        Directory.CreateDirectory(Path.GetDirectoryName(outPath));
        File.WriteAllText(outPath, sb.ToString());
        Debug.Log("[KitchenRoomProbe] wrote " + outPath);
    }
}
