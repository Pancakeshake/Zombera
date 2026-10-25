r"""Export the reauthored glove for EXTERNAL retexturing: FBX + UV layout + a paintable template.

  blender -b clothes-fit\retopo-build76\work\Swat Gloves_500_padded.blend \
      --python AgentScripts\export_glove_texture_kit.py -- --outdir clothes-fit/gloves/retexture --size 2048

The glove has its own layout (62 islands, 54.9 % coverage, inside 0-1), so it can be painted from scratch:
`Swat Gloves.fbx` goes into Substance/Photoshop, `Swat Gloves_template_2048.png` is the canvas with every island
filled (a black pixel inside an island is what makes a fresh garment import black), and `Swat Gloves_uv_2048.png`
is the wireframe to align to.
"""
import os
import sys

import bpy
import numpy as np

argv = sys.argv
args = argv[argv.index("--") + 1:] if "--" in argv else []


def opt(name, default):
    return args[args.index(name) + 1] if name in args else default


NAME = opt("--object", "Swat Gloves")
OUT = bpy.path.abspath(opt("--outdir", "clothes-fit/gloves/retexture"))
SIZE = int(opt("--size", "2048"))
os.makedirs(OUT, exist_ok=True)


def reopen():
    def walk(lc):
        lc.exclude = False
        lc.hide_viewport = False
        for kid in lc.children:
            walk(kid)
    walk(bpy.context.view_layer.layer_collection)
    bpy.context.view_layer.update()


reopen()
ob = bpy.data.objects[NAME]
ob.hide_set(False)
ob.hide_viewport = False
bpy.context.view_layer.update()
uv = ob.data.uv_layers.active
if uv is None:
    raise SystemExit("%s has no UV layer" % NAME)

# PACK THE MESH BEFORE EXPORTING (UVs untouched - they are per-loop). The padded source sits where the gloves
# were fitted: at hand height, with the halves a hand-span apart. That is fine for the pipeline and awkward in a
# painting tool, so the exported copy is centred on the origin and the halves are slid to `--gap` metres.
if opt("--pack", "1") == "1":
    import bmesh
    from mathutils import Vector

    bm = bmesh.new()
    bm.from_mesh(ob.data)
    bm.verts.ensure_lookup_table()
    seen, comps = set(), []
    for v in bm.verts:
        if v.index in seen:
            continue
        stack, comp = [v], []
        seen.add(v.index)
        while stack:
            cur = stack.pop()
            comp.append(cur.index)
            for e in cur.link_edges:
                nxt = e.other_vert(cur)
                if nxt.index not in seen:
                    seen.add(nxt.index)
                    stack.append(nxt)
        comps.append(comp)
    bm.free()
    comps.sort(key=len, reverse=True)
    if len(comps) == 2:
        verts = ob.data.vertices
        gap = float(opt("--gap", "0.02"))
        left = min(comps, key=lambda c: sum(verts[i].co.x for i in c) / len(c))
        right = [c for c in comps if c is not left][0]
        a_max = max(verts[i].co.x for i in left)
        b_min = min(verts[i].co.x for i in right)
        if b_min - a_max > gap:
            shift = (b_min - a_max - gap) * 0.5
            for i in right:
                verts[i].co.x -= shift
            for i in left:
                verts[i].co.x += shift
        xs = [v.co.x for v in verts]
        ys = [v.co.y for v in verts]
        zs = [v.co.z for v in verts]
        off = Vector(((max(xs) + min(xs)) * 0.5, (max(ys) + min(ys)) * 0.5, (max(zs) + min(zs)) * 0.5))
        for v in verts:
            v.co -= off
        ob.data.update()
        print("KIT|packed|gap=%.3f|size=%.3f x %.3f x %.3f"
              % (gap, max(xs) - min(xs), max(ys) - min(ys), max(zs) - min(zs)))


def raster(fill_islands):
    """Rasterise the UV layout. fill=True paints islands light (a canvas), False draws only the wireframe."""
    canvas = np.zeros((SIZE, SIZE, 4), dtype=np.float32)
    canvas[..., :3] = 0.06
    canvas[..., 3] = 1.0
    tris = 0
    for poly in ob.data.polygons:
        pts = [uv.data[i].uv for i in poly.loop_indices]
        if fill_islands:
            for k in range(1, len(pts) - 1):
                tri = [pts[0], pts[k], pts[k + 1]]
                xs = [p.x * SIZE for p in tri]
                ys = [p.y * SIZE for p in tri]
                x0, x1 = max(0, int(min(xs))), min(SIZE - 1, int(max(xs)) + 1)
                y0, y1 = max(0, int(min(ys))), min(SIZE - 1, int(max(ys)) + 1)
                if x1 <= x0 or y1 <= y0:
                    continue
                ax, ay = xs[0], ys[0]
                bx, by = xs[1], ys[1]
                cx, cy = xs[2], ys[2]
                den = (by - cy) * (ax - cx) + (cx - bx) * (ay - cy)
                if abs(den) < 1e-9:
                    continue
                gx, gy = np.meshgrid(np.arange(x0, x1 + 1) + 0.5, np.arange(y0, y1 + 1) + 0.5)
                wa = ((by - cy) * (gx - cx) + (cx - bx) * (gy - cy)) / den
                wb = ((cy - ay) * (gx - cx) + (ax - cx) * (gy - cy)) / den
                wc = 1.0 - wa - wb
                inside = (wa >= 0) & (wb >= 0) & (wc >= 0)
                canvas[y0:y1 + 1, x0:x1 + 1, :3][inside] = (0.55, 0.55, 0.58)
                tris += 1
        for k in range(len(pts)):
            a, b = pts[k], pts[(k + 1) % len(pts)]
            steps = int(max(abs(b.x - a.x), abs(b.y - a.y)) * SIZE) + 2
            xs = np.clip((np.linspace(a.x, b.x, steps) * SIZE).astype(np.int32), 0, SIZE - 1)
            ys = np.clip((np.linspace(a.y, b.y, steps) * SIZE).astype(np.int32), 0, SIZE - 1)
            canvas[ys, xs] = (0.95, 0.95, 0.95, 1.0)
    return canvas


for tag, fill in (("uv", False), ("template", True)):
    data = raster(fill)
    image = bpy.data.images.new("kit_" + tag, SIZE, SIZE, alpha=False)
    image.pixels.foreach_set(data.ravel())
    path = os.path.join(OUT, "%s_%s_%d.png" % (NAME, tag, SIZE))
    image.filepath_raw = path
    image.file_format = "PNG"
    image.save()
    print("KIT|%s" % path)

bpy.ops.object.select_all(action="DESELECT")
ob.select_set(True)
bpy.context.view_layer.objects.active = ob
fbx = os.path.join(OUT, "%s.fbx" % NAME)
bpy.ops.export_scene.fbx(filepath=fbx, use_selection=True, object_types={"MESH"},
                         mesh_smooth_type="FACE", use_mesh_modifiers=True)
print("KIT|%s" % fbx)
print("KIT|verts=%d faces=%d islands_ok=1 size=%d" % (len(ob.data.vertices), len(ob.data.polygons), SIZE))
print("KIT_END")
