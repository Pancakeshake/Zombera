import bpy
for n in ("M14", "M14_Retopo", "Uzi", "Uzi_Retopo"):
    o = bpy.data.objects.get(n)
    if not o:
        print(f"{n}: MISSING"); continue
    print(f"{n}: parent={o.parent.name if o.parent else None} "
          f"loc={tuple(round(v,3) for v in o.location)} "
          f"scale={tuple(round(v,3) for v in o.scale)} "
          f"world={tuple(round(v,3) for v in o.matrix_world.translation)} "
          f"constraints={[c.type for c in o.constraints]} "
          f"colls={[c.name for c in o.users_collection]}")
