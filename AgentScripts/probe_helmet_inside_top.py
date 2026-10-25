"""Find a helmet's INSIDE TOP - the underside of the crown, the point that rests on the scalp.

Three vertical columns through the crown's centre (the upper 55% slab's centroid, as `_place_cap_at` measures it) and
+-15 mm across it. Each column is cast +Z from below the mesh and EVERY hit is listed, top first: height, how far
below the top hit, the face normal's z and the island it belongs to. A comb on the centre line or a suspension strap
shows as a hit one column has and another lacks.

Pick (printed as INSIDE_TOP): per column, the hits form surfaces from the top down; the outer shell is the top hit,
and the inside top is the next hit below it that is on the SAME island as the shell's dome or the next surface whose
gap from the top is at least 2 mm. The lowest of the three columns' picks wins, so a comb on the centre line cannot
lift it. Renders the hits (small spheres, red outer / yellow others) and the pick (big blue) when --out is given.

blender -b cut-fire-man-helmet.blend --python probe_helmet_inside_top.py -- --object Fire_Man_Helmet --out <dir>
Reads only; never saves.
"""
import sys
import os
import argparse
import bpy
import bmesh
from mathutils import Vector
from mathutils.bvhtree import BVHTree

argv = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
p = argparse.ArgumentParser()
p.add_argument("--object", required=True)
p.add_argument("--out", default="")
p.add_argument("--offset", type=float, default=0.015)
opts = p.parse_args(argv)

obj = bpy.data.objects[opts.object]
dg = bpy.context.evaluated_depsgraph_get()
ev = obj.evaluated_get(dg)
me = ev.to_mesh()
pts = [obj.matrix_world @ v.co for v in me.vertices]
polys = [tuple(f.vertices) for f in me.polygons]
ev.to_mesh_clear()

# islands, by shared vertices
parent = list(range(len(pts)))


def find(a):
    while parent[a] != a:
        parent[a] = parent[parent[a]]
        a = parent[a]
    return a


for f in polys:
    for v in f[1:]:
        ra, rb = find(f[0]), find(v)
        if ra != rb:
            parent[ra] = rb
island_of_face = [find(f[0]) for f in polys]
island_ids = {}
for root in island_of_face:
    island_ids.setdefault(root, len(island_ids))

lo_z, hi_z = min(q.z for q in pts), max(q.z for q in pts)
crown = [q for q in pts if q.z >= lo_z + 0.45 * (hi_z - lo_z)]
cx = sum(q.x for q in crown) / len(crown)
cy = sum(q.y for q in crown) / len(crown)
size = max(max(q[k] for q in pts) - min(q[k] for q in pts) for k in range(3))
print("MESH %s %d verts %d faces %d islands, z %.4f..%.4f, crown centre (%+.4f, %+.4f), size %.3f"
      % (obj.name, len(pts), len(polys), len(island_ids), lo_z, hi_z, cx, cy, size))

bvh = BVHTree.FromPolygons(pts, polys, all_triangles=False)
picks, all_hits, columns = [], [], {}
for label, dx in (("centre", 0.0), ("left", -opts.offset * size / 0.3), ("right", opts.offset * size / 0.3)):
    origin = Vector((cx + dx, cy, lo_z - 0.05))
    hits = []
    pos = origin.copy()
    for _ in range(64):
        loc, nor, idx, _d = bvh.ray_cast(pos, Vector((0, 0, 1)), 10.0)
        if loc is None:
            break
        hits.append((loc.z, nor.z, island_ids[island_of_face[idx]], loc.copy()))
        pos = loc + Vector((0, 0, 1e-4))
    hits.sort(key=lambda h: -h[0])
    print("COLUMN %-6s x %+.4f: %d hit(s)" % (label, origin.x, len(hits)))
    for z, nz, isl, _loc in hits:
        print("   hit z %.4f  %6.1f mm below the top  normal z %+.2f  island %d"
              % (z, (hits[0][0] - z) * 1000.0 * 0.3 / size, nz, isl))
    columns[label] = hits
    all_hits += [(h, h is hits[0]) for h in hits]

