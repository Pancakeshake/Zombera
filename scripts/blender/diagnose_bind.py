"""Diagnose why a swapped mesh does not deform, by checking the three things a bind needs.

The swap's own bind test reported 0/749 vertices moving while the world heights matched to 0.3 mm, so the
mesh is in the right SPACE and the problem is the bind itself. An armature modifier deforms a vertex only
when that vertex has a nonzero weight in a group whose name matches a BONE. So this reports, for the mesh
as loaded: the group names, how many vertices each actually weights, and which of those names exist as
bones on the armature.

Usage:
    blender -b --factory-startup --python scripts/blender/diagnose_bind.py -- ^
        --mesh <retopo_rigged.blend> [--armature <source.fbx>]
"""
import argparse
import sys

import bpy


def log(m):
    print("[bind] %s" % m, flush=True)
    sys.stdout.flush()


def parse_opts():
    argv = sys.argv
    args = argv[argv.index("--") + 1:] if "--" in argv else []
    p = argparse.ArgumentParser(prog="diagnose_bind")
    p.add_argument("--mesh", required=True)
    p.add_argument("--armature", default=None)
    return p.parse_args(args)


def main():
    opts = parse_opts()

    for ob in list(bpy.data.objects):
        bpy.data.objects.remove(ob, do_unlink=True)
    bpy.ops.wm.open_mainfile(filepath=opts.mesh)

    obj = next((o for o in bpy.data.objects if o.type == "MESH"), None)
    if obj is None:
        raise SystemExit("no mesh in %s" % opts.mesh)
    log("mesh '%s' in its OWN file: verts=%d polys=%d groups=%d"
        % (obj.name, len(obj.data.vertices), len(obj.data.polygons), len(obj.vertex_groups)))
    log("  modifiers=%s parent=%s"
        % ([(m.type, getattr(m, 'object', None).name if getattr(m, 'object', None) else None)
            for m in obj.modifiers],
           obj.parent.name if obj.parent else "-"))

    # Per-group weight mass: a group that exists but weights nothing is the classic silent failure.
    totals = {}
    for v in obj.data.vertices:
        for g in v.groups:
            if g.weight > 0:
                totals[g.group] = totals.get(g.group, 0) + 1
    log("  group weight coverage (%d groups with any weight):" % len(totals))
    for gi, g in enumerate(obj.vertex_groups):
        log("    %-18s weighted_verts=%d" % (g.name, totals.get(gi, 0)))

    if opts.armature:
        # Load the source rig and compare names.
        bpy.ops.import_scene.fbx(filepath=opts.armature)
        arm = next((o for o in bpy.data.objects if o.type == "ARMATURE"), None)
        if arm is None:
            log("no armature in %s" % opts.armature)
        else:
            bones = set(b.name for b in arm.data.bones)
            groups = set(g.name for g in obj.vertex_groups)
            log("")
            log("armature '%s' bones=%d  object_scale=%s"
                % (arm.name, len(bones), tuple(round(v, 6) for v in arm.scale)))
            log("  groups with NO matching bone: %s" % sorted(groups - bones) or "none")
            log("  bones with NO matching group: %s" % sorted(bones - groups) or "none")
            log("  matching names: %d" % len(groups & bones))
    log("DONE_BIND")


main()
