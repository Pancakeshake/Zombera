import bpy, sys, json
p = sys.argv[sys.argv.index("--")+1]
bpy.ops.wm.open_mainfile(filepath=p)
rig = bpy.data.objects["Hips"]; body = bpy.data.objects["UMA_Human_Male"]
out = {}
for b in ("LeftShoulder","RightShoulder","Spine1","Spine2","Chest","Neck","LeftArm","RightArm"):
    bo = rig.data.bones.get(b)
    if bo: out["bone_"+b] = [round(c,4) for c in (rig.matrix_world @ bo.head_local)]
pts = [body.matrix_world @ v.co for v in body.data.vertices]
out["body_min"] = [round(min(q[i] for q in pts),4) for i in range(3)]
out["body_max"] = [round(max(q[i] for q in pts),4) for i in range(3)]
ls = out.get("bone_LeftShoulder")
if ls:
    # body surface near the left shoulder: highest point and the front/back extremes
    near = [q for q in pts if abs(q.x - ls[0]) < 0.12 and abs(q.z - ls[2]) < 0.12 and q.y > -0.3]
    if near:
        out["near_left_shoulder"] = {
            "n": len(near),
            "top_z": round(max(q.z for q in near),4),
            "y_min_front": round(min(q.y for q in near),4),
            "y_max_back": round(max(q.y for q in near),4),
            "x_range": [round(min(q.x for q in near),4), round(max(q.x for q in near),4)],
        }
pack = bpy.data.objects.get("BackPack_Retopo")
if pack:
    pp = [pack.matrix_world @ v.co for v in pack.data.vertices]
    out["pack_min"] = [round(min(q[i] for q in pp),4) for i in range(3)]
    out["pack_max"] = [round(max(q[i] for q in pp),4) for i in range(3)]
json.dump(out, open(sys.argv[sys.argv.index("--")+2],"w"), indent=1)
print("LM_OK")
