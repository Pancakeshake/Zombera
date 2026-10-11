// Reads the LIVE plan's ground-door indices and primary door segment straight off the generator, and
// reports the interior cell each index resolves to under the same half-cell step-inward rule the
// picker and the ledger use. Read-only; no generation, no direct references to nested private types.
using System.Collections;
using System.Reflection;
using System.Text;
using UnityEditor;
using UnityEngine;

public static class ProbeDoorIndices
{
    private const float CellSize = 3f;

    public static string Run()
    {
        var sb = new StringBuilder();

        var windowType = System.Type.GetType(
            "Zombera.Editor.ModularSingleLevelHouseGeneratorWindow, Zombera.Editor");
        if (windowType == null) return "FAILED: window type not found";

        EditorWindow live = null;
        foreach (var o in Resources.FindObjectsOfTypeAll(windowType))
        {
            live = o as EditorWindow;
            if (live != null) break;
        }

        if (live == null) return "FAILED: no live generator window open";

        // Find the cached context by SHAPE, not by name: whatever non-public field holds an object
        // that itself has a 'Plan' field with a 'GroundDoorIndices' field.
        object ctx = null;
        foreach (var f in windowType.GetFields(BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public))
        {
            object v;
            try { v = f.GetValue(live); } catch { continue; }
            if (v == null) continue;
            var t = v.GetType();
            if (t.GetField("Plan", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic) == null) continue;
            ctx = v;
            sb.Append("context via window field '").Append(f.Name).Append("' of type ").Append(t.Name).Append('\n');
            break;
        }

        if (ctx == null)
        {
            sb.Append("no cached context found; window fields:\n");
            foreach (var f in windowType.GetFields(BindingFlags.Instance | BindingFlags.NonPublic))
                sb.Append("  ").Append(f.FieldType.Name).Append(' ').Append(f.Name).Append('\n');
            return sb.ToString();
        }

        var plan = ctx.GetType().GetField("Plan",
            BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic).GetValue(ctx);
        if (plan == null) return sb.Append("Plan is null (no generation yet this session)\n").ToString();

        var planType = plan.GetType();
        var doorSet = planType.GetField("GroundDoorIndices",
            BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic).GetValue(plan) as IEnumerable;
        var primary = planType.GetField("PrimaryDoorSegmentIndex",
            BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic).GetValue(plan);

        var indices = new System.Collections.Generic.List<int>();
        sb.Append("GroundDoorIndices=");
        if (doorSet != null) foreach (var o in doorSet) { indices.Add(System.Convert.ToInt32(o)); sb.Append(o).Append(' '); }
        sb.Append('\n');
        sb.Append("PrimaryDoorSegmentIndex=").Append(primary).Append('\n');

        var w = System.Convert.ToInt32(planType.GetField("Width",
            BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic).GetValue(plan));
        var d = System.Convert.ToInt32(planType.GetField("Depth",
            BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic).GetValue(plan));
        sb.Append("plan grid=").Append(w).Append('x').Append(d).Append('\n');

        var perimMethod = typeof(Zombera.Editor.ModularSingleLevelHouseGeneratorTool).GetMethod(
            "BuildPerimeterSegments",
            BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
        if (perimMethod == null) return sb.Append("BuildPerimeterSegments not found\n").ToString();

        var perim = perimMethod.Invoke(null, new object[] { w, d, 0f, Vector3.zero }) as IList;
        if (perim == null) return sb.Append("perimeter null\n").ToString();
        sb.Append("perimeter segments=").Append(perim.Count).Append('\n');

        foreach (var idx in indices)
        {
            if (idx < 0 || idx >= perim.Count) { sb.Append("  idx ").Append(idx).Append(" (OUT OF RANGE)\n"); continue; }

            var seg = perim[idx];
            var segType = seg.GetType();
            var pos = (Vector3)segType.GetField("Position").GetValue(seg);
            var rot = (Quaternion)segType.GetField("Rotation").GetValue(seg);
            var inward = rot * Vector3.forward;

            var cx = Mathf.FloorToInt((pos.x + inward.x * CellSize * 0.5f) / CellSize);
            var cz = Mathf.FloorToInt((pos.z + inward.z * CellSize * 0.5f) / CellSize);

            sb.Append("  idx ").Append(idx)
              .Append("  pos=(").Append(pos.x.ToString("0.##")).Append(',').Append(pos.z.ToString("0.##")).Append(')')
              .Append("  inward=(").Append(inward.x.ToString("0.#")).Append(',').Append(inward.z.ToString("0.#")).Append(')')
              .Append("  -> cell (").Append(cx).Append(',').Append(cz).Append(")\n");
        }

        return sb.ToString();
    }
}