# THE DOME is the island the off-centre columns hit first - a comb or spike sits on the centre line only. The INSIDE
# TOP is the centre column's LOWEST hit on that island inside the crown slab: the underside of the shell (a shell with
# no thickness has one hit, and it is both). Measured first with "next hit below the top": the fire helmet's comb is
# its own island and reaches 86 mm down the centre line, so that rule picked the comb.
crown_floor = lo_z + 0.45 * (hi_z - lo_z)
side_tops = [columns[c][0][2] for c in ("left", "right") if columns.get(c)]
dome = max(set(side_tops), key=side_tops.count) if side_tops else None
on_dome = [h for h in columns.get("centre", []) if h[2] == dome and h[0] >= crown_floor]
best = min(on_dome, key=lambda h: h[0]) if on_dome else None
if best:
    outer = max(h[0] for h in on_dome)
    print("INSIDE_TOP %s at (%+.4f, %+.4f, %.4f): dome island %d, %d dome hit(s) in the centre column, "
          "%.1f mm (head scale) under the dome's outer surface"
          % (obj.name, best[3].x, best[3].y, best[3].z, dome, len(on_dome), (outer - best[0]) * 1000.0 * 0.3 / size))
else:
    print("INSIDE_TOP %s none - the centre column never hits the dome island %s" % (obj.name, dome))

if opts.out:
    for o in bpy.data.objects:
        if o.type in {"MESH", "CURVE", "FONT"}:
            o.hide_render = o is not obj

    def mat(name, rgb):
        m = bpy.data.materials.new(name)
        m.diffuse_color = (*rgb, 1.0)
        return m

    def spheres(name, points, radius, material):
        bm = bmesh.new()
        for q in points:
            geom = bmesh.ops.create_icosphere(bm, subdivisions=1, radius=radius)
            bmesh.ops.translate(bm, verts=geom["verts"], vec=q)
        mesh = bpy.data.meshes.new(name)
        bm.to_mesh(mesh)
        bm.free()
        mesh.materials.append(material)
        ob = bpy.data.objects.new(name, mesh)
        bpy.context.scene.collection.objects.link(ob)

    obj.data.materials.clear()
    obj.data.materials.append(mat("probe_shell", (0.7, 0.7, 0.7)))
    spheres("outer", [h[3] for h, top in all_hits if top], size * 0.008, mat("probe_red", (1, 0.1, 0.1)))
    spheres("other", [h[3] for h, top in all_hits if not top], size * 0.008, mat("probe_yellow", (1, 0.85, 0)))
    if best:
        spheres("pick", [best[3]], size * 0.02, mat("probe_blue", (0.1, 0.3, 1)))
    scene = bpy.context.scene
    scene.render.engine = "BLENDER_WORKBENCH"
    scene.display.shading.light = "STUDIO"
    scene.display.shading.color_type = "MATERIAL"
    scene.display.shading.show_xray = True
    scene.display.shading.xray_alpha = 0.45
    scene.render.resolution_x = scene.render.resolution_y = 600
    cam_data = bpy.data.cameras.new("probe_cam")
    cam_data.type = "ORTHO"
    cam_data.ortho_scale = size * 1.3
    cam = bpy.data.objects.new("probe_cam", cam_data)
    scene.collection.objects.link(cam)
    scene.camera = cam
    centre = Vector((cx, cy, (lo_z + hi_z) / 2.0))
    os.makedirs(opts.out, exist_ok=True)
    for view, d in (("front", Vector((0, -1, 0))), ("left", Vector((-1, 0, 0)))):
        cam.location = centre + d * size * 4.0
        cam.rotation_euler = (-d).to_track_quat("-Z", "Y").to_euler()
        scene.render.filepath = os.path.join(opts.out, view + ".png")
        bpy.ops.render.render(write_still=True)
print("DONE_PROBE")
