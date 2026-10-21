"""Assemble the finished SWAT retopo: correct padded textures wired by CHANNEL, then export.

WHY THIS EXISTS. `rig_with_padded.py` swaps textures by matching filename stems, and the SWAT's names do
not line up: the baked channels are `char1_basecolor/roughness/normal`, while the material slot was called
`Material_1_basecolor`. Measured result of that mismatch - it swapped 1 of 3 channels, reported
`missing: ['Material_1_basecolor.001']`, and the other two channels silently kept the original packed
texture. The padded atlas was correct on disk and simply never reached the export.

So the channels are wired EXPLICITLY here, by socket, from a known file each. Anything expected but absent
is an error rather than a quiet fallback, because a silently-unswapped normal map is exactly the defect
that made the Nurse render flat.

Usage:
    blender -b --factory-startup --python scripts/blender/assemble_retopo_export.py -- ^
        --rigged <rigged.blend> --padded-dir <dir> --object char1 ^
        --out-blend <final.blend> --fbx <out.fbx> [--basecolor X --roughness Y --normal Z]
"""
import argparse
import os
import sys

import bpy


def log(m):
    print("[asm] %s" % m, flush=True)
    sys.stdout.flush()


def parse_opts():
    argv = sys.argv
    args = argv[argv.index("--") + 1:] if "--" in argv else []
    p = argparse.ArgumentParser(prog="assemble_retopo_export")
    p.add_argument("--rigged", required=True)
    p.add_argument("--padded-dir", required=True)
    p.add_argument("--object", default=None)
    p.add_argument("--out-blend", required=True)
    p.add_argument("--fbx", required=True)
    p.add_argument("--basecolor", default="basecolor")
    p.add_argument("--roughness", default="roughness")
    p.add_argument("--normal", default="normal")
    return p.parse_args(args)


def find(padded_dir, hint):
    """The one file in padded_dir whose name contains `hint`."""
    if not os.path.isdir(padded_dir):
        return None
    hits = [f for f in os.listdir(padded_dir)
            if hint.lower() in f.lower() and f.lower().endswith(".png")]
    if len(hits) == 1:
        return os.path.join(padded_dir, hits[0])
    if not hits:
        return None
    # More than one: prefer the shortest name, which is the plain channel rather than a variant.
    hits.sort(key=len)
    log("  note: %d files match '%s'; using '%s'" % (len(hits), hint, hits[0]))
    return os.path.join(padded_dir, hits[0])


