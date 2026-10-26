"""Give a body the same skin material as another, so renders of the two can be compared.

The male body in this file carries one flat `Skin_Pink` material; the female still has her original per-region
UMA slots (Face, Torso__UV06_png, Hands, Legs, Feet, Eyes, InnerMouth), all flat grey. That makes any side-by-side
render read as two different things when only the garment is meant to differ.

The material is REUSED by name when the file already has it (the male's), and created with `--colour` when it does
not, so the two bodies end up sharing one datablock rather than two that merely look alike - which matters the
moment either is retinted.

  blender --background <file.blend> --python AgentScripts/SetBodySkinMaterial.py -- \
      --body UMA_Human_Female --material Skin_Pink --out <file.blend>
"""

import argparse
import sys

import bpy

argv = sys.argv
args = argv[argv.index("--") + 1:] if "--" in argv else []
p = argparse.ArgumentParser()
p.add_argument("--body", required=True, help="comma list of body objects to restyle")
p.add_argument("--material", default="Skin_Pink")
p.add_argument("--colour", default="1.0,0.15,0.48", help="r,g,b used only when the material has to be created")
p.add_argument("--keep-slots", default="Eyes",
               help="comma list of material names to leave alone. Eyes is excluded by default so the face still "
                    "reads: a body with one flat material for everything loses them")
p.add_argument("--out", required=True)
opts = p.parse_args(args)

keep = {n.strip() for n in opts.keep_slots.split(",") if n.strip()}
mat = bpy.data.materials.get(opts.material)
created = False
if mat is None:
    rgb = [float(v) for v in opts.colour.split(",")]
    mat = bpy.data.materials.new(opts.material)
    mat.use_nodes = True
    bsdf = next((n for n in mat.node_tree.nodes if n.type == "BSDF_PRINCIPLED"), None)
    if bsdf is not None:
        bsdf.inputs["Base Color"].default_value = (rgb[0], rgb[1], rgb[2], 1.0)
        bsdf.inputs["Roughness"].default_value = 0.55
    mat.diffuse_color = (rgb[0], rgb[1], rgb[2], 1.0)
    created = True
print("SKIN material %r %s" % (mat.name, "created" if created else "reused"))

for name in [n.strip() for n in opts.body.split(",") if n.strip()]:
    obj = bpy.data.objects.get(name)
    if obj is None or obj.type != "MESH":
        print("SKIN %s MISSING" % name)
        continue
    changed, skipped = [], []
    for slot in obj.material_slots:
        current = slot.material.name if slot.material else None
        if current in keep:
            skipped.append(current)
            continue
        changed.append(current)
        slot.material = mat
    print("SKIN %s: %d slot(s) -> %r, kept %s" % (name, len(changed), mat.name, skipped or "none"))

bpy.context.preferences.filepaths.save_version = 0
bpy.ops.wm.save_as_mainfile(filepath=opts.out)
print("SKIN saved %s" % opts.out)
