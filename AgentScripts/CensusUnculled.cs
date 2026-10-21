using System;
using System.Collections.Generic;
using System.Text;
using UnityEditor;
using UnityEngine;

// Finds what in the loaded world has NO cull LODGroup above it, grouped by prefab family, and ranks
// it by how many ENABLED renderers it keeps in the visible set.
//
// This is the same lever CitySmallPropCullTool uses: a single-level cull LODGroup costs nothing at
// authoring time and removes a renderer from the visible set entirely past its distance. The tool
// only knows the families in CityStreetscapeConfig, so anything else in the world that never got a
// chain shows up here.
//
// Run: unity command run_script --file AgentScripts/CensusUnculled.cs --entry CensusUnculled.Run
public static class CensusUnculled
{
    private sealed class Tally
    {
        public int Culled;
        public int Unculled;
    }

    public static string Run()
    {
        var renderers = UnityEngine.Object.FindObjectsByType<Renderer>(FindObjectsSortMode.None);
        var byFamily = new Dictionary<string, Tally>(512);
        var rootKeyCache = new Dictionary<int, string>(4096);

        var scanned = 0;
        var enabled = 0;
        var unculled = 0;
        var parkingUnculled = 0;
        var parkingTotal = 0;

        for (var i = 0; i < renderers.Length; i++)
        {
            var renderer = renderers[i];
            if (renderer == null) continue;

            scanned++;
            if (!renderer.enabled) continue;

            enabled++;

            var family = ResolveFamily(renderer, rootKeyCache);
            byFamily.TryGetValue(family, out var tally);
            tally ??= new Tally();

            if (renderer.GetComponentInParent<LODGroup>(true) != null)
            {
                tally.Culled++;
            }
            else
            {
                tally.Unculled++;
                unculled++;

                if (family.IndexOf("park", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    family.IndexOf("lot", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    parkingUnculled++;
                }
            }

            if (family.IndexOf("park", StringComparison.OrdinalIgnoreCase) >= 0 ||
                family.IndexOf("lot", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                parkingTotal++;
            }

            byFamily[family] = tally;
        }

        var sb = new StringBuilder();
        sb.Append("renderers scanned : ").Append(scanned)
          .Append("  enabled=").Append(enabled)
          .Append("  unculled=").Append(unculled).Append('\n');
        sb.Append("parking/lot family: ").Append(parkingTotal)
          .Append(" enabled, ").Append(parkingUnculled).Append(" unculled").Append('\n');

        var rows = new List<KeyValuePair<string, Tally>>(byFamily);
        rows.Sort((a, b) => b.Value.Unculled.CompareTo(a.Value.Unculled));

        sb.Append("\nUnculled enabled renderers by family (top 30):\n");
        var shown = 0;
        for (var i = 0; i < rows.Count && shown < 30; i++)
        {
            if (rows[i].Value.Unculled == 0) continue;
            sb.Append("  ").Append(rows[i].Value.Unculled.ToString().PadLeft(7))
              .Append(" unculled")
              .Append(rows[i].Value.Culled > 0 ? " / " + rows[i].Value.Culled.ToString().PadLeft(6) + " culled" : "           ")
              .Append("   ").Append(rows[i].Key).Append('\n');
            shown++;
        }

        return sb.ToString();
    }

    /// <summary>
    ///     The prefab this renderer belongs to, cached per outermost prefab root so the cost is one
    ///     utility call per instance rather than one per renderer.
    /// </summary>
    private static string ResolveFamily(Renderer renderer, Dictionary<int, string> cache)
    {
        var go = renderer.gameObject;
        var root = PrefabUtility.GetOutermostPrefabInstanceRoot(go);
        var keyObject = root != null ? root : go;
        var id = keyObject.GetInstanceID();

        if (cache.TryGetValue(id, out var cached)) return cached;

        var name = root != null
            ? PrefabUtility.GetCorrespondingObjectFromSource(keyObject)?.name
            : null;

        if (string.IsNullOrEmpty(name)) name = Normalise(keyObject.name);

        cache[id] = name;
        return name;
    }

    /// <summary>Strips the " (Clone)" suffix and any trailing index, so one family is one row.</summary>
    private static string Normalise(string name)
    {
        var cut = name.IndexOf(" (Clone)", StringComparison.Ordinal);
        if (cut > 0) name = name.Substring(0, cut);

        var end = name.Length;
        while (end > 0)
        {
            var c = name[end - 1];
            if (char.IsDigit(c) || c == '_' || c == ' ') end--;
            else break;
        }

        return end > 0 ? name.Substring(0, end) : name;
    }
}
