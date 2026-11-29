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

import bmesh
import bpy
from mathutils import Vector
from mathutils.bvhtree import BVHTree

argv = sys.argv
args = argv[argv.index("--") + 1:] if "--" in argv else []
if len(args) < 4:
    raise SystemExit("usage: ... -- <file.blend> <target> <source> <outdir> [res] [margin] "
                     "[--fit-tolerance METRES]")
SRC, TARGET_NAME, SOURCE_NAME, OUT_DIR = args[0], args[1], args[2], args[3]
RES = int(args[4]) if len(args) > 4 else 2048
MARGIN = int(args[5]) if len(args) > 5 else 16

# BOUNDING BOXES ARE A PROXY, AND A CRUDE ONE. The default Z-size check exists to catch a bake that
# would be silently stretched, but it fails shapes whose silhouette legitimately changes -- a hat brim
# and a boot toe both round off under a quad remesh while the surfaces still coincide within
# millimetres. Measured on Camo_Hat: bounding-box Z -7.6% (the guard's threshold is 5%), yet the
# MAXIMUM target->source surface distance was 5.4 mm on a 0.95 m object, i.e. the fit was excellent.
# Passing this flag replaces the box proxy with the measurement it was standing in for.
FIT_TOLERANCE = None
if "--fit-tolerance" in args:
    FIT_TOLERANCE = float(args[args.index("--fit-tolerance") + 1])
# A caller that has already built a deliberate seam layout (AgentScripts/helmet/prepare_helmet_bake.py)
# can keep it. Smart UV Project splits wherever the angle passes 66 degrees, which on a beveled helmet
# produced 84 islands against the hand-marked layout's ~20.
KEEP_UV = "--keep-uv" in args

# ---- MATERIAL-ID CHANNEL (opt-in, OFF BY DEFAULT) -------------------------------------------------
# The ordinary bake collapses every SOURCE material into one baked material, so nothing downstream can
# tell which texels came from denim, leather, buttons or a trim. `--matid` adds a flat colour ID map in
# the SAME UV0 space as the other channels, plus a JSON legend. It is off by default so every existing
# invocation and every SHA proof is byte-for-byte unchanged.
#
# `--matid-only` bakes and writes the ID map/legend alone. It is what the 40-garment backfill uses: the
# four beauty channels are expensive and already exist, while the ID map is a new output. It still runs
# the same UV setup, source/target co-location checks and bake operator as the beauty channels.
MATID = "--matid" in args
MATID_ONLY = "--matid-only" in args
MATID_NAME = TARGET_NAME
if "--matid-name" in args:
    MATID_NAME = args[args.index("--matid-name") + 1]

os.makedirs(OUT_DIR, exist_ok=True)


# A fixed, deterministic palette. Colours are far apart in sRGB so a nearest-colour pass can never
# confuse two IDs, and none is pure black (the unpainted background) or near-white.
MATID_PALETTE = [
    (230, 25, 75), (60, 180, 75), (255, 225, 25), (0, 130, 200), (245, 130, 48),
    (145, 30, 180), (70, 240, 240), (240, 50, 230), (210, 245, 60), (0, 128, 128),
    (170, 110, 40), (128, 0, 0), (128, 128, 0), (0, 0, 128), (128, 0, 128),
    (128, 128, 128), (255, 255, 255), (32, 32, 32), (200, 100, 160), (100, 200, 160),
]


def _srgb_to_linear(c):
    c = max(0.0, min(1.0, c))
    return c / 12.92 if c <= 0.04045 else ((c + 0.055) / 1.055) ** 2.4


def _linear_to_srgb(c):
    c = max(0.0, min(1.0, c))
    return c * 12.92 if c <= 0.0031308 else 1.055 * (c ** (1.0 / 2.4)) - 0.055


def _matid_colors(count):
    """Deterministic distinct sRGB colours for `count` source materials."""
    out = []
    golden = 0.6180339887498949
    for i in range(max(1, count)):
        if i < len(MATID_PALETTE):
            out.append(MATID_PALETTE[i])
            continue
        # Golden-angle hue with fixed high saturation/value, quantised to bytes, avoiding duplicates.
        import colorsys
        h = (i * golden) % 1.0
        r, g, b = colorsys.hsv_to_rgb(h, 0.78, 0.95)
        trip = (int(round(r * 255)), int(round(g * 255)), int(round(b * 255)))
        while trip in out:
            h = (h + golden) % 1.0
            r, g, b = colorsys.hsv_to_rgb(h, 0.78, 0.95)
            trip = (int(round(r * 255)), int(round(g * 255)), int(round(b * 255)))
        out.append(trip)
    return out


def _flat_emission_material(name, rgb):
    mat = bpy.data.materials.new(name)
    mat.use_nodes = True
    nodes = mat.node_tree.nodes
    nodes.clear()
    out = nodes.new("ShaderNodeOutputMaterial")
    emit = nodes.new("ShaderNodeEmission")
    emit.inputs["Color"].default_value = (_srgb_to_linear(rgb[0] / 255.0),
                                          _srgb_to_linear(rgb[1] / 255.0),
                                          _srgb_to_linear(rgb[2] / 255.0), 1.0)
    emit.inputs["Strength"].default_value = 1.0
    mat.node_tree.links.new(emit.outputs["Emission"], out.inputs["Surface"])
    return mat


