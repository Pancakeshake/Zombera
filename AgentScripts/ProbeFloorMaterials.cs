using System.Collections.Generic;
using System.Text;
using UnityEditor;
using UnityEngine;
using Zombera.Data;

/// <summary>
///     Verifies that every floor slab in a generated building carries a material its own room allows.
/// </summary>
/// <remarks>
///     MEASURED DEFECT THIS CONFIRMS THE FIX FOR. BuildRoomFloorBounds read RoomRegion rectangles rather than
///     the ownership grid, so on a generated 3x3 it produced bounds one to three cells off the slabs and the
///     pass matched NOTHING (applied=0). Three slabs — the whole iz = 0 front row — kept the part prefab's own
///     M_Grid_Grey_01, an Easy Build System grid texture that appears in no room type's list.
///
///     Room type is resolved from the shipped RoomVolume boxes, not from the rectangles that caused the bug,
///     so this cannot agree with the defect by sharing its assumption.
/// </remarks>
public static class ProbeFloorMaterials
{
    private const string ConfigPath =
        "Assets/02_Shared/ScriptableObjects/Buildings/Skins/RoomFloorSkinConfig.asset";

    public static void Run()
    {
        var rel = System.IO.File.ReadAllText("artifacts/_last-prefab.txt").Trim();
        var config = AssetDatabase.LoadAssetAtPath<RoomFloorSkinConfig>(ConfigPath);
        var root = AssetDatabase.LoadAssetAtPath<GameObject>(rel);

        if (config == null || root == null)
        {
            Debug.LogError("[ProbeFloor] missing config or prefab: " + rel);
            return;
        }

        var allowed = new Dictionary<string, HashSet<string>>();
        foreach (var t in new[] { "LivingRoom", "Hallway", "Bedroom", "Bathroom", "Kitchen", "Dining", "Storage", "Garage" })
        {
            var set = new HashSet<string>();
            foreach (var wm in config.GetMaterialsForRoom(t))
                if (wm?.material != null) set.Add(wm.material.name);

            allowed[t] = set;
        }

        var volumes = root.GetComponentsInChildren<RoomVolume>(true);
        var sb = new StringBuilder();
        sb.AppendLine("[ProbeFloor] prefab=" + rel + " volumes=" + volumes.Length);

        var slabs = 0;
        var bad = 0;
        var noRoom = 0;

        foreach (var r in root.GetComponentsInChildren<Renderer>(true))
        {
            var parent = r.transform.parent;
            if (parent == null) continue;
            if (!parent.name.StartsWith("Floor_L0_", System.StringComparison.Ordinal)) continue;

            slabs++;
            var p = r.transform.position;
            var name = r.sharedMaterial != null ? r.sharedMaterial.name : "(NULL)";

            var owner = "(none)";
            var ok = false;
            foreach (var v in volumes)
            {
                if (p.x < v.boundsMin.x - 0.01f || p.x > v.boundsMax.x + 0.01f) continue;
                if (p.z < v.boundsMin.z - 0.01f || p.z > v.boundsMax.z + 0.01f) continue;

                owner = v.roomName;
                ok = allowed.TryGetValue(v.roomName, out var set) && set.Contains(name);
                break;
            }

            if (owner == "(none)") { noRoom++; bad++; }
            else if (!ok) { bad++; }

            if (owner == "(none)" || !ok)
                sb.AppendLine("[ProbeFloor] BAD " + parent.name + " at(" + p.x.ToString("0.#") + "," + p.z.ToString("0.#")
                              + ") owner=" + owner + " mat=" + name);
        }

        sb.AppendLine("[ProbeFloor] slabs=" + slabs + " wrongMaterial=" + bad + " unowned=" + noRoom);
        sb.AppendLine("[ProbeFloor] RESULT " + (bad == 0 ? "PASS - every slab matches its room" : "FAIL"));
        Debug.Log(sb.ToString());
    }
}
