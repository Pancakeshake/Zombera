import bpy, json, os
out = {}
for obj in bpy.data.objects:
    if obj.name.startswith("B_"):
        out[obj.name] = [round(v, 4) for v in obj.location]
path = r"A:\Zombera\clothes-fit\markers\body-landmarks.json"
open(path, "w", encoding="utf-8").write(json.dumps(out, indent=2, sort_keys=True))
print("WROTE", path, len(out), "markers")
