# RemoveRogueScaleObjects.py
# Deletes mesh objects in the master whose size is physically impossible for this project, and reports anything
# else suspicious WITHOUT deleting it.
#
# WHY. ProbeBlenderBody.py found two garments at ~100x scale sitting in the same collection, under the same
# parent (Hips), as the real ones:
#     Shirt_Fix            centre (32.17, -0.01, -4.77)  size (74.7, 61.0, 41.6)   -- 75 m across
#     Camo_pants_Retopo    centre (-45.00, -1.19, 2.44)  size (94.8, 65.3, 56.4)   -- 95 m across
# The real Shirt_Shell and Pants_Shell are 0.6-1.1 m. A 75 m shirt is not an asset, it is a decoy: anything that
# selects by name prefix or by collection membership can pick it, and a weight transfer built against it would
# be silently nonsense at 100x. This export happened to use the right objects, so the fault is not proven to be
# these - but leaving them there guarantees the mistake is available.
#
# THE THRESHOLD IS DELIBERATELY BLUNT. Measured across the whole file, the largest legitimate object is a 1.91 m
# machine gun; every real prop is between 0.1 and 2 m. So >10 m catches exactly the two rogue garments and
# cannot reach anything real. Small objects are REPORTED but never deleted, because this file legitimately
# contains small props and guessing at those would be destructive.
#
# Run:
#   blender --background <master.blend> --python scripts/blender/RemoveRogueScaleObjects.py -- --apply
# Without --apply it only reports.
import bpy
import sys

MAX_PLAUSIBLE_M = 10.0
MIN_SUSPICIOUS_M = 0.02
MAX_DELETIONS = 10


def size_of(obj):
    pts = [obj.matrix_world @ v.co for v in obj.data.vertices]
    if not pts:
        return (0.0, 0.0, 0.0)
    xs = [p.x for p in pts]
    ys = [p.y for p in pts]
    zs = [p.z for p in pts]
    return (max(xs) - min(xs), max(ys) - min(ys), max(zs) - min(zs))


apply = "--apply" in sys.argv

doomed = []
tiny = []

print("=== SCAN ===")
for obj in bpy.data.objects:
    if obj.type != 'MESH' or obj.data is None or len(obj.data.vertices) == 0:
        continue

    size = size_of(obj)
    largest = max(size)

    if largest > MAX_PLAUSIBLE_M:
        doomed.append((obj.name, size, len(obj.data.vertices)))
    elif largest < MIN_SUSPICIOUS_M:
        tiny.append((obj.name, size))

print("  implausibly large (> %.0f m): %d" % (MAX_PLAUSIBLE_M, len(doomed)))
for name, size, verts in doomed:
    print("    %-30s size=(%8.3f,%8.3f,%8.3f) verts=%d" % (name, size[0], size[1], size[2], verts))

print("  suspiciously small (< %.3f m), NOT deleted: %d" % (MIN_SUSPICIOUS_M, len(tiny)))
for name, size in tiny:
    print("    %-30s size=(%8.4f,%8.4f,%8.4f)" % (name, size[0], size[1], size[2]))

if not doomed:
    print("  nothing to remove")
elif len(doomed) > MAX_DELETIONS:
    print("REFUSING: %d objects flagged, more than the %d safety limit - inspect by hand."
          % (len(doomed), MAX_DELETIONS))
    raise SystemExit(1)
elif not apply:
    print("  DRY RUN - re-run with '-- --apply' to delete these")
else:
    print("=== REMOVING ===")
    for name, size, verts in doomed:
        obj = bpy.data.objects.get(name)
        if obj is None:
            continue
        mesh = obj.data
        bpy.data.objects.remove(obj, do_unlink=True)
        if mesh is not None and mesh.users == 0:
            bpy.data.meshes.remove(mesh)
        print("  removed %-30s size=(%8.3f,%8.3f,%8.3f)" % (name, size[0], size[1], size[2]))

    bpy.ops.wm.save_mainfile()
    print("  saved %s" % bpy.data.filepath)