def main():
    opts = parse_opts()
    bpy.ops.wm.open_mainfile(filepath=opts.rigged)

    obj = bpy.data.objects.get(opts.object) if opts.object else None
    if obj is None:
        obj = next((o for o in bpy.data.objects if o.type == "MESH"), None)
    if obj is None:
        raise SystemExit("no mesh in %s" % opts.rigged)

    mats = [m for m in obj.data.materials if m]
    if not mats:
        raise SystemExit("mesh '%s' has no material" % obj.name)
    mat = mats[0]
    log("object '%s'  material '%s'" % (obj.name, mat.name))

    bsdf = next((n for n in mat.node_tree.nodes if n.type == "BSDF_PRINCIPLED"), None)
    if bsdf is None:
        raise SystemExit("material has no Principled BSDF")

    wanted = {
        "Base Color": (find(opts.padded_dir, opts.basecolor), "sRGB", False),
        "Roughness": (find(opts.padded_dir, opts.roughness), "Non-Color", False),
        "Normal": (find(opts.padded_dir, opts.normal), "Non-Color", True),
    }

    missing = [k for k, v in wanted.items() if v[0] is None]
    if missing:
        raise SystemExit("these channels have no padded file in %s: %s"
                         % (opts.padded_dir, missing))

    nt = mat.node_tree
    for socket_name, (path, cs, is_normal) in wanted.items():
        img = bpy.data.images.load(path, check_existing=False)
        img.colorspace_settings.name = cs
        node = nt.nodes.new("ShaderNodeTexImage")
        node.image = img
        node.label = os.path.basename(path)

        sock = bsdf.inputs.get(socket_name)
        if sock is None:
            raise SystemExit("no %r socket" % socket_name)
        for link in list(sock.links):
            nt.links.remove(link)
        if is_normal:
            nmap = nt.nodes.new("ShaderNodeNormalMap")
            nt.links.new(node.outputs["Color"], nmap.inputs["Color"])
            nt.links.new(nmap.outputs["Normal"], sock)
        else:
            nt.links.new(node.outputs["Color"], sock)
        log("  wired %-14s <- %s (%s)" % (socket_name, os.path.basename(path), cs))

    # No metal map in this set; tactical gear is not metallic.
    if "Metallic" in bsdf.inputs:
        bsdf.inputs["Metallic"].default_value = 0.0

    # Report the final state, so "wired" is measured rather than assumed.
    log("")
    log("final channel state:")
    for socket_name in ("Base Color", "Roughness", "Normal", "Metallic", "Emission Color"):
        s = bsdf.inputs.get(socket_name)
        if s is None:
            continue
        if not s.is_linked:
            try:
                v = tuple(round(x, 3) for x in s.default_value)
            except TypeError:
                v = s.default_value
            log("  %-15s unlinked constant=%s" % (socket_name, v))
        else:
            n = s.links[0].from_node
            img = getattr(n, "image", None)
            if img is None and n.type == "NORMAL_MAP" and n.inputs["Color"].is_linked:
                img = getattr(n.inputs["Color"].links[0].from_node, "image", None)
            log("  %-15s <- %s" % (socket_name, img.name if img else n.type))

    bpy.ops.wm.save_as_mainfile(filepath=opts.out_blend)
    log("saved %s" % opts.out_blend)

    # Delete every duplicate before exporting.
    #
    # The retopo leaves a `Retopo_<name>` engine duplicate, and the rig stage leaves the original
    # imported source mesh and armature beside the fitted ones. Measured on the SWAT: the file held two
    # meshes ('char1' weighted 5758/5758, 'Retopo_char1' weighted 0/5758) and two armatures. An export
    # that picks the wrong pair produces an FBX that opens fine and has NO skinning - the mesh looks
    # right and nothing animates - which is exactly what happened on the first attempt.
    arm = obj.find_armature()
    if arm is None:
        raise SystemExit("mesh '%s' has no armature modifier; refusing to export a static mesh" % obj.name)

    removed = []
    for other in list(bpy.data.objects):
        if other in (obj, arm):
            continue
        if other.type in ("MESH", "ARMATURE"):
            removed.append("%s(%s)" % (other.name, other.type))
            bpy.data.objects.remove(other, do_unlink=True)
    log("removed duplicates before export: %s" % (removed or "none"))

    weighted = sum(1 for v in obj.data.vertices if any(g.weight > 0 for g in v.groups))
    log("exporting '%s' (weighted %d/%d) + '%s' (%d bones) + %d texture nodes"
        % (obj.name, weighted, len(obj.data.vertices), arm.name, len(arm.data.bones),
           sum(1 for n in mat.node_tree.nodes if n.type == "TEX_IMAGE")))

    bpy.ops.object.select_all(action="DESELECT")
    obj.select_set(True)
    arm.select_set(True)
    bpy.context.view_layer.objects.active = obj
    bpy.ops.export_scene.fbx(
        filepath=opts.fbx,
        use_selection=True,
        object_types={"MESH", "ARMATURE"},
        apply_scale_options="FBX_SCALE_NONE",
        global_scale=1.0,
        axis_forward="-Z",
        axis_up="Y",
        add_leaf_bones=False,
        bake_anim=False,
        path_mode="COPY",
        embed_textures=False,
        use_mesh_modifiers=False,
        use_armature_deform_only=False,
    )
    log("WROTE %s" % opts.fbx)

    # Re-import into a clean scene and verify, because "exported" is not "imported correctly".
    for o in list(bpy.data.objects):
        bpy.data.objects.remove(o, do_unlink=True)
    bpy.ops.import_scene.fbx(filepath=opts.fbx)
    meshes = [o for o in bpy.data.objects if o.type == "MESH"]
    arms = [o for o in bpy.data.objects if o.type == "ARMATURE"]
    for m in meshes:
        weighted = sum(1 for v in m.data.vertices if any(g.weight > 0 for g in v.groups))
        log("verify: mesh '%s' verts=%d polys=%d uv=%s vgroups=%d weighted=%d/%d"
            % (m.name, len(m.data.vertices), len(m.data.polygons),
               [l.name for l in m.data.uv_layers] or "NONE",
               len(m.vertex_groups), weighted, len(m.data.vertices)))
    for a in arms:
        log("verify: armature '%s' bones=%d" % (a.name, len(a.data.bones)))
    log("DONE_ASM")


main()
