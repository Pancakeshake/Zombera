"""READ A `--sleeve-dump` AND SAY EXACTLY WHICH VERTICES THE SLEEVE MAP TORE.

Why this exists: `sleeve_landmark.fit` reports ONE worst-stretch number per sleeve (measured x7.01 left,
x10.37 right on the SWAT armour), and that number cannot distinguish the three things that produce it - a
fold inside the sleeve, a band that crossed another, or the seam where the selection stops - which need
three different fixes.  The pass therefore dumps its own per-vertex result and this reads it.

It also settles a question the two-blend comparison got wrong: comparing `03-assemble/assembled.blend` with
`04-fit/fitted.blend` measures the PLACER's placement (1.38 m on the armour), not the map.  The dump is taken
inside the map, so `before` is the placed-but-unmapped mesh and `after` is the mapped one.

Read-only.  Usage:

  python scripts/blender/analyse_sleeve_dump.py clothes-fit/sleeve-probe/map.json
  python scripts/blender/analyse_sleeve_dump.py <map.json> --report <path.txt> --top 15
"""

import argparse
import json
import math
import os


def parse_args():
    ap = argparse.ArgumentParser()
    ap.add_argument("dump")
    ap.add_argument("--report", default="")
    ap.add_argument("--top", type=int, default=12)
    ap.add_argument("--bins", default="0,0.06,0.10,0.15,0.20,0.30,9.9")
    return ap.parse_args()


def length(a, b):
    dx, dy, dz = a[0] - b[0], a[1] - b[1], a[2] - b[2]
    return math.sqrt(dx * dx + dy * dy + dz * dz)


def distance_to_segment(point, a, b):
    ab = [b[k] - a[k] for k in range(3)]
    denom = sum(v * v for v in ab)
    if denom < 1e-12:
        return length(point, a)
    t = sum((point[k] - a[k]) * ab[k] for k in range(3)) / denom
    t = max(0.0, min(1.0, t))
    return length(point, [a[k] + ab[k] * t for k in range(3)])