def _source_images(material):
    if material is None or not getattr(material, "use_nodes", False):
        return []
    names = []
    for node in material.node_tree.nodes:
        if node.type == "TEX_IMAGE" and node.image is not None:
            names.append(node.image.name)
    return sorted(set(names))


def _flatten_and_dilate(img, res, palette, margin):
    """Force the baked ID image to flat palette colours and extend each region into the padding.

    Cycles' EMIT bake at 1 sample writes the source material's emission colour, but the PNG is 8-bit and
    a ray that lands on a material seam can still return a blend. Mapping every texel back to the NEAREST
    palette colour removes that blend, so the saved map is flat by construction. Dilation is a bounded
    multi-source flood (margin texels), which is what the other channels' bake margin does - it must not
    fill the whole empty atlas.
    """
    px = list(img.pixels)
    n = res * res
    # An 8-bit sRGB image's `pixels` are the sRGB-encoded values; a float image stores linear. Match and
    # write in whichever space this image actually uses.
    pixels_are_srgb = (img.colorspace_settings.name == "sRGB" and not img.is_float)
    palette_lin = [tuple(_srgb_to_linear(c / 255.0) for c in rgb) for rgb in palette]
    palette_srgb = [tuple(c / 255.0 for c in rgb) for rgb in palette]
    idx = [-1] * n
    counts = [0] * len(palette)

    for i in range(n):
        o = i * 4
        raw = (px[o], px[o + 1], px[o + 2])
        if max(raw) <= 0.0005:
            continue
        srgb = raw if pixels_are_srgb else tuple(_linear_to_srgb(c) for c in raw)
        best, bestd = -1, 1e9
        for j, ref in enumerate(palette_srgb):
            d = sum((srgb[k] - ref[k]) ** 2 for k in range(3))
            if d < bestd:
                best, bestd = j, d
        # A seam blend can be far from every palette entry. Leave it unknown for dilation rather than
        # inventing a region that does not exist.
        if bestd <= 0.04:
            idx[i] = best
            counts[best] += 1

    # Bounded nearest-colour dilation into the padding.
    from collections import deque
    dist = [0 if v >= 0 else 10 ** 9 for v in idx]
    q = deque(i for i, v in enumerate(idx) if v >= 0)
    while q:
        i = q.popleft()
        if dist[i] >= margin:
            continue
        x, y = i % res, i // res
        for dx, dy in ((1, 0), (-1, 0), (0, 1), (0, -1)):
            nx, ny = x + dx, y + dy
            if nx < 0 or ny < 0 or nx >= res or ny >= res:
                continue
            k = ny * res + nx
            if idx[k] < 0:
                idx[k] = idx[i]
                dist[k] = dist[i] + 1
                q.append(k)

    for i in range(n):
        o = i * 4
        if idx[i] >= 0:
            col = palette_srgb[idx[i]] if pixels_are_srgb else palette_lin[idx[i]]
            px[o], px[o + 1], px[o + 2], px[o + 3] = col[0], col[1], col[2], 1.0
        else:
            px[o], px[o + 1], px[o + 2], px[o + 3] = 0.0, 0.0, 0.0, 1.0
    img.pixels[:] = px
    return counts, sum(counts)


