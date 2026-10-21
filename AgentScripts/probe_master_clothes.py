"""Inventory the master .blend, focused on the clothes collections and the UMA body.

Read-only: opens and reports, never saves.

Run:
  blender --background <master.blend> --python AgentScripts/probe_master_clothes.py
"""

import bpy
from mathutils import Vector

SEP = "=" * 100


def world_z_bounds(obj):
    """World-space Z bounds from the RAW mesh (ignores the armature modifier)."""
    if obj.type != "MESH" or not obj.data.vertices:
        return None
    mw = obj.matrix_world
    zs = [(mw @ v.co).z for v in obj.data.vertices]
    return (min(zs), max(zs))


def evaluated_bounds(obj):
    """World-space bounds of the EVALUATED mesh - what actually renders (armature applied)."""
    depsgraph = bpy.context.evaluated_depsgraph_get()
    ev = obj.evaluated_get(depsgraph)
    try:
        data = ev.to_mesh()
    except RuntimeError:
        return None
    if not data.vertices:
        ev.to_mesh_clear()
        return None
    mw = obj.matrix_world
    pts = [mw @ v.co for v in data.vertices]
    xs = [p.x for p in pts]
    ys = [p.y for p in pts]
    zs = [p.z for p in pts]
    ev.to_mesh_clear()
    return (min(xs), max(xs), min(ys), max(ys), min(zs), max(zs))


def armature_of(obj):
    for mod in obj.modifiers:
        if mod.type == "ARMATURE" and mod.object is not None:
            return mod.object
    return None


def weight_stats(obj, rig):
    """(weighted_verts, total_verts, unresolved_group_names)."""
    if not obj.vertex_groups:
        return (0, len(obj.data.vertices), [])
    total = len(obj.data.vertices)
    weighted = 0
    for v in obj.data.vertices:
        if any(g.weight > 0.0 for g in v.groups):
            weighted += 1
    unresolved = []
    if rig is not None:
        bones = rig.data.bones
        unresolved = [g.name for g in obj.vertex_groups if bones.get(g.name) is None]
    return (weighted, total, unresolved)


print(SEP)
print("FILE: %s" % bpy.data.filepath)
print("objects=%d meshes=%d armatures=%d images=%d"
      % (len(bpy.data.objects), len(bpy.data.meshes), len(bpy.data.armatures), len(bpy.data.images)))
print(SEP)

print()
print(SEP)
print("COLLECTIONS")
print(SEP)
for coll in sorted(bpy.data.collections, key=lambda c: c.name):
    objs = list(coll.objects)
    meshes = [o for o in objs if o.type == "MESH"]
    arms = [o for o in objs if o.type == "ARMATURE"]
    others = [o for o in objs if o.type not in ("MESH", "ARMATURE")]
    print("  %-32s objs=%3d mesh=%3d arm=%2d other=%2d"
          % (coll.name, len(objs), len(meshes), len(arms), len(others)))

print()
print(SEP)
print("SCENE ROOT OBJECTS (not in any collection)")
print(SEP)
in_coll = set()
for coll in bpy.data.collections:
    for o in coll.objects:
        in_coll.add(o.name)
roots = [o for o in bpy.data.objects if o.name not in in_coll]
for o in sorted(roots, key=lambda x: x.name.lower()):
    print("  %-34s type=%s" % (o.name, o.type))

print()
print(SEP)
print("ARMATURES")
print(SEP)
for o in sorted([o for o in bpy.data.objects if o.type == "ARMATURE"], key=lambda x: x.name.lower()):
    colls = ",".join(sorted(c.name for c in o.users_collection))
    s = o.matrix_world.to_scale()
    print("  %-24s bones=%3d scale=(%.4f,%.4f,%.4f)  [%s]"
          % (o.name, len(o.data.bones), s.x, s.y, s.z, colls))

