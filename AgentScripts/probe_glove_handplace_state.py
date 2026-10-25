"""Read-only: what is the `Clothes Source` glove state, and are the halves on the hands?

  blender -b clothes-fit\build75.blend --python AgentScripts\probe_glove_handplace_state.py

Prints `HPS|` lines. Hand reference comes from the BODY's own vertex groups (`LeftHand`/`RightHand`),
so it is the hand being covered, not a bone that may sit at the wrist.
"""
import bpy
from mathutils import Vector

COL = "Clothes Source"


def world_bbox(obj):
    if obj.type != "MESH" or not obj.data.vertices:
        return None
    mw = obj.matrix_world
    pts = [mw @ v.co for v in obj.data.vertices]
    lo = Vector((min(p.x for p in pts), min(p.y for p in pts), min(p.z for p in pts)))
    hi = Vector((max(p.x for p in pts), max(p.y for p in pts), max(p.z for p in pts)))
    return lo, hi


def hand_centres(body_name, groups=("LeftHand", "RightHand")):
    """Centroid of the body vertices actually weighted to each hand group, in world space."""
    obj = bpy.data.objects.get(body_name)
    if obj is None or obj.type != "MESH":
        return {}
    mw = obj.matrix_world
    out = {}
    for gname in groups:
        gi = obj.vertex_groups.get(gname)
        if gi is None:
            continue
        pts = [mw @ v.co for v in obj.data.vertices
               if any(g.group == gi.index and g.weight > 0.3 for g in v.groups)]
        if pts:
            out[gname] = sum(pts, Vector()) / len(pts)
    return out


print("HPS_FILE|%s" % bpy.data.filepath)

col = bpy.data.collections.get(COL)
print("HPS_COLLECTION|%s" % ("MISSING" if col is None else "%d objects" % len(col.objects)))
if col is not None:
    for ob in sorted(col.objects, key=lambda o: o.name):
        bb = world_bbox(ob)
        if bb is None:
            print("HPS|src|%-22s type=%-8s parent=%-18s verts=-"
                  % (ob.name, ob.type, ob.parent.name if ob.parent else "-"))
            continue
        lo, hi = bb
        dim = hi - lo
        print("HPS|src|%-22s type=%-8s parent=%-18s verts=%-5d world_min=(%.3f,%.3f,%.3f) "
              "world_max=(%.3f,%.3f,%.3f) size=(%.3f,%.3f,%.3f)"
              % (ob.name, ob.type, ob.parent.name if ob.parent else "-", len(ob.data.vertices),
                 lo.x, lo.y, lo.z, hi.x, hi.y, hi.z, dim.x, dim.y, dim.z))

bodies = [o.name for o in bpy.data.objects if o.type == "MESH" and "Human" in o.name]
print("HPS_BODIES|%s" % ", ".join(sorted(bodies)))
for body in sorted(bodies):
    hands = hand_centres(body)
    bb = world_bbox(bpy.data.objects[body])
    print("HPS|body|%s bbox_min=(%.3f,%.3f,%.3f) bbox_max=(%.3f,%.3f,%.3f)"
          % (body, bb[0].x, bb[0].y, bb[0].z, bb[1].x, bb[1].y, bb[1].z))
    for g, c in hands.items():
        print("HPS|hand|%s|%s centre=(%.3f,%.3f,%.3f)" % (body, g, c.x, c.y, c.z))

    # Every glove-ish object: how close is it to each of this body's hands?
    for ob in sorted((o for o in bpy.data.objects
                      if o.type == "MESH" and "glove" in o.name.lower()), key=lambda o: o.name):
        mw = ob.matrix_world
        pts = [mw @ v.co for v in ob.data.vertices]
        for g, c in hands.items():
            near = sum(1 for p in pts if (p - c).length < 0.25)
            d = min((p - c).length for p in pts)
            print("HPS|near|%s|%s|%s|within250mm=%d_of_%d|min_dist=%.3f"
                  % (body, ob.name, g, near, len(pts), d))

print("HPS_END")
