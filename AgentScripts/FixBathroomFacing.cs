// Turns the bathroom's floor fixtures the right way round, for the kinds the geometry actually decides.
//
// WHAT WAS WRONG. The seating rule puts the extreme named by `WallSideDepth` at the wall, and the flag chooses which
// extreme that is: flag 0 puts the MinDepth end there, flag 1 the MaxDepth end. The bathroom palette carries 0 on
// every entry, and for a toilet the MinDepth end is its BOWL — measured, `Toilet_034x052x097_White` is 0.17 m tall
// over the first 80% of its depth and rises to 0.81 in the last two bins, so the long low bowl is at -Z and the tall
// tank at +Z. Flag 0 therefore stands the bowl against the plaster and points the tank into the room.
//
// AN EARLIER ROUND "CONFIRMED" FLAG 0 and was wrong to. Its evidence was that a toilet's `behindPivot` equals
// `|minDepth|` — which the measurer DERIVES from `minDepth`, so it can never disagree with itself. That is a proxy
// standing in for the measurement, and the profile above is the measurement.
//
// THREE KINDS ARE CHANGED, AND FOUR ARE NOT, because the two tests cannot decide everything:
//
//   Toilet        tall end decisive at +Z -> the tank is the back -> flag 1
//   BathroomVanity tall test degenerate (level carcass), busy end decisive at -Z -> the drawer bank is the front
//   WashBasin     tall end decisive at +Z -> the upstand is the back -> flag 1
//
//   BathTub       BOTH ends of a tub are the same height and the busy end is its tessellation, not its front — the
//                 test cannot answer, and flipping 7 tubs on it would be a guess. Left alone, reported.
//   ShowerSystem  same: level profile, no decisive end. Left alone, reported.
//   TowelHanger   wall clutter, whose PIVOT IS ITS MOUNT PLANE, so the flag means something different there: flag 0
//   TissueHanger  is verified correct for them by the span arithmetic — the whole object lands 0.02-0.12 m off the
//                 wall in the room. Left alone.
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;
using Zombera.Editor;

public static class FixBathroomFacing
{
    private const string PalettePath =
        "Assets/02_Shared/ScriptableObjects/Buildings/Props/Bathroom_RoomPropPalette.asset";

    private const string OutFile = "artifacts/bathroom-facing-fix.txt";

    /// <summary>Kinds the geometry decides, and why. Anything unlisted is left alone.</summary>
    private static readonly Dictionary<string, string> Decided = new()
    {
        { "Toilet", "tall end at +Z is the tank; the bowl is the front" },
        { "BathroomVanity", "busy end at -Z is the drawer bank" },
        { "WashBasin", "tall end at +Z is the upstand; the bowl is the front" },
    };

    private const float TallDecisive = 0.10f;
    private const float BusyDecisive = 2.0f;
    private const int Bins = 10;

    public static string Run()
    {
        var sb = new StringBuilder(16384);
        var palette = AssetDatabase.LoadAssetAtPath<RoomPropPalette>(PalettePath);
        if (palette == null)
        {
            Write(sb.AppendLine("!! no bathroom palette"));
            return sb.ToString();
        }

        sb.AppendLine("== BATHROOM FACING FIX ==");
        sb.AppendLine();

        // ── PASS ONE: WHAT DOES EACH KIND SAY? ────────────────────────────────────────────────────────────────
        // THE VERDICT BELONGS TO THE KIND, NOT TO THE PREFAB. These are model families — seven vanities of one
        // design — so their drawers are all on the same side, and a per-prefab threshold puts four vanities facing
        // the room and three facing the wall in the same room. Measured: that is exactly what the first pass did,
        // because three of the seven vanities are too symmetrical for the busy test to fire on them alone.
        //
        // So each kind is voted on by the members that CAN decide it, and the winning answer is then applied to all
        // of them. A kind with no decisive member is left alone, which is what keeps the tubs and the shower columns
        // out of this.
        var votes = new Dictionary<string, int>(8);
        var witness = new Dictionary<string, string>(8);
        var seen = new Dictionary<string, int>(8);

        foreach (var entry in palette.entries)
        {
            if (entry?.prefabName == null)
                continue;

            var kind = KindOf(entry.prefabName);
            if (!Decided.ContainsKey(kind))
                continue;

            var prefab = Prefab(entry);
            if (prefab == null)
                continue;

            Sample(prefab, out var backVerts, out var frontVerts, out var backTop, out var frontTop);
            Verdict(backVerts, frontVerts, backTop, frontTop, out var tall, out var busy, out var front);

            seen.TryGetValue(kind, out var n);
            seen[kind] = n + 1;

            if (front == 0)
                continue;

            votes.TryGetValue(kind, out var score);
            votes[kind] = score + front;

            if (!witness.ContainsKey(kind) || Mathf.Abs(front) > Mathf.Abs(votes[kind]))
                witness[kind] = $"{tall}/{busy} on {entry.prefabName}";
        }

        sb.AppendLine("kind verdicts:");
        foreach (var pair in seen)
        {
            votes.TryGetValue(pair.Key, out var score);
            witness.TryGetValue(pair.Key, out var evidence);
            var call = score > 0 ? "front is -Z -> flag 1"
                : score < 0 ? "front is +Z -> flag 0"
                : "UNDECIDED -> left alone";

            sb.AppendLine($"    {pair.Key,-18} {pair.Value,2} entr(ies), score {score,3}   {call}" +
                          (evidence == null ? string.Empty : $"   ({evidence})"));
        }

        sb.AppendLine();
        sb.AppendLine($"{"prefab",-36} {"was",4} {"now",4}  why");
        sb.AppendLine(new string('-', 104));

        // ── PASS TWO: APPLY THE KIND'S VERDICT TO EVERY MEMBER ────────────────────────────────────────────────
        var changed = 0;

        foreach (var entry in palette.entries)
        {
            if (entry?.prefabName == null)
                continue;

            var kind = KindOf(entry.prefabName);
            if (!Decided.TryGetValue(kind, out var why))
                continue;

            votes.TryGetValue(kind, out var score);
            if (score == 0)
                continue;

            var wanted = score > 0;
            var was = entry.frontIsNegativeZ;
            if (was != wanted)
            {
                entry.frontIsNegativeZ = wanted;
                changed++;
            }

            sb.AppendLine($"{entry.prefabName,-36} {(was ? 1 : 0),4} {(wanted ? 1 : 0),4}  {why}");
        }

        EditorUtility.SetDirty(palette);
        AssetDatabase.SaveAssetIfDirty(palette);
        AssetDatabase.Refresh();

        sb.AppendLine();
        sb.AppendLine($"entries changed: {changed}");
        sb.AppendLine();
        sb.AppendLine("left alone, and why:");
        sb.AppendLine("    BathTub       both ends level; the busy end is tessellation, not a front");
        sb.AppendLine("    ShowerSystem  level profile, no decisive end");
        sb.AppendLine("    TowelHanger   wall clutter: flag 0 verified by the span arithmetic");
        sb.AppendLine("    TissueHanger  wall clutter: flag 0 verified by the span arithmetic");

        var reread = AssetDatabase.LoadAssetAtPath<RoomPropPalette>(PalettePath);
        var facing = 0;
        foreach (var entry in reread.entries)
            if (entry != null && entry.frontIsNegativeZ)
                facing++;

        sb.AppendLine();
        sb.AppendLine($"read back: {reread.entries.Count} entries, {facing} with frontIsNegativeZ = 1");

        Write(sb);
        return sb.ToString();
    }