def main():
    args = parse_args()
    with open(os.path.abspath(args.dump), encoding="utf-8") as handle:
        data = json.load(handle)
    before = data["before"]
    after = data["after"]
    edges = [tuple(e) for e in data["edges"]]
    meta = {row["i"]: row for row in data["meta"]}
    sides = {row["side"]: row for row in data["sides"]}
    lines = []
    say = lines.append

    say("dump: %d verts, %d edges, %d mapped"
        % (len(before), len(edges), len(meta)))
    say("params: wrap %.3f ramp_m %.3f tube_gain %.2f kink %.1f arm_radius %.4f"
        % (data["wrap"], data["ramp_m"], data["tube_gain"], data["kink_limit"], data["arm_radius"]))
    for side, row in sides.items():
        say("%s: %d bands, mapped %d, k1 %.3f k2 %.3f, g_armhole %.4f m, armhole r %.4f m, "
            "stop: %s" % (side, row["accepted"], row["mapped_verts"], row["k1"], row["k2"],
                          row["g_armhole"], row["armhole_radius"], row["stop"]["reason"]))

    # ---- every edge that stretched, with both ends described --------------------------------------
    rows = []
    for i, j in edges:
        src = length(before[i], before[j])
        if src < 1e-9:
            continue
        rows.append((length(after[i], after[j]) / src, i, j, src))
    rows.sort(reverse=True)
    over3 = sum(1 for row in rows if row[0] > 3.0)
    over2 = sum(1 for row in rows if row[0] > 2.0)
    say("")
    say("EDGES: %d total, %d over x2, %d over x3, worst x%.2f"
        % (len(rows), over2, over3, rows[0][0]))

    def describe(v):
        row = meta.get(v)
        if row is None:
            return "unmapped"
        return "%s band %2d t %.2f w %.2f" % (row["side"], row["band"], row["t"], row["w"])

    say("")
    say("worst %d edges:" % args.top)
    for ratio, i, j, src in rows[:args.top]:
        seam = (i in meta) != (j in meta)
        say("  x%-6.2f %.4f -> %.4f m   %s | %s%s"
            % (ratio, src, src * ratio, describe(i), describe(j), "   <-- SEAM" if seam else ""))
    seam_rows = [row for row in rows if (row[1] in meta) != (row[2] in meta)]
    say("")
    say("edges crossing the selection boundary: %d, worst x%.2f"
        % (len(seam_rows), max((row[0] for row in seam_rows), default=1.0)))
    for ratio, i, j, src in seam_rows[:args.top]:
        inner, outer = (i, j) if i in meta else (j, i)
        say("  x%-6.2f %.4f -> %.4f m   %s | outer" % (ratio, src, src * ratio, describe(inner)))

    # ---- stretch against the weight, which isolates the ramp from the map --------------------------
    say("")
    say("stretch by the edge's LOWEST ramp weight w (an edge with an unmapped end counts as w=0):")

    def edge_weight(i, j):
        if i in meta and j in meta:
            return min(meta[i]["w"], meta[j]["w"])
        return 0.0 if (i in meta) != (j in meta) else None

    for lo, hi in [(0.0, 0.01), (0.01, 0.25), (0.25, 0.6), (0.6, 0.999), (0.999, 1.01)]:
        members = [ratio for ratio, i, j, _s in rows
                   if (w := edge_weight(i, j)) is not None and lo <= w < hi]
        if not members:
            continue
        say("  w %.2f-%.2f: %4d edges, worst x%.2f, %d over x2"
            % (lo, hi, len(members), max(members), sum(1 for m in members if m > 2.0)))

    # ---- displacement against distance to the arm, per side ---------------------------------------
    say("")
    say("displacement by distance to the arm axis (the sleeve should be the near band):")
    bins = [float(v) for v in args.bins.split(",")]
    for side, row in sides.items():
        shoulder, wrist = row["shoulder"], row["wrist"]
        say("  %s" % side)
        for lo, hi in zip(bins, bins[1:]):
            members = [v for v in range(len(before))
                       if lo <= distance_to_segment(before[v], shoulder, wrist) < hi]
            if not members:
                continue
            moved = [v for v in members if meta.get(v) is not None]
            disp = [length(before[v], after[v]) for v in members]
            say("    %5.2f-%-4.2f m: %4d verts, %3d mapped, mean |disp| %.4f m, max %.4f m"
                % (lo, hi, len(members), len(moved), sum(disp) / len(disp), max(disp)))

    # ---- coverage: the headline number, before against after ---------------------------------------
    # A wider ramp lowers the stretch partly because it moves less cloth, so the stretch alone cannot say
    # whether a change is an improvement. This is the count that can: how much of the garment actually ends
    # up within reach of an arm.
    say("")
    say("vertices within reach of an arm segment (how much sleeve is actually ON the arm):")
    arms = [(row["shoulder"], row["wrist"]) for row in sides.values()]
    for limit in (0.06, 0.08, 0.10, 0.14):
        before_near = sum(1 for p in before
                          if min(distance_to_segment(p, a, b) for a, b in arms) < limit)
        after_near = sum(1 for p in after
                         if min(distance_to_segment(p, a, b) for a, b in arms) < limit)
        say("  within %.2f m: %4d -> %4d of %d (%.1f%% -> %.1f%%)"
            % (limit, before_near, after_near, len(before),
               100.0 * before_near / len(before), 100.0 * after_near / len(before)))

    # ---- the band table, before and after ---------------------------------------------------------
    # This is the measurement that decides the fix. The map places band b at `station(t_b)`, so consecutive
    # bands land a distance apart that depends on t; the source rows are whatever spacing the retopo gave
    # them. If `dst/src` is large, the map is EXPANDING that row - which is a tear in the cloth and has
    # nothing to do with where the walk stopped.
    say("")
    say("per-band spacing, source against destination (ds = 3-D distance between consecutive band centroids):")
    for side, row in sides.items():
        members = {}
        for index, meta_row in meta.items():
            if meta_row["side"] != side:
                continue
            members.setdefault(meta_row["band"], []).append(index)
        if not members:
            continue
        say("  %s   (band 0 = cuff, %d = armhole end; t 0 at the armhole, 1 at the cuff)"
            % (side, row["accepted"] - 1))
        say("        band  n     t     w    r_src   r_dst   ds_src  ds_dst  dst/src")
        previous_src = previous_dst = None
        for band in sorted(members):
            ids = members[band]
            src = [sum(before[v][k] for v in ids) / len(ids) for k in range(3)]
            dst = [sum(after[v][k] for v in ids) / len(ids) for k in range(3)]
            r_src = sum(length(before[v], src) for v in ids) / len(ids)
            r_dst = sum(length(after[v], dst) for v in ids) / len(ids)
            ds_src = length(src, previous_src) if previous_src else 0.0
            ds_dst = length(dst, previous_dst) if previous_dst else 0.0
            previous_src, previous_dst = src, dst
            t = meta[ids[0]]["t"]
            w = meta[ids[0]]["w"]
            say("        %4d %3d  %5.2f %5.2f  %.4f  %.4f  %.4f  %.4f  %s"
                % (band, len(ids), t, w, r_src, r_dst, ds_src, ds_dst,
                   ("x%.2f" % (ds_dst / ds_src)) if ds_src > 1e-6 else "-"))

    # ---- the shoulder cap, which is the claim under test ------------------------------------------
    # Measured in the BEFORE frame, because that is the mesh the walk saw: a cap vertex that the walk never
    # reached stays put, and that is what leaves the shoulder bare while the sleeve below it moves.
    say("")
    for side in ("left", "right"):
        if side not in sides:
            continue
        shoulder = sides[side]["shoulder"]
        reach = 0.24
        sign = 1.0 if side == "left" else -1.0
        cap = [v for v in range(len(before))
               if (before[v][0] - shoulder[0]) * sign >= -0.06
               and before[v][2] >= shoulder[2] - 0.02
               and length(before[v], shoulder) <= reach]
        if not cap:
            say("%s shoulder cap: no vertices within %.2f m of (%.3f, %.3f, %.3f)"
                % (side, reach, shoulder[0], shoulder[1], shoulder[2]))
            continue
        mapped = [v for v in cap if v in meta and meta[v]["side"] == side]
        other = [v for v in cap if v not in meta]
        disp_m = [length(before[v], after[v]) for v in mapped]
        disp_o = [length(before[v], after[v]) for v in other]
        say("%s SHOULDER CAP (within %.2f m of the shoulder joint, at or above it): %d verts"
            % (side, reach, len(cap)))
        say("  mapped     %3d verts, mean |disp| %.4f m, max %.4f"
            % (len(mapped), (sum(disp_m) / len(disp_m)) if disp_m else 0.0, max(disp_m, default=0.0)))
        say("  NOT mapped %3d verts, mean |disp| %.4f m, max %.4f"
            % (len(other), (sum(disp_o) / len(disp_o)) if disp_o else 0.0, max(disp_o, default=0.0)))
        if mapped:
            bands = sorted({meta[v]["band"] for v in mapped})
            say("  mapped cap bands: %s (band 0 is the cuff, %d is the armhole end)"
                % (", ".join(str(b) for b in bands), sides[side]["accepted"] - 1))

    text = "\n".join(lines)
    print(text)
    if args.report:
        out = os.path.abspath(args.report)
        os.makedirs(os.path.dirname(out) or ".", exist_ok=True)
        with open(out, "w", encoding="utf-8") as handle:
            handle.write(text + "\n")
        print("\nREPORT %s" % out)


main()