def bake_material_ids(target, source, res, margin, outdir, name, size_t):
    """Bake a flat ID colour per SOURCE material into `target`'s active UV layer."""
    import os

    source_name = source.name
    # Target and source must be different objects for a selected-to-active bake. For a garment whose
    # source IS the target (the build-27 set), duplicate the source and bake from the copy at the same
    # position; the geometry and material slots are identical, so the IDs are the same.
    dup = None
    if source is target or source.data is target.data:
        dup = source.copy()
        dup.data = source.data.copy()
        bpy.context.scene.collection.objects.link(dup)
        dup.matrix_world = source.matrix_world.copy()
        source = dup

    slots = list(source.data.materials)
    if not slots:
        slots = [None]
    # Keep only materials that faces actually use, but keep the slot index so the bake's own material
    # lookup matches the legend.
    used = set()
    for poly in source.data.polygons:
        used.add(poly.material_index)
    used_slots = [i for i in range(len(slots)) if i in used]
    if not used_slots:
        used_slots = [0]
    used_slots = sorted(used_slots, key=lambda i: (slots[i].name if slots[i] else "", i))
    colors = _matid_colors(len(used_slots))
    palette = [colors[k] for k in range(len(used_slots))]
    by_slot = {slot_i: k for k, slot_i in enumerate(used_slots)}

    saved_slots = list(source.data.materials)
    saved_target_mats = list(target.data.materials)
    temp_mats = []
    for k, slot_i in enumerate(used_slots):
        mat = _flat_emission_material("matid_%02d_%s" % (k, name), palette[k])
        temp_mats.append(mat)
        # Every used slot gets an emission material. An unused slot has no faces and is never sampled.
        source.data.materials[slot_i] = mat

    img = bpy.data.images.new("bake_matid_%s" % name, width=res, height=res, alpha=False)
    img.colorspace_settings.name = "sRGB"
    bake_mat = bpy.data.materials.new("bake_matid_mat_%s" % name)
    bake_mat.use_nodes = True
    nt = bake_mat.node_tree
    tex = nt.nodes.new("ShaderNodeTexImage")
    tex.image = img
    nt.nodes.active = tex
    target.data.materials.clear()
    target.data.materials.append(bake_mat)

    scene = bpy.context.scene
    saved_engine = scene.render.engine
    saved_samples = scene.cycles.samples
    scene.render.engine = "CYCLES"
    scene.cycles.device = "CPU"
    # ONE SAMPLE: with more, Cycles averages across a material seam and the ID map would carry blended
    # colours. Nearest-palette post-processing removes the residual, but 1 sample is the right default.
    scene.cycles.samples = 1
    scene.cycles.use_denoising = False
    scene.render.bake.margin = margin
    scene.render.bake.use_clear = True
    source.hide_render = False
    source.hide_viewport = False

    bpy.ops.object.select_all(action="DESELECT")
    target.select_set(True)
    source.select_set(True)
    bpy.context.view_layer.objects.active = target
    try:
        bpy.ops.object.bake(type="EMIT", use_selected_to_active=True,
                            cage_extrusion=max(size_t) * 0.02, use_clear=True, margin=margin)
        bake_error = None
    except Exception as exc:                                   # noqa: BLE001
        bake_error = "%s: %s" % (type(exc).__name__, exc)

    # Restore the objects exactly as found.
    source.data.materials.clear()
    for m in saved_slots:
        source.data.materials.append(m)
    target.data.materials.clear()
    for m in saved_target_mats:
        target.data.materials.append(m)
    scene.render.engine = saved_engine
    scene.cycles.samples = saved_samples
    if dup is not None:
        data = dup.data
        bpy.data.objects.remove(dup, do_unlink=True)
        if data.users == 0:
            bpy.data.meshes.remove(data)

    if bake_error is not None:
        for m in temp_mats:
            bpy.data.materials.remove(m)
        bpy.data.materials.remove(bake_mat)
        bpy.data.images.remove(img)
        raise SystemExit("MATID_BAKE_FAILED %s" % bake_error)

    counts, covered = _flatten_and_dilate(img, res, palette, margin)

    out_png = os.path.join(outdir, "%s_matid_%d.png" % (name, res))
    img.filepath_raw = out_png
    img.file_format = "PNG"
    img.save()
    print("BAKED matid -> %s" % out_png)

    regions = []
    for k, slot_i in enumerate(used_slots):
        mat = saved_slots[slot_i] if slot_i < len(saved_slots) else None
        regions.append({
            "color": "#%02X%02X%02X" % palette[k],
            "rgb": list(palette[k]),
            "source_material": mat.name if mat is not None else "(unassigned)",
            "images": _source_images(mat),
            "uv_share": round((counts[k] / covered) if covered else 0.0, 6),
            "texels": counts[k],
            "slot": slot_i,
        })
    legend = {
        "item": name,
        "target": target.name,
        "source": source_name,
        "resolution": res,
        "uv_layer": target.data.uv_layers.active.name if target.data.uv_layers.active else None,
        "single_material": len(regions) == 1,
        "regions": regions,
        "total_covered_texels": covered,
        "note": "flat colours, nearest assignment, %d-pixel dilation" % margin,
    }
    out_json = os.path.join(outdir, "%s_matid.json" % name)
    import json
    with open(out_json, "w", encoding="utf-8") as fh:
        json.dump(legend, fh, indent=2)
    print("WROTE_ID_LEGEND %s" % out_json)

    for m in temp_mats:
        if m.users == 0:
            bpy.data.materials.remove(m)
    if bake_mat.users == 0:
        bpy.data.materials.remove(bake_mat)
    return legend


# ---------------------------------------------------------------------------------------------------
# THE PER-ROW SWITCH DEFAULTS (phase 2b). A row that DECLARES `strip_fins` / `basecolor_guard` keeps it
# (SWITCH_HAND). A row that declares nothing is decided HERE, from what this bake already has: the
# unwrapped target mesh for the fin collapse, and the bake's own cage-hit count for the basecolor
# guard. The registry is read rather than the `QR_*` env vars because the env var cannot tell an
# explicit False from "the row declared nothing" - the PS1 sets it to `off` for both.
def _registry_paths():
    here = os.path.dirname(os.path.abspath(__file__))
    reg = os.path.join(os.path.dirname(here), "complete-asset")
    for path in (here, reg):
        if path not in sys.path:
            sys.path.insert(0, path)
    return reg


_registry_paths()
try:
    import items as _registry_items
    DECLARED = _registry_items.explicit_switches(TARGET_NAME)
    REGISTRY_KNOWN = True
except Exception as _exc:                                   # noqa: BLE001 - a hand run may have no row
    DECLARED = {}
    REGISTRY_KNOWN = False
    print("SWITCH_REGISTRY_UNAVAILABLE|%s|%s: %s" % (TARGET_NAME, type(_exc).__name__, _exc), flush=True)
