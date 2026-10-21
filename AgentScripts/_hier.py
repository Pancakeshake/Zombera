import bpy, json
arm = bpy.data.objects["Hips"]
out = {}
for n in ["LeftShoulder","LeftShoulderAdjust","LeftArm","LeftArmAdjust","LeftForeArm",
          "LeftForeArmAdjust","LeftForeArmTwist","LeftForeArmTwistAdjust","LeftHand",
          "LeftHandFinger01_01","LeftTrapezius"]:
    b = arm.data.bones.get(n)
    if b is None:
        out[n] = "MISSING"; continue
    out[n] = {"parent": b.parent.name if b.parent else None,
              "children": [c.name for c in b.children],
              "deform": b.use_deform}
open(r"A:\Zombera\artifacts\uma-quad-body\arm-hierarchy.json","w").write(json.dumps(out, indent=1))
print("OK")
