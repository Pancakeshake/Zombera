import bpy, json
out = {}
for o in bpy.data.objects:
    if o.type == "MESH" and o.name in ("hem","pelvis","upper_back","lower_back","neck_front","neck_back",
        "shoulder_L","shoulder_R","upper_arm_L","upper_arm_R","elbow_L","elbow_R","forearm_L","forearm_R",
        "wrist_L","wrist_R","chest_L","chest_R","armpit_L","armpit_R"):
        out[o.name] = [round(v, 4) for v in o.location]
path = r"A:\Zombera\clothes-fit\markers\retopo-landmarks.json"
open(path, "w", encoding="utf-8").write(json.dumps(out, indent=2, sort_keys=True))
print("WROTE", path, len(out))
