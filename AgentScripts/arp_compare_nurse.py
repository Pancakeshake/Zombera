"""Compare the merged 'Nurse' object (Weapons.blend) with Nurse_Zombie.fbx vertex-by-vertex.

If the vertex ORDER matches, bone weights computed on whichever version ARP can actually rig can be
transferred to the other by index, with no re-binding and no nearest-point guesswork.

Also reports the existing FBX rig's bone list so a fresh ARP rig can be compared against it.
"""
import bpy
from mathutils import Vector

print("=" * 78)
print("PART A - standalone FBX")
bpy.ops.wm.read_factory_settings(use_empty=True)
bpy.ops.import_scene.fbx(filepath=r"A:\Zombera\Assets\01_Game\04_Zombies\Assets\Nurse\Nurse_Zombie.fbx")

fbx_obj = next(o for o in bpy.data.objects if o.type == "MESH")
fbx_arm = next(o for o in bpy.data.objects if o.type == "ARMATURE")
fbx_co = [(fbx_obj.matrix_world @ v.co).copy() for v in fbx_obj.data.vertices]
print("FBX mesh=%r verts=%d bones=%d" % (fbx_obj.name, len(fbx_co), len(fbx_arm.data.bones)))

print("FBX BONE LIST (name, parent):")
for bone in fbx_arm.data.bones:
    print("   %-18r parent=%-18r" % (bone.name, bone.parent.name if bone.parent else None))

print("FBX VERTEX GROUPS (%d):" % len(fbx_obj.vertex_groups))
print("   ", [g.name for g in fbx_obj.vertex_groups])

# How many verts actually have weight, and how many groups each?
weighted = 0
max_groups = 0
for v in fbx_obj.data.vertices:
    n = len([g for g in v.groups if g.weight > 1e-6])
    if n:
        weighted += 1
    max_groups = max(max_groups, n)
print("FBX weighted_verts=%d/%d  max_groups_per_vert=%d" % (weighted, len(fbx_co), max_groups))

print("\n" + "=" * 78)
print("PART B - merged 'Nurse' object in Weapons.blend")
bpy.ops.wm.open_mainfile(filepath=r"D:\Downloads\Weapons.blend")
merged_obj = bpy.data.objects["Nurse"]
merged_co = [(merged_obj.matrix_world @ v.co).copy() for v in merged_obj.data.vertices]
print("MERGED verts=%d vgroups=%d" % (len(merged_co), len(merged_obj.vertex_groups)))

print("\n" + "=" * 78)
print("PART C - vertex correspondence")
if len(fbx_co) != len(merged_co):
    print("VERT_COUNT_MISMATCH fbx=%d merged=%d" % (len(fbx_co), len(merged_co)))
else:
    print("VERT_COUNT_MATCH %d" % len(fbx_co))

    # Bounds of each, to derive the transform between them.
    def bounds(pts):
        lo = Vector((min(p.x for p in pts), min(p.y for p in pts), min(p.z for p in pts)))
        hi = Vector((max(p.x for p in pts), max(p.y for p in pts), max(p.z for p in pts)))
        return lo, hi

    flo, fhi = bounds(fbx_co)
    mlo, mhi = bounds(merged_co)
    print("FBX    bounds min=%s max=%s size=%s" % (tuple(round(v, 4) for v in flo), tuple(round(v, 4) for v in fhi), tuple(round(v, 4) for v in (fhi - flo))))
    print("MERGED bounds min=%s max=%s size=%s" % (tuple(round(v, 4) for v in mlo), tuple(round(v, 4) for v in mhi), tuple(round(v, 4) for v in (mhi - mlo))))

    fsize = fhi - flo
    msize = mhi - mlo
    print("SIZE_RATIO x=%.6f y=%.6f z=%.6f" % (msize.x / fsize.x, msize.y / fsize.y, msize.z / fsize.z))
    print("CENTRE_DELTA {}".format(tuple(round(a - b, 4) for a, b in zip((mlo + mhi) * 0.5, (flo + fhi) * 0.5))))

    # Test index correspondence under a scale+translate fit.
    scale = msize.z / fsize.z
    print("\nAssuming uniform scale %.6f about the FBX bounds min, comparing by INDEX:" % scale)
    exact = 0
    close = 0
    worst = 0.0
    for a, b in zip(fbx_co, merged_co):
        pred = (a - flo) * scale + mlo
        d = (pred - b).length
        worst = max(worst, d)
        if d < 1e-4:
            exact += 1
        elif d < 1e-3:
            close += 1
    print("  exact(<1e-4)=%d  close(<1e-3)=%d  worst_deviation=%.6f" % (exact, close, worst))

    # Nearest-neighbour test: does each merged vertex's nearest FBX vertex land on its own index?
    print("\nNearest-neighbour index match (sampled):")
    sample = list(range(0, len(merged_co), max(1, len(merged_co) // 40)))
    hits = 0
    for i in sample:
        best_j = min(range(len(fbx_co)), key=lambda j: (fbx_co[j] - merged_co[i]).length)
        if best_j == i:
            hits += 1
    print("  same-index nearest match: %d/%d sampled" % (hits, len(sample)))

print("\nDONE_COMPARE")
