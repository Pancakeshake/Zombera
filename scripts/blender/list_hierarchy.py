"""List the exact object hierarchy of a .blend, so an append can be reasoned about before it is run.

Read-only. Run with an explicit --background <file>:

    blender.exe --background <file.blend> --python list_hierarchy.py -- --label <name>

`bpy.ops.wm.append` pulls a datablock's *dependencies* along with it, so the object you name is not
necessarily the set of objects you end up with - and if two of them compete for the same name, Blender
silently renames one and any modifier pointing at it now points somewhere else. This prints the parent
chain, the collection membership and the modifier targets that make that visible.
"""

import bpy
import sys

argv = sys.argv
label = "unknown"
if "--" in argv:
    rest = argv[argv.index("--") + 1:]
    if rest:
        label = rest[0]

print("=" * 78)
print("HIERARCHY '%s'  %s" % (label, bpy.data.filepath))
print("=" * 78)

print()
print("--- ALL OBJECTS (%d) ---" % len(bpy.data.objects))
for obj in sorted(bpy.data.objects, key=lambda o: o.name):
    chain = []
    p = obj.parent
    while p is not None and len(chain) < 6:
        chain.append(p.name)
        p = p.parent
    mods = []
    for m in obj.modifiers:
        if m.type == "ARMATURE":
            mods.append("ARMATURE->%s" % (m.object.name if m.object else "<None>"))
        else:
            mods.append(m.type)
    print("  %-24s %-9s parent=%-22s users=%d colls=[%s]%s" % (
        obj.name, obj.type,
        obj.parent.name if obj.parent else "-",
        obj.users,
        ",".join(c.name for c in obj.users_collection),
        ("  " + " ".join(mods)) if mods else ""))
    if chain:
        print("  %-24s chain: %s" % ("", " <- ".join(chain)))

print()
print("--- ARMATURE MODIFIER TARGETS (the binding that must survive) ---")
for obj in bpy.data.objects:
    if obj.type != "MESH":
        continue
    for m in obj.modifiers:
        if m.type != "ARMATURE":
            continue
        tgt = m.object
        print("  %-24s -> %-24s exists=%s" % (
            obj.name, tgt.name if tgt else "<None>", tgt is not None))

print()
print("--- FAKE USERS / DO-NOT-SAVE ---")
for obj in bpy.data.objects:
    if obj.use_fake_user:
        print("  fake_user: %s" % obj.name)

print()
print("HIERARCHY DONE")
