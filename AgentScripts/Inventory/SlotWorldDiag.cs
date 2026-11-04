using System.Collections.Generic;
using System.Text;
using UnityEditor;
using UnityEngine;
using Zombera.Data;
using Zombera.Interiors;
using Zombera.Inventory;
using Zombera.Props;

/// <summary>
///     Slot diagnostic (play mode): why SnapshotA saw 0 containers. Counts house props, container
///     components and RoomVolumes in the loaded world, the houses the registry knows, and whether the
///     world's houses are instances of the stamped Buildings_Modular_Complete prefabs. One pass, no per-frame work.
/// </summary>
public static class SlotWorldDiag
{
    private const string StampedRoot = "Assets/02_Shared/Prefabs/Building/Buildings_Modular_Complete/";

    public static string Run()
    {
        var tags = Object.FindObjectsByType<HousePropTag>(FindObjectsInactive.Include, FindObjectsSortMode.None);
        var behaviours = Object.FindObjectsByType<ContainerBehaviour>(FindObjectsInactive.Include, FindObjectsSortMode.None);
        var loot = Object.FindObjectsByType<LootContainer>(FindObjectsInactive.Include, FindObjectsSortMode.None);
        var volumes = Object.FindObjectsByType<RoomVolume>(FindObjectsInactive.Include, FindObjectsSortMode.None);

        var roots = new HashSet<GameObject>();
        var stampedInstances = 0;
        var otherPrefabs = new Dictionary<string, int>();
        for (var i = 0; i < volumes.Length; i++)
        {
            var root = PrefabUtility.GetOutermostPrefabInstanceRoot(volumes[i].gameObject);
            var key = root != null ? root : volumes[i].transform.root.gameObject;
            if (!roots.Add(key))
                continue;

            var path = root != null ? PrefabUtility.GetPrefabAssetPathOfNearestInstanceRoot(root) : "(not a prefab instance)";
            if (path.StartsWith(StampedRoot))
                stampedInstances++;
            else
            {
                otherPrefabs.TryGetValue(path, out var n);
                otherPrefabs[path] = n + 1;
            }
        }

        var sb = new StringBuilder();
        sb.Append("houses=").Append(HouseRegistry.HouseCount)
          .Append(" registry=").Append(InventoryRuntime.Registry != null ? InventoryRuntime.Registry.Count.ToString() : "null")
          .Append(" propTags=").Append(tags.Length)
          .Append(" containerBehaviours=").Append(behaviours.Length)
          .Append(" containerActive=").Append(ContainerBehaviour.Active.Count)
          .Append(" lootContainers=").Append(loot.Length)
          .Append(" lootActive=").Append(LootContainer.Active.Count)
          .Append(" roomVolumes=").Append(volumes.Length)
          .Append(" volumeRoots=").Append(roots.Count)
          .Append(" stampedPrefabInstances=").Append(stampedInstances)
          .Append(" otherRootSources=");
        var shown = 0;
        foreach (var pair in otherPrefabs)
        {
            if (shown++ >= 6) break;
            sb.Append('[').Append(pair.Key).Append(" x").Append(pair.Value).Append(']');
        }

        foreach (var root in roots)
        {
            var transforms = root.GetComponentsInChildren<Transform>(true);
            var storage = 0;
            for (var t = 0; t < transforms.Length; t++)
            {
                var n = transforms[t].name;
                if (n.Contains("Wardrobe") || n.Contains("Cupboard") || n.Contains("Fridge") || n.Contains("Dresser")
                    || n.Contains("Cabinet") || n.Contains("Bookshelf"))
                    storage++;
            }

            sb.Append(" root='").Append(root.name).Append("' scene='").Append(root.scene.name)
              .Append("' parent='").Append(root.transform.parent != null ? root.transform.parent.name : "-")
              .Append("' transforms=").Append(transforms.Length).Append(" storageNamed=").Append(storage);
        }

        if (volumes.Length > 0)
        {
            var chain = new StringBuilder();
            for (var t = volumes[0].transform; t != null; t = t.parent)
            {
                chain.Insert(0, "/" + t.name + "{" + ComponentNames(t.gameObject) + "}");
            }

            sb.Append(" volume0=").Append(chain);
        }

        var path0 = "A:/Zombera/artifacts/inventory-probe/slot-world-diag.txt";
        System.IO.File.WriteAllText(path0, sb.ToString());
        return sb.ToString();
    }

    private static string ComponentNames(GameObject go)
    {
        var components = go.GetComponents<Component>();
        var names = new StringBuilder();
        for (var i = 0; i < components.Length; i++)
        {
            if (components[i] == null || components[i] is Transform) continue;
            if (names.Length > 0) names.Append(',');
            names.Append(components[i].GetType().Name);
        }

        return names.ToString();
    }
}
