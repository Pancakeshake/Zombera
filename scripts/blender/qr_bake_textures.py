"""Bake the pre-remesh high-poly look onto the remeshed low-poly mesh.

WHY BAKING AND NOT PROJECTION. Planar UV projection was tried first and its ceiling is set by the
source atlas, which is heavily fragmented:

    UV_ISLANDS          793
    LARGEST_ISLAND      7.0% of the source faces
    ISLANDS_FOR_90PCT   241

A 5,000-quad remesh makes each face far larger than one island, so almost every face straddles several
charts and a per-face projection pulls texture from islands that are not adjacent on the model. The
result is legible but speckled - measured, and visible as scattered fragments across the face and torso.

Baking sidesteps this entirely. It does not move UVs at all: it re-renders the source surface through
Cycles, pixel by pixel, into NEW images laid out on the remeshed mesh's own UV space. Seams stop
mattering because each output texel is sampled from wherever the geometry actually is.

REQUIREMENTS THIS SCRIPT ESTABLISHES ITSELF
  * the target needs its own non-overlapping UV layout -> Smart UV Project, since the remesh has none
  * both meshes must be co-located -> asserted by comparing world bounding boxes, because a bake that is
    silently offset produces a plausible-looking but wrong texture

Usage: blender --background --factory-startup --python qr_bake_textures.py -- ^
    <file.blend> <target> <source> <outdir> [resolution] [margin]

TO VIEW THE RESULT, hand the .blend straight to Blender:

    blender "artifacts\\qr-cli\\final\\Nurse_baked.blend"

An earlier `--open` flag reopened the result from inside the GUI timer callback and STALLED - measured:
the window came up on the pre-bake file and produced no output for nine minutes. `wm.open_mainfile`
mid-timer is unreliable. Passing the .blend as a launch argument has none of that trouble, because the
file is loaded before any script runs, so that is the documented path.
"""
import os
import sys

import bpy
from mathutils import Vector

argv = sys.argv
args = argv[argv.index("--") + 1:] if "--" in argv else []
if len(args) < 4:
    raise SystemExit("usage: ... -- <file.blend> <target> <source> <outdir> [res] [margin]")
SRC, TARGET_NAME, SOURCE_NAME, OUT_DIR = args[0], args[1], args[2], args[3]
RES = int(args[4]) if len(args) > 4 else 2048
MARGIN = int(args[5]) if len(args) > 5 else 16

os.makedirs(OUT_DIR, exist_ok=True)