try:
    import switch_auto as _switch_auto
except Exception:                                          # noqa: BLE001
    _switch_auto = None


def _env_on(name):
    return os.environ.get(name, "off").lower() in ("on", "1", "true")


def _switch_line(switch, value, reason):
    """The one line the bake prints for a switch: SWITCH_HAND when declared, SWITCH_AUTO measured."""
    if switch in DECLARED:
        print("SWITCH_HAND|%s|%s|%s" % (TARGET_NAME, switch, _fmt(value)), flush=True)
        return
    print("SWITCH_AUTO|%s|%s|%s|%s" % (TARGET_NAME, switch, _fmt(value), reason), flush=True)


def _fmt(value):
    if value is True:
        return "True"
    if value is False:
        return "False"
    if value is None:
        return "-"
    return str(value)


def _auto_strip_fins(obj):
    """Replay strip_fins' collapse on the UNWRAPPED mesh; True only if no opening loop moves."""
    try:
        import bmesh
        import switch_rules_extra as extra
        bm = bmesh.new()
        bm.from_mesh(obj.data)
        try:
            fins = extra.fin_gate(bm)
        finally:
            bm.free()
        value, reason, needs = extra.fin_verdict(fins)
        if needs or value is None:
            return False, "no fin measurement on the unwrapped mesh: %s" % reason
        return bool(value), reason
    except Exception as exc:                               # noqa: BLE001 - fail closed, never strip
        return False, "fin replay failed: %s: %s" % (type(exc).__name__, exc)


