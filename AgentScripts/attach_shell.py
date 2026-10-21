"""Attach the generated shirt shell to the rest-pose body, in one file.

The shell was cut from a body frozen at 19.7 deg to align with Shirt_Fix, but the rig's REST
arm angle is 44.47 deg. Skinning is pose-minus-rest, so a garment authored at 19.7 deg and
bound to this rig ends up 24.77 deg off from any body authored at rest.

This builds the file where that gets corrected: the REST body (Body_Min.blend, untouched) plus
the shell, so a single armature pose can rotate the shell down onto the rest angle and then be
frozen into its mesh data. Doing it in one file is what makes the result self-verifying -- the
body it must fit is right there to measure against.

The transform is copied from the body rather than trusted: the shell arrives parented to a rig
in another file, and appending it alone silently drops that parent, which would rescale it.

Usage:
  blender --background --factory-startup --python AgentScripts\attach_shell.py \
      -- --rest <Body_Min.blend> --shell <Body_Shell.blend> --object Shirt_Shell \
         --body UMA_Human_Male --rig Hips --out <staged.blend>
"""

import argparse
import json
import sys

import bpy
from mathutils import Matrix

argv = sys.argv
raw = argv[argv.index("--") + 1:] if "--" in argv else []

p = argparse.ArgumentParser(prog="attach_shell")
p.add_argument("--rest", required=True)
p.add_argument("--shell", required=True)
p.add_argument("--object", default="Shirt_Shell")
p.add_argument("--body", default="UMA_Human_Male")
p.add_argument("--rig", default="Hips")
p.add_argument("--out", required=True)
opts = p.parse_args(raw)

bpy.ops.wm.open_mainfile(filepath=opts.rest)

body = bpy.data.objects.get(opts.body)
rig = bpy.data.objects.get(opts.rig)
if body is None or rig is None:
    raise SystemExit("rest file needs %r and %r" % (opts.body, opts.rig))

# Capture the shell's world matrix in its own file first: once opened here we cannot read it.
with bpy.data.libraries.load(opts.shell, link=False) as (src, dst):
    dst.objects = [opts.object]
loaded = [o for o in dst.objects if o is not None]
if not loaded:
    raise SystemExit("no object %r in %s" % (opts.object, opts.shell))

shell = loaded[0]
bpy.context.scene.collection.objects.link(shell)

# The shell and the body it was cut from were coincident, so they share a world matrix.
shell.parent = None
shell.matrix_world = Matrix([list(r) for r in body.matrix_world])
shell.parent = rig
shell.matrix_parent_inverse = rig.matrix_world.inverted()

if not any(m.type == "ARMATURE" for m in shell.modifiers):
    mod = shell.modifiers.new("Armature", "ARMATURE")
    mod.use_vertex_groups = True
    mod.use_bone_envelopes = False

# RE-POINT EVERY ARMATURE MODIFIER AT THIS FILE'S RIG. `libraries.load` brings the shell's
# dependencies with it, so the shell arrives bound to an appended duplicate armature
# (Hips.001). Merely adding a modifier "if missing" leaves that stale binding in place, and
# posing the real rig then moves nothing -- measured: 0 of 4794 vertices moved.
for mod in shell.modifiers:
    if mod.type == "ARMATURE":
        mod.object = rig

# Drop the duplicate rigs the append dragged in, so the file has exactly one armature.
removed = []
for obj in list(bpy.data.objects):
    if obj.type == "ARMATURE" and obj is not rig:
        removed.append(obj.name)
        bpy.data.objects.remove(obj, do_unlink=True)
if removed:
    print("ATTACH removed %d duplicate armature(s): %s" % (len(removed), removed))

bpy.context.view_layer.update()

report = {
    "shell": shell.name,
    "verts": len(shell.data.vertices),
    "polys": len(shell.data.polygons),
    "vertex_groups": len(shell.vertex_groups),
    "materials": [m.name if m else None for m in shell.data.materials],
    "body": body.name,
    "body_verts": len(body.data.vertices),
    "rig": rig.name,
    "objects": sorted(o.name for o in bpy.data.objects),
}
print("ATTACH_JSON_BEGIN")
print(json.dumps(report, indent=2))
print("ATTACH_JSON_END")

bpy.ops.wm.save_as_mainfile(filepath=opts.out, compress=True)
print("ATTACH saved %s" % opts.out)
