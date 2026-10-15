"""Analyse the 'Nurse' mesh: how many loose parts, their sizes, bounds, and material split.

Answers whether the nurse character can be isolated cleanly, and whether the source FBX is a
better starting point than this merged blob.
"""
import bpy
from mathutils import Vector

bpy.ops.wm.open_mainfile(filepath=r"D:\Downloads\Weapons.blend")

obj = bpy.data.objects["Nurse"]
mesh = obj.data

print("MATERIAL SLOTS")
for i, slot in enumerate(mesh.materials):
    print(f"  [{i}] {slot.name if slot else None}")

# Material -> polygon + vertex count.
mat_polys = {}
for poly in mesh.polygons:
    mat_polys.setdefault(poly.material_index, 0)
    mat_polys[poly.material_index] += 1
print("MATERIAL POLYGON COUNTS", dict(sorted(mat_polys.items())))

# Connected components via edge traversal.
n = len(mesh.vertices)
adjacency = [[] for _ in range(n)]
for edge in mesh.edges:
    a, b = edge.vertices
    adjacency[a].append(b)
    adjacency[b].append(a)

seen = [False] * n
components = []
for start in range(n):
    if seen[start]:
        continue
    stack = [start]
    seen[start] = True
    comp = []
    while stack:
        v = stack.pop()
        comp.append(v)
        for nb in adjacency[v]:
            if not seen[nb]:
                seen[nb] = True
                stack.append(nb)
    components.append(comp)

components.sort(key=len, reverse=True)
print("\nLOOSE PARTS total=%d" % len(components))

# Which vertices belong to which material, to label each part.
vert_material = {}
for poly in mesh.polygons:
    for vi in poly.vertices:
        vert_material.setdefault(vi, poly.material_index)

for i, comp in enumerate(components[:14]):
    pts = [obj.matrix_world @ mesh.vertices[v].co for v in comp]
    lo = Vector((min(p.x for p in pts), min(p.y for p in pts), min(p.z for p in pts)))
    hi = Vector((max(p.x for p in pts), max(p.y for p in pts), max(p.z for p in pts)))
    size = hi - lo
    mats = {}
    for v in comp:
        m = vert_material.get(v)
        if m is not None:
            mats[m] = mats.get(m, 0) + 1
    dominant = max(mats, key=mats.get) if mats else None
    mat_name = mesh.materials[dominant].name if dominant is not None else None
    print(f"  part {i}: verts={len(comp):5d}  mat={mat_name!r}")
    print(f"          center=({(lo.x+hi.x)/2:7.3f},{(lo.y+hi.y)/2:7.3f},{(lo.z+hi.z)/2:7.3f})"
          f"  size=({size.x:6.3f},{size.y:6.3f},{size.z:6.3f})"
          f"  zRange=({lo.z:7.3f}..{hi.z:7.3f})")

print("\nDONE_PARTS")