def surface_fit(target, source):
    """(median, p99, max) distance in metres from every target vertex to the source surface.

    Built in world space from bmesh rather than BVHTree.FromObject, so an object carrying a non-identity
    transform cannot be measured in the wrong space. This is the measurement the bounding-box check was
    a proxy for: two surfaces can share a box and still be offset, and can differ in a box while
    coinciding to millimetres.
    """
    def world_bm(obj):
        bm = bmesh.new()
        bm.from_mesh(obj.data)
        bm.transform(obj.matrix_world)
        bm.verts.ensure_lookup_table()
        return bm

    # KEEP BOTH BMESHES ALIVE until the tree is done with them. Building the tree from a TEMPORARY
    # (`BVHTree.FromBMesh(world_bm(source))`) crashes Blender with EXCEPTION_ACCESS_VIOLATION on the
    # first find_nearest: the temporary is freed at the end of that statement while the tree still
    # reads from it. Measured - it took the hat bake down with exit 11.
    bpy.context.view_layer.update()
    bm_source = world_bm(source)
    bm_target = world_bm(target)
    try:
        tree = BVHTree.FromBMesh(bm_source)
        ds = []
        for v in bm_target.verts:
            hit = tree.find_nearest(v.co)
            if hit and hit[0] is not None:
                ds.append((v.co - hit[0]).length)
    finally:
        bm_source.free()
        bm_target.free()
    if not ds:
        raise SystemExit("surface fit unmeasurable: no target vertex found a source face")
    ds.sort()
    n = len(ds)
    return ds[n // 2], ds[min(n - 1, int(n * 0.99))], ds[-1]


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
    # With --fit-tolerance the surface median below is the alignment gate: a reshaped glove shell's bbox centre moves
    # with its finger pose (Surgical_Gloves 31.8 mm) while a wrong frame still fails the median by tens of cm.
    if FIT_TOLERANCE is None and delta.length > max(size_t) * 0.02:
        raise SystemExit("meshes are not co-located (delta %.4f); bake would be misaligned" % delta.length)
    cage = max(size_t) * 0.02
    if FIT_TOLERANCE is None:
        if abs(size_t.z - size_s.z) > max(size_t.z, size_s.z) * 0.05:
            raise SystemExit("mesh sizes differ by >5%% on Z (%.4f vs %.4f); bake would be stretched"
                             % (size_t.z, size_s.z))
    else:
        med, p99, mx = surface_fit(target, source)
        print("FIT tolerance=%.5f  target->source median=%.5f p99=%.5f max=%.5f"
              % (FIT_TOLERANCE, med, p99, mx))
        if med > FIT_TOLERANCE:
            raise SystemExit("surface fit median %.5f m exceeds --fit-tolerance %.5f m; they are not "
                             "the same shape" % (med, FIT_TOLERANCE))
        # A reshaped target (straight glove fingers past the source's curled ones) needs rays that start beyond the
        # farthest gap, or those texels bake black.
        cage = max(cage, p99 * 1.1)
        print("CAGE extrusion=%.4f" % cage)

    # ---- OPT-IN MATERIAL-ID-ONLY RUN. No beauty channel, no unwrap, no blend write.
    if MATID_ONLY:
        uv = target.data.uv_layers.active
        if uv is None:
            raise SystemExit("--matid-only needs an existing active UV layer on %r" % target.name)
        print("MATID_ONLY target=%r source=%r uv=%r loops=%d"
              % (target.name, source.name, uv.name, len(uv.data)), flush=True)
        bake_material_ids(target, source, RES, MARGIN, OUT_DIR, MATID_NAME, size_t)
        print("DONE_MATID")
        return

    # ---- UV-unwrap the target. The remesh has no usable layout of its own.
    scene = bpy.context.scene
    bpy.ops.object.select_all(action="DESELECT")
    target.select_set(True)
    bpy.context.view_layer.objects.active = target
    if KEEP_UV:
        uv = target.data.uv_layers.active
        if uv is None:
            raise SystemExit("--keep-uv was passed but %r has no active UV layer" % target.name)
        print("KEEP_UV layer=%r loops=%d" % (uv.name, len(uv.data)))
    else:
        bpy.ops.object.mode_set(mode="EDIT")
        bpy.ops.mesh.select_all(action="SELECT")
        bpy.ops.uv.smart_project(angle_limit=1.15, island_margin=0.004)
        bpy.ops.object.mode_set(mode="OBJECT")
        uv = target.data.uv_layers.active
        print("SMART_PROJECT done; uv layer=%r loops=%d" % (uv.name, len(uv.data)))

    # ---- Collapse remesh fins BEFORE the bake. See scripts/blender/strip_fins.py for the measured gate:
    # altitude < 1.5 mm, aspect > 8 and UV area < 1e-5 selected exactly the measured fin faces and nothing
    # on the fitted controls. It must run after the unwrap (the UV-area term) and before any channel bakes
    # (a fin's handful of texels is the shard the normal/basecolor bake would otherwise colour).
    # ---- Collapse remesh fins BEFORE the bake, OPT-IN PER ROW. Default is off: on the 11 fitted controls
    # the same gate matched 0 faces on eight of them but 3 on Police_Shirt, 4 on Denim_Jacket and 4 on
    # Fur_Rimmed_Jacket - and on Fur_Rimmed the collapse consumed a 7-vertex 8.96 mm rim, so the openings
    # guard refused and the bake would abort. The 3/2/2 fin rows (Button/Denim/Gym) are re-baked with
    # `QR_STRIP_FINS=on`; a row not named keeps today's mesh. See scripts/blender/strip_fins.py.
    if "strip_fins" in DECLARED:
        _strip_want = bool(DECLARED["strip_fins"])
        _switch_line("strip_fins", _strip_want, "")
    elif not REGISTRY_KNOWN and _env_on("QR_STRIP_FINS"):
        _strip_want = True
        _switch_line("strip_fins", True, "no registry row; QR_STRIP_FINS requested")
    else:
        _strip_want, _strip_reason = _auto_strip_fins(target)
        _switch_line("strip_fins", _strip_want, _strip_reason)
    if _strip_want:
        # Loaded by FILE LOCATION: Blender does not put this script's directory on sys.path when the
        # script is launched by absolute path, which made a plain `import strip_fins` fail with
        # ModuleNotFoundError after the unwrap and abort the bake (measured on build252 Button).
        import importlib.util
        _spec = importlib.util.spec_from_file_location(
            "strip_fins", os.path.join(os.path.dirname(os.path.abspath(__file__)), "strip_fins.py"))
        _strip = importlib.util.module_from_spec(_spec)
        _spec.loader.exec_module(_strip)
        _strip.strip_fins(target, log=print)
        uv = target.data.uv_layers.active

    # ---- Build the bake pair.
    scene.render.engine = "CYCLES"
    scene.cycles.device = "CPU"
    scene.cycles.samples = 4
    scene.cycles.use_denoising = False
    scene.render.bake.margin = MARGIN
    scene.render.bake.use_clear = True

    source.hide_render = False
    # A source extracted from build383 fitted.blend keeps hide_viewport=True, and Cycles then bakes nothing:
    # "No valid selected objects" on every channel.
    source.hide_viewport = False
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
        # label, bake type, socket read from the source, colorspace, and (optionally) a socket on the
        # SOURCE material to temporarily reroute the value through - see `metallic` below.
        #
        # There is no BASE_COLOR bake type. The albedo pass is DIFFUSE with the direct and indirect
        # lighting passes switched off, leaving the colour input alone - which is why the bake call below
        # sets those two flags for this entry only.
        ("basecolor", "DIFFUSE", "Base Color", "sRGB", None),
        ("roughness", "ROUGHNESS", "Roughness", "Non-Color", None),
        ("normal", "NORMAL", "Normal", "Non-Color", None),
        ("emission", "EMIT", "Emission Color", "sRGB", None),
        # METALLIC, VIA THE EMIT ESCAPE HATCH.
        #
        # Blender has no METALLIC bake type, and DIFFUSE cannot stand in for one: its COLOR pass returns
        # `base * (1 - metallic)`, which is the complement of what is wanted and is exactly why the albedo
        # needed metallic zeroed in the first place (finding 9). EMIT reads the emission input alone and
        # passes it through untouched, so the metallic value is routed into the source's Emission Color for
        # the duration of this one bake and the original emission link is restored afterwards.
        #
        # Without this the rebuilt material hardcodes `Metallic = 0.0` and every weapon ships dielectric,
        # which for a metal asset is the most visible property. The melee weapons' metallic is
        # texture-driven with a mean around 0.49.
        ("metallic", "EMIT", "Metallic", "Non-Color", "Emission Color"),
    ]

    baked = {}
    failed = []
    for label, bake_type, socket_name, colorspace, reroute_into in CHANNELS:
        sock = principled.inputs.get(socket_name)
        if sock is None:
            print("SKIP %s: no %r socket" % (label, socket_name))
            continue
        if not sock.is_linked:
            # A rerouted channel is worth baking even when its input is a constant, because the constant
            # still has to reach the rebuilt material as a map. A channel that is neither linked nor
            # non-zero has nothing to say, so it is skipped as before.
            if reroute_into is None:
                print("SKIP %s: %r is not linked" % (label, socket_name))
                continue
            if float(sock.default_value) <= 0.001:
                print("SKIP %s: %r is neither linked nor non-zero (%.4f)"
                      % (label, socket_name, sock.default_value))
                continue

        # A reshaped target (--fit-tolerance) can have texels no ray reaches: with alpha they stay transparent, so
        # pad_baked_textures.py fills them from the nearest baked colour instead of keeping them black.
        img = bpy.data.images.new("bake_%s" % label, width=RES, height=RES, alpha=FIT_TOLERANCE is not None)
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

        # ---- REROUTE (the metallic escape hatch).
        #
        # Blender cannot bake metallic, so the value is sent through the source material's Emission Color
        # and read back with an EMIT bake. The existing emission link is remembered and restored after, so
        # the source material is left exactly as found - and the emission channel, which bakes earlier in
        # CHANNELS, has already been captured by the time this runs.
        #
        # Same RNA rule as the metallic restore further down: capture the upstream SOCKET, never the
        # NodeLink, because unlinking invalidates the link's RNA.
        reroute_restore = []
        if reroute_into is not None:
            dest = principled.inputs.get(reroute_into)
            if dest is None:
                print("SKIP %s: source has no %r socket to reroute through" % (label, reroute_into))
                continue
            src_mat = find_source_material()
            # Remember what the destination was reading and what the value was.
            dest_from = dest.links[0].from_socket if dest.is_linked else None
            dest_value = dest.default_value

            # ---- EMISSION STRENGTH MUST BE NON-ZERO, or the EMIT bake returns pure black.
            #
            # MEASURED ON THE SEDAN, and this silently broke the metallic channel on every asset that has
            # it. Blender 4.x's Principled BSDF defaults `Emission Strength` to **0.0**, and emission is
            # `Emission Color x Emission Strength`. Rerouting Metallic into Emission Color therefore
            # emitted nothing: the bake completed, reported `BAKED metallic -> ...`, and wrote an image
            # that measured `min=0.0000 max=0.0000 mean=0.0000 nonzero=0/79138` over the whole atlas.
            # `pad_baked_textures.py` then reported it as `NO ISLANDS (fully empty)` and skipped it, so
            # the only trace was one easily-overlooked log line - the exported material would have shipped
            # `Metallic = 0.0` with a black map wired into it, which is precisely the defect this escape
            # hatch was added to prevent.
            #
            # The comparison that proved it was not simply a dielectric car: the SOURCE metallic (blue
            # channel of the ORM map) measures mean=0.0623 max=0.6353 with 44% of texels non-zero. There
            # was metal to bake; the strength was zeroing it.
            #
            # Forced to 1.0 for the duration of the bake and restored with the rest of the reroute, so the
            # source material is still left exactly as found.
            strength = principled.inputs.get("Emission Strength") if reroute_into == "Emission Color" else None
            strength_from = (strength.links[0].from_socket
                             if (strength is not None and strength.is_linked) else None)
            strength_value = strength.default_value if strength is not None else None
            if strength is not None:
                if strength_from is not None:
                    src_mat.node_tree.links.remove(strength.links[0])
                strength.default_value = 1.0
                print("REROUTE %s: Emission Strength %.4f -> 1.0 (emission is colour x strength)"
                      % (label, strength_value), flush=True)

            reroute_restore.append((src_mat, dest, dest_from, dest_value,
                                    strength, strength_from, strength_value))
            if dest_from is not None:
                src_mat.node_tree.links.remove(dest.links[0])
            # Feed it from wherever the metallic value comes from: an upstream node if it is linked, or a
            # constant if it is not.
            if sock.is_linked:
                src_mat.node_tree.links.new(sock.links[0].from_socket, dest)
            else:
                dest.default_value = sock.default_value
            print("REROUTE %s: %r -> %r (%s)"
                  % (label, socket_name, reroute_into,
                     "linked" if sock.is_linked else "constant %.4f" % sock.default_value), flush=True)

        def undo_reroute():
            for (src_mat, dest, dest_from, dest_value,
                 strength, strength_from, strength_value) in reroute_restore:
                # Newly-created links are dropped by name-free lookup: `dest.links` is re-read each time so
                # nothing stale is held across the removal.
                for link in list(dest.links):
                    src_mat.node_tree.links.remove(link)
                if dest_from is not None:
                    src_mat.node_tree.links.new(dest_from, dest)
                dest.default_value = dest_value
                if strength is not None:
                    for link in list(strength.links):
                        src_mat.node_tree.links.remove(link)
                    if strength_from is not None:
                        src_mat.node_tree.links.new(strength_from, strength)
                    strength.default_value = strength_value

        # ---- METALLIC MUST BE ZERO FOR THE ALBEDO PASS.
        #
        # Blender's DIFFUSE bake with pass_filter={'COLOR'} bakes the DIFFUSE COLOUR, which for a Principled
        # BSDF is `base_color * (1 - metallic)` - a metal has no diffuse component, so its albedo is not
        # what comes out. On an organic character metallic is 0 and the distinction never shows, which is
        # why this only appeared on a weapon.
        #
        # Measured on the melee weapons in Weapons.blend, whose Metallic is texture-driven (from the
        # metallic map's red channel, mean ~0.49): the bake would return `base * 0.51` - the whole asset
        # about half as bright as it should be, varying with the metallic map, and logged as success. At
        # the limit the same bug is total: the sibling script `reunwrap_rebake.py` records a `Metallic = 1.0`
        # constant producing `lum mean=0.0000 over 60,788 samples` - a fully black albedo, reported as a
        # successful bake.
        #
        # The link has to be REMOVED, not just defaulted: a linked socket ignores default_value. Both the
        # link and the previous value are restored after the bake so the source material is left as found.
        #
        # CAPTURE THE UPSTREAM SOCKET, NOT THE LINK. Holding the `NodeLink` and calling
        # `links.new(saved_link.from_socket, socket)` after removing it raises
        # `ReferenceError: StructRNA of type NodeLink has been removed` - Blender invalidates the link's RNA
        # the moment it is unlinked, so the restore crashes AFTER a successful bake and the stage exits
        # without ever saving its output. Measured on the first Fire_Axe run: "Baking map saved to internal
        # image" followed immediately by the ReferenceError and no `_baked.blend`. The upstream socket
        # belongs to a node that still exists, so it survives the unlink.
        metallic_restore = []
        if bake_type == "DIFFUSE":
            for src_mat in source.data.materials:
                if src_mat is None or not src_mat.use_nodes:
                    continue
                src_bsdf = next((n for n in src_mat.node_tree.nodes
                                 if n.type == "BSDF_PRINCIPLED"), None)
                socket = src_bsdf.inputs.get("Metallic") if src_bsdf else None
                if socket is None:
                    continue
                from_socket = socket.links[0].from_socket if socket.is_linked else None
                metallic_restore.append((src_mat, socket, from_socket, socket.default_value))
                if from_socket is not None:
                    src_mat.node_tree.links.remove(socket.links[0])
                socket.default_value = 0.0
            if metallic_restore:
                print("METALLIC zeroed on %d source material(s) for the albedo pass"
                      % len(metallic_restore), flush=True)

        def restore_metallic():
            for src_mat, socket, from_socket, saved_value in metallic_restore:
                if from_socket is not None and not socket.is_linked:
                    src_mat.node_tree.links.new(from_socket, socket)
                socket.default_value = saved_value

        try:
            bpy.ops.object.bake(
                type=bake_type,
                use_selected_to_active=True,
                cage_extrusion=cage,
                use_clear=True,
                margin=MARGIN,
                # Albedo only: without these two the DIFFUSE bake would include shading, baking the
                # lighting of the source scene into the texture instead of its colour.
                pass_filter={"COLOR"} if bake_type == "DIFFUSE" else set(),
            )
        except Exception as exc:  # noqa: BLE001
            print("BAKE_FAILED %s: %s: %s" % (label, type(exc).__name__, exc))
            failed.append(label)
            restore_metallic()
            undo_reroute()
            continue

        restore_metallic()
        undo_reroute()
        if metallic_restore:
            print("METALLIC restored on %d source material(s)" % len(metallic_restore), flush=True)

        if label == "basecolor":
            # THE GUARD IS DECIDED FROM THE SHARE THIS BAKE MEASURES, in [5.0%, 6.5%]. Under 5% the
            # refill has nothing worth touching; above 6.5% it smeared a pale patch on the cowboy
            # boots. Measuring and refilling are the same pass in `basecolor_guard.guard`, so a
            # pending row measures first with min_share above 1 (guaranteed no-op) and refills only
            # when the share lands in the band; an explicit row takes the single old call.
            import importlib.util as _ilu
            _spec = _ilu.spec_from_file_location(
                "basecolor_guard", os.path.join(os.path.dirname(os.path.abspath(__file__)),
                                                "basecolor_guard.py"))
            _guard = _ilu.module_from_spec(_spec)
            _spec.loader.exec_module(_guard)
            _lo = _switch_auto.BASECOLOR_MIN_SHARE if _switch_auto is not None else 0.05
            _hi = _switch_auto.BASECOLOR_MAX_SHARE if _switch_auto is not None else 0.065
            if "basecolor_guard" in DECLARED:
                _guard_want = bool(DECLARED["basecolor_guard"])
                _switch_line("basecolor_guard", _guard_want, "")
                if _guard_want:
                    _guard.guard(target, source, img, log=print)
            elif not REGISTRY_KNOWN and _env_on("QR_BASECOLOR_GUARD"):
                _guard_want = True
                _switch_line("basecolor_guard", True, "no registry row; QR_BASECOLOR_GUARD requested")
                _guard.guard(target, source, img, log=print)
            else:
                _measured = _guard.guard(target, source, img, min_share=1.01, log=print)
                _share = _measured.get("bad_share")
                if _share is not None and _lo <= _share <= _hi:
                    _guard_want = True
                    _reason = "wrong-surface hit share %.2f%% in the refill band [%.1f%%, %.1f%%]" % (
                        100.0 * _share, 100.0 * _lo, 100.0 * _hi)
                else:
                    _guard_want = False
                    _reason = ("wrong-surface hit share %s outside the refill band [%.1f%%, %.1f%%]"
                               % ("-" if _share is None else "%.2f%%" % (100.0 * _share),
                                  100.0 * _lo, 100.0 * _hi))
                _switch_line("basecolor_guard", _guard_want, _reason)
                if _guard_want:
                    _guard.guard(target, source, img, min_share=_lo, log=print)

        if label == "normal" and os.environ.get("QR_NORMAL_DETAIL", "").lower() != "off":
            # MEASURED (chest-step6): on a double-walled source the 2% cage ray passes gaps in the
            # outer wall and hits the inner wall (backwards normal, z<0); the remaining broad tilt is
            # the SOURCE's shape, which no longer matches once the fit reshapes the cloth. Reject both
            # and keep only island-local relief, or they render as dark jagged patches on the garment.
            sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
            import normal_detail
            normal_detail.filter_baked_normal(img, target)

        out_path = os.path.join(OUT_DIR, "%s_%s_%d.png" % (TARGET_NAME, label, RES))
        img.filepath_raw = out_path
        img.file_format = "PNG"
        img.save()
        baked[label] = out_path
        print("BAKED %s -> %s" % (label, out_path), flush=True)

    print("BAKED_CHANNELS %s" % list(baked.keys()))

    # ---- OPT-IN MATERIAL-ID CHANNEL. Additive: it changes neither the target material nor `baked`, and
    # the default path (flag absent) never enters this branch.
    if MATID:
        bake_material_ids(target, source, RES, MARGIN, OUT_DIR, MATID_NAME, size_t)

    # ---- Rebuild the target's material around the baked images.
    new_mat = bpy.data.materials.new("%s_baked" % TARGET_NAME)
    new_mat.use_nodes = True
    nt = new_mat.node_tree
    nodes, links = nt.nodes, nt.links
    bsdf = next(n for n in nodes if n.type == "BSDF_PRINCIPLED")
    bsdf.inputs["Metallic"].default_value = 0.0
    bsdf.inputs["Roughness"].default_value = 0.85

    for label, bake_type, socket_name, colorspace, reroute_into in CHANNELS:
        if label not in baked:
            continue
        tex = nodes.new("ShaderNodeTexImage")
        # A source image with the output's name (Denim_Shorts_basecolor_2048.png) would turn this one into ".png.002".
        clash = bpy.data.images.get(os.path.basename(baked[label]))
        if clash is not None:
            clash.name = "src_" + clash.name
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
        elif label == "metallic":
            # Overrides the `Metallic = 0.0` set above. Without this branch the bake would produce a
            # perfectly good metallic map and then not use it - the material would still read as
            # dielectric and the only symptom would be a metal asset that looks like painted plastic.
            links.new(tex.outputs["Color"], bsdf.inputs["Metallic"])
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
    bpy.context.preferences.filepaths.save_version = 0
    bpy.ops.wm.save_as_mainfile(filepath=OUT_BLEND)
    print("SAVED %s" % OUT_BLEND)
    print("VIEW IT WITH: blender \"%s\"" % OUT_BLEND)

    # A PARTIAL BAKE IS NOT A SUCCESS, AND THE CALLERS CANNOT SEE IT OTHERWISE.
    #
    # `bpy.ops.object.bake` can fail on ONE channel (a Cycles error, an atlas allocation failure) while
    # the others land, and the loop above catches that and moves on. Every consumer of this script treats
    # the bare `DONE_BAKE` token as the stage-2 success test and none of them checks the exit code or
    # matches `BAKE_FAILED`: run_retopo_pipeline.ps1:108, run_weapon_retopo.ps1:130,
    # run_ranged_retopo.ps1:296, AgentScripts/run_clothes_retopo.ps1:152,
    # AgentScripts/run_clothes_source_remesh.ps1:211. Printing `DONE_BAKE` after a failed channel is
    # therefore what let a bake with a missing basecolor - or with no maps at all - continue into
    # padding, rigging and export. The blend is still saved above, because it is what shows which
    # channels landed, but the run reports failure instead of success and exits non-zero.
    if failed:
        print("BAKE_FAILED %d of %d channel(s) failed: %s; baked: %s"
              % (len(failed), len(CHANNELS), ", ".join(failed),
                 ", ".join(baked) if baked else "none"))
        sys.exit(1)
    print("DONE_BAKE")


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