    private static GameObject Prefab(RoomPropPaletteEntry entry)
    {
        var path = AssetDatabase.GUIDToAssetPath(entry.guid);
        return string.IsNullOrEmpty(path) ? null : AssetDatabase.LoadAssetAtPath<GameObject>(path);
    }

    /// <summary>
    ///     Which end of the depth axis is the front: +1 for -Z, -1 for +Z, 0 when neither test can say.
    /// </summary>
    /// <remarks>
    ///     THE TALL END IS THE BACK and the BUSY END IS THE FRONT, so the two agree when one end is both short and
    ///     detailed. Either alone is enough to decide; a tie in both means the shape is too symmetrical for this
    ///     measurement, which is the honest answer rather than a coin flip.
    /// </remarks>
    private static void Verdict(
        int backVerts, int frontVerts, float backTop, float frontTop,
        out string tall, out string busy, out int front)
    {
        var delta = frontTop - backTop;
        tall = Mathf.Abs(delta) > TallDecisive ? (delta > 0f ? "+Z" : "-Z") : "tie";

        var ratio = Mathf.Max(backVerts, frontVerts) / (float)Mathf.Max(1, Mathf.Min(backVerts, frontVerts));
        busy = ratio >= BusyDecisive ? (backVerts > frontVerts ? "-Z" : "+Z") : "tie";

        front = 0;
        if (tall == "+Z")
            front = 1;
        else if (tall == "-Z")
            front = -1;
        else if (busy == "-Z")
            front = 1;
        else if (busy == "+Z")
            front = -1;
    }

    /// <summary>The tallest geometry in each half of the depth axis, and how many vertices each half carries.</summary>
    private static void Sample(
        GameObject prefab, out int backVerts, out int frontVerts, out float backTop, out float frontTop)
    {
        backVerts = 0;
        frontVerts = 0;
        backTop = float.MinValue;
        frontTop = float.MinValue;

        var points = new List<Vector3>(4096);
        var minZ = float.MaxValue;
        var maxZ = float.MinValue;

        foreach (var filter in prefab.GetComponentsInChildren<MeshFilter>(true))
        {
            var mesh = filter.sharedMesh;
            if (mesh == null)
                continue;

            var matrix = prefab.transform.worldToLocalMatrix * filter.transform.localToWorldMatrix;
            foreach (var vertex in mesh.vertices)
            {
                var local = matrix.MultiplyPoint3x4(vertex);
                points.Add(local);
                minZ = Mathf.Min(minZ, local.z);
                maxZ = Mathf.Max(maxZ, local.z);
            }
        }

        if (points.Count == 0)
        {
            backTop = 0f;
            frontTop = 0f;
            return;
        }

        // THE ENDS OF THE DEPTH AXIS, not its halves: a toilet's tank is the last two bins of eleven, so splitting
        // at the centre would average the tank in with the bowl and report a level profile.
        var span = Mathf.Max(0.0001f, maxZ - minZ);
        var edge = Mathf.Clamp(Mathf.RoundToInt(Bins * 0.3f), 1, Bins - 1);

        foreach (var point in points)
        {
            var bin = Mathf.Clamp((int)((point.z - minZ) / span * Bins), 0, Bins - 1);

            if (bin < edge)
            {
                backVerts++;
                backTop = Mathf.Max(backTop, point.y);
            }
            else if (bin >= Bins - edge)
            {
                frontVerts++;
                frontTop = Mathf.Max(frontTop, point.y);
            }
        }

        if (backTop <= float.MinValue) backTop = 0f;
        if (frontTop <= float.MinValue) frontTop = 0f;
    }

    private static string KindOf(string name)
    {
        var cut = name.IndexOf('_');
        return cut > 0 ? name.Substring(0, cut) : name;
    }

    private static void Write(StringBuilder sb)
    {
        Directory.CreateDirectory("artifacts");
        File.WriteAllText(OutFile, sb.ToString());
    }
}