print()
print(SEP)
print("ALL MESH OBJECTS  (verts / polys / uv / mats / vgroups / parent / modifier->rig)")
print(SEP)
meshes = sorted([o for o in bpy.data.objects if o.type == "MESH"], key=lambda o: o.name.lower())
print("  total mesh objects: %d" % len(meshes))
for o in meshes:
    colls = ",".join(sorted(c.name for c in o.users_collection))
    rig = armature_of(o)
    nverts = len(o.data.vertices)
    npolys = len(o.data.polygons)
    uv = len(o.data.uv_layers)
    mats = len([s for s in o.material_slots if s.material])
    ngroups = len(o.vertex_groups)
    parent = "%s(%s)" % (o.parent.name, o.parent_type) if o.parent else "-"
    print("  %-30s v=%-6d p=%-6d uv=%d mats=%-2d vg=%-3d parent=%-22s rig=%-14s [%s]"
          % (o.name, nverts, npolys, uv, mats, ngroups, parent,
             rig.name if rig else "-", colls))

print()
print(SEP)
print("CLOTHES CANDIDATES - weights + bounds + fit")
print(SEP)


def is_clothes(obj):
    names = [c.name.lower() for c in obj.users_collection]
    if any("cloth" in n for n in names):
        return True
    keys = ("shirt", "pants", "boot", "hat", "backpack", "strap", "tshirt", "t-shirt",
            "camo", "hoodie", "helmet", "glove", "belt", "jacket", "vest", "pouch")
    return any(k in obj.name.lower() for k in keys)


clothes = [o for o in meshes if is_clothes(o)]
print("  candidates: %d" % len(clothes))
for o in clothes:
    rig = armature_of(o)
    weighted, total, unresolved = weight_stats(o, rig)
    raw = world_z_bounds(o)
    ev = evaluated_bounds(o)
    colls = ",".join(sorted(c.name for c in o.users_collection))
    print()
    print("  %s" % o.name)
    print("    collection   : %s" % colls)
    print("    geometry     : %d verts / %d polys / %d uv layers"
          % (len(o.data.vertices), len(o.data.polygons), len(o.data.uv_layers)))
    print("    materials    : %s" % ", ".join(sorted(s.material.name for s in o.material_slots if s.material)))
    print("    parent       : %s (%s)" % (o.parent.name if o.parent else "-", o.parent_type))
    print("    rig          : %s" % (rig.name if rig else "NONE"))
    print("    weights      : %d/%d weighted, %d vgroups, %d unresolved"
          % (weighted, total, len(o.vertex_groups), len(unresolved)))
    if unresolved:
        print("    ORPHAN GROUPS: %s" % ", ".join(unresolved[:8]))
    if raw:
        print("    raw Z        : %+.4f .. %+.4f  (height %.4f)" % (raw[0], raw[1], raw[1] - raw[0]))
    if ev:
        print("    evaluated XYZ: x %+.3f..%+.3f  y %+.3f..%+.3f  z %+.3f..%+.3f"
              % (ev[0], ev[1], ev[2], ev[3], ev[4], ev[5]))

print()
print(SEP)
print("BODY MESHES - reference")
print(SEP)
for name in ("UMA_Human_Male", "UMA_Human_Female"):
    o = bpy.data.objects.get(name)
    if o is None:
        print("  %s: MISSING" % name)
        continue
    rig = armature_of(o)
    weighted, total, unresolved = weight_stats(o, rig)
    ev = evaluated_bounds(o)
    print("  %s: %d verts, rig=%s, weighted %d/%d, unresolved=%d"
          % (name, len(o.data.vertices), rig.name if rig else "NONE", weighted, total, len(unresolved)))
    if ev:
        print("    evaluated: x %+.3f..%+.3f  y %+.3f..%+.3f  z %+.3f..%+.3f  height=%.4f"
              % (ev[0], ev[1], ev[2], ev[3], ev[4], ev[5], ev[5] - ev[4]))
    print("    parent=%s rig=%s" % (o.parent.name if o.parent else "-", rig.name if rig else "-"))

print()
print(SEP)
print("POSE STATE - is anything posed?")
print(SEP)
for o in sorted([o for o in bpy.data.objects if o.type == "ARMATURE"], key=lambda x: x.name.lower()):
    posed = 0
    worst = 0.0
    for pb in o.pose.bones:
        basis = pb.matrix_basis
        delta = (basis.to_translation()).length + (basis.to_quaternion().angle if pb.rotation_mode != "QUATERNION" else 0.0)
        if delta > 1e-6:
            posed += 1
            worst = max(worst, delta)
    print("  %-24s bones=%3d  posed=%3d  worst_basis=%.6f" % (o.name, len(o.data.bones), posed, worst))

print()
print(SEP)
print("DONE")
print(SEP)
