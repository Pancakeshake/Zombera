// Third part of the kitchen survey: the CLear span the kitchen's furniture can occupy.
//
// The earlier collider sweep found no wall colliders at all, so this reads the wall MESH bounds instead
// and reports, for each of the kitchen's four boundaries, how much clear floor is left inside it. It also
// asks RoomFloorProbe directly what Y a fixture should stand on, because the visible floor measured
// 0.210 while the RoomVolume's own plane says 0.100.
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Zombera.Data;

public static class KitchenSpanProbe
{
    private const string BuildingPath =
        "Assets/02_Shared/Prefabs/Building/Buildings_Modular_Complete/Residential/4x6/" +
        "Residential_1_Bedroom_4x6_2.prefab";

    public static void Run()
    {
        var sb = new StringBuilder();
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(BuildingPath);
        if (prefab == null)
        {
            sb.AppendLine("MISSING " + BuildingPath);
            Write(sb);
            return;
        }

        // A PREVIEW scene, so nothing here touches whatever the user has open. Destroying it at the end
        // is what keeps this repeatable.
        var preview = EditorSceneManager.NewPreviewScene();
        var root = (GameObject)PrefabUtility.InstantiatePrefab(prefab, preview);
        root.transform.position = Vector3.zero;

        try
        {
            Physics.SyncTransforms();

            // Volume from the earlier probe: min=(4.50,.10,-1.50) max=(10.50,.10,4.50)
            var vMin = new Vector3(4.50f, 0.10f, -1.50f);
            var vMax = new Vector3(10.50f, 0.10f, 4.50f);

            sb.AppendLine("=== renderers overlapping the kitchen slab (walls included) ===");
            sb.AppendLine("volume = " + vMin.ToString("F2") + " .. " + vMax.ToString("F2"));

            var grass = 0f;
            var slab = new Bounds();
            slab.SetMinMax(vMin - new Vector3(0.9f, 0.6f, 0.9f), vMax + new Vector3(0.9f, 3.0f, 0.9f));

            var renderers = root.GetComponentsInChildren<Renderer>(true);
            var listed = 0;
            var minX = float.MaxValue; var maxX = float.MinValue;
            var minZ = float.MaxValue; var maxZ = float.MinValue;

            for (var i = 0; i < renderers.Length; i++)
            {
                var r = renderers[i];
                var b = r.bounds;
                if (b.size == Vector3.zero) continue;
                if (!slab.Intersects(b)) continue;

                // A WALL is tall, thin on one horizontal axis, and sits ON one of the volume's planes.
                var tall = b.size.y >= 1.5f;
                var thinX = b.size.x <= 0.6f;
                var thinZ = b.size.z <= 0.6f;
                var wallLike = tall && (thinX || thinZ);
                if (!wallLike) continue;

                if (listed < 40)
                {
                    sb.AppendLine("  '" + Path(r.transform) + "'"
                                  + "  centre=" + b.center.ToString("F2")
                                  + "  size=" + b.size.ToString("F3"));
                    listed++;
                }

                // Walls bounding the room from OUTSIDE tighten the clear span only if they intrude past
                // the volume plane; walls outside it do not.
                if (b.center.x > vMax.x - 0.6f && b.center.x < vMax.x + 0.6f) minX = Mathf.Min(minX, b.min.x);
                if (b.center.x > vMin.x - 0.6f && b.center.x < vMin.x + 0.6f) maxX = Mathf.Max(maxX, b.max.x);
                if (b.center.z > vMax.z - 0.6f && b.center.z < vMax.z + 0.6f) minZ = Mathf.Min(minZ, b.min.z);
                if (b.center.z > vMin.z - 0.6f && b.center.z < vMin.z + 0.6f) maxZ = Mathf.Max(maxZ, b.max.z);
            }

            sb.AppendLine("wall-like renderers listed = " + listed);

            // Clear span: from the inner face of one bounding wall to the inner face of the other.
            sb.AppendLine();
            sb.AppendLine("=== clear span (inner faces of the bounding walls) ===");
            sb.AppendLine("  X walls intrude to: min.x=" + F(minX) + "  max.x=" + F(maxX)
                          + "   -> clear X = " + (minX > maxX ? "-" : (maxX - minX).ToString("F2")) + " m");
            sb.AppendLine("  Z walls intrude to: min.z=" + F(minZ) + "  max.z=" + F(maxZ)
                          + "   -> clear Z = " + (minZ > maxZ ? "-" : (maxZ - minZ).ToString("F2")) + " m");

            // Floor height as the PROP SYSTEM sees it, which is the number a layout anchor must use.
            sb.AppendLine();
            sb.AppendLine("=== RoomFloorProbe on the kitchen ===");
            var interior = Rect.MinMaxRect(vMin.x, vMin.z, vMax.x, vMax.z);
            var floorY = Zombera.Editor.RoomFloorProbe.ResolveFloorY(root.transform, interior, vMin.y, out var columnsHit);
            sb.AppendLine("  authored plane y=" + vMin.y.ToString("F3")
                          + "  -> resolved floorY=" + floorY.ToString("F3")
                          + "  columnsHit=" + columnsHit);

            // Same question for every room, so one number cannot be mistaken for a special case.
            sb.AppendLine();
            sb.AppendLine("=== RoomFloorProbe per room ===");
            var volumes = root.GetComponentsInChildren<RoomVolume>(true);
            for (var i = 0; i < volumes.Length; i++)
            {
                var v = volumes[i];
                var rect = Rect.MinMaxRect(v.boundsMin.x, v.boundsMin.z, v.boundsMax.x, v.boundsMax.z);
                var y = Zombera.Editor.RoomFloorProbe.ResolveFloorY(root.transform, rect, v.boundsMin.y, out var hit);
                sb.AppendLine("  " + v.roomName.PadRight(11)
                              + " authored=" + v.boundsMin.y.ToString("F3")
                              + " resolved=" + y.ToString("F3")
                              + " lift=" + (y - v.boundsMin.y).ToString("F3")
                              + " columnsHit=" + hit);
            }

            // Ceiling budget, for a wall-cabinet run.
            var ceil = float.MaxValue;
            var centre = new Vector3(7.5f, 0f, 1.5f);
            for (var i = 0; i < renderers.Length; i++)
            {
                var b = renderers[i].bounds;
                if (centre.x < b.min.x || centre.x > b.max.x) continue;
                if (centre.z < b.min.z || centre.z > b.max.z) continue;
                if (b.min.y < 1.5f) continue;
                ceil = Mathf.Min(ceil, b.min.y);
            }
            sb.AppendLine();
            sb.AppendLine("ceiling underside over the kitchen centre: y=" + F(ceil));

            // The one existing RoomLayoutSet, so we can see what the working example looks like in situ.
            var sets = root.GetComponentsInChildren<RoomLayoutSet>(true);
            sb.AppendLine();
            sb.AppendLine("=== RoomLayoutSet instances already in this building = " + sets.Length + " ===");
            for (var i = 0; i < sets.Length; i++)
            {
                var s = sets[i];
                sb.AppendLine("  '" + s.name + "' at " + Path(s.transform)
                              + "  worldPos=" + s.transform.position.ToString("F3")
                              + "  rot=" + s.transform.rotation.eulerAngles.ToString("F0")
                              + "  cells=" + s.cellsX + "x" + s.cellsZ
                              + "  authoredDoorWall=" + s.authoredDoorWall
                              + "  children=" + s.transform.childCount);
            }
        }
        finally
        {
            EditorSceneManager.ClosePreviewScene(preview);
        }

        Write(sb);
    }

    private static string F(float value) => value == float.MaxValue || value == float.MinValue
        ? "(none)"
        : value.ToString("F3");

    private static string Path(Transform t)
    {
        var s = t.name;
        var p = t.parent;
        var guard = 0;
        while (p != null && guard++ < 8)
        {
            s = p.name + "/" + s;
            p = p.parent;
        }
        return s;
    }

    private static void Write(StringBuilder sb)
    {
        var outPath = System.IO.Path.Combine(Directory.GetCurrentDirectory(), "artifacts", "probe-kitchen-span.txt");
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(outPath));
        File.WriteAllText(outPath, sb.ToString());
        Debug.Log("[KitchenSpanProbe] wrote " + outPath);
    }
}
