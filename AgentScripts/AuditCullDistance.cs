using System;
using System.Collections.Generic;
using System.Text;
using UnityEditor;
using UnityEngine;

// Audits the ACHIEVED cull distance of every LODGroup in the loaded world.
//
// A LODGroup is culled once the object's screen-relative height falls below its LAST level's
// threshold. For the single-level groups CitySmallPropCullTool authors, that last level also holds
// the renderers - so "the last level has renderers" is NOT the same as "never culls", and treating
// it that way reports every object in the world as uncullable.
//
// Achieved distance inverts the project's own formula (CitySmallPropCullTool.ResolveCullThreshold):
//     d = size * lodBias / (2 * tan(fov/2) * lastThreshold)
// The only genuinely uncullable cases are lastThreshold <= 0, or a group with no renderers.
//
// Run: unity command run_script --file AgentScripts/AuditCullDistance.cs --entry AuditCullDistance.Run
public static class AuditCullDistance
{
    private sealed class Tally
    {
        public int Groups;
        public int Uncullable;
        public int Measured;
        public float SumDistance;
        public float MinDistance = float.MaxValue;
        public float MaxDistance;
    }

    private static readonly float TanHalfFov = Mathf.Tan(60f * 0.5f * Mathf.Deg2Rad);

    public static string Run()
    {
        var groups = UnityEngine.Object.FindObjectsByType<LODGroup>(FindObjectsSortMode.None);
        if (groups.Length == 0) return "no LODGroups in the loaded scenes\n";

        var lodBias = QualitySettings.lodBias;
        var byFamily = new Dictionary<string, Tally>(1024);
        var cache = new Dictionary<int, string>(8192);

        var uncullableTotal = 0;
        var singleLevel = 0;
        var beyond200 = 0;

        for (var i = 0; i < groups.Length; i++)
        {
            var group = groups[i];
            if (group == null) continue;

            var lods = group.GetLODs();
            if (lods == null || lods.Length == 0) continue;

            if (lods.Length == 1) singleLevel++;

            var family = ResolveFamily(group, cache);
            if (!byFamily.TryGetValue(family, out var tally))
            {
                tally = new Tally();
                byFamily[family] = tally;
            }

            tally.Groups++;

            var threshold = lods[lods.Length - 1].screenRelativeTransitionHeight;
            var size = group.size;

            if (threshold <= 0.000001f || size <= 0.000001f)
            {
                tally.Uncullable++;
                uncullableTotal++;
                continue;
            }

            var distance = size * lodBias / (2f * TanHalfFov * threshold);
            tally.Measured++;
            tally.SumDistance += distance;
            if (distance < tally.MinDistance) tally.MinDistance = distance;
            if (distance > tally.MaxDistance) tally.MaxDistance = distance;
            if (distance > 200f) beyond200++;
        }

        var sb = new StringBuilder();
        sb.Append("LODGroups ").Append(groups.Length)
          .Append("  singleLevel=").Append(singleLevel)
          .Append("  uncullable=").Append(uncullableTotal)
          .Append("  cullingBeyond200m=").Append(beyond200)
          .Append("  lodBias=").Append(lodBias.ToString("F1")).Append('\n');

        var rows = new List<KeyValuePair<string, Tally>>(byFamily);
        rows.Sort((a, b) => Avg(b.Value).CompareTo(Avg(a.Value)));

        sb.Append("\n avgCull    min    max  groups  uncull  family\n");
        for (var i = 0; i < rows.Count && i < 18; i++)
        {
            var t = rows[i].Value;
            sb.Append(Avg(t).ToString("F0").PadLeft(7)).Append('m')
              .Append((t.Measured > 0 ? t.MinDistance : 0f).ToString("F0").PadLeft(7))
              .Append((t.MaxDistance).ToString("F0").PadLeft(7))
              .Append(t.Groups.ToString().PadLeft(8))
              .Append(t.Uncullable.ToString().PadLeft(8))
              .Append("  ").Append(rows[i].Key).Append('\n');
        }

        AppendMatches(sb, byFamily, "car");
        AppendMatches(sb, byFamily, "fence");
        AppendMatches(sb, byFamily, "wire");
        return sb.ToString();
    }

    private static float Avg(Tally tally) => tally.Measured > 0 ? tally.SumDistance / tally.Measured : 0f;

    private static void AppendMatches(StringBuilder sb, Dictionary<string, Tally> byFamily, string needle)
    {
        foreach (var pair in byFamily)
        {
            if (pair.Key.IndexOf(needle, StringComparison.OrdinalIgnoreCase) < 0) continue;

            var t = pair.Value;
            sb.Append("  '").Append(needle).Append("' -> ").Append(pair.Key)
              .Append(": groups=").Append(t.Groups)
              .Append(" avgCull=").Append(Avg(t).ToString("F0")).Append('m')
              .Append(" min=").Append((t.Measured > 0 ? t.MinDistance : 0f).ToString("F0")).Append('m')
              .Append(" max=").Append(t.MaxDistance.ToString("F0")).Append('m')
              .Append(" uncullable=").Append(t.Uncullable).Append('\n');
        }
    }

    private static string ResolveFamily(LODGroup group, Dictionary<int, string> cache)
    {
        var go = group.gameObject;
        var root = PrefabUtility.GetOutermostPrefabInstanceRoot(go);
        var keyObject = root != null ? root : go;
        var id = keyObject.GetInstanceID();

        if (cache.TryGetValue(id, out var cached)) return cached;

        var name = root != null ? PrefabUtility.GetCorrespondingObjectFromSource(keyObject)?.name : null;
        if (string.IsNullOrEmpty(name)) name = keyObject.name;

        var cut = name.IndexOf(" (Clone)", StringComparison.Ordinal);
        if (cut > 0) name = name.Substring(0, cut);

        // Scene-placed objects are named PER INSTANCE (ParkedCar_S107_171), so the leading token is
        // the family: ParkedCar_S107_171 -> ParkedCar, Road_2009_Part -> Road.
        var underscore = name.IndexOf('_');
        if (underscore > 0) name = name.Substring(0, underscore);

        cache[id] = name;
        return name;
    }
}
