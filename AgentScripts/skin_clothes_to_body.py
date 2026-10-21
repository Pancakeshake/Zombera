"""Transfer the UMA body's weights onto garments and OPTIMISE them to an engine budget.

WHY TRANSFER RATHER THAN AUTO-WEIGHT. UMA puts its weights on `*Adjust` bones (`HeadAdjust`,
`Spine1Adjust`, `LeftUpLegAdjust`, ...), and Blender's automatic weighting knows nothing about that
convention - it would invent its own distribution over whatever bones it likes. The body in this file is
already correctly weighted, so it is the weight source; `docs/uma-clothing-pipeline.md` puts the same rule
as "transfer weights from the body rather than auto-weighting from scratch".

WHY OPTIMISE AT ALL. The body carries 102 vertex groups and the transfer copies all of them onto the
garment, including weights far too small to matter. An engine skins a FIXED number of bones per vertex
(Unity's default is 4), so a garment that names 30 bones per vertex does not deform better - it wastes
skinning budget and, worse, the engine silently drops the overflow, which can drop the *right* bones.
Measured before this stage, the freshly transferred garments were carrying up to 20+ influences a vertex
and hundreds of sub-1% entries.

The order matters: limit, THEN clean, THEN normalise. Cleaning first would leave the weights that the
limit was about to remove, and normalising first would have to be redone after either change.

Usage:
    blender --background --factory-startup --python skin_clothes_to_body.py -- <file.blend>
        --body UMA_Human_Male --rig Hips --garments A,B,C [--limit 4] [--min-weight 0.01]
        [--collection Weighted_Optimised_Clothes] [--report <txt>] [--dry-run]
"""
import argparse
import os
import sys

import bpy

argv = sys.argv
args = argv[argv.index("--") + 1:] if "--" in argv else []

p = argparse.ArgumentParser(prog="skin_clothes_to_body")
p.add_argument("file")
p.add_argument("--body", default="UMA_Human_Male")
p.add_argument("--rig", default="Hips")
p.add_argument("--garments", required=True)
p.add_argument("--limit", type=int, default=4)
p.add_argument("--min-weight", type=float, default=0.01)
p.add_argument("--collection", default=None)
p.add_argument("--report", default=None)
p.add_argument("--dry-run", action="store_true")
opts = p.parse_args(args)

lines = []


def log(text):
    print(text, flush=True)
    lines.append(text)
    if opts.report:
        with open(opts.report, "w") as fh:
            fh.write("\n".join(lines) + "\n")


