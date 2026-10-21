# ProbeBlenderBody.py
# Is the body mesh in the Blender master the SAME body UMA uses?
#
# WHY. The garment slots carry correct UMA bone NAMES (MandibleAdjust, HeadAdjust, LeftGluteus, LowerBackBelly,
# LeftTrapezius - names only UMA's rig has), and CompareRigs.py already proved the rig's bone set matches UMA's
# exported skeleton with 0 bones differing in either direction. So the skeleton is right. What has never been
# checked is the BODY MESH the weights were transferred against: if that is a different body - different
# proportions, or another project's male - the weights still carry correct UMA bone names but land on the wrong
# bones for a given piece of cloth. That is consistent with a torso shirt coming out weighted to the jaw, the
# glutes and both up-legs.
#
# UMA's own assembled body, measured from the race's base-recipe slots: 6336 verts, bounds centre (0, 0, 1.0),
# size (1.56, 0.39, 1.99), Z-up with feet at Z ~ 0.
#
# Run:
#   blender --background <master.blend> --python scripts/blender/ProbeBlenderBody.py
import bpy

UMA_VERTS = 6336
UMA_CENTRE = (0.0, 0.0, 1.0)
UMA_SIZE = (1.56, 0.39, 1.99)

def world_bounds(obj):
    pts = [obj.matrix_world @ v.co for v in obj.data.vertices]
    xs = [p.x for p in pts]; ys = [p.y for p in pts]; zs = [p.z for p in pts]
    mn = (min(xs), min(ys), min(zs)); mx = (max(xs), max(ys), max(zs))
    return mn, mx, tuple((mn[i] + mx[i]) * 0.5 for i in range(3)), tuple(mx[i] - mn[i] for i in range(3))

print("=== MESH OBJECTS (sorted by vertex count) ===")
rows = []
for obj in bpy.data.objects:
    if obj.type != 'MESH' or obj.data is None:
        continue
    modifiers = [m.type for m in obj.modifiers]
    mn, mx, centre, size = world_bounds(obj)
    rows.append((len(obj.data.vertices), obj.name, centre, size, modifiers, obj.parent.name if obj.parent else None))

rows.sort(reverse=True)
for count, name, centre, size, modifiers, parent in rows:
    flag = "  <== VERTEX COUNT MATCHES UMA BODY" if count == UMA_VERTS else ""
    skinned = "ARMATURE" if "ARMATURE" in modifiers else "static"
    print("%-28s verts=%-6d %-8s parent=%-20s centre=(%7.3f,%7.3f,%7.3f) size=(%6.3f,%6.3f,%6.3f)%s"
          % (name, count, skinned, str(parent), centre[0], centre[1], centre[2],
             size[0], size[1], size[2], flag))

print("")
print("=== COMPARISON AGAINST UMA'S OWN BODY ===")
print("  reference: verts=%d centre=(%.3f,%.3f,%.3f) size=(%.3f,%.3f,%.3f)"
      % (UMA_VERTS, UMA_CENTRE[0], UMA_CENTRE[1], UMA_CENTRE[2],
         UMA_SIZE[0], UMA_SIZE[1], UMA_SIZE[2]))

exact = [r for r in rows if r[0] == UMA_VERTS]
if exact:
    for count, name, centre, size, modifiers, parent in exact:
        dcentre = max(abs(centre[i] - UMA_CENTRE[i]) for i in range(3))
        dsize = max(abs(size[i] - UMA_SIZE[i]) for i in range(3))
        print("  '%s' has the same vertex count. dCentre=%.4f m dSize=%.4f m" % (name, dcentre, dsize))
        print("  VERDICT: %s" % ("MATCHES - this is UMA's body" if dcentre < 0.01 and dsize < 0.02
                                  else "SAME COUNT, DIFFERENT SHAPE - suspicious"))
else:
    print("  NO mesh in this file has %d vertices." % UMA_VERTS)
    print("  VERDICT: the Blender body is NOT the assembled UMA body (it may be a single slot, or another body).")
    print("  UMA's 6336 is the UNION of 9 base-recipe slots, so a single body object can legitimately differ -")
    print("  compare the TOTALS of the skinned body meshes below rather than any one object.")

print("")
print("=== ARM!  Blender scene units and the largest static/skinned meshes define the body here ===")
for count, name, centre, size, modifiers, parent in rows[:6]:
    print("  %-28s verts=%-6d size=(%6.3f,%6.3f,%6.3f)" % (name, count, size[0], size[1], size[2]))
