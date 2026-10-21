import sys, os
sys.path.insert(0, r"A:\Zombera\scripts\blender")
import bpy
import EquipClothesOnUmaBody as eq
for key in ("Male", "Female"):
    d = eq.BODIES[key]
    body = bpy.data.objects[d["mesh"]]
    rig = bpy.data.objects[d["rig"]]
    L = eq.measure_body(body, rig)
    print("%s height %.4f" % (key, L["height"]))
    for n in ("neck", "lower_back", "spine1", "left_upleg", "head", "shoulder_top_z"):
        v = L.get(n)
        if v is None:
            print("   %-16s MISSING" % n); continue
        try:
            print("   %-16s z %.4f  (x %.4f, y %.4f)" % (n, v.z, v.x, v.y))
        except AttributeError:
            print("   %-16s %.4f" % (n, v))
print("PROBE_DONE")