def weight_stats(obj):
    """Unweighted count, per-vertex influence histogram and weight-sum spread."""
    hist = {}
    unweighted = 0
    sums = []
    for v in obj.data.vertices:
        live = [g for g in v.groups if g.weight > 1e-6]
        if not live:
            unweighted += 1
            continue
        hist[len(live)] = hist.get(len(live), 0) + 1
        sums.append(sum(g.weight for g in live))
    sums.sort()
    return {
        "unweighted": unweighted,
        "hist": hist,
        "max_inf": max(hist) if hist else 0,
        "over": sum(n for k, n in hist.items() if k > opts.limit),
        "total": len(obj.data.vertices),
        "sum_p05": sums[int(len(sums) * 0.05)] if sums else 0.0,
        "sum_p50": sums[len(sums) // 2] if sums else 0.0,
    }


bpy.ops.wm.open_mainfile(filepath=opts.file)
log("SKIN file=%s" % opts.file)

body = bpy.data.objects.get(opts.body)
rig = bpy.data.objects.get(opts.rig)
if body is None or rig is None:
    raise SystemExit("need body %r and rig %r" % (opts.body, opts.rig))

target_coll = bpy.data.collections.get(opts.collection) if opts.collection else None
if opts.collection and target_coll is None:
    raise SystemExit("no collection %r" % opts.collection)
log("SKIN body=%r groups=%d   rig=%r bones=%d   target collection=%s"
    % (body.name, len(body.vertex_groups), rig.name, len(rig.data.bones),
       target_coll.name if target_coll else "<unchanged>"))

for name in [n.strip() for n in opts.garments.split(",") if n.strip()]:
    obj = bpy.data.objects.get(name)
    log("SKIN --- %r ---" % name)
    if obj is None or obj.type != "MESH":
        log("SKIN   MISSING or not a mesh")
        continue

    before = weight_stats(obj)
    log("SKIN   BEFORE  groups=%d unweighted=%d/%d  max influences=%d  verts over %d=%d  sum p50=%.4f"
        % (len(obj.vertex_groups), before["unweighted"], before["total"], before["max_inf"],
           opts.limit, before["over"], before["sum_p50"]))
    log("SKIN           influences/vertex: %s"
        % ", ".join("%d->%d" % (k, before["hist"][k]) for k in sorted(before["hist"])))

    if opts.dry_run:
        log("SKIN   dry-run: not modified")
        continue

    # Guarantee the bind, in case this runs on a garment that was never fitted.
    if obj.parent is not rig:
        obj.parent = rig
        obj.matrix_parent_inverse = rig.matrix_world.inverted()
    if not any(m.type == "ARMATURE" for m in obj.modifiers):
        amod = obj.modifiers.new("Armature", "ARMATURE")
        amod.object = rig

    # ---- transfer the body's weights
    for m in list(obj.modifiers):
        if m.type == "DATA_TRANSFER":
            obj.modifiers.remove(m)
    mod = obj.modifiers.new("WeightTransfer", "DATA_TRANSFER")
    mod.object = body
    mod.use_vert_data = True
    mod.data_types_verts = {"VGROUP_WEIGHTS"}
    mod.vert_mapping = "POLYINTERP_NEAREST"
    mod.layers_vgroup_select_src = "ALL"
    mod.layers_vgroup_select_dst = "NAME"
    mod.mix_mode = "REPLACE"
    mod.mix_factor = 1.0

    for o in bpy.context.view_layer.objects:
        o.select_set(False)
    obj.select_set(True)
    bpy.context.view_layer.objects.active = obj

    # The transfer has to sit ABOVE the armature modifier: applying a modifier that is not first applies
    # it to the already-deformed result, which for a data transfer means reading the wrong positions.
    try:
        bpy.ops.object.modifier_move_to_index(modifier=mod.name, index=0)
    except RuntimeError as exc:
        log("SKIN   note: could not reorder modifiers (%s)" % exc)
    try:
        bpy.ops.object.datalayout_transfer(modifier=mod.name)
        bpy.ops.object.modifier_apply(modifier=mod.name)
    except RuntimeError as exc:
        log("SKIN   TRANSFER FAILED: %s" % exc)
        continue

    mid = weight_stats(obj)
    log("SKIN   TRANSFERRED groups=%d unweighted=%d/%d  max influences=%d"
        % (len(obj.vertex_groups), mid["unweighted"], mid["total"], mid["max_inf"]))

    # ---- optimise: limit, then clean, then normalise (order is load-bearing)
    #
    # DONE ON THE DATA, NOT VIA bpy.ops. `bpy.ops.object.vertex_group_limit_total` returns without raising
    # in --background and does nothing at all - measured, the shirt still carried 35 vertices at 5-6
    # influences afterwards, while the neighbouring normalize_all in the same block DID apply, so the
    # context was valid and only the limit was inert. Doing all three here is deterministic and has no
    # context to get wrong.
    me = obj.data
    vgs = obj.vertex_groups

    dropped = 0
    for v in me.vertices:
        entries = sorted(((g.group, g.weight) for g in v.groups if g.weight > 0.0),
                         key=lambda t: -t[1])
        if not entries:
            continue
        kept = [entries[0]]                                   # the strongest is always kept
        kept += [e for e in entries[1:opts.limit] if e[1] >= opts.min_weight]
        keep_ids = {gid for gid, _ in kept}
        for gid, _ in entries:
            if gid not in keep_ids:
                vgs[gid].remove([v.index])
                dropped += 1
    log("SKIN   optimise: dropped %d influence(s) over the %d-bone budget or below %.3f"
        % (dropped, opts.limit, opts.min_weight))

    # Normalise in a second pass, so the weights it scales are the surviving ones.
    for v in me.vertices:
        live = [(g.group, g.weight) for g in v.groups if g.weight > 0.0]
        total = sum(w for _, w in live)
        if total <= 0.0:
            continue
        for gid, w in live:
            vgs[gid].add([v.index], w / total, "REPLACE")

    after = weight_stats(obj)
    log("SKIN   AFTER   groups=%d unweighted=%d/%d  max influences=%d  verts over %d=%d  sum p50=%.4f"
        % (len(obj.vertex_groups), after["unweighted"], after["total"], after["max_inf"],
           opts.limit, after["over"], after["sum_p50"]))
    log("SKIN           influences/vertex: %s"
        % ", ".join("%d->%d" % (k, after["hist"][k]) for k in sorted(after["hist"])))

    # Groups that name no bone on the rig would be dead weight in an engine that resolves by name.
    bones = {b.name for b in rig.data.bones}
    dangling = sorted({g.name for g in obj.vertex_groups} - bones)
    if dangling:
        log("SKIN           WARNING: %d group(s) name no bone on the rig: %s"
            % (len(dangling), dangling[:8]))

    if target_coll is not None:
        for c in list(obj.users_collection):
            c.objects.unlink(obj)
        target_coll.objects.link(obj)
        log("SKIN           moved to collection %r" % target_coll.name)

if opts.dry_run:
    log("SKIN dry-run: nothing saved")
else:
    bpy.ops.wm.save_mainfile()
    log("SKIN SAVED %s (%.1f MB)" % (opts.file, os.path.getsize(opts.file) / 1024 / 1024))
log("DONE_SKIN")
