"""Audit every FBX a batch produced: skinning, UVs, and material channels - the three things that have
silently failed in this pipeline.

An export that opens, looks right, and animates nothing has happened here already, so "the file exists"
is not a result. This checks each export for the properties a retopo must have, and reports them in one
table so a batch can be judged at a glance rather than one file at a time.

Usage:
    blender -b --factory-startup --python scripts/blender/audit_batch_exports.py -- ^
        --dir <folder with *_Retopo.fbx> [--faces 1500]
"""
import argparse
import glob
import os
import sys

import bpy


def log(m):
    print("[batch] %s" % m, flush=True)
    sys.stdout.flush()


def parse_opts():
    argv = sys.argv
    args = argv[argv.index("--") + 1:] if "--" in argv else []
    p = argparse.ArgumentParser(prog="audit_batch_exports")
    p.add_argument("--dir", required=True)
    p.add_argument("--faces", type=int, default=0, help="expected face count, for a deviation report")
    return p.parse_args(args)


def audit(path):
    for ob in list(bpy.data.objects):
        bpy.data.objects.remove(ob, do_unlink=True)
    for img in list(bpy.data.images):
        if img.users == 0:
            bpy.data.images.remove(img)

    try:
        bpy.ops.import_scene.fbx(filepath=path)
    except Exception as exc:  # noqa: BLE001
        return {"error": "%s: %s" % (type(exc).__name__, exc)}

    meshes = [o for o in bpy.data.objects if o.type == "MESH"]
    arms = [o for o in bpy.data.objects if o.type == "ARMATURE"]
    if not meshes:
        return {"error": "no mesh in the export"}

    obj = meshes[0]
    me = obj.data
    weighted = sum(1 for v in me.vertices if any(g.weight > 0 for g in v.groups))
    bound = any(m.type == "ARMATURE" and m.object is not None for m in obj.modifiers)

    # Which textures does its material actually sample? A material that exists but samples nothing
    # renders as an untextured silhouette - which is exactly what reached Unity once already.
    base = rough = norm = None
    for mat in me.materials:
        if mat is None or not mat.use_nodes:
            continue
        bsdf = next((n for n in mat.node_tree.nodes if n.type == "BSDF_PRINCIPLED"), None)
        if bsdf is None:
            continue

        def image_for(socket_name):
            s = bsdf.inputs.get(socket_name)
            if s is None or not s.is_linked:
                return None
            n = s.links[0].from_node
            img = getattr(n, "image", None)
            if img is None and n.type == "NORMAL_MAP" and n.inputs["Color"].is_linked:
                img = getattr(n.inputs["Color"].links[0].from_node, "image", None)
            return img

        base = base or image_for("Base Color")
        rough = rough or image_for("Roughness")
        norm = norm or image_for("Normal")

    return {
        "verts": len(me.vertices),
        "polys": len(me.polygons),
        "weighted": weighted,
        "groups": len(obj.vertex_groups),
        "bones": len(arms[0].data.bones) if arms else 0,
        "bound": bound,
        "uv": len(me.uv_layers) > 0,
        "base": base.name if base else None,
        "base_packed": bool(base.packed_file) if base else False,
        "rough": rough.name if rough else None,
        "normal": norm.name if norm else None,
    }


def main():
    opts = parse_opts()
    files = sorted(glob.glob(os.path.join(opts.dir, "*_Retopo.fbx")))
    if not files:
        raise SystemExit("no *_Retopo.fbx under %s" % opts.dir)

    log("auditing %d export(s) in %s" % (len(files), opts.dir))
    if opts.faces:
        log("expected face count: %d" % opts.faces)
    log("")

    rows = []
    for path in files:
        name = os.path.basename(path).replace("_Retopo.fbx", "")
        r = audit(path)
        rows.append((name, r))

    header = "%-22s %6s %6s %8s %6s %5s %5s %4s  %-26s %s" % (
        "character", "verts", "polys", "weighted", "groups", "bones", "bound", "uv", "basecolor", "normal")
    log(header)
    log("-" * len(header))

    bad = []
    for name, r in rows:
        if "error" in r:
            log("%-22s ERROR %s" % (name, r["error"]))
            bad.append((name, r["error"]))
            continue
        ok = (r["weighted"] == r["verts"] and r["bound"] and r["uv"] and r["base"] is not None)
        if not ok:
            bad.append((name, "weighted=%d/%d bound=%s uv=%s base=%s"
                        % (r["weighted"], r["verts"], r["bound"], r["uv"], r["base"])))
        log("%-22s %6d %6d %8s %6d %5d %5s %4s  %-26s %s"
            % (name, r["verts"], r["polys"], "%d/%d" % (r["weighted"], r["verts"]),
               r["groups"], r["bones"], r["bound"], r["uv"],
               (r["base"] or "<none>") + (" (packed)" if r.get("base_packed") else ""),
               r["normal"] or "<none>"))

    log("")
    if bad:
        log("PROBLEMS (%d):" % len(bad))
        for name, why in bad:
            log("  %-22s %s" % (name, why))
    else:
        log("all %d export(s) are rigged, UV'd and textured" % len(rows))
    log("DONE_BATCHAUDIT")


if __name__ == "__main__":
    main()
