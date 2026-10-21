"""Diagnose dark patches on the baked material by measuring each texture channel.

Dark patches on a baked character are almost never the geometry. They are one of:
  * a basecolour bake that came out mostly dark (wrong source, or AO baked in),
  * an emission map that is BLACK where it should be neutral - emission is ADDITIVE, so a black emission
    map is harmless, but a material mis-wired to multiply by it darkens everything,
  * a normal map on the wrong colour space, which reads as blotchy shadowing,
  * a roughness/metallic channel left at a value that kills diffuse.

This prints per-image statistics and the material's node wiring, so the cause is identified rather than
guessed at. It also compares against the ORIGINAL asset's textures, because "compared to the working
nurse" is the actual complaint.

Usage: blender -b --factory-startup --python diagnose_baked_material.py -- <baked.blend> <source.fbx>
"""
import os
import sys

import bpy

argv = sys.argv
args = argv[argv.index("--") + 1:] if "--" in argv else []
if len(args) < 2:
    raise SystemExit("usage: ... -- <baked.blend> <source.fbx>")
BAKED, SOURCE = args[0], args[1]


def log(m):
    print("[diag] %s" % m, flush=True)


def image_stats(label, img):
    """Mean/min/max of an image, sampled on a grid so a 2048x2048 does not take forever."""
    w, h = img.size
    if w == 0 or h == 0:
        log("  %-34s EMPTY (no pixel data)" % label)
        return
    px = list(img.pixels)                      # RGBA floats
    n = w * h
    # sample up to ~40k pixels
    stride = max(1, n // 40000)
    r = px[0::4][::stride]
    g = px[1::4][::stride]
    b = px[2::4][::stride]
    a = px[3::4][::stride]
    cnt = len(r)
    mean = sum(r) / cnt, sum(g) / cnt, sum(b) / cnt
    lum = [(r[i] + g[i] + b[i]) / 3.0 for i in range(cnt)]
    lum.sort()
    log("  %-34s %dx%d  meanRGB=(%.3f,%.3f,%.3f)  lum p05=%.3f p50=%.3f p95=%.3f  alphaMean=%.3f"
        % (label, w, h, mean[0], mean[1], mean[2],
           lum[int(cnt * 0.05)], lum[int(cnt * 0.50)], lum[int(cnt * 0.95)],
           sum(a) / cnt))


def report_material(mat):
    log("MATERIAL %r" % mat.name)
    if not mat.use_nodes:
        log("  NOT node-based (use_nodes=False) - fixed-function fallback")
        return
    for node in mat.node_tree.nodes:
        if node.type == "TEX_IMAGE":
            img = node.image
            log("  node %-22r type=TEX_IMAGE image=%r colorspace=%s"
                % (node.name, img.name if img else None,
                   img.colorspace_settings.name if img else "-"))
            for out in node.outputs:
                for link in out.links:
                    log("      %s -> %s.%s" % (out.name, link.to_node.name, link.to_socket.name))
        elif node.type == "BSDF_PRINCIPLED":
            for sock in ("Base Color", "Metallic", "Roughness", "Emission Color", "Emission Strength",
                         "Alpha", "Normal"):
                s = node.inputs.get(sock)
                if s is None:
                    continue
                if s.is_linked:
                    log("  %-16s <- %s.%s" % (sock, s.links[0].from_node.name,
                                              s.links[0].from_socket.name))
                else:
                    val = s.default_value
                    try:
                        val = tuple(round(v, 3) for v in val)
                    except TypeError:
                        val = round(val, 3)
                    log("  %-16s = %s (unlinked)" % (sock, val))


# ---- the baked result
bpy.ops.wm.open_mainfile(filepath=BAKED)
mesh = bpy.data.objects.get("Nurse")
log("=== BAKED: %s" % os.path.basename(BAKED))
log("mesh %r verts=%d uv=%s mats=%s"
    % (mesh.name, len(mesh.data.vertices),
       [u.name for u in mesh.data.uv_layers],
       [m.name if m else None for m in mesh.data.materials]))
for m in mesh.data.materials:
    if m:
        report_material(m)
log("images in file:")
for img in bpy.data.images:
    if img.users and img.name not in {"Render Result", "Viewer Node"}:
        image_stats(img.name, img)

# ---- the original, for comparison
log("")
log("=== ORIGINAL: %s" % os.path.basename(SOURCE))
bpy.ops.wm.read_factory_settings(use_empty=True)
bpy.ops.import_scene.fbx(filepath=SOURCE)
src = max((o for o in bpy.data.objects if o.type == "MESH"),
          key=lambda o: len(o.data.vertices), default=None)
if src is None:
    log("  no mesh imported from the source")
else:
    log("mesh %r verts=%d mats=%s" % (src.name, len(src.data.vertices),
                                      [m.name if m else None for m in src.data.materials]))
    for m in src.data.materials:
        if m:
            report_material(m)
log("images in source file:")
for img in bpy.data.images:
    if img.users and img.name not in {"Render Result", "Viewer Node"}:
        try:
            image_stats(img.name, img)
        except Exception as exc:  # noqa: BLE001
            log("  %-34s could not read: %s" % (img.name, exc))

log("DONE_DIAG")