def main():

    bpy.ops.wm.open_mainfile(filepath=SRC)

    target = bpy.data.objects.get(TARGET_NAME)
    source = bpy.data.objects.get(SOURCE_NAME)
    if target is None or source is None:
        raise SystemExit("need both %r and %r" % (TARGET_NAME, SOURCE_NAME))


    def world_bounds(obj):
        pts = [obj.matrix_world @ Vector(c) for c in obj.bound_box]
        lo = Vector((min(p.x for p in pts), min(p.y for p in pts), min(p.z for p in pts)))
        hi = Vector((max(p.x for p in pts), max(p.y for p in pts), max(p.z for p in pts)))
        return lo, hi


    tlo, thi = world_bounds(target)
    slo, shi = world_bounds(source)
    delta = ((tlo + thi) * 0.5) - ((slo + shi) * 0.5)
    size_t = thi - tlo
    size_s = shi - slo
    print("TARGET %r bounds size=%s" % (target.name, tuple(round(v, 4) for v in size_t)))
    print("SOURCE %r bounds size=%s" % (source.name, tuple(round(v, 4) for v in size_s)))
    print("CENTRE_DELTA %s  (must be ~0 for a bake to line up)" % (tuple(round(v, 4) for v in delta),))
    if delta.length > max(size_t) * 0.02:
        raise SystemExit("meshes are not co-located (delta %.4f); bake would be misaligned" % delta.length)
    if abs(size_t.z - size_s.z) > max(size_t.z, size_s.z) * 0.05:
        raise SystemExit("mesh sizes differ by >5%% on Z (%.4f vs %.4f); bake would be stretched"
                         % (size_t.z, size_s.z))

    # ---- UV-unwrap the target. The remesh has no usable layout of its own.
    scene = bpy.context.scene
    bpy.ops.object.select_all(action="DESELECT")
    target.select_set(True)
    bpy.context.view_layer.objects.active = target
    bpy.ops.object.mode_set(mode="EDIT")
    bpy.ops.mesh.select_all(action="SELECT")
    bpy.ops.uv.smart_project(angle_limit=1.15, island_margin=0.004)
    bpy.ops.object.mode_set(mode="OBJECT")
    uv = target.data.uv_layers.active
    print("SMART_PROJECT done; uv layer=%r loops=%d" % (uv.name, len(uv.data)))

    # ---- Build the bake pair.
    scene.render.engine = "CYCLES"
    scene.cycles.device = "CPU"
    scene.cycles.samples = 4
    scene.cycles.use_denoising = False
    scene.render.bake.margin = MARGIN
    scene.render.bake.use_clear = True

    source.hide_render = False
    for slot in source.data.materials:
        pass


    def find_source_material():
        mats = [m for m in source.data.materials if m and m.use_nodes]
        if not mats:
            raise SystemExit("source has no node material to bake from")
        return mats[0]


    src_mat = find_source_material()
    print("SOURCE_MATERIAL %r" % src_mat.name)

    # Which image feeds which Principled input? Bake each channel into its own new image so the result has
    # the same shape as the original material.
    principled = next((n for n in src_mat.node_tree.nodes if n.type == "BSDF_PRINCIPLED"), None)
    if principled is None:
        raise SystemExit("source material has no Principled BSDF")


    def upstream_image(socket):
        """Walk back from a Principled input to an image texture, if one feeds it."""
        if not socket.is_linked:
            return None
        node = socket.links[0].from_node
        for _ in range(4):
            if node is None:
                return None
            if node.type == "TEX_IMAGE":
                return node.image
            nxt = None
            for inp in node.inputs:
                if inp.is_linked:
                    nxt = inp.links[0].from_node
                    break
            node = nxt
        return None


    CHANNELS = [
        # There is no BASE_COLOR bake type. The albedo pass is DIFFUSE with the direct and indirect
        # lighting passes switched off, leaving the colour input alone - which is why the bake call below
        # sets those two flags for this entry only.
        ("basecolor", "DIFFUSE", "Base Color", "sRGB"),
        ("roughness", "ROUGHNESS", "Roughness", "Non-Color"),
        ("normal", "NORMAL", "Normal", "Non-Color"),
        ("emission", "EMIT", "Emission Color", "sRGB"),
    ]

    baked = {}
    for label, bake_type, socket_name, colorspace in CHANNELS:
        sock = principled.inputs.get(socket_name)
        if sock is None:
            print("SKIP %s: no %r socket" % (label, socket_name))
            continue
        if not sock.is_linked:
            print("SKIP %s: %r is not linked" % (label, socket_name))
            continue

        img = bpy.data.images.new("bake_%s" % label, width=RES, height=RES, alpha=False)
        img.colorspace_settings.name = colorspace

        # A dedicated material slot holds the target image, and every material used during the bake must
        # have an active image node or Cycles refuses.
        bake_mat = bpy.data.materials.new("bake_%s_mat" % label)
        bake_mat.use_nodes = True
        nt = bake_mat.node_tree
        tex_node = nt.nodes.new("ShaderNodeTexImage")
        tex_node.image = img
        nt.nodes.active = tex_node

        target.data.materials.clear()
        target.data.materials.append(bake_mat)

        print("BAKING %s (%s) at %dx%d ..." % (label, bake_type, RES, RES), flush=True)
        bpy.ops.object.select_all(action="DESELECT")
        target.select_set(True)
        source.select_set(True)
        bpy.context.view_layer.objects.active = target

        try:
            bpy.ops.object.bake(
                type=bake_type,
                use_selected_to_active=True,
                cage_extrusion=max(size_t) * 0.02,
                use_clear=True,
                margin=MARGIN,
                # Albedo only: without these two the DIFFUSE bake would include shading, baking the
                # lighting of the source scene into the texture instead of its colour.
                pass_filter={"COLOR"} if bake_type == "DIFFUSE" else set(),
            )
        except Exception as exc:  # noqa: BLE001
            print("BAKE_FAILED %s: %s: %s" % (label, type(exc).__name__, exc))
            continue

        out_path = os.path.join(OUT_DIR, "%s_%s_%d.png" % (TARGET_NAME, label, RES))
        img.filepath_raw = out_path
        img.file_format = "PNG"
        img.save()
        baked[label] = out_path
        print("BAKED %s -> %s" % (label, out_path), flush=True)

    print("BAKED_CHANNELS %s" % list(baked.keys()))

    # ---- Rebuild the target's material around the baked images.
    new_mat = bpy.data.materials.new("%s_baked" % TARGET_NAME)
    new_mat.use_nodes = True
    nt = new_mat.node_tree
    nodes, links = nt.nodes, nt.links
    bsdf = next(n for n in nodes if n.type == "BSDF_PRINCIPLED")
    bsdf.inputs["Metallic"].default_value = 0.0
    bsdf.inputs["Roughness"].default_value = 0.85

    for label, bake_type, socket_name, colorspace in CHANNELS:
        if label not in baked:
            continue
        tex = nodes.new("ShaderNodeTexImage")
        tex.image = bpy.data.images.load(baked[label])
        tex.image.colorspace_settings.name = colorspace
        tex.location = (-700, 300 - 300 * len([k for k in baked if k <= label]))

        if label == "normal":
            nm = nodes.new("ShaderNodeNormalMap")
            nm.location = (-300, -200)
            links.new(tex.outputs["Color"], nm.inputs["Color"])
            links.new(nm.outputs["Normal"], bsdf.inputs["Normal"])
        elif label == "emission":
            links.new(tex.outputs["Color"], bsdf.inputs["Emission Color"])
        else:
            target_socket = "Base Color" if label == "basecolor" else "Roughness"
            links.new(tex.outputs["Color"], bsdf.inputs[target_socket])

    target.data.materials.clear()
    target.data.materials.append(new_mat)
    print("REBUILT_MATERIAL %r with %d baked textures" % (new_mat.name, len(baked)))

    # Pack the baked images into the .blend. They are written to disk as well, but packing means the file
    # still renders if it is moved or the bake folder is cleaned up - the same reason the source textures
    # are packed, and the failure mode (external images silently missing) is easy to miss.
    for img in bpy.data.images:
        if img.name.startswith("bake_") or (img.filepath and os.path.basename(img.filepath).startswith(TARGET_NAME)):
            try:
                if not img.packed_file:
                    img.pack()
                    print("PACKED %r" % img.name)
            except Exception as exc:  # noqa: BLE001
                print("PACK_FAILED %r: %s" % (img.name, exc))

    # The source is no longer needed in the render.
    source.hide_render = True

    OUT_BLEND = os.path.join(OUT_DIR, "%s_baked.blend" % TARGET_NAME)
    bpy.ops.wm.save_as_mainfile(filepath=OUT_BLEND)
    print("SAVED %s" % OUT_BLEND)
    print("DONE_BAKE")
    print("VIEW IT WITH: blender \"%s\"" % OUT_BLEND)


# ---- Defer in GUI mode -------------------------------------------------------------------------
# MEASURED: in GUI mode a --python script runs BEFORE the window finishes initialising, so the first
# context-sensitive operator dies with
#     RuntimeError: Operator bpy.ops.object.mode_set.poll() Context missing active object
# That does not happen under --background, which is why the earlier background bakes worked and the GUI
# one failed.
#
# The deferral MUST return rather than raise: raise SystemExit(0) propagated out of the script and quit
# the whole Blender process before the timer could fire. Re-entering the file with runpy, guarded by an
# env flag set inside the callback, keeps this idempotent - the re-entered run sees the flag and runs
# main() directly.
_RERUN_ENV = "_QR_BAKE_RERUNNING"


def _rerun():
    import runpy
    os.environ[_RERUN_ENV] = "1"
    try:
        runpy.run_path(os.path.abspath(__file__), run_name="__main__")
    except Exception:  # noqa: BLE001
        import traceback
        print("deferred run FAILED:\n%s" % traceback.format_exc())


if not bpy.app.background and os.environ.get(_RERUN_ENV) != "1":
    print("GUI mode: deferring to the first timer tick so the context is ready")
    bpy.app.timers.register(_rerun, first_interval=0.5)
else:
    main()
