"""Read-only structural check of the authored `Swat Gloves` SOURCE object in a build blend.

Answers the question a cut/move/rejoin leaves behind: is the source still ONE object made of exactly
two closed glove shells, or did the edit leave a seam, a detached fragment or a duplicate?

  blender -b clothes-fit\build75.blend --python AgentScripts\probe_glove_source_shape.py

Prints `GLV|` lines so two builds can be diffed by eye or by a text diff.
"""
import bmesh
import bpy
from mathutils import Vector

SOURCE = "Swat Gloves"
FITTED = ("Swat Gloves_M", "Swat Gloves_F")


def islands(bm):
    """Connected vertex components, biggest first. Each entry is a list of BMVert."""
    seen = set()
    out = []
    for v in bm.verts:
        if v.index in seen:
            continue
        stack = [v]
        seen.add(v.index)
        comp = []
        while stack:
            cur = stack.pop()
            comp.append(cur)
            for e in cur.link_edges:
                other = e.other_vert(cur)
                if other.index not in seen:
                    seen.add(other.index)
                    stack.append(other)
        out.append(comp)
    out.sort(key=len, reverse=True)
    return out


def doubled(verts, tol=1e-4):
    """Vertex pairs closer than `tol` - an unwelded seam sits at exactly 0."""
    grid = {}
    for v in verts:
        key = (round(v.co.x / tol), round(v.co.y / tol), round(v.co.z / tol))
        grid.setdefault(key, []).append(v)
    hits = 0
    for group in grid.values():
        if len(group) > 1:
            hits += len(group) - 1
    return hits


def describe(obj):
    me = obj.data
    bm = bmesh.new()
    bm.from_mesh(me)
    bm.verts.ensure_lookup_table()
    bm.edges.ensure_lookup_table()

    parts = islands(bm)
    boundary = sum(1 for e in bm.edges if len(e.link_faces) == 1)
    nonmanifold = sum(1 for e in bm.edges if len(e.link_faces) > 2)
    loose_v = sum(1 for v in bm.verts if not v.link_faces)
    loose_e = sum(1 for e in bm.edges if not e.link_faces)

    # Two faces sharing an edge must walk it in opposite directions. Same direction = the cut/rejoin
    # left the two shells wound the same way, which renders as a hole rather than a solid.
    bad_wind = 0
    for e in bm.edges:
        if len(e.link_faces) == 2:
            a, b = e.link_faces
            def dir_in(f):
                for loop in f.loops:
                    if loop.edge == e:
                        return loop.vert == e.verts[0]
                return None
            if dir_in(a) == dir_in(b):
                bad_wind += 1

    print("GLV|object|%s|mesh=%s|users=%d|verts=%d|edges=%d|polys=%d"
          % (obj.name, me.name, me.users, len(me.vertices), len(me.edges), len(me.polygons)))
    print("GLV|topology|islands=%d|boundary_edges=%d|nonmanifold_edges=%d|loose_verts=%d|loose_edges=%d|same_dir_edges=%d"
          % (len(parts), boundary, nonmanifold, loose_v, loose_e, bad_wind))
    print("GLV|doubles|tol_1e-4=%d|tol_1e-6=%d" % (doubled(bm.verts, 1e-4), doubled(bm.verts, 1e-6)))
    print("GLV|uv|layers=%d|materials=%d|groups=%d|modifiers=%d|parent=%s"
          % (len(me.uv_layers), len(me.materials),
             len(obj.vertex_groups), len(obj.modifiers),
             obj.parent.name if obj.parent else "-"))

    loc = obj.matrix_world.translation
    scl = obj.matrix_world.to_scale()
    print("GLV|object_xform|loc=(%.4f, %.4f, %.4f)|scale=(%.4f, %.4f, %.4f)|rot_mode=%s"
          % (loc.x, loc.y, loc.z, scl.x, scl.y, scl.z, obj.rotation_mode))

    for i, comp in enumerate(parts):
        xs = [v.co.x for v in comp]
        ys = [v.co.y for v in comp]
        zs = [v.co.z for v in comp]
        ext = max(max(xs) - min(xs), max(ys) - min(ys), max(zs) - min(zs))
        cx = (max(xs) + min(xs)) * 0.5
        cy = (max(ys) + min(ys)) * 0.5
        cz = (max(zs) + min(zs)) * 0.5
        print("GLV|island|%d|verts=%d|extent=%.4f|centre=(%.4f, %.4f, %.4f)|bbox_z=[%.4f..%.4f]"
              % (i, len(comp), ext, cx, cy, cz, min(zs), max(zs)))

    bm.free()


print("GLV_FILE|%s" % bpy.data.filepath)
for name in (SOURCE,) + FITTED:
    obj = bpy.data.objects.get(name)
    if obj is None or obj.type != "MESH":
        print("GLV|MISSING|%s" % name)
        continue
    describe(obj)

col = bpy.data.collections.get("Clothes Source")
if col is not None:
    print("GLV|collection|Clothes Source members: %s"
          % ", ".join(sorted(o.name for o in col.objects)))

# Anything ELSE with a glove-ish name is a leftover from the cut: a separated half, a duplicate, a .001.
strays = sorted(o.name for o in bpy.data.objects
                if "glove" in o.name.lower() and o.name not in (SOURCE,) + FITTED)
print("GLV|strays|%s" % (", ".join(strays) if strays else "none"))
print("GLV_END")
