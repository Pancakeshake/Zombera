r"""Export the reauthored glove FBX scaled up, with the two halves packed closer together.

  blender -b clothes-fit\retopo-build76\work\Swat Gloves_500_padded.blend \
      --python AgentScripts\export_gloves_scaled.py -- --scale 3 --gap 0.02 --outdir clothes-fit/gloves/retexture

The SCALE is applied to the vertices around the pair's own centre, so the UVs are untouched (they are
per-loop, not per-vertex) and the existing atlas layout still applies. The halves are then slid inwards along
X until the gap between their inner edges is `--gap` metres, measured, not assumed.
"""
import os
import sys

import bmesh
import bpy
from mathutils import Matrix, Vector

argv = sys.argv
args = argv[argv.index("--") + 1:] if "--" in argv else []


def opt(name, default):
    return args[args.index(name) + 1] if name in args else default


NAME = opt("--object", "Swat Gloves")
SCALE = float(opt("--scale", "3"))
GAP = float(opt("--gap", "0.02"))
OUT = bpy.path.abspath(opt("--outdir", "clothes-fit/gloves/retexture"))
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
ob.parent = None
ob.matrix_world = Matrix.Identity(4)
bpy.context.view_layer.update()

# shells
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
if len(comps) != 2:
    raise SystemExit("expected 2 shells, found %d" % len(comps))

verts = ob.data.vertices
pts = [v.co.copy() for v in verts]
lo = Vector((min(p.x for p in pts), min(p.y for p in pts), min(p.z for p in pts)))
hi = Vector((max(p.x for p in pts), max(p.y for p in pts), max(p.z for p in pts)))
centre = (lo + hi) * 0.5
print("SCALED|before|size=%.3f x %.3f x %.3f" % (hi.x - lo.x, hi.y - lo.y, hi.z - lo.z))

# 1. scale about the pair centre
for v in verts:
    v.co = centre + (v.co - centre) * SCALE
ob.data.update()

# 2. measured gap, then slide the halves inward
left = max(comps[0], key=lambda i: verts[i].co.x)
right = max(comps[1], key=lambda i: verts[i].co.x)
a_max = max(verts[i].co.x for i in comps[0])
b_min = min(verts[i].co.x for i in comps[1])
a_min = min(verts[i].co.x for i in comps[0])
b_max = max(verts[i].co.x for i in comps[1])
right_shell = comps[0] if a_min > b_min else comps[1]
left_shell = comps[1] if right_shell is comps[0] else comps[0]
gap = min(verts[i].co.x for i in right_shell) - max(verts[i].co.x for i in left_shell)
print("SCALED|gap_before=%.4f m" % gap)
if gap > GAP:
    shift = (gap - GAP) * 0.5
    for i in right_shell:
        verts[i].co.x -= shift
    for i in left_shell:
        verts[i].co.x += shift
    ob.data.update()
    print("SCALED|shifted each half by %.4f m" % shift)

xs = [v.co.x for v in verts]
ys = [v.co.y for v in verts]
zs = [v.co.z for v in verts]
print("SCALED|after|size=%.3f x %.3f x %.3f|gap=%.4f" % (max(xs) - min(xs), max(ys) - min(ys), max(zs) - min(zs),
                                                        min(xs) + (max(xs) - min(xs)) - max(xs)))
new_gap = min(verts[i].co.x for i in right_shell) - max(verts[i].co.x for i in left_shell)
print("SCALED|gap_after=%.4f m" % new_gap)

# centre the pair on the origin: the padded source lives at hand height, and an FBX for external painting
# should open at the world centre rather than 1.5 m up
xs = [v.co.x for v in verts]
ys = [v.co.y for v in verts]
zs = [v.co.z for v in verts]
off = Vector(((max(xs) + min(xs)) * 0.5, (max(ys) + min(ys)) * 0.5, (max(zs) + min(zs)) * 0.5))
for v in verts:
    v.co -= off
ob.data.update()
xs = [v.co.x for v in verts]
ys = [v.co.y for v in verts]
zs = [v.co.z for v in verts]
print("SCALED|centred|bbox=(%.3f,%.3f,%.3f)..(%.3f,%.3f,%.3f)"
      % (min(xs), min(ys), min(zs), max(xs), max(ys), max(zs)))

out_blend = os.path.join(OUT, "%s_scaled%d.blend" % (NAME, int(SCALE)))
bpy.ops.wm.save_as_mainfile(filepath=out_blend)

bpy.ops.object.select_all(action="DESELECT")
ob.select_set(True)
bpy.context.view_layer.objects.active = ob
fbx = os.path.join(OUT, "%s_scaled%d.fbx" % (NAME, int(SCALE)))
bpy.ops.export_scene.fbx(filepath=fbx, use_selection=True, object_types={"MESH"},
                         mesh_smooth_type="FACE", use_mesh_modifiers=True)
print("SCALED|%s" % fbx)
print("SCALED|%s" % out_blend)
print("SCALED_END")
