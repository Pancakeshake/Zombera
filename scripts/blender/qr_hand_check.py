"""Diagnose whether a mesh has riggable fingers, and render a hand close-up.

Auto-Rig Pro finds fingers by ray-casting across the hand, so it needs SEPARATE finger geometry with
gaps between them. A quad remesh can weld adjacent fingers into a mitten, which is invisible at
full-body scale and fatal for finger rigging. This measures the hand before anything is attempted.

Reports, per hand: the vertex count in the hand region, the bounding box, and how many separate
connected components the hand's surface has - one component means no gaps, i.e. a mitten.

Usage: blender -b --factory-startup --python qr_hand_check.py -- <file.blend> <object> <outdir>
"""
import os
import sys

import bpy
from mathutils import Vector

argv = sys.argv
args = argv[argv.index("--") + 1:] if "--" in argv else []
if len(args) < 3:
    raise SystemExit("usage: ... -- <file.blend> <object> <outdir>")
SRC, OBJ_NAME, OUT_DIR = args[0], args[1], args[2]
os.makedirs(OUT_DIR, exist_ok=True)

bpy.ops.wm.open_mainfile(filepath=SRC)
obj = bpy.data.objects.get(OBJ_NAME)
if obj is None:
    raise SystemExit("object %r not found" % OBJ_NAME)
mesh = obj.data

pts = [obj.matrix_world @ v.co for v in mesh.vertices]
lo = Vector((min(p.x for p in pts), min(p.y for p in pts), min(p.z for p in pts)))
hi = Vector((max(p.x for p in pts), max(p.y for p in pts), max(p.z for p in pts)))
size = hi - lo
cx = (lo.x + hi.x) * 0.5
print("OBJECT %r verts=%d polys=%d" % (obj.name, len(mesh.vertices), len(mesh.polygons)))
print("BOUNDS size=%s" % (tuple(round(v, 4) for v in size),))

# Arm height: hands sit at the top of the arm span, so take the band around the widest X extent.
arm_band = [p for p in pts if lo.z + size.z * 0.45 < p.z < lo.z + size.z * 0.85]
if not arm_band:
    raise SystemExit("no arm band found")
extreme = max(arm_band, key=lambda p: p.x)
print("HAND_REGION around x=%.4f z=%.4f" % (extreme.x, extreme.z))

for side, direction in (("left(+X)", 1.0), ("right(-X)", -1.0)):
    # A generous hand box: 22% of height in every direction from the extreme point.
    reach = size.z * 0.22
    sel = [i for i, p in enumerate(pts)
           if direction * (p.x - extreme.x * direction) > -reach
           and abs(p.z - extreme.z) < reach
           and abs(p.y - extreme.y) < reach]
    if len(sel) < 8:
        print("%s: too few verts (%d) - skipping" % (side, len(sel)))
        continue

    sel_set = set(sel)
    # Connected components restricted to the hand region.
    adjacency = {}
    for e in mesh.edges:
        a, b = e.vertices
        if a in sel_set and b in sel_set:
            adjacency.setdefault(a, []).append(b)
            adjacency.setdefault(b, []).append(a)

    seen = set()
    components = 0
    comp_sizes = []
    for start in sel:
        if start in seen:
            continue
        components += 1
        stack = [start]
        seen.add(start)
        n = 0
        while stack:
            v = stack.pop()
            n += 1
            for nb in adjacency.get(v, ()):
                if nb not in seen:
                    seen.add(nb)
                    stack.append(nb)
        comp_sizes.append(n)

    hx = [pts[i].x for i in sel]
    hy = [pts[i].y for i in sel]
    hz = [pts[i].z for i in sel]
    print("HAND %s verts=%d components=%d comp_sizes_top=%s"
          % (side, len(sel), components, sorted(comp_sizes, reverse=True)[:6]))
    print("      local size x=%.4f y=%.4f z=%.4f"
          % (max(hx) - min(hx), max(hy) - min(hy), max(hz) - min(hz)))
    print("      VERDICT %s" % ("SEPARATE FINGERS (gaps present)"
                                if components > 1 else "MITTEN - fingers welded, ARP cannot split these"))

# ---- render both hands close up
for o in bpy.data.objects:
    if o.type == "MESH":
        o.hide_render = (o is not obj)
obj.hide_viewport = False

world = bpy.data.worlds.new("W")
bpy.context.scene.world = world
world.use_nodes = True
world.node_tree.nodes["Background"].inputs[0].default_value = (0.06, 0.06, 0.07, 1)
world.node_tree.nodes["Background"].inputs[1].default_value = 0.8

centre = (lo + hi) * 0.5
for name, offset, energy in (("key", (1.5, -2.0, 1.6), 90.0),
                             ("fill", (-2.0, -1.2, 0.4), 40.0),
                             ("rim", (0.3, 2.0, 1.2), 70.0)):
    ld = bpy.data.lights.new(name, type="AREA")
    ld.energy = energy
    ld.size = 1.0
    o = bpy.data.objects.new(name, ld)
    o.location = centre + Vector(offset)
    bpy.context.scene.collection.objects.link(o)

scene = bpy.context.scene
scene.render.engine = "BLENDER_EEVEE"
scene.render.resolution_x = 900
scene.render.resolution_y = 700

cam_data = bpy.data.cameras.new("cam")
cam_data.type = "ORTHO"
cam_data.ortho_scale = size.z * 0.26
cam = bpy.data.objects.new("cam", cam_data)
scene.collection.objects.link(cam)
scene.camera = cam

for side, sign in (("left", 1.0), ("right", -1.0)):
    target = Vector((extreme.x * sign, extreme.y, extreme.z))
    # Look down -Y at the hand, offset slightly so the fingers are side-on and gaps are visible.
    cam.location = target + Vector((0.0, -size.z * 0.8, 0.0))
    cam.rotation_euler = (1.5708, 0.0, 0.0)
    scene.render.filepath = os.path.join(OUT_DIR, "hand-%s.png" % side)
    bpy.ops.render.render(write_still=True)
    print("RENDERED %s" % scene.render.filepath, flush=True)

print("DONE_HAND")
