# ProbeGarmentBinding.py
# DOES THE SHIRT IN BLENDER ACTUALLY DEFORM WITH THE ARMATURE?
#
# This is the one question that reconciles "it looks perfect in Blender" with "it tears 13.8x in Unity".
# A garment that merely SITS on the body - no armature modifier, or an armature modifier with no vertex
# groups - looks flawless in Blender no matter which pose you play, because it is not being deformed at
# all. Its Unity weights could then be arbitrary and Blender would never show it.
#
# So for each garment mesh this reports:
#   * every modifier (is there an Armature modifier, and is it enabled?)
#   * vertex-group count, and how many vertices have any weight at all
#   * the top weights for the vertex nearest the STERNUM, which is where Unity showed a shirt vertex
#     weighted 56% to RightArmAdjust while the body skin 3 cm away was weighted to Spine1Adjust.
#
# Run:
#   blender --background artifacts/uma-export/uma_work.blend --python scripts/blender/ProbeGarmentBinding.py -- "Shirt_Shell"
import bpy
import sys


def parse_args():
    if "--" not in sys.argv:
        return []
    return sys.argv[sys.argv.index("--") + 1:]


def describe(obj):
    print("=" * 78)
    print("OBJECT: %s  type=%s  verts=%d" % (obj.name, obj.type, len(obj.data.vertices) if obj.type == "MESH" else -1))

    if obj.type != "MESH":
        return

    print("  parent      : %s" % (obj.parent.name if obj.parent else "None"))
    print("  parent_type : %s" % obj.parent_type)

    if not obj.modifiers:
        print("  MODIFIERS   : (none)  <-- nothing deforms this mesh")
    for m in obj.modifiers:
        detail = ""
        if m.type == "ARMATURE":
            detail = "  object=%s  use_vertex_groups=%s" % (
                m.object.name if m.object else "None", m.use_vertex_groups)
        print("  MODIFIER    : %-14s enabled=%s%s" % (m.type, not m.show_viewport, detail))

    groups = obj.vertex_groups
    print("  vertex_groups: %d" % len(groups))

    weighted = 0
    max_influences = 0
    for v in obj.data.vertices:
        if v.groups:
            weighted += 1
            max_influences = max(max_influences, len(v.groups))
    print("  vertices with any weight: %d of %d" % (weighted, len(obj.data.vertices)))
    print("  max influences per vertex: %d" % max_influences)

    # Sternum probe: the vertex nearest the centre line at chest height, in world space.
    # Z-up here, so height is Z. The band is taken from the object's OWN bounds rather than hardcoded metres,
    # because the same garment can be appended into a master at a different scale or height.
    matrix = obj.matrix_world
    world_co = [matrix @ v.co for v in obj.data.vertices]
    zs = [c.z for c in world_co]
    z_min, z_max = min(zs), max(zs)
    band_lo = z_min + (z_max - z_min) * 0.55
    band_hi = z_min + (z_max - z_min) * 0.75
    print("  world bounds z: %.3f .. %.3f  (chest band %.3f .. %.3f)" % (z_min, z_max, band_lo, band_hi))

    best = None
    for v in obj.data.vertices:
        world = world_co[v.index]
        if not (band_lo <= world.z <= band_hi):
            continue
        lateral = abs(world.x)
        if best is None or lateral < best[0]:
            best = (lateral, v)

    if best is None:
        print("  sternum probe: no vertex in the chest band")
        return

    lateral, vertex = best
    print("  sternum vertex index=%d world=(%.3f, %.3f, %.3f) |x|=%.3f" % (
        vertex.index, (matrix @ vertex.co).x, (matrix @ vertex.co).y, (matrix @ vertex.co).z, lateral))

    named = []
    for g in vertex.groups:
        name = groups[g.group].name if g.group < len(groups) else "?"
        named.append((g.weight, name))
    named.sort(reverse=True)

    if not named:
        print("    weights: (none)  <-- this vertex is not bound to anything")
    for weight, name in named:
        print("    weights: %-28s %.3f" % (name, weight))


def main():
    wanted = parse_args()
    if wanted:
        targets = [w for w in wanted if w in bpy.data.objects]
        missing = [w for w in wanted if w not in bpy.data.objects]
        for name in missing:
            print("NOT FOUND: %s" % name)
    else:
        targets = [o for o in bpy.data.objects if o.type == "MESH"]
        print("no object names given; scanning every mesh")

    print("armatures in file: %s" % [o.name for o in bpy.data.objects if o.type == "ARMATURE"])
    for name in targets:
        describe(bpy.data.objects[name])

    print("=" * 78)


main()
