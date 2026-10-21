"""Audit a .blend's Retopo collection: counts, rig, and whether each material actually samples textures.

The question this answers is "is the right asset in here", which a collection listing cannot:
it reports vertex/poly counts, whether the mesh is bound and weighted, and - the part that has silently
failed twice in this project - what each material's channels are actually wired to. A material that exists
but samples nothing renders as a white silhouette, and looks perfectly fine in an outliner.

Usage:
    blender -b --factory-startup --python scripts/blender/audit_retopo_collection.py -- ^
        --blend <Master.blend> [--collection Retopo]
"""
import argparse
import sys

import bpy


def log(m):
    print("[audit] %s" % m, flush=True)
    sys.stdout.flush()


def parse_opts():
    argv = sys.argv
    args = argv[argv.index("--") + 1:] if "--" in argv else []
    p = argparse.ArgumentParser(prog="audit_retopo_collection")
    p.add_argument("--blend", required=True)
    p.add_argument("--collection", default="Retopo")
    return p.parse_args(args)


def describe_material(mat):
    if mat is None:
        return ["      material=<none>"]
    out = ["      material '%s'  shader=%s" % (mat.name, mat.node_tree is not None and "nodes" or "?")]
    if not mat.use_nodes:
        out.append("        does not use nodes")
        return out
    bsdf = next((n for n in mat.node_tree.nodes if n.type == "BSDF_PRINCIPLED"), None)
    if bsdf is None:
        out.append("        no Principled BSDF")
        return out
    for socket in ("Base Color", "Roughness", "Normal", "Metallic", "Emission Color"):
        s = bsdf.inputs.get(socket)
        if s is None:
            continue
        if not s.is_linked:
            try:
                v = tuple(round(x, 3) for x in s.default_value)
            except TypeError:
                v = s.default_value
            out.append("        %-14s constant %s" % (socket, v))
            continue
        node = s.links[0].from_node
        img = getattr(node, "image", None)
        if img is None and node.type == "NORMAL_MAP" and node.inputs["Color"].is_linked:
            img = getattr(node.inputs["Color"].links[0].from_node, "image", None)
        if img is None:
            out.append("        %-14s <- %s (NO IMAGE)" % (socket, node.type))
        else:
            out.append("        %-14s <- '%s' %dx%d %s"
                       % (socket, img.name, img.size[0], img.size[1],
                          "packed" if img.packed_file else "file"))
    return out


def main():
    opts = parse_opts()
    bpy.ops.wm.open_mainfile(filepath=opts.blend)

    coll = bpy.data.collections.get(opts.collection)
    if coll is None:
        raise SystemExit("no collection '%s' in %s" % (opts.collection, opts.blend))

    log("collection '%s' holds %d objects" % (coll.name, len(coll.objects)))
    meshes = [o for o in coll.objects if o.type == "MESH"]
    arms = [o for o in coll.objects if o.type == "ARMATURE"]
    log("  meshes=%d armatures=%d" % (len(meshes), len(arms)))

    for obj in sorted(meshes, key=lambda o: o.name):
        me = obj.data
        tris = sum(len(p.vertices) - 2 for p in me.polygons)
        weighted = sum(1 for v in me.vertices if any(g.weight > 0 for g in v.groups))
        bound = [m for m in obj.modifiers if m.type == "ARMATURE"]
        log("")
        log("  '%s'  verts=%d polys=%d tris=%d" % (obj.name, len(me.vertices), len(me.polygons), tris))
        log("      uv=%s  vgroups=%d  weighted=%d/%d"
            % ([l.name for l in me.uv_layers] or "NONE", len(obj.vertex_groups), weighted, len(me.vertices)))
        log("      parent=%s  armature_modifier=%s"
            % (obj.parent.name if obj.parent else "-",
               (bound[0].object.name if bound and bound[0].object else "<unassigned>")))
        for mat in me.materials:
            for line in describe_material(mat):
                log(line)

    log("")
    log("armatures in collection:")
    for a in sorted(arms, key=lambda o: o.name):
        log("  '%s' bones=%d scale=%s" % (a.name, len(a.data.bones), tuple(round(v, 4) for v in a.scale)))
    log("DONE_AUDIT")


main()
